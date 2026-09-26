> Analyst report A, produced 26/09/2026 by a read-only pass over videoMap. It is reference material behind `..\VMAP-PLAN.md`; the plan wins wherever the two differ. The feature IDs in this file are the analyst's own and do **not** match the A-xx/C-xx IDs in the plan; match by `cs:` line.

# Report A: videoMap shell, UI layout, data model and persistence

Line references:
- `cs:N` = `C:\Users\swill\source\repos\videoMap\videoMap\MainWindow.xaml.cs`
- `xaml:N` = `...\videoMap\MainWindow.xaml`
- `map:N` = `...\bin\Debug\net8.0-windows\map.html`
- `search:N` = `...\bin\Debug\net8.0-windows\searchmap.html`

Everything was read only; nothing in videoMap was edited, built or run.

## 0. Project and shell facts

- **Solution:** `videoMap.sln` holds one project, `videoMap\videoMap.csproj`, built with VS 17.12 (videoMap.sln).
- **Project settings:** `WinExe`, `net8.0-windows`, `UseWPF`, `ImplicitUsings`, `Nullable=enable` (videoMap.csproj:3-9).
  - Nullable is on, but the code ignores it throughout (`string x = null` everywhere).
- **Packages** (videoMap.csproj:12-14, deps.json):
  - ClosedXML 0.105.0. It brings in DocumentFormat.OpenXml 3.1.1 indirectly; OpenXml is not referenced directly.
  - Microsoft.Web.WebView2 1.0.3967.48.
  - System.Drawing.Common 10.0.8, which is **never used** (0 references).
- **HTML pages exist only in the build folder.** `map.html`, `searchmap.html` and `generator.html` sit only in `bin\Debug\net8.0-windows`.
  - A code comment says they are "Content / Copy if newer" (cs:102-105), but the csproj has no such items.
  - A fresh clone or a clean output folder loses them.
- **How pages are loaded:** `LoadHtmlAsset` does `File.ReadAllText(<exe dir>\name)` and then `NavigateToString` (cs:106-110, cs:335-336). The page therefore has no real URL origin.
- **App startup:** `App.xaml` has `StartupUri=MainWindow.xaml` and empty resources.
  - `App.xaml.cs` is empty, with unused `System.Configuration`/`System.Data` usings.
  - There is no `DispatcherUnhandledException` handler.
  - `AssemblyInfo.cs` contains only `ThemeInfo`.
- **How the user launches it:** `C:\Users\swill\Desktop\videoMap.lnk` points at `...\bin\Debug\net8.0-windows\videoMap.exe`, a Debug build run in place.
  - WebView2 keeps its data in `videoMap.exe.WebView2\EBWebView`, last written 26/09 13:31, so the app was used today.
- **Backups:** `MainWindow.xaml.zip` (cs/xaml from 04/07 and 01/07) and `bin\map.zip` (map.html from 04/07) are older than the live files. Ignore them.
- **Stray files:**
  - `bin\Debug\net9.0-windows\` is empty.
  - `bin\...\3_20260604105701.png` is an orphan in the exe folder.
- **Other windows in the same file:** `PromptBuilderWindow` (cs:3594-3636) and `SearchWindow` (cs:3652-3943) live inside MainWindow.xaml.cs.

## 1. Feature inventory

### Shell

**A-01 Main window.**
- Title "CARTO Map Browser", opens maximised, background `#F0F2F5`, no icon (xaml:5-8).
- Three columns in the ratio `1*:6*:2*`: pin list, map, edit panel (xaml:68-72).
- The map column is 6/9 of the width. SearchImage_Click wrongly assumes 0.75 (cs:552-553).
- For the rebuild: title "VMap".

**A-02 Debug console.**
- Collapsed by default. The toggle button reads `▲ DEBUG` and changes to `▼ DEBUG` (cs:662-667).
- Panel: 100 px tall, background `#1e1e1e`, Consolas 10 in `#A6E22E` (xaml:688-721).
- `Log()` appends `[HH:mm:ss] msg\n` and auto-scrolls. The log grows without limit (cs:100).
- **For most errors this panel is the only feedback the user gets.**
- The first line is "App started." (cs:97).

**A-03 Startup.**
- Creates `<exe>\images`, then starts `InitializeMap` as async void (cs:92-98).
- The map opens at `[20,0]`, zoom 2 (map:126).
- **Nothing is remembered between sessions:** no settings, no recent-files list, no registry, no localStorage. The .cs and all three HTML files were grepped.
- The user must press Load List every session.

**A-04 Progress bar.**
- `ImportProgress` is 4 px, `#3498db` on `#EEE`.
- Visible only while an xlsx loads or a CSV imports. Reports 0-100 per row (cs:1053-1090, 2100-2139).

### Project lifecycle

**A-05 New List** (cs:2078).
- SaveFileDialog with filter `Excel files (*.xlsx)|*.xlsx` and default name **NewMap.xlsx**.
- Sets `_xlsxPath`, clears the list, calls `ClearUI`, writes a header-only workbook, then runs `OpenSpreadsheet`.
- Saving a new list over an existing path **inherits that path's images, areas and paths**, because the image folder is keyed by the path hash.
- Pending edits are **discarded without auto-save**.

**A-06 Load List** (cs:2079, 1045-1091). OpenFileDialog `*.xlsx` with no initial folder, then `OpenSpreadsheet`:
1. Sets `_xlsxPath`, clears the list, calls `ClearUI`.
   - **Bug:** this happens before the selection flags are reset. The sidebar can stay in "PATH" mode showing the old project's path.
2. Resets the selection.
3. Computes the image folder `images\<GetStringHash(path)>` and creates it.
4. Runs `LoadAreas()` and `LoadPaths()`.
5. On a background task:
   - Opens `XLWorkbook`, takes `Worksheet(1)` (the first sheet, whatever its name).
   - Reads `RangeUsed().RowsUsed().Skip(1)`: this skips the first *used* row, and empty rows vanish.
   - Maps columns **by position**, not header name (see §3.1).
6. Calls `RefreshMarkersOnMap(fitBounds:true)`.
   - The fit covers **pins only**, with padding 50 (map:916).
   - A project with areas or paths but no pins keeps the current view.

