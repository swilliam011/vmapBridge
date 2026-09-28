# VMap: handover

A living build log. The plan in `docs\VMAP-PLAN.md` (v1.2) is the authority, and this file records what was built against it, any deviations, and what was found.

## Milestones

### Android companion and single-file mobile export (28/09/2026)

- Added `android/`: native Java Activity, packaged Leaflet 1.9.4 in a restricted WebView, Android file picker and bounded XLSX ZIP/XML reader. Square map at the top (1080×1080 verified on OPPO), all controls/legend/details in a separately scrolling lower panel. Last successful map is kept privately; imports never write to the selected source. No edits, accounts, synchronization, background location or desktop sidecar image dependency.
- Pins switch between the desktop's exact Score and Year ramps. Path colours are per segment, green→yellow→red (single segment yellow), including route nodes in order. `src/VMap.MobileExport` copies the original workbook and adds `VMapPaths` with ordered nodes, all info fields, route flags and outgoing SegmentColor. Normal desktop XLSX has pins only; the original desktop persistence and running desktop app are unchanged. Export rejects existing destinations and invalid input. `tools/Export-VMapMobile.cmd` opens source/save pickers; the delivery contains its executable dependencies.
- Clicking a pin alone triggers optional thumbnail loading from the first URL in Info/Search/Sight/Description. Direct raster URLs and Open Graph/Twitter image metadata are supported, including relative metadata URLs. HTTPS-only transport (HTTP attempted as HTTPS), bounded redirects/bytes/timeouts, public-host checks, sampled decoding, max320px JPEGs, max128 files/16MB cache. Original images/pages are never written to storage. Selection revisions suppress stale results. Login/JS-only/no-metadata/blocked pages fail gracefully. No bulk fetch.
- Foreground native GPS/network updates, runtime fine/coarse permission support, accuracy marker and recenter. Updates are removed and old location marker cleared on backgrounding. Actual OPPO location callbacks worked (reported accuracy reached7m); provider unregisters verified from Android's location log. Permission-denied/location-disabled branches remain manual checks: the OPPO refused shell permission resets, so no permission settings were changed by that attempted check. No outdoor movement accuracy test.
- Installed the initial debug build, then upgraded in place to the signed non-debuggable release using signing certificate lineage; no uninstall/data wipe of VMap. Target OPPO Find X3 Pro CPH2173, Android14/ARM64. Endpoint changed from `192.168.1.107:41845` to user-provided `192.168.1.107:38069`. Initial pause due to concurrent phone use/offline connection was resolved. Final package `uk.vmap.companion`, versionName1.0/versionCode2. Pulled installed APK hash equals delivery: `56E4882ECACFD75E7705D0035374AD82C7082F47CBC43312F8EB49686E5BEFDB`.
- Delivery: `publish/VMapAndroid/VMap-1.0.apk`, `publish/VMap-Android-1.0.zip` (APK + PC exporter/launchers + instructions), `docs/ANDROID.md`. Signing key/password/lineage are ignored under `.sandbox/mobile/signing`; back up privately before deleting this checkout. They are **not** in the delivery ZIP. Build script reuses them for compatible updates. MinSDK26/target34; existing local JDK17/Gradle8.7/SDK34 used, no desktop restart.
- Verification: Android release build and lint clean; signature verifies v2/v3. Eleven parser tests; eight export/parser assertions (counts, order, flags, colours, information) plus overwrite refusal/source and paths hashes unchanged. 240 JS colour comparisons against actual desktop functions plus anchor cases. Ten on-device thumbnail instrumentation checks (metadata, URL/no-URL, 2400×1600→320×213 decode, invalid image, cache count/bytes). Packaged exporter executed successfully. Existing desktop test executable:150/150 passed. An initial `dotnet test --no-build --nologo` invocation discovered zero tests with the repository's MTP setup; invoking `VMap.Tests.exe` ran the actual suite successfully.
- Phone UI checks: real picker loaded downloaded Butler Buildings copy (80 pins), path fixture and thumbnail fixture; pin/path-node details below map, panel scroll leaves map fixed; score/year toggle and segment colours visually verified; direct image and webpage metadata previews fetched only after pin clicks, then cache-hit verified; live location and foreground lifecycle verified. Source Butler workbook read only. Final phone state restored to downloaded Butler Buildings copy; generated test APK/helper and Download fixtures removed. Test reports/screenshots/fixtures retained under `.sandbox/mobile` and `.sandbox/mobile-tests` on PC.

### Larger square image preview and restart recovery (27/09/2026)

- The details form and image region now share a scrolling flow, removing the stretch-row gap above IMAGES. The single preview scales down from a 480×480 square to available pane width/viewport height. Save/Export Path/Delete sizing is unchanged and their row stays pinned. Long descriptions can require scrolling to see the whole photo; image crop/storage are unchanged.
- During restart verification the shared WebView2 profile was held by a leftover VMap browser and startup failed with `0x800700AA` (resource in use). MainWindow now disposes its map control on close. The Bridge launcher additionally recovers same-user VMap browser processes only when no VMap app exists, then waits for their exit before launching. It does not remove browser profiles or touch other apps' browser processes.
- Updated Bridge build: 0 warnings/errors. Verified live `mapReady: true`, map selection acknowledgement, visible basemap/pins, enlarged image and reachable pinned actions after recovery. No extra cosmetic tests added. Restored Butler Buildings, selection 45, 80 pins/61 active images. All 64 pre-update project/sidecar file hashes remained unchanged. Uses the existing VMap Bridge shortcut and MCP configuration; no MCP tool reload required.

### MCP pin image attachment (27/09/2026 follow-up)

Connector 0.2 adds `vmap_attach_pin_image` (explicit pin, absolute local file or direct HTTP/HTTPS URL) and `vmap_get_pin_image` (active files/displayed image, sizes and SHA-256). Reuses the UI's decoding/cropping/storage/refresh pipeline. Attach only fills an empty slot and never replaces an existing image. Before persistence, asynchronous loads recheck project/pin identity, revision, busy/dirty/pending-save state and image ownership. Image metadata participates in revision checks, and stable request receipts prevent repeated attachment. Image-save and cache/panel-refresh outcomes are separate. Ordinary UI image replacement behavior is preserved.

Fresh checks: build 0 warnings/errors; **150 unit tests**, **13 image-MCP checks**, **31 bridge regression checks**, **13 existing image-UI checks**, all passed. Tests used disposable projects. Butler Buildings was reopened with its original 80 pins and selection 76, clean state; recorded workbook/sidecar hashes remained unchanged. No test image was attached to the user map. `NewMap.xlsx` was absent at the supplied Desktop path before this follow-up and was not touched. The updated app is running and the registered MCP executable is unchanged; clients need to restart/reload their MCP connection to discover the new tools. See `docs/LOCAL-MCP.md` for arguments, results and report paths.

### Direct local MCP bridge (27/09/2026)

Implemented in an isolated Codex worktree, based on `f384a25` including live reload. The source checkout was clean and unchanged. No real user maps were opened or modified; all tests used new projects or copied frozen fixtures under this worktree's `.sandbox`.

- `VMap.Mcp` is a local stdio MCP adapter; `VMap.Bridge` contains the bounded transport, tool catalog and validation. Opt-in `VMap --bridge <endpoint>` owns a current-user-only named pipe. UI-dispatched operations reuse app models, IDs, saving and map refresh. There is no external XLSX editing wrapper.
- Nine tools: app state, paginated lists, exact item reads, project create/open, pin create/patch, normal/TL area creation, selection/focus (including path nodes). Project tokens and revision checks prevent wrong-project/stale writes; session receipts prevent duplicate retries. Busy/dirty/pending-save states refuse mutations. Saved application state and map-page acknowledgement are distinct.
- Paths are readable/selectable; structural path edits, images/fetch, CSV, search/prompt tools, export, area reshaping/deletion and push subscriptions remain future work. Full scope, retry limits, transport limits and extension boundaries: `docs/LOCAL-MCP.md`.
- Added repeatable `m14-bridge` selftest through the actual MCP subprocess, plus validation unit tests. Fresh results: build 0 warnings/errors; unit tests **149/149**, bridge **31/31**, existing live reload **8/8**, existing editing **20/20**. Reports are under `.sandbox/m14-bridge-final`, `.sandbox/bridge-regression-live/report`, `.sandbox/bridge-regression-edit/report`.
- Registered global Codex MCP server `vmap` to this worktree's built adapter with endpoint `desktop`. A normal visible bridge-enabled app was left running on `.sandbox/bridge-demo-20260927-110128/BridgeDemo.xlsx` with two pins created through MCP. Restart Codex's MCP server or restart Codex/open a new chat to load tools. Existing desktop shortcut and source checkout are not replaced. Setup/start/read-only smoke scripts are in `tools/*VMap*Bridge*.ps1` and `tools/Connect-VMapCodex.ps1`.

| M | Name | State | Date |
|---|---|---|---|
| M0 | Skeleton + keyless map | **DONE** (selftest PASS on ofm-liberty and osm) | 26/09/2026 |
| M1 | Data layer and compatibility tests | **DONE** (76 tests green) | 26/09/2026 |
| M2 | Read-only project view | **DONE** (m2-view PASS: TH 16/16, CH 22/22) | 26/09/2026 |
| M3 | Pin editing and persistence | **DONE** (m3-edit PASS 20/20 in en-GB and de-DE) | 26/09/2026 |
| M4 | Areas | **DONE** (m4-areas PASS 12/12) | 26/09/2026 |
| M5 | Paths | **DONE** (m5-paths PASS 14/14 on BOE and CH) | 26/09/2026 |
| M6 | Images | **DONE** (m6-images PASS 13/13) | 26/09/2026 |
| M7 | CSV import | **DONE** (m7-csv PASS 8/8) | 26/09/2026 |
| M8 | Export (auto) + capture infrastructure | **DONE** (m8-export PASS: CH 10/10 incl. golden match, BOE 9/9) | 26/09/2026 |
| M9 | Export (manual snip) | **DONE** (m9-snip PASS 12/12) | 26/09/2026 |
| M10 | Area Search window | **DONE** (m10-search PASS 13/13) | 26/09/2026 |
| M11 | Prompt Builder | **DONE** (m11-prompt PASS 8/8) | 27/09/2026 |
| M12 | Basemap polish, packaging | **DONE** (m12 runs PASS; the whole suite PASS on Debug and on the published exe) | 27/09/2026 |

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

## M1: what was built

