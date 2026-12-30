# FLAC-Downloader for macOS

This experimental macOS port of FLAC-Downloader 1.19.4 uses Avalonia and .NET 10, with the existing C# library and the pinned native Sockseek 3.0.5 executable.

## Build

Install the .NET 10 SDK and run from the repository root:

```sh
./scripts/Build-Mac.sh
open dist/macos-arm64/FLAC-Downloader.app
```

For Intel Macs, run `./scripts/Build-Mac.sh x64`. The script checks the upstream archive SHA-256, packages a self-contained app, and applies a local ad-hoc signature. Distribution to other Macs requires the usual Developer ID signing and notarization steps.

## Use

Enter your own Soulseek credentials. Import a CSV, paste an artist/title list, or load a Spotify album link. Spotify playlist imports require optional Spotify Web API login. Choose a writable music directory and then select a quality and concurrency setting. Use only recordings you are entitled to download and share. Automatic retries begin only after a manually started download session, and Stop disarms them.

Settings and import caches live in `~/Library/Application Support/FLAC-Downloader`. Passwords are held in memory and temporary private engine configuration files only. Active work can be cancelled with Stop. Close the app normally to stop the engine.

The initial port includes import, queue filtering and selected-track actions, live progress and source details, manual and scheduled missing-track retries, library repair preview and application, header and full decoder checks, Finder reveal, album availability, missing export, and diagnostics. The Windows remembered-password and file-recycle interfaces and dedicated retry review window are not yet ported. It has not been notarized or tested against a real Soulseek account.

## Offline tests

```sh
dotnet run --project macos/Tests/FLAC-Downloader.Mac.Tests.csproj
```

These tests use synthetic local data and never connect to Soulseek.

If the app encounters an unexpected managed exception, it writes a privacy-safe `crash.log` inside the application state directory with the exception type and managed method names.
