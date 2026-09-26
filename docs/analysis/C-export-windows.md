> Analyst report C, produced 26/09/2026 by a read-only pass over videoMap. It is reference material behind `..\VMAP-PLAN.md`; the plan wins wherever the two differ. The feature IDs in this file are the analyst's own and do **not** match the A-xx/C-xx IDs in the plan; match by `cs:` line.

# Report C: Word export, map capture, Area Search and Prompt Builder windows

**Slice:** `MainWindow.xaml.cs` ~2245–3944, the manual-snip plumbing at cs:67–90 and 132–162, the snip and puppet code in map.html, searchmap.html, and generator.html.

**Citations:** `cs:` is `MainWindow.xaml.cs`. `map:`, `search:` and `gen:` are `map.html`, `searchmap.html` and `generator.html`. These three pages exist only in `bin\Debug\net8.0-windows\`. `xaml:` is `MainWindow.xaml`.

## 0. Key facts for the rebuild

1. **Auto node captures are 7.36 cm, not 2.65 cm.** `ThirdPageImageEmu = 2650000L` (cs:2283). At 360,000 EMU per cm that is 7.36 cm, although the comment says "≈2.65 cm". The user has been getting 7.36 cm squares.
2. **The export covers the whole project, not just the path.**
   - Every spreadsheet pin gets an appendix page, except pins inside TL areas (cs:2459–2482, 2531–2542).
   - The cover image frames every pin, every path and every area (cs:3027–3055).
3. **Every path is titled "New Path".** The title is set once at creation (cs:1707) and there is no rename UI. All of the user's `paths.json` files contain `"Title":"New Path"`, so every export has a page 2 reading "New Path" and a default filename of `New Path.docx`.
4. **Two places depend on the tile provider.**
   - A fixed 1400 ms settle delay (`MapSettleMs`, cs:2272). Its comment says it is for CARTO tiles.
   - The "maximum zoom" is `map.getMaxZoom()`, which returns 22 because map.html sets `maxZoom: 22` while CARTO tiles only go to native zoom 20 (map:126–131). Captures are z20 tiles upscaled 4x.
5. **Captures are screenshots of the whole WebView2** (`CapturePreviewAsync`, cs:2941, 3195), not canvas exports. Tile CORS therefore doesn't matter. Keep this approach.
6. **The map instance is found by scanning `window`.** The injected script looks for an object with `fitBounds`, `getContainer` and `getCenter` (cs:2851–2892). This works only because map.html declares `var map` at the top level (map:126). If the rebuild uses `let`, `const` or a module, every capture silently returns null.
7. **Area Search results reach the main app only through the clipboard.** The user runs Import CSV and chooses "No" (clipboard), which assigns fresh IDs (cs:2115–2140). The file-import path ("Yes") keeps the CSV's blank IDs, and pins with blank IDs collide on image filenames.
8. **The HTML pages exist only in `bin\Debug\net8.0-windows\`.** The comment at cs:102–105 says they are copied as Content, but the csproj has no such items, so a clean build would lose them. The user's image data also lives under bin (`images\<HASH>\`, cs:48).

## 1. Feature inventory

### Export Path: entry and flow

**C-01 Export Path button** (xaml:668–676; blue `#2980b9`, height 45, bold). Always visible, next to Save and Delete.
- If nothing path-related is selected (`!_selectedIsPathNode || _selectedPathId` empty), it shows "Select a path first." (caption "Export Path", Information icon; cs:2287–2291).
- If the path is missing or has no nodes, it shows "The selected path has no pins to export." (cs:2293–2298).
  - The node count includes route nodes. A path made only of route nodes passes this check and exports with zero node sections.
- The button is not disabled during the export, so a second click can start a second export.
- Unsaved edits in the sidebar are not included. The export reads the model objects and never calls `PersistSelectedFromUI` or `ConfirmDiscardOrSaveChanges`.

**C-02 Save dialog and filename** (cs:2300–2307).
- `SaveFileDialog` settings:
  - `FileName = SanitizeFileName(title blank ? "path" : title) + ".docx"`
  - `DefaultExt = ".docx"`
  - `Filter = "Word documents (*.docx)|*.docx|All files (*.*)|*.*"`
- There is no initial directory set.
- `SanitizeFileName` (cs:3537–3542) removes every `Path.GetInvalidFileNameChars()` character and trims. If the result is blank it returns `"path"`.

**C-03 Capture-mode prompt** (cs:2317–2324). A Yes/No/Cancel MessageBox with a Question icon, caption "Export Path — capture mode". Text, verbatim:

```
Capture the node map images manually?

Yes — Manual: for each node, right-click-drag a capture box on the map.
No — Auto: run the whole export automatically (each pin centred at maximum zoom).
```

- Yes means MANUAL, No means AUTO, Cancel aborts.
- The choice is not remembered between exports.

**C-04 Which nodes are exported** (cs:2380). `path.Nodes.Where(n != null && !n.IsRouteNode)`, in stored order (list order is path order).
- Route nodes get no section, capture, label or count.
- Route nodes still shape the drawn line, so they are visible in map captures.

**C-05 Captures happen first** (cs:2371–2426). All map captures run before the .docx is opened, so cancelling never leaves a partial file.
1. Cover image: `CaptureWholeProjectJpegAsync()`.
2. For each export node (1-based index and total):
   - MANUAL: `CaptureManualNodeSnipJpegAsync`. If it returns an image, it is stored with `nodeCaptureIsManual = true`. If it returns null (the user pressed Auto, or the crop failed), the automated capture runs instead.
   - AUTO, or the fallback: `CaptureNodePinSquareJpegAsync`.

**C-06 Outcomes** (cs:2328–2351).
- **Success:**
  - Logs "Building rich export document — puppeting the map for captures…", then "Path {ID} exported to {file}".
  - Calls `ReassertCurrentSelectionOnMap()`.
  - Shows no dialog and does not open the file. The only sign of success is the debug log.
- **`OperationCanceledException`** (from "Cancel Export" on the snip banner):
  - Logs "Export cancelled by user.".
  - Runs `cancelSnip()` and reasserts the selection, each wrapped in try/catch.
  - Writes no file.
- **Any other exception:**
  - Logs "Export Path error: …".
  - Shows "Failed to export path: …" (Error icon) and reasserts the selection.
  - A .docx that is open in Word makes `WordprocessingDocument.Create` throw after all the captures, so a whole manual session is lost.
- **The map view is not restored.** The comment at cs:2326 says it will be, but no view is saved. `ReassertCurrentSelectionOnMap` (cs:1184–1208) only restyles through `highlightPath`, so the map stays on the last node at zoom 22.

### Map capture

