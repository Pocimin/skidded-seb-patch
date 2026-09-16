param(
	[Parameter(Mandatory=$true)][ValidateSet("issue","list","reset","delete")][string]$Action,
	[string]$Hours = "24",
	[string]$Key,
	[string]$Server = "http://20.188.120.231:8095"
)

# Windows-side license admin helper (mirrors lic-cli.mjs semantics).
# Admin token is read from the LIC_ADMIN environment variable - never hardcoded.
$admin = $env:LIC_ADMIN
if ([string]::IsNullOrEmpty($admin)) {
	Write-Error "Set the LIC_ADMIN environment variable to the server admin token first."
	exit 1
}

$payload = @{
	admin  = $admin
	action = $Action.ToLower()
}
if ($Action -eq "issue") { $payload.hours = [int]$Hours; if ($Key) { $payload.key = $Key } }
if ($Action -in @("reset","delete")) { if (-not $Key) { Write-Error "reset/delete require -Key"; exit 1 }; $payload.key = $Key }

try {
	$r = Invoke-RestMethod -Uri "$Server/api/issue" -Method Post -ContentType "application/json" -Body ($payload | ConvertTo-Json) -TimeoutSec 20
	if ($r.ok) {
		if ($Action -eq "issue") { Write-Host "issued: $($r.key) ($($r.hours)h, single HWID)" -ForegroundColor Green }
		elseif ($Action -eq "list") { $r.keys | ForEach-Object { $hw = $_.hwid; if ($hw) { $hw = $hw.Substring(0, [Math]::Min(12, $hw.Length)) }; Write-Host ("  " + $_.key + "  hwid=" + $hw) } }
		else { Write-Host "ok: $($r.deleted)" -ForegroundColor Green }
	} else {
		Write-Host ("failed: " + $r.reason) -ForegroundColor Red
		exit 1
	}
} catch { Write-Error $_; exit 1 }