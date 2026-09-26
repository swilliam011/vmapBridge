> Analyst report D, produced 26/09/2026 by a read-only pass over videoMap. It is reference material behind `..\VMAP-PLAN.md`; the plan wins wherever the two differ.

LEAD: The web layer is three HTML pages that exist only in bin\Debug\net8.0-windows. The csproj has no Content items, despite the comment at CS:102-105, so VMap must bring them into source. Only map.html has a map. searchmap.html now embeds overpass-turbo.eu in an iframe and drives it with DevTools Protocol mouse and keyboard input at hard-coded pixel offsets. generator.html is a static prompt form that uses Google Fonts. map.html is loaded with NavigateToString, so its origin is about:blank: there is no Referer, no relative URLs and no ES modules. It pulls Leaflet 1.9.4 from unpkg, so it is dead offline. Its basemap is CARTO Voyager raster ({s}.basemaps.cartocdn.com/rastertiles/voyager/{z}/{x}/{y}{r}.png, maxNativeZoom 20, map maxZoom 22; {r} gives @2x tiles on HiDPI). CARTO now watermarks keyless raster tiles "API key required" (Sept 2026), and its vector styles are shown with ?key too, so it is out. The map page talks to C# through 20 distinct JS→C# actions. There are about 30 ExecuteScriptAsync call sites plus an injected "MapPuppetScript" that finds the Leaflet map by scanning window, and two CapturePreview sites for the Word export. Captures wait a fixed 1400 ms, re-encode PNG to JPEG q80, and are taken at getMaxZoom()=22, which upscales z20 tiles. The manual right-drag "snip" posts SNIP_RESULT {status,x,y,w,h,dpr,vw,vh} after map.stop() and two requestAnimationFrame calls. Recommendation: keep Leaflet 1.9.4, because the app relies deeply on circleMarkers, divIcon drag handles, the forced SVG paint-order interleave, panes, fitBounds/getMaxZoom/stop and capture-phase snipping. Get keyless crisp vector tiles by adding OpenFreeMap (tiles.openfreemap.org/styles/liberty; z14 data overzoomed) via @maplibre/maplibre-gl-leaflet, which needs MapLibre GL v6 (ESM-only). Put this behind a pluggable basemaps.json with fallbacks: OSM standard (z19; needs an honest Referer and a custom User-Agent), opt-in Esri imagery (keyless but under the Esri Master License Agreement), and an offline PMTiles region. Serve everything from a WebView2 virtual host (https://vmap.app.example/) with vendored JS and CSS. Replace the fixed sleeps with tile-idle events, and use a per-provider capture zoom.



# Report D: web layer (map.html / searchmap.html / generator.html), the WebView2 bridge, and basemap replacement

Sources: BIN = C:\Users\swill\source\repos\videoMap\videoMap\bin\Debug\net8.0-windows\ ; CS = videoMap\MainWindow.xaml.cs ; XAML = videoMap\MainWindow.xaml. Citations are file:LINE.

## 0. Key facts
1. Three HTML pages, none of them in source control. The CS:102-105 comment claims they are "Content / Copy if newer", but videoMap.csproj lists only these packages: ClosedXML 0.105.0, Microsoft.Web.WebView2 1.0.3967.48, System.Drawing.Common 10.0.8. A clean or Release build would lose the HTML.
2. Only map.html has a map. searchmap.html no longer has a map or tiles (it iframes overpass-turbo.eu); the C# comment at CS:3546-3548 saying "CARTO tiles" is stale. So the CARTO failure affects only map.html and every Word-export screenshot taken from it.
3. map.html is loaded with NavigateToString (CS:335-336), so its origin is about:blank (MS docs: 2 MB limit). It loads Leaflet from unpkg (map.html:4-5), so it is dead offline, and tile requests send no Referer.
4. The bridge is large and stringly-typed. The full table is in §4.
5. Recommended default: Leaflet (kept) plus OpenFreeMap vector via @maplibre/maplibre-gl-leaflet, with OSM raster fallback, opt-in Esri imagery and offline PMTiles (§10-11).

## 1. Pages, hosting, dependencies
- map.html (59,211 B, 1,077 lines)
  - Loaded by MainWindow.InitializeMap (CS:122-337): LoadHtmlAsset reads BaseDirectory\map.html (CS:106-110), then MapControl.NavigateToString (CS:336).
  - Origin about:blank.
  - Dependencies: unpkg leaflet@1.9.4 css+js; CARTO tiles.
  - Host: the main window's wv2:WebView2 x:Name=MapControl, Grid.Column=1 (XAML:233-234). Window title "CARTO Map Browser", maximized (XAML:5-6).
- searchmap.html (67,481 B, 1,724 lines)
  - Loaded by SearchWindow.InitAsync (CS:3672-3812). It writes %TEMP%\videoMap_searchmap.html and sets Source to that file:// URI, falling back to NavigateToString (CS:3808-3811). The reason is at CS:3804-3807: about:blank blocks cross-origin framing and fetch.
  - Contains an iframe of https://overpass-turbo.eu/ with referrerpolicy=no-referrer (searchmap.html:438-441). No CDN dependencies.
  - Window: 1920×1290, background #2c3e50 (CS:3659-3670). Opened by the "🔍 Search" button (XAML:97-100, CS:3556-3569).
- generator.html (10,571 B, 306 lines)
  - Loaded by PromptBuilderWindow (CS:3594-3634) via NavigateToString.
  - Uses Google Fonts Cormorant Garamond and Spectral (generator.html:7-9).
  - Window: 900×1200, background #6b6354. Opened by the "Build Prompt" button (XAML:312-314).
- DDG popup
  - SearchImage_Click (CS:546-576) → InitializePopupBrowser (CS:612-639), which sets wv.Source to the DuckDuckGo images URL.
  - DDG auto-capture (CaptureLookImageAsync, CS:930-1024) swaps a temporary WebView2 into ImageDropZone.Child.
- WebView2 environment
  - No CreationProperties anywhere, so the user data folder is videoMap.exe.WebView2 next to the exe.
  - DevTools, accelerator keys (F5/Ctrl+R/F12) and default context menus are all left enabled.
  - There is no NavigationCompleted handler: C# never waits for the page to be ready.

## 2. Feature inventory

### Map page
D-01 Bootstrap
- `L.map('map',{zoomControl:false,maxZoom:22}).setView([20,0],2)`; zoom control top-right (map.html:126-127).
- #map div is absolute, full size, background #eee (map.html:14-21). body onclick=hideMenu (map.html:123).
- The default Leaflet attribution control is on (bottom-right) and appears in the cover screenshot.

D-02 Basemap (broken)
- Tile layer at map.html:128-132: `https://{s}.basemaps.cartocdn.com/rastertiles/voyager/{z}/{x}/{y}{r}.png`, attribution '&copy; CARTO', maxNativeZoom 20, maxZoom 22.
- {s} uses subdomains a/b/c. {r} becomes @2x on HiDPI (L.Browser.retina), so a HiDPI user got crisp 512 px tiles; OSM standard has no @2x and will look softer (a parity issue).
- z21/z22 are 2×/4× upscales of z20.
- The attribution is incomplete: it should be "© OpenStreetMap contributors © CARTO".

D-03 Panes (map.html:133-145)

| Pane | z-index | Contents |
|---|---|---|
| areasPane | 340 | area polygons and corner pins |
| pathLinesPane | 345 | path segments and outlines |
| sightsPane | 350 | sight circle; pointer-events none |
| pathPinsPane | 400 | path pins |
| overlayPane (Leaflet default) | 400 | pin circleMarkers |

