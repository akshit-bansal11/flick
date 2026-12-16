// Flick film kit: the tokens (one object), math helpers, DOM builders and the icons. No global state beyond window.FL.
// Every token value below comes from the app and names its source; film-only tokens (--f-*) are in DESIGN.md.
(function () {
  const FL = (window.FL = window.FL || {});

  // ---- tokens: the one object. Keys are CSS custom property names; applyTokens writes them onto :root, and film.css only reads them. ----
  FL.TOK = {
    // Colour roles, Dark Modern as Rust resolves it, contrast lifts included: apps/desktop/src/tokens.css:41-53 (--l-raw-dark-*).
    '--l-bg': '#181818',
    '--l-panel': '#1f1f1f',
    '--l-surface': '#313131',
    '--l-sel': '#04395e',
    '--l-line': '#2b2b2b',
    '--l-text': '#cccccc',
    '--l-muted': '#a1a1a1',
    '--l-accent': '#0078d4',
    '--l-accent-text': '#5ca9e3',
    '--l-on-accent': '#000000',
    '--l-ok': '#4cc38a',
    '--l-err': '#f6ada6',
    '--l-warn': '#eab85c',
    // Derived roles: apps/desktop/src/tokens.css:127-135.
    '--l-muted-strong': 'var(--l-muted)',
    '--l-focus': 'var(--l-accent-text)',
    '--l-control-edge': 'var(--l-muted)',
    '--l-hover': 'var(--l-surface)',
    '--l-border': '1px solid var(--l-line)',
    // Type: packages/tokens/scale.css:8-23.
    '--l-ui': '"IBM Plex Mono", ui-monospace, Consolas, monospace',
    '--l-prose': '"IBM Plex Sans", system-ui, "Segoe UI", sans-serif',
    '--l-mono': '"IBM Plex Mono", ui-monospace, Consolas, monospace',
    '--l-fs-micro': '11px', '--l-lh-micro': '14px',
    '--l-fs-caption': '12px', '--l-lh-caption': '16px',
    '--l-fs-body': '13px', '--l-lh-body': '20px',
    '--l-fs-input': '18px', '--l-lh-input': '24px',
    '--l-fs-title': '20px', '--l-lh-title': '26px',
    '--l-fs-display': '32px', '--l-lh-display': '38px',
    '--l-lh-answer': '1.6',
    // Space, radius, sizes: packages/tokens/scale.css:25-72.
    '--l-sp-1': '2px', '--l-sp-2': '4px', '--l-sp-3': '6px', '--l-sp-4': '8px', '--l-sp-5': '10px', '--l-sp-6': '12px',
    '--l-sp-7': '14px', '--l-sp-8': '16px', '--l-sp-9': '20px', '--l-sp-10': '24px', '--l-sp-11': '32px', '--l-sp-12': '48px',
    '--l-r-key': '4px', '--l-r-control': '6px', '--l-r-card': '10px', '--l-r-window': '8px', '--l-r-pill': '999px',
    '--l-row': '34px', '--l-input': '56px', '--l-tile-lg': '32px', '--l-group-h': '28px', '--l-foot-h': '32px', '--l-tab-h': '32px',
    '--l-panel-max': '540px', '--l-panel-w': '820px', '--l-snav-w': '232px', '--l-control-h': '32px', '--l-left-w': '360px',
    // Shadows: packages/tokens/scale.css:98-103.
    '--l-shadow-raised': '0 1px 2px color-mix(in oklab, var(--l-text) 8%, transparent)',
    '--l-shadow-overlay': '0 8px 24px color-mix(in oklab, var(--l-text) 18%, transparent)',
    '--l-shadow-modal': '0 16px 48px color-mix(in oklab, var(--l-text) 28%, transparent)',
    // Film-only tokens (DESIGN.md): the desktop, wallpaper, invented windows, taskbar, keycaps, headline, ident.
    '--f-ground': '#0a0a0b',
    '--f-desk': '#111113',
    '--f-wp-base': '#090c12',
    '--f-wp-a': '#142642',
    '--f-wp-b': '#1c1d3c',
    '--f-wp-c': '#0f2c38',
    '--f-wp-arc-1': 'rgba(92, 169, 227, 0.08)',
    '--f-wp-arc-2': 'rgba(56, 130, 196, 0.06)',
    '--f-wp-arc-3': 'rgba(130, 112, 210, 0.05)',
    '--f-desk-dim': 'rgba(7, 9, 13, 0.36)',
    '--f-desk-light': '#dde2e8',
    '--f-desk-light-glow': '#c8d6ea',
    '--f-win': '#15171b',
    '--f-win-bar': '#1c1f24',
    '--f-win-line': '#262a31',
    '--f-win-ink': '#b9c0ca',
    '--f-win-muted': '#7a828f',
    '--f-win-surface': '#20242b',
    '--f-win-accent': '#4c8fc4',
    '--f-win-kw': '#7aa2d4',
    '--f-win-str': '#83b595',
    '--f-win-fn': '#c7a97b',
    '--f-win-num': '#b993a8',
    '--f-win-ok': '#4b9e78',
    '--f-win-warn': '#b88246',
    '--f-win-light': '#f1f3f6',
    '--f-win-bar-light': '#e5e9ef',
    '--f-win-line-light': '#cfd6df',
    '--f-win-ink-light': '#242933',
    '--f-win-muted-light': '#5f6978',
    '--f-win-surface-light': '#e8ecf2',
    '--f-taskbar-bg': 'rgba(16, 19, 24, 0.80)',
    '--f-taskbar-bg-light': 'rgba(232, 236, 242, 0.86)',
    '--f-taskbar-line': 'rgba(255, 255, 255, 0.08)',
    '--f-taskbar-line-light': 'rgba(0, 0, 0, 0.10)',
    '--f-taskbar-ink': 'rgba(218, 224, 234, 0.72)',
    '--f-taskbar-ink-light': 'rgba(28, 34, 46, 0.78)',
    '--f-taskbar-icon': 'rgba(206, 214, 226, 0.22)',
    '--f-taskbar-icon-active': 'rgba(92, 169, 227, 0.55)',
    '--f-taskbar-h': '38px',
    '--f-win-bar-h': '32px',
    '--f-shadow-desk-win': '0 18px 50px rgba(0, 0, 0, 0.52)',
    '--f-doc-bg': '#181a1f',
    '--f-doc-chip': '#D9822B',
    '--f-loupe-bg': '#1b1b1d',
    '--f-rec-dot': '#e05252',
    '--f-rec-ring': 'rgba(224, 82, 82, 0.78)',
    '--f-vignette': 'rgba(0, 0, 0, 0.62)',
    '--f-ink': '#f1f1f1',
    '--f-key-bg': '#26262a',
    '--f-key-edge': '#0b0b0c',
    '--f-key-top': 'rgba(255, 255, 255, 0.14)',
    '--f-key-glow': 'rgba(92, 169, 227, 0.55)',
    '--f-key-drop': 'rgba(0, 0, 0, 0.7)',
    '--f-mark-tile': '#0c0e12',
    '--f-mark-ink': '#eef3f7',
    '--f-mark-accent': '#5cc8e8',
    '--f-bar-w': '820px',
    '--f-shadow-bar': '0 30px 90px rgba(0, 0, 0, 0.65)',
    '--f-screen-w': '1920px',
    '--f-screen-h': '1080px',
    '--f-key-h': '76px',
    '--f-key-fs': '34px',
    '--f-key-r': '14px',
  };

  FL.applyTokens = (el = document.documentElement) => {
    for (const k of Object.keys(FL.TOK)) el.style.setProperty(k, FL.TOK[k]);
  };
  // A numeric token in px, for layout maths: FL.num('--l-row') is 34.
  FL.num = (name) => parseFloat(FL.TOK[name]);
  FL.applyTokens();

  // ---- math: every frame is a pure function of time ----
  FL.clamp = (x, a = 0, b = 1) => Math.min(b, Math.max(a, x));
  FL.lerp = (a, b, t) => a + (b - a) * t;
  FL.seg = (t, a, b) => FL.clamp((t - a) / (b - a));
  FL.ease = (t) => { t = FL.clamp(t); return t * t * (3 - 2 * t); };
  FL.easeOut = (t) => 1 - Math.pow(1 - FL.clamp(t), 3);
  // Damped spring, 0 -> 1 with one overshoot: the ident's pop.
  FL.spring = (x) => (x >= 1 ? 1 : x <= 0 ? 0 : 1 - Math.exp(-6 * x) * Math.cos(9 * x));

  // ---- DOM builders ----
  // FL.h('div', {class: 'a', style: {top: '1px'}, 'data-x': 1}, child, 'text', ...)
  FL.h = (tag, attrs, ...kids) => {
    const el = document.createElement(tag);
    for (const k of Object.keys(attrs || {})) {
      const v = attrs[k];
      if (v == null || v === false) continue;
      if (k === 'class') el.className = v;
      else if (k === 'style' && typeof v === 'object') {
        for (const p of Object.keys(v)) { if (p.startsWith('--')) el.style.setProperty(p, v[p]); else el.style[p] = v[p]; }
      }
      else if (k === 'text') el.textContent = v;
      else el.setAttribute(k, v === true ? '' : v);
    }
    FL.add(el, kids);
    return el;
  };
  FL.add = (el, kids) => {
    for (const c of kids.flat()) if (c != null && c !== false) el.append(c.nodeType ? c : document.createTextNode(String(c)));
    return el;
  };
  const NS = 'http://www.w3.org/2000/svg';
  FL.svg = (tag, attrs, ...kids) => {
    const el = document.createElementNS(NS, tag);
    for (const k of Object.keys(attrs || {})) el.setAttribute(k, attrs[k]);
    for (const c of kids.flat()) if (c) el.append(c);
    return el;
  };
  // Replaces el's children only when the signature changed, so set(state) is idempotent and cheap inside onUpdate.
  FL.sync = (el, sig, build) => {
    if (el.__sig === sig) return false;
    el.__sig = sig;
    el.replaceChildren(...[].concat(build()).filter((c) => c != null && c !== false));
    return true;
  };

  // Headline markup of the storyboard: `*word*` is the accent keyword, `|` breaks a line.
  FL.headline = (text, cls = 'fl-h') => {
    const el = FL.h('h1', { class: cls });
    text.split('|').forEach((line, i, all) => {
      const row = FL.h('span', { class: 'fl-h-line' });
      line.split('*').forEach((part, k) => { if (part) row.append(k % 2 ? FL.h('b', { text: part }) : document.createTextNode(part)); });
      el.append(row);
      if (i < all.length - 1) el.append(' ');
    });
    return el;
  };

  // The row title with its matched characters marked: a port of apps/desktop/src/launcher/highlight.ts:9-36.
  FL.highlight = (title, query) => {
    const q = (query || '').trim().toLowerCase();
    if (!q) return [{ text: title, hit: false }];
    const t = title.toLowerCase();
    if (t.length !== title.length) return [{ text: title, hit: false }];
    const marked = new Array(title.length).fill(false);
    const at = t.indexOf(q);
    if (at >= 0) marked.fill(true, at, at + q.length);
    else {
      let from = 0;
      for (const ch of q) {
        const i = t.indexOf(ch, from);
        if (i < 0) return [{ text: title, hit: false }];
        marked[i] = true;
        from = i + 1;
      }
    }
    const out = [];
    for (let i = 0; i < title.length; i++) {
      const last = out[out.length - 1];
      if (last && last.hit === marked[i]) last.text += title[i];
      else out.push({ text: title[i], hit: marked[i] });
    }
    return out;
  };

  // ---- icons: drawn here (24 box, 1.6 stroke), not the logos of any app. Names: the row kinds of the bar. ----
  const ICONS = {
    app: '<rect x="4" y="4" width="7" height="7" rx="2"/><rect x="13" y="4" width="7" height="7" rx="2"/><rect x="4" y="13" width="7" height="7" rx="2"/><rect x="13" y="13" width="7" height="7" rx="2"/>',
    file: '<path d="M7 3h7l5 5v13H7z"/><path d="M14 3v5h5"/>',
    folder: '<path d="M3 7a2 2 0 0 1 2-2h4l2 2h8a2 2 0 0 1 2 2v9a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z"/>',
    command: '<path d="M5 8l5 4-5 4"/><path d="M12 17h7"/>',
    calc: '<path d="M5 9h14"/><path d="M5 15h14"/>',
    ask: '<path d="M4 5h16v11h-9l-4 4v-4H4z"/><path d="M12 8.5v.01"/><path d="M12 11v2"/>',
    snippet: '<path d="M5 7h14"/><path d="M5 12h14"/><path d="M5 17h9"/>',
    emoji: '<circle cx="12" cy="12" r="9"/><path d="M8.5 14a4 4 0 0 0 7 0"/><path d="M9 9.5h.01"/><path d="M15 9.5h.01"/>',
    window: '<rect x="3" y="5" width="18" height="14" rx="2"/><path d="M3 9h18"/>',
    clipboard: '<rect x="6" y="5" width="12" height="16" rx="2"/><rect x="9" y="3" width="6" height="4" rx="1"/>',
  };
  FL.ICON_NAMES = Object.keys(ICONS);
  FL.icon = (name, cls = 'fl-ico') => {
    const svg = FL.svg('svg', { class: cls, viewBox: '0 0 24 24', fill: 'none', stroke: 'currentColor', 'stroke-width': '1.6', 'stroke-linecap': 'round', 'stroke-linejoin': 'round', 'aria-hidden': 'true' });
    svg.innerHTML = ICONS[name] || '';
    return svg;
  };

  // ---- invented Windows desktop (film-only, zero real brands/logos/people): wallpaper, three app windows, desktop shortcuts, taskbar ----
  const winCtl = () => FL.h('span', { class: 'fl-win-ctls', 'aria-hidden': 'true' },
    FL.h('span', { class: 'fl-win-ctl', text: '─' }),
    FL.h('span', { class: 'fl-win-ctl', text: '□' }),
    FL.h('span', { class: 'fl-win-ctl', text: '×' }));

  const deskGlyph = (d) => {
    const s = FL.svg('svg', { class: 'fl-win-ico', viewBox: '0 0 16 16', fill: 'none', stroke: 'currentColor', 'stroke-width': '1.4', 'stroke-linecap': 'round', 'stroke-linejoin': 'round', 'aria-hidden': 'true' });
    s.innerHTML = d;
    return s;
  };
  const GLYPHS = {
    grid: '<rect x="2.5" y="2.5" width="4.5" height="4.5" rx="1"/><rect x="9" y="2.5" width="4.5" height="4.5" rx="1"/><rect x="2.5" y="9" width="4.5" height="4.5" rx="1"/><rect x="9" y="9" width="4.5" height="4.5" rx="1"/>',
    folder: '<path d="M2 4.5A1.5 1.5 0 0 1 3.5 3h3l1.5 1.5h4.5A1.5 1.5 0 0 1 14 6v5.5a1.5 1.5 0 0 1-1.5 1.5h-9A1.5 1.5 0 0 1 2 11.5z"/>',
    code: '<path d="M5.5 4.5L2.5 8l3 3.5M10.5 4.5l3 3.5-3 3.5M8.8 3.5L7.2 12.5"/>',
    note: '<rect x="3" y="2.5" width="10" height="11" rx="1.5"/><path d="M5.5 6h5M5.5 8.5h5M5.5 11h3"/>',
    web: '<circle cx="8" cy="8" r="5.5"/><path d="M2.5 8h11M8 2.5c1.8 1.6 1.8 9.4 0 11M8 2.5c-1.8 1.6-1.8 9.4 0 11"/>',
    term: '<rect x="2.5" y="3.5" width="11" height="9" rx="1.5"/><path d="M5 6.8L7 8.3 5 9.8M8.3 10h2.5"/>',
  };

  function wallpaper() {
    const arcs = FL.svg('svg', { class: 'fl-wp-arcs', viewBox: '0 0 1920 1080', preserveAspectRatio: 'xMidYMid slice', 'aria-hidden': 'true' },
      FL.svg('path', { class: 'fl-wp-arc-1', d: 'M-120 900 C260 560, 740 420, 1280 560 C1610 645, 1840 490, 2060 300 L2060 1200 L-120 1200 Z' }),
      FL.svg('path', { class: 'fl-wp-arc-2', d: 'M-100 760 C340 430, 820 340, 1340 480 C1660 566, 1880 410, 2060 220 L2060 1200 L-100 1200 Z' }),
      FL.svg('path', { class: 'fl-wp-arc-3', d: 'M120 1080 C480 760, 960 660, 1460 760 C1740 816, 1920 720, 2080 560 L2080 1200 L120 1200 Z' }));
    return FL.h('div', { class: 'fl-wp', 'aria-hidden': 'true' }, arcs, FL.h('div', { class: 'fl-wp-veil' }));
  }

  function codeWindow(rect) {
    const tok = (cls, text) => FL.h('span', { class: cls ? 'fl-code-' + cls : '' , text });
    const rows = [
      [tok('cm', '// Pinebrook bay scheduler')],
      [tok('kw', 'pub struct '), tok('fn', 'Bay'), tok('', ' {')],
      [tok('', '    '), tok('kw', 'pub '), tok('', 'id: '), tok('fn', 'u8'), tok('', ',')],
      [tok('', '    '), tok('kw', 'pub '), tok('', 'route: &'), tok('fn', 'str'), tok('', ',')],
      [tok('', '    '), tok('kw', 'pub '), tok('', 'ready_at: '), tok('fn', 'u16'), tok('', ',')],
      [tok('', '}')],
      [],
      [tok('kw', 'pub fn '), tok('fn', 'next_slot'), tok('', '(bays: &['), tok('fn', 'Bay'), tok('', ']) -> '), tok('fn', 'Option'), tok('', '<'), tok('fn', 'u8'), tok('', '> {')],
      [tok('', '    bays.iter()')],
      [tok('', '        .filter(|b| b.ready_at <= '), tok('num', '930'), tok('', ')')],
      [tok('', '        .min_by_key(|b| b.ready_at)')],
      [tok('', '        .map(|b| b.id)')],
      [tok('', '}')],
      [],
      [tok('kw', 'fn '), tok('fn', 'label_for'), tok('', '(order: '), tok('fn', 'u32'), tok('', ') -> &'), tok('fn', 'str'), tok('', ' {')],
      [tok('', '    '), tok('kw', 'if '), tok('', 'order == '), tok('num', '4417'), tok('', ' { '), tok('str', '"Dock 6"'), tok('', ' }')],
      [tok('', '    '), tok('kw', 'else '), tok('', '{ '), tok('str', '"Hold bay"'), tok('', ' }')],
      [tok('', '}')],
    ];
    return FL.h('div', { class: 'fl-win fl-win-code', style: rect },
      FL.h('div', { class: 'fl-win-bar' },
        deskGlyph(GLYPHS.code),
        FL.h('span', { class: 'fl-win-title', text: 'Cobble Editor — dock_plan.rs' }),
        winCtl()),
      FL.h('div', { class: 'fl-win-tabs' },
        FL.h('span', { class: 'fl-win-tab on', text: 'dock_plan.rs' }),
        FL.h('span', { class: 'fl-win-tab', text: 'routes.rs' }),
        FL.h('span', { class: 'fl-win-tab', text: 'bay.rs' })),
      FL.h('div', { class: 'fl-code-body' },
        rows.map((parts, i) => FL.h('div', { class: 'fl-code-row' },
          FL.h('span', { class: 'fl-code-ln', text: String(i + 1) }),
          FL.h('span', { class: 'fl-code-tx' }, parts.length ? parts : ' ')))),
      FL.h('div', { class: 'fl-win-status' },
        FL.h('span', { text: 'main' }),
        FL.h('span', { text: 'Ln 12, Col 24 · UTF-8' })));
  }

  function notesWindow(rect) {
    return FL.h('div', { class: 'fl-win fl-win-notes', style: rect },
      FL.h('div', { class: 'fl-win-bar' },
        deskGlyph(GLYPHS.note),
        FL.h('span', { class: 'fl-win-title', text: 'Alder Notes — shift-notes.md' }),
        winCtl()),
      FL.h('div', { class: 'fl-notes-tools' },
        FL.h('span', { text: 'B' }), FL.h('span', { text: 'I' }), FL.h('span', { text: '•' }),
        FL.h('span', { class: 'fl-notes-saved', text: 'Saved locally' })),
      FL.h('div', { class: 'fl-notes-body' },
        FL.h('div', { class: 'fl-notes-h', text: 'Shift handover — Week 51' }),
        FL.h('div', { class: 'fl-notes-chk done' }, FL.h('i'), 'Verify seal on order 4417'),
        FL.h('div', { class: 'fl-notes-chk' }, FL.h('i'), 'Hold pallet 18 until cleared'),
        FL.h('div', { class: 'fl-notes-chk' }, FL.h('i'), 'Move truck C to West Gate'),
        FL.h('p', { class: 'fl-notes-p', text: 'Recheck cold-bay sensors before noon pickup.' }),
        FL.h('p', { class: 'fl-notes-p', text: 'Leave spare scanner on desk B.' })),
      FL.h('div', { class: 'fl-win-status' },
        FL.h('span', { text: 'Alder Notes' }),
        FL.h('span', { text: '6 lines' })));
  }

  function browserWindow(rect) {
    const row = (bay, ref, at, st, cls) => FL.h('div', { class: 'fl-web-row' },
      FL.h('span', { class: 'fl-web-bay', text: bay }),
      FL.h('span', { class: 'fl-web-ref', text: ref }),
      FL.h('span', { class: 'fl-web-at', text: at }),
      FL.h('span', { class: 'fl-web-pill ' + cls, text: st }));
    return FL.h('div', { class: 'fl-win fl-win-web', style: rect },
      FL.h('div', { class: 'fl-win-bar' },
        deskGlyph(GLYPHS.web),
        FL.h('span', { class: 'fl-win-title', text: 'Cove — Pinebrook Depot' }),
        winCtl()),
      FL.h('div', { class: 'fl-web-addr' },
        FL.h('span', { class: 'fl-web-nav', text: '←  →  ↻' }),
        FL.h('span', { class: 'fl-web-url', text: 'depot.pinebrook.local/docks' })),
      FL.h('div', { class: 'fl-web-body' },
        FL.h('div', { class: 'fl-web-head' },
          FL.h('span', { class: 'fl-web-h', text: 'Pinebrook Depot' }),
          FL.h('span', { class: 'fl-web-pill ok', text: 'West Gate open' })),
        FL.h('div', { class: 'fl-web-stats' },
          FL.h('div', { class: 'fl-web-stat' }, FL.h('b', { text: '14' }), FL.h('span', { text: 'Departures' })),
          FL.h('div', { class: 'fl-web-stat' }, FL.h('b', { text: '2' }), FL.h('span', { text: 'On hold' })),
          FL.h('div', { class: 'fl-web-stat' }, FL.h('b', { text: '09:30' }), FL.h('span', { text: 'Next pickup' }))),
        FL.h('div', { class: 'fl-web-list' },
          row('Bay 2', 'Northbound', '08:45', 'Cleared', 'ok'),
          row('Bay 6', 'Order 4417', '09:30', 'Loading', 'ok'),
          row('Bay 9', 'Order 4420', '10:15', 'On hold', 'warn'),
          row('Bay 11', 'Order 4431', '11:00', 'Waiting', ''),
          row('Bay 14', 'South loop', '11:45', 'Cleared', 'ok'))));
  }

  function shortcuts() {
    const item = (g, name) => FL.h('div', { class: 'fl-desk-ico' },
      FL.h('span', { class: 'fl-desk-ico-box' }, deskGlyph(g)),
      FL.h('span', { class: 'fl-desk-ico-name', text: name }));
    return FL.h('div', { class: 'fl-desk-icons', 'aria-hidden': 'true' },
      item(GLYPHS.folder, 'Captures'),
      item(GLYPHS.note, 'Notes'),
      item(GLYPHS.web, 'Depot'));
  }

  function taskbar() {
    const pin = (g, on) => FL.h('span', { class: on ? 'fl-tb-pin on' : 'fl-tb-pin' }, deskGlyph(g));
    return FL.h('div', { class: 'fl-taskbar', 'aria-hidden': 'true' },
      FL.h('div', { class: 'fl-tb-center' },
        pin(GLYPHS.grid, false),
        pin(GLYPHS.folder, false),
        pin(GLYPHS.code, true),
        pin(GLYPHS.note, true),
        pin(GLYPHS.web, true),
        pin(GLYPHS.term, false)),
      FL.h('div', { class: 'fl-tb-tray' },
        FL.h('span', { class: 'fl-tb-tip', 'data-tb-tip': '' }),
        FL.h('span', { class: 'fl-tb-dot', 'data-tb-rec': '' }),
        FL.h('span', { class: 'fl-tb-glyphs', text: '⌃  ▴  ▮' }),
        FL.h('div', { class: 'fl-tb-clock' },
          FL.h('span', { text: '09:42' }),
          FL.h('span', { text: '17 Dec' }))));
  }

  // desk: 1 = dark desktop, 0 = light desktop (for the > dark mode on beat).
  function applyLight(el, desk) {
    const p = `${(FL.clamp(desk) * 100).toFixed(1)}%`;
    const mix = (darkTok, lightTok) => `color-mix(in oklab, var(${darkTok}) ${p}, var(${lightTok}))`;
    el.style.setProperty('--w-bg', mix('--f-win', '--f-win-light'));
    el.style.setProperty('--w-bar', mix('--f-win-bar', '--f-win-bar-light'));
    el.style.setProperty('--w-line', mix('--f-win-line', '--f-win-line-light'));
    el.style.setProperty('--w-ink', mix('--f-win-ink', '--f-win-ink-light'));
    el.style.setProperty('--w-muted', mix('--f-win-muted', '--f-win-muted-light'));
    el.style.setProperty('--w-surface', mix('--f-win-surface', '--f-win-surface-light'));
    el.style.setProperty('--tb-bg', mix('--f-taskbar-bg', '--f-taskbar-bg-light'));
    el.style.setProperty('--tb-line', mix('--f-taskbar-line', '--f-taskbar-line-light'));
    el.style.setProperty('--tb-ink', mix('--f-taskbar-ink', '--f-taskbar-ink-light'));
    el.style.setProperty('--wp-base-now', mix('--f-wp-base', '--f-desk-light'));
    el.style.setProperty('--wp-a-now', mix('--f-wp-a', '--f-desk-light-glow'));
  }

  FL.desktop = { wallpaper, codeWindow, notesWindow, browserWindow, shortcuts, taskbar, applyLight };

  // A mount is `root` plus one element it owns; calling mount twice on a root returns a fresh, independent object.
  FL.mountEl = (root, cls) => root.appendChild(FL.h('div', { class: cls }));
})();
