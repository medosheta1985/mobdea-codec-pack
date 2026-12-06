# Mobdea Codec Pack — Architecture

## 1. Product shape

Mobdea is a **manager** and a **player**, not a reimplementation of LAV or mpv.
The manager owns policy, installation, repair and updates. The codec and renderer
projects remain upstream binaries. The player uses libmpv as its playback engine
and a DirectShow graph is configured for third-party applications.

```
┌──────────────────────────────────────────────────────────────┐
│ Mobdea.App (WPF, asInvoker)                                   │
│  Shell · Dashboard · Codec Manager · Player · Updates · Tools │
│  Settings · AR/EN localization · glass design system          │
└───────────────┬───────────────────────────────┬──────────────┘
                │ managed services              │ HWND child
┌───────────────▼──────────────┐      ┌──────────▼──────────────┐
│ Mobdea.Core                  │      │ libmpv-2.dll            │
│ catalog · manifest · updater │      │ D3D11 renderer          │
│ GPU · LAV config · MediaInfo │      └─────────────────────────┘
│ libmpv interop · associations│
└───────┬──────────────────────┘
        │ allowlisted JSON request
┌───────▼──────────────────────┐      ┌─────────────────────────┐
│ Mobdea.Elevated (requireAdmin)│      │ Mobdea.Updater (task)   │
│ copy/replace/regsvr32/registry│      │ daily silent policy     │
└──────────────────────────────┘      └─────────────────────────┘
```

## 2. Projects

### `Mobdea.Core`
Platform logic with no WPF dependency.

- **Models** — catalog, manifest, installed state, GPU, update, settings, elevated operations.
- **Infrastructure** — `AppPaths`, atomic JSON store, safe path joins, SHA-256, process runner, log, tolerant semantic versions.
- **Services**
  - `CodecCatalog` and `FileAssociationCatalog`: static product truth.
  - `CodecManifestService`: HTTPS fetch, optional detached RSA verification, schema/path/hash validation, last-known-good cache.
  - `CodecUpdaterService`: delta work set, streamed downloads, re-hash, elevated swap, backup/rollback, state update.
  - `CodecInstallService`: profile/component selection → manifest packages.
  - `ElevationService` / `ElevatedOperationExecutor`: UAC boundary and operation allowlist.
  - `FilterRegistrationService`: DirectShow CLSID registration inspection and `regsvr32` operations.
  - `LavVideoConfigurator`: per-user LAV Video `HWAccel` policy.
  - `GpuDetectionService`: display-class registry adapter discovery and decoder capability policy.
  - `FileAssociationService` / `ThumbnailProviderService`: per-user capabilities, ProgId and Icaros handler.
  - `MediaInfoService`: CLI-preferred metadata extraction with native DLL fallback.
  - `DirectShowDiagnosticsService`: read-only checks and explicit repair actions.
  - `InstallationStateSeeder`: verifies the bundled `payload/codecs_manifest.json`
    against installed files and seeds per-file state on first run.
  - `UpdateSchedulerService`: Task Scheduler `Mobdea\CodecAutoUpdate`.
- **Playback**
  - `MpvNative`: explicitly resolved libmpv client API, no process-wide load failure.
  - `MpvPlaybackEngine`: HWND embedding, event loop, properties, controls, screenshots.

### `Mobdea.App`
WPF presentation and composition.

- `App` creates paths, log, settings, state, services, localization and the shell.
- `ShellViewModel` owns navigation and child view models. Navigation is data-templated.
- Views are compiled XAML; no third-party UI library. This keeps deployment small and makes RTL mirroring native.
- `PlayerView` hosts `MpvVideoHost` (an `HwndHost`) and a separate top-level `Popup` for the glass HUD. The popup avoids WPF airspace: native video cannot be covered by WPF content within the same HWND.
- `MpvVideoHost` creates a `static` child window and resizes it on `OnWindowPositionChanged`.
- The HUD tracks the cursor via `GetCursorPos` because libmpv's child window swallows mouse messages.

### `Mobdea.Elevated`
WinExe with `requireAdministrator`. It reads one JSON request, executes only
allowlisted operations, and writes a JSON result. It never accepts arbitrary
shell commands.

