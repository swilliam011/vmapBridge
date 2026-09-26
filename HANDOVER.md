# VMap: handover

A living build log. The plan in `docs\VMAP-PLAN.md` (v1.2) is the authority, and this file records what was built against it, any deviations, and what was found.

## Milestones

| M | Name | State | Date |
|---|---|---|---|
| M0 | Skeleton + keyless map | **DONE** (selftest PASS on ofm-liberty and osm) | 26/09/2026 |
| M1 | Data layer and compatibility tests | next | |
| M2 | Read-only project view | | |
| M3 | Pin editing and persistence | | |
| M4 | Areas | | |
| M5 | Paths | | |
| M6 | Images | | |
| M7 | CSV import | | |
| M8 | Export (auto) + capture infrastructure | | |
| M9 | Export (manual snip) | | |
| M10 | Area Search window | | |
| M11 | Prompt Builder | | |
| M12 | Basemap polish, packaging | | |

## M0: what was built

- **Solution.** `VMap.slnx` with `src\VMap` (WPF, net10.0-windows) and `tests\VMap.Tests` (xunit v3 on Microsoft.Testing.Platform). SDK 10.0.401 is pinned by `global.json` (latestFeature roll-forward).
- **Composition root.** `App.xaml.cs` holds the composition root (Microsoft.Extensions.DependencyInjection) and three global exception handlers: Dispatcher, AppDomain and unobserved tasks.
- **Main window.** `Views\MainWindow.xaml` is ported from videoMap xaml:1-728 with the same grid, colours and sizes.
  - Removed: the hint texts ("Drag an image here", the path-node hint) and the three tooltips.
  - Added: a one-line status (`StatusService`) above the DEBUG toggle.
  - The controls are inert until their milestones.
- **Logging.** `LogService` feeds the DEBUG panel (last 2,000 lines) and a daily file, `%LOCALAPPDATA%\VMap\logs\vmap-yyyyMMdd.log`, kept for 14 days. It is also an `ILoggerProvider`.
- **Settings and writes.** `SettingsStore` holds BasemapId, EsriEnabled and LastFolder. `AtomicFile` writes a temp file, then uses Replace, or Move when the target is new.
- **WebView2.** `WebViewFactory` provides one shared environment at `%LOCALAPPDATA%\VMap\WebView2`, with the virtual host `https://vmap.example/` mapped onto `wwwroot`.
  - Map view: accelerator keys, the default context menu and zoom control are off, and ` VMap/1.0` is appended to the user agent.
- **Bridge.** `MapBridge` uses typed `{cmd,id,args}` / `{action,data}` envelopes, a READY queue, request/reply with a 10 s default timeout, and try/catch around every message. Envelope keys are camelCase, and model payloads are serialised with `VMapJson.Options` (PascalCase).
- **Basemap sync.** `MapSync` pushes `setBasemap` on every READY. If the page reports `BASEMAP_STATUS failing`, it switches to the provider's fallback for the session.
- **Page code.**
  - `wwwroot\map.html` has the bootstrap from videoMap map:126-145 (panes, zoom control top-right, maxZoom 22) and the commands setBasemap, stats, whenIdle, fitPoint, fitBounds, getView and setView.
  - `js\vmap-bridge.js` is the envelope, READY, reply and error forwarding, plus `test.post` in selftest mode.
  - `js\basemap.js` handles providers, idle detection and error counting.
- **Libraries.** These are vendored in `wwwroot\lib`, with SHA-256 hashes in `lib\VERSIONS.md`:
  - leaflet 1.9.4
  - maplibre-gl 5.24.0 (**UMD, classic script**; confirmed working)
  - @maplibre/maplibre-gl-leaflet 0.1.4
- **Selftest harness.** `VMap.exe --selftest m0-map --out <dir> [--basemap id]` writes `report.json` and PNGs. `WindowGrab` screenshots the whole window, including the WebView, through PrintWindow with PW_RENDERFULLCONTENT.

## M0: results (26/09/2026)

| Check | ofm-liberty | osm |
|---|---|---|
| READY | 208 ms | 183 ms |
| z2 world | idle 532 ms, 29,480 colours | idle 201 ms, 141 colours (paletted tiles; recorded as a fact) |
| z16 London | idle 958 ms, 33,008 colours | idle 227 ms, 8,845 colours |
| z22 London (capture zoom) | idle 1,020 ms, 2,550 colours | idle 225 ms, 35,765 colours |
| Same picture 700 ms later (every shot) | 0.00% differing pixels | 0.00% differing pixels |
| Hosts contacted | tiles.openfreemap.org only | tile.openstreetmap.org only |
| Settings / layout | pass, 284/1707/569 px | pass |

- **WebGL capture works.** `CapturePreviewAsync` includes the MapLibre canvas, so no `preserveDrawingBuffer` or CDP fallback is needed.
- **The host request filter sees MapLibre's worker requests.** `AddWebResourceRequestedFilter("*", All, All)` counted 79 tile requests. M12-2 can therefore block tiles through `WebResourceRequested`.
- **User's screen.** 2560×1440 at 100% (dpr 1). The map viewport is 1707×1369 CSS px and the editor column 569 px. That fits the old Fetch view of 544×740 px (the editor column minus margins).

## Deviations from the plan

- **The M0 selftest adds a "settled" check.** A second capture 700 ms after `whenIdle` must match the first to within 0.5% of pixels. This check is what caught the fade trap below.
- **The z2 world shot on raster providers** records its colour count as a fact rather than a check. OSM world tiles are 8-bit paletted (about 140 colours). The plan's raster acceptance is the z16 check, which passes.

## Traps found (keep these)

1. **WPF drops `System.IO` from ImplicitUsings**, because it clashes with `Shapes.Path`. A `<Using Include>` in Directory.Build.props is stripped again by the WPF targets. The fix is a `GlobalUsings.cs` per project.
2. **Namespace `VMap.Imaging` shadows `System.Windows.Interop.Imaging`.** Write the interop one fully qualified.
3. **xunit v3 (4.x) on the .NET 10 SDK:** `dotnet test` refuses VSTest mode. `global.json` sets `"test": {"runner": "Microsoft.Testing.Platform"}`, and Microsoft.NET.Test.Sdk and xunit.runner.visualstudio are removed.
4. **`LibraryImport` needs `<AllowUnsafeBlocks>true</AllowUnsafeBlocks>`.**
5. **A Leaflet raster layer is "not loading" before its tiles finish the 200 ms fade-in.** Captures taken then come out washed out. Idle requires `!isLoading()` **and** `tile.active` for every current tile.
6. **MapLibre fades labels (about 300 ms) after `areTilesLoaded()`.** Vector idle also requires that MapLibre's `idle` event has fired after the last `render` event, as well as the forced GL sync (the plugin's 32 ms throttled move sync).

## Open items

- None blocking M1.
