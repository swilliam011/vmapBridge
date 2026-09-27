# Direct local VMap connector

The connector reads and changes the **running application**. Its stdio process has no spreadsheet library or project-file editing code. Calls cross a Windows named pipe, run on VMap's UI dispatcher, and use the current project, ID allocator, ProjectService saves, editor refresh, and map-message bridge. Live reload remains available for outside edits.

## Local setup

Requires the same Windows account for VMap and the MCP process, plus the installed .NET 10 runtime/SDK. From this checkout:

```powershell
dotnet build VMap.slnx
./tools/Connect-VMapCodex.ps1
./tools/Start-VMapBridge.ps1
./tools/Test-VMapBridge.ps1
```

The launch script opens the built app visibly with `--bridge desktop`. Open your desired map in that window, or use the create/open tools. The ordinary pre-existing desktop shortcut still launches the old build and does not enable this bridge. Nothing replaces that shortcut or the source checkout's executable.

The connection script registers `vmap` using `codex mcp add`. It refuses an existing entry. Inspect with `codex mcp get vmap`; remove with `codex mcp remove vmap`. After registration, restart the MCP server in Codex settings (or restart Codex and open a new chat). Registration does **not** inject tools into an already running chat.

`Test-VMapBridge.ps1` is a read-only smoke check through the actual stdio process; it prints the connected app's state and errors if no matching app is running.

Equivalent configuration in the user's Codex `config.toml` (paths for this worktree):

```toml
[mcp_servers.vmap]
command = 'C:\Users\swill\.codex\worktrees\218b\VMap\src\VMap.Mcp\bin\Debug\net10.0-windows\VMap.Mcp.exe'
args = ['--endpoint', 'desktop']
```

Keep this checkout and build output while registered, or rebuild elsewhere and update the command. No hosted service, API key, browser endpoint, or inbound HTTP port is required. Closing the bridge-enabled VMap window disables application access; the stdio tool catalog can still load and reports transport errors when the app is absent.

For multiple app instances, use different explicit endpoint names in both launch and connector arguments. An endpoint has one server owner. `vmap_state` returns a process ID and random instance ID; every project opening receives a new opaque project token, including reopening the same file. Never guess a target from a filename alone.

## Implemented surface

| Tool | Behavior |
|---|---|
| `vmap_state` | Current instance, project path/token/revision, selection, counts, busy/dirty/pending-save flags, poisoned-store flags, map readiness and status. |
| `vmap_list` | Read pins, areas, path summaries, or path nodes; offset/limit pagination, maximum 100 per page. |
| `vmap_get` | Read one exact pin, area, path (including its ordered nodes), or path node. Reject ambiguous duplicate IDs. |
| `vmap_create_project` | Create and open a new local XLSX using VMap's format; requires an existing parent folder and refuses existing workbook/sidecar. |
| `vmap_open_project` | Open an existing local project through the application's loader. |
| `vmap_create_pin` | Allocate an ID, apply supplied fields, save using the app, refresh list/map. Does not change selection. |
| `vmap_update_pin` | Patch supplied fields of an explicit string ID; preserve all omitted fields. Refresh selected editor if applicable. |
| `vmap_create_area` | Create normal or TL square area with app ID. Bottom-right anchor, default 200 m, optional size and TL flag. |
| `vmap_select` | Select/focus pin, area or path node; selecting a path selects its first node. Re-focusing the existing selection works. |
| `vmap_attach_pin_image` | Attach a local file or direct HTTP/HTTPS image URL to an explicit pin. Refuses existing images; uses the app's decode, square crop, image storage and refresh pipeline. |
| `vmap_get_pin_image` | Read a pin's active image paths, displayed file, byte sizes and SHA-256 digests, plus current project state/revision. |

Pin fields: title, year, latitude, longitude, description, info, search, score, sight, sightLat, sightLon. IDs are always strings. Title/latitude/longitude are required on creation; omitted fields on updates stay unchanged. Empty strings clear text fields. Null, unknown fields, out-of-range/non-finite coordinates and duplicate JSON keys are rejected before editing. IDs and route-node status cannot be patched.

Start with `vmap_state`. Every other tool requires its `projectToken`; every modifying tool additionally requires a fresh `expectedRevision` and a UUID `requestId`. Read results include state/revision. A successful write returns `data.application` and `data.map` separately.

### Attaching images (connector 0.2)

