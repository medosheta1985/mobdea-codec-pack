#requires -Version 5.1
<#
.SYNOPSIS
    Recomputes file sizes and SHA-256 hashes in a manifest from a payload folder.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$ManifestPath,
    [Parameter(Mandatory = $true)]
    [string]$PayloadRoot,
    [string]$OutputPath,
    [string]$DownloadBaseUrl
)

$ErrorActionPreference = "Stop"
$manifestPath = (Resolve-Path $ManifestPath).Path
$payloadRoot = (Resolve-Path $PayloadRoot).Path
if (-not $OutputPath) { $OutputPath = $manifestPath }

$manifest = Get-Content $manifestPath -Raw | ConvertFrom-Json
foreach ($package in $manifest.packages) {
    foreach ($file in $package.files) {
        $relative = $file.targetPath.Replace('/', '\')
        $candidate = Join-Path $payloadRoot $relative
        if (-not (Test-Path $candidate)) {
            throw "Payload file missing for $($package.id): $relative"
        }
        $item = Get-Item $candidate
        $file.sizeBytes = [int64]$item.Length
        $file.sha256 = (Get-FileHash $candidate -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($DownloadBaseUrl) {
            $file.url = ($DownloadBaseUrl.TrimEnd('/') + '/' + $file.targetPath.Replace('\', '/'))
        }
        Write-Host ("  {0,-48} {1,12:N0}  {2}" -f $file.targetPath, $file.sizeBytes, $file.sha256)
    }
}
$manifest.publishedAt = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")
$manifest | ConvertTo-Json -Depth 12 | Set-Content $OutputPath -Encoding utf8
Write-Host "Updated $OutputPath" -ForegroundColor Green
Write-Host "Sign it with scripts\Sign-Manifest.ps1 before publishing." -ForegroundColor Yellow