### `Mobdea.Updater`
Console agent for Task Scheduler. `--silent` applies updates only when policy is
`SilentBackground` (or `--force` is passed by an operator). Exit codes are
documented in `Program.cs` (0 up-to-date/success, 2 available, 3 check failed,
4 apply failed, 5 unexpected).

## 3. Data and paths

| Data | Location | Writer |
|---|---|---|
| Settings, logs, staging, backups | `%LOCALAPPDATA%\Mobdea\CodecPack` | user |
| Installation/completion state | same data root, `installation-state.json` | app after elevated success |
| Manifest cache | `...\cache\codecs_manifest.json` | app after validation only |
| Codecs | `<install>\Codecs` | elevated helper |
| libmpv | `<install>\Player\libmpv-2.dll` | Inno Setup / updater |
| MediaInfo | `<install>\MediaInfo` | Inno Setup / updater |
| Tools, Icaros config, yt-dlp | `<install>\Tools` | Inno Setup / updater |
| Offline manifest | `<install>\payload\codecs_manifest.json` | Inno Setup |
| Signing public key | `<install>\Manifest\manifest_public_key.pem` | installer |

`AppPaths` supports a portable layout by passing an install/data root; the app
does not assume Program Files. Portable mode is detected by `portable.flag` or a
non-ProgramFiles install root.

## 4. Installation flow

### 4.1 Bundled All-in-One path

`scripts/build-offline-bundle.ps1` pins and downloads upstream releases,
extracts x64 runtime files, copies licenses and produces:

- `Codecs\x64` (LAV, MPC Video Renderer, xy-VSFilter)
- `Codecs\madVR` (official portable madVR tree)
- `Codecs\Thumbnails` (Icaros providers and dependencies)
- `Player\libmpv-2.dll`
- `MediaInfo\MediaInfo.exe`
- `Tools\yt-dlp.exe`, `Tools\Icaros`
- `payload\codecs_manifest.json` with real SHA-256/size data

`build.ps1` merges that payload into the published app, so the portable ZIP and
the Inno EXE are both offline. At install time the elevated installer registers
the bundled DirectShow filters. On first launch
`InstallationStateSeeder` hashes the installed files against the local manifest
and seeds eight package records so the manager and updater agree with reality.
No codec/player download occurs at first run.

### 4.2 Managed install/update path

1. User chooses a profile and components.
2. Manager resolves a manifest (live or last verified cache).
3. `CodecUpdaterService` computes work by comparing each manifest file's
   SHA-256/size with installed state and the file on disk.
4. Missing/changed files are downloaded to a unique staging directory. Each is
   hashed while streaming, then re-hashed from disk.
5. An elevated request is built:
   - unregister currently registered changed filters,
   - `File.Replace` old files with backups (or copy new files),
   - `regsvr32 /s` new filters,
   - all destinations constrained under the install root.
6. On failure, the helper stops; the app sends a rollback request restoring
   backups, deleting newly created files and re-registering old filters.
7. Installation state records per-file SHA-256 and registration status.

DirectShow `.ax` filters remain loaded by any process that has opened them.
Replacement fails explicitly rather than pretending success. A future enhancement
is `MOVEFILE_DELAY_UNTIL_REBOOT` staging with a reboot-required result.

## 5. Update and trust model

The updater treats the manifest as hostile input.

- HTTPS only; loopback HTTP is allowed solely for local development.
- 4 MiB manifest cap, 16 KiB signature cap.
- Optional detached RSA-3072/SHA-256/PKCS#1 signature verified over the exact
  response bytes before JSON parsing.
- Schema version and manager minimum version checks.
- Duplicate package ids/targets rejected.
- Target paths reject rooted, traversal and invalid-character inputs.
- Registration allowed only for `.ax`/`.dll`.
- Downloads limited to 1.5 GB per file and must finish on HTTPS.
- Work destinations restricted to `Codecs`, `Player`, `MediaInfo`, `Tools`;
  `Mobdea.exe`, helpers and manifests cannot be replaced by a codec update.
- Staging is on the user profile; helpers read from it and write only under the
  install root.

This design limits a compromised mirror to codec files with a valid hash and,
when enabled, a valid signature. It does not make upstream code trustworthy:
manifest signing keys and hosted binaries are your supply chain.