On any exception it logs "Load error". The list stays empty and the **previous project's markers, areas and paths stay drawn**. An empty sheet makes `RangeUsed()` return null, giving the same outcome.

**A-07 WriteExcelToDisk** (cs:1093-1115).
- Returns early if there is no path.
- Builds a **new** workbook with one sheet, **"Locations"**.
- Header row: bold, fill **#E8FF47**.
- Writes all rows in list order, then `AdjustToContents`, then `SaveAs`.
- Consequences:
  - Destroys any other sheets, columns or formatting the user added.
  - Not atomic, no backup.
  - A locked file (open in Excel) gives only "Save error" in the hidden log.

**A-08 Import CSV** (cs:2081-2141). A Yes/No/Cancel question box, title "Import CSV", with this text:

> Import CSV from a file?
>
> Yes = Import from file (new project)
> No = Import from clipboard (add to current project)
> Cancel = Abort

- **Yes (file, new project):**
  - OpenFileDialog `*.csv`, read with `File.ReadAllText` (UTF-8, BOM stripped).
  - SaveFileDialog with default **data.xlsx**.
  - Sets the path and image folder, loads areas and paths, parses, writes the xlsx, refreshes with fit.
  - **CSV IDs are kept exactly as given, including blanks.** searchmap always emits blank IDs (search:1409, 1437).
  - Does **not** clear the selection or UI, or the copied path pin.
  - If parsing throws after `_xlsxPath` changed, the old project's list is still loaded and a later Save writes it into the new file.
- **No (clipboard, append):**
  - Each failed check logs and shows a message box:

    | Check | Message |
    |---|---|
    | No project open | "Open or create a project first, then import from the clipboard to add to it." |
    | No text on the clipboard | "The clipboard does not contain any text." |
    | Only whitespace | "The clipboard text is empty." |
    | Zero rows parsed | "No data rows were found on the clipboard." |

  - IDs are renumbered from `max(int IDs)+1`; non-numeric IDs are ignored.
  - Rows are appended, the xlsx is written, markers refresh with no fit.
  - Logs "Added N item(s) from clipboard."

**A-09 CSV parsing** (cs:2144-2175).
- Line endings normalised to `\n`; empty lines dropped; fewer than 2 lines gives nothing.
- **Header:** `Split(',')`, trimmed, all `"` removed.
- **Rows:** `ParseCSVLine`, where a `"` toggles quoting. Values are trimmed.
  - The escape `""` vanishes, so embedded quotes are lost.
  - Quoted multi-line cells break. searchmap emits both (search:1426-1429).
- **Mapping:** by name, case-insensitive, over ID, Title, Year, Latitude, Longitude, Description, Info, Search, Score, Sight, SightLat, SightLon.
  - Unknown columns are ignored.
  - Missing values become `""` or `0`.
  - Numbers are parsed with the current culture; failures become 0.
- The user's own `Desktop\Town Halls\data.csv` has header `ID,Title,Year,Latitude,Longitude,Description,Score`, a UTF-8 BOM and CRLF line endings.

**A-10 Project key.** `GetStringHash` (cs:2176):
- Input: the **exact full xlsx path string** from the dialog, so it is case-sensitive.
- Output: SHA-256 of the UTF-8 path, first 4 bytes, as 8 uppercase hex characters.
- Verified: 15 of the 46 folders match a current xlsx (§6).

### Left panel

**A-11 PinList** (xaml:109-168, cs:353-363).
- Bound to `_allLocations` in spreadsheet order, with no sort or filter.
- Each row:
  - 34×34 thumbnail, corner radius 3, background `#F2F2F2`, border `#E2E2E2`.
  - ID in 9 pt bold `#999`.
  - Title in 11 pt `#333` with ellipsis.
  - Bottom border `#EEE`.
- Refresh works by setting `ItemsSource` to null and back (the data class has no change notification).
- **Every thumbnail is re-read from disk on each `RefreshMarkersOnMap`**, which means on every pin save.

**A-12 PathNodeList** (xaml:173-229, cs:398-416).
- Shows the selected path's nodes in stored order, which is the path order. Route nodes are included.
- Each row is a thumbnail plus the Title in 12 pt; no ID.
- Selecting a node highlights it and scrolls it into view.
- Title edits appear only after the next selection; the list is not rebound on save.

**A-13 UpdateSidebarMode** (cs:371-393).
- **Path node selected:** header "PATH", PathNodeList shown, **Copy Pin button shown**, list refreshed.
- **Otherwise:** header "PINS", PinList shown, Copy Pin hidden.

**A-14 Search button** "🔍 Search" (38 px, `#16a085`, xaml:97-107).
- Opens a non-modal `SearchWindow` (cs:3556-3569).
- On failure: "Could not open Area Search: …".
- Its data comes back into the app only through Import CSV → No (clipboard).

**A-15 Thumbnails.**
- `LoadTopThumbnail` (cs:448-467):
  - Takes the first `{safeId}_*.png`, sorted by full path, so **the oldest timestamp wins**.
  - Loaded without locking the file, decoded at 64 px wide, frozen. Returns null on any error.
- `LoadSquareCrop` (cs:473-506):
  - Same file, cropped to the largest centred square.
  - Scaled down to 256 px only if larger, never up.

### Selection and editing

**A-16 Selecting a pin on the map** (cs:164-191).
- The page sends SELECT on **mousedown and again on click** (map:895-905).
- The C# side:
  1. Finds the pin by ID, first match. Duplicate or blank IDs all select the first one.
  2. Auto-saves (A-22). There is **no same-item check**, so clicking the selected pin still reloads it.
  3. Sets the selection and loads the form, then syncs the list (highlight and scroll into view).
  4. Calls `highlightMarker`. This re-applies the selection ring, because the auto-save rebuilt all markers (comment cs:177-184).
- Images are no longer fetched automatically on selection (cs:186-189).

**A-17 Selecting a pin in the list** (cs:517-544).
- Ignored while list events are suppressed, or if the same item is already selected.
- Auto-saves, selects, loads the form, then calls **`selectMarker`**.
- `selectMarker` **pans** to the pin at zoom of at least 6, animated (map:183-189). A map click does not pan.

**A-18 Selecting an area** (cs:192-209). SELECT_AREA from a polygon click (map:400): auto-save, select as area, load the form, clear the PinList highlight.

