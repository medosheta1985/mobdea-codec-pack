#requires -Version 5.1
<#
.SYNOPSIS
    Builds the fully bundled, offline Mobdea payload from pinned upstream
    releases and generates the local codecs_manifest.json with real hashes.

.DESCRIPTION
    The resulting installer does not ask the user to download codecs or a
    player. Binaries are fetched only on the build machine, extracted, hashed
    and placed in installer/payload.

    This is intentionally a build-time operation. The installer carries the
    resulting files; the application's updater uses a separately hosted
    manifest later.
#>
[CmdletBinding()]
param(
    [string]$OutputRoot = "",
    [string]$CacheRoot = "",
    [string]$UpdateBaseUrl = "https://github.com/mobdea/mobdea-codec-pack/releases/download/v1.0.0",
    [string]$SevenZip = "C:\Program Files\7-Zip\7z.exe",
    [switch]$ForceDownload
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"
$scriptDirectory = Split-Path -Parent (Resolve-Path $MyInvocation.MyCommand.Path).Path
$root = Split-Path -Parent $scriptDirectory
if (-not $OutputRoot) { $OutputRoot = Join-Path $root "installer\payload" }
if (-not $CacheRoot) { $CacheRoot = Join-Path $root "installer\cache" }

if (-not (Test-Path $SevenZip)) {
    $SevenZip = (Get-Command 7z.exe -ErrorAction SilentlyContinue).Source
}
if (-not $SevenZip) {
    throw "7-Zip is required to extract the upstream archives. Install 7-Zip or pass -SevenZip."
}

New-Item -ItemType Directory -Force -Path $OutputRoot, $CacheRoot | Out-Null

$versions = @{
    Lav       = "0.83"
    MpcVr     = "0.11.1.2636"
    Xy        = "3.2.0.810"
    MediaInfo = "26.10"
    LibMpv    = "20261204"
    YtDlp     = "2026.11.23"
    Icaros    = "3.3.6"
    MadVr     = "0.92.17"
}

$urls = @{
    Lav       = "https://github.com/Nevcairiel/LAVFilters/releases/download/$($versions.Lav)/LAVFilters-$($versions.Lav)-x64.zip"
    MpcVr     = "https://github.com/Aleksoid1978/VideoRenderer/releases/download/0.11.1/MpcVideoRenderer-$($versions.MpcVr).zip"
    Xy        = "https://github.com/pinterf/xy-VSFilter/releases/download/$($versions.Xy)/xyVSFilterSubFilter-pfmod-$($versions.Xy).7z"
    MediaInfo = "https://mediaarea.net/download/binary/mediainfo/$($versions.MediaInfo)/MediaInfo_CLI_$($versions.MediaInfo)_Windows_x64.zip"
    LibMpv    = "https://github.com/shinchiro/mpv-winbuild-cmake/releases/download/20261204/mpv-dev-x86_64-20261204-git-97f1d50712.7z"
    YtDlp     = "https://github.com/yt-dlp/yt-dlp/releases/download/$($versions.YtDlp)/yt-dlp.exe"
    Icaros    = "https://github.com/Xanashi/Icaros/releases/download/v$($versions.Icaros)/Icaros_v$($versions.Icaros).zip"
    MadVr     = "https://madshi.net/madVR.zip"
}

function Download-Asset([string]$Name, [string]$Url) {
    $extension = [System.IO.Path]::GetExtension(([Uri]$Url).AbsolutePath)
    $destination = Join-Path $CacheRoot ("{0}{1}" -f $Name, $extension)
    if ((Test-Path $destination) -and -not $ForceDownload) {
        Write-Host "    cache  $Name" -ForegroundColor DarkGray
        return $destination
    }

    Write-Host "    get    $Name" -ForegroundColor Cyan
    Invoke-WebRequest -Uri $Url -OutFile $destination -UseBasicParsing -TimeoutSec 600
    return $destination
}

function Expand-Asset([string]$Archive, [string]$Destination) {
    Remove-Item $Destination -Recurse -Force -ErrorAction SilentlyContinue
    New-Item -ItemType Directory -Force -Path $Destination | Out-Null
    & $SevenZip x $Archive "-o$Destination" -y | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "7-Zip failed to extract $Archive" }
}

function Copy-Tree([string]$Source, [string]$Destination) {
    New-Item -ItemType Directory -Force -Path $Destination | Out-Null
    Copy-Item (Join-Path $Source "*") $Destination -Recurse -Force
}