Call `vmap_attach_pin_image` with `id`, `sourceKind` (`file` or `url`), and `source`, alongside the normal projectToken/expectedRevision/requestId. `file` requires an existing absolute local path; `url` requires a direct HTTP/HTTPS image URL without embedded credentials. A search page or HTML page is not an image. The source is decoded and cropped to a centered square using the existing application behavior; attachment does not change pin fields or selection.

This tool only fills an empty image slot. It refuses an existing image rather than replacing it or adding an invisible second image. Ambiguous/sanitized/case-colliding image IDs are refused. After asynchronous input loading it rechecks the captured project/pin, revision, clean editor, pending saves, busy state and existing image slot. Storage uses a staged non-overwriting file move and does not move existing images to `_deleted`. UI drop/paste replacement behavior remains unchanged.

Image responses use `data.imageSaved`, `savedFile`, `image` and `refresh`, rather than the ordinary application/map pair. `refresh.completed`, `thumbnailPresent`, `targetStillSelected` and `selectedPanelHasImage` describe application cache/panel state; they are not screenshot or map-render acknowledgement. A refresh failure can return `imageSaved: true`. Use `vmap_get_pin_image` to verify the active path and stored bytes' SHA-256 digest; `files: []` means no active image. Image file names, lengths and write timestamps now participate in the project revision. Stored image state is scanned again rather than trusting a stale index.

Stable request replay applies to images too. After a timeout or disconnected client, retry with the same ID and arguments, or inspect image state; do not blindly issue another attachment. Existing downloader timing/format limitations still apply. Direct HTTP was exercised with a local image fixture; HTTPS uses the same application downloader. There is no search, webpage extraction, batch image retrieval, replacement or image deletion tool. Restart/reload the Codex MCP connection to discover the two added tools; the registered command remains unchanged.

### Results, concurrency and retries

- `application.applied` confirms the application operation was applied. `application.saved` is true/false for a save and null for selection. A successful open reports that the loaded project already exists on disk.
- `map.acknowledged` means the map page answered a command barrier after the refresh and the application project/revision remained current. Its observed marker coordinates, counts and selection are included. It **does not** prove completed tiles, a rendered screenshot, or that the user has seen the result. The snapshot records the application state before waiting for the page.
- Requests are serialized and dispatched to the UI thread. Busy loading/export/fetch/dialog/live-reload states refuse operations (state inspection still works). Project loads cannot overlap. Dirty editor or pending saves refuse remote mutations instead of silently autosaving unrelated work.
- The revision hashes the current project data and session identity, so both GUI and live-reloaded edits invalidate stale writes. It is a whole-project check, not a per-field merge. Existing changed-on-disk save guards still apply if the disk changed before live reload observed it.
- `save_failed` can mean **applied in memory but not saved**. VMap keeps its existing pending-save semantics. Inspect state and resolve the save in the app; do not assume failure means no edit.
- Retry an uncertain response with the **same requestId and identical arguments**. The app replays the original receipt across MCP reconnects, even if the project has since switched. Reusing that ID for different arguments fails. An old failure receipt remains a failure after a later manual save; read current state to determine recovery.
- Receipts last for the app session and are never evicted. New writes stop at 1,000 receipts. Restarting the app changes the instance/project token, rejecting old requests. Do not create a fresh request ID after an uncertain create unless current state confirms the intended outcome.
- The pipe uses current-user-only access and explicit endpoints. It is a local integration for the user's trusted processes, not isolation from other software running as that user. IPC messages are bounded to 1 MiB. Large pages/paths may require smaller reads; large single-item reads have no chunking yet. The adapter has a 30-second call deadline; a timeout is an uncertain write outcome, never proof of cancellation.

## Functionality assessed and extension route

