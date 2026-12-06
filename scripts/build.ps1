#requires -Version 5.1
<#
.SYNOPSIS
    Builds, tests, publishes and packages Mobdea Codec Pack.
.EXAMPLE
    pwsh -File scripts/build.ps1 -Version 1.0.1
.EXAMPLE
    pwsh -File scripts/build.ps1 -SkipTests -SkipInstaller
#>
[CmdletBinding()]
param(
    [string]$Version = "1.0.0",
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",
    [switch]$SkipTests,
    [switch]$SkipInstaller,
    [switch]$SkipIcon,
    [switch]$SkipRuntimePrerequisite,
    [switch]$SelfContained
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"

$root = Split-Path -Parent $PSScriptRoot
$artifacts = Join-Path $root "artifacts"
$publishRoot = Join-Path $artifacts "publish"
$appPublish = Join-Path $publishRoot "app"
$dist = Join-Path $artifacts "dist"
$solution = Join-Path $root "Mobdea.CodecPack.sln"
$runtimeInstaller = Join-Path $root "installer\prereqs\windowsdesktop-runtime-8.0-win-x64.exe"

function Write-Step([string]$Text) {
    Write-Host ""
    Write-Host "  $Text" -ForegroundColor Cyan
    Write-Host ("  " + ("-" * $Text.Length)) -ForegroundColor DarkCyan
}

function Invoke-DotNet {
    param([string[]]$Arguments)
    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet $($Arguments -join ' ') failed with exit code $LASTEXITCODE."
    }
}

Write-Host @"
  __  __  ____  ____  ____  _____  _
 |  \/  |/ __ \| __ )|  _ \| ____|/ \
 | |\/| | |  | |  _ \| | | |  _| / _ \
 | |  | | |__| | |_) | |_| | |__/ ___ \
 |_|  |_|\____/|____/|____/|____/_/   \_\
        CODEC PACK  -  BUILD PIPELINE
"@ -ForegroundColor Cyan

