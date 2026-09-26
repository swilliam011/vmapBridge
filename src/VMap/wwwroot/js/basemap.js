// Basemap switching, tile-idle detection and failure counting (§7 of docs/VMAP-PLAN.md).
// One base layer at a time: a MapLibre GL vector style through maplibre-gl-leaflet, or a
// plain Leaflet raster tile layer. Leaflet stays in charge of all input, so overlays,
// drag handles and the right-drag snip work the same on every provider.
(function () {
    'use strict';
    var vmap = window.vmap;
    var state = {
        provider: null,     // the basemaps.json entry in use
        layer: null,        // L.maplibreGL or L.tileLayer
        errors: [],         // timestamps of tile/style errors
        okSince: 0,         // time of the last successful tile load
        reported: false     // BASEMAP_STATUS 'failing' already sent for this provider
    };

    function now() { return performance.now(); }

    // Eight errors inside 15 s with no successful load, or a style failure, means the
    // provider is down; the host then switches to the provider's fallback (§7).
    function noteError(kind, detail) {
        var t = now();
        state.errors.push(t);
        state.errors = state.errors.filter(function (x) { return t - x <= 15000; });
        var failing = kind === 'style' || (state.errors.length >= 8 && t - state.okSince > 15000);
        if (failing && !state.reported && state.provider) {
            state.reported = true;
            vmap.post('BASEMAP_STATUS', { id: state.provider.id, state: 'failing', errors: state.errors.length, detail: String(detail || '') });
        }
    }

    function noteOk() { state.okSince = now(); }

    function removeCurrent(map) {
        if (state.layer) {
            map.removeLayer(state.layer);
            state.layer = null;
        }
    }

    function testRequestHook(url) {
        // Selftest only: MapLibre fetches from Web Workers, which a host-side resource
        // filter may not see, so the requested hosts are also reported from here.
        if (window.__vmapTest) vmap.post('JS_LOG', { kind: 'request', url: url });
        return { url: url };
    }

    function set(map, provider) {
        removeCurrent(map);
        state.provider = provider;
        state.errors = [];
        state.okSince = now();
        state.reported = false;
        map.setMaxZoom(provider.maxZoom || 22);

        if (provider.kind === 'vector') {
            var layer = L.maplibreGL({
                style: provider.style,
                attributionControl: { customAttribution: provider.attribution },
                transformRequest: testRequestHook,
                maxZoom: 24
            });
            layer.addTo(map);
            var gl = layer.getMaplibreMap();
            gl.on('error', function (e) {
                var msg = e && e.error ? (e.error.message || String(e.error)) : 'error';
                // A style that fails to load leaves nothing to draw at all.
                noteError(gl.isStyleLoaded() ? 'tile' : 'style', msg);
            });
            gl.on('data', function (e) { if (e && e.dataType === 'source' && e.tile) noteOk(); });
            // MapLibre fires 'idle' after the last frame of any camera move, tile load or
            // label/raster fade. Idle-after-last-render means nothing is still fading in.
            state.glRenderAt = 0;
            state.glIdleAt = 0;
            gl.on('render', function () { state.glRenderAt = now(); });
            gl.on('idle', function () { state.glIdleAt = now(); });
            state.layer = layer;
        } else {
            var t = L.tileLayer(provider.url, {
                attribution: provider.attribution,
                maxNativeZoom: provider.nativeMaxZoom || 19,
                maxZoom: provider.maxZoom || 22,
                subdomains: provider.subdomains || 'abc',
                crossOrigin: false
            });
            t.on('tileerror', function () { noteError('tile', 'tileerror'); });
            t.on('tileload', noteOk);
            if (window.__vmapTest) t.on('tileloadstart', function (e) { vmap.post('JS_LOG', { kind: 'request', url: e.tile && e.tile.src || '' }); });
            t.addTo(map);
            state.layer = t;
        }
    }

    // Force the GL map onto the Leaflet view right now. The plugin normally syncs through
    // a 32 ms throttled 'move' handler, and a centre-only setView fires no zoomend, so
    // without this the GL map can still be on the previous view and report itself idle.
    function syncGl(map) {
        var layer = state.layer;
        if (!layer || !layer.getMaplibreMap) return null;
        var gl = layer.getMaplibreMap();
        if (!gl) return null;
        if (typeof layer._update === 'function') layer._update();
        var c = map.getCenter();
        gl.jumpTo({ center: [c.lng, c.lat], zoom: map.getZoom() - 1 });
        return gl;
    }

    function glInSync(map, gl) {
        var c = map.getCenter(), g = gl.getCenter();
        return Math.abs(g.lat - c.lat) < 1e-9 && Math.abs(g.lng - c.lng) < 1e-9 &&
            Math.abs(gl.getZoom() - (map.getZoom() - 1)) < 1e-9;
    }

    // A raster layer is idle when nothing is loading AND every tile the current view needs
    // has finished Leaflet's 200 ms fade-in (tile.active). "Loaded" alone is not enough:
    // a capture taken mid-fade comes out washed out (seen in the M0 OSM selftest).
    function rasterIdle(layer) {
        if (layer.isLoading()) return false;
        var tiles = layer._tiles || {};
        for (var key in tiles) {
            var t = tiles[key];
            if (t.current && !t.active) return false;
        }
        return true;
    }

    // Resolves {timedOut, ms} once the base layer has finished drawing the current view.
    function whenIdle(map, timeoutMs) {
        var start = now();
        var limit = timeoutMs > 0 ? timeoutMs : 8000;
        return vmap.frames(2).then(function () {
            return new Promise(function (resolve) {
                var stableFrames = 0;
                function done(timedOut) {
                    resolve({ timedOut: timedOut, ms: Math.round(now() - start) });
                }
                function tick() {
                    if (now() - start > limit) { done(true); return; }
                    var idle = false;
                    var layer = state.layer;
                    if (!layer) {
                        idle = true;
                    } else if (layer.getMaplibreMap) {
                        var gl = layer.getMaplibreMap();
                        if (gl) {
                            if (!glInSync(map, gl)) syncGl(map);
                            idle = glInSync(map, gl) && gl.loaded() && gl.areTilesLoaded() && !gl.isMoving() &&
                                state.glIdleAt > 0 && state.glIdleAt >= state.glRenderAt;
                        }
                    } else {
                        idle = rasterIdle(layer);
                    }
                    stableFrames = idle ? stableFrames + 1 : 0;
                    // Two consecutive idle frames before resolving, so the compositor
                    // has presented the finished frame by the time C# screenshots it.
                    if (stableFrames >= 2) { done(false); return; }
                    requestAnimationFrame(tick);
                }
                syncGl(map);
                requestAnimationFrame(tick);
            });
        });
    }

    vmap.basemap = {
        set: set,
        whenIdle: whenIdle,
        current: function () { return state.provider; },
        errorCount: function () { return state.errors.length; }
    };
})();
