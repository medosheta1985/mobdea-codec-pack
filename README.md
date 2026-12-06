# Ù…Ø¨Ø¯Ø¹ â€” Mobdea Codec Pack

A modern Windows codec manager, DirectShow configurator and native player shell
inspired by the reliability of K-Lite Codec Pack + MPC-HC, rebuilt with a dark
glassmorphic WPF interface, bilingual Arabic/English layout and a verified delta
codec updater.

> **Status:** fully bundled All-in-One release. The current installer carries
> LAV Filters, MPC Video Renderer, madVR, xy-VSFilter, Icaros, MediaInfo, libmpv,
> yt-dlp and the .NET Desktop Runtime. The user does not download any codec or
> player engine separately. Binaries remain outside Git and are assembled by a
> pinned, hash-generating build script.

## Download

- **Installer:** [Mobdea_Codec_Pack_Setup.exe](https://github.com/medosheta1985/mobdea-codec-pack/releases/latest/download/Mobdea_Codec_Pack_Setup.exe)
- **Portable ZIP:** [Mobdea_Codec_Pack_Portable_1.0.0.zip](https://github.com/medosheta1985/mobdea-codec-pack/releases/latest/download/Mobdea_Codec_Pack_Portable_1.0.0.zip)
- **Release page:** [v1.0.0](https://github.com/medosheta1985/mobdea-codec-pack/releases/tag/v1.0.0)
- **Setup SHA-256:** `286b62f5959f2793bc133f083adb85e0b59dc9f6b173e97ded5c351aabf2e440`

### Installer or source?

The **Release** contains ready-to-install binaries and a portable build. It does
not contain editable source code.

The **repository** contains the full C#/WPF source, installer scripts and build
instructions. Clone it with:

```powershell
git clone https://github.com/medosheta1985/mobdea-codec-pack.git
cd mobdea-codec-pack
```

Or download the source ZIP:

<https://github.com/medosheta1985/mobdea-codec-pack/archive/refs/heads/main.zip>

Codec/player binaries are intentionally not committed. To build the full
All-in-One payload on a fresh machine, run:

```powershell
powershell -ExecutionPolicy Bypass -File scripts/build-offline-bundle.ps1
powershell -ExecutionPolicy Bypass -File scripts/build.ps1 -Version 1.0.0
```

Building requires .NET 8 SDK, Inno Setup 6 and 7-Zip (Python/Pillow only if
regenerating the icon). If the installed program is deleted, the GitHub source
and Release remain available independently.

![Mobdea dashboard](docs/screenshot-dashboard.png)

*Player frame: Big Buck Bunny, Â© Blender Foundation, CC BY 3.0. The screenshot
was produced with the bundled libmpv engine; no media is shipped.*

## What is in the box

| Area | Implementation |
|---|---|
| Manager shell | C# 12 / WPF / .NET 8, frameless custom chrome, RTL/LTR switcher, glass design system |
| Codec Manager | Essential / Standard / Pro / Custom profiles, per-component tree, hardware decoder choice, file associations, Explorer thumbnails, repair |
| Media engine | Bundled LAV Splitter / Video / Audio, MPC Video Renderer, madVR and xy-VSFilter |
| Player | Bundled libmpv engine embedded through a child HWND, auto-hiding glass HUD, playlist, drag & drop, network URLs, Aâ€“B loop, frame stepping, audio/subtitle delay, MediaInfo inspector |
| Updater | Signed JSON manifest, per-file SHA-256, delta-only downloads, staging, backups, rollback, scheduled task agent |
| Elevation | Separate `Mobdea.Elevated.exe` with an operation allowlist and path/registry constraints |
| Packaging | Inno Setup single EXE, bundled offline payload, .NET Desktop Runtime prerequisite, Arabic/English installer |
| Identity | SVG source, multi-resolution ICO renderer, Windows assets |

## Requirements

- Windows 10 1809+ or Windows 11, x64.
- .NET 8 Desktop Runtime for running framework-dependent builds (the setup can
  install it offline).
- Visual Studio 2022 / .NET 8 SDK only if you build from source.
- Inno Setup 6 only if you build the installer.
- Python 3 + Pillow only to regenerate the icon; the checked-in ICO is enough
  for normal builds.

## Quick start (from source)

```powershell
dotnet restore Mobdea.CodecPack.sln
dotnet build Mobdea.CodecPack.sln -c Debug
dotnet run --project src/Mobdea.App
```

Open a file directly (also used by the per-user file association):

```powershell
dotnet run --project src/Mobdea.App -- --page Player --open "D:\media\sample.mkv"
```

The app starts in Arabic by default. Use the globe button to switch to English.

### Bundled components

The release package is self-contained. Versions are pinned in
`scripts/build-offline-bundle.ps1`:

| Component | Version | Role |
|---|---|---|
| LAV Filters | 0.83 x64 | DirectShow splitter, video and audio decoders |
| MPC Video Renderer | 0.11.1.2636 | D3D11 video renderer |
| madVR | 0.92.17 | Reference DirectShow renderer (32/64-bit) |
| xy-VSFilter / XySubFilter | 3.2.0.810 | Advanced subtitle renderer |
| Icaros | 3.3.6 | Explorer thumbnail and property handlers |
| MediaInfo | 26.10 | Deep file inspector for Ctrl+I |
| libmpv | 2026-12-04 build | Built-in player engine |
| yt-dlp | 2026.11.23 | Network stream resolver |
| .NET Desktop Runtime | 8.0.34 | App runtime, installed by setup if absent |

A source checkout alone does not contain the binaries. To recreate the exact
All-in-One payload on the build machine, run the offline bundle script below.
The installed app never downloads them at first run. See
[BUNDLED_COMPONENTS.md](docs/BUNDLED_COMPONENTS.md) for file counts, registration
details and license notes.

### Player gestures

- Windowed mode uses a persistent docked control bar below the video. It never
  overlaps subtitles and does not auto-hide in windowed mode.
- Click the volume track at any point (or drag it) to set the volume directly.
- Fullscreen hides both toolbars and fills the monitor; move the pointer over
  the video (or press **Tab**) to reveal the bottom controls, and touch the top
  edge for the compact top toolbar.
- Fullscreen toggling only changes the window bounds/topmost state. It does not
  replace `WindowChrome`, toggle `ResizeMode`, or recreate the libmpv host.
- **Space** or a **single click on the video** toggles play/pause.
- **Toolbar Stop** button (and the bottom-bar stop button) ends playback.
- **Double-click the video**, **Alt+Enter**, **F11**, or the toolbar fullscreen
  button enters/exits a true monitor-sized fullscreen that covers the taskbar.
- **Click anywhere on the progress bar** to jump there; dragging still works.
- **Mouse wheel over the video or the HUD** raises/lowers the volume.
- `Esc` leaves fullscreen. Arrow keys seek ±5 s, Shift+Arrow ±30 s.
- The floating HUD is an owned, non-topmost overlay. It closes when Mobdea is
  minimized, hidden, or another application takes the foreground. See the
  [HUD runtime checklist](docs/HUD_QA_CHECKLIST.md).
- Subtitles are raised automatically while the bottom HUD is visible and animate
  back to the preferred `sub-pos` when it hides. `PlayerSubtitlePosition`
  (0â€“100, default 100) in `settings.json` is preserved; subtitle delay is never
  touched by the HUD animation.
- Fullscreen toggles are debounced. The libmpv context is reused for the same
  video host; if the host is recreated, the current position, play state,
  volume, speed, delays and A/B loop are restored.
- `libmpv-2.dll` is resolved from `Player\`, the application directory, or the
  `MOBDIA_MPV_LIBRARY` / `MOBDIA_PLAYER_ENGINE` environment variable.
- Resume positions are stored in
  `%LOCALAPPDATA%\MobdeaCodecPack\playback_history.json`; saves happen every five
  seconds while playing, on pause, on close and before engine teardown.
- **New player window** opens an independent shell, player and libmpv engine.
  **Mute other player windows** is available in the same toolbar for side-by-side
  playback. See
  [the multi-window test guide](docs/PLAYBACK_HISTORY_MULTIWINDOW.md).

## Build the All-in-One installer

The build machine prepares the binary payload once, then compiles the app and
installer:

```powershell
# 1) Download pinned upstream releases, hash them and build installer/payload
powershell -ExecutionPolicy Bypass -File scripts/build-offline-bundle.ps1

# 2) Build and test the app, portable ZIP and single installer
powershell -ExecutionPolicy Bypass -File scripts/build.ps1 -Version 1.0.0
```

Outputs (current build):

- `artifacts/publish/app/` â€” manager, helpers, codecs, player, tools, licenses.
- `artifacts/dist/Mobdea_Codec_Pack_Portable_1.0.0.zip` â€” 129.9 MB.
- `artifacts/dist/Mobdea_Codec_Pack_Setup.exe` â€” 163.3 MB.
- `artifacts/dist/Mobdea_Codec_Pack_Setup.exe.sha256`.

Useful switches:

```powershell
# Quick UI iteration, no installer
powershell -ExecutionPolicy Bypass -File scripts/build.ps1 -SkipInstaller -SkipRuntimePrerequisite
```

The current package is built and verified with Inno Setup 6.7.3. The setup
registers LAV, MPC Video Renderer, madVR and xy-VSFilter immediately; it also
copies libmpv, MediaInfo, yt-dlp and Icaros. No runtime internet access is
required for playback.

### Offline payload details

`scripts/build-offline-bundle.ps1` pins exact upstream versions, downloads them,
extracts x64 artifacts, copies licenses, generates SHA-256/size metadata and
writes `installer/payload/codecs_manifest.json`. `build.ps1` then embeds that
payload into both the portable ZIP and the Inno package.

No binary is committed to Git. The checked-in example manifest still uses
`example.invalid` URLs for online updates; the offline payload manifest is
generated from actual files. Replace the update base URL in the offline script
before hosting a public update channel.

## Update channel

The default endpoint is a placeholder:

```
https://raw.githubusercontent.com/mobdea/mobdea-codec-pack/main/codecs_manifest.json
```

Host your own manifest over HTTPS and change the endpoint in **Codec Updates** or
**Settings**. The updater:

1. Fetches the manifest as raw bytes (size-limited, HTTPS-only).
2. Optionally verifies a detached `codecs_manifest.json.sig` (RSA-3072,
   SHA-256, PKCS#1 v1.5) before deserializing.
3. Validates schema, target paths, registration extensions, sizes and hashes.
4. Downloads only files whose local hash/size differ.
5. Streams each file through SHA-256, re-verifies, stages, then replaces with a
   backup and registers DirectShow filters through the elevated helper.
6. Rolls back files if a later operation fails.

Generate a key pair and sign a manifest:

```powershell
powershell -ExecutionPolicy Bypass -File scripts/New-SigningKey.ps1
powershell -ExecutionPolicy Bypass -File scripts/Sign-Manifest.ps1 `
  -ManifestPath .\codecs_manifest.json `
  -PrivateKeyPath "$HOME\.mobdea\manifest_private_key.pem"
```

Then enable **Require signed manifest** and install
`installer/manifest/manifest_public_key.pem`. Never commit the private key.

## Icon

`assets/icons/mobdea.svg` is the vector source. The ICO is generated with:

```powershell
powershell -ExecutionPolicy Bypass -File scripts/build-icon.ps1
```

The renderer writes 16, 24, 32, 48, 64, 128 and 256 px entries plus a 512 px
brand PNG. It requires Python 3 with Pillow. The checked-in ICO is generated and
builds do not need Python.

## Security model

- The UI runs as `asInvoker`. UAC is requested only through
  `Mobdea.Elevated.exe`.
- The elevated helper only allows file destinations under the install root,
  filter registration from `.ax`/`.dll`, allowlisted registry roots, audio
  service restarts and the `Mobdea\CodecAutoUpdate` task.
- Manifest-controlled paths are resolved with `SafePath.CombineUnderRoot`; path
  traversal and absolute paths fail closed.
- Codec updates are restricted to `Codecs`, `Player`, `MediaInfo` and `Tools`.
  A manifest cannot replace `Mobdea.exe`.
- All downloads require HTTPS and a matching SHA-256. Redirects to HTTP are
  rejected.
- `regsvr32` is invoked directly, never through an interpolated shell command.
- File associations are registered per user as an available handler. Mobdea
  never bypasses the Windows 10/11 default-app consent UX.

## Repository layout

```
Mobdea.CodecPack.sln
Directory.Build.props
src/
  Mobdea.App/            WPF shell, views, view models, localization, HUD
  Mobdea.Core/           codec catalog, manifests, updater, elevation, GPU, MediaInfo, libmpv interop
  Mobdea.Elevated/       constrained UAC helper
  Mobdea.Updater/        scheduled-task updater agent
tests/
  Mobdea.Core.Tests/     21 unit tests for versions, paths, manifests, parsing
installer/
  MobdeaCodecPack.iss    Inno Setup 6 package
  manifest/              example manifest + schema; public key goes here
  payload/               fetched binaries (ignored by git)
tools/
  render_icon.py         SVG-equivalent ICO renderer
  Mobdea.Signing/        RSA key generation, detached signing, verification
scripts/
  build.ps1                    restore â†’ test â†’ publish â†’ bundle â†’ zip â†’ Inno
  build-offline-bundle.ps1     pinned upstream download â†’ verified payload
  build-icon.ps1
  fetch-codec-payload.ps1
  New-SigningKey.ps1
  Sign-Manifest.ps1
  Update-ManifestHashes.ps1
assets/
  icons/mobdea.svg       vector identity
  icons/mobdea.ico       generated 16â€“256 px icon
  branding/mobdea-512.png
docs/
  ARCHITECTURE.md
  BUNDLED_COMPONENTS.md
  screenshot-*.png
```

## Tests

```powershell
dotnet test tests/Mobdea.Core.Tests/Mobdea.Core.Tests.csproj
```

The suite covers semantic version ordering, path traversal rejection, manifest
validation (HTTPS, hashes, duplicate targets, unsafe register extensions),
profile integrity and MediaInfo JSON parsing.

## Known boundaries

- The All-in-One binaries are assembled at build time and are not committed to
  Git because their licenses differ. The setup itself is fully self-contained.
- The binary bundle is x64 for the actual DirectShow filters. Legacy 32-bit
  third-party players are not registered by this release; Mobdea itself and
  Explorer are x64. madVR includes both 32/64-bit files.
- Icaros thumbnails can be activated further through **Open Icaros settings**;
  its providers and configuration UI are bundled, but Windows Explorer caches
  may need a refresh/restart.
- madVR is freeware and distributed unmodified under its upstream license. Review
  it before commercial redistribution.
- Windows protects default-app choices; the manager registers capabilities and
  opens the OS picker rather than changing `UserChoice` by force.
- DirectShow filter replacement can be blocked by a process that has the DLL
  loaded. The updater returns an explicit failure and rolls back; close player
  processes or reboot, then retry.
- The default online manifest URL is a placeholder; the bundled offline install
  does not depend on it. Replace it before publishing an update channel.

## License

Mobdea application source: use and modify for your own product. Third-party
binaries retain their licenses. See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

