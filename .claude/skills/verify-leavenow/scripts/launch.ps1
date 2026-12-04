<#
.SYNOPSIS
Starts an isolated LeaveNow instance (API + web) for verification and waits until it is usable.

.DESCRIPTION
Each run gets its own database leavenow_verify_<runId> on the docker-compose Postgres (dropped by cleanup.ps1)
and its own folder .verify/<runId>/ with:
  data/      files for this run only, such as uploaded resumes (deleted by cleanup.ps1)
  evidence/  screenshots and journey logs (kept by cleanup.ps1)
  api.log, api.err.log, web.log, web.err.log
  run.json   PIDs, ports and paths, read by doctor.ps1, drive.cs and cleanup.ps1
The user's own dev instance (ports 5272/5173, database leavenow, src/LeaveNow.Api/data) is never touched.
Needs the compose Postgres running: docker compose up -d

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
# The API is built here, not in src\LeaveNow.Api\bin, so a dev instance the user has running keeps its locked files.
$binDir = Join-Path $runDir 'bin'
$evidenceDir = Join-Path $runDir 'evidence'
$database = "leavenow_verify_$($runId -replace '-', '_')"
$compose = Join-Path $repo 'docker-compose.yml'

foreach ($port in $ApiPort, $WebPort) {
    if (Get-NetTCPConnection -LocalPort $port -State Listen -ErrorAction SilentlyContinue) {
        throw "Port $port is already in use. If an earlier verification run owns it, run doctor.ps1 or cleanup.ps1; otherwise pass -ApiPort/-WebPort."
    }
}

docker compose -f $compose exec -T postgres pg_isready -U leavenow -d leavenow | Out-Host
if ($LASTEXITCODE -ne 0) { throw "Postgres is not reachable. Start it from the repo root with: docker compose up -d" }

New-Item -ItemType Directory -Force -Path $dataDir, $evidenceDir | Out-Null

docker compose -f $compose exec -T postgres psql -U leavenow -d leavenow -v ON_ERROR_STOP=1 -c "CREATE DATABASE $database" | Out-Host
if ($LASTEXITCODE -ne 0) { throw "Could not create database $database." }

# Recorded now, before anything else can fail, so cleanup.ps1 can always find and drop the database.
$run = [ordered]@{
    runId         = $runId
    runDir        = $runDir
    dataDir       = $dataDir
    binDir        = $binDir
    evidenceDir   = $evidenceDir
    database      = $database
    apiPid        = $null
    webPid        = $null
    apiWrapperPid = $null
    webWrapperPid = $null
    apiPort       = $ApiPort
    webPort       = $WebPort
    apiUrl        = "http://localhost:$ApiPort"
    webUrl        = "http://localhost:$WebPort"
}
$runFile = Join-Path $runDir 'run.json'
$run | ConvertTo-Json | Set-Content -Encoding UTF8 $runFile
Set-Content -Encoding ASCII (Join-Path $repo '.verify\current.txt') $runId

Write-Host "Building API..."
dotnet build (Join-Path $repo 'src\LeaveNow.Api') -c Debug -o $binDir --nologo -v quiet | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'API build failed.' }

if (-not (Test-Path (Join-Path $repo 'web\node_modules'))) {
    Write-Host 'Installing web dependencies...'
    npm ci --prefix (Join-Path $repo 'web') | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'npm ci failed.' }
}

# Servers inherit these environment variables. Configuration keys use __ for nesting.
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:ASPNETCORE_URLS = "http://localhost:$ApiPort"
$env:ConnectionStrings__LeaveNow = "Host=127.0.0.1;Port=5433;Database=$database;Username=leavenow;Password=leavenow"
$env:Storage__DataDirectory = $dataDir
$env:LEAVENOW_API_URL = "http://localhost:$ApiPort"
# Discovery reads the fixture sites instead of LinkedIn and JobStreet, scans only when a journey clicks Scan now,
# and barely pauses between page loads.
$env:Discovery__FixtureFile = (Resolve-Path (Join-Path $PSScriptRoot '..\fixtures\sites.json')).Path
$env:Discovery__AutoScan = 'false'
$env:Discovery__Policy__MinPageDelay = '00:00:00'
$env:Discovery__Policy__MaxPageDelay = '00:00:01'
# Scoring answers with recorded scores by job title instead of calling Claude.
$env:Claude__FixtureFile = (Resolve-Path (Join-Path $PSScriptRoot '..\fixtures\scores.json')).Path
# Applying starts as soon as a resume is tailored and tries the next job straight away, instead of waiting out the
# cancel window and a random gap between applications.
$env:Pipeline__ApplyCancelWindow = '00:00:00'
$env:Pipeline__ApplyMinGap = '00:00:00'
$env:Pipeline__ApplyMaxGap = '00:00:00'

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

$apiDll = Join-Path $binDir 'LeaveNow.Api.dll'
# Command-line settings beat user-secrets, so a bot token the user set for their own app never starts the bot here and
# nothing reaches Telegram. An environment variable can't do this: PowerShell drops one set to an empty string.
$api = Start-Server 'api' (Get-Command dotnet).Source "`"$apiDll`" --Telegram:BotToken= --Telegram:ChatId=0" (Join-Path $repo 'src\LeaveNow.Api')

$viteJs = Join-Path $repo 'web\node_modules\vite\bin\vite.js'
$web = Start-Server 'web' (Get-Command node).Source "`"$viteJs`" --port $WebPort --strictPort --bypass-lock" (Join-Path $repo 'web')

$run.apiPid = $api.Process.Id
$run.webPid = $web.Process.Id
$run.apiWrapperPid = $api.WrapperId
$run.webWrapperPid = $web.WrapperId
$run | ConvertTo-Json | Set-Content -Encoding UTF8 $runFile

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
