// Pins, areas, paths, sight circle, context menus and selection styling — ported from
// videoMap's map.html (map:146-917). The rendering is unchanged. What differs:
//   * messages go through vmap.post with IDs rather than whole items (docs §5.2);
//   * the C# side is the selection authority: it answers every gesture with setSelection;
//   * redraws and icon rebuilds are deferred while a pin or corner is pressed or dragged
//     (setIcon mid-press kills a Leaflet drag — the old code worked hard to avoid it);
//   * menu text uses textContent, the menu is clamped to the viewport and hides on
//     Esc / pan / zoom; line menus report which segment was clicked (segIndex).
(function () {
    'use strict';
    var vmap = window.vmap;
    var menu = document.getElementById('custom-menu');

    var markers = [], markersById = {}, sightCircle = null;
    var areasById = {}, selectedAreaId = null;
    var pathsById = {}, pathOrder = [], selectedPathId = null, ringNodeId = null;
    var pastePinAvailable = false;
    var lastPins = { mode: 'score', minYear: 0, maxYear: 0 };

    // Export mode (docs §5.3, §5.5): no gesture selects, drags or opens a menu.
    var exportMode = false, shield = null;

    // ── Press/drag guard ────────────────────────────────────────────────────
    var pressed = false;       // a path pin or area corner is held down or dragging
    var deferred = [];         // host commands waiting for the release
    function whenReleased(fn) { if (pressed) deferred.push(fn); else fn(); }
    function release() {
        if (!pressed) return;
        pressed = false;
        var q = deferred; deferred = [];
        q.forEach(function (fn) { try { fn(); } catch (e) { vmap.post('JS_ERROR', { message: String(e && e.message || e) }); } });
    }
    document.addEventListener('mouseup', function () { setTimeout(release, 0); }, true);

    // ── Menu (D-09) ─────────────────────────────────────────────────────────
    function hideMenu() { menu.style.display = 'none'; }
    function showMenu(x, y, items) {
        menu.innerHTML = '';
        items.forEach(function (item) {
            var d = document.createElement('div');
            d.className = 'menu-item';
            d.textContent = item.label;
            d.onclick = function (ev) { ev.stopPropagation(); hideMenu(); item.action(); };
            menu.appendChild(d);
        });
        menu.style.display = 'block';
        var w = menu.offsetWidth, h = menu.offsetHeight;
        menu.style.left = Math.max(0, Math.min(x, window.innerWidth - w - 2)) + 'px';
        menu.style.top = Math.max(0, Math.min(y, window.innerHeight - h - 2)) + 'px';
    }
    document.body.addEventListener('click', hideMenu);
    document.addEventListener('keydown', function (e) { if (e.key === 'Escape') hideMenu(); });
    map.on('movestart zoomstart', hideMenu);

    function gps(e) { return { label: 'Get GPS', action: function () { vmap.post('GET_GPS', { lat: e.latlng.lat, lng: e.latlng.lng }); } }; }
    function createItems(e) {
        var at = { lat: e.latlng.lat, lng: e.latlng.lng };
        return [
            { label: 'New Item here', action: function () { vmap.post('NEW_ITEM', at); } },
            { label: 'Create Area', action: function () { vmap.post('CREATE_AREA', at); } },
            { label: 'Create TL Area', action: function () { vmap.post('CREATE_TL_AREA', at); } },
            { label: 'New Path', action: function () { vmap.post('CREATE_PATH', at); } }
        ];
    }

    map.on('contextmenu', function (e) {
        if (exportMode) return;
        showMenu(e.originalEvent.pageX, e.originalEvent.pageY, createItems(e).concat([gps(e)]));
    });

    // The Delete key reaches the page, not WPF, while the map has focus: relay it.
    document.addEventListener('keydown', function (e) {
        if (e.key !== 'Delete' || exportMode) return;
        var t = e.target;
        if (t && (t.tagName === 'INPUT' || t.tagName === 'TEXTAREA' || t.isContentEditable)) return;
        vmap.post('DELETE_SELECTED', {});
    });

    // ── Colours ─────────────────────────────────────────────────────────────
    function scoreRamp(s) {
        s = Math.min(Math.max(s, 1), 10);
        var ratio = (s - 1) / 9;
        return 'rgb(' + Math.round(112 + (255 - 112) * ratio) + ',' + Math.round(94 + (215 - 94) * ratio) + ',' + Math.round(82 + (0 - 82) * ratio) + ')';
    }
    function getColor(item, mode, minYear, maxYear) {
        if (mode === 'score') {
            if (!item.Score || item.Score == '') return '#808080';
            var s = parseFloat(item.Score);
            if (isNaN(s)) return '#808080';   // videoMap drew these black (an invalid rgb(NaN,...))
            return scoreRamp(s);
        }
        var y = parseInt(item.Year);
        if (isNaN(y)) return '#808080';
        var range = maxYear - minYear;
        var ratio = range <= 0 ? 1 : (y - minYear) / range;
        var v = Math.round(ratio * 255);
        return 'rgb(' + v + ',' + v + ',' + v + ')';
    }
    function areaColor(score) {
        var s = parseFloat(score);
        if (isNaN(s)) s = 1;
        return scoreRamp(s);
    }

    // ── Selection styling ───────────────────────────────────────────────────
    function resetMarkerRings() { markers.forEach(function (mk) { mk.setStyle({ weight: 1.5, color: '#333' }); }); }

    function highlightMarker(id) {
        var m = markersById[id];
        if (!m) return;
        clearAreaHighlight();
        clearPathHighlight();
        resetMarkerRings();
        m.setStyle({ weight: 4, color: '#000' });
        m.bringToFront();
    }

    function selectMarker(id) {
        var m = markersById[id];
        if (!m) return;
        map.setView(m.getLatLng(), Math.max(map.getZoom(), 6), { animate: true });
        highlightMarker(id);
    }

    function clearSelectionStyles() {
        resetMarkerRings();
        clearAreaHighlight();
        clearPathHighlight();
    }

    // ── Sight ───────────────────────────────────────────────────────────────
    // Absent only when BOTH values are 0 or either is not a number (videoMap also
    // skipped a sight on the equator or the prime meridian).
    function showSight(lat, lng) {
        if (sightCircle) { map.removeLayer(sightCircle); sightCircle = null; }
        if (typeof lat !== 'number' || typeof lng !== 'number' || isNaN(lat) || isNaN(lng) || (lat === 0 && lng === 0)) return;
        sightCircle = L.circle([lat, lng], { radius: 50, color: '#f1c40f', fillColor: '#f1c40f', fillOpacity: 0.5, weight: 2, pane: 'sightsPane' }).addTo(map);
    }

    // ── Pins ────────────────────────────────────────────────────────────────
    function addMarkers(data, mode, minYear, maxYear, fit) {
        markers.forEach(function (m) { map.removeLayer(m); });
        markers = []; markersById = {};
        lastPins = { mode: mode, minYear: minYear, maxYear: maxYear };
        data.forEach(function (item) {
            var marker = L.circleMarker([item.Latitude, item.Longitude], { radius: 10, fillColor: getColor(item, mode, minYear, maxYear), color: '#333', weight: 1.5, fillOpacity: 1 }).addTo(map);
            var selectThis = function () { highlightMarker(item.ID); vmap.post('SELECT', { id: item.ID }); };
            // Select on press, as path pins do; a plain click re-asserts (a no-op in C#).
            marker.on('mousedown', function (e) { if (exportMode) return; L.DomEvent.stopPropagation(e); selectThis(); });
            marker.on('click', function (e) { if (exportMode) return; L.DomEvent.stopPropagation(e); selectThis(); });
            marker.on('contextmenu', function (e) {
                if (exportMode) return;
                L.DomEvent.stopPropagation(e);
                showMenu(e.originalEvent.pageX, e.originalEvent.pageY, [
                    { label: 'Open in Google Maps', action: function () { vmap.post('OPEN_GOOGLE', { kind: 'pin', id: item.ID }); } },
                    gps(e)
                ]);
            });
            marker._vmapId = item.ID;
            markers.push(marker);
            if (!(item.ID in markersById)) markersById[item.ID] = marker;
        });
        // Fit the pins only; one pin no longer zooms to 22 (maxZoom 18).
        if (fit && markers.length > 0) map.fitBounds(new L.featureGroup(markers).getBounds(), { padding: [50, 50], maxZoom: 18 });
    }

    // ── Areas ───────────────────────────────────────────────────────────────
    function clearAreaHighlight() {
        Object.keys(areasById).forEach(function (k) {
            var a = areasById[k];
            a.polygon.setStyle({ weight: 2, color: a.baseColor, fillOpacity: 0.5, opacity: 0.5 });
            setAreaPinsActive(a, false);
        });
        selectedAreaId = null;
    }

    function setAreaPinsActive(a, active) {
        a.markers.forEach(function (m) {
            if (active) {
                if (!map.hasLayer(m)) m.addTo(map);
                if (m.dragging && !exportMode) m.dragging.enable();
            } else {
                if (m.dragging) m.dragging.disable();
                if (map.hasLayer(m)) map.removeLayer(m);
            }
        });
    }

    function highlightArea(id) {
        var a = areasById[id];
        if (!a) return;
        resetMarkerRings();
        clearAreaHighlight();
        clearPathHighlight();
        a.polygon.setStyle({ weight: 4, color: '#000', opacity: 1, fillOpacity: 0.5 });
        a.polygon.bringToFront();
        setAreaPinsActive(a, true);
        selectedAreaId = id;
    }

    function cornersFromAnchor(brLat, brLng, offsets, sizeMeters) {
        if (offsets && offsets.tl && offsets.tr && offsets.bl) {
            return {
                tl: [brLat + offsets.tl.dLat, brLng + offsets.tl.dLng],
                tr: [brLat + offsets.tr.dLat, brLng + offsets.tr.dLng],
                bl: [brLat + offsets.bl.dLat, brLng + offsets.bl.dLng],
                br: [brLat, brLng]
            };
        }
        var dLat = sizeMeters / 111320.0;
        var cosLat = Math.cos(brLat * Math.PI / 180.0);
        if (Math.abs(cosLat) < 1e-6) cosLat = 1e-6;
        var dLng = sizeMeters / (111320.0 * cosLat);
        return { tl: [brLat + dLat, brLng - dLng], tr: [brLat + dLat, brLng], bl: [brLat, brLng - dLng], br: [brLat, brLng] };
    }

    function offsetsFromPins(a) {
        var br = a.markers[3].getLatLng(), tl = a.markers[0].getLatLng(), tr = a.markers[1].getLatLng(), bl = a.markers[2].getLatLng();
        return {
            tl: { dLat: tl.lat - br.lat, dLng: tl.lng - br.lng },
            tr: { dLat: tr.lat - br.lat, dLng: tr.lng - br.lng },
            bl: { dLat: bl.lat - br.lat, dLng: bl.lng - br.lng }
        };
    }

    function makeCornerIcon(isAnchor) {
        var bg = isAnchor ? '#000' : '#fff', bd = isAnchor ? '#fff' : '#333';
        return L.divIcon({
            className: 'area-corner',
            html: "<div style='width:12px;height:12px;background:" + bg + ";border:2px solid " + bd + ";box-shadow:0 0 2px rgba(0,0,0,0.6);'></div>",
            iconSize: [16, 16],
            iconAnchor: [8, 8]
        });
    }

    function redrawAreaPolygon(a) {
        a.polygon.setLatLngs([a.markers[0].getLatLng(), a.markers[1].getLatLng(), a.markers[3].getLatLng(), a.markers[2].getLatLng()]);
    }

    function addAreas(data) {
        Object.keys(areasById).forEach(function (k) {
            var a = areasById[k];
            if (a.polygon) map.removeLayer(a.polygon);
            a.markers.forEach(function (m) { if (map.hasLayer(m)) map.removeLayer(m); });
        });
        areasById = {};
        var keepSelected = selectedAreaId;
        selectedAreaId = null;

        data.forEach(function (area) {
            var size = parseFloat(area.SizeMeters);
            if (isNaN(size) || size <= 0) {
                // Legacy areas stored only a Score that drove a 100 m-per-point radius.
                var sc = parseFloat(area.Score); if (isNaN(sc) || sc <= 0) sc = 1;
                size = sc * 100;
            }
            var col = area.IsTL ? 'rgb(243,156,18)' : areaColor(area.Score);
            var c = cornersFromAnchor(area.Latitude, area.Longitude, area.Corners, size);
            var polygon = L.polygon([c.tl, c.tr, c.br, c.bl], { color: col, fillColor: col, fillOpacity: 0.5, opacity: 0.5, weight: 2, pane: 'areasPane' }).addTo(map);
            var a = { id: area.ID, size: size, polygon: polygon, markers: [], baseColor: col, isTL: !!area.IsTL };

            // Areas select by clicking the FILL, never the pins; right-click does not select.
            polygon.on('click', function (e) {
                if (exportMode) return;
                L.DomEvent.stopPropagation(e);
                highlightArea(area.ID);
                vmap.post('SELECT_AREA', { id: area.ID });
            });
            polygon.on('contextmenu', function (e) {
                if (exportMode) return;
                L.DomEvent.stopPropagation(e);
                // The polygon swallows the map's own right-click, so it offers the
                // create items too, anchored at the clicked point.
                showMenu(e.originalEvent.pageX, e.originalEvent.pageY, createItems(e).concat([
                    { label: 'Open in Google Maps', action: function () { vmap.post('OPEN_GOOGLE', { kind: 'area', id: area.ID }); } },
                    { label: 'Delete Area', action: function () { vmap.post('DELETE_AREA', { id: area.ID }); } },
                    gps(e)
                ]));
            });

            ['tl', 'tr', 'bl', 'br'].forEach(function (key) {
                var m = L.marker(c[key], { icon: makeCornerIcon(key === 'br'), draggable: !exportMode, pane: 'areasPane', zIndexOffset: 1000 });
                m._cornerKey = key;
                m.on('mousedown', function (ev) { if (exportMode) return; pressed = true; if (ev.originalEvent) L.DomEvent.stopPropagation(ev.originalEvent); });
                m.on('contextmenu', function (e) {
                    if (exportMode) return;
                    L.DomEvent.stopPropagation(e);
                    showMenu(e.originalEvent.pageX, e.originalEvent.pageY, [gps(e)]);
                });
                m.on('dragstart', function () { pressed = true; });
                m.on('drag', function () { redrawAreaPolygon(a); });
                m.on('dragend', function () {
                    redrawAreaPolygon(a);
                    var br = a.markers[3].getLatLng();
                    vmap.post('AREA_MOVED', { id: a.id, lat: br.lat, lng: br.lng, corners: offsetsFromPins(a) });
                    setTimeout(release, 0);
                });
                a.markers.push(m);
            });

            areasById[area.ID] = a;
        });

        if (keepSelected && areasById[keepSelected]) highlightArea(keepSelected);
    }

    // ── Paths ───────────────────────────────────────────────────────────────
    // Pin size and tint ramp with the node's Description+Info length relative to the
    // longest in the same path; route nodes are small solid black dots.
    function makePathPinIcon(selected, isEnd, ratio, isRoute) {
        if (isRoute) {
            var rsize = 9, rborder = selected ? '#fff' : '#000', rbw = selected ? 2 : 1;
            return L.divIcon({
                className: 'route-pin',
                html: "<div style='width:" + rsize + "px;height:" + rsize + "px;border-radius:50%;background:#000;border:" + rbw + "px solid " + rborder + ";box-shadow:0 0 3px rgba(0,0,0,0.6);'></div>",
                iconSize: [rsize + 6, rsize + 6],
                iconAnchor: [(rsize + 6) / 2, (rsize + 6) / 2]
            });
        }
        var r0 = parseFloat(ratio);
        if (isNaN(r0)) r0 = 0;
        ratio = Math.sqrt(Math.min(Math.max(r0, 0), 1));   // concave: a short description already counts
        var size = Math.round((isEnd ? 16 : 14) * (1 + ratio));
        var fill = 'rgb(' + Math.round(255 + (211 - 255) * ratio) + ',' + Math.round(255 + (84 - 255) * ratio) + ',' + Math.round(255 + (0 - 255) * ratio) + ')';
        var border = selected ? '#000' : '#555', bw = selected ? 3 : 2;
        return L.divIcon({
            className: 'path-pin',
            html: "<div style='width:" + size + "px;height:" + size + "px;border-radius:50%;background:" + fill + ";border:" + bw + "px solid " + border + ";box-shadow:0 0 3px rgba(0,0,0,0.6);'></div>",
            iconSize: [size + 8, size + 8],
            iconAnchor: [(size + 8) / 2, (size + 8) / 2]
        });
    }

    // Segment colours run green (first) -> yellow -> red (last); one segment is yellow.
    function spectrumColor(t) {
        if (t < 0) t = 0; if (t > 1) t = 1;
        var r, g;
        if (t < 0.5) { r = Math.round(510 * t); g = 255; } else { r = 255; g = Math.round(510 * (1 - t)); }
        function hex(v) { v = Math.max(0, Math.min(255, v)); return ('0' + v.toString(16)).slice(-2); }
        return '#' + hex(r) + hex(g) + '00';
    }
    function segmentColor(i, segCount) { return spectrumColor(segCount <= 1 ? 0.5 : i / (segCount - 1)); }

    function redrawPathLines(p) {
        var pts = p.markers.map(function (m) { return m.getLatLng(); });
        for (var i = 0; i < p.lines.length; i++) {
            var seg = [pts[i], pts[i + 1]];
            p.lines[i].setLatLngs(seg);
            if (p.outlines[i]) p.outlines[i].setLatLngs(seg);
        }
    }

    // Path pins stay on the map and draggable at all times (except in export mode), so a
    // press-drag works on a not-yet-selected path (the press selects it first).
    function setPathPinsActive(p) {
        p.markers.forEach(function (m) {
            if (!map.hasLayer(m)) m.addTo(map);
            if (m.dragging && !exportMode) m.dragging.enable();
        });
    }

    function clearPathHighlight() {
        Object.keys(pathsById).forEach(function (k) {
            var p = pathsById[k];
            p.lines.forEach(function (l) { l.setStyle({ weight: 6, color: l._segColor, opacity: 0.9 }); });
            p.outlines.forEach(function (o) { o.setStyle({ weight: 12, color: '#000', opacity: 1 }); });
            if (p.ringNodeId) { p.ringNodeId = null; restylePathPins(p, null); }
        });
        selectedPathId = null;
        ringNodeId = null;
    }

    function restylePathPins(p, selectedNodeId) {
        for (var i = 0; i < p.markers.length; i++) {
            var m = p.markers[i];
            var isEnd = (i === 0 || i === p.markers.length - 1);
            m.setIcon(makePathPinIcon(m._nodeId === selectedNodeId, isEnd, m._ratio, m._isRoute));
        }
        p.ringNodeId = selectedNodeId;
    }

    function emphasizePath(p) {
        p.outlines.forEach(function (o) { o.setStyle({ weight: 15, color: '#000', opacity: 1 }); });
        p.lines.forEach(function (l) { l.setStyle({ weight: 9, color: l._segColor, opacity: 1 }); });
    }

    function highlightPath(pathId, selectedNodeId) {
        resetMarkerRings();
        clearAreaHighlight();
        clearPathHighlight();
        var p = pathsById[pathId];
        if (!p) return;
        emphasizePath(p);
        selectedPathId = pathId;
        setPathPinsActive(p);
        restylePathPins(p, selectedNodeId);
        ringNodeId = selectedNodeId;
        orderPathLayers();
    }

    // Paint order inside the shared SVG: outline0, line0, outline1, line1, ... with
    // the selected path last, so every line keeps its own black border.
    function orderPathLayers() {
        function front(p) {
            for (var i = 0; i < p.outlines.length; i++) {
                if (p.outlines[i]) p.outlines[i].bringToFront();
                if (p.lines[i]) p.lines[i].bringToFront();
            }
        }
        pathOrder.forEach(function (id) { var p = pathsById[id]; if (p && p.id !== selectedPathId) front(p); });
        if (selectedPathId && pathsById[selectedPathId]) front(pathsById[selectedPathId]);
    }

    function addPaths(data) {
        Object.keys(pathsById).forEach(function (k) {
            var p = pathsById[k];
            p.lines.forEach(function (l) { if (map.hasLayer(l)) map.removeLayer(l); });
            p.outlines.forEach(function (o) { if (map.hasLayer(o)) map.removeLayer(o); });
            p.markers.forEach(function (m) { if (map.hasLayer(m)) map.removeLayer(m); });
        });
        pathsById = {};
        pathOrder = [];
        var keepPath = selectedPathId, keepNode = ringNodeId;
        selectedPathId = null;
        ringNodeId = null;

        data.forEach(function (path) {
            var nodes = path.Nodes || [];
            var latlngs = nodes.map(function (n) { return [n.Latitude, n.Longitude]; });
            function descLen(n) { return (n.Description ? ('' + n.Description).length : 0) + (n.Info ? ('' + n.Info).length : 0); }
            var maxDescLen = 0;
            nodes.forEach(function (n) { var l = descLen(n); if (l > maxDescLen) maxDescLen = l; });

            var segCount = Math.max(latlngs.length - 1, 0);
            var p = { id: path.ID, lines: [], outlines: [], markers: [], ringNodeId: null };
            pathOrder.push(p.id);

            function attachLineHandlers(line, segIndex) {
                line.on('click', function (e) {
                    if (exportMode) return;
                    L.DomEvent.stopPropagation(e);
                    highlightPath(path.ID, null);
                    vmap.post('SELECT_PATH', { pathId: path.ID, nodeId: null });
                });
                line.on('contextmenu', function (e) {
                    if (exportMode) return;
                    L.DomEvent.stopPropagation(e);
                    var at = { pathId: path.ID, lat: e.latlng.lat, lng: e.latlng.lng, segIndex: segIndex };
                    var items = [
                        { label: 'Insert Pin', action: function () { vmap.post('INSERT_PATH_NODE', at); } },
                        { label: 'Add Route Node', action: function () { vmap.post('INSERT_ROUTE_NODE', at); } }
                    ];
                    if (pastePinAvailable) items.push({ label: 'Paste Pin', action: function () { vmap.post('PASTE_PATH_NODE', at); } });
                    items.push({ label: 'Delete Path', action: function () { vmap.post('DELETE_PATH', { pathId: path.ID }); } });
                    items.push(gps(e));
                    showMenu(e.originalEvent.pageX, e.originalEvent.pageY, items);
                });
            }

            for (var si = 0; si < segCount; si++) {
                var seg = [latlngs[si], latlngs[si + 1]];
                var segCol = segmentColor(si, segCount);
                var outline = L.polyline(seg, { color: '#000', weight: 12, opacity: 1, interactive: false, pane: 'pathLinesPane' }).addTo(map);
                var line = L.polyline(seg, { color: segCol, weight: 6, opacity: 0.9, pane: 'pathLinesPane' }).addTo(map);
                line._segColor = segCol;
                attachLineHandlers(line, si);
                p.outlines.push(outline);
                p.lines.push(line);
            }

            nodes.forEach(function (node, idx) {
                var isEnd = (idx === 0 || idx === nodes.length - 1);
                var ratio = (maxDescLen > 0) ? (descLen(node) / maxDescLen) : 0;
                var m = L.marker([node.Latitude, node.Longitude], { icon: makePathPinIcon(false, isEnd, ratio, !!node.IsRouteNode), draggable: !exportMode, pane: 'pathPinsPane', zIndexOffset: 1000 });
                m._nodeId = node.ID;
                m._pathId = path.ID;
                m._ratio = ratio;
                m._isRoute = !!node.IsRouteNode;

                // Drag-safe emphasis: no setIcon here (it would kill the drag starting now).
                function emphasizeNoRebuild() {
                    if (selectedPathId === path.ID) return;
                    resetMarkerRings();
                    clearAreaHighlight();
                    clearPathHighlight();
                    emphasizePath(p);
                    selectedPathId = path.ID;
                    orderPathLayers();
                }

                var dragged = false;
                // Selects on press, including a right-button press (as videoMap).
                m.on('mousedown', function () {
                    if (exportMode) return;
                    pressed = true;
                    dragged = false;
                    emphasizeNoRebuild();
                    vmap.post('SELECT_PATH', { pathId: path.ID, nodeId: node.ID });
                });
                m.on('click', function (e) {
                    if (exportMode) return;
                    L.DomEvent.stopPropagation(e);
                    if (dragged) return;
                    if (selectedPathId === path.ID) { restylePathPins(p, node.ID); ringNodeId = node.ID; }
                });
                m.on('dragstart', function () { dragged = true; pressed = true; });
                m.on('drag', function () { redrawPathLines(p); });
                m.on('dragend', function () {
                    redrawPathLines(p);
                    var ll = m.getLatLng();
                    if (selectedPathId === path.ID) { restylePathPins(p, node.ID); ringNodeId = node.ID; }
                    vmap.post('PATH_NODE_MOVED', { pathId: path.ID, nodeId: node.ID, lat: ll.lat, lng: ll.lng });
                    setTimeout(function () { dragged = false; release(); }, 0);
                });
                m.on('contextmenu', function (e) {
                    if (exportMode) return;
                    L.DomEvent.stopPropagation(e);
                    var items = [];
                    if (selectedPathId === path.ID) {
                        var curIdx = p.markers.indexOf(m);
                        if (curIdx === 0 || curIdx === p.markers.length - 1) {
                            items.push({ label: 'Extend Path', action: function () { vmap.post('EXTEND_PATH', { pathId: path.ID, nodeId: node.ID }); } });
                        }
                        items.push({ label: 'Delete Pin', action: function () { vmap.post('DELETE_PATH_NODE', { pathId: path.ID, nodeId: node.ID }); } });
                    }
                    items.push(gps(e));
                    showMenu(e.originalEvent.pageX, e.originalEvent.pageY, items);
                });
                p.markers.push(m);
            });

            pathsById[path.ID] = p;
            setPathPinsActive(p);
        });

        if (keepPath && pathsById[keepPath]) highlightPath(keepPath, keepNode);
        orderPathLayers();
    }

    // ── Host commands (docs §5.3) ───────────────────────────────────────────
    vmap.on('setPins', function (a) {
        addMarkers(a.pins || [], a.mode || 'score', a.minYear || 0, a.maxYear || 0, !!a.fit);
        return { count: markers.length };
    });
    vmap.on('setAreas', function (a) { whenReleased(function () { addAreas(a.areas || []); }); return true; });
    vmap.on('setPaths', function (a) { whenReleased(function () { addPaths(a.paths || []); }); return true; });
    vmap.on('setSelection', function (a) {
        whenReleased(function () {
            switch (a.kind) {
                case 'pin': if (a.recenter) selectMarker(a.id); else highlightMarker(a.id); break;
                case 'area': highlightArea(a.id); break;
                case 'path': highlightPath(a.pathId, a.nodeId || null); break;
                default: clearSelectionStyles(); break;
            }
        });
        return true;
    });
    vmap.on('showSight', function (a) { showSight(a.lat, a.lng); return true; });

    // Export mode (docs §5.3): the sight circle and any menu must not appear in captures,
    // and in automated captures nothing the user does may move or select anything. A
    // transparent shield over the map takes every pointer event (it is invisible in the
    // screenshot). Manual snips (allowPanZoom) keep pan and zoom; every gesture handler
    // above returns early and the pin/corner drags are switched off.
    vmap.isExporting = function () { return exportMode; };

    // Path pins and area corners. A corner not yet on the map has no .dragging, so its
    // option is set instead (Leaflet reads it when the marker is added).
    function draggables() {
        var list = [];
        Object.keys(pathsById).forEach(function (k) { list = list.concat(pathsById[k].markers); });
        Object.keys(areasById).forEach(function (k) { list = list.concat(areasById[k].markers); });
        return list;
    }
    function setDragging(on) {
        draggables().forEach(function (m) {
            m.options.draggable = on;
            if (m.dragging) { if (on) m.dragging.enable(); else m.dragging.disable(); }
        });
    }
    function draggableCount() {
        return draggables().filter(function (m) { return m.dragging ? m.dragging.enabled() : !!m.options.draggable; }).length;
    }
    vmap.on('setExportMode', function (a) {
        exportMode = !!a.on;
        hideMenu();
        if (exportMode) {
            if (sightCircle) { map.removeLayer(sightCircle); sightCircle = null; }
            if (!a.allowPanZoom && !shield) {
                shield = document.createElement('div');
                shield.id = 'export-shield';
                shield.style.cssText = 'position:absolute;left:0;top:0;right:0;bottom:0;z-index:15000;background:transparent;';
                ['mousedown', 'mouseup', 'click', 'dblclick', 'contextmenu', 'wheel'].forEach(function (t) {
                    shield.addEventListener(t, function (e) { e.preventDefault(); e.stopPropagation(); }, true);
                });
                document.body.appendChild(shield);
            }
            if (!a.allowPanZoom) map.keyboard.disable();
        } else {
            if (shield) { shield.remove(); shield = null; }
            map.keyboard.enable();
        }
        setDragging(!exportMode);
        if (vmap.basemap) vmap.basemap.showPicker(!exportMode);   // the layers control stays out of captures
        return true;
    });

    // Tests: point-in-area against the polygon as DRAWN (ray casting, x = lng, y = lat).
    vmap.on('areaContains', function (a) {
        var ar = areasById[a.id];
        if (!ar) return null;
        var poly = ar.polygon.getLatLngs()[0];
        return (a.points || []).map(function (pt) {
            var inside = false;
            for (var i = 0, j = poly.length - 1; i < poly.length; j = i++) {
                var yi = poly[i].lat, xi = poly[i].lng, yj = poly[j].lat, xj = poly[j].lng;
                if (((yi > pt.lat) !== (yj > pt.lat)) && (pt.lng < (xj - xi) * (pt.lat - yi) / (yj - yi) + xi)) inside = !inside;
            }
            return inside;
        });
    });
    vmap.on('setPastePinAvailable', function (a) { pastePinAvailable = !!a.available; return true; });

    // Test and diagnostics view of what is drawn.
    vmap.mapState = function () {
        var nodes = 0;
        Object.keys(pathsById).forEach(function (k) { nodes += pathsById[k].markers.length; });
        var ringPin = null;
        markers.forEach(function (m) { if (m.options.weight === 4) ringPin = m._vmapId; });
        var firstPin = markers.length ? markers[0].getLatLng() : null;
        return {
            pins: markers.length,
            areas: Object.keys(areasById).length,
            paths: pathOrder.length,
            nodes: nodes,
            firstPin: firstPin ? { lat: firstPin.lat, lng: firstPin.lng, id: markers[0]._vmapId } : null,
            pinColors: markers.map(function (m) { var ll = m.getLatLng(); return { id: m._vmapId, color: m.options.fillColor, lat: ll.lat, lng: ll.lng }; }),
            areaColors: Object.keys(areasById).map(function (k) { return { id: k, color: areasById[k].baseColor, tl: areasById[k].isTL }; }),
            selection: { pin: ringPin, area: selectedAreaId, path: selectedPathId, node: ringNodeId },
            sight: sightCircle ? { lat: sightCircle.getLatLng().lat, lng: sightCircle.getLatLng().lng } : null,
            pastePinAvailable: pastePinAvailable,
            draggable: draggableCount(),
            exportMode: exportMode,
            shield: !!shield,
            panZoom: map.dragging.enabled() && map.scrollWheelZoom.enabled(),
            bounds: (function () { var b = map.getBounds(); return { s: b.getSouth(), w: b.getWest(), n: b.getNorth(), e: b.getEast() }; })(),
            mode: lastPins.mode
        };
    };
    vmap.on('mapState', vmap.mapState);
})();
