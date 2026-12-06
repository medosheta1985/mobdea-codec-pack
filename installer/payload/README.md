# Codec payload

Binaries are intentionally **not committed** to this repository. Codec projects
carry different redistribution licenses and must be fetched from their upstream
publishers.

Build an offline payload from a verified manifest:

```powershell
pwsh -File scripts/fetch-codec-payload.ps1 `
  -ManifestPath .\codecs_manifest.json `
  -OutputRoot .\installer\payload
```

The script downloads every HTTPS file, checks its byte count and SHA-256, and
fails closed. Once the payload exists, `scripts/build.ps1` packages it and the
Inno Setup script registers the standard DirectShow binaries after installation.

Review `THIRD-PARTY-NOTICES.md` and every upstream license before shipping
binaries. madVR in particular is not redistributed by Mobdea; fetch it from its
official source and honor its terms.
