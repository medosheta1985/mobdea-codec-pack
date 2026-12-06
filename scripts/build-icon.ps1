#requires -Version 5.1
<#
.SYNOPSIS
    Regenerates assets/icons/mobdea.ico and the 512px brand PNG from the
    Mobdea vector identity.
#>
[CmdletBinding()]
param(
    [string]$Python = "python"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    if (-not (Test-Path "assets/icons/mobdea.svg")) {
        throw "assets/icons/mobdea.svg is missing."
    }

    $pythonCommand = Get-Command $Python -ErrorAction Stop
    & $pythonCommand.Source -c "import PIL" 2>$null
    if ($LASTEXITCODE -ne 0) {
        throw "Pillow is required: $Python -m pip install Pillow"
    }

    & $pythonCommand.Source "tools/render_icon.py" `
        --output "assets/icons/mobdea.ico" `
        --png "assets/branding/mobdea-512.png"
    if ($LASTEXITCODE -ne 0) { throw "Icon rendering failed." }

    $ico = Get-Item "assets/icons/mobdea.ico"
    Write-Host ("Generated {0} ({1:N0} bytes)" -f $ico.FullName, $ico.Length) -ForegroundColor Green
}
finally {
    Pop-Location
}
