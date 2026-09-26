// Host bridge for every VMap page (§5.1 of docs/VMAP-PLAN.md).
//   C# -> JS : PostWebMessageAsJson({cmd, id, args}); handlers registered with vmap.on(cmd, fn).
//              A command sent with an id gets exactly one REPLY {id, ok, result?, error?}.
//   JS -> C# : vmap.post(action, data) -> chrome.webview.postMessage({action, data}), always an object.
// Errors anywhere on the page are forwarded as JS_ERROR so they reach the host log.
(function () {
    'use strict';
    var wv = window.chrome && window.chrome.webview;
    var handlers = {};
    var vmap = window.vmap = window.vmap || {};

    function post(action, data) {
        if (wv) wv.postMessage({ action: action, data: data || {} });
    }

    function errText(e) {
        if (!e) return 'unknown error';
        return e.message ? String(e.message) : String(e);
    }

    vmap.post = post;
    vmap.hosted = !!wv;
    vmap.on = function (cmd, fn) { handlers[cmd] = fn; };
    vmap.nextFrame = function () {
        return new Promise(function (resolve) { requestAnimationFrame(function () { resolve(); }); });
    };
    vmap.frames = function (n) {
        var p = Promise.resolve();
        for (var i = 0; i < n; i++) p = p.then(vmap.nextFrame);
        return p;
    };

    if (wv) {
        wv.addEventListener('message', function (ev) {
            var m = ev.data;
            if (!m || typeof m !== 'object' || typeof m.cmd !== 'string') return;
            var id = (m.id === undefined) ? null : m.id;
            Promise.resolve()
                .then(function () {
                    var h = handlers[m.cmd];
                    if (!h) throw new Error('unknown command ' + m.cmd);
                    return h(m.args || {});
                })
                .then(function (result) {
                    if (id !== null) post('REPLY', { id: id, ok: true, result: result === undefined ? null : result });
                }, function (e) {
                    if (id !== null) post('REPLY', { id: id, ok: false, error: errText(e) });
                    else post('JS_ERROR', { message: 'command ' + m.cmd + ': ' + errText(e) });
                });
        });
    }

    window.addEventListener('error', function (e) {
        post('JS_ERROR', { message: e.message || 'error', source: e.filename || '', line: e.lineno || 0, col: e.colno || 0 });
    });
    window.addEventListener('unhandledrejection', function (e) {
        post('JS_ERROR', { message: 'unhandled rejection: ' + errText(e.reason), source: '', line: 0, col: 0 });
    });

    // Test-only hook (§8): lets the selftest harness raise a JS->C# action exactly
    // as a user gesture would. Present only when the host injected __vmapTest.
    if (window.__vmapTest) {
        vmap.on('test.post', function (a) { post(a.action, a.data || {}); return true; });
    }

    vmap.ready = function (page) { post('READY', { page: page, version: 1 }); };
})();
