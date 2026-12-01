# patch-seb server bootstrap (run elevated on the host)
$ErrorActionPreference = "Stop"

$root = "C:\nznt\patch-server"
$node = (Get-Command node).Source
$task = "patch-seb-server"

Write-Host "root=$root node=$node"

New-Item -ItemType Directory -Force -Path "$root\logs" | Out-Null
New-Item -ItemType Directory -Force -Path "$root\www" | Out-Null

if (-not (Test-Path "$root\licenses.json")) {
    '{"version":1,"keys":{}}' | Set-Content -Path "$root\licenses.json" -Encoding ASCII
}

# firewall
$rule = Get-NetFirewallRule -DisplayName "patch-seb 8095" -ErrorAction SilentlyContinue
if (-not $rule) {
    New-NetFirewallRule -DisplayName "patch-seb 8095" -Direction Inbound -Protocol TCP -LocalPort 8095 -Action Allow -Profile Any | Out-Null
    Write-Host "firewall rule created"
} else {
    Write-Host "firewall rule already present"
}

# service-ish: scheduled task running as SYSTEM at boot
$existing = Get-ScheduledTask -TaskName $task -ErrorAction SilentlyContinue
if ($existing) {
    Stop-ScheduledTask -TaskName $task -ErrorAction SilentlyContinue
    Unregister-ScheduledTask -TaskName $task -Confirm:$false
}

$action = New-ScheduledTaskAction -Execute $node -Argument "`"$root\server.mjs`"" -WorkingDirectory $root
$trigger = New-ScheduledTaskTrigger -AtStartup
$principal = New-ScheduledTaskPrincipal -UserId "SYSTEM" -LogonType ServiceAccount -RunLevel Highest
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -RestartCount 999 -RestartInterval (New-TimeSpan -Minutes 1) -ExecutionTimeLimit ([TimeSpan]::Zero)

Register-ScheduledTask -TaskName $task -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Description "patch-seb payload/license server" | Out-Null
Start-ScheduledTask -TaskName $task
Start-Sleep -Seconds 3

$state = (Get-ScheduledTask -TaskName $task).State
Write-Host "task state: $state"

try {
    $health = Invoke-RestMethod -Uri "http://127.0.0.1:8095/api/health" -TimeoutSec 5
    Write-Host ("health: " + ($health | ConvertTo-Json -Compress))
} catch {
    Write-Host "health check FAILED: $($_.Exception.Message)"
}

Get-NetTCPConnection -LocalPort 8095 -State Listen -ErrorAction SilentlyContinue |
    Select-Object LocalAddress, LocalPort, OwningProcess, State |
    Format-Table -AutoSize
