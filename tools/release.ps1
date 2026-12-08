param(
	[Parameter(Mandatory = $true)][string]$Token,
	[string]$Tag = "v3.10.3.960",
	[string]$Repo = "Pocimin/skidded-seb-patch"
)

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
$dist = Join-Path $root "dist"

$assets = @(
	@{
		path = Join-Path $dist "SEBPatcher-3.10.3.960-keyless.exe"
		name = "SEBPatcher-3.10.3.960-keyless.exe"
		label = "keyless"
	},
	@{
		path = Join-Path $dist "SEBPatcher-3.10.3.960-keyed.exe"
		name = "SEBPatcher-3.10.3.960-keyed.exe"
		label = "keyed"
	}
)

foreach ($asset in $assets) {
	if (-not (Test-Path $asset.path)) {
		throw "missing build: $($asset.path)"
	}
}

$headers = @{
	Authorization          = "Bearer $Token"
	Accept                 = "application/vnd.github+json"
	"X-GitHub-Api-Version" = "2022-11-28"
	"User-Agent"           = "seb-patch-release"
}

$body = @{
	tag_name         = $Tag
	target_commitish = "main"
	name           = "SEB Patcher 3.10.3.960"
	draft          = $false
	prerelease     = $false
	body           = @"
Windows patcher rebuilt against Safe Exam Browser **3.10.3.960**.

| asset | key | use |
|---|---|---|
| ``SEBPatcher-3.10.3.960-keyless.exe`` | none | runs immediately, no activation, no network call to the license API |
| ``SEBPatcher-3.10.3.960-keyed.exe`` | license key | prompts for a key, activates against the license server, stores HWID-bound state |

Same patch engine, same embedded 3.10.3.960 payloads (x64 + x86), only the gate differs.

Supported SEB builds: 3.8.0.742, 3.9.0.787, 3.10.0.826, 3.10.1.864, 3.10.2.920, 3.10.3.960.

```
SEBPatcher-3.10.3.960-keyless.exe --deploy
SEBPatcher-3.10.3.960-keyed.exe   --deploy --key XXXX-XXXX-XXXX-XXXX
```

Run elevated. ``--restore`` reverts. ``--watch`` keeps the patch alive while SEB is open.

SHA-256:

``````
$(
	($assets | ForEach-Object {
		$hash = (Get-FileHash $_.path -Algorithm SHA256).Hash.ToLower()
		"$hash  $($_.name)"
	}) -join "`n"
)
``````
"@
} | ConvertTo-Json -Depth 4

$existing = $null

try {
	$existing = Invoke-RestMethod -Headers $headers -Uri "https://api.github.com/repos/$Repo/releases/tags/$Tag"
} catch {
	$status = $null

	if ($_.Exception.Response) {
		$status = [int]$_.Exception.Response.StatusCode
	}

	if ($status -ne 404) {
		# Anything other than a clean 404 means we do not know what we are talking to.
		# Falling through here once appended a new release's assets to an old one.
		throw
	}

	$existing = $null
}

if ($existing) {
	$release = $existing
	Write-Host "release $Tag exists, reusing"
} else {
	$release = Invoke-RestMethod -Method Post -Headers $headers -Body $body `
		-ContentType "application/json" -Uri "https://api.github.com/repos/$Repo/releases"
	Write-Host "release $Tag created"
}

foreach ($asset in $assets) {
	foreach ($old in $release.assets) {
		if ($old.name -eq $asset.name) {
			Invoke-RestMethod -Method Delete -Headers $headers -Uri $old.url | Out-Null
			Write-Host "deleted old asset $($asset.name)"
		}
	}

	$uploadUrl = "https://uploads.github.com/repos/$Repo/releases/$($release.id)/assets?name=$($asset.name)"
	$uploadHeaders = $headers.Clone()
	$uploadHeaders["Content-Type"] = "application/octet-stream"

	$result = Invoke-RestMethod -Method Post -Headers $uploadHeaders -InFile $asset.path -Uri $uploadUrl
	Write-Host "uploaded $($result.name) ($($result.size) bytes)"
}

Write-Host "done: $($release.html_url)"