**A-19 Selecting a path or node on the map** (cs:260-270, 1780-1797).
- A click on the line sends an empty node id, which **selects the first node**.
- A click on a node pin sends its id (map:726, 823-827).
- If it is a different node: auto-save, then `SelectPathNode`, which sets the flags, loads the form and clears the PinList highlight.

**A-20 Selecting a node in PathNodeList** (cs:420-444). Auto-save, select (same path), load the form, `highlightPath(pathId, nodeId)`. The map does not recentre.

**A-21 Loading the form** (`LoadSelectedToUI`, cs:1117-1129).

| Field | Value shown |
|---|---|
| EditTitle | Title |
| EditScore | Score |
| EditYear | Year |
| EditDesc | Description |
| EditInfo | Info |
| EditSearch | Search |
| EditCoordinates | `"{Latitude}, {Longitude}"`, current culture, full precision (e.g. `51.513790426758206, -0.0912`) |
| EditSightTitle | Sight |
| EditSightCoordinates | `"{SightLat}, {SightLon}"`, or empty when both are 0 |

Then it calls `showSight`, `LoadImages`, takes the snapshot, and runs `UpdateSidebarMode`.

**A-22 Unsaved changes: auto-save, never a prompt.**
- **Fingerprint:** the 9 fields joined with `\u001f`, in the order Title, Score, Year, Desc, Info, Search, Coordinates, SightTitle, SightCoordinates (cs:1141-1149).
- **Dirty:** something is selected, a snapshot exists, and the fingerprint differs (cs:1153-1157).
- **`ConfirmDiscardOrSaveChanges`** (cs:1168-1177) saves silently through `PersistSelectedFromUI` and **always returns true**.
  - Every "user cancelled → `ReassertCurrentSelectionOnMap`" branch is therefore dead.
  - `_suppressDirtyPrompt` is never set.
- **Where it runs:** map SELECT, SELECT_AREA, SELECT_PATH (different node), node drag (different node), both lists, AddNewItem, AddNewArea, Extend, Insert, Paste, Copy Pin.
- **Where it does not run:** New List, Load List, Import CSV, **window close** (there is no Closing handler), New Path, the Fetch-All loop, Delete.
- **Why it works this way** (cs:1159-1167): a prompt broke the user's flow, and dragging one node while another had unsaved edits used to overwrite them.

**A-23 Save** (green `#27ae60`, 45 px; cs:1413-1465).
1. Copies the text fields into the selected record.
2. **Coordinates:** split on `,`; each half parsed with the current culture. A half that fails to parse leaves that value unchanged, silently.
3. **Sight GPS:** if it has fewer than 2 parts (e.g. empty), sets SightLat/SightLon to 0.
4. Routes by kind:

| Selected item | Steps |
|---|---|
| Area | SaveAreas, RefreshAreasOnMap, showSight, highlightArea |
| Path node | SavePaths, RefreshPathsOnMap, showSight, highlightPath |
| Pin | return if no xlsx (**skipping the re-snapshot**); otherwise WriteExcelToDisk, RefreshMarkersOnMap, showSight, highlightMarker |

5. Re-takes the snapshot.

Editing an area's coordinates moves its bottom-right corner; the other corners keep their offsets, so the whole shape moves.

**A-24 Re-asserting the selection on the map** (cs:1184-1208).
- Nothing selected: raw JS `clearAreaHighlight(); clearPathHighlight(); markers.forEach(…weight 1.5, #333)`.
- Area: `highlightArea`.
- Path node: `highlightPath`.
- Pin: `selectMarker`, which **pans**.
- Live callers are only the three end-of-export paths (cs:2335, 2344, 2350).

**A-25 Colour mode button** (24×24; xaml:347-356; cs:112-120).

| Mode | Label | Colour | Map colouring (map:249-266) |
|---|---|---|---|
| Score (default) | S | `#d35400` | Score clamped to 1-10, blended rgb(112,94,82) → (255,215,0); empty = `#808080` |
| Year | Y | Black | Grey scale from the earliest year (black) to the latest (white); not a number = grey; zero range = white |

- Each toggle calls `RefreshMarkersOnMap` and logs "Mode: …". The mode is not remembered.
- `RefreshMarkersOnMap` (cs:339-349):
  - Computes min and max year with strict `int.TryParse` over pins; both are 0 if none parse.
  - Calls `addMarkers(json, 'score'|'year', min, max, fit)`, then redraws areas, paths and the pin list.
- JS uses the lenient `parseInt`, so a year like "1850s" is coloured but does not count toward the range.

**A-26 Paste coordinates "P"** (grey `#7f8c8d`; cs:641).
- If the clipboard text, trimmed, contains a comma, it goes into Coordinates and **saves all fields immediately**.
- If nothing is selected, the text is set but not saved.

**A-27 Paste sight GPS "P"** (red `#c0392b`; cs:642). The same, for Sight GPS.

**A-28 Sight circle** (map:268-272).
- Drawn on every load and save: radius **50 m**, colour `#f1c40f`, fill 0.5, on a non-interactive layer (z 350).
- Skipped when either value is missing or both are 0.
- Only one circle exists at a time.
- The coordinates are inserted into the script with the current culture (cs:1125), which breaks on comma-decimal locales.

**A-29 Image search "🔍"** (`#2980b9`; cs:546-639).
- Does nothing if Search Terms is empty.
- Otherwise opens a separate window titled "Search: {term}", sized to 90% of an assumed map area, showing `https://duckduckgo.com/?q="term"&iar=images&iax=images&ia=images` (quoted, URL-escaped).
- An injected script watches drags. Dragging an image at least 6 px sends `DRAG_IMAGE`, and C# starts a real WPF drag from `ImageDropZone` carrying "ImageUrl" and Text.

**A-30 Build Prompt** (`#314d5c`; cs:3573-3636).
- Opens a non-modal `PromptBuilderWindow`: 900×1200, background `#6b6354`, showing `generator.html`.
- Its only message is `{action:'COPY', text}`, which copies to the clipboard. It never touches the project data.

### Map-driven actions

**A-31 New Item here** (cs:1467-1474).
- **Does nothing, silently, if no xlsx is loaded.**
- Auto-saves, then gives the new pin ID `max(int IDs)+1`. A deleted top ID gets reused.
- New pin: Title "New Item", Score "0", Year = current year, other text fields null.
- Adds it, selects it, loads the form, writes the xlsx, refreshes the map.

