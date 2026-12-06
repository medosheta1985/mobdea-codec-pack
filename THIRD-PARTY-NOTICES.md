# Third-party notices

Mobdea Codec Pack is an independent shell around third-party media components.
No third-party binary is committed to this repository. The installer can fetch
or bundle binaries only after you verify the upstream license and SHA-256.

| Component | Version bundled | Upstream | Typical license | Redistribution notes |
|---|---|---|---|---|
| LAV Filters | 0.83 x64 | https://github.com/Nevcairiel/LAVFilters | GPL-2.0 | Include source offer and license text. |
| MPC Video Renderer | 0.11.1.2636 | https://github.com/Aleksoid1978/VideoRenderer | GPL-3.0 | Include source offer and license text. |
| madVR | 0.92.17 | https://madvr.com/ | Freeware | Bundled unmodified; review the upstream license PDF before commercial distribution. |
| MediaInfo | 26.10 | https://mediaarea.net/en/MediaInfo | BSD-2-Clause | Include copyright notice. |
| Icaros | 3.3.6 | https://github.com/Xanashi/Icaros | Freeware / FFmpeg dependencies | Keep the upstream notices; thumbnails are optional. |
| mpv / libmpv | shinchiro build 2026-12-04 | https://mpv.io/ | LGPL-2.1-or-later (build dependent) | Provide relinkable LGPL components and license text. |
| yt-dlp | 2026.11.23 | https://github.com/yt-dlp/yt-dlp | Unlicense | Keep upstream notice. |
| xy-VSFilter | 3.2.0.810 | https://github.com/pinterf/xy-VSFilter | GPL-3.0 | Include source offer and license text. |
| .NET 8 Desktop Runtime | 8.0.34 | https://dotnet.microsoft.com/ | MIT | Installed as a prerequisite by setup. |

## Important

- This table is a practical starting point, not legal advice.
- Some components are GPL-licensed. If you distribute a combined installer,
  evaluate your obligations with counsel, including corresponding source and
  any anti-tivoization requirements that may apply.
- Mobdea's own source in this repository is provided as a product scaffold.
  Replace the placeholder brand, URLs and signing keys before public release.
- The current setup bundles the components listed above. Keep the corresponding
  license files in the installed `licenses` folder and upstream source offers.
- Remove copyrighted artwork, names and trademarks that you do not own before
  distributing a fork.

The updater will reject a manifest whose TLS, schema, size or SHA-256 checks
fail. It can additionally require an RSA/SHA-256 signature over the exact
manifest bytes. Enable that before publishing a public update channel.
