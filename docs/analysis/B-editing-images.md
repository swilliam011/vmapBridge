> Analyst report B, produced 26/09/2026 by a read-only pass over videoMap. It is reference material behind `..\VMAP-PLAN.md`; the plan wins wherever the two differ.

This slice covers every map editing gesture (pins, areas, TL areas, paths, route nodes, copy/paste) and all image handling in videoMap. Pins (xlsx rows), areas (AreaData, stored in areas.json) and path nodes (LocationData inside PathData.Nodes, stored in paths.json) share one LocationData class and one sidebar form. The selection flags _selectedIsArea, _selectedIsPathNode and _selectedPathId decide where a save goes and which image panel shows. Every item holds at most one image, `{safeId}_{yyyyMMddHHmmss}.png`, in `<exeDir>\images\<HASH8>\`. HASH8 is the uppercase hex of the first 4 bytes of SHA-256 over the xlsx path string, and the live data sits in bin\Debug\net8.0-windows\images: 46 folders, 668 PNGs, all keyed by numeric pin IDs. Lookup is "first file by name wins", which means the oldest. Images arrive four ways. Drag-drop (http, https, base64 data: or a local file) and the clipboard P button both go through SaveSingleSquareImage: centre-crop at source pixels with no cap, purge the old image, write PNG. The DDG "Fetch Image" loads DDG in a temporary WebView2 swapped into the drop zone, waits a fixed 2 s, screenshots it and crops a square calibrated to a 544x740 layout, and does NOT purge the old image. "Fetch All Missing" loops over pins that have no image. Path nodes and TL areas instead show a read-only 2-column grid of pin images from the containing area. Areas are free quadrilaterals: the Latitude/Longitude pair is the BOTTOM-RIGHT anchor, and tl/tr/bl are degree offsets from it. Without offsets the default is a 200 m square north-west of the click; point-in-area uses ray casting in raw degrees. Paths are non-forking node chains, and node order is path order. New Path makes 2 nodes, the second 100 m away on a random bearing. Extend works from the ends only. Insert Pin and Route Node use nearest-segment insertion. Deleting down to 2 nodes deletes the whole path. Copy Pin/Paste Pin is the re-ordering workflow. IDs are max+1 with prefixes: numeric pins, A#, P#, and PN# (unique across the project). Unsaved edits auto-save silently on every selection switch. VMap must reuse the same hash and folder layout and the same JSON shapes (compact System.Text.Json, PascalCase, case-sensitive, lower-case tl/tr/bl and dLat/dLng) to read the existing data.



# Report B — pin/area/path editing and all image handling (videoMap → VMap)
Sources: MainWindow.xaml.cs (cs:LINE), MainWindow.xaml (xaml:LINE), bin\Debug\net8.0-windows\map.html (map:LINE). All access was read-only. User data folders were only listed and their JSON/txt sidecars read; no images were opened.

## 0. Overview
- Three editable kinds share LocationData (cs:3946-4037): pins (xlsx), areas (AreaData:LocationData → areas.json) and path nodes (inside PathData.Nodes → paths.json). One sidebar form edits all three.
- Selection state is _selectedLocation plus _selectedIsArea, _selectedIsPathNode and _selectedPathId (cs:33-45). Together they decide where a save goes and which image panel shows.
- One image per item, named {safeId}_{yyyyMMddHHmmss}.png in <exeDir>\images\<HASH8>\. The first file by name wins (cs:757-804, 1247-1254, 2664-2673).
- Map editing uses right-click menus in map.html that post {action,data} to C#. C# mutates, persists immediately, then calls addMarkers/addAreas/addPaths and highlight*.
- Unsaved edits auto-save silently on a selection change; ConfirmDiscardOrSaveChanges always returns true (cs:1159-1177).

## 1. Feature inventory

### Image acquisition and storage

B-01 Image search popup (🔍 IconButton beside SEARCH TERMS, xaml:400-407; cs:546-576)
- The term is EditSearch.Text.Trim() — the live textbox, which may hold unsaved text. A blank term does nothing.
- URL: https://duckduckgo.com/?q= + EscapeDataString("\"term\"") + &iar=images&iax=images&ia=images. The term is quoted, so it is an exact-phrase image search.
- Window: a non-modal WPF Window, Owner=main, title "Search: "+term.
  - Size: W = 0.9 × 0.75 × ActualWidth, H = 0.9 × ActualHeight.
  - Centre: screen origin + (0.375 × ActualWidth, 0.5 × ActualHeight).
  - Content: a new WebView2 using the default user-data folder.
- Several popups can be open at once, untracked. Nothing is persisted.

B-02 Popup drag bridge (DragBridgeScript cs:580-610, injected on every DOMContentLoaded cs:615-616)
- Attaches to every img, including ones added later (MutationObserver on the body subtree).
- Left mousedown records img.src || currentSrc || data-src. If that is empty or data:image/gif, it uses the LAST srcset URL.
- A move of 6 px or more posts JSON.stringify({action:'DRAG_IMAGE',url}). Mouseup resets. Every img adds its own window-level listeners.
- C# (cs:618-636) parses WebMessageAsJson, then on the Dispatcher calls DragDrop.DoDragDrop(ImageDropZone, DataObject{"ImageUrl"=url, Text=url}, Copy). All errors are swallowed.
- DEFECT: because a string is posted, WebMessageAsJson is a JSON string literal. root.GetProperty throws InvalidOperationException, which the catch{} swallows, so the bridge never fires. Drops probably arrive through Chromium's native drag-out as Text=URL.

B-03 Drop zone drag-over (ImageDropZone xaml:514-568; cs:671-690)
- Layout: a Border (AllowDrop, 2 px transparent border, radius 4) around a fixed 160x160 grid. The grid holds a placeholder (#FAFAFA/#E5E5E5), DropHint "Drag an image here" (#BBB 11pt italic) and ImageGallery.
- DragOver accepts when something is selected, a project exists, and the data has ImageUrl, Text or FileDrop. Any text counts.
- Accept style: border rgb(39,174,96), background ARGB(20,39,174,96). DragLeave resets.
- The zone is visible only for pins and normal areas; the panel is collapsed for path nodes and TL areas (cs:1217-1237).

B-04 Drop of a URL or data: URI (cs:692-741)
- No selection or no project logs "Select an item before dropping an image.".
- Source is ImageUrl, falling back to Text. It must start with http://, https:// or data: (case-sensitive), and then goes to DownloadAndSaveImageAsync. Otherwise the FIRST FileDrop file is used. Otherwise the log reads "Could not read an image URL from the drop.".
- data: URIs: the text after the first comma is always treated as base64.
- http: a new HttpClient per call with these headers:
  - User-Agent "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/124.0.0.0 Safari/537.36"
  - Referer https://duckduckgo.com/ (anti-hotlinking)
  - 30 s timeout
- Decoding: WPF BitmapDecoder with OnLoad, Frames[0] only, so animated GIFs give their first frame. WebP and HEIC work only if a WIC codec is installed.
- Result is saved via SaveSingleSquareImage. Logs "Downloading image…", then "Image saved." or "Drop error: msg", then LoadImages.
- RACE: the target is _selectedLocation at save time, so changing the selection during the download overwrites the new selection's image.

B-05 Drop of a local file (cs:743-755)
- BitmapImage(UriSource, OnLoad), frozen, then SaveSingleSquareImage.
- Logs "Image saved from file drop." or "File drop error:". There is no extension check.

B-06 Paste image (green P button, 22x22 #27ae60, tooltip "Paste image from clipboard", xaml:444-460; cs:644-658)
- Guards in order:
  1. No selection or project: "Load a list and select an item first."
  2. Path node: "Path nodes don't store their own images." (unreachable, the panel is hidden)
  3. No image in the clipboard: "No image in clipboard."
- Otherwise it saves Clipboard.GetImage() via SaveSingleSquareImage and logs "Image pasted.". Errors log "Paste error:".
- No Ctrl+V shortcut. Clipboard file lists and URL text are ignored. Works for normal areas (saved under the A# id).

B-07 SaveSingleSquareImage (cs:795-804) — the single writer for drop and paste
- Steps: CropToSquare, then PurgeImagesFor(selected ID), then write a PNG to BuildImagePath() (FileMode.Create, default PngBitmapEncoder).
- CropToSquare (cs:779-790): square input is returned as-is. Otherwise side = min(w,h), x = (w-side)/2, y = (h-side)/2, at source pixels, with NO resample and NO size cap. Intent: DPI metadata and detail carry through. Existing files are 0.26-4 MB.
- PurgeImagesFor (cs:763-774) deletes all {safeId}_*.png and ignores errors. Intent: a node never holds more than one image.
- BuildImagePath (cs:757-761): {folder}\{safeId}_{Now:yyyyMMddHHmmss}.png, local time.

B-08 Lookup rule ("first image wins")
- Every reader uses GetFiles(folder,"{safeId}_*.png").OrderBy(f).FirstOrDefault(): LoadTopThumbnail cs:455, LoadSquareCrop cs:480, LoadImages cs:1252, GetFirstImageFile cs:2664.
- Timestamps have fixed width, so the OLDEST file wins.
- Intent (cs:1247-1250): strays are ignored and swept away on the next save. 39 IDs in the real data have more than one file.
- safeId = the ID minus Path.GetInvalidFileNameChars, then Trim().

B-09 Delete Image (xaml:552-558; cs:3544)
- Right-click the tile, choose "Delete Image" (red). The displayed file is deleted with NO confirmation, then LoadImages runs. Errors are swallowed.
- If an older legacy stray exists, it appears next.

B-10 Fetch Image (#2980b9, 10pt, tooltip "Fetch a placeholder image for the selected pin", xaml:484-502; cs:865-876)
- Guards in order:
  1. _fetchingImages: "Image fetch already in progress."
  2. No selection or project: "Load a list and select a pin first."
  3. Area: "Select a normal pin to fetch an image (areas don't own images)."
  4. Path node: "Path nodes don't store their own images."
- CaptureLookImageAsync (cs:930-1043):
  1. Term is the saved pin.Search, falling back to Title. If both are empty it logs "Fetch skipped for 'T': no search term.", runs MarkLookedAt and returns.
  2. Same DDG URL as B-01.
  3. A new WebView2{MinHeight=200} REPLACES ImageDropZone.Child. The XAML keeps the Border stretched to the full sidebar width for this.
  4. EnsureCoreWebView2Async, Navigate, then a fixed Task.Delay(2000) — it does not wait for NavigationCompleted.
  5. CapturePreviewAsync(Png) and a proportional crop against a reference 544x740 layout (RefX -6, RefY 170, RefSide 401):
     - x = round(-6/544·W), clamped to 0
     - y = round(170/740·H)
     - side = round(min(401/544·W, 401/740·H)), clamped
     - The comment says (4,180) but the constants are what count. Intent: "the first image result (red square in the reference layout)". cs:928 still calls it a dev placeholder.
  6. Writes {safeId}_{ts}.png with NO purge, logs "Placeholder image saved: f", runs MarkLookedAt.
  7. On failure logs "Fetch failed for 'T':" and still runs MarkLookedAt.
  8. finally restores the Child, disposes the WebView2, and calls LoadImages if the same pin is still selected.
- DEFECT: a re-fetch is hidden behind the older file.
- DEFECT: blank or partial captures are saved as real images and never retried.

B-11 Fetch All Missing (#8e44ad, tooltip "Fetch an image for every normal pin that has none yet", xaml:464-482; cs:881-923)
- Guards: already fetching; no project gives "Load a list first."; an area or path node selected gives "Select a normal pin to enable fetching all missing images.". It runs when nothing is selected.
- Candidates are pins with a non-empty ID and no image. If none: "All pins already have an image.".
- For each, in spreadsheet order: re-check it has no image, force-select it (LoadSelectedToUI, SyncPinListSelection, highlightMarker — no recentre), then await capture.
- Logs "Fetching images for n pin(s) without one…" and "Fetch complete. Added images for n pin(s)." (n counts attempts). About 2 s or more per pin, with no cancel.
- DEFECT: it switches the selection WITHOUT auto-save, so pending edits are lost. lookedat.txt is not consulted.

B-12 lookedat.txt (cs:806-852)
- Location: {projectFolder}\lookedat.txt. MarkLookedAt re-reads the file and appends ID+CRLF only if the ID is new.
- Original intent: auto-capture on first click, done only once. That was removed (cs:186-189, 855-861).
- IsLookedAt is NEVER called. The file is written (on success, failure and skip) but drives nothing. It exists in 14 folders; do not delete it.

B-13 Image panel for a pin or normal area (LoadImages cs:1210-1288)
- Runs on every selection and after every write. Path node goes to B-15; TL area goes to B-17.
- Otherwise it shows NormalImagePanel and binds ImageGallery to 0 or 1 BitmapImage (OnLoad, frozen). DropHint shows only when there is no image.
- Tile: 160x160 UniformToFill, white, #DDD border (xaml:545-563).
- It then refreshes the selected pin's Thumbnail and REBINDS the whole PinList.ItemsSource, because there is no INPC.
- The else-if-path-node branch (cs:1281) is unreachable.

B-14 List thumbnails (LoadTopThumbnail cs:448-467)
- DecodePixelWidth 64, OnLoad, frozen. Called for every pin on each RefreshPinList (cs:355) and every node in RefreshPathNodeList (cs:407) — one GetFiles call each.
- Row box: 34x34 rounded, #F2F2F2/#E2E2E2, UniformToFill (xaml:139-150, 205-216).

B-15 Path-node "AREA IMAGES" grid (cs:1296-1326; xaml:576-632)
- A route node shows the note "Route node — shapes the path only. Not exported and holds no images.".
- Otherwise area = FindAreaContaining: the FIRST area in list order, TL INCLUDED. The grid gets LoadSquareCrop of every pin inside it that has an image.
- Hints (only when there are 0 crops): "This path node is not inside an area." or "No images in this area's nodes yet.".
- Grid: UniformGrid with 2 columns; square cells (Height = ActualWidth); margin 0,0,6,6; radius 4; #F2F2F2/#EEE; UniformToFill; ScrollViewer MaxHeight 240. Read-only.
- PREVIEW ≠ EXPORT: export uses FindContainingNonTLArea (cs:2686) and the top 5 by Description length (cs:2633-2638).

B-16 Route-node image note — covered in B-15 (cs:1302-1307).

B-17 TL-area collected grid (cs:1332-1351)
- The same grid, holding the first image of every pin inside the area, uncapped and in spreadsheet order.
- Hint: "No pins with images inside this TL area yet.".
- It matches the export's TL appendix (GetFirstImagesForArea cs:2696).

B-18 LoadSquareCrop(loc, 256) (cs:473-506)
- Full decode, then CroppedBitmap of the largest centred square, then TransformedBitmap scaled down if the side exceeds 256. Never upscales.

### Coordinates and utilities

B-19 Paste coordinates (grey #7f8c8d P button, xaml:369-374; cs:641)
- The clipboard text is trimmed and must contain a comma. It goes into EditCoordinates verbatim, and then PersistSelectedFromUI runs immediately, a FULL save of all fields.
- Parsing (cs:1431-1432): Split(','), at least 2 parts, double.TryParse in the CURRENT culture. Each value applies only if it parses; extra parts are ignored.
- Accepted: "51.5007, -0.1246", "51.5,-0.1", and the app's own Get GPS format "{0:0.0000000}, {1:0.0000000}".
- Silently ignored (the textbox keeps the text and the snapshot is re-baselined): DMS, "(51.5, -0.1)", and text without a comma.
- Pin: moves it (xlsx). Area: moves the BR anchor, translating the whole quad. Node: moves it.

B-20 Paste sight coordinates (red #c0392b P, xaml:421-428; cs:642)
- Same rules as B-19. Sight text without a comma CLEARS the sight to (0,0) (cs:1433-1435); a paste cannot, since it needs a comma.
- showSight draws a 50 m circle, #f1c40f, fill 0.5, weight 2, in non-interactive sightsPane z350. Nothing is drawn when a value is 0 or NaN (map:268-272). The field is blank when both values are 0 (cs:1124).

B-21 Get GPS (every menu) (cs:324-331)
- Copies "lat, lng" with 7 decimals, InvariantCulture. It is the partner of B-19/B-20.

B-22 Debug toggle (xaml:689-721; cs:662-667)
- Label "▲ DEBUG" when hidden, "▼ DEBUG" when shown. The panel is 100 px, #1e1e1e, collapsed by default.
- Log: Consolas 10, #A6E22E. Log() appends "[HH:mm:ss] msg" via Dispatcher.Invoke and grows unbounded (cs:100).
- ALL status messages in this slice go only to this log.

### Area geometry

B-23 Area model and point-in-area
- Lat/Lng is the BOTTOM-RIGHT anchor. Corners{tl,tr,bl:{dLat,dLng}} are in degrees relative to BR. Any quadrilateral is allowed.
- Fallback when Corners is null: a SizeMeters square extending N and W.
  - dLat = s/111320; dLng = s/(111320·cos lat), with the cos clamped to 1e-6.
  - C# uses s = 200 when s ≤ 0 (cs:1382-1397); JS uses Score×100 for a legacy s ≤ 0 or NaN (map:368-374).
- Winding tl, tr, br, bl. Even-odd ray casting with x=lng, y=lat, raw degrees (cs:1365-1411).
- FindAreaContaining returns the first match in list order, TL included (cs:1355-1360).
- IsPointInArea (cs:2718-2762) duplicates it (cos clamp 1e-9, zero-division guard).

### Pins

B-24 New Item here (map:276/411; cs:1467-1474)
- Right-click empty map or an area → NEW_ITEM{lat,lng}. Silently ignored with no xlsx. Auto-saves first.
- New pin: ID = max numeric ID + 1 (non-numeric IDs ignored), Title "New Item", Score "0", Year = current year; other strings null, sight (0,0).
- Appended and selected, then LoadSelectedToUI, WriteExcelToDisk (full rewrite) and RefreshMarkersOnMap (markers, areas, paths and list).
- The new pin gets NO map ring. Score 0 renders brown (clamped to 1).

B-25 Colour-mode toggle (24x24 S/Y button, xaml:347-356; cs:112-120)
- Flips _isColorByScore (default Score, not persisted). "S" on #d35400, or "Y" on black.
- Then RefreshMarkersOnMap and log "Mode: Score/Year". addMarkers rebuilds the markers, so the selected ring is LOST.
- Affects pins only: areas always use the Score colour, TL areas stay orange, paths are unaffected.

B-26 Score ramp (map:249-257, areaColor 291-300)
- Empty Score gives #808080. s = clamp(parseFloat, 1, 10), r = (s-1)/9.
- Colour rgb(112+143r, 94+121r, 82-82r): brown (112,94,82) to gold (255,215,0).
- A non-numeric pin Score gives rgb(NaN…), which renders black. areaColor maps NaN to 1.

B-27 Year ramp (map:258-265; cs:341-345)
- C# min/max come from strict int.TryParse, 0/0 if none. JS parseInt is lenient. NaN gives #808080.
- ratio = (y-min)/(max-min), 1 if the range is 0. v = round(255·ratio), grey rgb(v,v,v): oldest black, newest white.

B-28 Pin list (xaml:109-168; cs:353-363, 517-544)
- Bound directly to _allLocations in spreadsheet row order, new items appended. NO sort, filter or search.
- Row: ID (#999 9pt bold), Title (11pt ellipsis), thumbnail.
- Clicking a row auto-saves, runs LoadSelectedToUI, then selectMarker, which pans to zoom ≥ 6 and highlights.
- Marker: circleMarker r10, #333 border w1.5, fill opacity 1. Selected: w4 #000, bringToFront (map:171-189, 894).

### Areas

B-29 Create Area (map:277/412; cs:1486-1524)
- Needs a project folder, else "Open or create a project before adding an area.". Auto-saves first.
- New area: ID "A"+(max of TrimStart('A','a')+1), "New Area", Score "1", current Year, SizeMeters 200, IsTL false, Corners null. The click point is BR, and a 200 m square extends N and W.
- SaveAreas, RefreshAreasOnMap, select, clear the pin list, highlightArea (shows the corner pins). Log "Area created at x, y" (5 decimals).

B-30 Create TL Area — "New TL Area", IsTL true (map:278/413)
- TL semantics (cs:1483-1485, 4002-4009): drawn orange rgb(243,156,18) at 50% whatever the Score (map:378). Owns no images; the sidebar shows the collected grid.
- On export, each TL area with at least one image gets an appendix page: centred title plus a grid of the first image of each pin inside (cs:2549-2558).
- Pins inside ANY TL area are removed from the per-node and orphan appendix flow (cs:2449-2461). A path node never adopts a TL area as its own (cs:2684-2690).
- What "TL" abbreviates is never stated.

B-31 Area select (map:397-401, 202-239; cs:192-209)
- Left-click the FILL (never the pins). JS highlightArea runs, then SELECT_AREA{whole area}. C# auto-saves, selects, clears the pin list.
- Unselected: w2 in the base colour, opacity 0.5, fill 0.5. Selected: w4 #000, opacity 1, bringToFront, corner pins shown and draggable.
- Panes: areasPane z340 < path lines 345 < sight 350 < markers 400.

B-32 Corner drag (map:345-354, 425-482; cs:298-316, 1543-1578)
- Pins exist only while the area is selected. Icon: 12x12 square with a 2 px border, icon 16x16 anchored at (8,8). The BR anchor is black with a white border; the others are white with a #333 border. Mousedown stops propagation; right-click offers only Get GPS.
- The polygon redraws live during a drag.
- dragend posts AREA_MOVED{id, lat, lng (BR at release), corners{tl,tr,bl}}, relative to BR. All four corners are re-sent.
- UpdateAreaCorner sets Lat/Lng = BR, replaces Corners, then SaveAreas (no redraw). If the area is selected it mirrors EditCoordinates and RE-BASELINES the snapshot, which loses other unsaved edits. Log "Area id bottom-right moved to x, y" (7 decimals).
- ReadOffset defaults missing values to 0.

B-33 Area context menu (map:402-419)
- Items: New Item here / Create Area / Create TL Area / New Path / Open in Google Maps (BR anchor; maps/search/?api=1&query=lat,lng, cs:210-215) / Delete Area / Get GPS.
- Intent: stopPropagation swallowed the map menu, so the create options are duplicated here. Right-click does not select the area.

B-34 Delete Area
- The context menu path sends DELETE_AREA with NO confirmation.
- The Delete key or button uses DeleteSelected with "Delete this area?" (Confirm, YesNo).
- DeleteArea (cs:1526-1540): remove, SaveAreas, RefreshAreasOnMap. If it was selected, clear the selection and run ClearUI. Log "Area deleted.". A# images are not purged.

B-35 Area field edit (cs:1437-1445)
- PersistSelectedFromUI runs SaveAreas, RefreshAreasOnMap, showSight, highlightArea.
- Score recolours the area; the "resizes the circle" comment is stale.
- COORDINATES moves BR, translating the whole area. Normal areas can hold one image (drop or paste; Fetch refuses), used nowhere else. The data has no A* images.

### Paths

B-36 New Path (map:279/414; cs:1695-1716)
- Needs a project folder, else "Open or create a project before adding a path.".
- Creates P{n} "New Path" with PN{k} "Path Start" at the click and PN{k+1} "Path Point" 100 m away on a uniform random bearing. OffsetCoordinate is equirectangular (111320 m/deg, cos clamp 1e-6, cs:1657-1667). Score "0", current Year.
- Intent: two nodes give a clickable line. SavePaths then RefreshPathsOnMap.
- It does NOT select the new path and does NOT auto-save. Log "Path id created with 2 nodes.".

B-37 Path rendering (map:484-889)
- Each segment has a black outline (w12, non-interactive) plus a coloured line (w6, opacity 0.9) in pathLinesPane z345.
- Segment colour runs green → yellow → red, t = i/(n-1); a single segment is yellow. Selected path: outline w15, line w9, opacity 1.
- Paint order is forced by bringToFront to outline0, line0, outline1, line1…, with the selected path last (per-pane z-index was unreliable in WebView2).
- Pins (pathPinsPane z400) are ALWAYS visible and ALWAYS draggable.
  - Size: base 14 (end pins 16) × (1+√ratio), where ratio = (len Desc + len Info) / the path maximum.
  - Fill: white → #d35400. Border #555 2 px, or #000 3 px when selected.
  - Route node: 9 px black dot, border 2 px white when selected, else 1 px black.

B-38 Select path — left-click a segment
- JS highlightPath(pathId, null), then SELECT_PATH{pathId, nodeId:''}. C# auto-saves and SelectPathNode picks node 0 (cs:260-270, 1780-1797).
- The map shows NO node ring.

B-39 Select node
- (a) Mousedown on any pin: the line is emphasised without an icon rebuild (a rebuild would kill the drag), then SELECT_PATH{pathId,nodeId}. A plain click restyles to show the ring (map:796-835).
- (b) Clicking a PATH list row (cs:420-444): auto-save, LoadSelectedToUI, highlightPath with no recentre.
- Re-selecting the same node is a no-op. A right-button mousedown also selects (Leaflet fires mousedown for any button).

B-40 Drag node (map:840-856; cs:271-297, 1800-1819)
- A press-drag works even on an unselected path. Intent: disabling dragging used to break this.
- The line redraws live. dragend restyles, then posts PATH_NODE_MOVED{pathId,nodeId,lat,lng}.
- C#: if it is not the current node, auto-save the previous item and SelectPathNode. UpdatePathNode then sets the coordinates and runs SavePaths (no redraw), mirrors EditCoordinates and RE-BASELINES the snapshot (the same edit-loss defect as B-32).
- Log "Path p node n moved to x, y" (7 decimals).

B-41 Extend Path (map:860-868; cs:1722-1757)
- Right-click an END pin while its path is selected, then EXTEND_PATH{pathId,nodeId}.
- C# re-checks: "Only the start or end of a path can be extended.". Auto-saves.
- The new "Path Point" is 100 m on a random bearing from that end: appended if the anchor is last, else inserted at 0.
- Then SavePaths, RefreshPathsOnMap, select the new node, highlightPath. Intent: highlightPath rather than selectPath so the map does NOT recentre and interrupt the flow.

B-42 Insert Pin (map:731; cs:1877-1919)
- Right-click a segment, then INSERT_PATH_NODE{pathId,lat,lng}. Needs at least 2 nodes. Auto-saves.
- The segment chosen is the minimum DistanceToSegment (cs:1924-1938): lng scaled by cos(click lat), t clamped 0..1, Euclidean in degrees, ties to the lower index. JS knows the clicked segment but does not send it.
- The new "Path Point" goes at the click point, at bestSeg+1, and is selected and highlighted.
- Log "Path p node inserted at segment i; new node id.".

B-43 Add Route Node (map:735)
- INSERT_ROUTE_NODE: same as B-42 but "Route Node", IsRouteNode=true.
- Draggable and selectable. EXCLUDED from export (cs:2380). No images. Fields remain editable.

B-44 Delete node
- The context "Delete Pin" (selected path only) sends DELETE_PATH_NODE with NO confirmation (map:869).
- The Delete key or button asks "Delete this path point?" or "Delete this route node?".
- DeletePathNode (cs:1826-1866):
  - If the path has 2 or fewer nodes, the WHOLE PATH is deleted (a line needs 2).
  - Otherwise remove the node, SavePaths, RefreshPathsOnMap.
  - If it was selected, select the neighbour at min(idx, count-1) and highlight it. Otherwise call highlightPath(pathId, null), which moves the map highlight even when a different item is selected.
- Images are not purged.

B-45 Delete Path (cs:1759-1775)
- The segment menu "Delete Path" sends DELETE_PATH with NO confirmation.
- Remove, SavePaths, RefreshPathsOnMap. If one of its nodes was selected, clear the selection and run ClearUI. Log "Path deleted.".

B-46 Copy Pin (#8e44ad, 35 px button, visible only in path mode, xaml:641-651; cs:1952-1984)
- Requires a selected node, else "Select a path pin first, then Copy Pin.". Auto-saves first.
- Snapshots Title, Year, Lat, Lng, Desc, Info, Search, Score, Sight, SightLat, SightLon. The ID is not copied (a fresh one is intended). IsRouteNode is NOT copied — a bug.
- Records the source ID, then setPastePinAvailable(true). Log "Copied path pin id ("title"). Right-click a path segment to Paste Pin.".
- Intent: this is the RE-ORDER workflow — copy, paste in the new place, delete the original. The clipboard persists for the session, across project switches.

B-47 Paste Pin (map:740-742; cs:1990-2046)
- Shown only when pastePinAvailable. Sends PASTE_PATH_NODE{pathId,lat,lng}.
- Nothing copied gives "No pin has been copied. Select a path pin and press Copy Pin first.".
- Needs at least 2 nodes. Auto-saves. Segment choice as in B-42.
- New node: fresh PN ID, the copied fields, and the CLICK point (the copied lat/lng are unused). Then CopyNodeImages, SavePaths, RefreshPathsOnMap, select, highlight.
- Repeatable, into any path. RefreshPathsOnMap re-sends setPastePinAvailable(true) after every addPaths (cs:1648-1651).

B-48 CopyNodeImages (cs:2051-2073)
- Copies each {src}_*.png, in sorted order, to {dst}_{ts}_{i:000}.png with overwrite:false. Log "Copied n image(s) from a to b.".
- Legacy: there are no PN* or _000 files in the data.

B-49 ID schemes
- Pin: numeric max+1 (cs:1471; CSV clipboard import cs:2131).
- Area: "A"+n (cs:1496-1502).
- Path: "P"+n (cs:1672-1679).
- Node: "PN"+n, max over ALL paths, so unique project-wide (cs:1681-1689).
- Intent: the prefixes avoid image-folder collisions.
- Because every allocator is max+1, deleting the highest ID lets a new item reuse it and INHERIT the orphaned image. Gaps exist in real data (for example, A20 alone).

B-50 Delete key and button (DeleteSelected cs:2185-2220; Window_PreviewKeyDown cs:2228-2244; map:160-167)
- Confirm box, YesNo: "Delete this area?" / "this route node?" / "this path point?" / "this pin?".
- For a pin: remove, ClearUI, WriteExcelToDisk, RefreshMarkersOnMap.
- The key is ignored while a TextBox has focus or the map has focus. The map relays DELETE_SELECTED unless an input is focused.

B-51 Sidebar mode (UpdateSidebarMode cs:371-393; RefreshPathNodeList cs:398-416)
- Path node: header "PATH", PathNodeList (path order, 12pt title plus thumbnail, the selected row scrolled into view), Copy Pin shown.
- Otherwise: header "PINS", PinList, Copy Pin hidden, the path list cleared.

B-52 Auto-save (cs:1131-1177)
- The snapshot is 9 textbox values joined with U+001F: Title, Score, Year, Desc, Info, Search, Coords, SightTitle, SightCoords.
- A switch with a dirty form persists silently and never prompts.
- Paths that do NOT auto-save: AddNewPath, DeleteArea, DeletePath, DeletePathNode, UpdateAreaCorner, and the Fetch All loop.

## 2. Data contracts

- Project folder: AppDomain.BaseDirectory\images\HASH, where HASH is the uppercase hex of the first 4 bytes of SHA256(UTF8(xlsx path string as chosen)) (cs:48, 1049, 2176).
  - The hash is spelling- and case-sensitive.
  - Live location: ...\videoMap\bin\Debug\net8.0-windows\images (46 folders).
  - VMap must use the same hash and read from or import this root.
  - Strays: 35 PNGs in the images root and 1 in the exe folder.
- Image files: {safeId}_{yyyyMMddHHmmss}.png, and copies {safeId}_{ts}_{NNN}.png.
  - Square PNGs at source resolution; the oldest file wins.
  - 668 files, all numeric pin IDs; 591 IDs have images, 39 of them have more than one.
- areas.json:
  - Format: compact System.Text.Json, PascalCase, derived properties first, nulls written, \uXXXX escaping, UTF-8 without BOM, full rewrite (cs:1594-1603). Case-sensitive on read.
  - Example: [{"SizeMeters":200,"IsTL":true,"Corners":null|{"tl":{"dLat":d,"dLng":d},"tr":{…},"bl":{…}},"ID":"A20","Title":"…","Year":"2026","Latitude":d,"Longitude":d,"Description":null,"Info":null,"Search":null,"Score":"1","Sight":null,"SightLat":0,"SightLon":0,"IsRouteNode":false}]
  - Thumbnail is JsonIgnore. One real area has SizeMeters 149.9.
- paths.json: [{"ID":"P1","Title":"New Path","Nodes":[{ID,Title,Year,Latitude,Longitude,Description,Info,Search,Score,Sight,SightLat,SightLon,IsRouteNode}…]}]
  - Node order is path order.
  - 16 files, 208 nodes, 33 route nodes, and every path is titled "New Path" (there is no rename UI).
- lookedat.txt: UTF-8, one ID per line, CRLF, append-only. Present in 14 folders.
- xlsx columns touched here: ID, Title, Year, Latitude, Longitude, Description, Info, Search, Score, Sight, SightLat, SightLon (cs:1101).
- In-memory state: _selectedLocation / _selectedIsArea / _selectedIsPathNode / _selectedPathId; _copiedPathNode and _copiedPathNodeSourceId; _uiSnapshot; _suppressDirtyPrompt (never set); _suppressPinListEvent and _suppressPathNodeListEvent; _rng; _fetchingImages; _isColorByScore; _currentProjectImageFolder and _baseImageFolder; LocationData.Thumbnail (transient).
- JS state: pastePinAvailable, selectedAreaId, selectedPathId, and the markersById / areasById / pathsById wrappers.

## 3. Integration points

- JS→C# (posted as objects): SELECT{pin}, SELECT_AREA{area}, NEW_ITEM/CREATE_AREA/CREATE_TL_AREA/CREATE_PATH{lat,lng}, DELETE_AREA{id}, AREA_MOVED{id,lat,lng,corners{tl,tr,bl:{dLat,dLng}}}, EXTEND_PATH{pathId,nodeId}, DELETE_PATH{pathId}, DELETE_PATH_NODE{pathId,nodeId}, INSERT_PATH_NODE/INSERT_ROUTE_NODE/PASTE_PATH_NODE{pathId,lat,lng}, SELECT_PATH{pathId,nodeId|''}, PATH_NODE_MOVED{pathId,nodeId,lat,lng}, GET_GPS{lat,lng}, DELETE_SELECTED{}, OPEN_GOOGLE{Latitude,Longitude}.
- Every message except SNIP_RESULT is swallowed while an export snip is pending (cs:139-162).
- Popup→C#: DRAG_IMAGE, posted as a string (broken).
- C#→JS (ExecuteScriptAsync, fire-and-forget, string-interpolated):
  - addMarkers(json, 'score'|'year', minYear, maxYear, fit)
  - addAreas(json), addPaths(json)
  - setPastePinAvailable(true)
  - highlightMarker / selectMarker / highlightArea / highlightPath(pathId, nodeId|null)
  - showSight(lat,lng) — the doubles are formatted in the current culture
  - an inline reset script (cs:1188)
- selectArea and selectPath exist in JS but are never called here.
- External: DuckDuckGo images; arbitrary image hosts (Chrome/124 UA, DDG Referer); Google Maps search; CARTO tiles (map:128, not used by this slice's capture).
- All WebView2 instances share the default videoMap.exe.WebView2 user data folder.

## 4. Shortcuts, dialogs and state machines

- Keys: only Delete (with confirmation). No Ctrl+V, Ctrl+S or Esc in this slice.
- Confirmations exist only in DeleteSelected. The context-menu deletes (area, node, path) and Delete Image have none. Auto-save never prompts.
- Context menus (a custom div, hidden on any body click):

| Right-click on | Items |
|---|---|
| Empty map | New Item here / Create Area / Create TL Area / New Path / Get GPS |
| Area fill | Those five + Open in Google Maps + Delete Area (Get GPS last) |
| Corner pin | Get GPS |
| Pin | Open in Google Maps / Get GPS |
| Segment | Insert Pin / Add Route Node / [Paste Pin] / Delete Path / Get GPS |
| Path pin, path selected | [Extend Path, end pins only] / Delete Pin / Get GPS |
| Path pin, path not selected | Get GPS |

- Selection state machine:

| State | Sidebar list | Image panel | Copy Pin | Fetch |
|---|---|---|---|---|
| None | PINS | stale (ClearUI does not reset panels) | — | Fetch All only |
| Pin | PINS | editable single image | — | both |
| Area | PINS, no row | editable single image | — | refused |
| TL area | PINS | read-only collected grid | — | refused |
| Path node | PATH | read-only area grid | shown | refused |
| Route node | PATH | route note | shown | refused |

- Save routing: area → areas.json + addAreas + highlightArea; node → paths.json + addPaths + highlightPath; pin → xlsx (only if loaded) + addMarkers (which also redraws areas, paths and the list) + highlightMarker. showSight always runs (cs:1423-1465).

## 5. Bugs, fragility, dead code — with a rebuild suggestion for each

1. DRAG_IMAGE bridge is dead (string vs object). → Post objects, or rely on native drag-out; test both.
2. Fetch Image does not purge, so the new image is hidden. → One ID-bound SaveImage(targetId) that always purges.
3. Async drop and paste target the selection at completion time. → Capture the target ID at drop time.
4. Fetch All skips auto-save (edit loss). → Auto-save first; add a cancel.
5. The snapshot re-baseline after a node or corner drag loses other unsaved edits. → Patch only the coordinate field.
6. Images are not deleted with their item, and max+1 IDs are reused, so orphans are inherited. → Purge on delete and/or use monotonic counters.
7. Culture-sensitive parse and format (TryParse, $"{lat}", showSight). → InvariantCulture throughout; pass JSON to JS.
8. A bad coordinate paste is silently ignored while the textbox keeps it. → Validate and revert; consider accepting DMS and parentheses.
9. Popup geometry uses a stale 75% layout and mixes device pixels with DIPs. → Compute from the map control's bounds in DIPs.
10. Fetch capture is fragile (fixed 2 s, crop tied to a 544x740 layout the current XAML probably no longer produces, blank captures saved). → A hidden WebView2 that waits for NavigationCompleted, reads the first result's image URL from the DOM, and downloads it through the drop path.
11. Path-node preview ≠ export (TL-inclusive, uncapped). → Share one ImagesForNode().
12. Paste drops IsRouteNode, and the clipboard is not cleared on project switch. → Copy the flag; clear on project load.
13. Nearest-segment recomputation can pick the wrong segment where lines cross. → Send segIndex from JS.
14. Selecting by segment picks node 0 without a map ring. → Make both sides agree.
15. Context-menu deletes skip confirmation. → Ask the user or keep parity; keep the ≤2 → delete-path rule.
16. Path Title cannot be edited, yet it names the export. → Add a path rename.
17. Dead or stale code: IsLookedAt; the LoadImages path-node branch; the paste path-node guard; the always-true Confirm; _suppressDirtyPrompt; stale comments (cs:807, 1439, 984; xaml:243-256; map:879); selectArea/selectPath unused.
18. Duplicate geometry: PointInArea, IsPointInArea and JS cornersFromAnchor use different legacy fallbacks. → One implementation.
19. Performance: GetFiles per pin per refresh, full list rebinds, full-model JSON on every redraw, no INPC. → View-models, an in-memory id→file index, incremental map updates.
20. Glob prefix collision ("1" matches "1_2_…") and safeId merging. → A strict ^{id}_(\d{14})(_\d{3})?\.png$ parse.
21. HttpClient per call, a hard-coded Chrome/124 UA, data: assumed base64, a case-sensitive scheme check. → Fix all four.
22. Clipboard.GetImage alpha and black-image quirk. → Prefer the PNG format, then DIBV5, then files, then URL; add Ctrl+V outside TextBoxes.
23. Data lives in bin\Debug (at risk from clean or rebuild) and is keyed by a path-string hash (moving the file orphans it); no image size cap. → A stable data root plus a one-time importer using the same hash.
24. ClearUI does not reset the image panels, DropHint or the path gallery (cs:2177). → Derive the panel from the selection state.
25. The ring is lost after AddNewItem or a mode toggle; DeletePathNode's highlightPath(null) moves the highlight off the real selection. → Re-apply the selection after every redraw.
26. AddNewPath neither selects nor auto-saves (maybe deliberate). → Keep unless the user says otherwise.
27. All feedback is in the hidden debug log. → A facts-and-errors status line.
28. The hint texts conflict with the user's no-UI-hints preference. → Drop "Drag an image here"; keep terse state facts only if the user agrees.

## 6. Unknowns

- U-1: The real popup-to-drop mechanism (native Chromium drag-out delivering Text=URL is suspected).
- U-2: The actual capture size in the current layout, and whether the crop still hits DDG's first result.
- U-3: What "TL" stands for.
- U-4: Whether area images matter (none exist).
- U-5: The origin of the stray PNGs in the images root and the exe folder.
- U-6: The legacy writer of SizeMeters≠200.
- U-7: Whether selecting a path pin on right-click mousedown is intended.