**C-07 Map puppet script** (cs:2851–2908). Injected with `ExecuteScriptAsync` on every capture call. It is idempotent: if `window.__exportMap.fitBounds` already exists it returns `'ok'` immediately.
- It loops `for (var k in window)` looking for the first object with `fitBounds`, `getContainer` and `getCenter`. It stores that object as `window.__exportMap`, or returns `'nomap'`.
- It defines three helpers:
  - `__exportFitBounds(s,w,n,e,pad)`: `fitBounds([[s,w],[n,e]], {padding:[pad,pad], animate:false})`.
  - `__exportFitPoint(lat,lng,z)`: `setView` at zoom z. Only reached from dead code.
  - `__exportFitPointMax(lat,lng)`: `z = getMaxZoom ? getMaxZoom() : 18`. If z is not finite, 18 is used. Then `setView([lat,lng], z, {animate:false})`.
- `EnsureMapPuppetAsync` treats success as `r != null && r.Contains("ok")`, because the result comes back as JSON (for example `"\"ok\""`).
  - On an exception it logs "Map puppet inject failed:" and returns false.
  - When the puppet fails, every capture is null, the images are simply missing from the document, and the user is not told.

**C-08 `CaptureMapJpegAsync`** (cs:2935–2960).
1. `CoreWebView2.CapturePreviewAsync(Png)` captures the whole viewport at device pixels.
2. The PNG is decoded with `BitmapDecoder` (OnLoad) and re-encoded with `JpegBitmapEncoder` at QualityLevel 80.
3. On an exception it logs "Map capture failed:" and returns null.

The capture includes everything on screen: markers, areas, paths, the sight marker, the zoom control (top-right, map:127), the "© CARTO" attribution and any open context menu. The image size follows the window size and monitor DPI, so it varies between machines.

**C-09 `CaptureBoundsJpegAsync(s,w,n,e,pad)`** (cs:2912–2920).
1. Ensures the puppet is installed.
2. Calls `__exportFitBounds`, with the numbers formatted in InvariantCulture.
3. Waits 1400 ms.
4. Captures.

**C-10 Cover image** (`CaptureWholeProjectJpegAsync`, cs:3027–3055).
- Gathers the coordinates of all pins, all nodes of all paths (route nodes included) and the 4 corners of every area (via `AreaCornerLatLngs`).
- With no coordinates at all, it captures the current view.
- A zero-size box is widened: if the extent is under 1e-6, it adds ±0.0015 to that axis.
- Calls `CaptureBoundsJpegAsync` with 60 px padding. Leaflet snaps to integer zoom, so the fit can be loose.
- The currently selected path is still highlighted in the cover image.

**C-11 Automated node capture** (`CaptureNodePinSquareJpegAsync`, cs:3086–3097).
1. Ensures the puppet.
2. Calls `__exportFitPointMax`, which means zoom 22.
3. Runs `highlightPath(pathId, nodeId)`. This only restyles the map; it sends no message back.
4. Waits 1400 ms.
5. Captures.
6. Crops with `CropJpegToSquare(wide, 80, scale 0.5)`: a centred square whose side is round(min(w,h) × 0.5), centred on the pin. The comment says the intent is to "hug the pin".

**C-12 Manual snip, host side** (`CaptureManualNodeSnipJpegAsync`, cs:3119–3182).
1. If the puppet is available, calls `__exportFitPointMax` and waits 1400 ms. The comment says to start at the closest view and let the user zoom back out.
2. Runs `highlightPath` (after the settle, unlike C-11).
3. Builds the label `Node {i} of {n} — {title}`, using "(untitled)" if the title is blank.
4. Sets `_pendingSnip` to a new `TaskCompletionSource<SnipResult>(RunContinuationsAsynchronously)`.
5. Runs `beginSnip(<label as JSON>)` and logs "Manual capture {i}/{n} ({title}): position the map, then right-click-drag the capture box."
6. Waits for the result. There is no timeout and no cancellation token.
7. Acts on the status:
   - `cancel`: throws `OperationCanceledException`.
   - Anything other than `ok` (that is, `auto`): logs "Node i/n: using automated capture." and returns null.
   - `ok`: calls `CaptureMapRegionJpegAsync` immediately. The comment says any delay would let wheel-zoom animation or pan inertia move the view. If the crop returns null it logs "…snip capture failed — falling back to automated capture."
8. In `finally`, it clears `_pendingSnip` and fires `cancelSnip()` without awaiting it.

**C-13 Manual snip, page side** (map:919–1075; CSS at map:47–120).
- **`beginSnip(label)`:**
  - Builds the DOM once (`ensureSnipDom`), sets `snipActive = true`, clears any drag and sets the label.
  - Shows `#snip-banner`: absolute, top 14px, horizontally centred, z-index 20000, background rgba(30,30,30,.93), white text, radius 6, padding 10×16, font 13px, max-width 72%.
  - The banner contains:
    - The label: bold 14px, one line with ellipsis.
    - A hint in `#c8c8c8`: "Pan/zoom as normal, then right-click-drag the capture box."
    - An **Auto** button (`#666`, hover `#555`).
    - A **Cancel Export** button (`#c0392b`, hover `#a93226`).
  - Clicks and mousedowns on the banner are stopped from propagating.
- **Right-button drag** uses capture-phase listeners on `document`:
  - Mousedown (button 2, while snipping, outside the banner): calls `preventDefault`/`stopPropagation`, then `map.stop()` to freeze any zoom animation or pan inertia. The comment gives the reason: "snip lands on a zoomed-out view".
  - While dragging, `#snip-rect` is drawn: z-index 19000, 2px dashed white border, 1px rgba(0,0,0,.65) outline, fill rgba(52,152,219,.12), `pointer-events: none`.
  - On mouseup, a box smaller than 8×8 CSS px is ignored and snipping stays armed. Otherwise it calls `snipFinish('ok', rect)`.
- The left button and wheel still pan and zoom normally.
- `contextmenu` is swallowed while snipping, because Windows fires it when the right button is released.
- Esc during a drag discards that drag only; snipping stays armed.
- **`snipFinish`:**
  1. Calls `cancelSnip()` first, so the banner never appears in the capture.
  2. Calls `map.stop()`.
  3. Builds the data: `{status}`, plus for `ok` the fields `x`, `y`, `w`, `h` (CSS px from clientX/clientY), `dpr` (`devicePixelRatio`, default 1), `vw` (`innerWidth`) and `vh` (`innerHeight`).
  4. Waits two animation frames.
  5. Calls `postMessage({action:'SNIP_RESULT', data})`.
- **`cancelSnip()`** clears `snipActive`, clears any drag and hides both elements. It does nothing if the DOM was never built.