- Each vector pane gets its own SVG renderer.
- The comment at 136-144: per-pane z-index "proved unreliable under WebView2", hence the forced paint order in D-14.

D-04 Pin markers (addMarkers, map.html:891-917)
- Each pin is an L.circleMarker: radius 10, color #333, weight 1.5, fillOpacity 1, fillColor = getColor.
- getColor (map.html:249-266), Score mode:
  - Empty or falsy Score gives #808080.
  - Otherwise s = clamp(parseFloat,1,10) and ratio = (s-1)/9. r goes 112→255, g 94→215, b 82→0: brown rgb(112,94,82) up to gold rgb(255,215,0).
  - The string "0" is truthy, so new items (Score "0", CS:1472) draw brown. A non-numeric Score gives rgb(NaN), an invalid colour.
- getColor, Year mode:
  - y = parseInt(Year); NaN gives #808080.
  - ratio = range<=0 ? 1 : (y-min)/range; v = round(ratio*255). Greyscale from black (oldest) to white (newest).
  - min and max come from C# int.TryParse (CS:341-343), but JS parseInt accepts "1850s", so values can fall outside the range.
- Mode string is 'score'/'year' (CS:344). The BtnColorMode button toggles it: "S" on #d35400, or "Y" on black (CS:112-120, XAML:347-349). Default is Score (CS:49).
- Pins have no labels and no tooltips. The looked-at state (lookedat.txt, CS:806-852) is not shown on the map.

D-05 Pin press-to-select (map.html:895-905)
- mousedown and click both run selectThisMarker:
  - highlightMarker (map.html:171-179) resets all pins to weight 1.5/#333, gives this one weight 4/#000, calls bringToFront, and clears any area or path highlight.
  - It then posts SELECT with the full item.
- C# (CS:164-191):
  1. ConfirmDiscardOrSaveChanges silently auto-saves and always returns true (CS:1159-1177).
  2. Sets the selection, runs LoadSelectedToUI and SyncPinListSelection.
  3. Re-sends highlightMarker(newId), because the auto-save's RefreshMarkersOnMap rebuilt every marker and dropped the ring (CS:177-183).

D-06 List selection
- A PinList row runs selectMarker(id) (CS:542). selectMarker does setView(ll, max(zoom,6), animate) and then highlightMarker (map.html:183-189). It recentres; highlightMarker only restyles.
- A PathNodeList row runs highlightPath(pathId,nodeId), with no recentre (CS:442-443).

D-07 Sight circle (showSight, map.html:268-272)
- An L.circle of radius 50 m, colour and fill #f1c40f, fillOpacity 0.5, weight 2, in sightsPane.
- Skipped if !lat || !lng || NaN || (0,0). So a sight on lat 0 or lng 0 counts as absent.
- C# calls it at CS:1125 (every item load), 1443, 1452 and 1459 by interpolating doubles in the CURRENT CULTURE. That breaks in comma-decimal locales.

D-08 Empty-map right-click menu (map.html:274-282)

| Item | Message |
|---|---|
| New Item here | NEW_ITEM {lat,lng} |
| Create Area | CREATE_AREA |
| Create TL Area | CREATE_TL_AREA |
| New Path | CREATE_PATH |
| Get GPS | GET_GPS |

D-09 Menu widget (showMenu, map.html:284-287)
- Built with innerHTML labels, positioned at pageX/pageY with no viewport clamping.
- Style (map.html:23-45): white, border #ccc, radius 4, min-width 150; items 8px 15px, 13px, #333; hover #3498db with white text; z-index 10000.
- Hidden by any body click and after every item. Not hidden by Esc, pan or zoom.

D-10 Areas (addAreas, map.html:356-472) — full teardown and rebuild
- Size: SizeMeters. If NaN or ≤0 (legacy), use (Score>0 ? Score : 1) × 100 (map.html:368-374).
- Colour: IsTL ? rgb(243,156,18) orange : areaColor(Score). areaColor uses the same brown→gold ramp, with NaN treated as 1 (map.html:291-300).
- Corners: cornersFromAnchor (map.html:307-327).
  - Latitude/Longitude is the BOTTOM-RIGHT anchor.
  - tl/tr/bl = anchor + {dLat,dLng} offsets.
  - Without offsets, seed a square extending NORTH and WEST: dLat = size/111320, dLng = size/(111320·cos lat), cos clamped to at least 1e-6.
- Polygon: vertices [tl,tr,br,bl], fill and stroke = colour, 0.5/0.5, weight 2, areasPane (map.html:383-390).
- Wrapper object: {id,size,polygon,markers[tl,tr,bl,br],baseColor}.
- Keeps the selection if the id still exists (map.html:470-471).

D-11 Area select
- Clicking the FILL runs highlightArea and posts SELECT_AREA with the full area (map.html:397-401).
- highlightArea (map.html:229-239): weight 4, #000, opacity 1, fill 0.5, bringToFront, corner pins activated.
- clearAreaHighlight (map.html:202-209) removes the pins from the map.
- selectArea (map.html:242-247) is never called from C# (dead).
- C#: CS:192-209.

D-12 Area right-click menu (map.html:402-419)
- Items: New Item here, Create Area, Create TL Area, New Path, Open in Google Maps (OPEN_GOOGLE with the full area), Delete Area (DELETE_AREA {id}, NO confirmation, CS:1526), Get GPS.
- The creation items are repeated because the polygon stops the map's own contextmenu (comment at map.html:404-409).

D-13 Area corner pins (map.html:421-464)
- Four L.markers [tl,tr,bl,br], draggable, areasPane, zIndexOffset 1000.
- Icon (makeCornerIcon, map.html:345-354): 12 px square in a 16 px icon, anchor (8,8). The br anchor is black with a white border; the others are white with a #333 border.
- Shown only while the area is selected (setAreaPinsActive, map.html:214-224). mousedown stops propagation. Right-click offers only Get GPS.
- drag: redrawAreaPolygon (map.html:476-482); any quadrilateral is possible.
- dragend posts AREA_MOVED {id, lat, lng (the br pin), corners:{tl,tr,bl:{dLat,dLng}}} (offsetsFromPins, map.html:332-342).
- C# (CS:298-316 → UpdateAreaCorner CS:1559-1578) saves areas.json without redrawing. If the area is selected it updates EditCoordinates and re-baselines the dirty snapshot.
- Quirk: the JS closure `area` is stale after a drag, so OPEN_GOOGLE posts the old anchor.

D-14 Paths (addPaths, map.html:677-889)
- One polyline PER SEGMENT in pathLinesPane:
  - outline #000, weight 12, opacity 1, interactive:false
  - line weight 6, opacity 0.9, colour segmentColor(i,n)
- segmentColor: t = n≤1 ? 0.5 : i/(n-1). spectrumColor: for t<0.5, r=510t and g=255; else r=255 and g=510(1-t); b=0; hex output (map.html:551-567).
- Selected (highlightPath, map.html:626-640): outline 15, line 9 at opacity 1. clearPathHighlight is at map.html:604-612.
- orderPathLayers (map.html:659-675) calls bringToFront on outline0, line0, outline1, line1… in pathOrder, with the selected path last. Each line keeps its own black border and later paths paint over earlier ones.

