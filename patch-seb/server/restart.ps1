Stop-ScheduledTask -TaskName patch-seb-server -ErrorAction SilentlyContinue
Start-Sleep -Seconds 2
Start-ScheduledTask -TaskName patch-seb-server
Start-Sleep -Seconds 3
(Invoke-RestMethod -Uri http://127.0.0.1:8095/api/health -TimeoutSec 5) | ConvertTo-Json -Compress
Get-Process node -ErrorAction SilentlyContinue | Select-Object Id, StartTime