**A-32 Create Area / Create TL Area** (cs:1486-1524).
- Needs a project; otherwise logs "Open or create a project before adding an area."
- Auto-saves. ID = `A{max+1}`. The A prefix keeps area IDs apart from pin IDs, because images share one folder (cs:1494-1495).
- New area: Title "New Area" or "New TL Area", **Score "1"**, Year = current year, size 200 m, no corners yet. **The click point becomes the bottom-right corner.**
- Saves, redraws, selects it, clears the PinList highlight, highlights the area.
- Logs "(TL) Area created at lat, lng" to 5 decimals.

**A-33 Dragging an area corner.** Corner pins appear only while the area is selected.
- On release the page sends `AREA_MOVED {id, lat, lng, corners:{tl, tr, bl:{dLat, dLng}}}`, where lat/lng is the bottom-right pin's position (map:450-462).
- `UpdateAreaCorner` (cs:1559-1578) stores the new anchor and offsets; a missing corner key becomes a (0,0) offset (cs:1543-1552).
- Saves areas. If the area is selected, rewrites Coordinates and **re-takes the snapshot**.
- Logs the move to 7 decimals. No redraw, because the page already shows it.

**A-34 Delete Area from the map menu** (cs:1526-1540).
- **No confirmation.** Saves, redraws, and clears the UI if that area was selected.
- Images stored under the area ID are left on disk.

**A-35 New Path** (cs:1695-1716).
- Needs a project; otherwise logs.
- Creates two nodes:
  - "Path Start" at the click point.
  - "Path Point" **100 m away in a random direction** (flat-earth approximation, 111,320 m per degree; cs:1657-1667).
- IDs: the path gets `P{max+1}`; nodes get `PN{max+1}` across all paths (cs:1672-1689).
- Path Title is always "New Path". **There is no way to rename a path in the UI;** all 18 real paths are called "New Path".
- Saves and redraws. It **does not select the new path and does not auto-save first**.
- Why two nodes: a single pin leaves no line to click (cs:1691-1694).

**A-36 Extend Path** (cs:1722-1757).
- Only on an end node. A middle node logs "Only the start or end of a path can be extended."
- Auto-saves, then adds a "Path Point" 100 m from that end in a random direction.
  - Last node: appended.
  - First node: inserted at position 0.
- Saves, redraws and selects the new node.
- Uses `highlightPath`, **deliberately not `selectPath`**, so the map does not refit and recentre (cs:1751-1755).

**A-37 Insert Pin / Add Route Node** (cs:1877-1938).
- Needs at least 2 nodes. Auto-saves.
- Finds the nearest segment. Longitude is scaled by cos(latitude of the click) and the projection is clamped to the segment.
- Inserts after that segment's first node, at the click point, titled "Path Point" or "Route Node".
- Saves, redraws, selects and highlights.
- Route nodes (cs:3961-3967): drawn smaller and black, no information, no images, left out of the export.

**A-38 Dragging a path node** (cs:271-297, 1800-1819).
- On release the page sends `PATH_NODE_MOVED` (map:841-852).
- If it is a different node, C# auto-saves the old one and selects this one; the drag itself selects.
- `UpdatePathNode` stores the new position and saves paths. If selected, it rewrites Coordinates and **re-takes the snapshot**.

**A-39 Deleting a node or path from the map menu.**
- **Delete Pin** (cs:1826-1866), **no confirmation**:
  - If the path has 2 or fewer nodes, **the whole path is deleted**.
  - If the deleted node was selected, the selection moves to the node now at the same position (or the new last one).
  - Otherwise it calls `highlightPath(pathId, null)`, which re-selects the path on the map even though C# has something else selected.
- **Delete Path** (cs:1759-1775), **no confirmation**: clears the UI if the selection was in that path.

**A-40 Image panel modes** (`LoadImages`, cs:1210-1288).
- **Path node → "AREA IMAGES" grid** (`LoadAreaImagesForPathNode`, cs:1296-1326):
  - A route node shows the hint "Route node — shapes the path only. Not exported and holds no images."
  - Otherwise it uses the first area containing the node, **including TL areas**. The export excludes TL areas (cs:2686), so the sidebar and the export can disagree.
  - Shows square crops of every pin inside that area: 2 per row, square cells, max height 240, scrolls.
  - Hints: "This path node is not inside an area." / "No images in this area's nodes yet."
- **TL area →** the same read-only grid (cs:1332-1351), hint "No pins with images inside this TL area yet." It previews exactly what the export's appendix page will hold.
- **Pin or normal area →** one editable 160×160 slot.
  - Shows only the first file, which is the oldest (cs:1247-1254).
  - "Drag an image here" appears only when there is no image.
  - The pin list is rebound to refresh the thumbnail. The path-node branch at cs:1281-1286 can never run.
  - Right-click "Delete Image" (red) **permanently deletes** the file (cs:3544).
  - Header buttons, left to right: IMAGES label, Fetch Image (`#2980b9`), Fetch All Missing (`#8e44ad`), P paste (22×22, `#27ae60`).
- **Two point-in-area functions:** `PointInArea` (cs:1365-1411) duplicates `IsPointInArea` (cs:2718).
  - Both build the corners top-left, top-right, bottom-right, bottom-left from the anchor plus offsets.
  - With no corners they use a default square extending **north and west** of the anchor (size 0 or less means 200 m).
  - Both use a standard ray-casting test.

**A-41 One image per ID** (images slice; summarised here for the data contract).
- Paste, drop, download and local file all go through one path:
  1. Crop to the centre square at the original pixel size (cs:779-790).
  2. **Delete every existing `{safeId}_*.png`** for that ID (cs:765-774).
  3. Save `{safeId}_{yyyyMMddHHmmss}.png` (cs:757-804).
- **Exception:** Fetch (cs:970-1015) saves **without deleting old files**. On a pin that already has an image, the new file is never shown, because the oldest wins.