| Application workflow | Bridge status / extension boundary |
|---|---|
| Projects, atomic saves/backups, live reload | Reused. Open/create are explicit; busy and unsaved guards precede them. |
| Pins and their editor fields | Read/create/update/select/focus implemented. Delete and bulk mutation intentionally absent. |
| Normal/TL areas | Read/create/select implemented. Existing bottom-right/corner-offset geometry preserved. Corner editing, resizing existing areas and deletion remain UI operations. TL image aggregation stays derived. |
| Paths/content stops/route nodes | Read ordered structure and select/focus implemented. Creation, insertion, endpoint extension, copy/paste and deletion remain UI operations. Future operations must preserve non-forking chains, fresh IDs, copied images and two-node deletion rules. |
| Image files/URLs, drag/drop/paste and derived grids | Explicit pin attachment and readable image state implemented. UI drop/paste retained; no MCP replacement/delete or area-image attachment. Derived grid behavior remains with the existing UI. |
| Fetch Image / Fetch All | UI only. Existing DuckDuckGo screenshot/crop pipeline, cancellation and looked-at tracking; not original-image search/download. |
| CSV import and clipboard append | UI only. Future API should use parser and application allocation rules with explicit project/append semantics. |
| Word export, auto/manual map capture | UI only. Requires a separate long-running operation with export locking, progress/cancellation, map restoration, route-node exclusion and TL/orphan-page rules. |
| Area Search / Overpass | UI only. Future explicit query/results/append operations should retain conversion and deduplication rules. |
| Prompt Builder | UI only; it generates prompts and has no integrated AI backend. |
| Basemap/camera/screenshot | Existing UI retained. Focus is exposed; arbitrary page JavaScript and generic command forwarding are not. |

Extend `ToolCatalog`, schema validation and the application operation boundary rather than adding a second file writer. Transport and MCP catalog are separate from WPF. The minimal stdio adapter implements initialization, ping, tools/list and tools/call; there are no push subscriptions, resources, batch tools or remote transport in this version. Two-way observation is by reading current app state, not events.

## Repeatable verification

```powershell
dotnet build VMap.slnx
dotnet test --solution VMap.slnx --no-build
# Run from repository root; creates a unique disposable project under --out.
./src/VMap/bin/Debug/net10.0-windows/VMap.exe --selftest m14-bridge --bridge integration-test --out .sandbox/m14-bridge
```

The integration scenario launches the actual MCP executable, negotiates MCP, calls its tools, and verifies the running app, map-page state and persisted files. It deliberately corrupts its **disposable** area store for the final refusal test. Do not use that scenario's final project as a real map. Existing selftests `m3-edit` and `m13-live` use independent copies of frozen fixtures.

Protocol/setup references: [official Codex MCP configuration](https://learn.chatgpt.com/docs/extend/mcp?surface=cli), [MCP stdio transport](https://modelcontextprotocol.io/specification/2025-11-25/basic/transports), [MCP tools](https://modelcontextprotocol.io/specification/2025-11-25/server/tools).

## Verified on 27 September 2026

- Debug solution build: zero warnings/errors.
- Unit tests: 149 passed, zero failed/skipped (frozen CH/TH fixtures copied read-only from the source checkout into this worktree).
- `m14-bridge`: 31/31 passed; report `.sandbox/m14-bridge-final/report.json`.
- Existing `m13-live`: 8/8 passed; report `.sandbox/bridge-regression-live/report/report.json`.
- Existing `m3-edit`: 20/20 passed; report `.sandbox/bridge-regression-edit/report/report.json`.
- Actual `desktop` endpoint: registered in Codex, then connected to a normal visible VMap instance. Two pins were created and selected through MCP in `.sandbox/bridge-demo-20260927-110128/BridgeDemo.xlsx`. Receipts are beside that file. Saved state and map acknowledgement were confirmed separately. The selftest screenshot was captured before basemap tiles were complete and is not used as proof of visual completion.
- Source checkout was clean at matching base `f384a25` (live reload included). The user's Desktop test map and its sidecar were never opened, edited or copied by this work.

### Image capability verification (same date, follow-up)

- Build: zero warnings/errors. Unit tests: **150/150**, no skips.
- New `m15-bridge-images`: **13/13** through real MCP, including local files, direct HTTP, selected/unselected targets, selection changes during download, dirty-editor recheck, crop, digest read-back, duplicate replay and existing-image refusal. Report `.sandbox/m15-images/report.json`.
- Full bridge regression: **31/31**, report `.sandbox/m14-after-images/report.json`.
- Existing UI images regression: **13/13**, report `.sandbox/image-bridge-ui-final/report/report.json`; covers drop, URL target binding, paste, replacement, deletion, fetch and stop behavior. The initial attempt used relative paths unsupported by that scenario; rerun on a fresh fixture with absolute paths passed.
- Butler Buildings was confirmed clean, closed normally, and reopened in the updated app with **80 pins and selection 76**, clean editor and no pending saves. Its workbook and existing sidecar backup matched pre-restart hashes. No images were attached to the real project. Restore/version/tool-list receipt: `.sandbox/restored-butler-image-bridge.json`.
- `C:\Users\swill\Desktop\test\NewMap.xlsx` was already absent at the supplied path at the start of this follow-up; no such file or sidecar was created or modified.
