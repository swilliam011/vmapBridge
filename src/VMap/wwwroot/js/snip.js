// Manual snip capture for Export Path (docs §5.5), ported from videoMap's map.html
// (map:919-1075). The host arms one snip per node with beginSnip{label}: a banner shows
// the node, and a RIGHT-button drag anywhere draws the capture box. The left button and
// the wheel still pan and zoom for framing. Document capture-phase listeners take the
// right button before Leaflet sees it, and contextmenu is swallowed while armed.
//   ok     -> {status:'ok', x,y,w,h (CSS px), dpr, vw, vh}
//   auto   -> the host uses the automated capture for this node
//   cancel -> the host abandons the whole export
// What differs from videoMap: no hint line on the banner; commands arrive through the
// bridge; the result goes through vmap.post.
(function () {
    'use strict';
    var vmap = window.vmap;
    var banner = null, rect = null, labelEl = null;
    var armed = false;   // from beginSnip until finish/cancel
    var drag = null;     // {x0,y0} while a box is being dragged

    function ensureDom() {
        if (banner) return;

        banner = document.createElement('div');
        banner.id = 'snip-banner';
        labelEl = document.createElement('div');
        labelEl.className = 'snip-label';
        labelEl.id = 'snip-node-label';
        var auto = document.createElement('button');
        auto.id = 'snip-btn-auto';
        auto.textContent = 'Auto';
        var cancel = document.createElement('button');
        cancel.id = 'snip-btn-cancel';
        cancel.textContent = 'Cancel Export';
        banner.appendChild(labelEl);
        banner.appendChild(auto);
        banner.appendChild(cancel);
        document.body.appendChild(banner);

        // Banner clicks must not reach the menu's hide handler or the map.
        banner.addEventListener('mousedown', function (e) { e.stopPropagation(); });
        banner.addEventListener('click', function (e) { e.stopPropagation(); });
        auto.addEventListener('click', function () { finish('auto', null); });
        cancel.addEventListener('click', function () { finish('cancel', null); });

        rect = document.createElement('div');
        rect.id = 'snip-rect';
        document.body.appendChild(rect);

        document.addEventListener('mousedown', function (e) {
            if (!armed || e.button !== 2) return;
            if (banner.contains(e.target)) return;
            e.preventDefault(); e.stopPropagation();
            // Freeze the map the instant the drag starts: a wheel zoom animates and a pan
            // carries inertia, and either would move the view between the box being drawn
            // and the screenshot being taken.
            try { map.stop(); } catch (err) { }
            drag = { x0: e.clientX, y0: e.clientY };
            updateRect(e.clientX, e.clientY);
            rect.style.display = 'block';
        }, true);
        document.addEventListener('mousemove', function (e) {
            if (!drag) return;
            e.preventDefault(); e.stopPropagation();
            updateRect(e.clientX, e.clientY);
        }, true);
        document.addEventListener('mouseup', function (e) {
            if (!drag || e.button !== 2) return;
            e.preventDefault(); e.stopPropagation();
            var r = dragRect(e.clientX, e.clientY);
            drag = null;
            rect.style.display = 'none';
            // A plain right-click or a tiny drag keeps the snip armed.
            if (r.w < 8 || r.h < 8) return;
            finish('ok', r);
        }, true);
        // Windows raises contextmenu on the right-button release: swallow it while armed
        // so neither the browser menu nor the map menu appears after a snip.
        document.addEventListener('contextmenu', function (e) {
            if (!armed) return;
            e.preventDefault(); e.stopPropagation();
        }, true);
        // Esc discards the box being dragged; the snip stays armed.
        document.addEventListener('keydown', function (e) {
            if (e.key !== 'Escape' || !drag) return;
            drag = null;
            rect.style.display = 'none';
        });
    }

    function dragRect(cx, cy) {
        return {
            x: Math.min(drag.x0, cx), y: Math.min(drag.y0, cy),
            w: Math.abs(cx - drag.x0), h: Math.abs(cy - drag.y0)
        };
    }

    function updateRect(cx, cy) {
        var r = dragRect(cx, cy);
        rect.style.left = r.x + 'px';
        rect.style.top = r.y + 'px';
        rect.style.width = r.w + 'px';
        rect.style.height = r.h + 'px';
    }

    function begin(label) {
        ensureDom();
        drag = null;
        armed = true;
        labelEl.textContent = label || '';
        rect.style.display = 'none';
        banner.style.display = 'block';
    }

    // Tear the UI down without posting anything. Idempotent.
    function cancelUi() {
        if (!banner) return;
        armed = false;
        drag = null;
        banner.style.display = 'none';
        rect.style.display = 'none';
    }

    // Hide the UI first (it must not be in the screenshot), stop any map motion, then
    // wait two frames so the settled, UI-free view is painted before the host is told.
    // The host captures immediately on receipt.
    function finish(status, r) {
        cancelUi();
        try { map.stop(); } catch (err) { }
        var data = { status: status };
        if (status === 'ok' && r) {
            data.x = r.x; data.y = r.y; data.w = r.w; data.h = r.h;
            data.dpr = window.devicePixelRatio || 1;
            data.vw = window.innerWidth;
            data.vh = window.innerHeight;
        }
        vmap.frames(2).then(function () { vmap.post('SNIP_RESULT', data); });
    }

    vmap.isSnipArmed = function () { return armed; };
    vmap.on('beginSnip', function (a) { begin(a.label); return true; });
    vmap.on('cancelSnip', function () { cancelUi(); return true; });
})();