**C-14 Mapping the snip rectangle onto the screenshot** (`CaptureMapRegionJpegAsync`, cs:3189–3230).
- Captures a PNG and decodes it.
- `scaleX = Vw > 0 ? bitmapWidth / Vw : (Dpr > 0 ? Dpr : 1)`, and the same for Y with Vh. This handles any monitor DPI.
- Rounds the rectangle, then clamps it:
  - `px` to [0, W−1]
  - `py` to [0, H−1]
  - `pw` to [1, W−px]
  - `ph` to [1, H−py]
- Crops with `CroppedBitmap` and encodes JPEG 80. On failure it logs "Snip region capture failed:" and returns null.
- Any aspect ratio is allowed.

**C-15 Map messages are ignored during a snip** (cs:132–162).
- While `_pendingSnip` is set, the only message handled is `SNIP_RESULT`. Everything else is silently dropped, including selection changes, Delete and node drags.
- When reading the result, status defaults to `cancel` if absent. For `ok`, `x`, `y`, `w` and `h` are required, and `dpr`, `vw` and `vh` are optional.
- `_pendingSnip` is cleared before the result is set.
- AUTO mode has no such lock. Clicks during an auto export are processed normally.

**C-16 `FitWithinBox`** (cs:2965–2987). Decodes the image and scales it by min(boxW/w, boxH/h), rounding each side to at least 1 EMU. If decoding fails it returns the box size, which can distort the image.

**C-17 `CropJpegToSquare(jpeg, quality, scale = 1)`** (cs:2994–3023).
- A scale outside (0, 1] is treated as 1.
- Takes a centred square with side max(1, round(min(w,h) × scale)).
- Re-encodes as JPEG, so the image is compressed twice (once in C-08, once here).
- On failure it returns the original bytes. A null input returns null.

