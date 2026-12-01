<#
.SYNOPSIS
Starts an isolated LeaveNow instance (API + web) for verification and waits until it is usable.

.DESCRIPTION
Each run gets its own folder .verify/<runId>/ with:
  data/      SQLite databases and files for this run only (deleted by cleanup.ps1)
  evidence/  screenshots and journey logs (kept by cleanup.ps1)
  api.log, api.err.log, web.log, web.err.log
  run.json   PIDs, ports and paths, read by doctor.ps1, drive.cs and cleanup.ps1
The user's own dev instance (ports 5272/5173, src/LeaveNow.Api/data) is never touched.

.EXAMPLE
powershell -NoProfile -ExecutionPolicy Bypass -File .claude/skills/verify-leavenow/scripts/launch.ps1
#>
param(
    [int]$ApiPort = 5372,
    [int]$WebPort = 5373,
    [int]$TimeoutSeconds = 180
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..\..')).Path
$runId = Get-Date -Format 'yyyyMMdd-HHmmss'
$runDir = Join-Path $repo ".verify\$runId"
$dataDir = Join-Path $runDir 'data'
$evidenceDir = Join-Path $runDir 'evidence'

foreach ($port in $ApiPort, $WebPort) {
    if (Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue) {
        throw "Port $port is already in use. If an earlier verification run owns it, run doctor.ps1 or cleanup.ps1; otherwise pass -ApiPort/-WebPort."
    }
}

New-Item -ItemType Directory -Force -Path $dataDir, $evidenceDir | Out-Null

Write-Host "Building API..."
dotnet build (Join-Path $repo 'src\LeaveNow.Api') -c Debug --nologo -v quiet | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'API build failed.' }

if (-not (Test-Path (Join-Path $repo 'web\node_modules'))) {
    Write-Host 'Installing web dependencies...'
    npm ci --prefix (Join-Path $repo 'web') | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'npm ci failed.' }
}

# Servers inherit these environment variables. Configuration keys use __ for nesting.
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:ASPNETCORE_URLS = "http://localhost:$ApiPort"
$env:ConnectionStrings__LeaveNow = "Data Source=$dataDir\leavenow.db"
$env:ConnectionStrings__Hangfire = "$dataDir\hangfire.db"
$env:Storage__DataDirectory = $dataDir
$env:LEAVENOW_API_URL = "http://localhost:$ApiPort"

# Each server starts inside cmd.exe through the Windows shell (Start-Process without -Redirect* uses ShellExecute).
# That passes our environment but none of our handles. With handle inheritance, a server would hold the caller's output
# pipe open (an agent's shell, `| Select-Object`) for its whole life, and the caller would never see launch finish.
# cmd.exe does the log redirection. The server is cmd's child; its PID is what doctor and cleanup track.
function Start-Server([string]$name, [string]$exe, [string]$arguments, [string]$workingDirectory) {
    $log = Join-Path $runDir "$name.log"
    $errLog = Join-Path $runDir "$name.err.log"
    $wrapper = Start-Process -FilePath 'cmd.exe' -WindowStyle Hidden -PassThru -WorkingDirectory $workingDirectory `
        -ArgumentList "/c `"`"$exe`" $arguments > `"$log`" 2> `"$errLog`"`""
    $exeName = [IO.Path]::GetFileName($exe)
    for ($i = 0; $i -lt 50 -and -not $wrapper.HasExited; $i++) {
        $child = Get-CimInstance Win32_Process -Filter "ParentProcessId=$($wrapper.Id) AND Name='$exeName'"
        if ($child) {
            return [pscustomobject]@{ Process = Get-Process -Id $child.ProcessId; WrapperId = $wrapper.Id; ErrLog = $errLog }
        }
        Start-Sleep -Milliseconds 200
    }
    Get-Content $errLog -Tail 30 -ErrorAction SilentlyContinue | Out-Host
    throw "$name did not start. See $errLog."
}

$apiDll = Join-Path $repo 'src\LeaveNow.Api\bin\Debug\net10.0\LeaveNow.Api.dll'
$api = Start-Server 'api' (Get-Command dotnet).Source "`"$apiDll`"" (Join-Path $repo 'src\LeaveNow.Api')

$viteJs = Join-Path $repo 'web\node_modules\vite\bin\vite.js'
$web = Start-Server 'web' (Get-Command node).Source "`"$viteJs`" --port $WebPort --strictPort" (Join-Path $repo 'web')

$run = [ordered]@{
    runId        = $runId
    runDir       = $runDir
    dataDir      = $dataDir
    evidenceDir  = $evidenceDir
    apiPid       = $api.Process.Id
    webPid       = $web.Process.Id
    apiWrapperPid = $api.WrapperId
    webWrapperPid = $web.WrapperId
    apiPort     = $ApiPort
    webPort     = $WebPort
    apiUrl      = "http://localhost:$ApiPort"
    webUrl      = "http://localhost:$WebPort"
}
$run | ConvertTo-Json | Set-Content -Encoding UTF8 (Join-Path $runDir 'run.json')
Set-Content -Encoding ASCII (Join-Path $repo '.verify\current.txt') $runId

function Wait-Healthy([string]$url, [System.Diagnostics.Process]$process, [string]$log) {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        if ($process.HasExited) {
            Get-Content $log -Tail 30 -ErrorAction SilentlyContinue | Out-Host
            throw "Process $($process.Id) exited before $url became healthy. See $log."
        }
        try {
            $health = Invoke-RestMethod -Uri $url -TimeoutSec 5
            if ($health.status -eq 'ok' -and $health.database -eq 'ok') { return }
        } catch { }
        Start-Sleep -Milliseconds 500
    }
    throw "Timed out after $TimeoutSeconds s waiting for $url. See $log."
}

# The API applies migrations before it starts listening, so a healthy response means the database is ready.
Wait-Healthy "$($run.apiUrl)/api/health" $api.Process $api.ErrLog
# Through the Vite proxy: proves the web server is up and pointing at this run's API.
Wait-Healthy "$($run.webUrl)/api/health" $web.Process $web.ErrLog

Write-Host "READY runId=$runId web=$($run.webUrl) api=$($run.apiUrl) evidence=$evidenceDir"
