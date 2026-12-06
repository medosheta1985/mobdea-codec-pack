# Bundled components

The All-in-One setup is assembled by `scripts/build-offline-bundle.ps1`. It
downloads pinned upstream releases, extracts the x64 runtime files, records their
real SHA-256 hashes in `installer/payload/codecs_manifest.json`, and embeds them in
both the portable ZIP and the Inno package.

| Package id | Component | Version | Files | Installed destination |
|---|---|---|---:|---|
| `lav-filters` | LAV Splitter / Video / Audio + runtime DLLs | 0.83 | 12 | `Codecs\x64` |
| `mpc-video-renderer` | MPC Video Renderer | 0.11.1.2636 | 1 | `Codecs\x64` |
| `madvr` | madVR portable tree | 0.92.17 | 42 | `Codecs\madVR` |
| `xy-subfilter` | xy-VSFilter + XySubFilter | 3.2.0.810 | 2 | `Codecs\x64` |
| `mediainfo` | MediaInfo CLI | 26.10 | 2 | `MediaInfo` |
| `libmpv` | libmpv player engine | shinchiro 2026-12-04 | 1 | `Player` |
| `yt-dlp` | yt-dlp | 2026.11.23 | 1 | `Tools` |
| `icaros` | Icaros shell providers | 3.3.6 | 8 | `Codecs\Thumbnails` |
| — | Icaros portable configuration | 3.3.6 | — | `Tools\Icaros` |
| — | .NET 8 Desktop Runtime | 8.0.34 | — | installed only if missing |

## Registration performed by Inno Setup

- LAVSplitter.ax, LAVVideo.ax, LAVAudio.ax (x64)
- MpcVideoRenderer64.ax (x64)
- madVR.ax (32-bit via `SysWOW64\regsvr32`) and madVR64.ax (x64)
- VSFilter.dll and XySubFilter.dll (x64)
- IcarosThumbnailProvider.dll and IcarosPropertyHandler.dll (x64)

The filter binaries and their dependent DLLs are never downloaded by the end
user. Explorer thumbnails can be refined further from **Codec Manager → Open
Icaros settings**, because Windows caches shell extension choices per file type.

## Update URL note

The bundled `codecs_manifest.json` uses the future Mobdea release path as its
file URLs. The setup itself never consults those URLs. Before publishing an
online update channel, host the exact per-file artifacts at your own HTTPS
location and regenerate/sign that manifest.

## Source and licensing

Every package retains its upstream license. See
[THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md) and the installed
`licenses` folder. madVR is bundled unmodified from `https://madshi.net/madVR.zip`;
review its license before commercial redistribution. LAV, MPC Video Renderer
and xy-VSFilter are GPL components; Icaros includes FFmpeg LGPL dependencies.
