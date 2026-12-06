#requires -Version 5.1
<#
.SYNOPSIS
    Creates an RSA-3072 manifest signing key pair.
.DESCRIPTION
    Uses the cross-platform Mobdea.Signing utility so it works on Windows
    PowerShell 5.1 without extra OpenSSL dependencies. Keep the private key
    outside the repository.
#>
[CmdletBinding()]
param(
    [string]$PublicKeyPath = (Join-Path (Split-Path -Parent $PSScriptRoot) "installer\manifest\manifest_public_key.pem"),
    [string]$PrivateKeyPath = (Join-Path ([Environment]::GetFolderPath("UserProfile")) ".mobdea\manifest_private_key.pem"),
    [switch]$Force
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root "tools\Mobdea.Signing"

$arguments = @("run", "--project", $project, "-c", "Release", "--",
    "new-key", "--public", $PublicKeyPath, "--private", $PrivateKeyPath)
if ($Force) { $arguments += "--force" }

& dotnet @arguments
if ($LASTEXITCODE -ne 0) { throw "Key generation failed with exit code $LASTEXITCODE." }

try {
    $acl = Get-Acl $PrivateKeyPath
    $acl.SetAccessRuleProtection($true, $false)
    $rule = New-Object System.Security.AccessControl.FileSystemAccessRule(
        [System.Security.Principal.WindowsIdentity]::GetCurrent().Name,
        "FullControl", "Allow")
    $acl.SetAccessRule($rule)
    Set-Acl $PrivateKeyPath $acl
}
catch {
    Write-Warning "Could not tighten the private key ACL: $($_.Exception.Message)"
}

Write-Host "Public key : $PublicKeyPath"
Write-Host "Private key: $PrivateKeyPath (keep secret, never commit)"
