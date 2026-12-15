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
    // Film-only tokens (DESIGN.md): the desktop, the keycaps, the headline, the ident.
    '--f-ground': '#0a0a0b',
    '--f-desk': '#111113',
    '--f-win': '#18181a',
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

  // A mount is `root` plus one element it owns; calling mount twice on a root returns a fresh, independent object.
  FL.mountEl = (root, cls) => root.appendChild(FL.h('div', { class: cls }));
})();
