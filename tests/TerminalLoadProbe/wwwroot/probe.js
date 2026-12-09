// probe.js
// Zweck: Kacheln mit xterm.js 6.0.0 (vendor/xterm, unverändert) anlegen und schließen, Ausgabe des Hosts schreiben und
//        messen. Nachrichten des Hosts (postMessage als JSON):
//          layout {cols, rows}      Raster setzen (Kacheln wachsen nicht mit der Zahl, damit nichts umfließt)
//          add {id, renderer}       Kachel anlegen ('webgl' lädt das WebGL-Addon wie terminal.js der App, 'dom' nicht);
//                                   Antwort {id, renderer, webgl, glFound, cols, rows}; scheitert das Anlegen (auch das
//                                   WebGL-Addon), räumt die Seite die halbe Kachel weg und antwortet {error} – kein
//                                   stiller Rückfall auf DOM (der Host lehnt die Kachel dann ab)
//          close {id, lose}         Kachel schließen; lose = vorher WEBGL_lose_context.loseContext() auf dem Kontext des
//                                   Addons (canvas.getContext('webgl2') liefert für eine Leinwand mit WebGL2-Kontext
//                                   denselben Kontext, legt also keinen neuen an); Antwort {id, loseUsed}
//          stats {reset}            Zähler melden (und mit reset danach zurücksetzen)
//          closedState              nur {closedAlive, closedActive} (unten, „Geschlossene Kacheln“)
//          out {id, data}           Ausgabe der ConPTY an term.write
//        Anfragen tragen req, Antworten {type:'reply', req, …}. Ereignisse an den Host: hello, resize {id, cols, rows},
//        event {kind, id, closed, t} mit kind lost / lostIntentional / restored (Ereignisse der Leinwand),
//        contextLoss (onContextLoss des Addons, 3 s nach lost ohne Wiederherstellung; dann wie in der App Rückfall auf
//        den DOM-Renderer) und visibility; error.
// Stand: 2026-11-16
(() => {
  'use strict';

  const params = new URLSearchParams(location.search);
  const win = Number(params.get('win') || '1');
  const osBuild = Number(params.get('build') || '0');
  const grid = document.getElementById('grid');
  const tiles = new Map();
  const closed = [];
  const frames = [];
  let lastFrame = 0;
  let longTasks = { count: 0, totalMs: 0, maxMs: 0 };
  let writes = { done: 0, sumMs: 0, maxMs: 0, pending: 0, maxPending: 0 };
  let hiddenSeen = 0;

  const now = () => performance.now();
  const post = message => window.chrome.webview.postMessage(message);
  const round = (value, digits = 1) => Math.round(value * 10 ** digits) / 10 ** digits;

  function onFrame(ts) {
    if (lastFrame) {
      frames.push(ts - lastFrame);
      if (frames.length > 100000) frames.splice(0, 50000);
    }
    lastFrame = ts;
    requestAnimationFrame(onFrame);
  }
  requestAnimationFrame(onFrame);

  try {
    new PerformanceObserver(list => {
      for (const entry of list.getEntries()) {
        longTasks.count++;
        longTasks.totalMs += entry.duration;
        if (entry.duration > longTasks.maxMs) longTasks.maxMs = entry.duration;
      }
    }).observe({ type: 'longtask', buffered: false });
  } catch { /* ohne longtask */ }

  document.addEventListener('visibilitychange', () => {
    if (document.visibilityState !== 'visible') hiddenSeen++;
    post({ type: 'event', kind: 'visibility', state: document.visibilityState, t: round(now()) });
  });
  window.addEventListener('error', e => post({ type: 'error', message: String(e.message) }));
  window.addEventListener('unhandledrejection', e => post({ type: 'error', message: 'unhandledrejection: ' + String(e.reason) }));

  function setLayout(cols, rows) {
    grid.style.gridTemplateColumns = `repeat(${cols}, minmax(0, 1fr))`;
    grid.style.gridTemplateRows = `repeat(${rows}, minmax(0, 1fr))`;
    for (const t of tiles.values()) fitTile(t);
    return { cols, rows };
  }

  function markHead(t) {
    t.head.textContent = `${t.id} · ${t.state}`;
    t.el.dataset.state = t.state;
  }

  function fitTile(t) {
    try { t.fit.fit(); } catch { /* Kachel ohne Größe */ }
  }

  function scheduleFit(t) {
    clearTimeout(t.fitTimer);
    t.fitTimer = setTimeout(() => { if (t.fit) fitTile(t); }, 100);
  }

  function addTile(id, renderer) {
    if (tiles.has(id)) throw new Error(`Kachel ${id} gibt es schon`);
    if (renderer !== 'webgl' && renderer !== 'dom') throw new Error(`unbekannter Renderer ${renderer}`);
    const el = document.createElement('div');
    el.className = 'tile';
    const head = document.createElement('div');
    head.className = 'head';
    const body = document.createElement('div');
    body.className = 'body';
    el.append(head, body);
    grid.append(el);

    let term = null;
    let addon = null;
    let observer = null;
    try {
      term = new Terminal({
        allowProposedApi: true,
        windowsPty: { backend: 'conpty', buildNumber: osBuild },
        scrollback: 10000,
        fontFamily: 'Cascadia Mono, Cascadia Code, Consolas, monospace',
        fontSize: 12,
        cursorBlink: false,
        theme: { background: '#1e1e1e', foreground: '#d4d4d4' },
      });
      const fit = new FitAddon.FitAddon();
      term.loadAddon(fit);
      term.open(body);

      const rec = { id, renderer, lost: 0, restored: 0, contextLoss: 0, closed: false, intentional: false };
      const t = {
        id, renderer, rec, term, fit, el, head, body, webgl: null, gl: null, canvasRef: null, observer: null, fitTimer: 0,
        state: renderer, renders: 0, bytes: 0,
      };

      if (renderer === 'webgl') {
        // Kein stiller Rückfall: Scheitert das Addon hier, wirft addTile, und der Host lehnt die Kachel ab.
        const before = new Set(body.querySelectorAll('canvas'));
        const own = new WebglAddon.WebglAddon();
        addon = own;
        own.onContextLoss(() => {
          rec.contextLoss++;
          post({ type: 'event', kind: 'contextLoss', id, closed: rec.closed, t: round(now()) });
          if (t.webgl === own) {
            t.webgl = null;
            t.gl = null;
            t.state = 'dom (nach Verlust)';
            if (t.head) markHead(t);
          }
          try { own.dispose(); } catch { /* schon frei */ }
        });
        term.loadAddon(own);
        t.webgl = own;
        const canvas = [...body.querySelectorAll('canvas')]
          .find(c => !before.has(c) && !String(c.className).includes('layer')) || null;
        if (canvas) {
          t.canvasRef = new WeakRef(canvas);
          canvas.addEventListener('webglcontextlost', () => {
            rec.lost++;
            post({ type: 'event', kind: rec.intentional ? 'lostIntentional' : 'lost', id, closed: rec.closed, t: round(now()) });
          });
          canvas.addEventListener('webglcontextrestored', () => {
            rec.restored++;
            post({ type: 'event', kind: 'restored', id, closed: rec.closed, t: round(now()) });
          });
          t.gl = canvas.getContext('webgl2');
        }
      }

      term.onRender(() => { t.renders++; });
      term.onResize(({ cols, rows }) => post({ type: 'resize', id, cols, rows }));
      fitTile(t);
      observer = new ResizeObserver(() => scheduleFit(t));
      observer.observe(body);
      t.observer = observer;
      markHead(t);
      tiles.set(id, t);
      return { id, renderer, webgl: !!t.webgl, glFound: !!t.gl, cols: term.cols, rows: term.rows };
    } catch (err) {
      // Halbe Kachel wegräumen, dann den Fehler an den Host (Antwort mit error).
      try { observer?.disconnect(); } catch { /* schon getrennt */ }
      try { addon?.dispose(); } catch { /* schon frei */ }
      try { term?.dispose(); } catch { /* schon frei */ }
      el.remove();
      tiles.delete(id);
      throw err;
    }
  }

  function closeTile(id, lose) {
    const t = tiles.get(id);
    if (!t) return { id, missing: true };
    let loseUsed = false;
    if (lose && t.gl) {
      const ext = t.gl.getExtension('WEBGL_lose_context');
      if (ext) {
        t.rec.intentional = true;
        ext.loseContext();
        loseUsed = true;
      }
    }
    t.rec.closed = true;
    clearTimeout(t.fitTimer);
    try { t.observer.disconnect(); } catch { /* schon getrennt */ }
    try { t.webgl?.dispose(); } catch { /* schon frei */ }
    try { t.term.dispose(); } catch { /* schon frei */ }
    t.el.remove();
    tiles.delete(id);
    // Keine starken Verweise behalten (Kopf): nur rec mit der WeakRef bleibt.
    t.rec.canvasRef = t.canvasRef;
    t.webgl = t.gl = t.term = t.fit = t.el = t.head = t.body = t.observer = t.canvasRef = null;
    closed.push(t.rec);
    return { id, loseUsed, ...closedState() };
  }

  /** Geschlossene WebGL-Leinwände, die noch leben, und davon die mit aktivem (nicht verlorenem) Kontext. */
  function closedState() {
    let closedAlive = 0, closedActive = 0;
    for (const r of closed) {
      const canvas = r.canvasRef ? r.canvasRef.deref() : undefined;
      if (!canvas) continue;
      closedAlive++;
      const gl = canvas.getContext('webgl2');
      if (gl && !gl.isContextLost()) closedActive++;
    }
    return { closedAlive, closedActive };
  }

  function output(id, data) {
    const t = tiles.get(id);
    if (!t || !t.term) return;
    t.bytes += data.length;
    writes.pending++;
    if (writes.pending > writes.maxPending) writes.maxPending = writes.pending;
    const t0 = now();
    t.term.write(data, () => {
      const d = now() - t0;
      writes.pending--;
      writes.done++;
      writes.sumMs += d;
      if (d > writes.maxMs) writes.maxMs = d;
    });
  }

  function frameStats() {
    const n = frames.length;
    if (n === 0) return { frames: 0, fps: 0, p50: 0, p95: 0, p99: 0, max: 0, over34: 0, over50: 0, over100: 0 };
    const sorted = Float64Array.from(frames).sort();
    let sum = 0, over34 = 0, over50 = 0, over100 = 0;
    for (const v of frames) {
      sum += v;
      if (v > 34) over34++;
      if (v > 50) over50++;
      if (v > 100) over100++;
    }
    const q = p => sorted[Math.min(n - 1, Math.floor(p * n))];
    return {
      frames: n, ms: round(sum, 0), fps: round((n * 1000) / sum), p50: round(q(0.5)), p95: round(q(0.95)), p99: round(q(0.99)),
      max: round(sorted[n - 1]), over34, over50, over100,
    };
  }

  function stats(reset) {
    const list = [...tiles.values()].map(t => ({
      id: t.id, renderer: t.renderer, webgl: !!t.webgl, state: t.state, lost: t.rec.lost, restored: t.rec.restored,
      contextLoss: t.rec.contextLoss, renders: t.renders, bytes: t.bytes, cols: t.term.cols, rows: t.term.rows,
    }));
    const result = {
      win,
      tiles: list,
      closed: closed.map(r => ({ id: r.id, lost: r.lost, restored: r.restored, contextLoss: r.contextLoss, intentional: r.intentional })),
      activeWebgl: list.filter(x => x.webgl).length,
      ...closedState(),
      fps: frameStats(),
      longTasks: { count: longTasks.count, totalMs: round(longTasks.totalMs), maxMs: round(longTasks.maxMs) },
      writes: {
        done: writes.done, avgMs: writes.done ? round(writes.sumMs / writes.done, 2) : 0, maxMs: round(writes.maxMs),
        pending: writes.pending, maxPending: writes.maxPending,
      },
      heap: performance.memory
        ? { usedMB: round(performance.memory.usedJSHeapSize / 1048576), totalMB: round(performance.memory.totalJSHeapSize / 1048576) }
        : null,
      visibility: document.visibilityState,
      hiddenSeen,
      domNodes: document.getElementsByTagName('*').length,
      size: { w: innerWidth, h: innerHeight, dpr: devicePixelRatio },
    };
    if (reset) {
      frames.length = 0;
      longTasks = { count: 0, totalMs: 0, maxMs: 0 };
      writes = { done: 0, sumMs: 0, maxMs: 0, pending: writes.pending, maxPending: writes.pending };
      for (const t of tiles.values()) {
        t.renders = 0;
        t.bytes = 0;
      }
    }
    return result;
  }

  function reply(message, body) {
    post({ ...body, type: 'reply', req: message.req });
  }

  window.chrome.webview.addEventListener('message', e => {
    const m = e.data;
    if (!m || typeof m !== 'object') return;
    if (m.type === 'out') {
      output(m.id, m.data);
      return;
    }
    try {
      switch (m.type) {
        case 'layout': reply(m, setLayout(m.cols, m.rows)); break;
        case 'add': reply(m, addTile(m.id, m.renderer)); break;
        case 'close': reply(m, closeTile(m.id, !!m.lose)); break;
        case 'stats': reply(m, stats(!!m.reset)); break;
        case 'closedState': reply(m, closedState()); break;
        default: reply(m, { error: `unbekannt: ${m.type}` });
      }
    } catch (err) {
      reply(m, { error: String((err && err.message) || err) });
    }
  });

  post({ type: 'hello', win, userAgent: navigator.userAgent });
})();