**A-42 Copy Pin / Paste Pin** (cs:1952-2073). The Copy Pin button (35 px, `#8e44ad`) shows only when a path node is selected, including route nodes.
- **Copy:**
  - Auto-saves, then copies the 11 data fields.
  - The ID is not copied, and neither is the route-node flag.
  - Remembers the source ID and tells the map a pin is available to paste.
  - Logs "Copied path pin … Right-click a path segment to Paste Pin."
- **Paste Pin** (line menu, map:741):
  - Auto-saves, then inserts at the nearest segment, **at the click point**, with a new PN ID.
  - Copies each source image `{src}_*.png` to `{dst}_{timestamp}_{000}.png`.
  - Saves, redraws, selects.
- The copied pin is **never cleared**. It survives loading another project, and every path redraw re-announces it (cs:1648-1651).
- Purpose: reordering pins by copying one and pasting it where it belongs (cs:1940-1946).

**A-43 Delete button and Delete key → `DeleteSelected`** (`#e74c3c`, 45 px; cs:2185-2220).
- Question box "Delete {what}?", title "Confirm", Yes/No, where {what} is "this area", "this route node", "this path point" or "this pin".
- Area → `DeleteArea`. Path node → `DeletePathNode` (2 nodes or fewer deletes the path). Pin → remove, clear the UI, write the xlsx, refresh.
- **Image files are never deleted.** A deleted top-ID pin's image reappears on the next New Item.

**A-44 Open in Google Maps** (pins and areas only; cs:210-215).
- Opens `https://www.google.com/maps/search/?api=1&query={lat},{lon}` in the default browser.
- The numbers are taken as raw JSON text, so this one is safe across locales.

**A-45 Get GPS** (in every context menu; cs:324-331).
- Copies the **right-clicked point**, not the item, as `lat, lng` to 7 decimals in invariant format (e.g. `51.5137904, -0.0912000`).
- Logs "Copied GPS: …" or "Clipboard error: …".
- The format pastes straight back into the P buttons.

**A-46 Delete key.**
- **WPF window handler** (cs:2228-2244):
  - Acts on the Delete key only.
  - Ignored while typing in a text box, while the **map has focus** (the page relays the key instead, avoiding a double prompt), or when nothing is selected.
- **Page handler** (map:160-167): Delete outside an input, textarea or editable element sends `DELETE_SELECTED`.
- **This is the only keyboard shortcut in the app.** There is no Ctrl+S and no Esc.

**A-47 Map input is blocked during export.**
- While a manual capture ("snip") is pending in Export Path, **every map message except SNIP_RESULT is ignored** (cs:139-162).
- SNIP_RESULT carries `{status 'ok'|'auto'|'cancel', x, y, w, h in CSS px, dpr?, vw?, vh?}`. A missing status counts as cancel; the optional values default to dpr 1 and vw/vh 0.
- The WPF buttons, lists and the Delete key are **not** disabled during export.
- Export Path with no path node selected shows "Select a path first." (cs:2287-2291).

**A-48 lookedat.txt** (cs:812-852).
- One ID per line, appended with CRLF after every fetch attempt, including skipped and failed ones.
- **Nothing reads it any more.** `IsLookedAt` has been dead since automatic fetch on first look was removed.

## 2. UI parity checklist (MainWindow.xaml)

Shared styles:
- **EditLabel:** grey `#555`, 10 pt bold, 3 px bottom margin.
- **EditBox:** white text box, `#333` text, `#CCC` border, padding 8,5, 12 px bottom margin, 14 pt.
- **IconButton:** 32×32, white bold, no border, hand cursor, corner radius 3.

Left column:
1. `SidebarHeader` "PINS"/"PATH" on a `#2c3e50` bar (xaml:86-94).
2. `BtnSearch` "🔍 Search", 38 px, `#16a085` → `OpenSearch_Click` (xaml:97-107).
3. `PinList` → `PinList_SelectionChanged` (xaml:109-168).
4. `PathNodeList` in the same cell, hidden by default → `PathNodeList_SelectionChanged` (xaml:173-229).

Middle column:

5. `MapControl` (WebView2).

Right column (rows: `*`, auto, auto; the comment at xaml:241-245 is out of date):

6. Form area, a scroller that stops a long description from squeezing the image area:
   - `ImportProgress`.
   - "New List (.xlsx)" (35 px, `#2c3e50`) → `NewList_Click`; "Load List (.xlsx)" (`#3498db`) → `LoadSpreadsheet_Click`.
   - "Import CSV (.csv)" (`#9b59b6`) → `ImportCSV_Click`; "Build Prompt" (`#314d5c`) → `OpenPromptBuilder_Click`.
   - Separator.
   - TITLE: `EditTitle`, 16 pt bold.
   - SCORE (label `#d35400`): `EditScore`, bold.
   - `BtnColorMode` S/Y → `ToggleColorMode_Click`.
   - YEAR: `EditYear`.
   - COORDINATES: P (`#7f8c8d`) → `PasteCoords_Click`, then `EditCoordinates`.
   - DESCRIPTION: `EditDesc`, min height 50, wraps, accepts Enter, grows with content.
   - INFO: `EditInfo`, min height 35, wraps.
   - SEARCH TERMS (`#2980b9`): 🔍 → `SearchImage_Click`, then `EditSearch`.
   - Separator.
   - SIGHT TITLE (`#c0392b`): `EditSightTitle`.
   - SIGHT GPS: P (`#c0392b`) → `PasteSightCoords_Click`, then `EditSightCoordinates`.
7. Image area (xaml:434-633):
   - `NormalImagePanel`, containing:
     - Header: "IMAGES", "Fetch Image" → `FetchImage_Click` (tooltip "Fetch a placeholder image for the selected pin"), "Fetch All Missing" → `FetchAllMissingImages_Click` (tooltip "Fetch an image for every normal pin that has none yet"), P → `PasteImage_Click` (tooltip "Paste image from clipboard").
     - `ImageDropZone`: accepts drops (`DragOver`/`DragLeave`/`Drop`). While a valid drag hovers it shows a green `#27AE60` border and a faint green fill. It must stay full width, because Fetch temporarily puts a WebView2 inside it.
     - 160×160 placeholder (`#FAFAFA`), `DropHint`, and `ImageGallery` with the "Delete Image" menu → `DeleteImage_Click`.
   - `PathNodeImagePanel`, hidden by default: label "AREA IMAGES", `PathNodeImageHint`, and `PathNodeImageGallery` (2 per row, square cells).
