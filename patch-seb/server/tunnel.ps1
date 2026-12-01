# Cloudflare access for the payload host.
# Two modes:
#   quick  (default) - ephemeral https://*.trycloudflare.com, no Cloudflare login needed
#   named            - persistent hostname on nznt.store, needs a tunnel token
#
#   powershell -File tunnel.ps1
#   powershell -File tunnel.ps1 -Token <TOKEN> -Hostname patch.nznt.store
param(
    [string]$Token = "",
    [string]$Hostname = "",
    [string]$Origin = "http://127.0.0.1:80"
)

$ErrorActionPreference = "Stop"

$root = "C:\nznt\patch-server"
$tools = Join-Path $root "tools"
$exe = Join-Path $tools "cloudflared.exe"
$task = "patch-seb-tunnel"
$logfile = Join-Path $root "logs\tunnel.log"

New-Item -ItemType Directory -Force -Path $tools, (Join-Path $root "logs") | Out-Null

if (-not (Test-Path $exe)) {
    Write-Host "downloading cloudflared..."
    Invoke-WebRequest -Uri "https://github.com/cloudflare/cloudflared/releases/latest/download/cloudflared-windows-amd64.exe" -OutFile $exe -UseBasicParsing
}

& $exe --version

$existing = Get-ScheduledTask -TaskName $task -ErrorAction SilentlyContinue
if ($existing) {
    Stop-ScheduledTask -TaskName $task -ErrorAction SilentlyContinue
    Unregister-ScheduledTask -TaskName $task -Confirm:$false
}

if ($Token) {
    # Named tunnel: the public hostname -> origin mapping is set in the Cloudflare
    # dashboard (Networks > Tunnels > Public Hostnames); this just runs the connector.
    $args = "tunnel --no-autoupdate --logfile `"$logfile`" run --token $Token"
} else {
    $args = "tunnel --url $Origin --no-autoupdate --logfile `"$logfile`""
}

$action = New-ScheduledTaskAction -Execute $exe -Argument $args -WorkingDirectory $root
$trigger = New-ScheduledTaskTrigger -AtStartup
$principal = New-ScheduledTaskPrincipal -UserId "SYSTEM" -LogonType ServiceAccount -RunLevel Highest
$settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -RestartCount 999 -RestartInterval (New-TimeSpan -Minutes 1) -ExecutionTimeLimit ([TimeSpan]::Zero)

Register-ScheduledTask -TaskName $task -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Description "cloudflared tunnel for the patch-seb host" | Out-Null
Start-ScheduledTask -TaskName $task
Start-Sleep -Seconds 8

Write-Host "--- tunnel log tail:"
Get-Content $logfile -Tail 30 -ErrorAction SilentlyContinue | Select-String -Pattern "trycloudflare.com|Registered tunnel|ERR|error" | Select-Object -Last 8

Write-Host "--- public url:"
Get-Content $logfile -ErrorAction SilentlyContinue | Select-String -Pattern "https://[a-z0-9-]+\.trycloudflare\.com" -AllMatches |
    ForEach-Object { $_.Matches.Value } | Select-Object -Unique
