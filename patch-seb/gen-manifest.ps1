param(
	[string]$SupportedSEB = '3.10.2.920'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path

function Get-Sha256($bytes)
{
	$sha = [System.Security.Cryptography.SHA256]::Create()
	try
	{
		return ([BitConverter]::ToString($sha.ComputeHash($bytes))).Replace('-', '').ToLowerInvariant()
	}
	finally
	{
		$sha.Dispose()
	}
}

$sections = [ordered]@{}

foreach ($arch in @('x64', 'x86'))
{
	$dir = Join-Path (Join-Path $root 'Resources') $arch
	$files = [ordered]@{}

	foreach ($file in Get-ChildItem $dir -File)
	{
		$bytes = [System.IO.File]::ReadAllBytes($file.FullName)
		$files[$file.Name] = [ordered]@{ sha256 = Get-Sha256 $bytes; size = $bytes.Length }
	}

	$sections[$arch] = $files
}

$manifest = [ordered]@{
	supportedSEB   = $SupportedSEB
	payloadVersion = $SupportedSEB
	files          = $sections
}

$out = Join-Path $root 'manifest.json'
ConvertTo-Json -InputObject $manifest -Depth 6 | Set-Content -Path $out -Encoding ASCII
Write-Output "Wrote $out"
Get-Content $out