8. Bottom buttons:
   - `BtnCopyPin` "Copy Pin" (hidden by default) → `CopyPin_Click`.
   - Save / Export Path / Delete, 45 px, colours `#27ae60` / `#2980b9` / `#e74c3c` → `SaveToExcel_Click` / `ExportPath_Click` / `DeleteItem_Click`.
   - `DebugPanel`/`DebugLog`, then `BtnDebugToggle` → `ToggleDebug_Click`.

Window-level: `PreviewKeyDown` → `Window_PreviewKeyDown`.

Pop-up windows:
- DuckDuckGo search window (A-29).
- `PromptBuilderWindow` 900×1200 (A-30).
- `SearchWindow` "Area Search", 1920×1290, background `#2c3e50` (cs:3659-3670).

## 3. Data contracts

### 3.1 The xlsx

Written as sheet **"Locations"**; row 1 holds the headers (bold, fill `#E8FF47`). Columns are fixed:

| Col | Header | Cell type |
|---|---|---|
| A | ID | text |
| B | Title | text |
| C | Year | text |
| D | Latitude | number |
| E | Longitude | number |
| F | Description | text |
| G | Info | text |
| H | Search | text |
| I | Score | text |
| J | Sight | text |
| K | SightLat | number (0 = none) |
| L | SightLon | number (0 = none) |

- Confirmed on three real files (churches, Town Halls, Manchester): sheet name, exact headers, and cell types all as above.
- **Reading:** `Worksheet(1)`, rows after the first used row, columns by position 1-12. Text columns via `GetValue<string>` (ID trimmed); D, E, K, L via `GetValue<double>`. Any exception aborts the whole load.
- **Areas and paths are not stored in the xlsx.**

### 3.2 The image folder

- **Base:** `<exe dir>\images` = `C:\Users\swill\source\repos\videoMap\videoMap\bin\Debug\net8.0-windows\images` (cs:48).
- **Per project:** `images\<8 hex chars>`.
- **Files inside:**
  - `{safeId}_{yyyyMMddHHmmss}.png`: square images at source resolution, 0.06–4.4 MB each.
  - `{safeId}_{yyyyMMddHHmmss}_{000}.png`: only from Paste Pin copies; none exist on disk.
  - `areas.json`, `paths.json`, `lookedat.txt`.
- **safeId** = the ID with characters illegal in file names removed, then trimmed.
- **Lookup:** `{safeId}_*.png` sorted by full path; the first (oldest) wins. Windows file names ignore case, so "a1" and "A1" collide.
- **ID prefixes** in the shared folder: pins are plain numbers, areas `A{n}`, paths `P{n}`, nodes `PN{n}`. On disk there are **no A* or PN* images**; all 668 PNGs belong to numeric pin IDs.

### 3.3 areas.json

- Written with `File.WriteAllText` + `JsonSerializer` defaults (cs:1600):
  - UTF-8 without BOM, compact.
  - **PascalCase** property names, and reading is **case-sensitive**.
  - Characters such as `'`, `<`, `>` and `£` are escaped as `\u0027`, `\u003C`, `\u003E`, `\u00A3`.
- Area-specific fields come first:

```json
[{"SizeMeters":200,"IsTL":false,"Corners":{"tl":{"dLat":..,"dLng":..},"tr":{..},"bl":{..}},"ID":"A1","Title":"..","Year":"2026","Latitude":51.5,"Longitude":-0.09,"Description":"..","Info":"..","Search":"..","Score":"1","Sight":"..","SightLat":0,"SightLon":0,"IsRouteNode":false}]
```

- **Latitude/Longitude** = the bottom-right corner (the anchor).
- **Corners** = offsets in degrees from that anchor; the anchor itself is (0,0). `null` means a default square of `SizeMeters` to the north-west.
- **IsTL** marks a TL area. **IsRouteNode** is inherited and meaningless here.
- **Older files on disk:**
  - 4 of 8 files have **no `IsTL` key**.
  - 3 files have an area with `Corners:null`.
  - Missing values must default: IsTL false, SizeMeters 200, IsRouteNode false.
- A read error gives an empty list plus a log entry.

### 3.4 paths.json

Same encoding:

```json
[{"ID":"P1","Title":"New Path","Nodes":[{ID,Title,Year,Latitude,Longitude,Description,Info,Search,Score,Sight,SightLat,SightLon,IsRouteNode}...]}]
```

- **Node order is the drawn and exported order.** Node IDs are out of numeric order because of inserts (e.g. PN1, PN2, PN7, PN3). Descriptions contain line breaks.
- **Older files:**
  - 7 of 16 files have **no `IsRouteNode` key**.
  - One file (C4BD4937) has 3 paths.
  - One file (8793A062) has only a path with ID `P3`.
  - Every path title is "New Path".

### 3.5 lookedat.txt

One trimmed ID per line, appended with CRLF. Written but never read (A-48).

### 3.6 CSV

The standard header, identical to what searchmap produces: `ID,Title,Year,Latitude,Longitude,Description,Info,Search,Score,Sight,SightLat,SightLon`. Any subset in any order works, because columns are matched by name.

### 3.7 In-memory data (cs:3946-4037)

- **LocationData:**
  - `ID`, `Title`, `Year` (text).
  - `Latitude`, `Longitude`.
  - `Description`, `Info`, `Search` (the image search term).
  - `Score` (text; the colour scale expects 1-10).
  - `Sight`, `SightLat`, `SightLon` (0,0 = none).
  - `IsRouteNode`.
  - `Thumbnail`: for the UI only, excluded from JSON.
- **AreaData** (extends LocationData): `SizeMeters=200`, `IsTL`, `Corners`.
- **AreaCorners:** `tl`, `tr`, `bl`, each a `CornerOffset{dLat, dLng}`.
- **PathData:** `ID`, `Title`, `Nodes`.
- **SnipResult:** `Status`, `X`, `Y`, `W`, `H`, `Dpr=1`, `Vw`, `Vh`.

MainWindow fields (cs:30-90, 862):