**C-18 `AreaCornerLatLngs`** (cs:3234–3258). Returns the corners in order top-left, top-right, bottom-right (the anchor, which is the area's Latitude/Longitude), bottom-left.
- If the `tl`, `tr` and `bl` corner offsets all exist, each corner is the anchor plus its offset.
- Otherwise it builds a default square extending north and west of the anchor:
  - size = `SizeMeters` if above 0, else 200
  - dLat = size / 111320
  - dLng = size / (111320 × cos lat), with cos lat clamped to 1e-6

**C-19 Dead code (nothing calls it):**
- `CaptureAreaSquareJpegAsync` (cs:3058; 40 px padding, ±0.001 widening)
- `CapturePointSquareJpegAsync` (cs:3073; fixed zoom 16)
- `CapturePointJpegAsync` (cs:2923) and `__exportFitPoint`
- `CropToSquarePng` (cs:2768)
- `FindContainingArea` (cs:2678)
- `MakeSpacerParagraph` (cs:3286)

### Word document

**C-20 Page order** (cs:2428–2561). `WordprocessingDocument.Create` writes (and overwrites) a file with only a main document part: no styles, settings, numbering, font table, document properties or section properties. In the outline below, "PB" means a page-break paragraph.

```
[cover != null] ImageP(cover, fit 15.5 × 21 cm) ; PB
TitleP(path.Title blank ? "Path" : Title)          ← page 2 contains only this title
for each export node i:
  PB
  HeadingP(Title blank ? "(untitled)" : Title)
  [capture != null] ImageP(fit within box × box), box = manual ? 8 cm : 2,650,000 EMU (7.36 cm)
  BodyP(Description ?? "")
  EmptyLineP
  BodyP(Info ?? "")
  [images for this node > 0] ImageRowTable (up to 5 images, 3 cm each)
  for each pin assigned to node i: PB ; PinAppendixPage(pin)
[orphan pins > 0] PB ; TitleP("Appendix") ; for each orphan: PB ; PinAppendixPage   ← "Appendix" alone on its page
for each TL area (areas.json order):
  images = GetFirstImagesForArea(area); none → skip the page
  PB ; HeadingP(Title blank ? "(untitled area)" : Title) ; ImageGridTable
```

- If there is no cover image, the path title is on page 1.
- Empty descriptions and Info still produce empty paragraphs.
- Page size and margins are not set, so Word uses its locale default. The comments assume A4 with 2.54 cm margins, giving about 15.9 × 24.7 cm of printable area (cs:2274–2276).

**C-21 Which pins go where** (cs:2449–2482).
- TL areas are the areas with `IsTL` set.
- "Normal pins" are all spreadsheet pins except those inside any TL area. Pins inside TL areas never get an appendix page.
- Each export node's area is the first non-TL area in `_areas` that contains it (`FindContainingNonTLArea`).
- Each normal pin, in spreadsheet order, is assigned to the first export node whose area contains it. If none does, it becomes an orphan. No pin is placed twice.
- If several nodes share an area, all its pins follow the first of those nodes. The later nodes still get the image row.
- Only spreadsheet pins get appendix pages, never areas or path nodes.

**C-22 Node image row** (`GetImagesForNode`, cs:2612–2660).
- Returns nothing if the node is null or no project image folder is set.
- **Node inside a non-TL area:**
  - The candidates are every spreadsheet pin inside that area that has a first image. This includes pins that are also inside a TL area, which are excluded from appendices.
  - Candidates are sorted by description length, longest first. The sort is stable, so ties keep spreadsheet order.
  - The top 5 are taken (`MaxImagesPerRow`), then each is cropped. A failed crop is dropped after the top-5 cut, so the row can show fewer than 5 even when more candidates exist.
  - The images appear in description-length order, not spreadsheet order.
- **Node in no area:** the node's own first image (`{nodeId}_*.png`).
  - The user's data currently has no `PN*_*.png` files, and the sidebar for a path node shows the area grid instead of an editable gallery (cs:1214–1224). So in practice this branch produces nothing.
- The sidebar preview for path nodes (`LoadAreaImagesForPathNode`, cs:1296–1326) differs from the export in three ways:
  - It does not skip TL areas.
  - It is not capped at 5.
  - It is in spreadsheet order.

**C-23 Pin appendix page** (`AppendPinAppendixPage`, cs:2568–2597). The caller adds the page break before it.
1. Heading: the pin's title, or "(untitled)".
2. If the pin has a first image and it crops successfully, the image as a square JPEG 80 at 8 × 8 cm.
3. A centred line: `(Year blank ? "" : "Year: " + Year + "    ") + "GPS: " + lat + ", " + lng`. Latitude and longitude use InvariantCulture with 6 decimal places, and there are 4 spaces before "GPS".
4. The description.
5. An empty line.
6. The Info.

Pins without an image still get a page.

**C-24 TL area grid** (`GetFirstImagesForArea`, cs:2696–2712).
- Takes every spreadsheet pin inside the TL area that has a first image, in spreadsheet order. There is no cap and no shortlist.
- `MakeImageGridTable` (cs:3420–3480) lays them out:
  - columns = min(max(image count, 1), 5)
  - the last row is padded with empty centred cells
  - cell margins are 60 twips top and bottom (about 1 mm of row spacing) and 0 left and right

**C-25 First-image rule** (`GetFirstImageFile`, cs:2664–2673).
- `safeId` is the ID with invalid filename characters removed, then trimmed.
- Returns `GetFiles(folder, "{safeId}_*.png").OrderBy(f).FirstOrDefault()`, which is the oldest image by timestamp.
- The sort is culture-sensitive and should be ordinal.
- The gallery and the thumbnails use the same "first image wins" rule (cs:1247–1254).

**C-26 Point-in-area test** (`IsPointInArea`, cs:2718–2762).
- Builds the same 4-corner polygon as C-18, but clamps cos lat to 1e-9.
- Uses a flat ray-casting test in degrees (x = longitude, y = latitude), guarding a zero denominator with 1e-12.
- This duplicates `PointInArea` (cs:1365–1411), which clamps at 1e-6 and has no denominator guard. They give the same answers in practice.
- Where areas overlap, the first area in `_areas` order wins.

**C-27 Cropping pin images for the document** (`CropToSquareJpeg`, cs:2805–2837).
- Loads the file with `BitmapImage` (OnLoad and frozen, so the file is not locked).
- Takes the centred square of side min(w,h) with no resampling. Images keep their full pixel size; a 1000-pixel image in a 3 cm cell is roughly 850 dpi.
- Encodes JPEG at QualityLevel clamp(q, 1, 100), where q is always 80 (`JpegQuality`, cs:2268). The spec comment calls this a small fidelity loss for a much smaller file.
- Transparency is lost in the JPEG encode.
- Any exception returns null and the image is skipped.

**C-28 Text formatting.** Fonts are set only as `RunFonts Ascii = "Arial"` and `HighAnsi = "Arial"`. Spacing values are in twips; `sz` is in half-points.

| Helper (line) | Run | Paragraph |
|---|---|---|
| Title (3261) | Bold, Arial, sz 32 (16 pt) | centred, after 360 |
| Centred heading (3293) | Bold, single underline, Arial, sz 28 (14 pt) | centred, before 240, after 160 |
| Body (3278) | multiline run, not bold | left, after 120 |
| Centred body (3310) | same | centred, after 120 |
| Multiline run (3337) | Arial, sz 22 (11 pt). Text is split on `\r\n`, `\r` or `\n`; each line is a `Text` with space preserved, with a `<w:br/>` between lines. | — |
| Empty line (3321) | one run containing a single `<w:br/>`. Probably renders as about 2 line heights. | none |
| Page break (3329) | a run with `<w:br w:type="page"/>`. The paragraph mark lands at the top of the next page as a blank line. | none |
| Image paragraph (3355) | one inline drawing | centred, after 160 |
| Spacer (3286) | unused | after 240 |

- With no styles part, empty paragraph marks use Word's built-in defaults (typically Times New Roman 10 pt).
- Characters that are invalid in XML would make `Save` throw after all the captures.

**C-29 Embedding images** (`MakeSizedImageDrawing`, cs:3487–3534).
- `AddImagePart(ImagePartType.Jpeg)`, then `FeedData` and `GetIdOfPart`.
- The inline drawing is built as:
  - `DW.Inline` with an `Extent` of the requested size, a zero `EffectExtent`, and all distances 0.
  - `DocProperties{Id = seq, Name = "Image" + seq}`.
  - `GraphicFrameLocks{NoChangeAspect = true}`.
  - A `PIC.Picture` containing:
    - non-visual properties `{Id = seq, Name = "Image{seq}.jpg"}`; the extension comes from the part's content type
    - `BlipFill(Blip{Embed = relId}, Stretch(FillRectangle))`
    - `ShapeProperties(Transform2D(offset 0,0; extents = size), PresetGeometry Rectangle)`
  - `GraphicData.Uri = "http://schemas.openxmlformats.org/drawingml/2006/picture"`.
- `seq = ++_exportPicSeq` (cs:3483). It is never reset, but IDs are unique within a document.
- Images are not de-duplicated: the same pin image can be embedded once in a row and again on its appendix page.

**C-30 Image row table** (`MakeImageRowTable`, cs:3369–3414).
- A single row, centred, all six borders off, fixed layout.
- One 1701-twip column (3 cm) per image. Each cell is 1701 wide, vertically centred, with zero margins, and holds a centred paragraph with the image at 1,080,000 EMU (3 cm) square.
- Five images span 15 cm. No table width is set.

**Size constants** (cs:2261–2283; 1 cm = 360,000 EMU):

| Constant | Value | Meaning |
|---|---|---|
| `ThreeCmEmu` | 1,080,000 | 3 cm |
| `FullPageImageWidthEmu` | 5,580,000 | 15.5 cm |
| `FullPageImageHeightEmu` | 7,560,000 | 21 cm |
| `HalfPageImageEmu` | 2,880,000 | 8 cm |
| `ThirdPageImageEmu` | 2,650,000 | 7.36 cm (comment says 2.65 cm) |
| `MaxImagesPerRow` | 5 | |
| `JpegQuality` | 80 | |
| `MapSettleMs` | 1400 | ms |

### Other main-window items

**C-31 Delete Image** (cs:3544; xaml:552–556). A red "Delete Image" item in each gallery image's context menu.
- Calls `File.Delete(bi.UriSource.LocalPath)` then `LoadImages()`, which also refreshes the pin-list thumbnail.
- No confirmation, and errors are swallowed silently.
- Only the first image is shown, so deleting it can reveal an older leftover image.

**C-32 `LoadHtmlAsset`** (cs:106–110). `File.ReadAllText(BaseDirectory + name)`. Used for map.html (cs:335, loaded with `NavigateToString`), generator.html and searchmap.html.

### Area Search window (`SearchWindow`, cs:3638–3944; page searchmap.html)

**C-33 Opening it.** The "Search" button (`BtnSearch`, xaml:96–107, with a magnifier glyph) is at the top of the left sidebar: height 38, `#16a085`, bold 13.
- `OpenSearch_Click` (cs:3556–3569) creates `new SearchWindow{Owner = this}` and calls `Show()`. The window is modeless and can be opened more than once.
- Logs "Area Search opened.". On error it shows "Could not open Area Search: …" with caption "Error".
- The comment at cs:3546–3555 is out of date: it describes a map, a red circle, CARTO tiles and Nominatim, none of which exist any more.

**C-34 Window** (cs:3659–3670).
- Title "Area Search", 1920 × 1290 DIP, centred on the owner, background `#2c3e50`.
- It shares the main app's WebView2 user-data folder, so overpass-turbo's saved state persists.
- The `initPlace` constructor argument is never passed. If it were, the window would inject `window.__initialPlace` (prefilling Town/city, search:1043–1046).
- **Loading** (cs:3804–3811): the page is written to `%TEMP%\videoMap_searchmap.html` and opened from that file. The reason given is that `NavigateToString`'s about:blank origin blocks the cross-origin iframe. If the write fails it falls back to `NavigateToString`.

**C-35 Page layout** (search:383–487).
- A criteria bar across the top (`#34495e`).
- Below it:
  - left: an iframe `#otFrame` of `https://overpass-turbo.eu/` with `referrerpolicy="no-referrer"`
  - right: a 320 px sidebar containing:
    - the header "DISCOVERED ITEMS" with a count
    - the item list
    - a green button "Copy Data (from clipboard JSON)" with a hint line
    - a collapsible "Show generated Overpass QL" panel (`#ql`)
    - a debug console
- Theme colours:
  - background `#2c3e50`
  - panel `#34495e`, panel2 `#3d566e`
  - accent `#3498db`, accent2 `#27ae60`
  - danger `#e74c3c`
  - text `#ecf0f1`, muted `#9fb4c7`
  - border `#46637f`
- Font: `system-ui`, Segoe UI, Roboto, Arial.

**C-36 Criteria bar** (search:386–433, 1010–1046, 1118–1130).
- **Feature type:** amenity (default), building or historic.
- **Type:** labelled "{Label} type". Rebuilt as grouped options from the categories list. The first option is blank ("Any amenity", "Any building" or "Any historic feature"). The previous choice is kept if it still exists, otherwise it resets to blank.
- **Town / city** (placeholder "e.g. Cambridge").
- **Country**, default "United Kingdom".
- **Name contains**, optional.
- **Paste and Run** button, disabled until a town is entered.
- A status line with `ok` and `err` classes.
- Any change rebuilds the query preview.
- **Categories** (search:580–994) is a long hand-made list from the OSM Map Features wiki and should be copied verbatim:
  - Amenity groups: Sustenance, Education, Transportation, Financial, Healthcare, Entertainment/Arts & Culture, Public Service, Facilities, Waste Management, Others.
  - Building groups: Accommodation, Commercial, Religious, Civic/amenity, Agricultural/plant production, Sports, Storage, Technical/infrastructure, Other.
  - Historic: one group, "All historic values". It includes the non-ASCII value `stećak`, so the file must stay UTF-8.

**C-37 Query builder** (`buildQuery`, search:1048–1104). Returns an empty string if the town is blank. `esc()` escapes backslashes and double quotes. The query:

```
[out:json][timeout:60];
area["name"="<country>"]["boundary"="administrative"]->.country;     ← only if a country is given
area["name"="<place>"]["boundary"="administrative"]->.searchArea;
(
  nwr["<key>"="<sub>"]["name"~"<nameContains>",i](area.searchArea)(area.country);
);
out tags center;
```

- The `="<sub>"` part appears only when a sub-type is chosen; otherwise the filter is just `["<key>"]`.
- The name filter appears only when "Name contains" has text.
- `(area.country)` appears only when a country is given.
- The source explains the choices:
  - Area-in-area filtering does not actually constrain containment, but point-in-area on features does.
  - Exact `name=` replaced a slow regex and a hardcoded `admin_level=8`, which had picked Cambridge, Idaho.
  - `out tags center` is needed because the converter relies on tags.

**C-38 Paste and Run** (page search:1132–1242; host cs:3761–3772, 3889–3911).
1. The page builds the query and computes click coordinates.
   - It starts from the iframe's position on the page and adds fixed offsets measured from a screenshot of overpass-turbo at 100% zoom:
     - toolbar row y = 42
     - Run button x = 32
     - Data tab 48 px in from the right edge
     - editor at 18% of the width, y = 230
     - data pane at 62% of the width, y = 320
   - Resulting positions, where L and T are the iframe's left and top and W is its width:
     - Run: (L+32, T+42)
     - Data tab: (L+W−48, T+42)
     - editor: (L+0.18W, T+230)
     - data pane: (L+0.62W, T+320)
2. It sends `COPY{text: query}` to the host, waits 250 ms, then sends `MACRO_PASTE_RUN` with the coordinates.
   - Status then reads "Query pasted into overpass-turbo and run.".
   - Outside the app it reads "Query copied. (Automation only works inside the app.)".
3. The host runs the macro:
   - If the edit or run coordinates are missing it logs "missing coordinates".
   - Otherwise: click the editor, wait 120 ms, Ctrl+A, wait 60 ms, Ctrl+V, wait 180 ms, click Run.
   - It reports "dispatched" or "FAILED" to the page's log.

**C-39 Copy Data** (page search:1631–1717; host cs:3740–3781, 3834–3849, 3915–3943).
1. The page sends `MACRO_DATA_COPY` and shows "Copying data from overpass-turbo…".
2. The host clicks the Data tab, waits 250 ms, clicks the data pane, waits 120 ms, presses Ctrl+A, waits 60 ms, presses Ctrl+C, waits 150 ms, then calls `window.__onDataCopied()`.
3. The page's `processClipboardData`:
   - Sends `READ_CLIPBOARD`. The host reads the clipboard text on the UI thread and returns it through `window.__deliverClipboard(<json>)`. The page gives up after 4 seconds.
   - Parses the text (C-40), clears the item list, converts the elements, builds the CSV (C-41) and sends it back with `COPY`.
   - Status reads "Converted N feature(s) → CSV on the clipboard. Use "Import CSV" in the main app."
- Outside the app the button just parses whatever is already on the clipboard.

**C-40 Parsing and converting results** (search:1503–1629, 1254–1356).
- **Accepted input:**
  - Overpass JSON with an `elements` array.
  - A bare array.
  - GeoJSON FeatureCollection. The OSM type and id come from `@id` (for example "way/123"), tags are the properties not starting with `@`, and the position is the average of all coordinates.
  - Text with junk around the JSON, sliced from the first `{` or `[` to the matching last `}` or `]`.
- **Errors:**
  - "The clipboard is empty."
  - "No JSON found on the clipboard."
  - "Could not parse the clipboard as JSON."
  - `JSON has no "elements" array (is this Overpass output?).`
  - "The Overpass result contains no elements."
- **Field rules per element:**
  - Position: a node's lat/lon, otherwise `center`. Elements with neither are skipped.
  - title: `name`, else `addr:street`, else "(" + the first of building / amenity / historic / man_made / tourism / leisure / "feature" + ")".
  - city: `addr:city`, else `addr:town`, else `addr:suburb`, else `addr:village`.
  - description: the building tag with its first letter capitalised, else blank.
  - info: [`addr:place`, or "housenumber street"; city; postcode], blanks removed, joined with ", ".
  - search: city plus the name with a leading "the", "a" or "an" removed.
  - year: the first four-digit number in `start_date`.
  - score: "0".
  - Duplicates are detected by "type/id".

**C-41 Search CSV** (search:1406–1453).
- Header: `ID,Title,Year,Latitude,Longitude,Description,Info,Search,Score,Sight,SightLat,SightLon`.
- Each row, in order:
  - blank ID
  - title
  - year
  - latitude to 7 decimal places
  - longitude to 7 decimal places
  - description
  - info
  - search
  - `0` (score)
  - blank sight
  - `0` (SightLat)
  - `0` (SightLon)
- A cell is quoted, with quotes doubled, only if it contains a quote, comma or newline.
- Rows are separated by `\n`.

**C-42 Discovered items list** (search:1358–1404).
- Each row shows the title and "lat, lon · year" (5 decimal places), with a "×" button ("Remove from data").
- Removing an item does not rebuild the CSV already on the clipboard.
- When the list is empty it shows a hint to run the query, copy the Data tab and press Copy Data.

**C-43 Debug console** (search:476–484, 490–575).
- Entries are timestamped (HH:MM:SS.mmm) with levels info, net, warn, err and data.
- The panel is 180 px tall, Consolas 11 px on `#11181f`.
- Buttons:
  - "Copy log" sends the log through `COPY`.
  - "Clear" empties it.
  - "Hide"/"Show" collapses it.
- The host writes into it through `window.hostLog(msg)`, which appears as "HOST: …".

**C-44 Getting results into the main app** (cs:2081–2175; the consumer is outside this slice).
- The user clicks Import CSV (xaml:304–311) and chooses "No" (clipboard).
- That path:
  - requires an open project and clipboard text that isn't blank;
  - gives the new rows IDs continuing from the highest existing numeric ID;
  - appends them, saves the spreadsheet (`WriteExcelToDisk`) and redraws the map (`RefreshMarkersOnMap`);
  - logs "Added N item(s) from clipboard.".
- Parser weaknesses:
  - Lines are split before quotes are handled, so quoted newlines break.
  - Doubled `""` quotes are lost.
  - Numbers are parsed with the current culture.
- The "Yes" (file) path keeps blank IDs.

### Prompt Builder window (`PromptBuilderWindow`, cs:3589–3636; page generator.html)

**C-45 Opening it.** The "Build Prompt" button (xaml:312–319, `#314d5c`, height 35) sits next to Import CSV.
- `OpenPromptBuilder_Click` (cs:3573–3586) opens a modeless window; multiple copies are allowed.
- It logs "Prompt Builder opened.". On error it shows "Could not open Prompt Builder: …".
- The window is titled "Prompt Builder", 900 × 1200 DIP, centred on the owner, background `#6b6354`.
- The page is loaded with `NavigateToString`, and its own heading says "List Builder".
- It has no effect on the app's data.

**C-46 Prompt page** (gen:199–305).
- Styled as a paper sheet with the Google Fonts Cormorant Garamond and Spectral, loaded from the internet.
- Nine inputs with defaults:

| Input | Default |
|---|---|
| length | 10 |
| location | Anywhere |
| radius | 2 |
| type | Anything |
| condition | Anyhow |
| descSec | 10 |
| descType | spiel |
| infoLen | 10 |
| infoType | notable architectural features |

- **Generate** also runs on page load. It fills an editable text box with the template below; values are trimmed, and the arrow is U+2191.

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

- **Copy to Clipboard** sends `{action:'COPY', text}` as an object (Area Search sends a string instead).
  - The host calls `Clipboard.SetText` and swallows errors (cs:3615–3630).
  - The "Copied" toast shows for 1.8 s whatever happens.
  - Outside the app it falls back to `navigator.clipboard.writeText`.
- The prompt asks an LLM for a CSV in the same format as C-41, which is then pasted through Import CSV.

## 2. Data contracts

- **`SnipResult`** (cs:78–87):
  - `Status`: "ok", "auto" or "cancel"
  - `X`, `Y`, `W`, `H`: CSS pixels relative to the viewport
  - `Dpr`: default 1
  - `Vw`, `Vh`: viewport size in CSS pixels, used in preference to `Dpr` for scaling

  It is delivered through `_pendingSnip` (cs:72), which is set only while waiting.
- **`ExportImage`** (cs:2604–2608): `JpegBytes` (a square JPEG at quality 80) and `DescriptionLength`.
- **Export working state:**
  - the cover image
  - the export nodes, their captures and their "is manual" flags
  - the TL areas
  - the normal pins and the pins assigned to each node
  - the orphan pins
  - each node's area
  - the picture counter `_exportPicSeq`
- **Model fields the export reads** (cs:3946–4037):
  - `LocationData`: ID, Title, Year, Latitude, Longitude, Description, Info, IsRouteNode.
  - `PathData`: ID, Title, Nodes.
  - `AreaData`: SizeMeters (default 200), IsTL, Corners.
  - Corners hold `tl`, `tr` and `bl`, each with `dLat` and `dLng` in degrees relative to the bottom-right anchor.
- **Image files:**
  - Location: `<exe folder>\images\<HASH>\{safeId}_{yyyyMMddHHmmss}.png`. Pasted copies are named `{safeId}_{stamp}_{000}.png` (cs:2066).
  - HASH is the first 4 bytes of SHA-256 of the spreadsheet's full path (UTF-8), written as 8 uppercase hex characters (cs:2176).
  - ID formats: pins are numbers, areas "A{n}", paths "P{n}", path nodes "PN{n}".
  - Stored images are already square PNGs.
  - The same folder holds `areas.json`, `paths.json` and `lookedat.txt`.
- **The .docx:** `document.xml` plus JPEG media parts only. No styles, settings or document properties.
- **Search item record** (search:1248): key, title, year, lat, lon, description, info, search, score, osmType, osmId.
- **Temp file:** `%TEMP%\videoMap_searchmap.html`, UTF-8, overwritten each time the window opens.

## 3. Integration points

### 3a. Main map WebView2 (export only)

| Direction | Call or message | Where |
|---|---|---|
| host→page | The puppet script, which returns "ok" or "nomap" | cs:2899 |
| host→page | `__exportFitBounds(s,w,n,e,pad)` | cs:2916 |
| host→page | `__exportFitPoint(lat,lng,z)` (dead code) | cs:2927 |
| host→page | `__exportFitPointMax(lat,lng)` | cs:3090, 3128 |
| host→page | `highlightPath(pathId, nodeId)`, which only restyles | cs:3093, 3139 |
| host→page | `beginSnip(label)` | cs:3148 |
| host→page | `cancelSnip()` | cs:2343, 3180 |
| host→page | Selection reassert after export: highlight path, area or marker, or clear all | cs:1184–1208 |
| page→host | `{action:'SNIP_RESULT', data:{status, x, y, w, h, dpr, vw, vh}}`, sent as an object | map:1062 |
| host API | `CoreWebView2.CapturePreviewAsync(Png)` | cs:2941, 3195 |

### 3b. Area Search WebView2

The page always sends messages as JSON strings. The host reads them with `TryGetWebMessageAsString`, falls back to `WebMessageAsJson`, unwraps a quoted string if needed, and ignores anything that isn't an object with an `action` (cs:3680–3713).

| Direction | Message or call | Host behaviour |
|---|---|---|
| page→host | `COPY{text}` | On the UI thread, `Clipboard.SetText`, falling back to `SetDataObject(text, true)`. Reports "Clipboard set OK (N chars)." or "Clipboard write FAILED: …" to the page log. |
| page→host | `READ_CLIPBOARD` | On the UI thread, returns the clipboard text (or "") through `__deliverClipboard`. |
| page→host | `MACRO_PASTE_RUN{runX, runY, dataTabX, dataTabY, editX, editY, dataPaneX, dataPaneY}` | Uses the edit and run coordinates. |
| page→host | `MACRO_DATA_COPY` (same coordinates) | Uses the Data tab and data pane coordinates. |
| host→page | `window.hostLog(json)` | |
| host→page | `window.__deliverClipboard(json)` | |
| host→page | `window.__onDataCopied()` | |
| host→page | `AddScriptToExecuteOnDocumentCreatedAsync("window.__initialPlace=…")` | Never used in practice |
| host→CDP | `Input.dispatchMouseEvent`: `{"type":"mousePressed"` then `"mouseReleased", "x", "y", "button":"left", "buttons":1, "clickCount":1}` | cs:3864–3873 |
| host→CDP | `Input.dispatchKeyEvent`: `{"type":"rawKeyDown"` then `"keyUp", "modifiers":2, "key":"a", "code":"KeyA", "windowsVirtualKeyCode":65, "nativeVirtualKeyCode":65}`, with 86 for V and 67 for C | cs:3877–3885 |

- Missing coordinates are read as NaN (`GetNum`, cs:3858–3861).
- The simulated input reaches the cross-origin iframe because it is OS-level input, which the same-origin policy does not block (cs:3763–3766).

### 3c. Prompt Builder WebView2

The page sends `{action:'COPY', text}` as an object, and the host sets the clipboard (cs:3615–3630). The host never calls into the page.

### 3d. External services

- `https://{s}.basemaps.cartocdn.com/rastertiles/voyager/{z}/{x}/{y}{r}.png` (map:128): the tiles in every capture, and the thing being replaced.
- `https://unpkg.com/leaflet@1.9.4` (map:4–5): without internet there is no map and no capture.
- `https://overpass-turbo.eu/` (search:439): its own Overpass server and OSM tiles.
- Google Fonts (gen:7–9).
- The `file:///%TEMP%` copy of searchmap.html.

## 4. Controls, dialogs and state machines

**During a manual snip:**
- Left-drag pans and the wheel zooms.
- Right-drag draws the capture box, which must be at least 8 × 8 CSS px.
- Esc cancels only the drag in progress.
- The right-click menu is suppressed.
- The banner has Auto and Cancel Export buttons.
- On the host side every map message except SNIP_RESULT is ignored.

Neither secondary window has keyboard shortcuts.

**Dialogs:** the two information boxes (C-01), the save dialog (C-02), the Yes/No/Cancel mode prompt (C-03), the error box (C-06) and the two "could not open" boxes (C-33, C-45). There is no success message, and no confirmation for deleting an image.

**Export flow:**

```
Idle → [guard fails → info box]
     → Save dialog (cancel → Idle)
     → mode prompt (Cancel → Idle)
     → cover: fit bounds (60 px) → wait 1400 ms → screenshot
     → for each export node:
         AUTO:   zoom 22 on pin → highlight → wait 1400 ms → screenshot → centre square × 0.5
         MANUAL: zoom 22 on pin → wait 1400 ms → highlight → banner → wait for result
                 (no timeout; other map messages ignored)
                   ok     → screenshot at once → crop to box (fails → AUTO)
                   auto   → AUTO for this node
                   cancel → stop, hide banner, reassert selection → Idle, no file
     → build .docx (error → error box + reassert → Idle)
     → save → log → re-highlight selection (view not restored) → Idle
```

**Unsaved changes:** ignored by the export; nothing is auto-saved (C-01).

**Area Search flow:**
1. Town/city entered → Paste and Run enabled.
2. Paste and Run → `COPY` → (250 ms later) `MACRO_PASTE_RUN` → host macro.
3. Copy Data → host macro → `__onDataCopied` → clipboard read (4 s timeout) → parse → fresh item list → CSV → `COPY`.
4. User → Import CSV → No.

## 5. Bugs, fragility and outdated patterns

| # | Issue (cite) | Suggestion for VMap |
|---|---|---|
| 1 | Auto node image is 7.36 cm, comment says 2.65 cm (cs:2283, 2279) | Keep 7.36 cm, make it a named setting, ask the user |
| 2 | Fixed 1400 ms wait tuned for CARTO (cs:2272, 2918, 2929, 3094, 3130) | Wait for the tile layer's `load` event plus two animation frames, via `Runtime.evaluate` with `awaitPromise`; keep a minimum and a maximum |
| 3 | Map found by scanning `window` (cs:2851) | Give the page an explicit capture API, e.g. `window.vmap.capture` |
| 4 | "Max zoom" is the map's 22, not the tiles' own limit (cs:2885; map:126–131) | Set the provider's true native maximum and keep the map maximum at 22 |
| 5 | Images JPEG-encoded twice (cs:2948, 3012) | Crop the PNG and encode once, or use `Page.captureScreenshot` (JPEG 80, clip rectangle), which also removes the DPI arithmetic |
| 6 | Capture size depends on window and DPI; zoom control appears in the cover | Hide the zoom control during capture (keep attribution); optionally fix the capture size with `Emulation.setDeviceMetricsOverride` |
| 7 | Snip wait never times out; a page reload leaves `_pendingSnip` set and all map messages ignored forever (cs:3151, 139) | Add cancellation, triggered on navigation start, process failure and window close |
| 8 | AUTO mode doesn't lock the map | Overlay the map, or ignore map messages during any export |
| 9 | No guard against a second export; `async void` handler (cs:2285) | Disable the button, add a busy flag, use `async Task` |
| 10 | Map view not restored despite the comment (cs:2326) | Save centre and zoom before, restore after |
| 11 | Unsaved sidebar edits left out | Save before exporting |
| 12 | A locked file loses the whole capture session (cs:2428) | Check the file can be written first, or write to a temp file and move it |
| 13 | No section properties, styles or settings; page size depends on locale; Word may show Compatibility Mode | Add A4 page setup (11906 × 16838 twips, 1440 margins), a styles part, `compatibilityMode` 15 and a document title |
| 14 | Empty-line and page-break paragraphs add extra blank space (cs:3321, 3329) | Keep for parity, or ask; `pageBreakBefore` on headings is cleaner |
| 15 | Images embedded at full resolution | Downsample to about 300 dpi at display size (3 cm ≈ 354 px, 7.36 cm ≈ 870 px, 8 cm ≈ 945 px) |
| 16 | Same image embedded more than once | Reuse one image part per file |
| 17 | Characters invalid in XML crash the save | Strip them first |
| 18 | Sidebar preview for path nodes differs from export (cs:1310 vs 2619) | One shared "images for node" routine |
| 19 | Area geometry duplicated (cs:1355–1411, 2678–2762, 3234) | One geometry class |
| 20 | Culture-sensitive filename sort (cs:2671) | Ordinal comparison |
| 21 | Dead code (C-19; `initPlace`, C-34) | Remove |
| 22 | Out-of-date comments (cs:3546–3555, 102–105) | Rewrite |
| 23 | Pages missing from source control; user data under bin (cs:48, 106) | Put the pages in the VMap repo; make the data folder configurable and point it at the existing images folder |
| 24 | System.Drawing.Common referenced but unused; OpenXml 3.1.1 arrives only through ClosedXML 0.105.0 | Reference OpenXml 3.x directly; drop System.Drawing.Common |
| 25 | Nullable enabled but not honoured | Add proper annotations |
| 26 | Search macros depend on pixel positions inside overpass-turbo (search:1138–1146) | Also query the Overpass API directly (`HttpClient` POST of the query to `https://overpass-api.de/api/interpreter`); keep the embedded page as a viewer |
| 27 | Clipboard round-trips overwrite the user's clipboard and depend on 250 ms waits | Unnecessary with a direct API call; otherwise retry clipboard access when it is busy (CLIPBRD_E_CANT_OPEN) |
| 28 | Removing a discovered item doesn't update the copied CSV | Recopy on removal |
| 29 | Three different message formats | One typed `{action, data}` format |
| 30 | Pages loaded from a temp file or as strings (cs:3809, 336, 3633) | Serve all pages from a virtual host (`SetVirtualHostNameToFolderMapping`): real https origin, proper Referer for tile servers, local Leaflet |
| 31 | Very large windows; several copies can open | Fit to the screen; activate the existing window instead of opening another |
| 32 | File import keeps blank IDs (C-44) | Assign IDs on every import path |
| 33 | Hand-rolled CSV parser | A proper CSV parser with InvariantCulture |
| 34 | Delete Image fails silently | Log failures; ask whether a confirmation is wanted |
| 35 | Success is only in the debug log (cs:2332) | A factual status line such as "Exported: <path>", in line with the user's no-hints rule |
| 36 | Minimising or covering the window may break captures (untested) | Bring the window to the front during export |

### APIs used, with replacements

- **DocumentFormat.OpenXml 3.1.1 (Wordprocessing and Drawing).** Used: `WordprocessingDocument.Create`, `AddMainDocumentPart`, paragraph/run/text classes, run formatting (bold, underline, fonts, size), paragraph formatting (justification, spacing), page breaks, tables with borders/layout/grid/cell properties, inline drawings, `AddImagePart(ImagePartType.Jpeg)`, `FeedData`, `GetIdOfPart`.
  - Recommendation: keep OpenXml 3.x as a direct reference, wrapped in a small `DocxBuilder` class.
- **WPF imaging.** Used: `BitmapImage`, `BitmapDecoder`, `CroppedBitmap`, `JpegBitmapEncoder` (QualityLevel), `PngBitmapEncoder`, `BitmapFrame`.
  - Recommendation: these are fine to keep; SkiaSharp is an option if better resampling is needed.
- **WebView2 1.0.3967.48.** Used: `CapturePreviewAsync`, `ExecuteScriptAsync`, `CallDevToolsProtocolMethodAsync`, `AddScriptToExecuteOnDocumentCreatedAsync`, `NavigateToString`, and the web-message calls.
  - Recommendation: add virtual-host mapping, and the DevTools `Page.captureScreenshot` and `Runtime.evaluate` methods.
- **ClosedXML:** not used in this slice.
- **System.Drawing:** not used anywhere.

## 6. Where capture depends on the tile provider

1. **The 1400 ms wait** (cs:2270–2272). A slower provider gives grey or missing tiles with no error.
2. **Maximum zoom.** Captures start at zoom 22 with 18 as a fallback (cs:2885–2886), while CARTO tiles go to zoom 20 (map:130–131).
   - If the new tile layer doesn't declare its real maximum and returns errors above it (standard OSM stops at 19), node captures will be blank.
   - Setting the provider's native maximum while keeping map zoom 22 preserves today's framing.
3. **High-DPI tiles.** The CARTO URL's `{r}` serves double-resolution tiles on high-DPI screens. A provider without them gives softer captures.
4. **Attribution.** It appears in the cover image and in any snip that includes the bottom-right corner. The new provider's credit line will appear the same way, which its terms require.
5. **Origin and Referer.** `NavigateToString` pages have an about:blank origin and send no usable Referer, and OSM's tile policy blocks requests without one. Serve the pages from a virtual https host.
6. **Zoom steps.** Padding is in screen pixels and doesn't depend on the provider, but whole-number zoom snapping interacts with the provider's zoom range.
7. **Keep screenshot capture.** Because it screenshots the page, tile CORS headers never matter. A canvas-based export (e.g. leaflet-image) would require CORS support from the provider.
8. **Bundle Leaflet locally** instead of loading it from unpkg.

## 7. Unknowns

- Why CARTO actually fails (a key requirement, or rejected requests because of the about:blank origin and missing Referer). Not tested, because running videoMap is off-limits.
- Whether the user wants the 7.36 cm auto node image they get today or the 2.65 cm the comment describes.
- Page size and Compatibility Mode when the user opens the file in Word.
- Whether overpass-turbo's layout still matches the hard-coded click positions (searchmap.html was last changed 16/06/2026).
- Whether Area Search results are ever imported through the file path.
- Whether TL-area pins are meant to appear in node image rows while being excluded from appendices.
- Whether path-node images or `CopyNodeImages` matter (no path-node images exist on disk).
- How capture behaves when the window is minimised or covered.
- How the user sets a path's title, if ever.
- Exactly how tall the empty-line paragraph renders in Word.