# VMap for Android

Read-only companion: load a local VMap XLSX, view pins and paths, tap their information and an optional online thumbnail, and show your phone's current location. No editing, account, sync, or background location.

## Install and use

The delivery folder is `publish/VMapAndroid`. Copy **VMap-1.0.apk** to the phone and open it. If Android requests it, allow installation from the app opening the APK. Subsequent APKs can update VMap without uninstalling it.

Open **VMap → Load map** and select your downloaded spreadsheet. **Fit map** shows all pins and paths. Tap a pin or path for information. **My location** requests foreground location permission and recentres when a fresh position arrives. You can choose approximate location; precise location gives a more useful GPS marker. Permission denial leaves the map available. If location is switched off, enable it in the phone's settings and tap My location again.

The map stays square at the top. All buttons, the colour legend, selected pin information and thumbnail are below it in a separate scrolling panel. **Colour: Score / Colour: Year** switches the pin palette without changing the map position or path colours. Score uses the desktop's brown-to-gold 1–10 scale; year uses its black-to-white range, with grey for unknown values. Path segments follow the desktop's green → yellow → red progression in node order; a path with only one segment is yellow. Route nodes remain part of this order.

VMap retains a private copy of the last successfully loaded workbook and reopens it next time. The original file is never edited. A failed import leaves the previous map intact.

The OpenStreetMap basemap requires internet. Pin/path information is held locally, but this version does not download an offline basemap. Location updates stop when VMap leaves the foreground. A position may take time to arrive indoors.

## On-demand images

Opening a pin looks for its first web URL in Info, then Search, Sight, or Description. No image requests are made when loading a map or changing colour mode. It supports direct raster-image URLs and webpages with Open Graph (`og:image`, preferring `og:image:secure_url`) or Twitter image metadata. Relative image links are resolved against the page URL. HTTP links are attempted over HTTPS; pages needing login, JavaScript-only galleries, pages without preview metadata, blocked requests and unsupported formats can have no image. The selected pin's information remains usable when image loading fails.

Only a JPEG thumbnail with a longest side of at most **320 pixels** is stored. Full-size downloaded bytes are kept in memory only and discarded; original images and webpages are never saved. Existing cached thumbnails work without another download. The private cache is limited to **128 thumbnails / 16 MB**, removing oldest entries as needed. Downloads are capped at **1 MB per HTML page / 6 MB per image**, at most three redirects per request, with connection/read timeouts and an overall request deadline. Decoder dimensions and pixel count are checked before sampled decoding. Changing pins cancels the previous request and prevents its result replacing the new selection. This feature does not use desktop image sidecars.

## Getting paths onto the phone

The desktop's normal XLSX contains pins. Desktop paths live separately in `<map name>_data/paths.json` and cannot appear on the phone from that XLSX alone.

On the PC, save your desktop changes, then double-click **Export-VMapMobile.cmd** in the delivery folder. Choose the original desktop workbook, then a **new** output filename such as `My map-mobile.xlsx`. The export reads the workbook and its sibling paths file, and writes a separate XLSX containing both. Copy only that new file to the phone. Existing files are never overwritten. Export again to a new filename when your desktop map changes.

The exporter needs the .NET 10 runtime already installed on this PC. Keep its `Exporter` folder beside the launcher. The companion also accepts ordinary desktop XLSX files; its status then reports “no embedded paths”. Do not edit and save a mobile export through the desktop app: normal desktop saves regenerate the locations worksheet and discard the embedded paths sheet. Use the original desktop project for future exports.

## Compatibility and format

- Android 8.0 or newer (API 26+); built against API 34. Initial test installation/basemap display checked on OPPO CPH2173, Android 14, ARM64.
- Normal first worksheet uses the desktop's exact twelve headers: ID, Title, Year, Latitude, Longitude, Description, Info, Search, Score, Sight, SightLat, SightLon.
- Optional `VMapPaths` worksheet starts with PathID, PathTitle, Order, IsRouteNode, followed by those twelve columns and `SegmentColor`. Order is a nonnegative integer per path. SegmentColor is the outgoing segment's hexadecimal colour; the last node has no outgoing colour. Route nodes shape the line and have no detail panel. Their flag, order, segment colours and other nodes' information survive export. Older mobile exports without SegmentColor use the exact same desktop formula when rendered.
- XLSX ZIP/XML reader supports inline/shared/rich strings, sparse cells and cached numeric values. It does not calculate formulas or load encrypted workbooks. Invalid coordinates reject the import rather than placing points at a guessed position.
- Limits: 32 MB workbook, 64 MB per XML part, 50,000 data rows per map sheet, 250,000 shared strings. Empty maps with the correct headers are supported.
- Export copies the locations worksheet and embeds paths. It does not package images or areas. Files lacking standard VMap headers are rejected.

## Build and verify

`tools/Build-VMapAndroid.ps1` uses the installed JDK 17, Gradle 8.7, Android SDK 34/build tools 34.0.0 under its configurable `-AndroidTools` directory. The app has no external runtime libraries; Leaflet 1.9.4 is vendored with its licence. Gradle resolves the official Android build/lint tooling. The script builds a non-debuggable release, signs it, verifies its signature and prints its SHA-256 hash.

`tools/Test-VMapAndroid.ps1` runs workbook tests, 240 comparisons with the actual desktop colour functions, and the exporter/parser round-trip, producing disposable fixtures under `.sandbox/mobile-tests`. Node.js is needed for the colour parity checks. Build the exporter with `dotnet build src/VMap.MobileExport -c Release`; its command-line interface takes source and new destination paths. The round-trip checks node order, route flags, segment colours, information text, overwrite refusal and unchanged source hashes. Butler Buildings.xlsx was read successfully as 80 pins; it was not modified.

The release signing material is in `.sandbox/mobile/signing` (ignored by Git). **Back up this entire folder privately before deleting or archiving the checkout.** It includes the release key, password and signing lineage used to permit upgrading the initial test installation without uninstalling it. Never distribute that folder with the APK. Later builds reuse it automatically; increase versionCode for later releases. Android key rotation is implemented using the official [apksigner workflow](https://developer.android.com/tools/apksigner).

The signed, non-debuggable release (versionCode 2) was installed on the OPPO as an update without uninstalling the initial development build. The installed APK was pulled back and its SHA-256 matched the delivered APK. Phone checks verified: actual Android file-picker import of the downloaded 80-pin Butler Buildings copy and exported path fixtures; square map bounds of 1080 × 1080 pixels; independent lower-panel scrolling; pin and path-node information; year/score switching; green/red segments with route-node order; direct-image and webpage-metadata downloads; cached thumbnail reuse; and live GPS/network location (reported accuracy reached 7 m). Android's location log confirmed both providers were unregistered on backgrounding. No route movement/outdoor accuracy test was performed. The already-granted permission worked; denial and location-disabled cases were not exercised because the OPPO refused ADB permission resets.

Ten on-device instrumentation checks also passed for image metadata parsing, URL extraction, no-image cases, 2400 × 1600 to 320 × 213 decoding, invalid images, and cache count/byte limits. They made no network requests. Android lint reported no issues; the existing desktop test executable passed all 150 tests.