| Field | Purpose |
|---|---|
| `_allLocations`, `_areas`, `_paths` | the three stores |
| `_selectedLocation` | the selected object |
| `_selectedIsArea`, `_selectedIsPathNode` | which kind is selected |
| `_selectedPathId` | the path that owns a selected node |
| `_xlsxPath` | project identity |
| `_currentProjectImageFolder` | `images\HASH8` |
| `_baseImageFolder` | `images` base |
| `_isColorByScore` | colour mode |
| `_suppressPinListEvent`, `_suppressPathNodeListEvent` | stop list handlers firing on programmatic changes |
| `_rng` | random direction for new path points |
| `_copiedPathNode`, `_copiedPathNodeSourceId` | Copy Pin clipboard |
| `_uiSnapshot` | unsaved-changes baseline |
| `_pendingSnip` | export capture in progress |
| `_suppressDirtyPrompt` | never used |
| `_fetchingImages` | stops a second fetch starting |

## 4. Integration points

### 4.1 Messages from the map page to C#

The page calls `postMessage({action, data})` with an object (cs:125-333). The C# handler has **no try/catch**, so a malformed message crashes the app.

| Action | Data | Handled in |
|---|---|---|
| SNIP_RESULT | {status, x, y, w, h, dpr?, vw?, vh?} | A-47 |
| SELECT | full pin object (uses ID) | A-16 (sent twice per click) |
| SELECT_AREA | full area object (uses ID) | A-18 |
| OPEN_GOOGLE | full pin or area (uses raw Latitude/Longitude) | A-44 |
| NEW_ITEM | {lat, lng} | A-31 |
| CREATE_AREA | {lat, lng} | A-32 |
| CREATE_TL_AREA | {lat, lng} | A-32 |
| DELETE_AREA | {id} | A-34 |
| CREATE_PATH | {lat, lng} | A-35 |
| EXTEND_PATH | {pathId, nodeId} | A-36 |
| DELETE_PATH | {pathId} | A-39 |
| DELETE_PATH_NODE | {pathId, nodeId} | A-39 |
| INSERT_PATH_NODE | {pathId, lat, lng} | A-37 |
| INSERT_ROUTE_NODE | {pathId, lat, lng} | A-37 |
| PASTE_PATH_NODE | {pathId, lat, lng} | A-42 |
| SELECT_PATH | {pathId, nodeId ('' = line)} | A-19 |
| PATH_NODE_MOVED | {pathId, nodeId, lat, lng} | A-38 |
| AREA_MOVED | {id, lat, lng, corners} | A-33 |
| DELETE_SELECTED | {} | A-46 |
| GET_GPS | {lat, lng} | A-45 |

Messages from the other windows:
- DuckDuckGo popup: `DRAG_IMAGE {url}`, sent as a JSON string.
- Prompt Builder: `COPY`.
- Area Search: `COPY` and `READ_CLIPBOARD`.

### 4.2 Calls from C# into the map

Data is passed as `JsonSerializer` output inside the script text. Plain numbers are inserted with the current culture.

| Call | When it is made | cs |
|---|---|---|
| `addMarkers(pins, mode, minYear, maxYear, fit)` | every marker refresh | 345 |
| `addAreas(json)` | area refresh | 1607 |
| `addPaths(json)` plus `setPastePinAvailable(true)` if a pin is copied | path refresh | 1647-1651 |
| `highlightMarker(id)` | after select, save, fetch | 184, 915, 1460 |
| `selectMarker(id)` (pans) | list click, re-assert | 542, 1205 |
| `highlightArea(id)` | area create, save, re-assert | 1195, 1444, 1522 |
| `highlightPath(pathId, nodeId or null)` | path actions, save, re-assert | 443, 1200, 1453, 1755, 1858, 1863, 1917, 2044 |
| `showSight(lat, lng)` | every load and save | 1125, 1443, 1452, 1459 |
| raw clear-highlights script | re-assert with nothing selected | 1188 |
| `setPastePinAvailable(true)` | Copy Pin | 1982 |
| `beginSnip`, `cancelSnip`, map puppeting script | Export Path | 2343, 2899-3180 |

`selectArea` and `selectPath` exist in the page but C# never calls them.

### 4.3 External services

- **Map tiles:** CARTO Voyager, `https://{s}.basemaps.cartocdn.com/rastertiles/voyager/{z}/{x}/{y}{r}.png`, deepest real zoom 20, map allows zoom 22 (map:128-132).
- **Leaflet 1.9.4** from unpkg (map:4-5). Needs internet; no fallback.
- **Google Maps** search link (A-44).
- **DuckDuckGo** image search, in the popup and for Fetch. Image downloads use a Chrome/124 user agent, a DuckDuckGo referer and a 30 s timeout (cs:726-730).
- **overpass-turbo and Nominatim**, used by the Area Search window (another slice).

## 5. Selection states, dialogs and shortcuts

**Selection states** (exactly one at a time):
- None.
- Pin.
- Area (a TL area is a subtype).
- Path node (a route node is a subtype; the owning path ID is kept).

Every UI-driven change of selection auto-saves the previous item first (A-22).

**Unsaved-changes data-loss bug:** the baseline is re-taken after an area corner drag or a path node drag (cs:1572-1576, 1813-1817).
- If the user typed into another field and then dragged, the typed text now counts as "saved" but was never written.
- It is lost when the selection changes.

**Other states:**
- Export capture in progress: the map is blocked.
- `_fetchingImages`: stops a second fetch run.
- Copied path pin: kept until the app closes.

**Dialogs:**
- **Save dialogs:** NewMap.xlsx, data.xlsx, and `{path title}.docx` (an empty title becomes "path"; cs:2300-2305, 3537-3542).
- **Open dialogs:** xlsx and csv.
- **Message boxes:**
  - The Import CSV choice and the four clipboard-import errors.
  - "Delete {what}?".
  - Export: "Select a path first.", "The selected path has no pins to export.", the capture-mode Yes/No/Cancel, and the failure message.
  - "Could not open …" when a pop-up window fails.

**Shortcuts:** only the Delete key.

## 6. The user's real data