- **`Models\LocationData.cs`.** `LocationData`, `AreaData`, `AreaCorners`, `CornerOffset` and `PathData`, with videoMap's shapes and explicit `[JsonPropertyOrder]`. The area's own fields come first, as the old files have them. `Thumbnail` is no longer on the model; it moves to the view models in M2.
- **`Persistence\ProjectLocator`.** Gives the sidecar layout `<dir>\<name>_data\` with `images\`, `images\_deleted\`, `_backups\`, `areas.json`, `paths.json` and `lookedat.txt`. There is no hashing.
- **`Persistence\XlsxStore`.** videoMap's exact layout. It reads shared, by position and relative to the used range. Number columns are read tolerantly: blank is 0, text is parsed invariant then with the current culture, otherwise 0 with a warning. An empty sheet gives 0 pins.
  - The write goes through `SaveAs(MemoryStream)`, then `AtomicFile`. A locked file gives "Save failed: X is locked.". A file changed on disk gives "X changed on disk; not saved.".
- **`Persistence\JsonListStore<T>`.** A file that fails to parse **poisons** the store, and saves are then refused. It also has the changed-on-disk guard. `FileFingerprint` is size plus SHA-256.
- **`Persistence\BackupService`.** Makes one backup set per project per session in `_backups\<yyyyMMdd-HHmmss>\` and keeps the newest 20. It also has `PreserveUnreadable`.
- **`Imaging\ImageStore`.** Uses the strict name regex, with the oldest file (ordinal) winning.
  - `SaveSquare` crops at source pixels, writes the PNG atomically, then moves the older files to `_deleted\`.
  - `MoveAllToDeleted` handles clashes by appending `.n`. `CopyImages` writes `_NNN` copies.
  - `LookedAtLog` is append-once with CRLF.
- **`Domain\IdAllocator`.** max+1 for pins, `A`, `P` and `PN`, and it also counts IDs found in image file names.
- **`Domain\Geometry.cs`.**
  - `AreaGeometry`: corners and point-in-area, using the unified legacy-size rule.
  - `PathMath`: 100 m offset, distance to segment and nearest segment.
- **`Domain\CsvParser`.** RFC 4180 plus the old leniencies. Blank records are skipped, every field is trimmed including outside quotes, quoted headers are matched case-insensitively with the last duplicate winning, LF/CRLF/CR are all accepted, the BOM is ignored, and numbers are parsed invariant then with the current culture.
- **`tools\New-VMapSandbox.ps1`.** Has three modes: `-Xlsx … -Name … [-Freeze] [-Golden …]` converts an old project into the new layout, `-Fixture … -Name …` makes a fresh working copy, and `-KeyOnly` prints the old key. It only ever clears folders inside `.sandbox`.

## M1: results (26/09/2026)

- **Frozen fixtures** in `.sandbox\fixtures`:
  - CH is churches: areas and paths, plus the golden `New Path.docx`.
  - BOE has paths plus its golden docx.
  - TH has 43 images.
  - Each has a `manifest.json` with SHA-256 hashes. The source files' timestamps and sizes were checked unchanged after freezing.
- **Tests: 76 green, 0 skipped.**
  - Real JSON files: 24, of which **13 re-serialise byte-identical**, and 11 legacy files keep every original value and gain only the missing keys. No area has `SizeMeters <= 0`.
  - All 15 real xlsx files load, round-trip field-equal and keep the layout.
  - Geometry agrees with both old point-in-area functions and the old DistanceToSegment on 10,000 random cases.
  - The real Town Halls `data.csv` parses identically to the old parser.
- **M0 selftest.** It still passes (11/11).

## M2: what was built

- **`wwwroot\js\map-layers.js`.** The rendering from videoMap map:146-917, ported: pins and the S/Y colouring, areas and TL areas with corner pins, paths (spectrum segments, forced interleave, content-scaled pins, route dots), the sight circle, and every context menu. The changes:
  - Messages carry IDs. Line menus send `segIndex`.
  - A non-numeric Score is drawn `#808080`; videoMap drew it black.
  - Fitting a single pin stops at maxZoom 18.
  - The menu uses `textContent`, is clamped to the viewport, and hides on Esc, pan and zoom.
  - `clearPathHighlight` also clears a stale node ring.
  - **Press/drag guard:** `setAreas`, `setPaths` and `setSelection` arriving while a path pin or area corner is pressed are queued until release, because `setIcon` mid-press kills a Leaflet drag.
  - `mapState` reports what is drawn (counts, colours, the ring owner, sight) for the selftests.
- **Domain and services.** `Domain\Project` loads the xlsx, stores, images and lookedat off the UI thread; a poisoned JSON store becomes a warning plus a preserved copy. `Services\ProjectService` swaps in a new project only on success. `IDialogService`/`DialogService` handle Load List and remember the last folder.
- **`Imaging\ThumbnailCache`.** Async, frozen decodes: 64 px list thumbnails, 256 px square crops and 480 px panel images.
- **View models.**
  - `Selection`: None, Pin, Area or PathNode, compared by reference identity.
  - `PinItemViewModel` and `PathNodeItemViewModel`.
  - `EditorViewModel`: the nine fields, with invariant shortest round-trip coordinates and the sight field blank when it is 0,0.
  - `ImagePanelViewModel`: Single or Grid mode, derived from the selection. It has the path-node area grid (TL areas included, uncapped) and the TL grid; a route node shows an empty grid. There is no hint text.
  - `MainViewModel`: selection authority. The same object again is a no-op. A pin-list click recentres; a path-list click does not. A line click selects node 0 with its ring. It also handles the S/Y toggle (the ring survives), the lists synced from map gestures, and scroll-into-view.
- **`MapSync`.** Pushes pins, areas, paths, selection, sight and the paste latch on every READY (`StateRequested`) and when asked.
- **`MainWindow.xaml`.** Bound to the view models: lists, the nine fields, S/Y, Load List, progress bar, image panels, and Copy Pin visibility.
- **Selftest `m2-view`.** Run with `--project <sandbox xlsx>`. It reads expectations straight from the files and checks counts, first-marker position, thumbnails, colours (Score ramp, TL orange, Year greyscale), selections by `test.post`, the load-failure path, and a hash of the sandbox before and after (nothing written).

## M2: results (26/09/2026)

- **TH: 16/16.** 21 pins, all 21 with thumbnails.
- **CH: 22/22.** 8 pins, 8 areas, a 1-path of 8 nodes. The ring is on PN1 after a line click and moves with the list.
- **Screenshots** (`.sandbox\selftest\m2-view-*\*.png`) checked by eye: the path spectrum and outlines, the areas, the PATH sidebar with Copy Pin, and the Score-coloured town halls with list thumbnails.
- **Regression.** 76 unit tests and the M0 selftest still pass.

## M3: what was built