## 6. Elevation boundary

`Mobdea.Elevated` exposes a tiny operation language:

- `copy-file`, `replace-file`, `delete-file`
- `register-filter`, `unregister-filter`
- `set-registry`, `delete-registry-key`
- `restart-service` (Audiosrv, AudioEndpointBuilder, ShellHWDetection)
- `create-update-task`, `delete-update-task`
- `clear-thumbnail-cache`

No `run`, no shell, no arbitrary service. Registry keys are allowlisted to
Mobdea/LAV/RegisteredApplications roots. Destinations must be under the install
root. The helper is launched through `runas`; a declined UAC prompt is surfaced
as `1223` to the manager.

## 7. GPU and LAV policy

The display class registry is read under
`HKLM\SYSTEM\CurrentControlSet\Control\Class\{4d36e968-…}`. Adapter name, PCI
vendor, driver version and `qwMemorySize` are parsed. Software/remote adapters
are filtered out. The service derives supported modes and recommends D3D11
native on Windows 10+.

LAV Video is configured through the documented per-user
`HKCU\Software\LAV\Video\HWAccel` DWORD. Mobdea deliberately does not write LAV's
private `HWAccelCodec` bitmask, to avoid corrupting future LAV versions.

## 8. Player

libmpv is loaded explicitly with `NativeLibrary.TryLoad`. Every export is
resolved to a delegate. This means a missing/wrong-architecture DLL produces a
managed, user-facing error rather than a process crash at startup.

- `wid` is set before `mpv_initialize`.
- D3D11 GPU context; hardware decode policy mirrors the selected LAV path.
- Events are received on a dedicated long-running task.
- WPF never calls native methods from the rendering thread; property changes are
  marshalled through the app dispatcher.
- HUD is a `Popup`, deliberately a separate HWND, so it can sit above the video
  child window. It hides after inactivity while playing and remains available
  when paused.

MediaInfo (CLI preferred) is invoked only for the selected local file. Network
streams return an explicit unavailable message.

## 9. Visual system

- Background `#0B0E14`, glass `rgba(20,26,38,0.75)`, cyan `#00F5D4`,
  violet `#7B2CBF`.
- Display/body fonts are Segoe UI Variable with Segoe UI/Tahoma fallback for
  Arabic.
- Custom `WindowChrome`, DWM dark titlebar/corner attributes, hand-built title
  bar controls, focusable custom button templates.
- All panels use a shared token dictionary; no inline magic colors except
  intentional status tints.
- `FlowDirection` is bound to the localization service, so the entire layout
  mirrors for Arabic. The language switch persists to settings.

## 10. Extension points

- Add a codec: add a `CodecComponentDefinition` + manifest package; no UI code.
- Add a renderer/filter: add a `DirectShowFilterDefinition` for CLSID checks and
  a manifest target path.
- Add a field to the inspector: parse it in `MediaInfoService.Parse`, expose it
  on `MediaInspection`, add the label key to both JSON dictionaries.
- Add a page: `PageKey`, nav item, view, view model, `DataTemplate`.
- Change update channels: manifest `channel` filtering is intentionally left to
  the manifest endpoint. Host `stable` and `beta` at different URLs.

## 11. Production checklist

- [ ] Replace placeholder `mobdea` GitHub URLs and brand marks with your own.
- [ ] Re-run `scripts/build-offline-bundle.ps1` when upstream codec versions change.
- [ ] Signature-test the release payload manifest before hosting updates.
- [ ] Audit every bundled upstream license (including madVR and Icaros).
- [ ] Generate your own RSA signing key pair; store the private key off-repo.
- [ ] Host a real manifest, sign it, enable signature enforcement, and test a
      rollback on a clean VM.
- [ ] Verify every binary's license and redistribution obligations.
- [ ] Code-sign `Mobdea.exe`, helpers and the setup EXE.
- [ ] Test UAC, per-user/per-machine installs and uninstall filter cleanup.
- [ ] Test locked-file update behavior and define a reboot strategy.
- [ ] Run accessibility inspection (Narrator) and high-contrast checks.
- [ ] Add telemetry only with explicit, granular consent.
- [ ] Replace `example.invalid` URLs and the placeholder manifest.
