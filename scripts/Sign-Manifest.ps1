#requires -Version 5.1
<#
.SYNOPSIS
    Produces a detached base64 RSA/SHA-256 signature beside a manifest.
.DESCRIPTION
    Mobdea fetches codecs_manifest.json and codecs_manifest.json.sig and verifies
    the signature over the exact manifest bytes before deserializing it.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$ManifestPath,
    [Parameter(Mandatory = $true)]
    [string]$PrivateKeyPath,
    [string]$SignaturePath
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root "tools\Mobdea.Signing"
if (-not $SignaturePath) { $SignaturePath = "$ManifestPath.sig" }

& dotnet run --project $project -c Release -- sign `
    --manifest $ManifestPath --key $PrivateKeyPath --signature $SignaturePath
if ($LASTEXITCODE -ne 0) { throw "Signing failed with exit code $LASTEXITCODE." }

Write-Host "Signature: $SignaturePath"
