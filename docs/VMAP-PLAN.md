# VMap: build plan (v1.2, 26/09/2026)

This is the build document for **VMap**, a fresh rebuild of the user's videoMap desktop app. Claude builds VMap from this document one milestone at a time, and verifies each milestone by building and running it.

**Status:** planning complete, and the user's decisions are recorded in §10 (26/09/2026). The .NET 10 SDK (10.0.401) is installed. M0 is next.

**v1.2 changes (the user's answers):**
- **Project data lives beside the xlsx**, in `<name>_data\` (§4.1). The old `images\<HASH8>` store is not read, migrated or written: the old data is unimportant, and only the structures carry over.
- **Fetch Image keeps the original screenshot crop.** The crop deliberately captures several DuckDuckGo thumbnails as an overview.
- M13 (relink and path rename) is dropped.

Sources:
- Four read-only analyst reports: A (core and data), B (editing and images), C (export and windows), D (web layer and tiles). They are kept in `docs\analysis\` as the detailed reference behind this plan.
- Architect spot checks of the original source and data. All of these were read-only.
- An adversarial completeness review against the original source. Its 18 findings are applied in v1.1, and the raw findings are in `docs\analysis\critique.json`.
- A final cross-check of the full A and C reports against this plan, which added rows F-45 to F-53 and K-01.

Notes on the sources:
- The architect saw reports A and C only as summaries, so the A-xx and C-xx IDs in §6 were assigned directly from the source code. **They do not match the numbering inside `analysis\A-core-data.md` and `analysis\C-export-windows.md`.** Always cite by `cs:`/`map:` line, which is the same in both.
- B-xx and D-xx are the analysts' own IDs.

Citation keys:

| Key | File |
|---|---|
| `cs:N` | `videoMap\MainWindow.xaml.cs` line N |
| `xaml:N` | `videoMap\MainWindow.xaml` line N |
| `map:N`, `search:N`, `gen:N` | `bin\Debug\net8.0-windows\map.html`, `searchmap.html` and `generator.html` |

---

## 0. Ground rules for the builder

- **videoMap is read-only, with no exceptions.** Never edit, build, run or launch anything under `C:\Users\swill\source\repos\videoMap`, and never write into its `images\` store.
  - You may copy its three HTML pages into VMap as starting points.
  - `tools\New-VMapSandbox.ps1` may *read* old projects to build test fixtures.
- **Development runs use sandbox projects only** (`VMap\.sandbox\…`). Never open or save the user's real `.xlsx` files during development. Once VMap is published (M12), the user uses it on new projects of their own.
- **Definition of done for a milestone:**
  - `dotnet build` passes with 0 warnings and 0 errors.
  - `dotnet test` is green.
  - The milestone's `--selftest` scenario exits 0.
  - `HANDOVER.md` is updated with what was built, any deviations from this plan, and open items.
  - The work is committed to local git. There is no remote, and nothing is pushed.
- **Port behaviour, not structure.** Every intent comment in the old code explains a behaviour. Reproduce the behaviour, and copy the *why* into a short comment where the behaviour is non-obvious.
- **No on-screen hints.** The user's standing rule: no usage hints, tips, tooltips, placeholder examples, subtitles or "how to" empty-state text. Status and log lines carry facts and errors only. The full list of strings is in Appendix A.

---

## 1. Purpose, scope, non-goals

**Purpose.** VMap is a keyless, modern rebuild of videoMap in `C:\Users\swill\source\repos\VMap`. Its targets:
- **Parity.** Full feature parity with the workflows the user runs today: pins, areas, TL areas, paths, route nodes, images, CSV import, Word export, Area Search and Prompt Builder.
- **Same structures.** The xlsx layout, `areas.json`, `paths.json`, image naming and `lookedat.txt` keep the old formats exactly. Only their **location** changes: each project's data sits in a folder beside its xlsx (§4.1). An old `.xlsx` still opens (its pins load), but none of its old images, areas or paths are looked for.
- **Familiarity.** Same layout, gestures, menus, shortcuts and export output.
- **Replacing CARTO.** The CARTO basemap is replaced with keyless providers.

**Non-goals:**
- No redesign of the UI or the workflows.
- No new data model, database or cloud sync.
- No change to the `.xlsx` or JSON schemas.
- No offline basemap (PMTiles/MBTiles) in this build. The design leaves room for one (§7).
- No Leaflet 2.x and no MapLibre-native rewrite of the map.
- No support for the old `videoMap\…\images\<HASH8>` store: no reading, relinking or migration. This was the user's decision on 26/09/2026: "the old data is unimportant".
- No path renaming.
- No keyed providers (CARTO, Stadia, MapTiler, Thunderforest), and no API keys of any kind.
- No installer. VMap is a Release build launched from a Desktop shortcut, like videoMap.

---

## 2. Key decisions

| # | Topic | Decision | Rationale |
|---|---|---|---|
| 1 | Target framework | `net10.0-windows`, C# 14. **The user must install the .NET 10 SDK** (`winget install Microsoft.DotNet.SDK.10`) before M0. The builder does not install it. | .NET 10 is the current LTS (supported to Nov 2028). The installed .NET 8 and .NET 9 both leave support on 10 Nov 2026, about six weeks from now. |
| 2 | UI stack | WPF with MVVM via **CommunityToolkit.Mvvm 8.4.x** (`[ObservableProperty]`, `[RelayCommand]`, `AsyncRelayCommand`). Code-behind only for WebView2 hosting, OLE drag/drop and key routing. | The XAML look carries over almost unchanged, and the WebView2 WPF control is mature. WinUI 3 would add packaging, Avalonia has no first-party WebView2, and MAUI is overkill. |
| 3 | DI | `Microsoft.Extensions.DependencyInjection` with a `ServiceCollection` built in `App.OnStartup`. No Generic Host. | This is a single-user tool, so this is proportionate. It still gives testable services. |
| 4 | Map library | **Leaflet 1.9.4**, pinned and vendored. | The app depends on Leaflet specifics: circleMarkers, divIcon drag handles, the forced SVG paint-order interleave, panes, `stop()`/`getMaxZoom()`, `L.DomEvent._stopped` and capture-phase right-drag snipping (D §11). Leaflet 2 is still alpha. |
| 5 | Basemap | Default: **OpenFreeMap "liberty"** vector, via vendored MapLibre GL JS and `@maplibre/maplibre-gl-leaflet`. The picker also offers OpenFreeMap "bright" and "positron". Fallback: **OSM Standard** raster. **Esri World Imagery** is listed but switched off unless the user opts in. All are keyless (§7). | Keyless, with no account, no request limit and commercial use allowed. It is crisp at any zoom and DPI, so the z22 export captures stay sharp. OSM gives a raster fallback if OpenFreeMap is down. |
| 6 | Web assets | `src\VMap\wwwroot\` in source, copied to output (`PreserveNewest`), served with `SetVirtualHostNameToFolderMapping("vmap.example", …, DenyCors)` and navigated as `https://vmap.example/…`. All JS, CSS and fonts are vendored under `wwwroot\lib`, with LICENSE files and `VERSIONS.md` (source URL plus SHA-256). There is no CDN or Google Fonts at runtime. | The old pages existed only in `bin\Debug`, loaded Leaflet from unpkg, and used `about:blank` as their origin (so no Referer, no ES modules, no relative URLs). `.example` is a reserved TLD. |
| 7 | WebView2 | Latest stable `Microsoft.Web.WebView2` (≥ 1.0.3967.48). One shared `CoreWebView2Environment` with its user-data folder at `%LOCALAPPDATA%\VMap\WebView2`. On the map view: browser accelerator keys off (no F5/Ctrl+R), default context menu off, zoom control off (no Ctrl+wheel page zoom), and DevTools only in Debug or with `--devtools`. Every WebView handles `ProcessFailed` by logging it, cancelling any pending request or snip, and recreating the view. | This removes the "F5 wipes the map" failure, and the tile HTTP cache survives exe moves. Side effect: overpass-turbo's saved state and DDG settings in the old `videoMap.exe.WebView2` folder do not carry over, so they start fresh once. |
| 8 | Bridge | Typed JSON envelopes in both directions. C#→JS uses `PostWebMessageAsJson({cmd,id?,args})`. JS→C# uses `postMessage({action,data})`, always as an object. Requests carry a reply id. There is a READY handshake, and every message is handled inside try/catch (§5). | This replaces about 30 string-interpolated `ExecuteScriptAsync` calls, the culture-formatted doubles, the window-scanning "puppet" and the crash on any malformed message. |
| 9 | xlsx | **ClosedXML 0.105.0**, the same version videoMap uses. | The output matches the old writer, so the old app reads VMap files unchanged. |
| 10 | docx | **DocumentFormat.OpenXml 3.x**, referenced explicitly at the version ClosedXML 0.105 resolves (do not force a new major). | The same library family and element builders give the same document structure. |
| 11 | Images | WPF imaging (WIC: `BitmapDecoder`, `CroppedBitmap`, `PngBitmapEncoder`, `JpegBitmapEncoder` q80). Drop `System.Drawing.Common`, which is referenced but never used (grep confirms). | No GDI+ and no new dependency. The JPEG and PNG encoders are identical to the old ones, so the export images match. Windows 11 WIC also decodes WebP. |
| 12 | HTTP | One shared `HttpClient` (`SocketsHttpHandler`, automatic decompression). The User-Agent is the WebView2 environment's real browser UA, and the Referer is `https://duckduckgo.com/`. | The old code created a new HttpClient per call and hard-coded a Chrome/124 UA. |
| 13 | Logging | `Microsoft.Extensions.Logging` abstractions with two small in-house sinks. The DEBUG panel sink shows `[HH:mm:ss] msg` and keeps the last 2,000 lines. The file sink writes a daily file at `%LOCALAPPDATA%\VMap\logs\vmap-yyyyMMdd.log` and keeps 14 days. | This keeps the familiar DEBUG panel. It also adds a persistent log. The old log grew without bound and was invoked synchronously through the Dispatcher. |
| 14 | Status line | One line of text above the DEBUG toggle. It shows the latest fact or error ("Saved.", "Save failed: file is locked."). | The old app sent all feedback to a hidden log, so save failures were silent. The user's rule allows a status line that carries only facts and errors. |
| 15 | Settings | `%LOCALAPPDATA%\VMap\settings.json`, holding `BasemapId`, `EsriEnabled` and `LastFolder`. It is written atomically. There is no recent-files UI and no automatic reopen (Q9). | The old app remembered nothing. The file dialogs now start in the last folder used, which is an invisible convenience. |
| 16 | Project data location | **A sidecar folder beside the xlsx:** `<xlsx folder>\<xlsx name>_data\`, holding `areas.json`, `paths.json`, `lookedat.txt` and `images\` (§4.1). There is no global data root and no path hashing. | The user's decision (Q3): a project's images and data live with the project. Two projects in one folder (e.g. `map.xlsx` and `NewMap.xlsx`) get separate sidecars, and the whole project moves or backs up as a unit. |
| 17 | Writes | Atomic writes: a temp file in the same folder, then `File.Replace` (or `File.Move` when the target does not exist yet; see §4.2). On the first write to a project in each session, the project's `.xlsx`, `areas.json` and `paths.json` are backed up. Errors are surfaced. A JSON file that fails to load is never overwritten. VMap never hard-deletes an image; it moves it to `_deleted\`. | Each of these closes a real data-loss path in the old app (§9). |
| 18 | Correctness | `<Nullable>enable</Nullable>` with `<WarningsAsErrors>nullable</WarningsAsErrors>`. No `async void` except event handlers, and every one of those is wrapped in try/catch. Long operations (Fetch All, Export) take a `CancellationToken`, and Export has a re-entrancy guard. Global handlers cover `DispatcherUnhandledException`, `AppDomain.UnhandledException` and `TaskScheduler.UnobservedTaskException`. | The old app had no global exception handler, and its export was an `async void` with no guard. |
| 19 | Numbers | `CultureInfo.InvariantCulture` for all persistence, all bridge traffic and all displayed coordinates. For text the user types, parse invariant first and fall back to the current culture. | The old code parsed and formatted with the current culture, which breaks in comma-decimal locales. |
| 20 | Prompts | Yes/No/Cancel prompts that used body text to explain the buttons become a small `ChoiceDialog` with labelled buttons and no body text: **File / Clipboard / Cancel** and **Manual / Auto / Cancel**. Delete confirmations stay as `MessageBox` with the same text. | It is still a one-click workflow, and there is no explanatory text. |
| 21 | Tests and verification | xUnit v3 for domain and compatibility tests. A built-in `--selftest <scenario>` harness drives the real window, the map and the bridge, writes `report.json` and PNG screenshots, and exits 0 or 1. | This lets the builder verify each milestone by running the app. It follows the pattern of the user's Yvideo `--selftest`. |

---

## 3. Solution layout

```
C:\Users\swill\source\repos\VMap\
  VMap.slnx                      (.NET 10 default solution format)
  Directory.Build.props          (Nullable, WarningsAsErrors=nullable, LangVersion default, TreatWarningsAsErrors for Release)
  .gitignore                     (bin/ obj/ .sandbox/ *.user)
  README.md                      (facts only: what it is, how to build/run, data root)
  HANDOVER.md                    (living build log; milestone status; deviations; traps)
  docs\VMAP-PLAN.md              (this document)
  tools\New-VMapSandbox.ps1      (read-only on sources; see §8 M1)
  src\VMap\VMap.csproj           (net10.0-windows, UseWPF, wwwroot\** CopyToOutputDirectory=PreserveNewest)
    App.xaml(.cs)                composition root, exception handlers, args (--selftest, --project, --out, --basemap, --culture, --devtools)
    Models\                      LocationData, AreaData, AreaCorners, CornerOffset, PathData, Selection, BasemapProvider
    Persistence\                 ProjectLocator, XlsxStore, JsonStore<T> (AreasStore, PathsStore), VMapJson, AtomicFile, BackupService, SettingsStore
    Domain\                      IdAllocator, AreaGeometry, PathGeometry, CsvParser, ExportImageSelector
    Imaging\                     ImageStore, ImageCodec, ImageDownloader, ClipboardImageReader, ThumbnailCache
    Services\                    ProjectService, ImageImportService, ImageFetchService, CsvImportService, DialogService, LogService(+sinks), StatusService
    Map\                         WebViewFactory, MapBridge, MapMessages (records), MapSync, BasemapCatalog
    Export\                      CaptureService, PathExporter, DocxWriter
    ViewModels\                  MainViewModel, EditorViewModel, PinItemViewModel, PathNodeItemViewModel, ImagePanelViewModel
    Views\                       MainWindow.xaml(.cs), ChoiceDialog.xaml, ImageSearchPopup, SearchWindow, PromptBuilderWindow
    SelfTest\                    SelfTestRunner + one scenario class per milestone
    wwwroot\
      map.html                   ported from map:1-1077 (same function names), libs + bridge wired
      js\vmap-bridge.js          envelope, READY, request/reply, error forwarding, command dispatch
      js\basemap.js              provider switching, idle detection, tile-error counting
      search\searchmap.html      ported verbatim (hint strings stripped)
      prompt\generator.html      ported verbatim (hint strings stripped, fonts local)
      prompt\fonts\              Cormorant Garamond + Spectral woff2 (OFL)
      config\basemaps.json
      lib\leaflet\1.9.4\  lib\maplibre-gl\<ver>\  lib\maplibre-gl-leaflet\<ver>\  lib\VERSIONS.md
  tests\VMap.Tests\VMap.Tests.csproj (net10.0-windows, xunit.v3)
    Compat\  Domain\  Imaging\  Export\  (tests that use the old app's real files as format fixtures are read-only, copy inputs to temp, and skip when the source is absent)
```

### Responsibilities

| Class | Responsibility |
|---|---|
| `ProjectLocator` | `DataFolder(xlsxPath)` = `<dir>\<name>_data`, `ImagesFolder` = `…\images`, `BackupsFolder` = `…\_backups` (§4.1). No hashing. |
| `XlsxStore` | Reads and writes pins with the exact old layout (§4.2). Opens shared-read. Tolerant numeric reads. Atomic writes. |
| `JsonStore<T>` (`AreasStore`, `PathsStore`) | Loads and saves `areas.json` and `paths.json` with byte-compatible options (§4.3, §4.4). A store whose file failed to load is marked **poisoned**: saves are refused and the status line shows an error. Detects changes made outside VMap (§4.8). |
| `AtomicFile`, `BackupService` | Atomic replace. Once per project per session, copies the three data files to `<name>_data\_backups\<yyyyMMdd-HHmmss>\` and keeps the last 20 sets. The backups travel with the project. |
| `SettingsStore` | `settings.json` and command-line overrides (never persisted). |
| `ProjectService` | Owns the open `Project` (xlsx path, data folder, Pins, Areas, Paths). Handles open, new and CSV-new. Handles every structural edit: add, delete and move for pins, areas, paths and nodes. Routes saves: pin → xlsx, area → areas.json, node → paths.json. Raises `Changed(kind)`. |
| `IdAllocator` | Pins `max+1` (numeric). Areas `A{n}`. Paths `P{n}`. Nodes `PN{n}`, project-wide. Takes the max over the data **and** over image file names in the folder (§9 F-25). |
| `AreaGeometry` | One implementation of the corners and point-in-area test, used by C#, and mirrored in JS. Has the legacy-size rule (§4.3). |
| `PathGeometry` | `OffsetCoordinate` (random bearing, equirectangular) and nearest segment (only as a fallback when JS sends no `segIndex`). |
| `CsvParser`, `CsvImportService` | RFC 4180 parsing and header-name mapping. The two import modes (§6 A-12..A-15). |
| `ImageStore` | Per-project index `id → sorted file list`, parsed with a strict regex. First image, save-square, move-to-`_deleted`, copy node images, `lookedat.txt`. |
| `ImageCodec` | Decode (bytes, file, stream, EXIF orientation). Square crop at source pixels. PNG and JPEG encode. Thumbnail decode (64 px). `LoadSquareCrop(256)`. |
| `ImageDownloader` | HTTP, HTTPS and `data:` (base64 or percent-encoded) → bytes. Case-insensitive schemes. Shared client. |
| `ClipboardImageReader` | Reads the clipboard in this order: `PNG` stream, then file drop list, then DIB/Bitmap (flattened to Bgr32), then a URL in text. |
| `ImageImportService` | Drop, paste and URL handling. The target ID is captured **at the gesture**, not when the image arrives. |
| `ImageFetchService` | DuckDuckGo Fetch Image and Fetch All Missing (§6 B-10, B-11). |
| `ThumbnailCache` | Async, frozen, cached 64-px thumbnails, invalidated by `ImageStore` writes. |
| `WebViewFactory` | Shared environment, virtual host, and the per-view settings from decision 7. On the map view it appends ` VMap/1.0` to the User-Agent. |
| `MapBridge` | Typed send and request/reply. Queues commands until READY. Dispatches incoming actions to `MainViewModel` handlers. Enforces snip gating. Logs `JS_ERROR` and any handler exception. |
| `MapSync` | Pushes the state (basemap, pins, areas, paths, selection, sight, paste latch) on READY and after changes. Never redraws a layer during a drag. |
| `BasemapCatalog` | Loads `config\basemaps.json`. Tracks the active provider and the fallback. |
| `CaptureService` | Fit, idle, capture, crop and snip for the export (§5.5, §7). |
| `ExportImageSelector` | The image-selection rules for the node row, the TL grid and the appendix. |
| `PathExporter` | Orchestrates the export: gathers the data, takes all captures, then writes the document through `DocxWriter`. |
| `DocxWriter` | Ports the old paragraph, table and drawing builders (cs:3260-3534), unchanged apart from comment fixes. |
| `MainViewModel` | Holds the selection state `None \| Pin(id) \| Area(id) \| PathNode(pathId, nodeId)`, the silent auto-save before every switch, the sidebar mode, and all commands. |
| `EditorViewModel` | The nine form fields, a per-field baseline, `IsDirty`, `LoadFrom(item)` and `ApplyTo(item) → Result`. |
| `ImagePanelViewModel` | Mode is `Single`, `AreaGrid`, `TlGrid` or `Empty`, derived purely from the selection. |
| `SelfTestRunner` | Runs a scenario against the real window with a test `DialogService` (auto-answers). Uses a JS test hook (`vmap.test.post(action,data)`) that exists only in `--selftest` mode. Writes `report.json` and PNG screenshots. |

---

## 4. Data contract

**Rule:** the file **structures** are exactly the old ones: xlsx layout, JSON schemas, image naming and `lookedat.txt`. That keeps every rule in the old code meaningful, and the old app's real files serve as test fixtures. The **location** is new (§4.1). VMap never reads or writes the old `images\<HASH8>` store.

### 4.1 Project layout

- **Project** = one `.xlsx` (the pins) plus its **sidecar folder** in the same directory:

  ```
  <dir>\NewMap.xlsx
  <dir>\NewMap_data\
      areas.json
      paths.json
      lookedat.txt
      images\
          {safeId}_{yyyyMMddHHmmss}.png
          _deleted\
      _backups\
          <yyyyMMdd-HHmmss>\
  ```

- **Name rule.** Sidecar = `Path.Combine(Path.GetDirectoryName(xlsx), Path.GetFileNameWithoutExtension(xlsx) + "_data")`. It is computed in `ProjectLocator.DataFolder(xlsxPath)`. There is no hashing, so case and spelling don't matter the way they did.
- **Creation.**
  - **New List** and **CSV → new project** create the xlsx and then the sidecar with its `images\` subfolder straight away. This is what the user asked for: "when a new map is created then the images and other data get stored in that location in a sub folder".
  - Opening an xlsx that has no sidecar (for example an old videoMap project) creates nothing until the first write that needs it: an area, a path, an image or a fetch. Its pins load normally.
- **Consequences.**
  - Renaming or moving the xlsx without its `_data` folder leaves the data behind. This is the user's filesystem concern, and nothing is hidden.
  - A New List saved over an existing xlsx reuses that sidecar (the old app behaved the same way through the hash).
- **Stray files** in the sidecar that don't match the patterns are ignored and never touched.
- **Fixture tooling only.** To find the old folders it copies fixtures from, `tools\New-VMapSandbox.ps1` computes the old key: uppercase hex of the first 4 bytes of SHA-256 over the UTF-8 xlsx path string, exactly as typed (cs:2176). The vectors are `C:\Users\swill\Desktop\churches\NewMap.xlsx` → 53C48337, `…\BOE\NewMap.xlsx` → BE0ED1E3 and `…\Town Halls\NewMap.xlsx` → FBC61DCE. The app itself contains no hash code.

### 4.2 xlsx (the pins)

**Read**
- Open with `FileShare.ReadWrite` into a `MemoryStream`, then `new XLWorkbook(stream)`. This works even while Excel has the file open.
- Use `Worksheet(1)` whatever its name.
- Rows: `RangeUsed()?.RowsUsed().Skip(1)`. A null range means 0 pins; the old app threw an exception here.
- Columns are read **by position**:

  | Column | Field |
  |---|---|
  | 1 | ID (trimmed) |
  | 2 | Title |
  | 3 | Year |
  | 4 | Latitude |
  | 5 | Longitude |
  | 6 | Description |
  | 7 | Info |
  | 8 | Search |
  | 9 | Score |
  | 10 | Sight |
  | 11 | SightLat |
  | 12 | SightLon |

- String columns use `GetValue<string>()`.
- Numeric columns are **tolerant**: a Number gives its value, a Blank gives 0, and Text is parsed invariant, then with the current culture, else 0 plus a warning. The old app used `GetValue<double>()`, where a single bad cell failed the whole load.
- Report load progress 0–100 to the 4-px `ImportProgress` bar.

**Write** (a port of cs:1093-1115)
- Create a new workbook with one sheet, `"Locations"`.
- Header `A1:L1` = `ID, Title, Year, Latitude, Longitude, Description, Info, Search, Score, Sight, SightLat, SightLon`, each bold with fill `#E8FF47`.
- Data rows start at row 2 in list order.
  - A, B, C, F, G, H, I and J are assigned as **strings**, so ID, Year and Score are text cells. A null becomes a blank cell, as ClosedXML does.
  - D, E, K and L are assigned as **doubles**.
- `Columns().AdjustToContents()`, then save.
- The whole file is rewritten on every pin save, as before. The write is atomic, in these steps:
  1. Serialise with `workbook.SaveAs(MemoryStream)`.
  2. Write those bytes to `<name>.vmap-tmp` in the same folder (`FileShare.None`, flushed to disk).
  3. If the target exists, swap it in with `File.Replace(tmp, target, null)`. Otherwise use `File.Move(tmp, target)`; this is the New List and CSV-file case.
  - **Never call `SaveAs(string)` with a non-`.xlsx` path.** ClosedXML picks the package type from the extension and throws for anything but `.xlsx/.xlsm/.xltx/.xltm`.
  - `AtomicFile` applies the same exists/else-Move rule to `areas.json` and `paths.json`.
- If the file is locked, the save fails and the status line shows `Save failed: <file> is locked.`. The in-memory edit is kept and the item stays dirty, so the next save or switch retries.

### 4.3 `areas.json`

- **Serializer.** Reflection-based System.Text.Json with `new JsonSerializerOptions()` defaults. That means:
  - PascalCase names, and case-sensitive reads.
  - Compact output, with nulls written.
  - The default `JavaScriptEncoder`, which gives `\uXXXX` escapes for non-ASCII characters and for `<`, `>`, `&` and `'`.
  - Numbers in shortest round-trip form (for example `8.58306884765625E-05`).
  - UTF-8 without a BOM, and a full rewrite on every save.
- **Property order.** Pin it with `[JsonPropertyOrder]` so the output matches the real files byte for byte. Derived properties come first:

  ```
  [{"SizeMeters":200,"IsTL":false,"Corners":null|{"tl":{"dLat":d,"dLng":d},"tr":{…},"bl":{…}},
    "ID":"A1","Title":"New Area","Year":"2026","Latitude":d,"Longitude":d,
    "Description":null,"Info":null,"Search":null,"Score":"1","Sight":null,
    "SightLat":0,"SightLon":0,"IsRouteNode":false}]
  ```

- **Read tolerance.** Real files come in legacy variants:
  - 4 of the 8 files have no `IsTL` key.
  - 3 have `"Corners":null`.

  Missing keys take their defaults: `SizeMeters` 200, `IsTL` false, `IsRouteNode` false, `Corners` null. Unknown keys are ignored.
- **Semantics.** `Latitude`/`Longitude` is the **bottom-right anchor**. `tl`, `tr` and `bl` are offsets in degrees from that anchor, and the quad can be any shape. The winding is tl, tr, br, bl.
  - When `Corners` is null (or one of its three corners is null), the fallback is a square that extends north and west: `dLat = s/111320`, `dLng = s/(111320·cos lat)`, with cos clamped to ≥ 1e-6.
  - **Legacy size rule, unified:** `s = SizeMeters` if it is > 0; otherwise `max(Score, 1) × 100`. This is the rule JS used to draw the area (map:368-374). C# used 200 (cs:2738), so hit-testing did not always match what was drawn. The M1 test reports whether any real area has `SizeMeters ≤ 0`; none is expected.
- **Load failure.** The store is marked poisoned: a copy goes to backups, the file is never overwritten, and area edits are refused with a status error. The old app loaded an empty list and then saved `[]` over the user's file.

### 4.4 `paths.json`

- **Shape:** `[{"ID":"P1","Title":"New Path","Nodes":[{ID,Title,Year,Latitude,Longitude,Description,Info,Search,Score,Sight,SightLat,SightLon,IsRouteNode}, …]}]`
- Node order is line order.
- The same serializer rules as §4.3 apply. 7 of the 16 real files have no `IsRouteNode` key.
- Real data: 16 files, 208 nodes and 33 route nodes. Every path is titled `"New Path"`.

### 4.5 Images

**Naming**
- Images: `{safeId}_{yyyyMMddHHmmss}.png`, using local time.
- Copies made by Paste Pin: `{safeId}_{yyyyMMddHHmmss}_{NNN}.png`.
- `safeId` is the ID with `Path.GetInvalidFileNameChars()` removed, then `Trim()`.

**Index.** Parse each file name with `^(?<id>.+?)_(?<ts>\d{14})(?:_(?<n>\d{3}))?\.png$` (the extension is case-insensitive) and match `id == safeId` exactly. The old `{id}_*.png` glob could let an ID containing `_` catch files that belong to another ID. Sort ordinally; the **first file is the oldest, and it is the one shown and exported**. The real data has 39 IDs with more than one file.

**Save** (drop, paste, fetch — one ID-bound path)
1. Crop to a square at source pixels, with no resample and no size cap (cs:779-790).
2. Write the PNG.
3. Only then move every *other* file for that ID into `images\_deleted\`. If a name collides there, append `.{n}`.

This ordering fixes two old defects: the old app deleted first (so a failed write lost the image), and Fetch Image never purged (so a re-fetched image was hidden behind the older file). The index only scans the top of `images\`, so it never sees `_deleted\`.

**Removal**
- Delete Image and item deletes move the files into `_deleted\` too. VMap never hard-deletes an image.
- A new item with a reused ID therefore never inherits an old image (see also F-25).

**Other**
- Area and node images use the `A#`, `P#` and `PN#` IDs. None exist in the real data.
- Stray files that don't fit the pattern are ignored.

### 4.6 `lookedat.txt`

- Location: `<name>_data\lookedat.txt`. UTF-8, one ID per line, CRLF, append-only.
- An ID is appended only if it is not already listed.
- It is written on every fetch attempt (success, failure or skip) and read by nothing.
- Keep writing it for parity, and never delete it.

### 4.7 Everything VMap writes

- Under `%LOCALAPPDATA%\VMap\`: `settings.json`, `logs\` and `WebView2\`.
- Beside each xlsx: its `<name>_data\` sidecar (§4.1), including `images\_deleted\` and `_backups\`. Nothing else, anywhere.

### 4.8 External edits

- The xlsx may be edited in Excel while it is open in VMap. Each app rewrites whole files, so one side must lose.
- VMap records the size and SHA-256 of every data file it reads or writes.
- Before each write it checks the file on disk. If the file was changed outside VMap, the write is refused, the status line shows `<file> changed on disk; not saved.`, and the log records the details.
- Reopening the project reloads it.

---

## 5. Map bridge contract

### 5.1 Envelopes

| Direction | Message shape |
|---|---|
| C#→JS | `CoreWebView2.PostWebMessageAsJson({"cmd":"<name>","id":<int or null>,"args":{…}})`, received in `vmap-bridge.js` through `chrome.webview.addEventListener('message')`. |
| JS→C# | `chrome.webview.postMessage({action:"<NAME>", data:{…}})`, always an object. C# reads `WebMessageAsJson`. If the root is a JSON string, C# unwraps it once (as cs:3691-3711 does). |
| Request/reply | A C# command sent with `id` gets exactly one `REPLY {id, ok, result?, error?}`. `MapBridge.RequestAsync` has a default 10 s timeout, after which the request fails with `TimeoutException` and is logged. |
| Ordering | WebView2 delivers messages in order. `MapBridge` queues every command until `READY`. |

**Property casing.**
- Model payloads inside `args` (`LocationData`, `AreaData`, `PathData`) are serialised with **the same default `JsonSerializerOptions` as the data files**: PascalCase, reflection-based, with `Thumbnail` ignored.
- That lets the ported `map.html` keep reading `item.ID`, `item.Latitude`, `area.Corners.tl.dLat`, `path.Nodes` and `node.IsRouteNode` unchanged (map:251-259, 368-381, 691-702, 777, 894).
- Only the envelope keys (`cmd`, `id`, `args`, `action`, `data`) and the argument names of the new commands are camelCase.
- Use ONE shared `VMapJson.Options` for files and bridge models. **Never `JsonSerializerDefaults.Web`**: its camelCase would draw every pin at undefined coordinates.

Every C#→JS argument is a JSON value. There are no interpolated scripts and all numbers are invariant. Each JS→C# message is handled inside its own try/catch, and failures are logged without crashing the app.

**READY.** `map.html` posts `READY` on load, and again on any reload. On every READY, `MapSync.PushAll()` sends the basemap, pins, areas, paths, selection, sight and paste latch. If a snip is pending when READY arrives, the export is cancelled.

### 5.2 JS→C# actions

| Action | Data | Raised by (old ref) | C# handler, effect |
|---|---|---|---|
| READY | `{page:"map", version}` | page load | `MapSync.PushAll` |
| JS_ERROR | `{message, source, line, col}` | `window.onerror` / `unhandledrejection` | Log only |
| REPLY | `{id, ok, result?, error?}` | request answer | Completes the pending task |
| BASEMAP_STATUS | `{id, state:"ok"\|"failing", errors}` | `basemap.js` error counter | Fallback (§7) |
| SELECT | `{id}` | pin mousedown/click (map:895-905) | Auto-save, then select the pin, then `setSelection{pin, recenter:false}`. The old message carried the full item; VMap looks the pin up by ID. **Idempotent:** the page fires SELECT on both mousedown and click, so a SELECT for the pin that is already selected is a no-op. The old app reloaded the form twice per click (F-47). |
| SELECT_AREA | `{id}` | area fill click (map:397-401) | Auto-save, select the area, clear the PinList selection |
| SELECT_PATH | `{pathId, nodeId: string\|null}` | segment click (null, map:723-727); path-pin mousedown (map:826) | Auto-save unless it is the same node. `null` or `""` means the first node. |
| OPEN_GOOGLE | `{kind:"pin"\|"area", id}` | pin menu (map:909), area menu (map:415) | Opens `https://www.google.com/maps/search/?api=1&query={lat},{lng}` with the item's **current** coordinates (invariant, round-trip). The old area menu used a stale closure. |
| NEW_ITEM | `{lat,lng}` | map menu, area menu | `ProjectService.AddPin` (B-24) |
| CREATE_AREA | `{lat,lng}` | same | `AddArea(isTL:false)` (B-29) |
| CREATE_TL_AREA | `{lat,lng}` | same | `AddArea(isTL:true)` (B-30) |
| CREATE_PATH | `{lat,lng}` | same | `AddPath` (B-36) |
| DELETE_AREA | `{id}` | area menu (map:416) | `DeleteArea`, with **no confirm** for parity (Q5) |
| EXTEND_PATH | `{pathId,nodeId}` | end pin of the selected path (map:867) | `ExtendPath` (B-41) |
| DELETE_PATH | `{pathId}` | segment menu (map:743) | `DeletePath`, with no confirm |
| DELETE_PATH_NODE | `{pathId,nodeId}` | pin menu of the selected path (map:869) | `DeleteNode`, with no confirm; ≤ 2 nodes deletes the path |
| INSERT_PATH_NODE | `{pathId,lat,lng,segIndex}` | segment menu (map:731) | Insert at `segIndex+1`. If `segIndex` is absent or invalid, fall back to the nearest segment (cs:1924-1938). |
| INSERT_ROUTE_NODE | `{pathId,lat,lng,segIndex}` | segment menu (map:735) | Same, with `IsRouteNode = true` |
| PASTE_PATH_NODE | `{pathId,lat,lng,segIndex}` | segment menu (map:741; shown only while the paste latch is set) | `PasteNode` (B-47) |
| PATH_NODE_MOVED | `{pathId,nodeId,lat,lng}` | path-pin dragend (map:848-852) | If it is not the current node: auto-save, then select it. Then `MoveNode`: update, save, and mirror the coordinates into the form, re-baselining **only** the coordinate field. |
| AREA_MOVED | `{id,lat,lng,corners:{tl,tr,bl:{dLat,dLng}}}` | corner dragend (map:454-461) | `UpdateAreaCorners`: set the anchor to BR and replace the corners. Same coordinate-only re-baseline. A missing offset reads as 0 (cs:1543). |
| DELETE_SELECTED | `{}` | document keydown Delete, outside inputs (map:160-167) | `DeleteSelected` with confirm (B-50) |
| GET_GPS | `{lat,lng}` | every "Get GPS" | Clipboard `"{lat:0.0000000}, {lng:0.0000000}"` (invariant) |
| SNIP_RESULT | `{status:"ok"\|"auto"\|"cancel", x,y,w,h, dpr, vw, vh}` (CSS px) | `snipFinish` (map:1049-1065) | Completes the pending snip (§5.5). A missing status counts as cancel. |

While a snip is pending, C# drops every action except SNIP_RESULT, REPLY, JS_ERROR and READY. This is parity with cs:139-162. JS also gates its own gestures (§5.5).

### 5.3 C#→JS commands

| Command | Args | Replaces (old) | JS behaviour |
|---|---|---|---|
| setBasemap | `{provider}` (a basemaps.json entry) | tile layer at map:128-132 | Swaps the single base layer. Sets the map `maxZoom` to the provider's value (22). Resets the error counter. |
| setPins | `{pins:[LocationData…], mode:"score"\|"year", minYear, maxYear, fit}` | `addMarkers(json, mode, min, max, fit)` (cs:345) | Same rendering as map:891-917. Re-applies the current selection afterwards. `fit` uses `fitBounds(pins, {padding:[50,50], maxZoom:18})`. |
| setAreas | `{areas:[AreaData…]}` | `addAreas(json)` (cs:1607) | map:356-472; keeps the selection |
| setPaths | `{paths:[PathData…]}` | `addPaths(json)` (cs:1647) | map:677-889; keeps the selection; **deferred while a pin or corner drag is in progress** |
| setSelection | `{kind:"none"\|"pin"\|"area"\|"path", id?, pathId?, nodeId?, recenter}` | `highlightMarker`, `selectMarker` (recentres to `max(zoom,6)`), `highlightArea`, `highlightPath(pathId,nodeId\|null)`, and the inline reset at cs:1188 | Calls the old functions internally, so the styles are unchanged |
| showSight | `{lat,lng}`, or `{}` to clear | `showSight(lat,lng)` with culture-formatted doubles | A 50 m circle, `#f1c40f`, fill 0.5, weight 2, in `sightsPane`. The sight is absent only when **both** values are 0 or either is NaN. |
| setPastePinAvailable | `{available}` | `setPastePinAvailable(true)` | Now also set to `false` on project switch |
| setExportMode | `{on, allowPanZoom}` | none (new) | Hides the sight circle, the context menu and the layers control. Blocks selection, menus and all drags. When `allowPanZoom` is false (auto mode), it also blocks pan and zoom. |
| fitBounds (req) | `{s,w,n,e,pad}` | `__exportFitBounds` | `fitBounds(…, {padding:[pad,pad], animate:false})` |
| fitPoint (req) | `{lat,lng,zoom\|null}` | `__exportFitPoint` / `__exportFitPointMax` | `setView(…, zoom ?? provider.captureZoom, {animate:false})` |
| whenIdle (req) | `{timeoutMs}` | the fixed `Task.Delay(1400)` | Replies `{timedOut, ms}` (§7) |
| getView (req) / setView | `{}` / `{lat,lng,zoom}` | none (new) | Saves and restores the viewport around an export |
| beginSnip | `{label}` | `beginSnip(label)` | Banner with the label, **Auto** and **Cancel Export**. The hint line is dropped. |
| cancelSnip | `{}` | `cancelSnip()` | Idempotent |
| stats (req) | `{}` | none (new) | `{pins, areas, paths, nodes, selection, basemap, tileErrors, pinColors[], areaColors[]}`, for the self-tests |
| test.post | `{action,data}` | none (`--selftest` only) | Posts a synthetic JS→C# action, as a gesture would |

`selectArea` and `selectPath` (map:242, 643) and the `areas[]` array (map:147) are dead in the old page. Do not port them.

### 5.4 The window.vmap capture API

`window.vmap` is declared explicitly. It replaces `MapPuppetScript`, which found the map by scanning `window` (cs:2851-2892). The old approach worked only because of the global `var map`.

### 5.5 Snip protocol (manual export capture)

**States:** `idle → armed → dragging → armed | finished`.

**C# sequence for each node** (a port of cs:3119-3182):
1. `fitPoint(node, captureZoom)`.
2. `whenIdle`.
3. `setSelection{path, pathId, nodeId}`.
4. Create a `TaskCompletionSource` and store it as the pending snip.
5. `beginSnip{label:"Node {i} of {n} — {title|(untitled)}"}`.
6. Await SNIP_RESULT.
7. `finally`: clear the pending snip and send `cancelSnip`.

**JS while armed:**
- A left-drag pans and the wheel zooms.
- Document **capture-phase** listeners own the right button (map:969-1010):
  - A right mousedown calls `map.stop()` and starts a dashed `#snip-rect`.
  - A drag smaller than 8 px in either dimension is ignored, and the snip stays armed.
  - `Esc` discards the drag in progress.
  - `contextmenu` is swallowed.
- New in VMap: while armed, marker, area and path selection and all drags are disabled in JS. The old app let JS move geometry that C# then dropped.

**`snipFinish(status, rect)`:**
1. `cancelSnip()` (the UI must not appear in the screenshot).
2. `map.stop()`.
3. After **two** `requestAnimationFrame` calls, post SNIP_RESULT.

**C# on the result:**
- `ok` → call `CapturePreviewAsync(Png)` **immediately** with no delay, then crop:
  - Scale: `px = x·(bitmapW/vw)`, and likewise for y with `vh`. Fall back to `dpr` when `vw`/`vh` are missing.
  - Clamp the rectangle inside the bitmap.
  - Encode as JPEG q80.
- `auto` → auto capture for this node only.
- `cancel` → `OperationCanceledException`. The export ends with no file written.

There is no timeout, because the user drives the snip. The export is cancelled (the same as `cancel`) if any of these happens while a snip is pending:
- READY arrives, meaning the page reloaded.
- The map WebView raises `ProcessFailed`.
- The main window starts closing.

In the old app, a reload left `_pendingSnip` set, and every map message was then ignored for good.

### 5.6 Other WebViews

| Page | Page→host | Host→page | Notes |
|---|---|---|---|
| Area Search (`search/searchmap.html`) | `COPY{text}`, `READ_CLIPBOARD`, `MACRO_PASTE_RUN{runX,runY,dataTabX,dataTabY,editX,editY,dataPaneX,dataPaneY}`, `MACRO_DATA_COPY{…}` | `window.hostLog(msg)`, `window.__deliverClipboard(text)`, `window.__onDataCopied()` via `ExecuteScriptAsync` with JSON-serialised arguments. Also CDP `Input.dispatchMouseEvent` / `Input.dispatchKeyEvent` (modifiers 2). | The page is ported verbatim. The host accepts both posted objects and posted strings. Clipboard access is marshalled to the UI thread, with a `SetDataObject` fallback (cs:3721-3760). |
| Prompt Builder (`prompt/generator.html`) | `COPY{text}` (posted as an object) | none | cs:3615-3630 |
| DDG popup | none | none | The dead `DRAG_IMAGE` bridge (cs:580-636) is **not ported**. Drags use Chromium's native OLE drag-out (§6 B-02). |
| Fetch view (DDG) | none | none. `CapturePreviewAsync` only | §6 B-10 |

---

## 6. Feature parity checklist

**Status codes:**
- **K** — kept as-is.
- **F** — kept, with a fix (§9).
- **C** — changed deliberately (reason given).
- **D** — dropped (reason given).

**M** is the milestone that delivers the row (§8).

There are 188 rows: A 48 plus K-01, B 52, C 46, D 41. A number of rows overlap across reports, and those rows name each other. A and C IDs were assigned by the architect.

### A — core, data, shell (architect-assigned IDs)

| ID | Feature | Component | M | St | Note |
|---|---|---|---|---|---|
| A-01 | Main window: maximised, background `#F0F2F5`, title "CARTO Map Browser" (xaml:1-8) | MainWindow | M0 | C | Title becomes "VMap" |
| A-02 | Grid of 1\*:6\*:2\* (list \| map \| editor) (xaml:68-72) | MainWindow | M0 | K | |
| A-03 | Sidebar header "PINS"/"PATH" (`#2c3e50`, white 11 bold) | MainViewModel.SidebarMode | M2 | F | Derived from the selection; fixes the stale PATH mode after a load |
| A-04 | "🔍 Search" button (`#16a085`, 38 px) opens Area Search (cs:3556) | MainWindow | M10 | K | |
| A-05 | Pin list (= B-28) | PinItemViewModel | M2 | K | |
| A-06 | Path-node list (= B-51) | PathNodeItemViewModel | M5 | K | |
| A-07 | Map WebView2 loaded through `NavigateToString(map.html)` (cs:335-336) | WebViewFactory, MapBridge | M0 | C | Virtual host `https://vmap.example/map.html` |
| A-08 | Right panel: form row `*` inside a ScrollViewer (stops the flicker from a long description), image row `Auto`, button row `Auto` (xaml:246-266) | MainWindow | M2 | K | Keep the row sizing and its reason |
| A-09 | Import progress bar (4 px, `#3498db`) (xaml:269) | MainViewModel.Progress | M2 | K | Also used by CSV import |
| A-10 | New List (.xlsx): SaveFileDialog "NewMap.xlsx", writes an empty workbook, opens it (cs:2078) | ProjectService.NewAsync | M3 | F | Auto-saves the current item first. Creates `<name>_data\images\` immediately (§4.1). |
| A-11 | Load List (.xlsx): OpenFileDialog → OpenSpreadsheet (cs:2079, 1045) | ProjectService.OpenAsync | M2 | F | Auto-save first; the dialog opens in the last folder. The xlsx, areas and paths load into a **new** `Project`, which replaces the current one only on success. On failure the old project stays loaded and drawn, consistently, and the status line shows the error. The old app half-switched: an empty list with the old markers still drawn (F-45). |
| A-12 | Import CSV button with a 3-way MessageBox (cs:2083-2087) | ChoiceDialog, CsvImportService | M7 | C | Buttons File / Clipboard / Cancel; no body text |
| A-13 | CSV from a file → new project: "data.xlsx" dialog, loads that path's areas and paths, keeps CSV IDs, fits the map (cs:2089-2114) | CsvImportService | M7 | F | Blank or duplicate IDs are filled with max+1. Selection and the copied path pin are cleared. The CSV is **parsed and validated before** anything switches, so a parse failure leaves the current project untouched. In the old app, a later Save could write the old list into the new file (F-46). Creates `<name>_data\images\` immediately. As in the old app, a `data.xlsx` saved over an existing path reuses that path's data (here, its `_data` sidecar). |
| A-14 | CSV from the clipboard → append to the current project, IDs renumbered max+1, errors shown in MessageBoxes (cs:2115-2140) | CsvImportService | M7 | F | Errors go to the status line as facts |
| A-15 | CSV parsing: header mapped by name (case-insensitive), naive quote parser, current-culture doubles (cs:2144-2175) | CsvParser | M1 | F | RFC 4180 quoting (`""` escape, quoted commas and newlines) **plus the old leniencies**, because LLM-produced CSV from the Prompt Builder relies on them: (1) skip records whose raw line is empty or whose fields are all empty after trimming; (2) trim whitespace around every field, including outside a quoted field, so ` "x" ,` parses as `x`; (3) header names have quotes stripped, are trimmed, and match case-insensitively; (4) LF, CRLF or CR line endings, and a UTF-8 BOM is stripped; (5) numbers parse invariant, then with the current culture, else 0. |
| A-16 | "Build Prompt" button → Prompt Builder (cs:3573) | MainWindow | M11 | K | |
| A-17 | TITLE (16 pt bold) | EditorViewModel | M2 | K | |
| A-18 | SCORE (orange label `#d35400`) plus the S/Y button | EditorViewModel | M2 | K | |
| A-19 | YEAR | EditorViewModel | M2 | K | |
| A-20 | COORDINATES with the grey P paste button | EditorViewModel | M2 | F | Invariant format and parse |
| A-21 | DESCRIPTION (wraps, accepts Return, MinHeight 50) | EditorViewModel | M2 | K | |
| A-22 | INFO (wraps, MinHeight 35) | EditorViewModel | M2 | K | |
| A-23 | SEARCH TERMS (`#2980b9`) plus 🔍 | EditorViewModel, ImageSearchPopup | M2/M6 | K | |
| A-24 | SIGHT TITLE (`#c0392b`) | EditorViewModel | M2 | K | |
| A-25 | SIGHT GPS with the red P paste button | EditorViewModel | M2 | F | Invariant |
| A-26 | Save button (`#27ae60`, 45 px) → PersistSelectedFromUI | MainViewModel.Save | M3 | F | Errors are surfaced |
| A-27 | Export Path button (`#2980b9`) | ExportCommand | M8 | F | Re-entrancy guard (AsyncRelayCommand) |
| A-28 | Delete button (`#e74c3c`) | MainViewModel.Delete | M3 | K | |
| A-29 | DEBUG panel and toggle (= B-22) | LogService | M0 | F | Keeps the last 2,000 lines |
| A-30 | Copy Pin button, shown only in path mode (= B-46) | MainViewModel | M5 | K | |
| A-31 | Project identity = `images\<HASH8>` (cs:48, 1049, 2176) | ProjectLocator | M1 | C | Replaced by the `<name>_data\` sidecar beside the xlsx (Q3). No hash. |
| A-32 | xlsx read: positional A–L, `Worksheet(1)`, skip the header, progress (cs:1057-1086) | XlsxStore | M1 | F | Tolerant numbers; shared-read open |
| A-33 | xlsx write: sheet "Locations", header bold `#E8FF47`, text ID/Year/Score, numeric D/E/K/L, AdjustToContents, full rewrite, errors only logged (cs:1093-1115) | XlsxStore | M1/M3 | F | Atomic, errors surfaced, backup |
| A-34 | areas.json load and save (cs:1580-1603) | AreasStore | M1 | F | A failed load never leads to overwriting the file |
| A-35 | paths.json load and save (cs:1617-1643) | PathsStore | M1 | F | Same |
| A-36 | LoadSelectedToUI: fill the fields; coordinates `"{lat}, {lng}"` in the current culture; sight field blank when both values are 0; showSight; images; snapshot; sidebar mode (cs:1117-1129) | EditorViewModel.LoadFrom | M2 | F | Invariant "R" format, which matches the old output on this UK machine |
| A-37 | Dirty fingerprint: 9 fields joined with U+001F (cs:1141-1149) | EditorViewModel.IsDirty | M3 | K | Kept as a per-field baseline |
| A-38 | Silent auto-save on every selection switch; `ConfirmDiscardOrSaveChanges` always returns true (cs:1168-1177) | MainViewModel | M3 | F | Also applied to project switch, window close, Fetch All, Fetch Image, Export, New Path and the structural deletes. **On Closing:** run the auto-save. If it fails, cancel the close and show `MessageBox("Save failed: {reason}", "VMap", OK)`, which states the fact only. If the failure is still present on a second close, ask Yes/No: "Close without saving?". |
| A-39 | ReassertCurrentSelectionOnMap (cs:1184-1208) | MainViewModel → setSelection | M2 | K | |
| A-40 | PersistSelectedFromUI routing plus coordinate rules: each part TryParse'd separately; sight text with no comma sets the sight to 0,0 (cs:1423-1465) | EditorViewModel.ApplyTo, ProjectService | M3 | F | Invariant; unparseable coordinates give a status error and the stored value is kept |
| A-41 | ClearUI (cs:2177) | derived state | M2 | F | Image panels are reset too |
| A-42 | WebMessage dispatcher: 20 actions, no try/catch (cs:125-333) | MapBridge | M0+ | F | Typed messages, try/catch per message |
| A-43 | Snip gating in the dispatcher (cs:139-162) | MapBridge | M9 | K | Also gated in JS |
| A-44 | RefreshMarkersOnMap: full redraw, year min/max via strict `int.TryParse`, list rebind (cs:339-349) | MapSync | M2 | F | Redraws only the layer that changed; keeps the selection |
| A-45 | Window_PreviewKeyDown Delete: ignored inside a TextBox or when the map has focus (cs:2228-2244) | MainWindow | M3 | K | |
| A-46 | `Log()` writes `[HH:mm:ss] msg` through `Dispatcher.Invoke` (cs:100) | LogService | M0 | F | Non-blocking, plus a file sink |
| A-47 | Startup creates `<exe>\images` (cs:95) | — | M1 | D | Nothing is created at startup. Sidecars are created by New List or CSV-new, or on the first write (§4.1). |
| A-48 | Models LocationData, AreaData, PathData, AreaCorners, CornerOffset (Thumbnail is JsonIgnore) (cs:3946-4037) | Models | M1 | K | Thumbnail moves to the view models |
| K-01 | Keyboard (implicit). (1) Up/Down/Home/End/PgUp/PgDn in PinList and PathNodeList move the selection with full selection semantics (xaml:109-116, 173-181 → cs:517-544, 420-444). (2) Delete → DeleteSelected (with confirm), except while any TextBox has focus, including the read-only DEBUG log (cs:2228-2244). (3) Leaflet defaults: arrow-key pan, +/- zoom, Shift+drag box zoom, double-click zoom (map:126). (4) The multi-line fields accept Return. There is no Ctrl+S. | MainWindow, map.html | M3 | K | Arrow-key changes go through the same command as a click: auto-save, and a recentre for PinList only. No new shortcuts. |

### B — editing and images (analyst IDs)

| ID | Feature | Component | M | St | Note |
|---|---|---|---|---|---|
| B-01 | Image search popup: DDG exact-phrase images, non-modal, several at once | ImageSearchPopup | M6 | F | Geometry in DIPs from the map control's bounds: W = 0.9 × map width, H = 0.9 × window height, centred on the map |
| B-02 | Popup drag bridge (`DRAG_IMAGE`) | — | M6 | D | Dead code: the posted value was a string, so the parse threw silently. Drags use Chromium's native drag-out instead, which the drop zone accepts (B-04). M6 verifies this by hand. |
| B-03 | Drop zone drag-over: accepts when an item is selected and a project is open; green border and tint | Views.ImageDropBehavior | M6 | K | |
| B-04 | Drop of a URL or `data:` URI (UA, DDG Referer, 30 s, first frame) | ImageImportService, ImageDownloader | M6 | F | Target ID captured at drop time. Accepted formats: `UniformResourceLocatorW`, Text, HTML (`<img src>`), then FileDrop, then virtual-file FileContents. Non-base64 `data:` supported. Case-insensitive schemes. |
| B-05 | Drop of a local file | ImageImportService | M6 | F | Applies EXIF orientation |
| B-06 | Paste image (green P) | ClipboardImageReader | M6 | F | Reads PNG, then file list, then DIB, then a URL in text |
| B-07 | SaveSingleSquareImage: crop at source pixels, purge, PNG | ImageStore.SaveSquare | M6 | F | Write first, then move the old files to `_deleted` |
| B-08 | First image wins (the oldest) | ImageStore index | M1 | K | Strict name regex |
| B-09 | Delete Image from the tile's context menu (menu item in **red**), no confirm | ImagePanelViewModel | M6 | F | Moves the file to `_deleted`; a failure is shown as a status fact (the old app swallowed it) |
| B-10 | Fetch Image: DDG screenshot, crop calibrated to 544×740, no purge (cs:865-876, 930-1043) | ImageFetchService | M6 | F | **Mechanic kept exactly (Q8): the crop deliberately shows several result thumbnails as a small overview.** **Query term** = `Search.Trim()`; if that is empty, `Title.Trim()`. If both are empty, skip with a status fact and append the ID to `lookedat.txt` (cs:934-941). The query is the exact phrase `"<term>"` on `https://duckduckgo.com/?q=…&iar=images&iax=images&ia=images`. The 🔍 popup does **not** fall back to Title (cs:548-549). **Capture:** a WebView2 takes the drop-zone slot (as before) at a **fixed 544×740 device-pixel size** (DIPs = px ÷ DPI scale). That is the size the old view had: all 134 of the user's fetched images that were checked are exactly 401×401. Navigate, then wait the old 2,000 ms, plus up to 10 s more for NavigationCompleted if it has not fired yet. Then `CapturePreviewAsync(Png)`. **Crop** by the old proportional formula: x = round(−6/544·W) clamped to 0, y = round(170/740·H), side = round(min(401/544·W, 401/740·H)), clamped. At 544×740 that is exactly (0, 170, 401). **Save** the PNG crop through the ID-bound save (older files move to `_deleted\`), but **only if it passes the non-blank check**: more than 200 distinct colours, and no single colour over 90%. Otherwise log "Fetch failed: no result" and keep the existing images. `lookedat.txt` is written in every case. Never interact with a DDG bot-check page. Auto-saves first, so the typed term is used. Afterwards (`finally`): restore the drop zone, dispose the view, and reload the images if the same pin is still selected. **Enabled for spreadsheet pins only**: disabled for areas, TL areas and path nodes (cs:870-871). |
| B-11 | Fetch All Missing (loops over pins with no image) | ImageFetchService | M6 | F | Candidates are spreadsheet pins only (cs:891-893). The command is disabled while an area or path node is selected (cs:886-887). Auto-saves first. Each pin being fetched becomes the selection: ring without recentre, list scrolled to it, form filled (cs:907-915). While running, the button reads "Stop" and stops after the current pin. |
| B-12 | `lookedat.txt` | ImageStore | M6 | K | |
| B-13 | Image panel for a pin or normal area (one 160×160 tile) | ImagePanelViewModel | M2 | F | INPC updates; no longer rebinds the whole list |
| B-14 | List thumbnails (64 px decode, 34 px box) | ThumbnailCache | M2 | F | Async and cached |
| B-15 | Path-node AREA IMAGES grid: first containing area (TL included), all pins with images, uncapped | ImagePanelViewModel | M2 | K | Preview still differs from the export row (kept as a quirk). Hint texts dropped. |
| B-16 | Route-node note text | — | M2 | D | Hint text. The panel shows an empty grid instead. |
| B-17 | TL-area collected grid | ImagePanelViewModel | M2 | K | Hint dropped |
| B-18 | `LoadSquareCrop(256)` | ImageCodec | M2 | K | |
| B-19 | Paste coordinates (grey P): writes the text, then a full save | EditorViewModel | M3 | F | Invariant. Accepts surrounding `()` or `[]`. A bad value gives a status error. |
| B-20 | Paste sight (red P) | EditorViewModel | M3 | F | Same |
| B-21 | Get GPS: `"lat, lng"` to 7 dp, invariant | MapBridge handler | M3 | K | |
| B-22 | DEBUG toggle ("▲ DEBUG" / "▼ DEBUG", 100 px, `#A6E22E` Consolas 10) | LogService | M0 | F | Bounded |
| B-23 | Area model and point-in-area (two C# copies plus JS) | AreaGeometry | M1 | F | One implementation; legacy size rule unified (§4.3) |
| B-24 | New Item here: max+1, "New Item", Score "0", current year | ProjectService.AddPin | M3 | F | Selection ring shown on the new pin |
| B-25 | Colour-mode toggle S/Y (not persisted) | MainViewModel | M2 | F | Ring kept after the redraw. Button background `#d35400` in Score mode, Black in Year mode (cs:115-117). |
| B-26 | Score ramp from brown (112,94,82) to gold (255,215,0); empty = `#808080` | map.html `getColor` | M2 | F | A non-numeric Score becomes `#808080` (it rendered black before) |
| B-27 | Year ramp from black (min) to white (max) | map.html | M2 | K | C# strict min/max plus JS lenient `parseInt` kept |
| B-28 | Pin list: spreadsheet order, no sort or filter | PinItemViewModel | M2 | K | |
| B-29 | Create Area: A{n}, 200 m, the click is the BR corner | ProjectService.AddArea | M4 | K | |
| B-30 | Create TL Area plus TL semantics (orange; no own images; appendix grid) | ProjectService.AddArea | M4 | K | "TL" is kept as a label |
| B-31 | Area select by clicking the fill | map.html, MainViewModel | M2 | K | |
| B-32 | Corner drag → AREA_MOVED | ProjectService.UpdateAreaCorners | M4 | F | Re-baselines only the coordinate field, so other unsaved edits are kept |
| B-33 | Area context menu | map.html | M4 | K | |
| B-34 | Delete Area (menu: no confirm; key: confirm) | ProjectService.DeleteArea | M4 | F | A# images moved to `_deleted` |
| B-35 | Area field edits (Score recolours) | ProjectService | M4 | K | |
| B-36 | New Path: 2 nodes, the second 100 m away on a random bearing, not selected | ProjectService.AddPath | M5 | F | Auto-saves first; still not selected (parity) |
| B-37 | Path rendering: spectrum lines, outlines, forced interleave, pin sizing | map.html | M2 | K | Port verbatim |
| B-38 | Select path by clicking a line → node 0 | MainViewModel | M2 | F | Map ring shown on node 0, matching the sidebar |
| B-39 | Select a node (mousedown, including the right button) or a list row | map.html, MainViewModel | M2 | K | |
| B-40 | Drag a node → PATH_NODE_MOVED | ProjectService.MoveNode | M5 | F | Coordinate-only re-baseline; no redraw during the drag |
| B-41 | Extend Path from an end pin | ProjectService.ExtendPath | M5 | K | Highlights without recentring |
| B-42 | Insert Pin at the nearest segment | ProjectService.InsertNode | M5 | F | Uses `segIndex` from JS |
| B-43 | Add Route Node | ProjectService.InsertNode | M5 | F | Same |
| B-44 | Delete a node (≤ 2 nodes deletes the path) | ProjectService.DeleteNode | M5 | F | The highlight stays on the real selection |
| B-45 | Delete Path | ProjectService.DeletePath | M5 | K | |
| B-46 | Copy Pin | MainViewModel clipboard | M5 | F | Copies IsRouteNode; cleared on project switch |
| B-47 | Paste Pin at the click point | ProjectService.PasteNode | M5 | F | Uses `segIndex` |
| B-48 | CopyNodeImages (`_NNN` copies) | ImageStore.CopyImages | M5 | K | |
| B-49 | ID schemes: max+1, prefixes A/P/PN | IdAllocator | M1 | F | Also takes the max over image file names |
| B-50 | Delete key and button with confirm text | MainWindow, MainViewModel | M3 | K | |
| B-51 | Sidebar mode (PATH list, Copy Pin) | MainViewModel | M2 | F | Derived from the selection |
| B-52 | Auto-save model | MainViewModel | M3 | F | Extended (see A-38) |

### C — export and secondary windows (architect-assigned IDs)

| ID | Feature | Component | M | St | Note |
|---|---|---|---|---|---|
| C-01 | Export guard: a path node must be selected and the path must have nodes (cs:2287-2298) | ExportCommand | M8 | F | Guard messages go to the status line; auto-saves first. The node check counts **exportable** (non-route) nodes. The old check counted route nodes, so a route-only path exported an empty document (F-52). |
| C-02 | SaveFileDialog "<sanitised title>.docx" (fallback "path"), Word filter (cs:2300-2307, 3537) | ExportCommand | M8 | K | |
| C-03 | Capture mode prompt Yes/No/Cancel, not remembered (cs:2317-2324) | ChoiceDialog | M8 | C | Buttons Manual / Auto / Cancel; no body text |
| C-04 | Every capture is taken before the docx is created, so a cancel leaves no file (cs:2371-2428) | PathExporter | M8 | F | If the docx write fails, the captures are kept and the save dialog opens again |
| C-05 | Cover: bounds of every pin, path node and area corner; padding 60; ±0.0015 when the box is degenerate (cs:3027-3055) | CaptureService | M8 | K | |
| C-06 | Empty project: the cover is the current screen (cs:3041-3045) | CaptureService | M8 | K | |
| C-07 | Map found by scanning `window` (MapPuppetScript) | window.vmap | M8 | C | Explicit API. The dead helpers (CaptureAreaSquare pad 40, CapturePointSquare z16, `__exportFitPoint`) are dropped. |
| C-08 | Fixed 1,400 ms settle delay (cs:2272) | CaptureService.whenIdle | M8 | C | Tile-idle wait (§7) |
| C-09 | CapturePreview PNG → JPEG q80, no resample (cs:2935-2960) | CaptureService | M8 | F | Crop the **PNG**, then encode JPEG q80 **once**. The old auto path encoded twice: the full view to JPEG, then the crop to JPEG again (cs:2948, 3012). Before the first capture, the main window is restored if minimised and activated, so the WebView is composited (F-51). |
| C-10 | Auto node capture: `getMaxZoom()`=22 (18 if not finite), highlight, settle, centred square at scale 0.5 (cs:3086-3097) | CaptureService | M8 | K | Zoom from `provider.captureZoom`, default 22 |
| C-11 | Manual snip per node with the label "Node i of n — title" (cs:3119-3149) | CaptureService, map.html | M9 | K | |
| C-12 | Snip outcomes ok / auto / cancel (cs:3151-3172) | CaptureService | M9 | K | `ok`, but the capture or crop throws → auto capture for that node (cs:3169-3172, 2412-2425) |
| C-13 | Snip crop mapping: vw/vh, dpr fallback, clamp (cs:3189-3230) | CaptureService | M9 | K | |
| C-14 | `cancelSnip` in a finally block (cs:3174-3181) | CaptureService | M9 | K | |
| C-15 | Route nodes are excluded from the export (cs:2380) | PathExporter | M8 | K | |
| C-16 | Cover fitted within 15.5 × 21 cm, then a page break (cs:2435-2443) | DocxWriter | M8 | K | |
| C-17 | Title paragraph: Arial 16 pt bold, centred, 360 after, fallback "Path"; it sits alone on page 2 (cs:2446, 3261-3274) | DocxWriter | M8 | K | |
| C-18 | Each node: page break, then a heading in Arial 14 pt bold underlined, centred, 240 before / 160 after, fallback "(untitled)" (cs:2490-2495, 3293-3307) | DocxWriter | M8 | K | |
| C-19 | Node capture: auto box 2,650,000 EMU (= **7.36 cm**; the comment says 2.65 cm); manual fits inside an 8 cm box (cs:2502-2508) | DocxWriter | M8/M9 | K | Keep 2,650,000; fix the comment |
| C-20 | Body paragraph: Arial 11 pt, 120 after, newlines become `w:br` (cs:3278-3352) | DocxWriter | M8 | K | The dead `MakeSpacerParagraph` is dropped |
| C-21 | Empty line made of a single break, then Info (cs:2513-2515, 3321) | DocxWriter | M8 | K | |
| C-22 | Node image row: first non-TL area → pins inside that have images → top 5 by Description length (stable sort); otherwise the node's own first image (cs:2612-2660) | ExportImageSelector | M8 | K | |
| C-23 | Image-row table: centred, borderless, fixed layout, 1701-twip cells, zero margins, 3 cm images (cs:3369-3414) | DocxWriter | M8 | K | |
| C-24 | Pin assignment: pins in any TL area are excluded; the rest go to the first node whose non-TL area contains them; anything left is an orphan (cs:2453-2482) | PathExporter | M8 | K | |
| C-25 | Pin appendix page: heading, 8 cm image, "Year: Y    GPS: lat, lng" (6 dp, invariant), Description, empty line, Info (cs:2568-2597) | DocxWriter | M8 | K | The `Year: {Y}    ` prefix is present only when Year is not blank; otherwise the line is just `GPS: lat, lng` (cs:2587-2588) |
| C-26 | "Appendix" title page, then one page per orphan pin (cs:2532-2542) | DocxWriter | M8 | K | |
| C-27 | TL-area pages: heading (fallback "(untitled area)"), grid, 60-twip vertical cell margins, padding cells; skipped when empty (cs:2549-2558, 3420-3480) | DocxWriter | M8 | K | Grid columns = `min(count, 5)`, rows = `ceil(count / columns)`, and padding cells only in the last row (cs:3424). A 3-image area gives a 3-column table. |
| C-28 | CropToSquareJpeg q80 at source resolution (cs:2805-2837) | ImageCodec | M8 | K | The dead `CropToSquarePng` is dropped |
| C-29 | Inline drawings with unique IDs, named "Image{n}.jpg" (cs:3487-3534) | DocxWriter | M8 | C | The ID counter resets per document. The old `_exportPicSeq` was never reset (cs:3483); IDs only need to be unique within one document. Every text run is stripped of XML-invalid characters, which in the old app made `Save` throw after all the captures (F-53). |
| C-30 | After export: log, re-assert the selection; errors shown in a MessageBox; the viewport is not restored (cs:2328-2351) | ExportCommand | M8 | F | Viewport restored; sight hidden during captures; errors go to the status line; success reads `Export written: {file}`. **While an export runs, every main-window command is disabled** (lists, buttons, the Delete key) and the map is locked through `setExportMode`. In the old app, WPF input stayed live during captures (F-48). |
| C-31 | Delete Image (= B-09) | ImagePanelViewModel | M6 | F | |
| C-32 | Area Search window: non-modal, owned by the main window, `#2c3e50`, 1920×1290 (cs:3652-3670) | SearchWindow | M10 | F | Sized to min(1920×1290, 95% of the work area) |
| C-33 | searchmap.html written to `%TEMP%\videoMap_searchmap.html` and loaded over file:// (cs:3808-3811) | WebViewFactory | M10 | C | Virtual host |
| C-34 | Criteria form and CATEGORIES lists (search:580-994) | searchmap.html | M10 | K | Verbatim; placeholders dropped |
| C-35 | buildQuery Overpass QL (search:1067-1104) | searchmap.html | M10 | K | |
| C-36 | Paste and Run: COPY → 250 ms → MACRO_PASTE_RUN → CDP click / Ctrl+A / Ctrl+V / Run with 120/60/180 ms gaps (cs:3889-3911) | SearchWindow | M10 | K | Q4 |
| C-37 | Copy Data: MACRO_DATA_COPY → CDP Data tab / pane / Ctrl+A / Ctrl+C → `__onDataCopied` → READ_CLIPBOARD → `__deliverClipboard` with a 4 s timeout (cs:3913-3943) | SearchWindow | M10 | K | |
| C-38 | elementToItem mapping (search:1256-1326) | searchmap.html | M10 | K | |
| C-39 | buildCsv (12 columns, blank ID, 7 dp, quoting) → COPY, plus a status message | searchmap.html | M10 | F | The status keeps "Converted N feature(s) → CSV on the clipboard." and drops the "Use Import CSV…" hint |
| C-40 | extractElements tolerance (JSON, bare array, GeoJSON, noisy text) (search:1508-1629) | searchmap.html | M10 | K | |
| C-41 | Discovered-items list with a count and × to remove (search:1367-1404) | searchmap.html | M10 | K | |
| C-42 | Page debug console and `hostLog` (search:493-575) | searchmap.html | M10 | K | |
| C-43 | String-posted messages unwrapped with `TryGetWebMessageAsString` (cs:3689-3711) | SearchWindow | M10 | F | Accepts objects or strings |
| C-44 | `__initialPlace` injection, never triggered (cs:3794-3802) | — | — | D | Dead code |
| C-45 | Prompt Builder window: 900×1200, `#6b6354`, centred on the owner, NavigateToString (cs:3594-3634) | PromptBuilderWindow | M11 | F | Virtual host; sized to the work area |
| C-46 | generator.html form, `generate()` template, COPY with an 1,800 ms toast (gen:263-303) | generator.html | M11 | K | Fonts local; subtitles "Research parameters" and "Generated command" dropped |

### D — web layer (analyst IDs)

| ID | Feature | Component | M | St | Note |
|---|---|---|---|---|---|
| D-01 | Bootstrap: `L.map` maxZoom 22, `setView([20,0],2)`, zoom control top-right, attribution on | map.html | M0 | K | |
| D-02 | CARTO Voyager raster basemap | basemap.js, basemaps.json | M0 | C | OpenFreeMap, OSM and Esri opt-in (§7) |
| D-03 | Panes: areas 340, path lines 345, sights 350 (no pointer events), path pins 400 | map.html | M2 | K | |
| D-04 | Pin circleMarkers (radius 10, `#333` w1.5; selected w4 `#000`) | map.html | M2 | K | NaN colour fix (B-26) |
| D-05 | Press-to-select pins; C# re-asserts the ring | map.html, MainViewModel | M2 | K | |
| D-06 | List-row selection: the pin list recentres to `max(zoom,6)`; the path list does not | MainViewModel | M2 | K | |
| D-07 | Sight circle | map.html | M2 | F | JSON arguments; absent only when both values are 0 |
| D-08 | Empty-map menu | map.html | M3–M5 | K | Each item arrives with its feature's milestone |
| D-09 | Menu widget | map.html | M2 | F | `textContent`; clamped to the viewport; hidden on Esc, move and zoom |
| D-10 | Area rendering | map.html | M2 | K | |
| D-11 | Area select and highlight | map.html | M2 | K | |
| D-12 | Area menu | map.html | M4 | F | Open in Google Maps looks the area up by ID |
| D-13 | Area corner pins | map.html | M4 | K | |
| D-14 | Path rendering: spectrum and forced interleave | map.html | M2 | K | |
| D-15 | Path pin icons | map.html | M2 | K | |
| D-16 | Select path by line | map.html | M2 | F | See B-38 |
| D-17 | Path-pin press and drag (no `setIcon` mid-press) | map.html | M5 | F | Deferred redraw |
| D-18 | Segment menu | map.html | M5 | F | Sends `segIndex` |
| D-19 | Path-pin menu (Extend at the ends, Delete Pin) | map.html | M5 | K | |
| D-20 | Paste Pin latch | map.html | M5 | F | Reset on project switch |
| D-21 | Delete key relay | map.html | M3 | K | |
| D-22 | Get GPS | MapBridge handler | M3 | K | |
| D-23 | Open in Google Maps | MapBridge handler | M3/M4 | F | Current coordinates |
| D-24 | Fit on load (pins only, padding 50) | map.html | M2 | F | maxZoom 18 for a single pin (it was z22) |
| D-25 | Redraw semantics (every save rebuilds everything) | MapSync | M2 | F | Per-layer updates; selection kept |
| D-26 | MapPuppetScript | window.vmap | M8 | C | = C-07 |
| D-27 | Auto capture (1,400 ms, q80, z22) | CaptureService | M8 | F | Idle wait |
| D-28 | Manual snip | map.html, CaptureService | M9 | F | Hint line dropped |
| D-29 | Snip gating | map.html, MapBridge | M9 | F | Gated in JS as well |
| D-30 | After export: view not restored, sight leaks into the shots | PathExporter | M8 | F | Restores the view; `setExportMode` |
| D-31 | Area Search layout and colour tokens | searchmap.html | M10 | K | |
| D-32 | Overpass QL | searchmap.html | M10 | K | = C-35 |
| D-33 | Paste and Run macro | SearchWindow | M10 | K | = C-36 |
| D-34 | Copy Data macro | SearchWindow | M10 | K | = C-37 |
| D-35 | Element → CSV row | searchmap.html | M10 | K | = C-38/C-39 |
| D-36 | Input tolerance | searchmap.html | M10 | K | = C-40 |
| D-37 | Search debug console | searchmap.html | M10 | K | = C-42 |
| D-38 | Prompt Builder form | generator.html | M11 | K | = C-46 |
| D-39 | DDG search popup | ImageSearchPopup | M6 | F | = B-01/B-02 |
| D-40 | DDG auto-capture | ImageFetchService | M6 | F | = B-10 (mechanic kept) |
| D-41 | Implicit WebView2 behaviour (F5 reload, F12, Ctrl+wheel) | WebViewFactory | M0 | F | Disabled on the map view |

---

## 7. Tile-provider-sensitive behaviour

### `config\basemaps.json`

Each entry has these fields:

```
{ "id", "name", "kind": "vector"|"raster", "style" | "url", "subdomains"?,
  "attribution", "nativeMaxZoom", "maxZoom": 22, "captureZoom": 22,
  "optIn": bool, "fallback": "<id>" }
```

| id | kind | source | nativeMaxZoom | captureZoom | Notes |
|---|---|---|---|---|---|
| `ofm-liberty` (default) | vector | `https://tiles.openfreemap.org/styles/liberty` | 14 (data; renders crisp to 22) | 22 | Attribution "OpenFreeMap © OpenMapTiles Data from OpenStreetMap". Fallback `osm`. |
| `ofm-bright` | vector | `…/styles/bright` | 14 | 22 | |
| `ofm-positron` | vector | `…/styles/positron` | 14 | 22 | Closest to the CARTO light look |
| `osm` | raster | `https://tile.openstreetmap.org/{z}/{x}/{y}.png` | 19 | 22 | Attribution "© OpenStreetMap contributors". No @2x tiles. Never prefetched or bulk-cached. |
| `esri-imagery` | raster | `https://server.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{z}/{y}/{x}` | 19 | 22 | `optIn: true`, and hidden unless `EsriEnabled` is set. The Esri licence is a grey area (Q2). |

### Rules

- **Zoom range.** The map's `maxZoom` stays 22 for every provider, as the user set it in July 2026. Raster layers overzoom from `nativeMaxZoom`, just as CARTO overzoomed from z20.
- **Capture zoom.**
  - Export node captures use `captureZoom`, which defaults to 22. That gives exactly the old framing: the same ground area per node, and the same 0.5-scale square crop.
  - The vector styles stay sharp at z22.
  - On OSM, z22 is an 8× upscale and looks soft. `captureZoom` can be changed per provider in the JSON.
- **Settle, replacing the fixed 1,400 ms.** `whenIdle(timeoutMs = 8000)` works as follows:
  1. After any `setView`/`fitBounds`, wait 2 animation frames.
  2. **Vector:**
     - First force the GL map onto the Leaflet view synchronously. Call `glLayer._update()`, or `gl.jumpTo({center: map.getCenter(), zoom: map.getZoom() - 1})`.
       - Why: the plugin syncs the GL map through a 32 ms throttled `move` handler. A centre-only `setView` (the usual case between consecutive nodes at z22) fires no `zoomend`, so the GL map can still be on the **previous** view and report idle, and the capture shows stale tiles.
     - Then require that `gl.getCenter()` is within 1e-9 of the Leaflet centre and `gl.getZoom() == map.getZoom() - 1`.
     - Only then accept `loaded() && areTilesLoaded() && !isMoving()`, wait 2 more frames and resolve. Otherwise use `once('idle')`, with the same centre check.
  3. **Raster:** resolve when the layer has no tiles in flight (track `tileloadstart`, `tileload` and `tileerror`, and listen for `load`), then wait 2 frames.
  4. If `timeoutMs` passes first, resolve with `{timedOut:true}`, log a warning, and capture anyway.
  5. If the idle machinery throws, C# falls back to `Task.Delay(1400)`.
- **Screenshots.** `CapturePreviewAsync` captures the composited WebGL canvas. M0 verifies this with a pixel check.
  - `maplibre-gl-leaflet` keeps Leaflet in charge of all input, so the overlays, drag handles and capture-phase snip work unchanged.
  - The GL layer lags slightly during animations. This does not matter, because captures happen after idle.
- **What appears in captures.**
  - The attribution control and the zoom control stay in the cover capture, as they were with CARTO.
  - The layers control, the sight circle and any open menu are hidden by `setExportMode`.
  - The provider is locked for the whole export.
- **HiDPI.** Vector tiles render at `devicePixelRatio`. OSM has no @2x, so it is softer than CARTO @2x was.
- **Fallback.**
  - `basemap.js` counts tile or style errors. Eight errors within 15 s with no successful load, or a style fetch failure, triggers `BASEMAP_STATUS failing`.
  - C# then switches to the provider's `fallback` for the session only (the saved setting is unchanged). The status line shows `Basemap: OSM (OpenFreeMap unavailable).`
- **Identification.** On the map view only, the User-Agent gets the suffix ` VMap/1.0`. The page origin `https://vmap.example/` gives an honest Referer. OSM's policy forbids offline or bulk use, and VMap does neither.
- **Picker.** A Leaflet `L.control.layers` sits top-right under the zoom control and lists the non-hidden providers. The choice is saved to `settings.BasemapId`.
- **Vendoring.** Fetch the libraries once at M0 from `registry.npmjs.org` tarballs and load them as classic `<script>` tags. Pin these versions:
  - `leaflet@1.9.4`.
  - `maplibre-gl@5.24.0`: the UMD `dist/maplibre-gl.js` plus `maplibre-gl.css`.
    - This is the last v5. `maplibre-gl@6.x` (latest 6.11.2) is ESM-only and has no `dist/maplibre-gl.js`.
  - `@maplibre/maplibre-gl-leaflet@0.1.4`: the UMD `leaflet-maplibre-gl.js`.
    - Its peer range `^2.4.0 || ^3.3.1 || ^4.3.2 || ^5.0.0 || ^6.0.0` includes v5, and it reads the global `maplibregl`.
    - This corrects report D, which said the plugin needs v6.
  - Record the versions and SHA-256 hashes in `lib\VERSIONS.md`, and confirm in HANDOVER.md at M0 that they load.

---

## 8. Build milestones

### How verification works in every milestone

- **Selftest.** `VMap.exe --selftest <scenario> --project <sandbox>\<n>\<file>.xlsx --out <dir> [--basemap id] [--culture xx-XX]`
  - It runs the real `MainWindow` with a test `DialogService` that auto-answers (confirm = Yes, choice = given, save path = given).
  - It drives the view models and uses `vmap.test.post` to simulate gestures.
  - It writes `report.json` (checks, requested hosts, timings) and screenshots, then exits 0 if every check passes.
- **Sandboxes.** `tools\New-VMapSandbox.ps1 -Xlsx <path> -Name <n> [-Freeze]` builds a project in the **new** layout from an old one:
  1. Copies the xlsx to `VMap\.sandbox\<n>\<file>.xlsx`.
  2. Computes the source path's old key (§4.1, fixture tooling) and reads `videoMap\…\images\<key>\`.
  3. Writes `areas.json`, `paths.json` and `lookedat.txt` to `<file>_data\`, and the PNGs to `<file>_data\images\`.

  It only reads the sources.
- **Fixtures.**

  | Sandbox | Source | Contents |
  |---|---|---|
  | **TH** | Town Halls `NewMap.xlsx` / FBC61DCE | 43 images |
  | **CH** | churches `NewMap.xlsx` / 53C48337 | areas, 1 path of 8 nodes, pins, no images |
  | **BOE** | BOE `NewMap.xlsx` / BE0ED1E3 | 1 path of 12 nodes, 2 of them route nodes |
  | **SYN** | generated in tests | a synthetic project |

- **Golden exports.** Two exports made by the old app were produced *after* their data's last change, so they are exact references:
  - `C:\Users\swill\Desktop\churches\New Path.docx` (22/09/2026 10:19; data last written 10:18:40).
  - `C:\Users\swill\Desktop\BOE\New Path.docx` (09/08/2026; data last written 27/07).
  - Copy them to temp before reading.
- **Frozen fixtures.** The user keeps using videoMap on these projects, so live data will drift away from the goldens.
  - At M1, `New-VMapSandbox.ps1 -Freeze` copies the CH, BOE and TH projects (converted to the new layout as above) and the two golden .docx files into `VMap\.sandbox\fixtures\`, and records SHA-256 hashes in `fixtures\manifest.json`.
  - Every later milestone, and the M8 golden comparison in particular, builds its sandboxes from the **frozen** copies only.
  - Format tests over the old app's real JSON and xlsx files enumerate those files at test time (read-only, from temp copies) and never hard-code counts.
  - The counts quoted in this plan (46 folders, 633 PNGs, 39 multi-file IDs) are a snapshot from 26/09/2026.

### Milestone summary

| M | Name | Gives the user |
|---|---|---|
| M0 | Skeleton + keyless map | A window with a working basemap |
| M1 | Data layer and compatibility tests | (no UI) confidence the data round-trips |
| M2 | Read-only project view | Open a project; see pins, areas, paths and images |
| M3 | Pin editing and persistence | A **usable daily app** for pin work |
| M4 | Areas | Area and TL-area editing |
| M5 | Paths | Path editing, route nodes, copy/paste |
| M6 | Images | Drop, paste, DDG search, fetch |
| M7 | CSV import | Both import modes |
| M8 | Export (auto) + capture infrastructure | Word export |
| M9 | Export (manual snip) | Manual captures |
| M10 | Area Search window | |
| M11 | Prompt Builder | |
| M12 | Basemap polish, packaging | A published VMap with a Desktop shortcut |

### M0: skeleton and keyless map

**Prerequisite:** the user has installed the .NET 10 SDK.

**Build:**
- `git init`, `VMap.slnx`, `Directory.Build.props`, the app and test projects.
- DI composition root and the global exception handlers.
- MainWindow ported from xaml:1-728: same grid, colours, sizes and inert controls. Title "VMap". The hint texts and tooltips are removed, and the status line is added.
- `LogService` with the DEBUG panel sink and the file sink.
- `SettingsStore`.
- `WebViewFactory`: shared environment and virtual host.
- `wwwroot` with the vendored libraries, `basemaps.json`, and a minimal `map.html` (map, basemap, READY, `stats`, `whenIdle`, `fitPoint`).
- `MapBridge` with the READY queue and request/reply.
- The selftest harness with scenario `m0-map`.

**Acceptance:**
1. `dotnet --list-sdks` lists 10.0.x. `dotnet build -c Debug` gives 0 warnings and 0 errors, and `dotnet test` is green.
2. `--selftest m0-map` exits 0, and `report.json` shows:
   - READY within 15 s.
   - `stats.basemap == "ofm-liberty"`.
   - `z2-world.png` and `z16-london.png`, taken after `fitPoint(51.5074,-0.1278,16)` and `whenIdle`, both non-blank: more than 200 distinct colours, and no single colour over 90% of the pixels.
3. The report lists every requested host. None is `unpkg.com`, `*.cartocdn.com`, `fonts.googleapis.com` or `fonts.gstatic.com`.
   - Selftests record requests in two ways, because MapLibre fetches styles, tiles and glyphs from Web Workers:
     - `AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All)`.
     - The hosts seen by MapLibre's `transformRequest` hook, forwarded as a test-only `JS_LOG`.
   - At least one `tiles.openfreemap.org` request must be captured **by the host filter**. If none is, record that in HANDOVER.md; M12-2 then blocks through `transformRequest` instead.
4. `--basemap osm` passes the same pixel check at z16.
5. Map-view settings read back as: accelerator keys off, default context menus off, zoom control off.
6. The window opens maximised with the 1\*:6\*:2\* columns (screenshot `window.png`).
7. HANDOVER.md records that the pinned MapLibre and plugin versions load as UMD, and the WebGL capture result.

### M1: data layer and compatibility (no UI)

**Build:** the models (with pinned property order), `VMapJson`, `JsonStore<T>`, `XlsxStore`, `ProjectLocator`, `AtomicFile`, `BackupService`, `ImageStore` (index and first image, read side), `IdAllocator`, `AreaGeometry`, `PathGeometry`, `CsvParser`, and `tools\New-VMapSandbox.ps1` including `-Freeze` (§8 Frozen fixtures).

**Acceptance (xUnit; the real-data tests read-only):**
1. `ProjectLocator.DataFolder` gives `<dir>\<name>_data` for plain, spaced and dotted names (`Masonic Halls\data.xlsx`, `map - Copy.xlsx`, `a.b.xlsx`). The sandbox tool's old-key function reproduces the 3 vectors in §4.1.
2. JSON:
   - Every real `areas.json` and `paths.json` file deserialises (8 and 16 on 26/09; the test enumerates them rather than hard-coding the counts).
   - Object counts equal the top-level array lengths.
   - Files that already have every modern key re-serialise **byte-identical**.
   - Legacy files re-serialise to graphs equal to the input, with the missing keys added.
   - The test reports whether any area has `SizeMeters ≤ 0`.
3. xlsx:
   - Each of the 15 mapped xlsx files (copied to temp) loads with a pin count equal to its used rows minus 1.
   - Saving to temp and reloading gives field-equal pins.
   - The saved file has sheet `Locations`, the header text, bold and fill `E8FF47`, text-typed A/C/I and number-typed D/E/K/L.
   - A hand-made sheet with a blank D and the text `"51.5"` in E loads as 0 and 51.5.
4. Atomic write:
   - With the target held open by `FileShare.None`, save returns a failure, the original bytes are unchanged, and no temp file is left behind.
   - Saving to a path that does not exist yet (the New List case) succeeds.
   - The saved file is still a valid `.xlsx`, which proves the temp name never reached `SaveAs(string)`.
5. Poisoned store: a corrupt `areas.json` gives a load failure, then a refused save, and the file bytes are unchanged.
6. Image index over the frozen fixtures' `images\` folders:
   - The indexed count equals the count of files matching the name regex.
   - Stray files are not indexed.
   - For every ID with more than one file, the first image is the ordinal minimum.
7. Geometry: the old `IsPointInArea` (cs:2718), `PointInArea` (cs:1365) and `DistanceToSegment` (cs:1924) are ported into the tests as oracles. VMap agrees with them on 10,000 random cases (outside the unified legacy-size rule).
8. CSV:
   - RFC 4180 cases pass: `""` escapes, embedded newlines, CRLF, quoted commas.
   - Header mapping is case-insensitive, and blank or duplicate IDs are filled.
   - The leniency cases pass:
     - A blank line mid-file and a trailing blank line add no pin.
     - `1, "St Mary, Church", "1850", 51.5, -0.1` gives Title `St Mary, Church` and Year `1850`.
     - The user's real `Desktop\Town Halls\data.csv` (a UTF-8 BOM, CRLF and a 7-column header), read from a temp copy, parses every row.
9. The sandbox script builds TH, CH and BOE from the frozen fixtures, prints the new hashes, and leaves the source folders' timestamps unchanged.
10. Bridge serialisation: a `LocationData` serialised with `VMapJson.Options` has the keys `ID`, `Latitude` and so on in PascalCase, and `Thumbnail` is absent.

### M2: read-only project view

**Build:**
- Load List: `ProjectService.OpenAsync` with progress.
- `MapSync` and the full rendering port of map:126-917: pins, colour modes, areas, TL areas, paths, route nodes, sight, fit.
- Pin list with async thumbnails; path-node list.
- Selection by every gesture (pin, area fill, segment, path pin, list rows) with the sidebar filled in.
- `ImagePanelViewModel`: single image, area grid, TL grid, empty.
- S/Y toggle.
- Context menus render, but their items are inert until later milestones.

**Acceptance (`--selftest m2-view` on TH and CH):**
1. `stats.pins` equals the xlsx rows, and the PinList count matches. The first marker's LatLng equals its xlsx row, which proves the PascalCase bridge payload. Thumbnails exist for exactly the pins the index gives an image.
2. On CH: `stats.areas` and `stats.paths/nodes` equal the JSON. TL areas report colour `rgb(243,156,18)`. Pin colours for Score 1, 5 and 10 match the ramp values.
3. Selecting the first pin (`test.post SELECT`) fills all 9 fields to match the xlsx row. The coordinates are invariant, and the sight field is empty when the sight is 0,0.
4. Selecting a segment selects node 0. The header reads "PATH", the PathNodeList count equals the node count, and `stats.selection` shows a ring on node 0.
5. S/Y toggle: the Year-mode colours are greyscale, and the selection ring survives the toggle.
6. **Nothing is written:** a SHA-256 of the sandbox's data files taken before and after is identical.
7. Load failure (F-45): opening a corrupt xlsx while TH is loaded leaves TH's pins, list and map intact, and the status line shows the error.
8. Screenshots `pins.png`, `area-selected.png` and `path-selected.png` are attached for review.

### M3: pin editing and persistence

**Build:**
- Save (A-26/A-40) and silent auto-save on every switch.
- New List; New Item here.
- Delete (button, WPF key, map key) with confirm.
- Coordinate and sight paste buttons.
- Get GPS; Open in Google Maps (pins).
- Status line messages.
- Window-close and project-switch auto-save.
- Backups.
- External-change detection (§4.8).

**Acceptance (`--selftest m3-edit` on TH):**
1. Edit the Title of pin X, then select pin Y. Reloading the xlsx from disk shows the new title, and the status line reads "Saved.".
2. `NEW_ITEM` at (51.5, −0.12): the new ID is max+1 (image-name aware), Title "New Item", Score "0", current year, appended as the last row, `stats.selection` on it.
3. Delete with an auto-yes confirm removes the row, and that pin's PNGs are in `_deleted\`.
4. Pasting `"51.5007, -0.1246"` moves the pin (`stats`) and updates the xlsx. Pasting `"abc"` gives a status error and no change.
5. With the xlsx held open, a save produces the status error and the item stays dirty. After the file is released, the next switch saves it.
6. `--culture de-DE`: the coordinates display with `.`, and saving round-trips the exact doubles.
7. Closing the window with unsaved edits saves them. With the xlsx locked, the first close is blocked and shows "Save failed: …"; a second close asks "Close without saving?".
8. After this scenario, the saved xlsx still passes the M1 format assertions.
9. A first save creates exactly one backup set under `<name>_data\_backups\`.
10. Keyboard (K-01):
    - The Down arrow in PinList saves the dirty pin, then selects the next one.
    - Delete with focus in the DEBUG log does nothing.
11. Two SELECTs for the same pin (mousedown and then click) load the form once, and the second is a no-op (F-47).
12. New List at a fresh path creates `X.xlsx` and `X_data\images\` immediately. Opening an xlsx that has no sidecar loads its pins and creates nothing until the first area, path or image write.

### M4: areas

**Build:**
- Create Area and Create TL Area, from both the map menu and the area menu.
- Corner drag.
- Delete Area (menu without confirm; key with confirm).
- Area field saves (Score recolours).
- Open in Google Maps for areas.
- The area image slot (single image; it takes images in M6).

**Acceptance (`--selftest m4-areas` on CH):**
1. `CREATE_AREA` at point P: `areas.json` gains `{"SizeMeters":200,"IsTL":false,"Corners":null,"ID":"A{n}",…}` with BR = P, in the exact key order of §4.3.
2. `AREA_MOVED` with the Title field dirty: the Corners are written, and the Title remains dirty with its typed value intact. **This is the fix check.**
3. A TL area is orange whatever its Score, and its sidebar shows the TL grid.
4. For 50 pins, JS `stats` inside/outside results match `AreaGeometry` on the dragged quad.
5. `DELETE_AREA` from the menu applies with no confirm. DELETE_SELECTED on an area shows the confirm "Delete this area?".

### M5: paths

**Build:**
- New Path, Extend Path, Insert Pin, Add Route Node, Delete Pin, Delete Path.
- Node drag.
- PATH sidebar list.
- Copy Pin and Paste Pin (with image copy).
- The paste latch.
- Deferred redraw during drags.

**Acceptance (`--selftest m5-paths` on BOE and CH):**
1. `CREATE_PATH`: a new P{n} with PN{k} "Path Start" and PN{k+1} "Path Point", 100 m apart (±0.5 m, equirectangular), and not selected.
2. INSERT with `segIndex = 2` inserts at index 3, including on a self-crossing path where the old nearest-segment rule would pick another segment.
3. DELETE_PATH_NODE on a 2-node path removes the whole path.
4. Copy a route node and paste it: the new node has a new PN ID and `IsRouteNode = true`. Copying a node that has images produces `_NNN` copies.
5. `PATH_NODE_MOVED` for node B while pin A is dirty: A is saved first, B becomes selected, and B's coordinates are persisted.
6. The paste latch is off after a project switch.
7. Screenshot `path-render.png` matches the old styling on inspection: spectrum lines, black outlines, pin sizes and route dots.

### M6: images

**Build:**
- Drop zone (all formats in B-04).
- Paste image.
- Delete Image.
- DDG popup.
- Fetch Image (the original screenshot crop, with a fixed 544×740 capture view).
- Fetch All Missing with Stop.
- `lookedat.txt`.
- Thumbnail invalidation.
- Area images.

**Acceptance (`--selftest m6-images` on TH):**
1. Programmatically dropping an 800×600 PNG file saves a 600×600 `{id}_{ts}.png`. The previous file moves to `_deleted\`, and the thumbnail updates.
2. A base64 `data:` URI and a percent-encoded `data:` URI both save.
3. Start a URL import (a local test HTTP server with a 2 s delay), then change the selection: the image lands on the **original** ID.
4. Fetch Image for a pin with Search "Big Ben London": the capture bitmap is **544×740 px** and the saved PNG is **401×401**, matching the user's existing fetched images. The image is displayed, and `lookedat.txt` gains the ID exactly once. `fetch.png` is attached so the user can confirm it is the same thumbnail-overview look.
   - A pin with a blank Search and Title "Big Ben" also fetches an image (the Title fallback).
   - A pin with both blank is skipped with a status fact, and its ID is written to `lookedat.txt`.
   - A fetch against a blank page saves nothing and leaves the existing image in place.
   - Fetch Image and Fetch All Missing are disabled while an area or a path node is selected.
5. Fetch All Missing with 3 missing pins makes 3 attempts, and each pin in turn becomes the selection. Stop works mid-run. Pending form edits were saved before it started.
6. Paste with a PNG-format clipboard image works, and so does a DIB-only image (no black result).
7. **Manual check (listed in HANDOVER.md for the user):** dragging an image from the DDG popup into the drop zone saves it.

### M7: CSV import

**Acceptance (`--selftest m7-csv` plus unit tests):**
1. File mode (sandbox CSV with 5 rows, including a blank ID and a duplicate ID) creates a new xlsx at the chosen path. IDs are kept, and the blank and duplicate are replaced with max+1. The map fits.
2. Clipboard mode appends N rows with renumbered IDs.
3. A CSV produced by searchmap's `buildCsv` (including `""` escapes and embedded commas) round-trips exactly.
4. With no project open, clipboard mode leaves a status fact and changes nothing.
5. File mode with a CSV that fails to parse leaves the current project, and its xlsx path, untouched (F-46).
6. A Prompt-Builder-style CSV with blank lines and spaces after the commas imports exactly the right number of rows with trimmed values.

### M8: Export Path (auto) and capture infrastructure

**Build:**
- The `window.vmap` capture API.
- `CaptureService`: cover, auto node, idle, crop, `setExportMode`, save and restore of the view.
- `ExportImageSelector`, `PathExporter`, `DocxWriter`: a line-for-line port of cs:2369-2597 and cs:3260-3534.
- Status and error handling.
- Re-prompt when the write fails.

**Acceptance:**
1. **Golden structure.** `--selftest m8-export` on CH and BOE (choice Auto) writes a docx. A `DocxSignature` of it is compared with the golden file. The signature is the body children in order: kind, page-break count, `w:br` count, text, and drawing extents.
   - Everything must be equal, **except the cover drawing's `cy`**, which depends on the window.
   - CH has 99 body children. Node captures are 2650000×2650000, and the path title "New Path" is alone on page 2.
   - BOE has 10 exported nodes, and its 2 route nodes are absent.
2. **Synthetic (unit, no WebView).** A generated project with a 7-pin area with images, a TL area with 6 images, an orphan pin and a route node produces:
   - An image row with the 5 pins that have the longest Descriptions, in stable order.
   - A 5-column TL grid of 2 rows with 4 padding cells.
   - A second TL area with 3 images gives a 3-column, 1-row table with no padding cells.
   - An "Appendix" page followed by the orphan page.
   - The route node skipped.
   - A pin with a blank Year has the GPS line `GPS: lat, lng` with no `Year:` prefix.
   - A Description containing `\u0001` saves without error, with the character stripped.
3. The captures are JPEG q80, and the node captures are square. The pixel check shows them non-blank, and no `#f1c40f` sight ring is present when a sight is set.
4. `getView` returns the same view before and after the export.
5. Exporting to a locked target keeps the captures, re-opens the save dialog, and the second path succeeds.
6. Exporting twice in a row is refused while the first export is running (re-entrancy guard). During the export, the Save, Delete and list commands report `CanExecute == false`.
7. Two consecutive `fitPoint` captures 150 m apart at z22 give different images. This proves `whenIdle` waits for the GL map to reach the new centre.
8. A path made only of route nodes is refused by the guard with a status fact (F-52).

### M9: manual snip

**Acceptance (`--selftest m9-snip` on CH):**
1. `beginSnip` shows the banner with the label "Node 1 of 8 — Path Start", and **Auto** and **Cancel Export** buttons. There is no hint line.
2. A synthetic `SNIP_RESULT ok {x:100,y:80,w:300,h:200,vw,vh}` gives a JPEG of `round(300·bmpW/vw) × round(200·bmpH/vh)`, embedded fitted inside 8 cm.
3. `auto` for one node gives the auto capture (2650000 EMU) for that node only.
4. `cancel` means no file is created, and the map returns to its pre-export view.
5. While armed, `test.post SELECT` is ignored, and JS rejects path-pin drags.
6. **Manual check for the user:** a real right-drag snip, a wheel zoom during framing, and Esc.

### M10: Area Search window

**Acceptance:**
1. The window opens at min(1920×1290, the work area) and loads `https://vmap.example/search/searchmap.html`. The overpass-turbo iframe loads.
2. The selftest runs the page's `buildQuery` for amenity / place_of_worship / "Cambridge" / "United Kingdom" / name "" and compares the result with this exact string, joined with `\n` (search:1067-1104):

   ```
   [out:json][timeout:60];
   area["name"="United Kingdom"]["boundary"="administrative"]->.country;
   area["name"="Cambridge"]["boundary"="administrative"]->.searchArea;
   (
     nwr["amenity"="place_of_worship"](area.searchArea)(area.country);
   );
   out tags center;
   ```

   It also checks two more cases: no country (the `.country` line and `(area.country)` are both absent), and a name filter (`["name"~"x",i]` appended after the base filter).
3. With a sample Overpass JSON and then a sample GeoJSON placed on the clipboard, the selftest calls `window.__onDataCopied()` directly through `ExecuteScriptAsync`. This exercises READ_CLIPBOARD → `__deliverClipboard` → `buildCsv` → COPY without the macro. It must **not** click `#copyData`: inside the host that posts MACRO_DATA_COPY, which clicks into the overpass-turbo iframe and presses Ctrl+A/Ctrl+C, overwriting the sample.
   - The expected CSV is on the clipboard: the header, blank IDs and 7 dp coordinates.
   - Importing it through the clipboard mode adds N pins.
4. No placeholders, tooltips or hint strings remain. A grep over the shipped `wwwroot` finds no `title=`, `placeholder=`, `emptyHint`, `hintline`, `pick a feature type`, `Import CSV` or `Automation only works`.
5. **Manual check for the user:** Paste and Run and the Copy Data macros against the live overpass-turbo.

### M11: Prompt Builder

**Acceptance:**
1. The window opens at min(900×1200, the work area).
2. `generate()` with the defaults equals the expected 11-line text (D-38).
3. Copy puts the text on the clipboard and shows the "Copied" toast.
4. There are no requests to Google Fonts, and the local fonts render.

### M12: basemap polish, packaging

**Build:**
- The layers-control picker and its persistence.
- Automatic fallback.
- The `EsriEnabled` flag.
- `dotnet publish -c Release -r win-x64 --self-contained false -o C:\Users\swill\source\repos\VMap\publish`.
- A final sweep of §6 with every row ticked in HANDOVER.md.
- With the user's OK: a Desktop shortcut `VMap.lnk` pointing at `publish\VMap.exe`.

**Acceptance:**
1. The provider choice persists across a restart.
2. A selftest that blocks `tiles.openfreemap.org` falls back to OSM within 20 s and shows the status fact. It blocks through `WebResourceRequested` if M0 showed that the host filter sees worker requests; otherwise a `transformRequest` rewrites the tile host to `https://blocked.invalid/`.
3. The published exe opens a TH fixture copy.
4. The published exe runs a full cycle on a fresh scratch project in `.sandbox`: New List (the sidecar is created), New Item, image paste, area, path with a route node, then an auto Export whose docx passes the M8 structure checks.


---

## 9. Fixes carried over, and quirks preserved

### 9.1 Fixes (the old behaviour → VMap)

| # | Old defect | VMap | Ref |
|---|---|---|---|
| F-01 | HTML only in `bin\Debug`; CDN Leaflet; `about:blank` origin | `wwwroot` in source; vendored; virtual host | D-9 §1–3 |
| F-02 | CARTO needs a key | Keyless providers with fallback | D-02 |
| F-03 | No READY handshake; F5 wipes the map | READY with re-push; accelerator keys off | D-9 §4 |
| F-04 | Culture-formatted doubles in scripts and fields | Invariant everywhere; JSON arguments | A, B-5 §7, D-9 §5 |
| F-05 | The WebMessage handler has no try/catch | A try/catch per message; global handlers | A |
| F-06 | Snapshot re-baselined after a node or corner drag loses other unsaved edits | Re-baseline only the coordinate field | B-32, B-40 |
| F-07 | No auto-save on New, Load, Import, window close, Fetch All, Fetch Image, Export, New Path or structural deletes | Auto-save before all of them | A, B-52 |
| F-08 | Stale PATH sidebar and image panels after load or ClearUI | Derived from the selection | A-03, A-41 |
| F-09 | A save failure is logged silently; not atomic | Status error; atomic; the item stays dirty | A-33 |
| F-10 | A JSON load failure leads to an empty list, then `[]` overwrites the file | Poisoned store; never overwritten | A-34/35 |
| F-11 | A bad numeric xlsx cell fails the whole load | Tolerant reads | A-32 |
| F-12 | CSV parser mishandles `""` and newlines; culture numbers | RFC 4180; invariant | A-15 |
| F-13 | CSV file import keeps blank or duplicate IDs | Filled with max+1 | A-13 |
| F-14 | The DRAG_IMAGE bridge is dead | Removed; native drag-out handled | B-02 |
| F-15 | Fetch Image doesn't purge, so the new image is hidden | One ID-bound save that purges | B-10 |
| F-16 | Async drop, download or fetch lands on whatever is selected when it finishes | Target captured at the gesture | B-04 |
| F-17 | Fetch uses a fixed 2 s wait, the crop depends on whatever size the layout gives the view, and blank shots are saved | Same crop, a fixed 544×740 capture view, NavigationCompleted also awaited, non-blank check | B-10 |
| F-18 | Fetch uses the stale saved Search term | Auto-save first | B-10 |
| F-19 | Paste Pin drops IsRouteNode; the clipboard survives a project switch | Flag copied; cleared on switch | B-46/47 |
| F-20 | Nearest-segment recompute can pick the wrong segment where paths cross | `segIndex` from JS | B-42 |
| F-21 | DeletePathNode `highlightPath(null)` steals the highlight | Selection re-asserted | B-44 |
| F-22 | The ring is lost after New Item or the S/Y toggle | Selection re-applied after every redraw | B-24/25 |
| F-23 | Selecting a path by its line shows no ring on the node that is selected | Ring on node 0 | B-38 |
| F-24 | Images are hard-deleted (purge, Delete Image, item deletes leave orphans) | Moved to `_deleted\`; item deletes move theirs too | B-07/09/34 |
| F-25 | max+1 IDs reuse a deleted ID and inherit its orphaned image | Max also taken over image file names | B-49 |
| F-26 | The `{id}_*.png` glob can collide on prefixes | Strict regex | B-08 |
| F-27 | A new HttpClient per call; fixed Chrome/124 UA; `data:` assumed base64; case-sensitive schemes | Shared client; real UA; both encodings; case-insensitive | B-04 |
| F-28 | `Clipboard.GetImage` alpha gives a black image | PNG first; DIB flattened | B-06 |
| F-29 | Popup geometry mixes device pixels and DIPs | DIPs from the map bounds | B-01 |
| F-30 | Fixed 1,400 ms settle | Idle wait | C-08 |
| F-31 | The map is found by scanning `window` | `window.vmap` | C-07 |
| F-32 | The sight circle and menu leak into captures; the view is not restored | `setExportMode`; view restored | C-30, D-30 |
| F-33 | Export has no re-entrancy guard and auto mode doesn't lock input | Guard; input locked | A-27 |
| F-34 | A locked docx target loses the whole snip session | Captures kept; re-prompt | C-04 |
| F-35 | During a snip, JS still selects and drags | JS gating | D-29 |
| F-36 | Every pin save rebuilds every layer and rebinds the list | Per-layer pushes; INPC | A-44, D-25 |
| F-37 | Fitting a single pin zooms to z22 | maxZoom 18 | D-24 |
| F-38 | Menu uses `innerHTML`, isn't clamped, and stays open | `textContent`; clamped; hidden on Esc, move and zoom | D-09 |
| F-39 | Open in Google Maps on an area uses a stale closure | Looked up by ID | D-12 |
| F-40 | A non-numeric Score renders black | `#808080` | B-26 |
| F-41 | Two C# copies of point-in-area plus JS with different legacy sizes | One rule | B-23 |
| F-42 | Unbounded debug log; synchronous `Dispatcher.Invoke` | Bounded, async, file sink | A-46 |
| F-43 | Area Search window 1920×1290 and Prompt Builder 900×1200, fixed | Capped to the work area | C-32, C-45 |
| F-44 | The data lives only in `bin\Debug` (at risk from a clean) | A `<name>_data\` sidecar beside the xlsx; backups inside it | A-47 |
| F-45 | A failed load half-switches: empty list, old markers still drawn, `_xlsxPath` already changed (cs:1045-1091) | Load into a new `Project`; swap only on success | A-11 |
| F-46 | CSV file import switches the project before parsing; a later Save can write the old list into the new file (cs:2089-2114) | Parse and validate first, then switch | A-13 |
| F-47 | SELECT arrives twice per click and reloads the form each time (map:895-905, cs:164-191) | Same-pin SELECT is a no-op | §5.2 SELECT |
| F-48 | WPF buttons, lists and the Delete key stay live during an export | All main-window commands disabled while exporting | C-30 |
| F-49 | A page reload during a snip leaves `_pendingSnip` set, so every later map message is ignored | Cancel on READY, `ProcessFailed` or window close | §5.5 |
| F-50 | Serialising bridge payloads in camelCase would silently break every marker (a rebuild trap, not an old bug) | One shared PascalCase `VMapJson.Options` | §5.1 |
| F-51 | Auto node captures JPEG-encoded twice; a minimised window may capture nothing | Crop the PNG, encode once; restore and activate before capturing | C-09 |
| F-52 | A route-node-only path passes the export guard and exports an empty document | Guard counts exportable nodes | C-01 |
| F-53 | XML-invalid characters in text make the docx `Save` throw after all captures | Stripped per run | C-29 |

### 9.2 Quirks deliberately preserved

- **Auto-save and selection**
  - Silent auto-save on every switch; there is never an unsaved-changes prompt.
  - Pins and path pins select on press. A right-button press also selects a path pin.
  - Areas select by their fill only, and right-clicking an area does not select it.
- **Delete behaviour**
  - Context-menu deletes (area, path, path pin) and Delete Image have **no confirm** (Q5).
  - The Delete key and button confirm, using "Delete this area?", "…route node?", "…path point?" or "…pin?".
  - Delete is ignored while a TextBox has focus.
  - Deleting a node from a 2-node path deletes the whole path.
- **Image rules**
  - The oldest image wins.
  - Images are square-cropped at source resolution, with no size cap.
- **IDs and default names**
  - IDs are max+1 (pins numeric, A#, P#, PN#).
  - Default values: "New Item" (Score "0", which renders brown), "New Area" and "New TL Area" (Score "1", SizeMeters 200), "New Path" with "Path Start" and "Path Point", "Route Node".
- **Areas**
  - The BR anchor, corner offsets relative to it, and the default 200 m square extending north and west.
  - TL areas are orange, own no images and get their own export pages. Pins inside a TL area get no appendix page, but can still appear in a node's image row.
- **Paths**
  - New Path does not select the new path.
  - Extend and Insert highlight without recentring. Pin-list clicks recentre to at least zoom 6; path-list clicks don't.
  - Paste Pin uses the click point, not the copied coordinates.
  - Route nodes are excluded from the export but still bend the drawn line.
- **Lists and display**
  - The pin list stays in spreadsheet order with no sort or filter.
  - Colour mode is not persisted and starts in Score mode.
  - The Year ramp uses C# strict min/max with JS lenient `parseInt`.
  - The path-node preview grid rule differs from the export row rule (B-15).
- **Formats**
  - The xlsx is rebuilt from scratch on every save: one "Locations" sheet, so any extra sheets or formatting the user adds in Excel are lost, exactly as before. This keeps the file byte-compatible with what videoMap writes.
  - Get GPS: 7 dp, `"lat, lng"`.
  - Export GPS: 6 dp.
  - The DDG query is quoted for an exact phrase.
- **Export**
  - It covers the whole project, framed on the cover.
  - Node captures are 2,650,000 EMU, framed at z22 with a 0.5 crop.
  - The path title sits alone on page 2, and "Appendix" sits alone on its page.
  - The empty line is a paragraph holding a single break, and each page-break paragraph leaves a blank line at the top of the next page.
  - There are no styles, settings or section properties, so the page size follows Word's defaults (A4 on this machine).
- **Misc**
  - `lookedat.txt` is written and never read.
  - Several popups can be open at once.

### 9.3 Dropped

- **Hint texts** (Appendix A).
- **Tooltips**: "Paste image from clipboard", "Fetch an image for every normal pin that has none yet", "Fetch a placeholder image for the selected pin".
- **Dead code**: the DRAG_IMAGE bridge, `__initialPlace`, `selectArea`/`selectPath`, `areas[]`, the unused capture helpers, `CropToSquarePng`, `MakeSpacerParagraph`, `IsLookedAt`, `_suppressDirtyPrompt`, the always-true confirm and its cancel branches, and the unreachable path-node branches in LoadImages and Paste.
- **Stale comments**: "white pins joined by white lines" (cs:41, 1611, 3986), "resizes the circle" (cs:1439), "CapturePreview only emits PNG" (cs:2933), "CARTO tiles" (cs:3546, 2271), "≈2.65 cm" (cs:2283), and "restore the view" (cs:2326), which is now actually implemented.

---

## 10. Risks and open questions

### Risks

| Risk | Mitigation |
|---|---|
| The user has not installed the .NET 10 SDK | M0 is blocked until they do. If they decline, the build switches to the fallback before M0 starts: `net8.0-windows` built with SDK 9.0.102, `VMap.sln` instead of `.slnx` (`.slnx` needs SDK 9.0.200 or later), `LangVersion 13`, field-based `[ObservableProperty]` instead of partial properties, and no C# 14 features (the `field` keyword, extension members). .NET 8 support ends on 10 Nov 2026, so this is a stopgap. |
| OpenFreeMap is donation-funded with no SLA | Fallback to OSM (§7). A self-hosted or PMTiles provider can be added later through `basemaps.json`. |
| The MapLibre and plugin version pairing (UMD vs ESM) | Settled: `maplibre-gl@5.24.0` (UMD) with `@maplibre/maplibre-gl-leaflet@0.1.4` (§7). M0 confirms that they load. |
| The vector GL layer lags the Leaflet view (32 ms throttled sync) | `whenIdle` forces a sync and checks the centre (§7); M8 check 7. |
| WebGL may not appear in `CapturePreviewAsync` | M0 pixel check. Fallback: set `preserveDrawingBuffer` in the GL options, or use CDP `Page.captureScreenshot`. |
| DDG changes its results layout | The overview crop is a fixed region, so a layout change shifts what it frames. The constants live in one place, and the log records the capture size and the crop rectangle. |
| overpass-turbo UI changes break the pixel macros | The macro offsets are kept in one block (search:1138-1146). Q4 proposes the direct Overpass API instead. |
| The xlsx is edited in Excel while it is open in VMap | External-change detection refuses the write (§4.8). |

### Decisions (the user's answers, 26/09/2026)

1. **.NET 10 SDK:** installed (10.0.401). The target is `net10.0-windows`.
2. **Basemap:** the OpenFreeMap default is fine. Esri stays off (opt-in flag only).
3. **Data location:** each new map stores its images and data beside the xlsx in a subfolder: `<name>_data\` with `images\` (§4.1).
4. **Area Search:** keep the overpass-turbo macros. Direct Overpass queries "hang a lot".
5. **Map-menu deletes:** keep them with no confirmation.
6. **Old data:** "the old data is unimportant, only need the structures for creating new data". There is no relink tool and no path rename, and M13 is dropped.
7. **Export capture zoom:** keep z22.
8. **Fetch Image:** keep the original screenshot mechanic. It "captures multiple image thumbnails to give a small overview of available images" (B-10).
9. **Start-up:** start empty, with no auto-reopen.

---

## Appendix A: UI strings

**Kept verbatim.** These are labels, names, prompts and facts.

- **Window titles**: "VMap", "Search: {term}" (the DDG popup, cs:563), "Area Search" (cs:3663), "Prompt Builder" (cs:3600).
- **Colour cues** (not text, but kept): the S/Y button background is `#d35400` in Score mode and Black in Year mode (cs:115-117). The "Delete Image" menu item is red (xaml:554-556).
- **Window and sidebar**
  - "PINS" / "PATH", "🔍 Search", "New List (.xlsx)", "Load List (.xlsx)", "Import CSV (.csv)", "Build Prompt".
- **Form**
  - Labels: TITLE, SCORE, YEAR, COORDINATES, DESCRIPTION, INFO, SEARCH TERMS, SIGHT TITLE, SIGHT GPS, IMAGES, AREA IMAGES.
  - Buttons: "P", "S"/"Y", "🔍", "Fetch Image", "Fetch All Missing" ("Stop" while running), "Copy Pin", "Save", "Export Path", "Delete", "▲ DEBUG"/"▼ DEBUG", "Delete Image".
- **Map menus**: "New Item here", "Create Area", "Create TL Area", "New Path", "Get GPS", "Open in Google Maps", "Delete Area", "Insert Pin", "Add Route Node", "Paste Pin", "Delete Path", "Extend Path", "Delete Pin".
- **Confirms**: "Delete this area?", "Delete this route node?", "Delete this path point?", "Delete this pin?" (caption "Confirm", Yes/No).
- **Choice dialogs**: "Import CSV" (File / Clipboard / Cancel) and "Export Path" (Manual / Auto / Cancel).
- **Snip banner**: the label "Node {i} of {n} — {title}", plus "Auto" and "Cancel Export".
- **Default names**: "New Item", "New Area", "New TL Area", "New Path", "Path Start", "Path Point", "Route Node", "(untitled)", "(untitled area)", "Path", "Appendix".
- **Area Search**: "DISCOVERED ITEMS" and the form labels. **Prompt Builder**: "List Builder" and "Output".

**Dropped** (usage hints, placeholders, subtitles):

| String | Source |
|---|---|
| "Drag an image here" | xaml:533 |
| "This path node is not inside an area." | xaml:593 / cs |
| "No images in this area's nodes yet." | cs:1296-1326 |
| "Route node — shapes the path only. Not exported and holds no images." | cs:1302-1307 |
| "No pins with images inside this TL area yet." | cs:1332-1351 |
| "Pan/zoom as normal, then **right-click-drag** the capture box." | map:947 |
| The explanatory body text of the Import CSV and Export capture-mode prompts | cs:2084, cs:2318-2320 |
| "Open or create a project first, then import from the clipboard to add to it." | cs:2118; becomes the status fact "No project open." |
| The "Right-click a path segment to Paste Pin." sentence of the Copy Pin log | cs:1952-1984; the log keeps "Copied path pin {id}." |
| "position the map, then right-click-drag the capture box." in the manual-capture log | cs:3149 |
| searchmap placeholders "e.g. Cambridge", "e.g. United Kingdom", "(optional)" | search:411-428 |
| The searchmap hint "Use “Import CSV” in the main app." The status keeps "Converted N feature(s) → CSV on the clipboard." | search status text |
| searchmap `#emptyHint` "Run the query in overpass-turbo, copy the JSON from its Data tab, then press “Copy Data” to convert it." The empty list stays empty. | search:451-454, 1371 |
| searchmap `.hintline` "Copies the converted CSV to the clipboard, ready for “Import CSV” in the main app." The div is removed. | search:462-465 |
| searchmap `#ql` placeholder "// pick a feature type and enter a town/city above". It shows an empty string when there is no query. | search:471, 1109 |
| searchmap button label "Copy Data (from clipboard JSON)", which becomes "Copy Data" | search:460 |
| searchmap tooltips "Top-level feature category to search", "Copy the whole log to the clipboard", "Clear the log", "Show/hide the log" and `del.title` "Remove from data". All `title=` attributes are removed. | search:391, 478, 481, 482, 1397 |
| searchmap non-host status "Query copied. (Automation only works inside the app.)", which becomes "Query copied." | search:1207 |
| generator subtitles "Research parameters" and "Generated command" | gen:204, 253 |
| The three button tooltips | xaml:453, 475, 495 |

**Status and log messages** are the old `Log()` strings, trimmed to facts. Examples: "Saved.", "Save failed: {file} is locked.", "Image saved.", "No image in clipboard.", "No item selected.", "Fetch complete: {n} added.", "Export written: {file}", "Export cancelled.", "{file} changed on disk; not saved."