D-15 Path pin icons (makePathPinIcon, map.html:501-545)
- Route node: 9 px black circle, border 1px #000 (selected: 2px #fff), icon 15 px, centred.
- Normal node:
  - ratio = sqrt(clamp(ratio)), a concave ease (map.html:522-526).
  - size = round((end ? 16 : 14) × (1+ratio)).
  - Fill goes white → #d35400.
  - Border #555 2px; selected #000 3px. Box-shadow 0 0 3px rgba(0,0,0,.6). Icon size+8.
- Ratio = (len(Description)+len(Info)) / the max in the SAME path (map.html:694-707, 778).

D-16 Path select by line
- Clicking a segment runs highlightPath(id,null) and posts SELECT_PATH {pathId, nodeId:''} (map.html:723-727).
- C# SelectPathNode (CS:1780-1797): an empty nodeId means the FIRST node.

D-17 Path pin press and drag (map.html:796-856)
- Pins are always visible and draggable; setPathPinsActive ignores its active argument (map.html:587-599).
- mousedown: emphasizeSelectionNoRebuild restyles the lines and runs orderPathLayers, but never calls setIcon (that would kill the Leaflet drag). It then posts SELECT_PATH {pathId,nodeId}, without stopPropagation.
- click: if no drag happened, restylePathPins shows the ring.
- dragstart sets dragged=true. drag runs redrawPathLines.
- dragend: restyles, posts PATH_NODE_MOVED {pathId,nodeId,lat,lng}, then resets `dragged` with setTimeout 0.
- C# (CS:271-297): if the node differs, auto-save and SelectPathNode; then UpdatePathNode (CS:1800-1819) saves paths.json, mirrors the coordinates into the form and re-baselines.
- Stale comments at map.html:857-859 and 879.

D-18 Segment right-click menu (map.html:728-746)
- Insert Pin → INSERT_PATH_NODE
- Add Route Node → INSERT_ROUTE_NODE
- Paste Pin → PASTE_PATH_NODE (only if pastePinAvailable)
- Delete Path → DELETE_PATH (NO confirmation)
- Get GPS
- C# inserts at the nearest segment using a cos(lat)-scaled distance (CS:1877-1938).

D-19 Pin right-click menu (map.html:860-873)
- Extend Path → EXTEND_PATH: only on end pins AND only when this path is selected. Adds a node 100 m away on a random bearing (CS:1722-1757).
- Delete Pin → DELETE_PATH_NODE: selected path only, no confirmation; if 2 or fewer nodes remain the whole path is deleted (CS:1833).
- Get GPS: always.

D-20 Paste Pin latch
- pastePinAvailable is set true at CS:1982 and after every addPaths when a copy exists (CS:1650-1651).
- It is never reset to false.

D-21 Delete key
- A document keydown handler (map.html:160-167) skips INPUT, TEXTAREA and contentEditable, then posts DELETE_SELECTED {}.
- C# DeleteSelected (CS:2185-2220) asks Yes/No: "Delete this area?", "…route node?", "…path point?" or "…pin?".
- The WPF Window_PreviewKeyDown (CS:2228-2244) ignores Delete when a TextBox is focused or when MapControl.IsKeyboardFocusWithin, so there is no double prompt.

D-22 Get GPS
- Copies the click point, formatted invariant "{0:0.0000000}, {1:0.0000000}", to the clipboard (CS:324-331).

D-23 Open in Google Maps
- Uses Latitude/Longitude GetRawText and opens https://www.google.com/maps/search/?api=1&query={lat},{lon} (CS:210-215).
- Available on pins and areas only.

D-24 Fit on load
- fitBounds of the pins only, padding [50,50] (map.html:916).
- Only from OpenSpreadsheet (CS:1087) and CSV file import (CS:2110).
- A single pin zooms to maxZoom 22 (it was 18 before).

D-25 Redraw semantics
- RefreshMarkersOnMap → addMarkers + addAreas + addPaths + RefreshPinList (CS:339-349).
- Every pin save rebuilds EVERYTHING (CS:1458).
- addMarkers loses the ring. addAreas and addPaths keep the selected id, but path pins get nodeId null.

### Export capture
D-26 MapPuppetScript (CS:2851-2892), idempotent
- Finds the map by scanning `window` for an object with fitBounds, getContainer and getCenter (works because `var map` is global) and parks it at window.__exportMap.
- Helpers:
  - __exportFitBounds(s,w,n,e,pad) → fitBounds with animate:false
  - __exportFitPoint(lat,lng,z)
  - __exportFitPointMax(lat,lng) → z = getMaxZoom(), or 18 if not finite. That is 22 now, 18 in map.zip.
- C# checks r.Contains("ok") (CS:2895-2908).

D-27 Auto capture
- CapturePreviewAsync(Png) → JPEG q80 (JpegQuality, CS:2268) (CS:2935-2960). The comment "only emits PNG" is wrong: Jpeg exists, without a quality setting.
- Fixed wait MapSettleMs = 1400 "so the CARTO tiles have time to fetch" (CS:2270-2272).
- Auto node capture (CS:3086-3097): FitPointMax, highlightPath, 1400 ms, capture, CropJpegToSquare at scale 0.5 (a centred square half the short side, CS:2994-3023).
- Cover capture (CS:3027-3055): bounds of all pins, path nodes and area corners; pad ±0.0015° when degenerate; fitBounds with pad 60.
- Dead: CaptureAreaSquareJpegAsync (pad 40) and CapturePointSquareJpegAsync (zoom 16), plus __exportFitPoint.

