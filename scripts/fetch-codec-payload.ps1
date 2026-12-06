#requires -Version 5.1
<#
.SYNOPSIS
    Downloads and verifies a codec manifest into installer/payload.
.DESCRIPTION
    This script never bypasses a hash mismatch. The example manifest uses
    example.invalid URLs and must be replaced with a real release manifest
    before it can produce a payload.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$ManifestPath,
    [string]$OutputRoot = (Join-Path (Split-Path -Parent $PSScriptRoot) "installer\payload"),
    [string[]]$Package,
    [switch]$Force
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"

$manifestPath = (Resolve-Path $ManifestPath).Path
$manifest = Get-Content $manifestPath -Raw | ConvertFrom-Json
$outputRoot = [System.IO.Path]::GetFullPath($OutputRoot)
New-Item -ItemType Directory -Force -Path $outputRoot | Out-Null

function Get-SafeTarget([string]$root, [string]$relative) {
    $rootFull = [System.IO.Path]::GetFullPath($root).TrimEnd('\') + '\'
    $target = [System.IO.Path]::GetFullPath((Join-Path $rootFull $relative.Replace('/', '\')))
    if (-not $target.StartsWith($rootFull, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Manifest target escapes payload root: $relative"
    }
    return $target
}

$packages = @($manifest.packages)
if ($Package) {
    $wanted = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    $Package | ForEach-Object { [void]$wanted.Add($_) }
    $packages = $packages | Where-Object { $wanted.Contains($_.id) }
}
if (-not $packages) { throw "No matching packages in manifest." }

$downloaded = 0
$skipped = 0
foreach ($pkg in $packages) {
    Write-Host ""
    Write-Host "  $($pkg.name) $($pkg.version)" -ForegroundColor Cyan
    foreach ($file in @($pkg.files)) {
        $target = Get-SafeTarget $outputRoot $file.targetPath
        $directory = Split-Path -Parent $target
        New-Item -ItemType Directory -Force -Path $directory | Out-Null

        if ((Test-Path $target) -and -not $Force) {
            $existing = (Get-FileHash $target -Algorithm SHA256).Hash.ToLowerInvariant()
            if ($existing -eq $file.sha256.ToLowerInvariant() -and
                (Get-Item $target).Length -eq [int64]$file.sizeBytes) {
                Write-Host "    skip   $($file.targetPath)" -ForegroundColor DarkGray
                $skipped++
                continue
            }
            throw "Existing file does not match manifest: $target (use -Force to replace)"
        }

        if ($file.url -match 'example\.invalid') {
            throw "The manifest still contains placeholder URLs. Build a real manifest before fetching the payload."
        }

        $temp = "$target.download"
        try {
            Invoke-WebRequest -Uri $file.url -OutFile $temp -UseBasicParsing
            $actual = (Get-FileHash $temp -Algorithm SHA256).Hash.ToLowerInvariant()
            $length = (Get-Item $temp).Length
            if ($actual -ne $file.sha256.ToLowerInvariant()) {
                throw "SHA-256 mismatch for $($file.targetPath). Expected $($file.sha256), got $actual."
            }
            if ($length -ne [int64]$file.sizeBytes) {
                throw "Size mismatch for $($file.targetPath)."
            }
            Move-Item $temp $target -Force
            Write-Host "    ok     $($file.targetPath)  ($([math]::Round($length/1MB, 1)) MB)" -ForegroundColor Green
            $downloaded++
        }
        finally {
            if (Test-Path $temp) { Remove-Item $temp -Force -ErrorAction SilentlyContinue }
        }
    }
}

Copy-Item $manifestPath (Join-Path $outputRoot "codecs_manifest.json") -Force
Write-Host ""
Write-Host "  Downloaded $downloaded file(s), skipped $skipped." -ForegroundColor Green
Write-Host "  Payload root: $outputRoot" -ForegroundColor DarkGray
Write-Host "  Review every upstream license before distributing these binaries." -ForegroundColor Yellow