- **`ProjectService`.** Routes writes per store (`Save(Store)`) and makes the once-per-session backup first.
  - **Pending stores:** a write that fails (locked, or changed on disk) keeps the edit in memory, marks that store pending, and `RetryPending` writes it on the next switch, save or leave.
  - `CreateEmpty` writes a header-only workbook, then creates `X_data\images\`.
- **`EditorViewModel`.**
  - Per-field baseline and `IsDirty`; `LoadCount` exists for the tests.
  - `ApplyTo` follows cs:1429-1435. Text fields always apply. Coordinates apply only when both parts parse (invariant first, then the current culture, within range, `()`/`[]` stripped, first two parts used); otherwise the stored values are kept, the field is reset to them and the error goes to the status line. A sight field without a comma clears the sight to 0,0.
  - `SetCoordinatesFromMove` re-baselines only the coordinates field (F-06; used from M4/M5).
- **`MainViewModel.Editing.cs`.**
  - Save.
  - **Silent auto-save** in `Select` before every switch, with a retry of pending stores.
  - `ConfirmLeave` for window close and project switch: if the save fails, the first attempt is refused with "Save failed: …" and the second asks "Close without saving?".
  - New List, New Item here (ID is max+1 over pins **and** image names), and Delete (confirm "Delete this pin?"; images go to `_deleted\` unless another pin shares the ID).
  - The P paste buttons: junk changes nothing.
  - Get GPS: 7 dp invariant to the clipboard.
  - Open in Google Maps with the **current** coordinates.
- **Window.** The Delete key is ignored in any TextBox and when the map has focus (the page relays it). `Closing` goes through `ConfirmLeave`, and the buttons are bound to commands.
- **Services.** `IDialogService` gained Save, Confirm, Inform and OpenUrl, and `IClipboardService` retries a busy clipboard. **Selftests use `TestDialogService` and `TestClipboardService`**, so they never show dialogs or touch the user's clipboard, and a temp `settings.json`.
- **Selftest `m3-edit`.** On a fresh TH sandbox. Every expectation is read back from disk.

## M3: results (26/09/2026)

- **Selftests.** `m3-edit` passes 20/20 in both en-GB and de-DE.
  - The new pin got ID **44**: TH has an image for a deleted pin 43, and the image-aware allocator skipped that ID.
  - The locked-xlsx path, the pending retry and both leave-refusal steps were exercised.
- **Unit tests.** 89 green, including 13 new EditorTests.
- **Regression.** M0 and M2 (TH, CH) still pass.

## M4: what was built

- **`MainViewModel.Areas.cs`.**
  - `CreateArea` (Create Area / Create TL Area from the map or area menu). It auto-saves first. The ID is `A{max+1}` over areas and image names. The new area is "New Area" / "New TL Area", Score "1", SizeMeters 200, with the anchor at the click, and it is selected.
  - `MoveArea` (AREA_MOVED). It stores the anchor and corner offsets; a missing offset reads as 0. It then **redraws from the model**, so the drawn quad equals the stored one. If the area is selected it re-baselines only the coordinates field (F-06).
  - `DeleteArea`. From the menu there is no confirm; with Delete it asks "Delete this area?". Images move to `_deleted\`.
  - `AreasLocked`: a poisoned `areas.json` refuses every area edit, and the page is re-pushed to undo any drag.
- **Area field saves** go through `PersistSelected` (areas.json) and recolour by Score. Open in Google Maps for areas came with M3.
- **`ProjectService.Save`.** A poisoned store's failure is no longer marked pending, so it isn't retried forever.
- **`map-layers.js`.** The `areaContains` test hook checks points against the polygon **as drawn**.
- **`tools\Run-Selftests.ps1`.** Runs every scenario on fresh fixture copies: `-Only <scenario>` runs one, and the exit code is 0 only if all pass.

## M4: results (26/09/2026)

- **`m4-areas` on CH: 12/12.**
  - Key order is exactly SizeMeters, IsTL, Corners, ID, … IsRouteNode.
  - The typed title survives a drag still dirty, then saves on the next switch with the corners kept.
  - The drawn quad agrees with `AreaGeometry` on 50 points.
  - TL areas are orange at Score 9 and show the TL grid.
  - Menu delete doesn't ask; key delete asks. The area's image goes to `_deleted\`, and the other areas are byte-unchanged.
- **Full suite** (`Run-Selftests.ps1`): all 7 runs pass (112 checks), and there are 89 unit tests.

## M5: what was built

- **`MainViewModel.Paths.cs`.**
  - **New Path.** "Path Start" goes at the click and "Path Point" 100 m away on a random bearing. It auto-saves first and is not selected (parity).
  - **Extend Path.** Works from the ends only; a middle node gives the status fact. The new end is selected without a recentre.
  - **Insert Pin / Add Route Node.** They go into the **segment the user right-clicked** (`segIndex`), with the nearest-segment rule only as a fallback (F-20), and the new node is selected.
  - **Copy Pin / Paste Pin.** The copy includes `IsRouteNode` (F-19). A paste lands at the click with a new ID, gets `_NNN` image copies, and is selected. The latch clears on project switch.
  - **PATH_NODE_MOVED.** Auto-saves the previous item, selects the node, saves, redraws from the model, and re-baselines only the coordinates.
  - **Delete Pin.** A path left with 2 or fewer nodes is deleted whole. A selected node's selection moves to the node now in its place, without auto-saving the deleted node's form. An unrelated selection keeps its ring (F-21).
  - **Delete Path.** No confirm. Node images move to `_deleted\` unless the ID is still in use.
  - `PathsLocked`: a poisoned `paths.json` refuses every path edit.
- **Delete key** on a node asks "Delete this path point?" or "Delete this route node?".
- The Copy Pin button is bound.
- **`Run-Selftests.ps1`** includes m5-paths on BOE and CH.

## M5: results (26/09/2026)

- **`m5-paths`: 14/14 on BOE and on CH.**
  - The IDs came out as predicted: BOE got P2, PN13 and PN14; CH got PN9 and PN10.
  - Both new paths are 100.00 m long.
  - Insert with segIndex 2 landed at index 3 where the nearest segment was 0.
  - A pasted route node kept its flag, and an image was copied as `_000`.
  - The dirty pin was saved before the node drag.
  - Drawn counts equal `paths.json`.
- **Screenshot** checked by eye: `path-render.png` shows the spectrum, the content-scaled pins and the route dots.
- **Full suite.** 9 runs pass (140 checks), and there are 89 unit tests.

## M6: what was built

- **`Imaging\ImageCodec`.**
  - `Decode` applies EXIF orientation and **detaches** into a frozen Bgra32 pixel buffer, which is safe on any thread (see the traps).
  - `Flatten` drops alpha for clipboard DIBs.
  - `FetchCrop` is videoMap's crop verbatim: (0, 170, 401) at 544×740.
- **`Imaging\ImageInputs`.**
  - `ImageInputReader.ReadDrop` tries UniformResourceLocator(W), then text, then HTML `<img src>`, then a local file, then virtual-file FileContents.
  - `ReadClipboard` tries PNG, then a file, then a flattened DIB, then a URL in text.
  - `ImageDownloader` has one shared HttpClient with the browser's own UA and a DuckDuckGo referer. `data:` URIs decode locally, base64 or percent-encoded ('+' kept).
- **`MainViewModel.Images.cs`.**
  - Drop and paste are fixed to the item **selected at the gesture** (F-16). They save through `ImageStore.SaveSquare`, then refresh the thumbnail and panel.
  - Delete Image moves the displayed file to `_deleted\` with no confirm. The search button uses the Search field only.
  - **Fetch Image** is videoMap's mechanic unchanged, except that a blank capture is never saved: the term is Search else Title, `lookedat.txt` is written every time, and the command is off for areas and path nodes.
  - **Fetch All Missing** selects each pin in turn. The button reads "Stop" and stops after the current pin.
  - `FetchUrl` lets selftests point fetches elsewhere.
- **`MainWindow` (`IImageHost`).**
  - The fetch capture view goes into the drop-zone slot at a **fixed 544×740 device px**. It waits 2 s after navigating, plus up to 10 s more for NavigationCompleted, captures, and always restores the slot.
  - The search popup is titled "Search: {term}", 90% of the map width and of the window height, centred on the map, sized in DIPs from the map control.
  - Drop-zone highlight #27AE60, and the Delete Image menu.
- **`WebViewFactory.BrowserUserAgent`** feeds the downloader.

## M6: results (26/09/2026)

- **`m6-images` on TH: 13/13.**
  - A dropped 800×600 file became 600×600, with the old image in `_deleted\`.
  - Base64 and percent-encoded `data:` URIs both saved.
  - A 2 s URL download landed on the pin selected at the drop, after the selection had moved on.
  - A PNG paste worked, and a DIB paste had mean brightness 127 (not black).
  - **Live DuckDuckGo fetch: 544×740 capture, crop (0,170,401), saved 401×401**, the same framing as the user's 134 old fetches.
  - The Title fallback, the no-term skip, the blank-page case (image kept) and the disabled states all passed.
  - Fetch All Missing selected each missing pin in order after saving edits, and Stop left exactly one pin tried.
  - The search popup has the right title, owner, 90% width and DuckDuckGo URL.
- **Checked by eye:** `fetch.png` shows the same thumbnail-overview look as the old `74A827F1\1_20260718080809.png`. The row of related-search chips DuckDuckGo adds for some queries shifts the framing by content, as it did before.
- **Unit tests.** 99 green, including 10 new ImagingTests. The full suite of 10 runs passes.

### Manual check for the user

- **Drag from the search popup:** open 🔍 on a pin, drag a result image into the image box, and confirm it is saved. This needs Chromium's own drag-out, which can't be scripted from inside the app.

## M7: what was built

- **`Views\ChoiceDialog`** (through `IDialogService.Choose`). A caption and labelled buttons plus Cancel, with **no body text**. Esc or closing it counts as Cancel. Import CSV uses File / Clipboard / Cancel, and M8 reuses it for Manual / Auto / Cancel.
- **`Domain\CsvImport`.**
  - `FixIds` (file import): the CSV's IDs are kept, and blank or repeated IDs get max+1, counting image IDs in the target sidecar (F-13).
  - `Renumber` (clipboard import): max+1 over the project's pins and image names.
  - `ReadText` reads shared (the file can be open in Excel) and is BOM-aware.
- **`MainViewModel.Csv.cs`.**
  - **File import:** the CSV is parsed and validated **before** anything switches (F-46). Then ConfirmLeave, then the "data.xlsx" save dialog, which opens in the CSV's folder. The xlsx is written atomically and `X_data\images\` created, then the project opens with the map fitted to the pins. An existing xlsx path reuses its sidecar.
  - **Clipboard import** needs an open project. It auto-saves the form first, appends the rows with fresh IDs, saves, and redraws.
  - Both paths report facts to the status line: "No project open.", "No data rows in X.", "Added N item(s) from clipboard.", "Imported N row(s) into X; k new ID(s)."
- **`map-layers.js` `mapState.bounds`** is used by the fit check.
- `IDialogService` gained `OpenCsv` and `Choose`, and `TestDialogService` answers both.

## M7: results (26/09/2026)

- **`m7-csv`: 8/8.**
  - No project open: nothing happens except the status fact.
  - The choice is "Import CSV: File|Clipboard".
  - File import with IDs 7, blank, 7, 3, 10 produced **7, 11, 12, 3, 10**. `data_data\images` was created and the map fits all five pins.
  - A CSV with no rows left the project, the xlsx and the dialogs untouched.
  - The searchmap-style clipboard CSV came in as IDs 13 and 14, with `Hall, "Old"` and `1 High St, Luton, LU1` exact.
  - The LLM-style CSV (blank lines, spaces after commas, apostrophes) gave exactly 2 rows with trimmed values.
  - Cancel changes nothing.
- **Unit tests.** 102 green, including 3 CsvImportTests. The full suite of 11 runs passes (161 checks).

## M8: what was built

- **`Export\ExportPlan`** holds the old rules as plain data (cs:2380-2558, 2612-2712):
  - Route nodes are left out.
  - Pins inside TL areas get no appendix page.
  - Every other pin follows the first node whose non-TL area contains it; the rest are orphans.
  - A node's image row is the top 5 by Description length (stable), or the node's own first image.
  - TL pages list their pins' first images in spreadsheet order.
- **`Export\DocxWriter`** is a line-for-line port of cs:2428-2597 and 3260-3534: the same paragraphs, runs, tables and inline drawings, with no styles, settings or section properties. The differences:
  - XML-invalid characters are stripped (F-53).
  - The picture counter resets per document.
  - It builds in memory, then the file is written atomically.
  - `NodeCaptureEmu` stays 2,650,000 (7.36 cm), and the stale "≈2.65 cm" comment is corrected.
- **`Export\ExportImaging`** encodes JPEG 80 **once** (F-51); screenshots are cropped as PNG. **`DocxSignature`** gives the structural fingerprint (`Of`) and the embedded JPEGs in order (`Media`).
- **`Export\CaptureService`** (`IMapCapture` is implemented by `MainWindow`):
  - `setExportMode` brings the window to front, hides the sight circle and menus, and adds a transparent input shield in auto mode.
  - The cover fits every pin, node and area corner with 60 px padding (degenerate boxes widened by ±0.0015).
  - Each node capture is `fitPoint` at the capture zoom (22) with the node ringed, then `whenIdle`, then a centred square of half the shorter side.
  - It falls back to the old 1.4 s wait if the idle check itself fails.
- **`MainViewModel.Export.cs`.**
  - Guards: a path node must be selected, and there must be at least one **exportable** node (F-52).
  - It auto-saves, then shows the "<title>.docx" dialog, then Manual / Auto / Cancel.
  - **Every capture happens before the document is built.** The view is restored and the selection and sight re-pushed.
  - A locked target keeps the captures and asks for another name (F-34).
  - Status: "Export written: X" / "Export cancelled.".
  - **`IsExporting`** turns off every main-window command, disables the left and right panels, and makes the view model ignore map gestures and Delete (F-48).
- **`map-layers.js`** gained `setExportMode`.
- **OpenXml.** `DocumentFormat.OpenXml 3.1.1` is referenced explicitly, the version ClosedXML 0.105 resolves.

## M8: results (26/09/2026)

- **churches: the export matches the user's real `New Path.docx` element for element, all 99 body elements**, including the cover's 5,580,000 × 4,475,114 EMU. The map view is the same 1707×1369 as the old app's. Node captures are 2,650,000 EMU and "New Path" sits alone on page 2.
- **BOE's golden was later edited in Word** (it has styles.xml and rewritten paragraphs), so it gets the loose check: 10 node captures for 10 exportable nodes, titles in order, and both route nodes absent.
- **Both runs checked:**
  - While exporting, every command is off.
  - The view is restored exactly.
  - Captures are JPEG: the cover is 1707×1369 and the node captures are 684² squares.
  - There's no sight in the captures (0.0% sight-yellow pixels, against 99% for a live-map control).
  - A locked target re-prompts and writes to the second name.
  - Two captures 150 m apart differ in 99.9% of pixels.
  - A route-only path is refused before any dialog.
- **One test rule changed on inspection.** A zoom-22 node capture inside an area is 97.5% area fill. That is correct output, so node captures are checked as "rendered" (more than 100 colours, top colour under 99%) rather than with the 90% rule.
- **Unit tests: 104**, including the synthetic export: the top-5 row order, a 5×2 TL grid with 4 padding cells, a 3-column TL grid, the Appendix and orphan pages, the no-Year GPS line, the control character stripped, the route node absent, and FitWithinBox reproducing the golden cover size.
- **Full suite.** 13 runs pass (180 checks).

## M9: what was built

- **`wwwroot\js\snip.js`** is a port of map:919-1075.
  - `beginSnip{label}` shows the banner (label, **Auto**, **Cancel Export**). The hint line is gone.
  - Document capture-phase listeners own the right button:
    - A right-drag draws the dashed `#snip-rect`.
    - `map.stop()` runs when the drag starts.
    - A drag under 8 px keeps the snip armed.
    - Esc discards the drag in progress.
    - `contextmenu` is swallowed while armed.
  - `finish` hides the UI, stops the map, waits two frames, then posts `SNIP_RESULT {status,x,y,w,h,dpr,vw,vh}`.
  - `cancelSnip` is idempotent.
