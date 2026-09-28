# VMap

A keyless rebuild of videoMap: pins, areas, paths and images on a map, with a Word "Export Path" document. WPF on .NET 10 (`net10.0-windows`), with a Leaflet map in WebView2. The basemap is OpenFreeMap (no API key), and OpenStreetMap is the fallback.

- **Plan (authority):** `docs\VMAP-PLAN.md`
- **Build log and state:** `HANDOVER.md`
- **Project data:** each `X.xlsx` keeps its data in `X_data\` beside it (`areas.json`, `paths.json`, `lookedat.txt`, `images\`, `_backups\`).
- **App files:** `%LOCALAPPDATA%\VMap\` holds `settings.json`, `logs\` and `WebView2\`.

## Build and run

```
dotnet build VMap.slnx
dotnet test
src\VMap\bin\Debug\net10.0-windows\VMap.exe
```

## Selftests

```
VMap.exe --selftest <scenario> --out <dir> [--project <xlsx>] [--basemap <id>] [--culture <name>]
```

Writes `report.json` and screenshots to `<dir>`. Exit code: 0 pass, 1 fail, 2 crash. Scenarios: `m0-map`, `m2-view`, `m3-edit`. Working copies of the frozen fixtures: `tools\New-VMapSandbox.ps1 -Fixture TH|CH|BOE -Name <run>`.

Basemap ids are listed in `src\VMap\wwwroot\config\basemaps.json`: `ofm-liberty` (default), `ofm-bright`, `ofm-positron`, `osm` and `esri-imagery` (opt-in).

## Android companion

The read-only Android companion loads local XLSX files, displays pins/paths, switches score/year colours, shows foreground location and fetches small thumbnails only when a pin is opened. See [Android installation, mobile export and build instructions](docs/ANDROID.md). `tools/Build-VMapAndroid.ps1` creates the signed APK; `tools/Export-VMapMobile.cmd` exports desktop paths into a separate single-file mobile workbook.