Push-Location $root
try {
    if (-not $SkipIcon) {
        Write-Step "Rendering the Mobdea identity"
        $python = Get-Command python -ErrorAction SilentlyContinue
        $pythonHasPillow = $false
        if ($python) {
            & $python.Source -c "import PIL" 2>$null
            $pythonHasPillow = ($LASTEXITCODE -eq 0)
        }
        if ($pythonHasPillow) {
            & $python.Source "tools/render_icon.py" --output "assets/icons/mobdea.ico" --png "assets/branding/mobdea-512.png"
            if ($LASTEXITCODE -ne 0) { throw "Icon rendering failed." }
        } else {
            if (-not (Test-Path "assets/icons/mobdea.ico")) {
                throw "Python with Pillow is required to generate the icon (or check in assets/icons/mobdea.ico)."
            }
            Write-Host "  Python/Pillow not available; using checked-in icon." -ForegroundColor Yellow
        }
    }

    Write-Step "Restoring the solution"
    Invoke-DotNet @("restore", $solution)

    Write-Step "Building ($Configuration)"
    Invoke-DotNet @("build", $solution, "-c", $Configuration, "--no-restore", "-p:Version=$Version")

    if (-not $SkipTests) {
        Write-Step "Running core tests"
        Invoke-DotNet @("test", "tests/Mobdea.Core.Tests/Mobdea.Core.Tests.csproj", "-c", $Configuration,
            "-p:Platform=x64", "--no-build", "--logger", "console;verbosity=minimal")
    }

    Write-Step "Publishing the manager and helpers"
    Remove-Item $publishRoot -Recurse -Force -ErrorAction SilentlyContinue
    New-Item -ItemType Directory -Force -Path $appPublish | Out-Null

    $commonPublish = @(
        "-c", $Configuration,
        "-r", $Runtime,
        "-p:Version=$Version",
        "-p:Platform=x64",
        "-p:DebugType=None",
        "-p:DebugSymbols=false",
        "-o", $appPublish
    )
    if ($SelfContained) {
        $commonPublish += "--self-contained"
        $commonPublish += "true"
    } else {
        $commonPublish += "--self-contained"
        $commonPublish += "false"
    }

    Invoke-DotNet (@("publish", "src/Mobdea.App/Mobdea.App.csproj") + $commonPublish)
    Invoke-DotNet (@("publish", "src/Mobdea.Elevated/Mobdea.Elevated.csproj") + $commonPublish)
    Invoke-DotNet (@("publish", "src/Mobdea.Updater/Mobdea.Updater.csproj") + $commonPublish)

    # Shared manifest docs and licensing always ship with the app.
    $manifestTarget = Join-Path $appPublish "Manifest"
    New-Item -ItemType Directory -Force -Path $manifestTarget | Out-Null
    Copy-Item "installer/manifest/codecs_manifest.example.json" $manifestTarget -Force
    if (Test-Path "installer/manifest/manifest_public_key.pem") {
        Copy-Item "installer/manifest/manifest_public_key.pem" $manifestTarget -Force
    }
    Copy-Item "THIRD-PARTY-NOTICES.md" $appPublish -Force
    Copy-Item "README.md" $appPublish -Force

    # Include the verified offline payload when it exists. This makes both the
    # portable ZIP and the Inno package genuinely self-contained.
    if (Test-Path "installer/payload/codecs_manifest.json") {
        foreach ($directory in @("Codecs", "Player", "MediaInfo", "Tools", "licenses")) {
            $source = Join-Path "installer/payload" $directory
            if (Test-Path $source) {
                Copy-Item $source $appPublish -Recurse -Force
            }
        }
        $payloadTarget = Join-Path $appPublish "payload"
        New-Item -ItemType Directory -Force -Path $payloadTarget | Out-Null
        Copy-Item "installer/payload/codecs_manifest.json" $payloadTarget -Force
        Write-Host "  Bundled offline payload included." -ForegroundColor Green
    } else {
        Write-Host "  No offline payload found; building the online installer shell." -ForegroundColor Yellow
    }

    # Portable archive is useful for users who do not want an installer.
    Write-Step "Creating portable archive"
    $portable = Join-Path $dist "Mobdea_Codec_Pack_Portable_$Version.zip"
    New-Item -ItemType Directory -Force -Path $dist | Out-Null
    if (Test-Path $portable) { Remove-Item $portable -Force }
    Compress-Archive -Path (Join-Path $appPublish "*") -DestinationPath $portable -CompressionLevel Optimal

    if (-not $SkipRuntimePrerequisite -and -not $SelfContained) {
        if (-not (Test-Path $runtimeInstaller)) {
            Write-Step "Downloading .NET 8 Desktop Runtime for offline setup"
            New-Item -ItemType Directory -Force -Path (Split-Path $runtimeInstaller) | Out-Null
            $url = "https://aka.ms/dotnet/8.0/windowsdesktop-runtime-win-x64.exe"
            Invoke-WebRequest -Uri $url -OutFile $runtimeInstaller -UseBasicParsing
        }
        Write-Host "  Runtime prerequisite: $runtimeInstaller" -ForegroundColor DarkGray
    }

    if (-not $SkipInstaller) {
        Write-Step "Compiling the Inno Setup package"
        $isccCandidates = @(
            "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
            "C:\Program Files\Inno Setup 6\ISCC.exe",
            (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe")
        )
        $iscc = $isccCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
        if (-not $iscc) {
            throw "Inno Setup 6 was not found. Install it with: winget install JRSoftware.InnoSetup --exact"
        }

        & $iscc "/DMyAppVersion=$Version" "/Qp" "installer/MobdeaCodecPack.iss"
        if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed with exit code $LASTEXITCODE." }

        $setup = Join-Path $dist "Mobdea_Codec_Pack_Setup.exe"
        if (-not (Test-Path $setup)) { throw "Installer output not found at $setup." }
        $hash = (Get-FileHash $setup -Algorithm SHA256).Hash.ToLowerInvariant()
        Set-Content -Path (Join-Path $dist "Mobdea_Codec_Pack_Setup.exe.sha256") -Value "$hash  Mobdea_Codec_Pack_Setup.exe" -Encoding ascii
        Write-Host "  Setup SHA-256: $hash" -ForegroundColor Green
    }

    Write-Step "Build complete"
    Write-Host "  Publish : $appPublish"
    Write-Host "  Dist    : $dist"
    Get-ChildItem $dist -File | Select-Object Name, @{ Name = "MB"; Expression = { "{0:N1}" -f ($_.Length / 1MB) } } | Format-Table -AutoSize
}
finally {
    Pop-Location
}