- **`map-layers.js` gates every gesture in export mode** (F-35):
  - Pin, area, line and path-pin handlers return early, *without* stopping propagation, so a press on a pin still pans the map for framing.
  - Map menus and the Delete relay are off.
  - Path-pin and corner drags are switched off: `.dragging` for markers on the map, `options.draggable` for those that aren't.
  - Manual mode keeps the keyboard; auto mode still gets the shield.
  - `mapState` reports `draggable`, `exportMode`, `shield` and `panZoom`.
- **`Map\SnipResult`**:
  - `Parse`: a missing or unknown status counts as cancel.
  - `CropIn`: scales by bitmap/viewport, falls back to dpr and then 1, and clamps inside the bitmap. This is cs:3201-3213.
- **`MapBridge`** holds the pending snip (`ArmSnip` / `DisarmSnip` / `CancelSnip`).
  - While a snip is pending, every action except SNIP_RESULT, REPLY, JS_ERROR, JS_LOG and READY is dropped (cs:139-162).
  - **READY and `ProcessFailed` cancel the pending snip** (F-49: the old app then ignored every map message for good).
  - `MainWindow` cancels it when a close goes ahead.
- **`CaptureService.NodeManualAsync`** runs these steps: `fitPoint` (capture zoom) → `whenIdle` → `setSelection` (node ringed) → arm → `beginSnip` (a request, so a broken page fails instead of waiting forever) → await.
  - `ok`: an immediate `CapturePreview`, then the crop, then JPEG 80.
  - `auto`, or a failed crop: null, and the caller takes the automated capture.
  - `cancel`: `OperationCanceledException`.
  - `finally`: disarm, then `cancelSnip`.
- **`ExportPath`** calls it for manual mode. A bridge failure (timeout, page gone) now ends the export with "Export failed: …" instead of an unhandled exception.

## M9: results (26/09/2026)

- **m9-snip on CH: 12/12.** The snips are real right-drags dispatched into the page, so they run through the capture-phase listeners, `finish` and SNIP_RESULT. Nothing is a posted fake.
  - The banner reads "Node 1 of 8 — Path Start" with Auto and Cancel Export and no hint line.
  - While armed:
    - The map still pans and zooms (no shield).
    - A `SELECT` is dropped.
    - Path pins report 0 draggable.
    - A press and click on another path pin changes neither the ring nor the path.
    - A 4 px drag and an Esc'd drag leave it armed.
    - `contextmenu` is cancelled and no menu shows.
  - Node 1's box (100,80,300,200) → a 300×200 JPEG at 2,880,000 × 1,920,000 EMU (fitted inside 8 cm). Nodes 3-8 → 320×240 at 2,880,000 × 2,160,000.
  - Auto on node 2 → the 684² automated square at 2,650,000 EMU, for that node only.
  - **The snip is the view under the box.** Node 3 was re-shown with the same ring and cropped at the same box: 0.06% of pixels differ by more than 64, against 7.89% for the box shifted by (60, 45).
  - **Cancel Export:** no file, the view restored exactly, export mode off.
  - **A page reload mid-snip:** the export is cancelled, no file is written, and a `SELECT` afterwards selects the pin, so messages flow again.
- **The test caught one real bug.** `setPathPinsActive` and `setAreaPinsActive` re-enabled dragging when the node was ringed for its snip. Both now skip that in export mode (trap 13).
- **Unit tests: 111** (status parsing, and the crop scale, fallbacks and clamps).
- **Full suite:** 14 runs pass (192 checks).

### Manual check for the user

Export Path → Manual on a real project, then:
1. Wheel-zoom and left-drag to frame a node, then right-drag a box. The page in the document should be exactly what was under the box.
2. Start a right-drag, press Esc, then drag again. The first box should be discarded.
3. A plain right-click should do nothing: no menu, and the snip stays armed.

## M10: what was built

- **`wwwroot\search\searchmap.html`** is videoMap's page copied verbatim. The diff against the original is only the plan's Appendix A strip list:
  - Tooltips and placeholders removed, including the iframe's `title=`.
  - `#emptyHint` and `.hintline` (and their CSS) removed; the list stays empty.
  - The `#ql` placeholder removed; it shows an empty string when there is no query.
  - "Copy Data (from clipboard JSON)" becomes "Copy Data", and the non-host status becomes "Query copied.".
  - "Use “Import CSV” in the main app." is dropped from the converted status.
  - `del.title` removed, and one JS comment reworded so the grep stays clean.
  - The overpass-turbo macro offsets (`OT`) are **unchanged**.
- **`Search\SearchHost`** is the host half (cs:3689-3943):
  - `TryParse` accepts posted strings, objects, and a JSON string literal unwrapped once.
  - COPY and READ_CLIPBOARD go through `IClipboardService`.
  - MACRO_PASTE_RUN and MACRO_DATA_COPY are CDP clicks and Ctrl keys, with the same steps and gaps (120/60/180 and 250/120/60/150 ms), then `__onDataCopied`.
  - Outcomes go to the page's console through `hostLog`.
  - **In selftests the macros are recorded, not run.** No test sends input to overpass-turbo, and none can paste the user's real clipboard into it.
- **`Views\SearchWindow`**: "Area Search", `#2c3e50`, min(1920×1290, 95% of the work area), centred on and owned by the main window, non-modal.
  - Loads `https://vmap.example/search/searchmap.html` (C-33: the virtual host instead of the `%TEMP%` file).
  - Reports the overpass-turbo frame's first navigation to the page console, and to the main log when it fails.
  - Disposes its WebView on close.
- **The "🔍 Search" button** opens the window and logs "Area Search opened.".

## M10: results (26/09/2026)

- **m10-search on TH: 13/13.**
  - The window is 1920×1290 on this 2560×1392 work area, owned by the main window, on the vmap.example page, and overpass-turbo loads (its frame renders: 7,480 colours).
  - `buildQuery` matches the plan's exact query, plus four more cases: no country, a name filter, `"` and `\` escaping, and a blank place giving no query.
  - The page has no `[title]`/`[placeholder]` elements, `#ql` is empty, the button reads "Copy Data", and a grep over the shipped `wwwroot` (vendored libs excluded) finds none of the forbidden strings.
  - **Overpass JSON → CSV, exactly:**
    - The header and blank IDs.
    - 7 dp coordinates.
    - Quotes and commas escaped.
    - A relation without a centre dropped.
    - A nameless node titled `(place_of_worship)`.
    - `start_date` "c.1033" → 1033.
    - Import CSV (clipboard) then adds those 3 pins with every field intact.
  - GeoJSON (polygon centroid and point) → CSV, exactly.
  - Clipboard text that isn't JSON: "No JSON found on the clipboard." and the clipboard untouched.
  - Paste and Run and Copy Data (clicked, dry-run) post their macros with every point inside the frame. Copy Data then converts.
  - The host's lines reach the page's debug log. The Search button reuses the open window, and closing then reopening gives a fresh one.
- **The macro targets against today's overpass-turbo** (`macro-targets.png` in the run folder):
  - The editor and data-pane points land well inside their panes.
  - **Run and the Data tab (`toolbarY: 42`) land on the last pixel row of those buttons.** Their centres are about 25 px below the frame top.
  - It works, but with one pixel to spare. The offset is the user's calibration, so it is flagged, not changed.
- **Unit tests: 123** (message parsing: strings, objects, string literals and rejects).
- **Full suite:** 15 runs pass (205 checks).

### Manual check for the user

In Area Search, with a town such as Cambridge:
1. Paste and Run: the query should be pasted into overpass-turbo **and run**.
2. After the results arrive, Copy Data: the list should fill, and Import CSV (Clipboard) in the main window should add the pins.

If step 1 pastes but doesn't run, the Run click is missing its button by that one pixel.

## M11: what was built

- **`wwwroot\prompt\generator.html`** is videoMap's page copied verbatim. The diff is only:
  - the three Google Fonts links, replaced by `fonts.css`;
  - the subtitles "Research parameters" and "Generated command", with their `.head .sub` CSS, removed.
  - `generate()`, Copy and the 1,800 ms "Copied" toast are unchanged.
- **Fonts are local.** Only the styles gen:9 used to request are vendored:
  - Cormorant Garamond 500, 600 and 500 italic.
  - Spectral 400, 500, 600 and 400 italic.
  - Latin and latin-ext subsets, so 14 woff2 files (344 KB) from the `@fontsource` 5.3.0 npm tarballs, each folder with its OFL licence and every file's SHA-256 in `lib\VERSIONS.md`.
  - `prompt\fonts.css` holds the `@font-face` rules with Google's unicode ranges. The latin subset covers the "↑" in the generated text.