D-28 Manual snip
- Offered via the ExportPath_Click Yes/No/Cancel prompt: "Capture the node map images manually?" (CS:2317-2324). Route nodes are excluded (CS:2380).
- Per node:
  1. FitPointMax, 1400 ms, highlightPath, create the _pendingSnip TCS, then beginSnip(label) with label "Node {i} of {n} — {title|(untitled)}" (CS:3119-3148).
  2. Banner (map.html:55-110): fixed top-centre, z 20000, rgba(30,30,30,.93), max-width 72%. It shows the label (bold 14px, ellipsis), the hint "Pan/zoom as normal, then right-click-drag the capture box.", an Auto button (#666) and a Cancel Export button (#c0392b).
  3. While armed, left-drag pans and the wheel zooms.
     - Document CAPTURE-phase listeners take right-button mousedown/move/up and swallow contextmenu (map.html:969-1010).
     - A right mousedown calls map.stop() to kill wheel-zoom animation and pan inertia; otherwise the box lands on one view and the capture shows another (map.html:973-980).
     - #snip-rect: z 19000, 2px dashed white, 1px rgba(0,0,0,.65) outline, fill rgba(52,152,219,.12).
     - Drags under 8 px in either dimension are ignored (still armed). Esc discards the drag.
  4. snipFinish (map.html:1049-1065): cancelSnip first (no UI in the shot), map.stop, then after TWO requestAnimationFrames posts SNIP_RESULT: {status:'ok',x,y,w,h (CSS px),dpr,vw,vh}, {status:'auto'} or {status:'cancel'}.
  5. C# reaction:
     - cancel → OperationCanceledException, which aborts the export before any .docx is written (CS:2337-2345).
     - auto → null, so this node uses the auto capture.
     - ok → CaptureMapRegionJpegAsync IMMEDIATELY (a delay would let the map move, CS:3162-3169). The crop is scaled by bitmapW/vw and bitmapH/vh (dpr fallback), clamped, and saved as JPEG q80 (CS:3189-3230).
  6. finally: clears _pendingSnip and calls cancelSnip (CS:3174-3181).

D-29 Snip gating
- While _pendingSnip is set, every message except SNIP_RESULT is dropped (CS:132-162).
- JS still changes highlights. Drags move geometry that C# never saves, so screen and data diverge until the next redraw.

D-30 After export
- ReassertCurrentSelectionOnMap runs (CS:2335).
- The viewport is NOT restored, despite the comment at CS:2326-2327.
- The selected item's sight circle stays visible and can leak into captures. The zoom control and attribution appear in the cover image.

### Area Search (searchmap.html)
D-31 Layout
- Colour tokens (searchmap.html:8-18): --bg #2c3e50, --panel #34495e, --panel2 #3d566e, --accent #3498db, --accent2 #27ae60, --danger #e74c3c, --text #ecf0f1, --muted #9fb4c7, --border #46637f.
- Criteria fields:

| Field | Values / default |
|---|---|
| Feature type | amenity (default), building, historic |
| Sub-type | "Any…" plus optgroups from CATEGORIES (searchmap.html:580-994; full OSM value lists, copy verbatim); populateTypes (1011-1040) keeps the previous value if still valid |
| Town / city | placeholder "e.g. Cambridge" |
| Country | default "United Kingdom" |
| Name contains | optional |

- "Paste and Run" is disabled until a town is entered. There is a status line with ok/err colours.
- The 320 px sidebar shows "DISCOVERED ITEMS" with a count; each row is title plus "lat.toFixed(5), lon.toFixed(5) · year" with a red × (1367-1404).
- Footer: "Copy Data (from clipboard JSON)", a collapsible QL preview, and a debug console.
- __initialPlace injection (CS:3794-3802) is dead: SearchWindow() is constructed without an argument at CS:3560.

D-32 Overpass QL (buildQuery, searchmap.html:1067-1104; esc escapes \ and ")
- Lines:
  - `[out:json][timeout:60];`
  - `area["name"="<country>"]["boundary"="administrative"]->.country;` (only if a country is given)
  - `area["name"="<place>"]["boundary"="administrative"]->.searchArea;`
  - `( nwr["key"="sub"]["name"~"x",i](area.searchArea)(area.country); );`
  - `out tags center;`
- Without a sub-type the filter is ["key"]. The rationale for filtering features by country rather than area-in-area is at 1054-1066.

D-33 Paste and Run (searchmap.html:1177-1211)
- Posts COPY {text:query}, then after 250 ms posts MACRO_PASTE_RUN with coordinates from macroCoords = the iframe rect plus the OT offsets (1138-1171):
  - toolbarY 42, runX 32, dataTabRightInset 48
  - editorFracX 0.18, editorY 230
  - dataPaneFracX 0.62, dataPaneY 320
- C# drives this through the DevTools Protocol, Input.dispatchMouseEvent and Input.dispatchKeyEvent with modifiers 2 (CS:3851-3911): click the editor, 120 ms, Ctrl+A (vk 65), 60 ms, Ctrl+V (86), 180 ms, click Run.

D-34 Copy Data
- The page posts MACRO_DATA_COPY. C# (CS:3913-3943) clicks the Data tab, waits 250 ms, clicks the pane, waits 120 ms, Ctrl+A, 60 ms, Ctrl+C (67), 150 ms, then calls window.__onDataCopied.
- processClipboardData (1635-1681):
  1. readClipboardText posts READ_CLIPBOARD and waits up to 4000 ms for window.__deliverClipboard (1461-1501; CS:3740-3760, 3834-3849).
  2. extractElements.
  3. Reset items, ingest with de-dup by type/id, buildCsv.
  4. COPY back.
- Success status: "Converted N feature(s) → CSV on the clipboard. Use “Import CSV” in the main app."

D-35 Overpass element → import row (elementToItem, 1256-1326)

| Field | Rule |
|---|---|
| Coordinates | node lat/lon, else center; skip if missing |
| Title | tags.name → addr:street → "(" + (building‖amenity‖historic‖man_made‖tourism‖leisure‖"feature") + ")" |
| city (helper) | addr:city‖addr:town‖addr:suburb‖addr:village |
| Description | building tag with the first letter capitalised, else "" |
| Info | [addr:place ‖ "housenumber street", city, postcode] joined with ", " |
| Search | city + " " + name without a leading the/a/an |
| Year | first \d{4} of start_date |
| Score | "0" |

- CSV (1411-1453):
  - Header `ID,Title,Year,Latitude,Longitude,Description,Info,Search,Score,Sight,SightLat,SightLon`.
  - ID is always empty; lat and lon use toFixed(7); Sight is "" and SightLat/SightLon are "0".
  - Cells are quoted only if they contain ", comma, CR or LF, with " doubled. Lines are joined with \n.
  - The C# ParseCSVLine (CS:2175) does not handle "" or newlines, so the round-trip is safe only for simple values.

D-36 Input tolerance (extractElements, 1508-1569)
- Accepts {elements[]}, a bare array, or a GeoJSON FeatureCollection (geojsonToElements + centroidOf, 1573-1629).
  - The id comes from properties["@id"] ("node/123"); tags are the properties not starting with "@".
  - Points map to node lat/lon; other geometries use the mean of their coordinates as center.
- Also accepts noisy text by slicing from the first { or [ to the last closer.
- The error messages are listed at 1509-1567.

D-37 Debug console (493-575)
- Timestamps HH:MM:SS.mmm; panel 180 px, Consolas 11.
- Levels and colours: info #cfe3f4, net #67c587, warn #f1c40f, err #e07b7b, data #c8a7e0.
- Buttons: Copy log (via COPY), Clear, Hide/Show.
- C# writes into it with window.hostLog, prefixed "HOST: " (CS:3817-3829).

### Prompt Builder (generator.html)
D-38 Form
- Two paper sheets titled "List Builder / Research parameters" and "Output / Generated command".
- Inputs and defaults: length 10, location Anywhere, radius 2, type Anything, condition Anyhow, descSec 10, descType spiel, infoLen 10, infoType "notable architectural features".
- generate() runs on load and on the Generate button (263-280). It outputs these 11 lines; the first two are literal placeholders, and only the last line is substituted:

```
command:newList <length> <location> <rad km> <type> <cond>
method:research <type>@<location>in<rad km>,rank/<cond>↑
output as csv with header row: ID,Title,Year,Latitude,Longitude,Description,Info,Search,Score,Sight,SightLat,SightLon
data put within "" = Title, Year, Description, Info, Search, Sight
data put without "" = Latitude, Longitude, Score, SightLat, SightLon
Description = ~{descSec} sec {descType}
Info = ~{infoLen} sec {infoType}
Search = precise image search term for the item
Score always = 0
Sight = most photogenic sight within 0.5km
newList {length} "{location}" {radius} "{type}" "{condition}"
```

- Copy posts an OBJECT {action:'COPY',text} and shows a "Copied" toast for 1800 ms (281-303). C# handler: CS:3615-3630.

### Image popups (cross-reference to the image slice)
D-39 DDG search popup
- URL: https://duckduckgo.com/?q="term"&iar=images&iax=images&ia=images (CS:550).
- The popup is sized to 90% of the left 75% of the main window (CS:552-570).
- DragBridgeScript is injected on every DOMContentLoaded (CS:580-616). It watches img elements via a MutationObserver. After a 6 px left-drag it posts JSON.stringify({action:'DRAG_IMAGE',url}). The URL is src, else currentSrc, else data-src; for a data:image/gif placeholder it takes the last srcset entry.
- BUG: C# parses WebMessageAsJson directly (CS:622-624). Because the page posted a string, the parsed root is a JSON string, GetProperty throws, and an empty catch swallows it. The searchmap handler documents exactly this pitfall and fixes it (CS:3680-3711).
- So the DRAG_IMAGE → DoDragDrop("ImageUrl") path is dead. Any drag that works today is native Chromium OLE drag into ImageDropZone as Text or FileDrop (CS:671-710). Unverified.

D-40 DDG auto-capture
- A temporary WebView2 navigates to DDG, waits 2000 ms, then CapturePreview(Png) (CS:954-977).
- Crop is proportional to a reference 544×740 layout: RefX -6, RefY 170, RefSide 401 (CS:983-1008).
- Saved as {safeId}_{yyyyMMddHHmmss}.png and MarkLookedAt is called. The code labels this a "development placeholder".

D-41 WebView2 implicit behaviour
- F5 or Ctrl+R reloads the about:blank page and wipes all layers; C# never re-pushes state.
- F12 opens DevTools.
- Ctrl+wheel over non-map UI changes page zoom and devicePixelRatio (the snip code copes via vw/vh).

## 3. Rendering constants

| Element | Unselected | Selected | Source |
|---|---|---|---|
| Pin | r10, #333 w1.5, fill getColor, fillOpacity 1 | #000 w4, bringToFront | map.html:894, 176-178 |
| Score ramp | s≤1 rgb(112,94,82) → s=10 rgb(255,215,0); empty #808080 | | map.html:249-257 |
| Year ramp | black (min) → white (max); range≤0 white; NaN grey | | map.html:258-265 |
| Sight | circle 50 m #f1c40f, fill 0.5, w2 | | map.html:271 |
| Area | ramp colour or TL rgb(243,156,18); fill 0.5, stroke 0.5, w2 | #000 w4 op1 | map.html:383-390, 235 |
| Area default size | 200 m for new areas (CS:1509), else Score×100 m; square N+W of the BR anchor | | map.html:368-374 |
| Corner pin | 12 px square in a 16 px icon; BR black | shown only when selected | map.html:345-354 |
| Path line | spectrum green→yellow→red, w6 op0.9 | w9 op1 | map.html:753-767, 632-633 |
| Path outline | #000 w12 | w15 | same |
| Path pin | (14, or 16 at the ends) × (1+√ratio) px; white → #d35400; #555 2px border | #000 3px | map.html:528-543 |
| Route node | 9 px black | 2px #fff border | map.html:507-515 |
| Initial view | [20,0] z2 | | map.html:126 |
| Select recentre | max(zoom,6), animated | | map.html:187, 245, 647 |
| fitBounds padding | 50 px | | map.html:916 |

## 4. BRIDGE TABLE

### 4a. JS→C# (map.html → the lambda at CS:125-333)
- All messages are objects {action,data}.
- Everything except SNIP_RESULT is dropped while _pendingSnip is set (CS:139-162).

| # | JS source (map.html) | action | data | C# handler | Effect |
|---|---|---|---|---|---|
| 1 | keydown (160-167) | DELETE_SELECTED | {} | CS:317-323 → DeleteSelected (CS:2185) | confirm, then delete |
| 2 | pin mousedown/click (895-905) | SELECT | full LocationData item | CS:164-191 (uses ID) | auto-save, select, highlightMarker |
| 3 | polygon click (397-401) | SELECT_AREA | full AreaData | CS:192-209 (uses ID) | select area |
| 4 | pin menu (909), area menu (415) | OPEN_GOOGLE | full item or area | CS:210-215 (Latitude/Longitude raw text) | open Google Maps |
| 5 | map menu (276), area menu (411) | NEW_ITEM | {lat,lng} | CS:216-219 → AddNewItem (CS:1467) | ID max+1, "New Item", Score "0", current year |
| 6 | map menu (277), area menu (412) | CREATE_AREA | {lat,lng} | CS:220-223 → AddNewArea (CS:1486) | "A{n}", 200 m, BR at the click |
| 7 | map menu (278), area menu (413) | CREATE_TL_AREA | {lat,lng} | CS:224-227 | TL area |
| 8 | area menu (416) | DELETE_AREA | {id} | CS:228-231 → DeleteArea (CS:1526) | NO confirm |
| 9 | map menu (279), area menu (414) | CREATE_PATH | {lat,lng} | CS:232-235 → AddNewPath (CS:1695) | 2 nodes, second 100 m at a random bearing; not selected |
| 10 | pin menu (867) | EXTEND_PATH | {pathId,nodeId} | CS:236-239 → ExtendPath (CS:1722) | new end node, highlightPath (no recentre) |
| 11 | segment menu (743) | DELETE_PATH | {pathId} | CS:240-243 → DeletePath (CS:1759) | NO confirm |
| 12 | pin menu (869) | DELETE_PATH_NODE | {pathId,nodeId} | CS:244-247 → DeletePathNode (CS:1826) | NO confirm; 2 or fewer nodes deletes the path |
| 13 | segment menu (731) | INSERT_PATH_NODE | {pathId,lat,lng} | CS:248-251 → InsertPathNode (CS:1877) | nearest segment, "Path Point", selected |
| 14 | segment menu (735) | INSERT_ROUTE_NODE | {pathId,lat,lng} | CS:252-255 | "Route Node", IsRouteNode true |
| 15 | segment menu (741) | PASTE_PATH_NODE | {pathId,lat,lng} | CS:256-259 → PastePathNode (CS:1990) | copy with a new ID, images copied |
| 16 | segment click (726), pin mousedown (826) | SELECT_PATH | {pathId, nodeId ('' for a line click)} | CS:260-270 → SelectPathNode (CS:1780) | '' selects the first node |
| 17 | pin dragend (848-852) | PATH_NODE_MOVED | {pathId,nodeId,lat,lng} | CS:271-297 → UpdatePathNode (CS:1800) | auto-save and select if different; persist |
| 18 | corner dragend (454-461) | AREA_MOVED | {id, lat, lng (BR), corners:{tl,tr,bl:{dLat,dLng}}} | CS:298-316 → ReadOffset (CS:1543), UpdateAreaCorner (CS:1559) | persist, no redraw |
| 19 | every Get GPS (280, 417, 441, 744, 871, 910) | GET_GPS | {lat,lng} (the click point) | CS:324-331 | clipboard, 7 decimals, invariant |
| 20 | snipFinish (1049-1065) | SNIP_RESULT | {status ok/auto/cancel, x,y,w,h, dpr, vw, vh} (CSS px) | CS:139-160 | completes the TCS; a missing status counts as cancel |

### 4b. C#→JS (MapControl.ExecuteScriptAsync; fire-and-forget unless marked "awaited")

| C# line | Trigger / context | JS called | Args |
|---|---|---|---|
| CS:184 | after SELECT | highlightMarker(id) | JsonSerializer.Serialize |
| CS:345 | RefreshMarkersOnMap | addMarkers(Serialize(_allLocations), 'score'/'year', minYear, maxYear, fit) | Thumbnail is [JsonIgnore] (CS:3971) |
| CS:442-443 | path list row | highlightPath(pathId,nodeId) | |
| CS:542 | pin list row | selectMarker(id) | recentres |
| CS:915 | fetch-all-missing loop | highlightMarker(id) | |
| CS:1125 | every LoadSelectedToUI | showSight(lat,lon) | CULTURE-formatted doubles |
| CS:1188 | reassert, nothing selected | inline clearAreaHighlight(); clearPathHighlight(); markers.forEach(setStyle w1.5 #333) | |
| CS:1195 / 1200 / 1205 | reassert area / node / pin | highlightArea / highlightPath / selectMarker | selectMarker recentres |
| CS:1443-1444, 1452-1453, 1459-1460 | after save | showSight + the matching highlight | |
| CS:1522 | AddNewArea | highlightArea | |
| CS:1607 | RefreshAreasOnMap | addAreas(Serialize(_areas)) | |
| CS:1647 | RefreshPathsOnMap | addPaths(Serialize(_paths)) | |
| CS:1651, CS:1982 | redraw with a copy / Copy Pin | setPastePinAvailable(true) | |
| CS:1755, 1858, 1917, 2044 | path edits | highlightPath(pathId,nodeId) | |
| CS:1863 | DeletePathNode, other node selected | highlightPath(pathId,null) | |
| CS:2343, CS:3180 | export cancel / snip finally | cancelSnip() | |
| CS:2899 (awaited) | EnsureMapPuppetAsync | MapPuppetScript → "ok"/"nomap" | |
| CS:2917 (awaited) | cover capture | __exportFitBounds(s,w,n,e,pad) | InvariantCulture |
| CS:2928 (awaited) | dead path | __exportFitPoint(lat,lng,z) | |
| CS:3091 / 3129 (awaited) | auto / manual node capture | __exportFitPointMax(lat,lng) | |
| CS:3092 / 3138 (awaited) | auto / manual node capture | highlightPath(pathId,nodeId) | |
| CS:3148 (awaited) | manual snip | beginSnip(Serialize(label)) | |

- JS functions never called from C#: selectArea (map.html:242), selectPath (map.html:643).
- The `areas` array (map.html:147) is written but never read.

### 4c. CapturePreview sites

| C# line | WebView | Use |
|---|---|---|
| CS:2941 | MapControl | full viewport PNG → JPEG q80 |
| CS:3195 | MapControl | PNG → snip crop → JPEG q80 |
| CS:976 | temporary DDG WebView2 | PNG → proportional crop → saved as PNG |

### 4d. Other windows
- SearchWindow, JS→C# (all posted as JSON STRINGS):
  - COPY {text} (searchmap.html:563-565, 1216-1218) → CS:3721-3739. The handler unwraps the string first (CS:3691-3711) and uses the UI-thread clipboard with a SetDataObject fallback.
  - READ_CLIPBOARD (1482-1484) → CS:3740-3760.
  - MACRO_PASTE_RUN {runX,runY,dataTabX,dataTabY,editX,editY,dataPaneX,dataPaneY} (1196-1198) → CS:3761-3772.
  - MACRO_DATA_COPY (the same coordinates) (1705-1707) → CS:3773-3781.
- SearchWindow, C#→JS:
  - window.hostLog(msg) (CS:3821)
  - window.__deliverClipboard(text) (CS:3838)
  - window.__onDataCopied() (CS:3933)
  - AddScriptToExecuteOnDocumentCreatedAsync("window.__initialPlace=…") (CS:3798), which is never triggered
- SearchWindow, CDP: Input.dispatchMouseEvent (mousePressed/mouseReleased, left, clickCount 1) and Input.dispatchKeyEvent (rawKeyDown/keyUp, modifiers 2) (CS:3864-3885).
- PromptBuilder: COPY {action,text} posted as an OBJECT (generator.html:292) → CS:3615-3630.
- DDG popup:
  - page→C#: DRAG_IMAGE as a JSON string; broken parse (CS:601 → 618-636).
  - C#→page: DragBridgeScript on DOMContentLoaded (CS:615-616).

## 5. Data contracts (web-relevant)
- LocationData is serialized with System.Text.Json defaults: PascalCase, and case-sensitive on read.
  - Fields: ID (string), Title, Year (string), Latitude, Longitude (number), Description, Info, Search, Score (STRING), Sight, SightLat, SightLon (number), IsRouteNode (bool).
  - Thumbnail is ignored (CS:3946-3973).
- AreaData = LocationData + SizeMeters (number, default 200) + IsTL (bool) + Corners.
  - Corners is null, or {"tl":{"dLat","dLng"},"tr":{…},"bl":{…}} with lower-case keys from JsonPropertyName (CS:3996-4037).
  - Latitude/Longitude hold the BOTTOM-RIGHT corner; offsets are degrees relative to it.
- PathData = {ID, Title, Nodes[]}; node order is line order (CS:3989-3994).
- ID schemes: areas "A{n}", paths "P{n}", nodes "PN{n}" (CS:1502, 1672-1689); spreadsheet pins are integer strings.
- areas.json and paths.json are compact JsonSerializer.Serialize output written with File.WriteAllText (UTF-8, no BOM) (CS:1600, 1640).
- They live in BaseDirectory\images\<first 4 bytes of SHA-256(xlsx full path), uppercase hex, 8 chars>\ (CS:48, 1049, 2176).
  - VMap must make the images root configurable and point it at the old bin\...\images folder, or the data link is lost.

## 6. State machines
- Selection is split between C# and JS.
  - C#: _selectedLocation plus _selectedIsArea, _selectedIsPathNode, _selectedPathId (CS:33-45).
  - JS: the marker styles plus selectedAreaId and selectedPathId.
  - JS highlights optimistically, then C# re-asserts.
  - ConfirmDiscardOrSaveChanges always auto-saves and returns true, so the cancel branches at every call site are vestigial.
  - The three highlight functions clear each other (map.html:174-175, 232-234, 627-629).
- Dirty snapshot = the 9 textboxes joined with U+001F (CS:1141-1149). It is re-baselined after drag updates (CS:1575, 1816).
- Snip states:
  - idle -beginSnip→ armed -right mousedown→ dragging
  - dragging -mouseup under 8 px→ armed; dragging -Esc→ armed
  - dragging -mouseup ok→ finish ok → idle
  - armed -Auto→ finish auto; armed -Cancel Export→ finish cancel
  - cancelSnip() from any state → idle, with no post
- Paste Pin is a one-way latch.
- Context-menu matrix:

| Target | Items |
|---|---|
| Empty map | New Item here · Create Area · Create TL Area · New Path · Get GPS |
| Area fill | the same four creation items + Open in Google Maps + Delete Area + Get GPS |
| Corner pin | Get GPS |
| Pin | Open in Google Maps · Get GPS |
| Segment | Insert Pin · Add Route Node · [Paste Pin] · Delete Path · Get GPS |
| Path pin (path selected) | Extend Path (ends only) · Delete Pin · Get GPS |
| Path pin (path not selected) | Get GPS |
| During a snip | none |

## 7. Gestures and keys

| Gesture | Result |
|---|---|
| Left press on a pin | select |
| Left press on a path pin | select; drag to move |
| Left click on an area fill | select area |
| Left click on a segment | select path (first node) |
| Drag an area corner (area selected) | reshape |
| Right-click | menus (§6) |
| Left click anywhere | hide menu |
| Delete (map focused) | DELETE_SELECTED → confirm |
| Delete (WPF focused, not in a TextBox) | same |
| During a snip: right-drag / Esc / left-drag and wheel | capture box / discard drag / pan and zoom |

- Leaflet's own keyboard navigation (arrows, +/-) is also active.

## 8. map.zip vs map.html
- map.zip is dated 2026-07-04 and has one entry, map.html (59,013 B).
- The only diff: the old version used `L.map('map',{zoomControl:false})` and `tileLayer(url,{attribution:'&copy; CARTO'})`. So the map maxZoom was the Leaflet default 18, getMaxZoom was 18, and snips were at z18.
- The current version has map maxZoom 22 plus layer maxNativeZoom 20 / maxZoom 22. The user deliberately pushed capture zoom deeper.
- VMap: make the capture zoom configurable per provider.

## 9. Outdated patterns, bugs, fragility, dead code
1. HTML only in bin, not in the csproj. Fix: wwwroot in source, CopyToOutput or embedded.
2. unpkg CDN, no SRI, no offline use. Fix: vendor Leaflet 1.9.4 and the maplibre libraries into wwwroot/lib and serve them from a virtual host.
3. NavigateToString gives about:blank: no Referer, no relative URLs, no ESM. Fix: SetVirtualHostNameToFolderMapping("vmap.app.example", wwwroot, DenyCors) and navigate to https://vmap.app.example/map.html.
4. No ready handshake; F5 wipes the map. Fix: JS posts READY; C# queues calls until then and re-pushes full state on each READY; disable AreBrowserAcceleratorKeysEnabled.
5. Culture-formatted doubles in showSight (CS:1125, 1443, 1452, 1459) and in the EditCoordinates text (CS:1122, 1574, 1815). Fix: one typed bridge that JSON-serializes every argument.
6. showSight treats 0 as absent (map.html:270). Fix: an explicit hasSight flag.
7. Stringly ExecuteScriptAsync with results ignored. Fix: a typed MapBridge (records + System.Text.Json polymorphism) that logs JS errors.
8. DRAG_IMAGE double-encoding bug (CS:601, 622). Fix: always post objects, or always TryGetWebMessageAsString and then parse; one {action,data} envelope everywhere.
9. The puppet scans window for the map. Fix: expose window.vmap = {fitBounds, fitPoint, maxZoom, whenIdle} explicitly.
10. Fixed 1400 ms settle. Fix: Leaflet tileLayer 'load' or MapLibre 'idle', with a timeout, answered by postMessage (ExecuteScriptAsync does not await promises).
11. Capture resolution = window size × DPI. Option: CDP Page.captureScreenshot with clip and scale for hi-res snips. The Jpeg format exists (the CS:2933 comment is wrong).
12. Capture at z22 over native z20 means upscaled tiles. Fix: provider.captureZoom.
13. During a snip, JS still selects and drags while C# drops the messages. Fix: gate JS interactions when snipActive and disable dragging.
14. The sight circle and open menu can leak into captures; the viewport is not restored. Fix: hide both during export; save and restore center/zoom.
15. fitBounds on a single pin zooms to z22. Fix: pass maxZoom 17.
16. The menu is not clamped and not closed on Esc, move or zoom.
17. OPEN_GOOGLE for an area uses a stale closure after a corner drag. Fix: look up by id at click time.
18. An auto-save mid-press can trigger addPaths (via RefreshPathsOnMap, CS:1450-1451) during a path-pin press, when the previous node was dirty, and could kill the drag. Fix: incremental per-layer upserts; never rebuild during a drag.
19. Full teardown and rebuild of every layer on any pin save (CS:1458). Fix: diff-based upserts.
20. Dead code: selectArea, selectPath, the areas[] array, the setPathPinsActive argument, CaptureAreaSquareJpegAsync, CapturePointSquareJpegAsync, __exportFitPoint, __initialPlace, and the cancel branches.
21. Stale comments: map.html:529, 857, 879; CS:3546-3548, 2933, 2326.
22. Menu labels set via innerHTML. Fix: textContent.
23. Area Search depends on overpass-turbo's pixel layout, CDP synthetic input and clipboard round trips. Fix: POST the same QL to https://overpass-api.de/api/interpreter directly and reuse the elementToItem mapping and CSV output verbatim; optionally keep an "open in overpass-turbo" link.
24. Fixed %TEMP% file for searchmap. Fix: virtual host.
25. Google Fonts needed online. Fix: bundle the woff2 files (OFL).
26. Hard-coded 1920×1290 and 900×1200 windows. Fix: size to the work area.
27. ParseCSVLine can't read the "" escapes that csvCell emits. Fix: an RFC-4180 parser.
28. Incomplete attribution. Fix: the full attribution per provider, also stamped into the Word export because snips crop off the control.
29. Window title "CARTO Map Browser". Fix: "VMap".

## 10. Basemap research (verified September 2026)

CARTO
- docs.carto.com/faqs/carto-basemaps says keyless raster requests get a repeated "API key required" watermark, and that only raster is watermarked "today".
- carto.com/basemaps/apikey shows vector style URLs with ?key=YOUR_KEY. Free keys allow 5M requests/month non-commercial and 1M/month commercial. Keys registered before 23 Sep 2026 work until 30 Nov 2026.
- September 2026 issue reports: OceanDataTools/openvdm#121, home-assistant/core#180277, r-spatial/mapview#520, croicu/geo-browser#104.
- Verdict: excluded.

OpenFreeMap (tiles.openfreemap.org/styles/{liberty,bright,positron,dark,fiord,3d})
- No key, no registration, no cookies, "no limits on the number of map views or requests"; commercial use OK.
- Vector (OpenMapTiles schema); data to z14, overzoomed client-side.
- Attribution: "OpenFreeMap © OpenMapTiles Data from OpenStreetMap".
- ToS: as-is, may be discontinued without notice, no automated scraping. Donation-funded, no SLA; fully self-hostable (weekly planet Btrfs/MBTiles).
- Screenshots: excellent sharpness at any DPI and zoom; detail is limited to z14 data, which includes buildings.
- Leaflet usage: `L.maplibreGL({style:'https://tiles.openfreemap.org/styles/liberty'})`.

OSM standard (https://tile.openstreetmap.org/{z}/{x}/{y}.png, only this host)
- No key. Raster 256 px, no @2x, max z19.
- Attribution "© OpenStreetMap contributors", visible; for static or printed images add openstreetmap.org/copyright.
- Policy: a unique identifying User-Agent; a valid Referer from web pages (native apps exempt); honour caching (7 days or more); NO offline use, no prefetch or bulk download.
- Pages without a Referer get "Referer is required" block tiles (wiki Blocked_tiles).
- An OSM forum thread (March 2026) about WebView2 local files: OSM ops say that if you can change the UA, that is how to identify your program.
- Screenshots: good to z19, blurry beyond, softer than CARTO @2x on HiDPI.

Esri (server.arcgisonline.com/ArcGIS/rest/services/{World_Street_Map|World_Imagery|World_Topo_Map}/MapServer/tile/{z}/{y}/{x})
- The legacy endpoints still answer without a key. LODs go to 23 (actual imagery depth varies).
- World_Street_Map is "In mature support; no longer updated".
- The item license says "licensed under the Esri Master License Agreement"; World Imagery is not for offline export. Esri told developers to leave the legacy services by 30 Apr 2022 "to comply with Esri's Terms of Use".
- Attribution, e.g. "Source: Esri, Vantor, Earthstar Geographics, and the GIS User Community" plus "Powered by Esri".
- Verdict: a licensing grey area; opt-in only.

Protomaps / PMTiles
- A self-hosted file needs no key; the hosted API needs a key (free non-commercial, 1M/month or less).
- Vector, planet z0-15, about 120 GB; daily builds at maps.protomaps.com/builds.
- Regional extract: `pmtiles extract <file|https-url> out.pmtiles --bbox=… --maxzoom=…`. ODbL, OSM attribution.
- Fully offline. Use MapLibre plus the pmtiles protocol (protomaps-leaflet is in maintenance mode).
- WebView2 caveat: PMTiles needs HTTP Range, and Range through the virtual host mapping is unverified (WebView2Feedback#2679 reports seeking failures; docs warn media via a virtual host "can be very slow"). Safer: serve it from C# via WebResourceRequested (byte ranges, or MBTiles z/x/y).

VersaTiles (tiles.versatiles.org)
- Keyless vector (Shortbread), "free and self-hostable", "no API keys", offline .versatiles downloads.
- Public limits are not stated. A second keyless vector fallback.

OpenTopoMap (tile.opentopomap.org)
- Keyless raster topo, max z17, CC-BY-SA, low-volume use.
- Too shallow for street-level snips.

Stadia / MapTiler / Thunderforest
- All need keys. Stadia: free non-commercial key, localhost-only dev exemption. MapTiler: free about 100k requests/month. Thunderforest: Hobby 150k tiles/month.
- Excluded.

Screenshot verdict
- Vector (OpenFreeMap or PMTiles) gives the crispest keyless captures.
- OSM raster gives the richest detail at z17-19.
- Esri imagery shows ground truth but is licence-murky.

## 11. Recommendation

Stay on Leaflet 1.9.4; do not rewrite for MapLibre GL JS.
- The app depends on Leaflet for: circleMarkers, divIcon drag handles with dragging.enable/disable, the per-segment SVG bringToFront interleave, panes, fitBounds/getMaxZoom/setView/stop, the L.DomEvent._stopped nested contextmenu semantics, and capture-phase right-drag snipping. Porting all of that is high risk with no user gain.
- Leaflet 2.0 is still alpha (v2.0.0-alpha.1): ESM plus pointer events, and the snip would need pointerdown. Pin 1.9.4.
- Get vector tiles with @maplibre/maplibre-gl-leaflet (needs Leaflet 1.9.4+ and MapLibre GL v6, which is ESM-only; MapLibre is currently 6.11.x). The GL canvas sits in the tile pane; Leaflet keeps all input ("maplibre-gl-js is set as not interactive"); every overlay, drag handle and the snip stay unchanged.
- Limitations: no rotation or pitch, and a small sync lag during zoom animation. Both are irrelevant after the idle wait. CapturePreview captures the composited WebGL.

Pluggable providers
- A basemaps.json entry per provider: {id, name, kind raster|vector|vector-pmtiles, url or style or file, attribution, nativeMaxZoom, maxZoom, captureZoom, optIn}.
- JS setBasemap swaps the single base layer: tileLayer or L.maplibreGL; the map maxZoom comes from the provider.
- Default: OpenFreeMap Liberty (Positron is closest to CARTO Light). Fallback 1: OSM Standard (nativeMaxZoom 19, maxZoom 21). Fallback 2: Esri World Imagery (opt-in, nativeMaxZoom 19). Offline: local PMTiles or MBTiles region.
- Auto-fallback on repeated tileerror or a MapLibre style error. Remember the choice in settings. Add a basemap picker.
- Export: fitPoint uses provider.captureZoom, and the Word document gets a "Map data: <attribution>" line.

Hosting
- Virtual host `vmap.app.example` (RFC 6761 names; avoid .local) → wwwroot with the vendored libraries and fonts. Use it for map, search and generator alike.
- Explicit UserDataFolder under %LOCALAPPDATA%\VMap\WebView2, so the tile HTTP cache survives exe moves.
- Disable the accelerator keys and the default context menu on the map; DevTools behind a debug flag.

OSM identification
- A page served from https://vmap.app.example/ sends the default strict-origin-when-cross-origin Referer honestly.
- Also append " VMap/1.0 (+personal desktop app; contact …)" to CoreWebView2.Settings.UserAgent for the map WebView only.
- Never bulk-cache OSM.

Capture
- whenIdle(): Leaflet 'load' or MapLibre 'idle', 6 s cap, replying by postMessage; keep 1400 ms as the minimum fallback.
- Keep the CapturePreview plus vw/vh snip mapping. Optionally offer CDP Page.captureScreenshot with clip and scale 2 for hi-res.
- Lock interactions and hide the sight circle during a snip.

## 12. Unknowns
- Whether native OLE drag-out from the DDG popup works today (the JS bridge path is provably dead).
- Whether the virtual host honours HTTP Range for PMTiles in the current runtime (needs a spike; the WebResourceRequested fallback is designed).
- OpenFreeMap detail at z19-20 compared with Voyager, and Esri imagery depth over the user's areas (visual spikes).
- The user's display scaling, which determines how much @2x sharpness an OSM swap loses.
- Whether the user accepts Esri legacy endpoints under the Master License Agreement wording.
- Whether the user wants Area Search's overpass-turbo macro flow kept, or a direct Overpass API call.
- Reliance on Leaflet's internal originalEvent._stopped; retest on any Leaflet upgrade.

## 13. Sources
- CARTO: https://docs.carto.com/faqs/carto-basemaps ; https://carto.com/basemaps/apikey/
- CARTO issue reports: https://github.com/OceanDataTools/openvdm/issues/121 ; https://github.com/home-assistant/core/issues/180277 ; https://github.com/r-spatial/mapview/issues/520
- OSM: https://operations.osmfoundation.org/policies/tiles/ ; https://wiki.openstreetmap.org/wiki/Blocked_tiles ; https://community.openstreetmap.org/t/error-403-when-using-local-files-referer-missing-can-i-use-user-agent-and-what-should-it-contain/142447 ; https://www.openstreetmap.org/copyright ; https://wiki.openstreetmap.org/wiki/Zoom_levels
- OpenFreeMap: https://openfreemap.org/ ; /quick_start/ ; /tos/
- MapLibre GL Leaflet: https://github.com/maplibre/maplibre-gl-leaflet
- Releases: https://github.com/maplibre/maplibre-gl-js/releases ; https://github.com/Leaflet/Leaflet/releases ; https://leafletjs.com/2025/05/18/leaflet-2.0.0-alpha.html
- Esri: https://services.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer ; .../World_Street_Map/MapServer ; https://www.arcgis.com/sharing/rest/content/items/10df2279f9684e4a9f6a7f08febac2a9?f=json ; https://www.esri.com/arcgis-blog/products/developers/developers/open-source-developers-time-to-upgrade-to-the-new-arcgis-basemap-layer-service
- Protomaps: https://docs.protomaps.com/basemaps/downloads ; /pmtiles/leaflet ; /pmtiles/cli ; https://protomaps.com/api
- VersaTiles: https://versatiles.org/
- Raster providers: https://wiki.openstreetmap.org/wiki/Raster_tile_providers
- Keyed providers: https://docs.stadiamaps.com/authentication/ ; https://www.maptiler.com/cloud/pricing/ ; https://www.thunderforest.com/pricing/
- WebView2 docs: NavigateToString https://learn.microsoft.com/en-us/dotnet/api/microsoft.web.webview2.core.corewebview2.navigatetostring ; SetVirtualHostNameToFolderMapping https://learn.microsoft.com/en-us/dotnet/api/microsoft.web.webview2.core.corewebview2.setvirtualhostnametofoldermapping ; CapturePreviewAsync https://learn.microsoft.com/en-us/dotnet/api/microsoft.web.webview2.core.corewebview2.capturepreviewasync ; https://github.com/MicrosoftEdge/WebView2Feedback/issues/2679