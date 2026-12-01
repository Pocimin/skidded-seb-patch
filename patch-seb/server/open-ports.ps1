# open the web ports and recycle the service
$ErrorActionPreference = "Continue"

foreach ($port in 80, 443) {
    $name = "patch-seb $port"
    $rule = Get-NetFirewallRule -DisplayName $name -ErrorAction SilentlyContinue
    if (-not $rule) {
        New-NetFirewallRule -DisplayName $name -Direction Inbound -Protocol TCP -LocalPort $port -Action Allow -Profile Any | Out-Null
        Write-Host "firewall: opened $port"
    } else {
        Write-Host "firewall: $port already open"
    }
}

Stop-ScheduledTask -TaskName patch-seb-server -ErrorAction SilentlyContinue
Start-Sleep -Seconds 2
Start-ScheduledTask -TaskName patch-seb-server
Start-Sleep -Seconds 4

Get-NetTCPConnection -LocalPort 80,443,8095 -State Listen -ErrorAction SilentlyContinue |
    Select-Object LocalAddress, LocalPort, State | Format-Table -AutoSize

try { (Invoke-RestMethod -Uri "http://127.0.0.1/api/health" -TimeoutSec 5) | ConvertTo-Json -Compress } catch { "port80 health FAILED: $($_.Exception.Message)" }
try { (Invoke-RestMethod -Uri "http://127.0.0.1:8095/api/health" -TimeoutSec 5) | ConvertTo-Json -Compress } catch { "8095 health FAILED: $($_.Exception.Message)" }
