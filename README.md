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
- a mission panel in the PAK Tool with the minimap, objectives, monuments and burial provisions of the selected mission
- `EMP Tool` for the Kingdom Map file `Pharaoh2.emp`:
  - lists and edits the cities and region names: name, position, city type, route number and cost, the resources a city sells and buys, and the demand for each
  - lists and edits the routes of each of the 40 slots and the slot headers
  - shows the objects and routes on the game's own Kingdom Map picture when `Data\Empire.sg3` is near the file
  - changes only the bytes of the edited fields, so a file that was not edited is saved byte for byte
- `Text Tool` for viewing and editing TXT / ENG text resources in a chosen encoding
- `BIK Player` for Bink videos: folder thumbnails, timeline seeking, checkpoint-based seeking and audio
- AVI / MP4 export from BIK files
- the window size and pane layout are saved between runs

## Download

Ready-to-run builds are attached to every [release](https://github.com/mandel99/Pharaoh_Game_Tools/releases). Each push to `master` also leaves builds in the artifacts of its [Actions run](https://github.com/mandel99/Pharaoh_Game_Tools/actions).

- Windows: unzip `PharaohGameTools-win-x64` and run `PharaohGameTools.exe`
- Linux: unzip `PharaohGameTools-linux-x64` and run `./PharaohGameTools`
- macOS (Apple Silicon): unzip `PharaohGameTools-osx-arm64` and run `./PharaohGameTools`. The build is not signed, so you may need to allow it under System Settings → Privacy & Security first.

The builds are self-contained, so the target machine does not need .NET. An Actions artifact loses the executable flag on Linux and macOS: run `chmod +x PharaohGameTools` once after unzipping it. The release zips keep the flag.

## Screenshots

### SG3 Tool

The Senet House from `Pharaoh_General.sg3`. The preview plays the building's animation over its base sprite.

![SG3 Tool with the file list, the image records of Pharaoh_General.sg3 and an animated preview of the Senet House](docs/screenshots/sg3-tool.png)

### Text Tool

`Pharaoh_Text.eng` opened as editable text.

![Text Tool with Pharaoh_Text.eng loaded in the editor](docs/screenshots/text-tool.png)

### PAK Tool

The missions stored in `mission1.pak`, with The Cedars of Lebanon selected. The panel on the right shows the map, the objectives and the monuments of the selected mission. A mission file holds no picture of its map, so the minimap is drawn from the terrain and the buildings of the mission, in the colours of the game's own minimap.

![PAK Tool listing the missions of mission1.pak, with the minimap, the objectives and the monuments of The Cedars of Lebanon in the panel on the right](docs/screenshots/pak-tool.png)

### EMP Tool

`Pharaoh2.emp` with Byblos selected. The mission editor loads the Kingdom Map from this file when the map is reset. The list holds the objects of the map, the middle shows them on the game's own picture from `Data\Empire.sg3`, and the panel on the right edits the selected city. A file opened away from the game folder is drawn on a plain map.

![EMP Tool listing the cities of Pharaoh2.emp, with Byblos marked on the Kingdom Map and its name, position, type, route and trade in the panel on the right](docs/screenshots/emp-tool.png)

### Bik Player

A video opened from a folder of BIK files. The other videos in the folder are shown as previews below it.

![Bik Player showing a frame of middle_kingdom_big.bik above the folder previews](docs/screenshots/bik-player.png)

## Project layout

- `PharaohGameTools.Desktop`: the Avalonia application
- `PharaohGameTools`: shared code for archives, decoders and exporters. It uses no OS-specific APIs.
- `tests/PharaohGameTools.Core.Tests`: checks for the SG3/555 reader, pixel codec, saving, grouping and animation detection, the mission preview and the empire file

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

- runs on pushes to `master`, on tags like `v1.0.0`, on pull requests, and on manual start
- builds the solution and runs the core tests
- publishes self-contained single-file builds for `win-x64`, `linux-x64` and `osx-arm64`, and uploads them as workflow artifacts
- for tags, creates a GitHub Release with a zip for each platform

To make a release:

```bash
git tag v1.0.0
```

```bash
git push origin v1.0.0
```

## Audio in the BIK Player

- Windows: plays through the built-in Windows multimedia API (MCI)
- Linux: uses the first of these players found on `PATH`: `pw-play`, `paplay`, `aplay` or `ffplay`
- macOS: uses `afplay`

Without a player, videos still play, just without sound.

## Keyboard shortcuts

- `Ctrl+O`: open a file in the active tool
- `Ctrl+S`: save the active file
- `Ctrl+Shift+S`: save all files in the SG3 tool
- `Shift`+click a column header in the SG3 tool to sort by a second column

## Linux notes

File dialogs use the desktop portal (xdg-desktop-portal) or GTK 3. Most desktops ship one of these.

## Credits

The SG3 layout, the draw rules and the image group names follow the [LostTomb](https://github.com/mandel99/LostTomb) project. So do the reading of mission files and the layout of the empire file.