- **`Views\PromptBuilderWindow`**: "Prompt Builder", `#6b6354`, min(900×1200, 95% of the work area), centred on and owned by the main window, non-modal.
  - Loads `https://vmap.example/prompt/generator.html` (C-45: the virtual host instead of NavigateToString).
  - COPY goes to `IClipboardService`, and the WebView is disposed on close.
- **`Map\PageMessage`** now holds the string-or-object message parsing, shared by Area Search and the Prompt Builder.
- **"Build Prompt"** opens it (one at a time, like Area Search) and logs "Prompt Builder opened.".

## M11: results (27/09/2026)

- **m11-prompt: 8/8.**
  - The window is 900×1200, owned, on the vmap.example page. The button reuses the open window, and closing then reopening gives a fresh one.
  - `generate()` with the defaults gives the expected 11 lines, both on load and on demand. Edited fields (padded with spaces) come through trimmed into the Description, Info and `newList` lines.
  - **Copy** puts the output on the clipboard and shows "Copied", which is gone again after 1.8 s.
  - **Fonts:**
    - There are no requests to any Google Fonts host.
    - The two faces in use (Cormorant Garamond 600 and Spectral 400) load from `https://vmap.example/lib/fonts/…`, as the only woff2 requests.
    - They render: in Cormorant, a test string measures 448 px against 488 px in the fallback serif.
  - There are no `.sub` elements and no title or placeholder attributes, and no shipped page mentions the dropped subtitles or Google Fonts.
- **Full suite:** 16 runs pass (213 checks). **Unit tests: 123.**

## M12: what was built

- **The basemap picker.** `basemap.js` puts a Leaflet `L.control.layers` top-right, under the zoom control.
  - Its entries are empty placeholder layers. The page posts `BASEMAP_CHOSEN {id}`, and `MapSync` switches, then saves `settings.BasemapId`.
  - Every `setBasemap` carries the choices, and the radio is re-synced to the active provider, including after a fallback.
  - The list is every provider not behind its opt-in, plus the active one. **Esri appears only with `EsriEnabled: true` in settings.json**; there is no UI for it (decision 2).
  - Export mode hides the control, and a choice is ignored mid-export.