- `images\` holds **46 project folders** with **668 PNGs, about 721 MB**.
  - 33 older loose PNGs sit directly in `images\` (from 03/06, before per-project folders).
  - 1 loose PNG sits in the exe folder.
- JSON files: `areas.json` in 8 folders, `paths.json` in 16, `lookedat.txt` in 13. Many folders are empty (abandoned projects).
- **40 IDs have more than one PNG**, from before the one-image rule plus Fetch not deleting old files. The oldest one is what the app shows.
- **Locating the xlsx files:** every .xlsx on C: was hashed and compared with the folder names. Matches:

| Folder | xlsx |
|---|---|
| BE0ED1E3 | Desktop\BOE\NewMap.xlsx |
| A4AD9FE8 | Desktop\Butler\NewMap.xlsx |
| 53C48337 | Desktop\churches\NewMap.xlsx |
| 74A827F1 | Desktop\Guildhall\map.xlsx |
| 995CA5EB | Desktop\Huish\map.xlsx |
| 0BBFE68E | Desktop\Luton\map.xlsx |
| DC1CCED3 | Desktop\Manchester\data.xlsx |
| B1CE94F2 | Desktop\Masonic Halls\data.xlsx |
| 5391FFC7 | Desktop\Masonic Halls\NewMap.xlsx |
| C763AAB6 | Desktop\Salisbury\data.xlsx |
| 5160782E | Desktop\sloane\NewMap.xlsx |
| 91474992 | Desktop\Town Halls\map.xlsx |
| FBC61DCE | Desktop\Town Halls\NewMap.xlsx |
| E00B49A6 | Downloads\map12.xlsx |
| DB947C0A | Downloads\NewMap.xlsx |

- **31 folders have no matching xlsx anywhere on C:**, including the largest:
  - B8A49ED8: 86 PNGs plus areas and paths.
  - 8793A062: 81 PNGs plus areas and paths.
  - 2697564F: 74 PNGs plus areas and paths.
  - C4BD4937: 60 PNGs plus areas and 3 paths.
- The user also keeps hand-made copies such as `map - Copy.xlsx`. A copy has a different hash, so it opens with no images, areas or paths.

## 7. Bugs, outdated patterns and fragility, with a fix for the rebuild

1. **CARTO tiles hard-coded, Leaflet loaded from unpkg** (map:4-5, 128-132). Use a switchable basemap that needs no key, bundle Leaflet locally, and serve pages with `SetVirtualHostNameToFolderMapping`.
2. **HTML pages not in source control or the project** (cs:102-105). Keep a `wwwroot` folder in the repository.
3. **4,037-line single class; three windows in one file.** Split into services (project store, image store, map bridge) plus view-models.
4. **Message handler is string-matched, has no try/catch, and there is no app-wide exception handler** (cs:125-333). Use typed message records, try/catch, and a `DispatcherUnhandledException` handler.
5. **Parsing and number formatting depend on the PC's locale** (cs:1122, 1125, 1432-1434, 2160-2168). Use invariant culture throughout and send numbers to the page as JSON.
6. **xlsx save fails silently, is not atomic, and wipes user formatting** (cs:1093-1115). Show errors on screen; write to a temp file and swap it in; keep a `.bak`; preserve the user's other sheets.
7. **A failed load leaves the old project drawn; an empty sheet crashes the load** (cs:1057-1090). Clear the map first and handle empty or blank cells.
8. **Stale PATH sidebar after loading** (cs:1047-1048, 2177). Reset state before refreshing the UI.
9. **Edits lost on New/Load/Import/close.** Auto-save before switching project and when the window closes.
10. **Typed edits lost after a drag** (the re-baseline bug in §5). Update only the coordinate part of the baseline, or save the whole form.
11. **CSV file import keeps blank or duplicate IDs** (cs:2091-2110). Blank IDs make image files collide and make selection ambiguous. Always assign fresh IDs where they are blank or duplicated.
12. **Home-made CSV parser** (cs:2175). Use a proper standard (RFC 4180) CSV parser.
13. **Deleted IDs are reused, so a new pin inherits the deleted pin's image** (cs:1471, 2185-2218). Keep an ever-increasing counter, or move images into a `deleted\` folder on delete.
14. **Delete from the map menu has no confirmation; the Delete button does** (cs:228-247). Make it consistent, or add undo.
15. **Fetch saves without deleting old files, so the newer image is invisible.** Use one image-store "set" method; keep "oldest wins" when reading, for compatibility; offer a clean-up.
16. **SELECT fires twice per click, and every save reloads the whole pin list and all thumbnails.** Make selection idempotent; use observable collections with change notification; cache thumbnails.
17. **Dead code:** the always-true confirm, `_suppressDirtyPrompt`, `IsLookedAt`, the unreachable `LoadImages` branch, `selectArea`/`selectPath` in the page, System.Drawing.Common. Remove it.
18. **Two point-in-area functions** (cs:1355-1411 vs 2686-2760); the sidebar includes TL areas and the export excludes them. Use one function with an explicit option.
19. **Project identity is a hash of the exact path, so renaming or moving an xlsx orphans its data** (31 orphans exist). Keep the same hash for compatibility, and add a "Relink image folder" command and/or a small sidecar file next to the xlsx.
20. **Data lives inside the Debug build folder** (cs:48). Make the data folder configurable, defaulting to the **existing videoMap images folder**. Never put it inside VMap's own bin folder.
21. **Out-of-date layout comment** (xaml:241-245).
22. **The copied path pin survives loading another project.** Clear it on project load.
23. **Paths cannot be renamed** (cs:1707, 2302). An editable path title would be an enhancement, not parity.
24. **The window's buttons, lists and Delete key stay active during an export capture.** Disable them while exporting.
25. **Nullable reference types are enabled but ignored.** Honour them.
26. **The map is initialised async void from the constructor.** Clicks made before the page is ready can send scripts too early. Await initialisation and queue calls until the page reports it is ready.
27. **The debug log is the only place errors appear.** Keep the panel for parity and add a visible status line.

## 8. Unknowns

- What ClosedXML 0.105 `GetValue<double>` does with a blank cell or text that looks like a number. Files written by the app are unaffected; hand-edited ones may not be.
- Where the 31 orphan folders' xlsx files went. Nothing matches anywhere on C:, and there are no xlsx files in the Recycle Bin.
- Whether ClosedXML writes a missing (null) text value as a blank cell or an empty string. Either way it reloads as empty text.
- The Windows file dialogs remember the last folder per program name. VMap has a different exe name, so its dialogs will start in a different folder.
- Export, Fetch and Search Window internals (cs:2245-3543, 3652-3943) belong to other slices.