<#
.SYNOPSIS
Read-only check: is this verification instance worth driving? Exit code 0 = yes.

.EXAMPLE
powershell -NoProfile -ExecutionPolicy Bypass -File .claude/skills/verify-leavenow/scripts/doctor.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .claude/skills/verify-leavenow/scripts/doctor.ps1 -RunId 20261130-141500
#>
param([string]$RunId)

$repo = (Resolve-Path (Join-Path $PSScriptRoot '..\..\..\..')).Path
if (-not $RunId) {
    $current = Join-Path $repo '.verify\current.txt'
    if (-not (Test-Path $current)) { Write-Host 'FAIL no current run (.verify/current.txt missing). Run launch.ps1.'; exit 1 }
    $RunId = (Get-Content $current -Raw).Trim()
}
$runFile = Join-Path $repo ".verify\$RunId\run.json"
if (-not (Test-Path $runFile)) { Write-Host "FAIL $runFile not found."; exit 1 }
$run = Get-Content $runFile -Raw | ConvertFrom-Json

$failed = $false
function Check([string]$name, [bool]$ok, [string]$detail) {
    $script:failed = $script:failed -or -not $ok
    Write-Host ('{0} {1}: {2}' -f ($(if ($ok) { 'PASS' } else { 'FAIL' })), $name, $detail)
}

foreach ($svc in @(@{ Name = 'api'; ProcessId = $run.apiPid; Port = $run.apiPort; Exe = 'dotnet' },
                   @{ Name = 'web'; ProcessId = $run.webPid; Port = $run.webPort; Exe = 'node' })) {
    $process = Get-Process -Id $svc.ProcessId -ErrorAction SilentlyContinue
    Check "$($svc.Name) process" ($null -ne $process -and $process.ProcessName -eq $svc.Exe) "pid $($svc.ProcessId) ($(if ($process) { $process.ProcessName } else { 'not running' }))"
    $owners = @(Get-NetTCPConnection -LocalPort $svc.Port -State Listen -ErrorAction SilentlyContinue | Select-Object -ExpandProperty OwningProcess -Unique)
    Check "$($svc.Name) port" ($owners -contains $svc.ProcessId) "port $($svc.Port) owned by [$($owners -join ', ')]"
}

try {
    $health = Invoke-RestMethod -Uri "$($run.webUrl)/api/health" -TimeoutSec 5
    Check 'health via web proxy' ($health.status -eq 'ok' -and $health.database -eq 'ok') "status=$($health.status) database=$($health.database)"
} catch {
    Check 'health via web proxy' $false $_.Exception.Message
}

$runDb = Join-Path $run.dataDir 'leavenow.db'
Check 'isolated database' (Test-Path $runDb) $runDb

if ($failed) { exit 1 }
Write-Host "OK runId=$RunId web=$($run.webUrl)"
