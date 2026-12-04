<#
.SYNOPSIS
Stops the processes a verification run started, drops its database and deletes its files. Keeps evidence and logs.

.DESCRIPTION
Only kills the PIDs recorded in .verify/<runId>/run.json, and only if they are still the dotnet/node
processes the run started. Never kills by process name.

.EXAMPLE
powershell -NoProfile -ExecutionPolicy Bypass -File .claude/skills/verify-leavenow/scripts/cleanup.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .claude/skills/verify-leavenow/scripts/cleanup.ps1 -RunId 20261130-141500
#>
param([string]$RunId)

$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..\..')).Path
$current = Join-Path $repo '.verify\current.txt'
if (-not $RunId) {
    if (-not (Test-Path $current)) { Write-Host 'Nothing to clean: .verify/current.txt missing.'; exit 0 }
    $RunId = (Get-Content $current -Raw).Trim()
}
$runFile = Join-Path $repo ".verify\$RunId\run.json"
if (-not (Test-Path $runFile)) { Write-Host "Nothing to clean: $runFile not found."; exit 0 }
$run = Get-Content $runFile -Raw | ConvertFrom-Json

# Servers first, then the cmd.exe wrappers that launched them (they normally exit on their own once the server stops).
foreach ($svc in @(@{ ProcessId = $run.apiPid; Exe = 'dotnet' }, @{ ProcessId = $run.webPid; Exe = 'node' },
                   @{ ProcessId = $run.apiWrapperPid; Exe = 'cmd' }, @{ ProcessId = $run.webWrapperPid; Exe = 'cmd' })) {
    if (-not $svc.ProcessId) { continue }
    $process = Get-Process -Id $svc.ProcessId -ErrorAction SilentlyContinue
    if ($process -and $process.ProcessName -eq $svc.Exe) {
        Stop-Process -Id $svc.ProcessId -Force
        $process.WaitForExit(10000) | Out-Null
        Write-Host "Stopped $($svc.Exe) pid $($svc.ProcessId)"
    }
}

if ($run.database) {
    $compose = Join-Path $repo 'docker-compose.yml'
    docker compose -f $compose exec -T postgres psql -U leavenow -d leavenow -v ON_ERROR_STOP=1 -c "DROP DATABASE IF EXISTS $($run.database) WITH (FORCE)" | Out-Null
    if ($LASTEXITCODE -eq 0) { Write-Host "Dropped database $($run.database)" } else { Write-Host "WARNING could not drop database $($run.database). Is the compose Postgres running?" }
}

# Files can stay locked for a moment after the process exits.
foreach ($dir in @($run.dataDir, $run.binDir) | Where-Object { $_ }) {
    for ($attempt = 1; $attempt -le 10 -and (Test-Path $dir); $attempt++) {
        Remove-Item -Recurse -Force $dir -ErrorAction SilentlyContinue
        if (Test-Path $dir) { Start-Sleep -Milliseconds 500 }
    }
    if (Test-Path $dir) { Write-Host "WARNING could not delete $dir" } else { Write-Host "Deleted $dir" }
}

if ((Test-Path $current) -and (Get-Content $current -Raw).Trim() -eq $RunId) { Remove-Item $current }
Write-Host "Evidence kept in $($run.evidenceDir)"