function Add-ManifestPackage(
    [string]$Id, [string]$Name, [string]$Version, [string]$Kind,
    [string]$Vendor, [string]$Homepage, [string]$LicenseUrl,
    [string]$Notes, [string[]]$Files, [string[]]$Register)
{
    $fileEntries = @()
    foreach ($relative in $Files) {
        $full = Join-Path $OutputRoot $relative
        if (-not (Test-Path -LiteralPath $full)) { throw "Payload file missing: $relative" }
        $item = Get-Item -LiteralPath $full
        $fileName = Split-Path -Leaf $relative
        $entry = [ordered]@{
            targetPath   = $relative.Replace('/', '\')
            url          = "$UpdateBaseUrl/$Id/$([Uri]::EscapeDataString($fileName))"
            sha256       = (Get-FileHash -LiteralPath $full -Algorithm SHA256).Hash.ToLowerInvariant()
            sizeBytes    = [int64]$item.Length
            architecture = "x64"
            register     = ($Register -contains $relative)
        }
        $fileEntries += $entry
    }

    return [ordered]@{
        id               = $Id
        name             = $Name
        version          = $Version
        kind             = $Kind
        vendor           = $Vendor
        homepage         = $Homepage
        license          = $LicenseUrl
        releaseNotesUrl  = $Homepage
        changelog        = $Notes
        files            = $fileEntries
    }
}

Write-Host ""
Write-Host "  Mobdea offline bundle" -ForegroundColor Cyan
Write-Host "  ====================" -ForegroundColor DarkCyan

# Clean only generated payload content, keeping README/.gitkeep.
foreach ($generated in @("Codecs", "Player", "MediaInfo", "Tools", "licenses", "codecs_manifest.json")) {
    $path = Join-Path $OutputRoot $generated
    if (Test-Path $path) { Remove-Item $path -Recurse -Force }
}

Write-Host "1/7 Downloading pinned upstream releases" -ForegroundColor Cyan
$lavArchive = Download-Asset "lav-$($versions.Lav)-x64" $urls.Lav
$mpcArchive = Download-Asset "mpc-vr-$($versions.MpcVr)" $urls.MpcVr
$xyArchive = Download-Asset "xy-vsfilter-$($versions.Xy)" $urls.Xy
$miArchive = Download-Asset "mediainfo-$($versions.MediaInfo)-x64" $urls.MediaInfo
$mpvArchive = Download-Asset "libmpv-$($versions.LibMpv)-x64" $urls.LibMpv
$ytdlpExe = Download-Asset "yt-dlp-$($versions.YtDlp)" $urls.YtDlp
$icarosArchive = Download-Asset "icaros-$($versions.Icaros)" $urls.Icaros
$madvrArchive = Download-Asset "madvr-$($versions.MadVr)" $urls.MadVr

Write-Host "2/7 Extracting" -ForegroundColor Cyan
$work = Join-Path $CacheRoot "extracted"
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
Expand-Asset $lavArchive (Join-Path $work "lav")
Expand-Asset $mpcArchive (Join-Path $work "mpc")
Expand-Asset $xyArchive (Join-Path $work "xy")
Expand-Asset $miArchive (Join-Path $work "mediainfo")
Expand-Asset $mpvArchive (Join-Path $work "mpv")
Expand-Asset $icarosArchive (Join-Path $work "icaros")
Expand-Asset $madvrArchive (Join-Path $work "madvr")
Copy-Item $ytdlpExe (Join-Path $work "yt-dlp.exe") -Force

Write-Host "3/7 Assembling codecs, player and tools" -ForegroundColor Cyan
$codecRoot = Join-Path $OutputRoot "Codecs\x64"
$thumbRoot = Join-Path $OutputRoot "Codecs\Thumbnails"
$playerRoot = Join-Path $OutputRoot "Player"
$mediaRoot = Join-Path $OutputRoot "MediaInfo"
$toolsRoot = Join-Path $OutputRoot "Tools"
New-Item -ItemType Directory -Force -Path $codecRoot, $thumbRoot, $playerRoot, $mediaRoot, $toolsRoot | Out-Null

# LAV: all runtime DLLs + the three DirectShow filters; skip headers and scripts.
Get-ChildItem (Join-Path $work "lav") -File |
    Where-Object { $_.Extension -in @(".ax", ".dll", ".manifest") } |
    Copy-Item -Destination $codecRoot -Force

# MPC Video Renderer: 64-bit filter only.
Copy-Item (Join-Path $work "mpc\MpcVideoRenderer64.ax") $codecRoot -Force

# xy-VSFilter / XySubFilter: 64-bit only. Both are registerable filters.
Copy-Item (Join-Path $work "xy\x64\VSFilter.dll") $codecRoot -Force
Copy-Item (Join-Path $work "xy\x64\XySubFilter.dll") $codecRoot -Force

# madVR: keep the official portable folder intact; the installer registers the
# 64-bit and 32-bit filters through the appropriate regsvr32.
$madvrRoot = Join-Path $OutputRoot "Codecs\madVR"
Copy-Tree (Join-Path $work "madvr\madVR") $madvrRoot
Get-ChildItem $madvrRoot -File | Where-Object { $_.Name -match '\[debug\]' } | Remove-Item -Force

# Icaros: keep the complete portable app in Tools\Icaros so its configuration
# UI can be opened offline. The 64-bit shell providers are also copied into the
# codec tree for registration by the installer.
Copy-Tree (Join-Path $work "icaros") (Join-Path $toolsRoot "Icaros")
Copy-Item (Join-Path $work "icaros\64-bit\*") $thumbRoot -Recurse -Force

# MediaInfo CLI + its runtime DLL. The app invokes this for Ctrl+I.
Copy-Item (Join-Path $work "mediainfo\MediaInfo.exe") $mediaRoot -Force
if (Test-Path (Join-Path $work "mediainfo\LIBCURL.DLL")) {
    Copy-Item (Join-Path $work "mediainfo\LIBCURL.DLL") $mediaRoot -Force
}

# Native player engine.
Copy-Item (Join-Path $work "mpv\libmpv-2.dll") $playerRoot -Force

# yt-dlp (network stream resolver).
Copy-Item (Join-Path $work "yt-dlp.exe") (Join-Path $toolsRoot "yt-dlp.exe") -Force

Write-Host "4/7 Collecting upstream licenses" -ForegroundColor Cyan
$licenseRoot = Join-Path $OutputRoot "licenses"
New-Item -ItemType Directory -Force -Path $licenseRoot | Out-Null
New-Item -ItemType Directory -Force -Path (Join-Path $licenseRoot "LAV"), (Join-Path $licenseRoot "MPC-Video-Renderer"), (Join-Path $licenseRoot "xy-VSFilter"), (Join-Path $licenseRoot "MediaInfo"), (Join-Path $licenseRoot "Icaros"), (Join-Path $licenseRoot "libmpv"), (Join-Path $licenseRoot "yt-dlp") | Out-Null
Copy-Item (Join-Path $work "lav\COPYING") (Join-Path $licenseRoot "LAV") -Force
Copy-Item (Join-Path $work "lav\README.md") (Join-Path $licenseRoot "LAV") -Force
Copy-Item (Join-Path $work "mpc\LICENSE.txt") (Join-Path $licenseRoot "MPC-Video-Renderer") -Force
Copy-Item (Join-Path $work "mpc\Readme.md") (Join-Path $licenseRoot "MPC-Video-Renderer") -Force
Copy-Item (Join-Path $work "xy\License.txt") (Join-Path $licenseRoot "xy-VSFilter") -Force
Copy-Item (Join-Path $work "mediainfo\LICENSE") (Join-Path $licenseRoot "MediaInfo") -Force
Copy-Item (Join-Path $work "mediainfo\License.html") (Join-Path $licenseRoot "MediaInfo") -Force
Copy-Item (Join-Path $work "icaros\Licenses\*") (Join-Path $licenseRoot "Icaros") -Recurse -Force
New-Item -ItemType Directory -Force -Path (Join-Path $licenseRoot "madVR") | Out-Null
Copy-Item (Join-Path $work "madvr\madVR\license.pdf") (Join-Path $licenseRoot "madVR") -Force
Copy-Item (Join-Path $work "madvr\madVR\readme.txt") (Join-Path $licenseRoot "madVR") -Force
try {
    Invoke-WebRequest "https://raw.githubusercontent.com/mpv-player/mpv/master/Copyright" -OutFile (Join-Path $licenseRoot "libmpv\Copyright.txt") -UseBasicParsing -TimeoutSec 60
    Invoke-WebRequest "https://raw.githubusercontent.com/yt-dlp/yt-dlp/master/LICENSE" -OutFile (Join-Path $licenseRoot "yt-dlp\LICENSE.txt") -UseBasicParsing -TimeoutSec 60
} catch {
    Write-Warning "Could not fetch one of the remote license texts: $($_.Exception.Message)"
}

Write-Host "5/7 Generating the local manifest" -ForegroundColor Cyan
$lavFiles = Get-ChildItem $codecRoot -File |
    Where-Object {
        $_.Name -like 'LAV*.ax' -or
        $_.Name -like 'av*-lav-*' -or
        $_.Name -like 'sw*-lav-*' -or
        $_.Name -in @('IntelQuickSyncDecoder.dll', 'libbluray.dll', 'LAVFilters.Dependencies.manifest')
    } |
    ForEach-Object { "Codecs/x64/$($_.Name)" }
$mpcFiles = @("Codecs/x64/MpcVideoRenderer64.ax")
$xyFiles = @("Codecs/x64/VSFilter.dll", "Codecs/x64/XySubFilter.dll")
$miFiles = @("MediaInfo/MediaInfo.exe", "MediaInfo/LIBCURL.DLL") | Where-Object { Test-Path (Join-Path $OutputRoot $_) }
$mpvFiles = @("Player/libmpv-2.dll")
$ytdlpFiles = @("Tools/yt-dlp.exe")
$icarosFiles = Get-ChildItem $thumbRoot -File | ForEach-Object { "Codecs/Thumbnails/$($_.Name)" }
$madvrFiles = Get-ChildItem $madvrRoot -Recurse -File | ForEach-Object {
    "Codecs/madVR/$($_.FullName.Substring($madvrRoot.Length + 1).Replace('\', '/'))"
}

$packages = @(
    (Add-ManifestPackage "lav-filters" "LAV Filters" $versions.Lav "splitter" "LAV Team" "https://github.com/Nevcairiel/LAVFilters" "GPL-2.0" "LAV Splitter, Video and Audio with all runtime dependencies." $lavFiles @("Codecs/x64/LAVSplitter.ax", "Codecs/x64/LAVVideo.ax", "Codecs/x64/LAVAudio.ax")),
    (Add-ManifestPackage "mpc-video-renderer" "MPC Video Renderer" $versions.MpcVr "renderer" "Aleksoid" "https://github.com/Aleksoid1978/VideoRenderer" "GPL-3.0" "Direct3D 11 video renderer." $mpcFiles @("Codecs/x64/MpcVideoRenderer64.ax")),
    (Add-ManifestPackage "madvr" "madVR" $versions.MadVr "renderer" "madshi" "https://madvr.com/" "Freeware" "Reference-quality DirectShow renderer with HDR tone mapping." $madvrFiles @("Codecs/madVR/madVR.ax", "Codecs/madVR/madVR64.ax")),
    (Add-ManifestPackage "xy-subfilter" "xy-VSFilter / XySubFilter" $versions.Xy "subtitle" "pinterf" "https://github.com/pinterf/xy-VSFilter" "GPL-3.0" "Advanced DirectShow subtitle renderer." $xyFiles @("Codecs/x64/VSFilter.dll", "Codecs/x64/XySubFilter.dll")),
    (Add-ManifestPackage "mediainfo" "MediaInfo" $versions.MediaInfo "utility" "MediaArea" "https://mediaarea.net/en/MediaInfo" "BSD-2-Clause" "Deep metadata inspector." $miFiles @()),
    (Add-ManifestPackage "libmpv" "libmpv player engine" $versions.LibMpv "utility" "mpv" "https://mpv.io/" "LGPL-2.1-or-later" "Native playback core for Mobdea Player." $mpvFiles @()),
    (Add-ManifestPackage "yt-dlp" "yt-dlp" $versions.YtDlp "utility" "yt-dlp" "https://github.com/yt-dlp/yt-dlp" "Unlicense" "Network stream resolver." $ytdlpFiles @()),
    (Add-ManifestPackage "icaros" "Icaros" $versions.Icaros "thumbnailProvider" "Xanashi" "https://github.com/Xanashi/Icaros" "Freeware" "Explorer thumbnail and property handlers." $icarosFiles @("Codecs/Thumbnails/IcarosThumbnailProvider.dll", "Codecs/Thumbnails/IcarosPropertyHandler.dll"))
)

$manifest = [ordered]@{
    schemaVersion         = 1
    channel               = "stable"
    publishedAt           = (Get-Date).ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ")
    managerMinimumVersion = "1.0.0"
    notes                 = "Bundled offline payload generated by scripts/build-offline-bundle.ps1. Update URLs must be replaced before publishing an update channel."
    packages              = $packages
}
$manifestJson = $manifest | ConvertTo-Json -Depth 12
[System.IO.File]::WriteAllText(
    (Join-Path $OutputRoot "codecs_manifest.json"),
    $manifestJson,
    [System.Text.UTF8Encoding]::new($false))

Write-Host "6/7 Verifying" -ForegroundColor Cyan
foreach ($package in $packages) {
    foreach ($file in $package.files) {
        $full = Join-Path $OutputRoot $file.targetPath
        $hash = (Get-FileHash -LiteralPath $full -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($hash -ne $file.sha256) { throw "Hash verification failed: $($file.targetPath)" }
    }
}

Write-Host "7/7 Payload ready" -ForegroundColor Green
$total = (Get-ChildItem $OutputRoot -Recurse -File | Measure-Object Length -Sum).Sum
"  Files : $((Get-ChildItem $OutputRoot -Recurse -File).Count)"
"  Size  : $([math]::Round($total / 1MB, 1)) MB uncompressed"
"  Root  : $OutputRoot"
"  Next  : run scripts\build.ps1 -SkipRuntimePrerequisite to compile the All-in-One installer."