- **Fallback rules, fixed** (`basemap.js`). Errors are now classed by what failed: a tile (`e.tile`), a source such as the TileJSON (`e.sourceId`), or the style itself until `style.load`. The provider is down when:
  - the style or a source fails;
  - eight errors fall inside 15 s with no successful load in those 15 s;
  - or it has never delivered a tile and four requests have failed (new, see Deviations).
  - Two M0 bugs are gone. A single tile error during the first load was classed as a *style* failure (because `isStyleLoaded()` is false while tiles load) and switched to OSM at once. And a provider failing everything could wait forever, because the rule was only re-checked on a new error, which MapLibre never sends (it doesn't retry failed tiles).
  - `BASEMAP_STATUS` now also carries `kind`.
- **Options:**
  - `--settings <file>` points at another settings.json. Each selftest run now gets its own, beside its report.
  - `--block-host <host or host/path-prefix>` (selftests only) answers those requests 503 with a CORS header, and switches the HTTP cache off so nothing is served around the block.
- **Packaging.** Version 1.0.0. `dotnet publish -c Release -r win-x64 --self-contained false -o publish` gives 15 MB with `wwwroot`. `publish/` is git-ignored.
  - `Run-Selftests.ps1 -Published` runs the whole suite against `publish\VMap.exe`, with `pub-` run folders.
- **Selftests:**
  - `m12-basemap` includes a real restart: it launches a second VMap process as `m12-restart` on the same settings file.
  - `m12-fallback` runs twice: the whole host blocked, then only its tiles.
  - `m12-cycle` is the full cycle on a fresh project.

## M12: results (27/09/2026)

- **m12-basemap: 4/4.**
  - The picker sits top-right, second under the zoom control. It lists Liberty, Bright, Positron and OpenStreetMap, with Liberty checked.
  - Clicking Positron switches the map (3,715 colours at z16) and saves `BasemapId`.
  - Export mode hides the control, and it comes back afterwards.
  - **Restart:** a second VMap process on the same settings.json starts on Positron, checked, and with `EsriEnabled: true` also lists Esri World Imagery. Nothing was fetched from Esri.
- **m12-fallback, whole host blocked: 4/4.**
  - OSM after 1.2 s from process start, with the status "Basemap: OpenStreetMap (OpenFreeMap Liberty unavailable).".
  - The single OpenFreeMap request (the style) was refused, and the fallback was kind `style`.
  - The saved choice is untouched, the picker shows OpenStreetMap, and OSM draws London at z16 (8,400 colours).
- **m12-fallback, only the tiles blocked: 4/4.** The style loaded, and the **tile** rule fired after 4 refused tiles, falling back in 1.1 s. Before the classification fix, this run fell back on the first tile error as a "style" failure.
- **m12-cycle: 6/6**, on the published exe, in a fresh `.sandbox` project:
  - New List created `Cycle.xlsx` and `Cycle_data\`.
  - New Item was titled and saved to the xlsx, and its pasted 48×32 PNG was saved as a 32×32 square in the sidecar.
  - An area was made, then a path with a route node (3 nodes on disk).
  - The Auto export passes the M8 structure checks:
    - two 2,650,000-EMU node captures in title order, and no "Route Node";
    - the pin's page under the node inside its area;
    - JPEG throughout, the cover 1707×1369, and node captures 684² and rendered.
- **Whole suite on the Debug build: 20 runs, 231 checks, all pass. The same 20 runs against `publish\VMap.exe`: 231 checks, all pass.** That covers acceptance 3: the published exe opens TH (`pub-m2-view-TH`) and every other fixture.
- **Unit tests: 130** (new: the picker list, the fallback chain, `--block-host` matching, the new options).
- **Published** to `publish\` (v1.0.0). **Desktop shortcut `VMap.lnk`** → `publish\VMap.exe` (working folder `publish\`), created with the user's OK on 27/09/2026. The old `videoMap.lnk` is untouched.

## After M12: live reload (27/09/2026)

**The user's request:** an AI agent sometimes edits the xlsx, and the app should show the changes live, checked every second.

**What was built:**
- **`Services\LiveReloadService`** checks the xlsx, `areas.json` and `paths.json` every second.
  - A check stats each file; only a new size or write time leads to a read.
  - Only content whose SHA-256 differs from what VMap last read or wrote (the store's fingerprint) is parsed. VMap's own saves therefore cost one hash.
  - Reading and parsing run off the UI thread.
  - A file that won't parse (half-written, or broken) is reported once ("X changed on disk but could not be read; not reloaded (…)."). It is re-read when it changes again, so a write caught half-way is picked up once finished.
  - A missing file (for example mid-replace) is ignored until it returns.
- **`Domain\LiveMerge`** is a three-way merge per store: mine (in memory), base (what VMap last read or wrote, kept by each store as a `StoreSnapshot`) and theirs (the file now). Items are keyed by ID plus occurrence, so duplicate or blank IDs are fine.
  - An item only they changed takes their version, and an item only the user changed keeps the user's. A clash goes to the user.
  - The user's deletions and additions that aren't saved yet survive.
  - Their deletions apply unless the user had changed that item.
  - Normally mine equals base, because every edit is saved at once, so the result is simply the file. Mine differs only while a save is pending, for example one refused because the agent wrote first. Then the merged result is written straight away.
  - Null and "" count as equal, because the xlsx gives "" back for a blank cell VMap wrote from null.
- **Objects are updated in place** (`AdoptPin/Area/Path`; path nodes matched the same way). The selection, the list rows (thumbnails, scroll position) and any running operation keep valid references.
  - The lists are diffed (move, insert, remove), not rebuilt.
  - The map gets the full push without a refit.
- **The form merges field by field** (`EditorViewModel.Rebase`). Fields the user hasn't touched show the new values; fields they are typing in keep their text and stay dirty, so the next save writes them over the new version.
- **If the agent deletes the selected item,** the selection clears with no auto-save, and the status says so.
- **Status facts:** "Reloaded X from disk: a added, c changed, r removed." plus " Unsaved edits kept." and/or " The selected item was removed.". A reload that changes nothing visible is only logged.
- **Nothing is reloaded while** a project loads, an export or fetch runs, or a dialog is up. `IDialogService.IsShowing` is new, because timers still tick inside a modal MessageBox or file dialog. The next tick after it closes picks the change up.
- **`MainViewModel.LiveReload.cs`** has a 1 s `DispatcherTimer`, `LiveReloadEnabled`, `LiveReloads` and `HasPendingSaves`. Live reload is on in every selftest too, so the whole suite runs with it.

**Results:**
- **`m13-live` on CH: 8/8.**
  - No reload after opening or after VMap's own save.
  - An agent's xlsx edit (a title changed, a row added, a row removed, written in place with ClosedXML as an agent would) showed in the list, on the map and in the status **268 ms** after the write. The worst case is one tick plus the parse, about 1.1 s.
  - The selection and its row were the same objects afterwards.
  - The user's half-typed title was kept while the agent's description for the same pin showed. The switch then saved both into the xlsx.
  - The agent deleting the selected pin cleared the selection, with the fact.
  - **A race:** the agent wrote, then the user's save was refused ("changed on disk; not saved."). The next check merged the two, wrote both, and cleared the pending state.
  - `areas.json` and `paths.json` edits showed: an area resized, and a new node on the map and in the PATH list.
  - A half-written xlsx was skipped with the fact, and the finished write loaded.
- **Unit tests: 140** (10 new LiveMergeTests: the merge rules, duplicate IDs, null versus "", node and area adoption, and the editor rebase).
- **The whole suite, with live reload running in every scenario:**
  - Debug: 20 of 21 on the first pass. The failure was a `m3-edit` (de-DE) timing flake, not a live-reload fault (trap 16).
    - The app saved correctly; the test checked a moment before the list finished handling the Down key.
    - The test now waits for the selection to move, and the rerun passed twice in both cultures.
  - **Published exe: 21/21, 239 checks.**
  - The final build was re-published for the Desktop shortcut, and `pub-m3-edit` (both cultures) and `pub-m13-live` pass on it.
- Each "Reloaded …" line was being logged twice (`Status.Set` already logs); fixed.

## §6 parity sweep (M12, 27/09/2026)

Every row of plan §6, checked against the code and the tests. **✓** = built and verified, by the selftest or unit test named, or by reading the code where no test applies. **⏳** = built and tested as far as a script can go, with the last live check left for the user (see the manual checks under M6, M9 and M10).

**Result: 181 ✓, 7 ⏳, 0 missing.** The ⏳ rows are the popup drag-out (B-02), the real snip (C-11, D-28) and the two live overpass-turbo macros (C-36/37, D-33/34).

| ID | Row | M | St | | Evidence |
|---|---|---|---|---|---|
| A-01 | Main window: maximised, background `#F0F2F5`, title "CARTO Map Browse… | M0 | C | ✓ | MainWindow.xaml: Maximized, #F0F2F5, title "VMap" |
| A-02 | Grid of 1\*:6\*:2\* (list / map / editor) | M0 | K | ✓ | MainWindow.xaml: columns 1*/6*/2* |
| A-03 | Sidebar header "PINS"/"PATH" (`#2c3e50`, white 11 bold) | M2 | F | ✓ | m2-view (PATH sidebar on a line click) |
| A-04 | "🔍 Search" button (`#16a085`, 38 px) opens Area Search | M10 | K | ✓ | m10-search (opens, reuses) |
| A-05 | Pin list (= B-28) | M2 | K | ✓ | m2-view |
| A-06 | Path-node list (= B-51) | M5 | K | ✓ | m2-view, m5-paths |
| A-07 | Map WebView2 loaded through `NavigateToString(map.html)` | M0 | C | ✓ | m0-map: https://vmap.example/map.html (virtual host) |
| A-08 | Right panel: form row `*` inside a ScrollViewer (stops the flicker fr… | M2 | K | ✓ | MainWindow.xaml; m2-view layout |
| A-09 | Import progress bar (4 px, `#3498db`) | M2 | K | ✓ | MainWindow.xaml: 4 px bar bound to LoadProgress/IsLoading |
| A-10 | New List (.xlsx): SaveFileDialog "NewMap.xlsx", writes an empty workb… | M3 | F | ✓ | m3-edit (New List makes X.xlsx + X_data), m12-cycle |
| A-11 | Load List (.xlsx): OpenFileDialog → OpenSpreadsheet | M2 | F | ✓ | m2-view (load and the load-failure path) |
| A-12 | Import CSV button with a 3-way MessageBox | M7 | C | ✓ | m7-csv (File / Clipboard / Cancel) |
| A-13 | CSV from a file → new project: "data.xlsx" dialog, loads that path's… | M7 | F | ✓ | m7-csv (IDs kept, blanks renumbered, fit) |
| A-14 | CSV from the clipboard → append to the current project, IDs renumbere… | M7 | F | ✓ | m7-csv, m10-search (clipboard append, IDs max+1) |
| A-15 | CSV parsing: header mapped by name (case-insensitive), naive quote pa… | M1 | F | ✓ | DomainTests (RFC 4180 + leniencies; Town Halls data.csv identical) |
| A-16 | "Build Prompt" button → Prompt Builder | M11 | K | ✓ | m11-prompt (opens, reuses) |
| A-17 | TITLE (16 pt bold) | M2 | K | ✓ | MainWindow.xaml: TITLE 16 bold |
| A-18 | SCORE (orange label `#d35400`) plus the S/Y button | M2 | K | ✓ | MainWindow.xaml: #d35400 label, S/Y button |
| A-19 | YEAR | M2 | K | ✓ | MainWindow.xaml |
| A-20 | COORDINATES with the grey P paste button | M2 | F | ✓ | m3-edit (grey P, junk changes nothing) |
| A-21 | DESCRIPTION (wraps, accepts Return, MinHeight 50) | M2 | K | ✓ | MainWindow.xaml: wraps, AcceptsReturn, MinHeight 50 |
| A-22 | INFO (wraps, MinHeight 35) | M2 | K | ✓ | MainWindow.xaml: MinHeight 35 |
| A-23 | SEARCH TERMS (`#2980b9`) plus 🔍 | M2/M6 | K | ✓ | MainWindow.xaml; m6-images (🔍 popup) |
| A-24 | SIGHT TITLE (`#c0392b`) | M2 | K | ✓ | MainWindow.xaml |
| A-25 | SIGHT GPS with the red P paste button | M2 | F | ✓ | m3-edit (red P; no comma clears the sight) |
| A-26 | Save button (`#27ae60`, 45 px) → PersistSelectedFromUI | M3 | F | ✓ | m3-edit (Save; 45 px #27ae60) |
| A-27 | Export Path button (`#2980b9`) | M8 | F | ✓ | m8-export, m9-snip |
| A-28 | Delete button (`#e74c3c`) | M3 | K | ✓ | m3-edit (confirm), m4-areas, m5-paths |
| A-29 | DEBUG panel and toggle (= B-22) | M0 | F | ✓ | m3-edit (DEBUG toggle, Delete ignored in the log) |
| A-30 | Copy Pin button, shown only in path mode (= B-46) | M5 | K | ✓ | m2-view (Copy Pin only in PATH mode) |
| A-31 | Project identity = `images\<HASH8>` | M1 | C | ✓ | DataCompatTests; sidecar <name>_data (user decision 3) |
| A-32 | xlsx read: positional A–L, `Worksheet(1)`, skip the header, progress | M1 | F | ✓ | DataCompatTests (15 real xlsx round-trip) |
| A-33 | xlsx write: sheet "Locations", header bold `#E8FF47`, text ID/Year/Sc… | M1/M3 | F | ✓ | DataCompatTests (layout kept); m3-edit (locked / changed-on-disk) |
| A-34 | areas.json load and save | M1 | F | ✓ | DataCompatTests (13 byte-identical, 11 legacy) |
| A-35 | paths.json load and save | M1 | F | ✓ | DataCompatTests |
| A-36 | LoadSelectedToUI: fill the fields; coordinates `"{lat}, {lng}"` in th… | M2 | F | ✓ | m2-view, EditorTests (invariant coordinates, blank 0,0 sight) |
| A-37 | Dirty fingerprint: 9 fields joined with U+001F | M3 | K | ✓ | EditorTests (baseline per field) |
| A-38 | Silent auto-save on every selection switch; `ConfirmDiscardOrSaveChan… | M3 | F | ✓ | m3-edit (switch auto-saves; pending retry) |
| A-39 | ReassertCurrentSelectionOnMap | M2 | K | ✓ | m2-view (ring re-asserted after S/Y) |
| A-40 | PersistSelectedFromUI routing plus coordinate rules: each part TryPar… | M3 | F | ✓ | EditorTests, m3-edit (each part parsed; no comma → 0,0) |
| A-41 | ClearUI | M2 | F | ✓ | m2-view (clear on no selection) |
| A-42 | WebMessage dispatcher: 20 actions, no try/catch | M0+ | F | ✓ | MapBridge: try/catch per message; all 20+ actions routed (m2..m9) |
| A-43 | Snip gating in the dispatcher | M9 | K | ✓ | m9-snip (SELECT dropped while armed) |
| A-44 | RefreshMarkersOnMap: full redraw, year min/max via strict `int.TryPar… | M2 | F | ✓ | m2-view (strict int years; colours) |
| A-45 | Window_PreviewKeyDown Delete: ignored inside a TextBox or when the ma… | M3 | K | ✓ | m3-edit (TextBox / map focus ignored) |
| A-46 | `Log()` writes `[HH:mm:ss] msg` through `Dispatcher.Invoke` | M0 | F | ✓ | LogService "[HH:mm:ss] msg" + daily file |
| A-47 | Startup creates `<exe>\images` | M1 | D | ✓ | dropped: no <exe>\images (sidecar layout) |
| A-48 | Models LocationData, AreaData, PathData, AreaCorners, CornerOffset (T… | M1 | K | ✓ | DataCompatTests (shapes, key order) |
| K-01 | Keyboard (implicit). (1) Up/Down/Home/End/PgUp/PgDn in PinList and Pa… | M3 | K | ✓ | ListBox keyboard → SelectedPinItem/SelectedPathNodeItem (same Select path); Delete per A-45; Leaflet keys kept (off only in auto export); AcceptsReturn |
| B-01 | Image search popup: DDG exact-phrase images, non-modal, several at on… | M6 | F | ✓ | m6-images (title, owner, 90% size, DDG URL; non-modal Show) |
| B-02 | Popup drag bridge (`DRAG_IMAGE`) | M6 | D | ⏳ | dropped (native Chromium drag-out); live check is the user's |
| B-03 | Drop zone drag-over: accepts when an item is selected and a project i… | M6 | K | ✓ | m6-images (drop accepted only with a selection) |
| B-04 | Drop of a URL or `data:` URI (UA, DDG Referer, 30 s, first frame) | M6 | F | ✓ | m6-images (URL after the selection moved; data: URIs) |
| B-05 | Drop of a local file | M6 | F | ✓ | m6-images (800×600 file → 600×600) |
| B-06 | Paste image (green P) | M6 | F | ✓ | m6-images (PNG and DIB paste), m12-cycle |
| B-07 | SaveSingleSquareImage: crop at source pixels, purge, PNG | M6 | F | ✓ | ImagingTests, m6-images (old file to _deleted) |
| B-08 | First image wins (the oldest) | M1 | K | ✓ | ImagingTests (oldest ordinal wins) |
| B-09 | Delete Image from the tile's context menu (menu item in **red**), no… | M6 | F | ✓ | m6-images (red menu item, no confirm, _deleted) |
| B-10 | Fetch Image: DDG screenshot, crop calibrated to 544×740, no purge | M6 | F | ✓ | m6-images (live DDG: 544×740 → 401×401) |
| B-11 | Fetch All Missing (loops over pins with no image) | M6 | F | ✓ | m6-images (in order; Stop after one) |
| B-12 | `lookedat.txt` | M6 | K | ✓ | m6-images (written every fetch) |
| B-13 | Image panel for a pin or normal area (one 160×160 tile) | M2 | F | ✓ | m2-view (160×160 slot) |
| B-14 | List thumbnails (64 px decode, 34 px box) | M2 | F | ✓ | m2-view (64 px decode, 34 px box) |
| B-15 | Path-node AREA IMAGES grid: first containing area (TL included), all… | M2 | K | ✓ | m2-view (path-node area grid, TL included) |
| B-16 | Route-node note text | M2 | D | ✓ | dropped: route node shows an empty grid, no note (no-hints rule) |
| B-17 | TL-area collected grid | M2 | K | ✓ | m4-areas (TL grid) |
| B-18 | `LoadSquareCrop(256)` | M2 | K | ✓ | ThumbnailCache 256 px square crops |
| B-19 | Paste coordinates (grey P): writes the text, then a full save | M3 | F | ✓ | m3-edit (grey P then full save) |
| B-20 | Paste sight (red P) | M3 | F | ✓ | m3-edit (red P) |
| B-21 | Get GPS: `"lat, lng"` to 7 dp, invariant | M3 | K | ✓ | m3-edit (7 dp invariant to the clipboard) |
| B-22 | DEBUG toggle ("▲ DEBUG" / "▼ DEBUG", 100 px, `#A6E22E` Consolas 10) | M0 | F | ✓ | MainWindow.xaml: ▲/▼ DEBUG, #A6E22E Consolas 10 |
| B-23 | Area model and point-in-area (two C# copies plus JS) | M1 | F | ✓ | DomainTests (10,000 cases agree with both old functions); m4-areas (drawn quad = AreaGeometry) |
| B-24 | New Item here: max+1, "New Item", Score "0", current year | M3 | F | ✓ | m3-edit (ID 44 skips an image-held ID), m12-cycle |
| B-25 | Colour-mode toggle S/Y (not persisted) | M2 | F | ✓ | m2-view (S/Y toggle; not persisted) |
| B-26 | Score ramp from brown (112,94,82) to gold (255,215,0); empty = `#8080… | M2 | F | ✓ | m2-view (Score ramp; non-numeric #808080) |
| B-27 | Year ramp from black (min) to white (max) | M2 | K | ✓ | m2-view (Year greyscale) |
| B-28 | Pin list: spreadsheet order, no sort or filter | M2 | K | ✓ | m2-view (spreadsheet order) |
| B-29 | Create Area: A{n}, 200 m, the click is the BR corner | M4 | K | ✓ | m4-areas (A{n}, 200 m, BR anchor) |
| B-30 | Create TL Area plus TL semantics (orange; no own images; appendix gri… | M4 | K | ✓ | m4-areas (orange, TL grid), ExportTests (TL appendix grids) |
| B-31 | Area select by clicking the fill | M2 | K | ✓ | m2-view (fill click selects) |
| B-32 | Corner drag → AREA_MOVED | M4 | F | ✓ | m4-areas (redraw from model; coords-only re-baseline) |
| B-33 | Area context menu | M4 | K | ✓ | m4-areas |
| B-34 | Delete Area (menu: no confirm; key: confirm) | M4 | F | ✓ | m4-areas (menu: no confirm; key: confirm) |
| B-35 | Area field edits (Score recolours) | M4 | K | ✓ | m4-areas (Score recolours) |
| B-36 | New Path: 2 nodes, the second 100 m away on a random bearing, not sel… | M5 | F | ✓ | m5-paths (100.00 m, random bearing, not selected) |
| B-37 | Path rendering: spectrum lines, outlines, forced interleave, pin sizi… | M2 | K | ✓ | m5-paths (path-render.png checked by eye) |
| B-38 | Select path by clicking a line → node 0 | M2 | F | ✓ | m2-view (line click → node 0 ringed) |
| B-39 | Select a node (mousedown, including the right button) or a list row | M2 | K | ✓ | m2-view, m5-paths |
| B-40 | Drag a node → PATH_NODE_MOVED | M5 | F | ✓ | m5-paths (dirty pin saved before the drag) |
| B-41 | Extend Path from an end pin | M5 | K | ✓ | m5-paths (ends only; middle gives the fact) |
| B-42 | Insert Pin at the nearest segment | M5 | F | ✓ | m5-paths (the clicked segment; nearest only as fallback) |
| B-43 | Add Route Node | M5 | F | ✓ | m5-paths, m12-cycle |
| B-44 | Delete a node (≤ 2 nodes deletes the path) | M5 | F | ✓ | m5-paths (≤2 nodes deletes the path) |
| B-45 | Delete Path | M5 | K | ✓ | m5-paths |
| B-46 | Copy Pin | M5 | F | ✓ | m5-paths (keeps the route flag) |
| B-47 | Paste Pin at the click point | M5 | F | ✓ | m5-paths (at the click, new ID) |
| B-48 | CopyNodeImages (`_NNN` copies) | M5 | K | ✓ | m5-paths (_000 copy) |
| B-49 | ID schemes: max+1, prefixes A/P/PN | M1 | F | ✓ | DomainTests, m3/m4/m5 (image-aware max+1) |
| B-50 | Delete key and button with confirm text | M3 | K | ✓ | m3-edit, m4-areas, m5-paths (confirm texts) |
| B-51 | Sidebar mode (PATH list, Copy Pin) | M2 | F | ✓ | m2-view |
| B-52 | Auto-save model | M3 | F | ✓ | m3-edit (silent auto-save, pending retry, ConfirmLeave) |
| C-01 | Export guard: a path node must be selected and the path must have nod… | M8 | F | ✓ | m8-export (route-only path refused) |
| C-02 | SaveFileDialog "<sanitised title>.docx" (fallback "path"), Word filter | M8 | K | ✓ | m8-export ("New Path.docx"), ExportTests (sanitised name) |
| C-03 | Capture mode prompt Yes/No/Cancel, not remembered | M8 | C | ✓ | m8-export, m9-snip (Manual / Auto / Cancel, no body text) |
| C-04 | Every capture is taken before the docx is created, so a cancel leaves… | M8 | F | ✓ | m8-export (locked target keeps the captures), m9-snip (cancel → no file) |
| C-05 | Cover: bounds of every pin, path node and area corner; padding 60; ±0… | M8 | K | ✓ | m8-export (cover matches the golden) |
| C-06 | Empty project: the cover is the current screen | M8 | K | ✓ | CaptureService.CoverAsync (no points → current screen) |
| C-07 | Map found by scanning `window` (MapPuppetScript) | M8 | C | ✓ | changed: window.vmap commands |
| C-08 | Fixed 1,400 ms settle delay | M8 | C | ✓ | changed: whenIdle (m0-map settled check, m8 freshness) |
| C-09 | CapturePreview PNG → JPEG q80, no resample | M8 | F | ✓ | m8-export (JPEG, encoded once) |
| C-10 | Auto node capture: `getMaxZoom()`=22 (18 if not finite), highlight, s… | M8 | K | ✓ | m8-export (684² squares at z22) |
| C-11 | Manual snip per node with the label "Node i of n — title" | M9 | K | ⏳ | m9-snip (label "Node 1 of 8 — Path Start"); live check is the user's |
| C-12 | Snip outcomes ok / auto / cancel | M9 | K | ✓ | m9-snip (ok / auto / cancel) |
| C-13 | Snip crop mapping: vw/vh, dpr fallback, clamp | M9 | K | ✓ | ExportTests (scale, dpr fallback, clamps), m9-snip |
| C-14 | `cancelSnip` in a finally block | M9 | K | ✓ | m9-snip (banner hidden after every outcome) |
| C-15 | Route nodes are excluded from the export | M8 | K | ✓ | m8-export, ExportTests, m12-cycle |
| C-16 | Cover fitted within 15.5 × 21 cm, then a page break | M8 | K | ✓ | m8-export (cover 5,580,000 × 4,475,114 EMU = golden) |
| C-17 | Title paragraph: Arial 16 pt bold, centred, 360 after, fallback "Path… | M8 | K | ✓ | m8-export (99/99 golden elements) |
| C-18 | Each node: page break, then a heading in Arial 14 pt bold underlined,… | M8 | K | ✓ | m8-export (golden) |
| C-19 | Node capture: auto box 2,650,000 EMU (= **7.36 cm**; the comment says… | M8/M9 | K | ✓ | m8-export (2,650,000), m9-snip (8 cm fit) |
| C-20 | Body paragraph: Arial 11 pt, 120 after, newlines become `w:br` | M8 | K | ✓ | m8-export (golden) |
| C-21 | Empty line made of a single break, then Info | M8 | K | ✓ | m8-export (golden) |
| C-22 | Node image row: first non-TL area → pins inside that have images → to… | M8 | K | ✓ | ExportTests (top 5, stable) |
| C-23 | Image-row table: centred, borderless, fixed layout, 1701-twip cells,… | M8 | K | ✓ | ExportTests, m8-export (golden) |
| C-24 | Pin assignment: pins in any TL area are excluded; the rest go to the… | M8 | K | ✓ | ExportTests (TL excluded, orphans) |
| C-25 | Pin appendix page: heading, 8 cm image, "Year: Y    GPS: lat, lng" (6… | M8 | K | ✓ | ExportTests (no "Year:" when blank), m12-cycle (pin page under its node) |
| C-26 | "Appendix" title page, then one page per orphan pin | M8 | K | ✓ | ExportTests (Appendix) |
| C-27 | TL-area pages: heading (fallback "(untitled area)"), grid, 60-twip ve… | M8 | K | ✓ | ExportTests (5×2 grid, padding cells) |
| C-28 | CropToSquareJpeg q80 at source resolution | M8 | K | ✓ | ExportImaging.PinImageJpeg (q80 source resolution) |
| C-29 | Inline drawings with unique IDs, named "Image{n}.jpg" | M8 | C | ✓ | changed: DocxWriter ids per document |
| C-30 | After export: log, re-assert the selection; errors shown in a Message… | M8 | F | ✓ | m8-export (view restored, status fact) |
| C-31 | Delete Image (= B-09) | M6 | F | ✓ | m6-images |
| C-32 | Area Search window: non-modal, owned by the main window, `#2c3e50`, 1… | M10 | F | ✓ | m10-search (1920×1290 capped, owned) |
| C-33 | searchmap.html written to `%TEMP%\videoMap_searchmap.html` and loaded… | M10 | C | ✓ | changed: https://vmap.example/search/searchmap.html (m10-search) |
| C-34 | Criteria form and CATEGORIES lists | M10 | K | ✓ | m10-search (page verbatim) |
| C-35 | buildQuery Overpass QL | M10 | K | ✓ | m10-search (exact query + 4 cases) |
| C-36 | Paste and Run: COPY → 250 ms → MACRO_PASTE_RUN → CDP click / Ctrl+A /… | M10 | K | ⏳ | m10-search (COPY then MACRO_PASTE_RUN in the frame); live check is the user's |
| C-37 | Copy Data: MACRO_DATA_COPY → CDP Data tab / pane / Ctrl+A / Ctrl+C →… | M10 | K | ⏳ | m10-search (MACRO_DATA_COPY → conversion); live check is the user's |
| C-38 | elementToItem mapping | M10 | K | ✓ | m10-search (exact CSV) |
| C-39 | buildCsv (12 columns, blank ID, 7 dp, quoting) → COPY, plus a status… | M10 | F | ✓ | m10-search (quoting, 7 dp; hint dropped) |
| C-40 | extractElements tolerance (JSON, bare array, GeoJSON, noisy text) | M10 | K | ✓ | m10-search (JSON, GeoJSON, junk) |
| C-41 | Discovered-items list with a count and × to remove | M10 | K | ✓ | m10-search (count 3) |
| C-42 | Page debug console and `hostLog` | M10 | K | ✓ | m10-search (HOST lines in the page log) |
| C-43 | String-posted messages unwrapped with `TryGetWebMessageAsString` | M10 | F | ✓ | SearchTests (PageMessage) |
| C-44 | `__initialPlace` injection, never triggered | — | D | ✓ | dropped: the host never injects it (page code inert) |
| C-45 | Prompt Builder window: 900×1200, `#6b6354`, centred on the owner, Nav… | M11 | F | ✓ | m11-prompt (900×1200 capped, owned, virtual host) |
| C-46 | generator.html form, `generate()` template, COPY with an 1,800 ms toa… | M11 | K | ✓ | m11-prompt (11 lines, Copy, 1.8 s toast) |
| D-01 | Bootstrap: `L.map` maxZoom 22, `setView([20,0],2)`, zoom control top-… | M0 | K | ✓ | m0-map |
| D-02 | CARTO Voyager raster basemap | M0 | C | ✓ | changed: OpenFreeMap + OSM fallback + Esri opt-in (m0-map, m12-basemap, m12-fallback) |
| D-03 | Panes: areas 340, path lines 345, sights 350 (no pointer events), pat… | M2 | K | ✓ | map.html panes 340/345/350/400 |
| D-04 | Pin circleMarkers (radius 10, `#333` w1.5; selected w4 `#000`) | M2 | K | ✓ | m2-view |
| D-05 | Press-to-select pins; C# re-asserts the ring | M2 | K | ✓ | m2-view |
| D-06 | List-row selection: the pin list recentres to `max(zoom,6)`; the path… | M2 | K | ✓ | m2-view (pin list recentres; path list does not) |
| D-07 | Sight circle | M2 | F | ✓ | m2-view, m8-export (sight hidden in captures) |
| D-08 | Empty-map menu | M3–M5 | K | ✓ | m3/m4/m5 (menu actions via test.post) |
| D-09 | Menu widget | M2 | F | ✓ | map-layers.js (textContent, clamped, Esc/pan/zoom hide) |
| D-10 | Area rendering | M2 | K | ✓ | m2-view (colours, TL orange) |
| D-11 | Area select and highlight | M2 | K | ✓ | m2-view |
| D-12 | Area menu | M4 | F | ✓ | m4-areas |
| D-13 | Area corner pins | M4 | K | ✓ | m4-areas |
| D-14 | Path rendering: spectrum and forced interleave | M2 | K | ✓ | m5-paths (by eye) |
| D-15 | Path pin icons | M2 | K | ✓ | m5-paths (by eye) |
| D-16 | Select path by line | M2 | F | ✓ | m2-view |
| D-17 | Path-pin press and drag (no `setIcon` mid-press) | M5 | F | ✓ | m5-paths (press/drag guard) |
| D-18 | Segment menu | M5 | F | ✓ | m5-paths (segIndex) |
| D-19 | Path-pin menu (Extend at the ends, Delete Pin) | M5 | K | ✓ | m5-paths |
| D-20 | Paste Pin latch | M5 | F | ✓ | m5-paths (latch cleared on switch) |
| D-21 | Delete key relay | M3 | K | ✓ | m3-edit (page relay) |
| D-22 | Get GPS | M3 | K | ✓ | m3-edit |
| D-23 | Open in Google Maps | M3/M4 | F | ✓ | m3-edit, m4-areas (current coordinates) |
| D-24 | Fit on load (pins only, padding 50) | M2 | F | ✓ | m2-view, m7-csv (pins only, padding 50, max 18) |
| D-25 | Redraw semantics (every save rebuilds everything) | M2 | F | ✓ | m2..m5 (redraw from the model after every change) |
| D-26 | MapPuppetScript | M8 | C | ✓ | changed: window.vmap |
| D-27 | Auto capture (1,400 ms, q80, z22) | M8 | F | ✓ | m8-export (whenIdle, q80, z22) |
| D-28 | Manual snip | M9 | F | ⏳ | m9-snip; live check is the user's |
| D-29 | Snip gating | M9 | F | ✓ | m9-snip (C# and JS gating) |
| D-30 | After export: view not restored, sight leaks into the shots | M8 | F | ✓ | m8-export (view restored; no sight in shots) |
| D-31 | Area Search layout and colour tokens | M10 | K | ✓ | m10-search (by eye) |
| D-32 | Overpass QL | M10 | K | ✓ | m10-search |
| D-33 | Paste and Run macro | M10 | K | ⏳ | m10-search (dry run); live check is the user's |
| D-34 | Copy Data macro | M10 | K | ⏳ | m10-search (dry run); live check is the user's |
| D-35 | Element → CSV row | M10 | K | ✓ | m10-search |
| D-36 | Input tolerance | M10 | K | ✓ | m10-search |
| D-37 | Search debug console | M10 | K | ✓ | m10-search |
| D-38 | Prompt Builder form | M11 | K | ✓ | m11-prompt |
| D-39 | DDG search popup | M6 | F | ✓ | m6-images |
| D-40 | DDG auto-capture | M6 | F | ✓ | m6-images (live) |
| D-41 | Implicit WebView2 behaviour (F5 reload, F12, Ctrl+wheel) | M0 | F | ✓ | WebViewFactory: accelerator keys, context menu, zoom off on the map; DevTools Debug only |

## Deviations from the plan

- **A fourth fallback trigger: a provider that has never delivered a tile falls back after four failed requests.** A start-up world view asks for only 4-6 tiles, so the plan's eight errors could never be reached there.
- **Version 1.0.0** for the first published build.
- **The fonts live in `lib\fonts\`**, not `prompt\fonts\`, so they fall under the vendoring rule (the licence plus SHA-256 in `lib\VERSIONS.md`). `prompt\fonts.css` points at them.
- **One Area Search window at a time.** The same goes for the Prompt Builder. Each button brings its open window forward instead of opening another.
- **`PathGeometry` is named `PathMath` in code**, because it clashes with `System.Windows.Media.PathGeometry`.

- **The M0 selftest adds a "settled" check.** A second capture 700 ms after `whenIdle` must match the first to within 0.5% of pixels. This check is what caught the fade trap below.
- **The z2 world shot on raster providers** records its colour count as a fact rather than a check. OSM world tiles are 8-bit paletted (about 140 colours). The plan's raster acceptance is the z16 check, which passes.

## Traps found (keep these)

1. **WPF drops `System.IO` from ImplicitUsings**, because it clashes with `Shapes.Path`. A `<Using Include>` in Directory.Build.props is stripped again by the WPF targets. The fix is a `GlobalUsings.cs` per project.
2. **Namespace `VMap.Imaging` shadows `System.Windows.Interop.Imaging`.** Write the interop one fully qualified.
3. **xunit v3 (4.x) on the .NET 10 SDK:** `dotnet test` refuses VSTest mode. `global.json` sets `"test": {"runner": "Microsoft.Testing.Platform"}`, and Microsoft.NET.Test.Sdk and xunit.runner.visualstudio are removed.
4. **`LibraryImport` needs `<AllowUnsafeBlocks>true</AllowUnsafeBlocks>`.**
5. **A Leaflet raster layer is "not loading" before its tiles finish the 200 ms fade-in.** Captures taken then come out washed out. Idle requires `!isLoading()` **and** `tile.active` for every current tile.
6. **MapLibre fades labels (about 300 ms) after `areTilesLoaded()`.** Vector idle also requires that MapLibre's `idle` event has fired after the last `render` event, as well as the forced GL sync (the plugin's 32 ms throttled move sync).

7. **WPF already has `System.Windows.Media.PathGeometry`.** Don't name a domain class `PathGeometry` in a WPF project.
8. **xunit v3 has `Assert.Skip`.** Real-data tests skip themselves when the old files are absent, and they copy inputs to temp first.
9. **Python heredocs with `\N`** (for example `tools\New…`) in a normal string raise a unicode-escape error. Use raw strings or the Edit tool for Windows paths.

10. **A WPF frame decoded off the UI thread keeps thread affinity even when frozen**, through its metadata, so encoding it on the UI thread throws "different thread owns it". Copy the pixels into `BitmapSource.Create(...)`, which `ImageCodec.Decode` does.
11. **An AsyncRelayCommand that doubles as its own Stop button** needs `AllowConcurrentExecutions = true`, or the second click is disabled while it runs.
12. **Bash heredocs die on some apostrophes and escapes in this harness.** Write the edit script with the Write tool and run it.
13. **Gating Leaflet drags needs more than one switch.** Helpers such as `setPathPinsActive` and `setAreaPinsActive` call `dragging.enable()` whenever something is highlighted, and a snip highlights its node. Every `enable()` has to check the gate too.
14. **Leaflet deletes `marker.dragging` when the marker leaves the map**, and rebuilds it from `options.draggable` when it is re-added. A drag gate has to set the option for markers that are off the map.
15. **This harness's Bash turns `\\` into `\` even inside a quoted heredoc.** A Windows path such as `lib\fonts` in a Python string then contains `\f`, a form feed, which the Read view doesn't show. Write edit scripts with the Write tool, and use raw strings for paths.
16. **A ListBox can finish a key's navigation after the key event returns** (it may wait for layout). `m3-edit` slept a fixed 100 ms after pressing Down and failed once under full-suite load (27/09/2026): the selection moved, and saved, just after the check. UI tests wait for the outcome with a timeout, never a fixed sleep.

## Open items

All milestones M0-M12 are built, plus live reload. What is left is the user's:
- **Manual checks:**
  - M6: drag an image out of the 🔍 popup.
  - M9: a real right-drag snip, a wheel zoom while framing, Esc.
  - M10: Paste and Run, then Copy Data, against the live overpass-turbo.
- **A decision (M10):** the Run and Data-tab macro clicks (`toolbarY: 42`) land on the last pixel row of those buttons in today's overpass-turbo. The centres are at about 25. Change it only if Paste and Run pastes without running.
