# Pharaoh Game Tools

Tools for the data files of Pharaoh. The app is built with [Avalonia](https://avaloniaui.net/), so it runs on Windows, Linux and macOS.

## Features

- `SG3 Tool` for browsing and editing `.sg3` / `.555` archives:
  - reads the native SG3 layout: the group table, bitmap records and image records, including version 0xD6+ files
  - decodes raw, run-length (RLE) and isometric images, then encodes them again when saved
  - groups images by bitmap and by image group, and names tags from the known image group lists
  - detects animations: building animations shown over their base sprite, water tiles, walkers by facing direction, and plain sequences
  - preview with zoom, sprite metadata, offsets and animation playback
  - replaces images from PNG, BMP, JPEG, GIF or WebP files
  - batch export and import of PNG files
- `PAK Tool` for opening, browsing, exporting and importing mission files
- `Text Tool` for viewing and editing TXT / ENG text resources in a chosen encoding
- `BIK Player` for Bink videos: folder thumbnails, timeline seeking, checkpoint-based seeking and audio
- AVI / MP4 export from BIK files
- the window size and pane layout are saved between runs

## Screenshots

These screenshots come from the earlier WinUI version. The Avalonia UI uses the same layout.

### SG3 Tool

![SG3 Tool](docs/screenshots/sg3-tool.png)

### Text Tool

![Text Tool](docs/screenshots/text-tool.png)

### PAK Tool

![PAK Tool](docs/screenshots/pak-tool.png)

### Bik Player

![Bik Player](docs/screenshots/bik-player.png)

## Project layout

- `PharaohGameTools.Desktop`: the Avalonia application
- `PharaohGameTools`: shared code for archives, decoders and exporters. It uses no OS-specific APIs.
- `tests/PharaohGameTools.Core.Tests`: checks for the SG3/555 reader, pixel codec, saving, grouping and animation detection

## Build and run

You need the [.NET 9 SDK](https://dotnet.microsoft.com/download).

```bash
dotnet run --project PharaohGameTools.Desktop
```

Run the tests:

```bash
dotnet run --project tests/PharaohGameTools.Core.Tests
```

## Publish

Self-contained single file. The target machine does not need .NET installed. Use `win-x64`, `linux-x64`, `osx-arm64` or `osx-x64` as the runtime:

```bash
dotnet publish PharaohGameTools.Desktop -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -o publish/win-x64
```

## Automatic build

GitHub Actions (`.github/workflows/build.yml`):

- builds the solution and runs the core tests on every push and pull request
- publishes self-contained single-file builds for `win-x64`, `linux-x64` and `osx-arm64`, and uploads them as workflow artifacts
- for tags like `v1.0.0`, creates a GitHub Release and attaches a zip for each platform

## Audio in the BIK Player

- Windows: plays through the built-in Windows multimedia API (MCI)
- Linux: uses the first of these players found on `PATH`: `pw-play`, `paplay`, `aplay` or `ffplay`
- macOS: uses `afplay`

Without a player, videos still play, just without sound.

## Linux notes

File dialogs use the desktop portal (xdg-desktop-portal) or GTK 3. Most desktops ship one of these.
