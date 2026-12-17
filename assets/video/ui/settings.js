// Settings, rebuilt from apps/desktop/src/settings (Nav.tsx, Section.tsx, Appearance.tsx, ThemeList.tsx, Prefixes.tsx, OnOff.tsx, icons.tsx,
// settings.css, themes.css). The window is 960 x 640 inside (src-tauri/src/tray.rs:69). FL.settings.mount(root) returns { el, set(state) }.
//
// state = { page 'appearance' | 'prefixes' | 'snip' | 'providers', open 0..1, selected (theme id or index), hover (theme id or index), scheme 'dark'|'light'|'system',
//           saved (id of the saved dark theme, default 'dark-modern'), scroll (px of the page), on {featureId: bool} }
// The selected theme re-colours the whole window, as the app does while the picker previews (Appearance.tsx applyTheme). set is idempotent.
(function () {
  const { h, sync, clamp, easeOut } = FL;

  // Roles per theme: {bg, panel, text, muted, accent, sel, line, surface, accentText, onAccent}. Values are the Rust seeds
  // (crates/launcher-core/src/theme/registry.rs:56-78 and :88-111; seeds/ports.json); Dark and Light Modern are resolved
  // (apps/desktop/src/tokens.css:41-65). Where a seed sets no line, surface, accent-text or on-accent, they are derived below.
  const mix = (a, b, p) => `color-mix(in oklab, ${a} ${p}%, ${b})`;
  const T = (id, name, tag, dark, r) => {
    const line = r.line || mix(r.panel, r.text, 85);
    const surface = r.surface || mix(r.panel, r.text, 90);
    return { id, name, tag, dark, roles: { ...r, line, surface, accentText: r.accentText || mix(r.accent, r.text, 45), onAccent: r.onAccent || (dark ? '#000000' : '#ffffff') } };
  };
  const THEMES = [
    T('dark-modern', 'Dark Modern', 'IDE', true, { bg: '#181818', panel: '#1f1f1f', text: '#cccccc', muted: '#a1a1a1', accent: '#0078d4', sel: '#04395e', line: '#2b2b2b', surface: '#313131', accentText: '#5ca9e3', onAccent: '#000000' }),
    T('light-modern', 'Light Modern', 'IDE', false, { bg: '#f8f8f8', panel: '#ffffff', text: '#3b3b3b', muted: '#3b3b3b', accent: '#005fb8', sel: '#e8e8e8', line: '#e5e5e5', surface: '#f2f2f2', accentText: '#005fb8', onAccent: '#ffffff' }),
    T('flick-dusk', 'Flick Dusk', 'Flick', true, { bg: 'oklch(0.195 0.006 75)', panel: 'oklch(0.228 0.007 75)', text: 'oklch(0.93 0.01 80)', muted: 'oklch(0.75 0.012 75)', accent: 'oklch(0.76 0.12 42)', sel: 'oklch(0.31 0.02 50)', line: 'oklch(0.36 0.008 75)', surface: 'oklch(0.268 0.008 75)', accentText: 'oklch(0.76 0.12 42)', onAccent: 'oklch(0.2 0.01 60)' }),
    T('flick-day', 'Flick Day', 'Flick', false, { bg: 'oklch(0.972 0.006 85)', panel: 'oklch(0.99 0.004 85)', text: 'oklch(0.25 0.01 70)', muted: 'oklch(0.47 0.012 70)', accent: 'oklch(0.55 0.15 38)', sel: 'oklch(0.905 0.03 55)', line: 'oklch(0.84 0.01 80)', surface: 'oklch(0.944 0.008 82)', accentText: 'oklch(0.55 0.15 38)', onAccent: '#ffffff' }),
    T('one-dark-pro', 'One Dark Pro', 'IDE', true, { bg: '#21252b', panel: '#282c34', text: '#abb2bf', muted: '#abb2bf', accent: '#404754', sel: '#2c313a' }),
    T('one-light', 'One Light', 'IDE', false, { bg: '#eaeaeb', panel: '#fafafa', text: '#383a42', muted: '#383a42', accent: '#5871ef', sel: '#dbdbdc' }),
    T('dracula', 'Dracula', 'IDE', true, { bg: '#21222c', panel: '#282a36', text: '#f8f8f2', muted: '#f8f8f2', accent: '#44475a', sel: '#44475a' }),
    T('nord', 'Nord', 'IDE', true, { bg: '#2e3440', panel: '#2e3440', text: '#d8dee9', muted: '#c7cdd8', accent: '#82b7c6', sel: '#88c0d0', line: '#3b4252' }),
    T('gruvbox-dark', 'Gruvbox Dark', 'IDE', true, { bg: '#282828', panel: '#282828', text: '#ebdbb2', muted: '#ebdbb2', accent: '#375758', sel: '#32302f', line: '#3c3836' }),
    T('tokyo-night', 'Tokyo Night', 'IDE', true, { bg: '#16161e', panel: '#1a1b26', text: '#a9b1d6', muted: '#515670', accent: '#385191', sel: '#202330', line: '#101014' }),
    T('catppuccin-mocha', 'Catppuccin Mocha', 'IDE', true, { bg: '#181825', panel: '#1e1e2e', text: '#cdd6f4', muted: '#cdd6f4', accent: '#cba6f7', sel: '#313244' }),
    T('solarized-dark', 'Solarized Dark', 'IDE', true, { bg: '#00212b', panel: '#002b36', text: '#839496', muted: '#839496', accent: '#197271', sel: '#005a6f' }),
  ];

  // Nav.tsx:4-14 PAGES; icons.tsx:13-52 SHAPES (stroke 1.75).
  const PAGES = [
    ['general', 'General', 'Launcher'], ['appearance', 'Appearance', 'Launcher'], ['prefixes', 'Prefixes', 'Launcher'], ['snip', 'Snip', 'Launcher'],
    ['providers', 'Providers', 'AI'], ['models', 'Models', 'AI'], ['engine', 'Decision engine', 'AI'], ['integrations', 'Integrations', 'Connect'], ['about', 'About', null],
  ];
  const SHAPES = {
    general: '<path d="M4 7h8M18 7h2M4 17h2M12 17h8"/><circle cx="15" cy="7" r="3"/><circle cx="9" cy="17" r="3"/>',
    appearance: '<circle cx="12" cy="12" r="8"/><path d="M12 4a8 8 0 0 1 0 16z" fill="currentColor"/>',
    prefixes: '<rect x="4" y="4" width="16" height="16" rx="4"/><path d="M14 8.5l-4 7"/>',
    snip: '<path d="M7 3v14h14M3 7h14v14"/>',
    providers: '<path d="M12 3l2.2 6.8L21 12l-6.8 2.2L12 21l-2.2-6.8L3 12l6.8-2.2z"/>',
    models: '<rect x="4" y="5" width="16" height="14" rx="2"/><path d="M8 10h8M8 14h5"/>',
    engine: '<circle cx="6" cy="5" r="2"/><circle cx="6" cy="19" r="2"/><circle cx="18" cy="12" r="2"/><path d="M6 7v10M6 10a2 2 0 0 0 2 2h8"/>',
    integrations: '<path d="M9 3v5M15 3v5M7 8h10v3a5 5 0 0 1-10 0zM12 16v5"/>',
    about: '<circle cx="12" cy="12" r="9"/><path d="M12 11v5M12 8h.01"/>',
  };
  const ico = (name, cls = 's-ico') => {
    const svg = FL.svg('svg', { class: 'fl-' + cls, viewBox: '0 0 24 24', fill: 'none', stroke: 'currentColor', 'stroke-width': '1.75', 'stroke-linecap': 'round', 'stroke-linejoin': 'round' });
    svg.innerHTML = SHAPES[name];
    return svg;
  };

  const nav = (active) => {
    const n = h('nav', { class: 'fl-s-nav' }, h('div', { class: 'fl-s-nav-head' }, h('span', { class: 'fl-s-nav-brand' }), 'Settings'));
    PAGES.forEach(([id, label, group], i) => {
      if (group && group !== PAGES[i - 1]?.[2]) n.append(h('div', { class: 'fl-s-nav-group', text: group }));
      n.append(h('div', { class: 'fl-s-nav-item' + (id === 'about' ? ' end' : ''), 'aria-current': id === active ? 'page' : null }, ico(id), h('span', { text: label })));
    });
    return n;
  };
  const header = (icon, title, lede) => h('header', { class: 'fl-s-head' }, h('span', { class: 'fl-s-tile' }, ico(icon)),
    h('div', {}, h('h1', { class: 'fl-s-h1', text: title }), h('p', { class: 'fl-s-lede', text: lede })));
  const section = (title, ...rows) => h('section', { class: 'fl-s-sec' }, h('h2', { class: 'fl-s-h2', text: title }), h('div', { class: 'fl-s-card' }, ...rows));
  const srow = (label, desc, ctl, value) => h('div', { class: 'fl-sr' }, h('div', {}, h('div', { class: 'fl-sr-label', text: label }), h('p', { class: 'fl-sr-desc', text: desc })), h('div', { class: 'fl-sr-ctl' }, value, ctl));
  // OnOff.tsx:13-26: the On or Off text, then the track and knob.
  const sw = (on) => h('span', { class: 'fl-sw' + (on ? ' on' : '') }, h('span', { class: 'fl-sw-state', text: on ? 'On' : 'Off' }), h('i', { class: 'fl-sw-track' }));

  // Appearance.tsx:113-161 (page) and ThemeList.tsx:131-210 (picker).
  function appearance(s) {
    const seg = ['system', 'dark', 'light'];
    const SEG = { system: 'System', dark: 'Dark', light: 'Light' };
    const tiles = THEMES.map((t, i) => h('div', { class: 'fl-tp-opt' + (i === s.hi ? ' hover' : ''), 'aria-selected': String(i === s.sel), style: tm(t.roles) },
      h('span', { class: 'fl-tp-sw' }, h('i'), h('i'), h('i'), h('i'), h('i')),
      h('span', { class: 'fl-tp-name' }, h('b', { text: t.name }), h('span', { class: 'fl-tp-check', text: i === s.sel ? '✓' : '' })),
      h('span', { class: 'fl-tp-meta' }, h('span', { text: t.tag }), t.id === s.saved ? h('span', { class: 'fl-tp-cur', text: 'Current' }) : null)));
    const chips = ['All', 'Dark', 'Light', 'Flick', 'IDE ports', 'Imported'].map((c, i) => h('span', { class: 'fl-tp-chip', 'aria-pressed': String(i === 0), text: c }));
    return [
      header('appearance', 'Appearance', 'Pick one, or one for dark and one for light.'),
      section('Mode', srow('Colour scheme', 'System follows the Windows setting; dark and light force one of the two themes below.',
        h('span', { class: 'fl-seg' }, seg.map((k) => h('span', { class: 'fl-seg-opt' + (k === s.scheme ? ' on' : ''), text: SEG[k] }))))),
      section('Dark theme', srow('Current theme', 'Used when the colour scheme is dark. Change opens a filterable list with a live preview.', h('span', { class: 'fl-btn' }, 'Change'), nameOf(s.saved))),
      h('section', { class: 'fl-s-sec' }, h('h2', { class: 'fl-s-h2', text: 'Choose dark theme' }), h('div', { class: 'fl-s-card' },
        h('div', { class: 'fl-tp' },
          h('div', { class: 'fl-tp-filter' }, h('span', { class: 'fl-tp-ph', text: 'Filter themes' }), h('span', { class: 'fl-tp-keys', text: '↑↓ preview · Enter apply · Esc revert' })),
          h('div', { class: 'fl-tp-chips' }, chips),
          h('div', { class: 'fl-tp-list' }, tiles)))),
      section('Light theme', srow('Current theme', 'Used when the colour scheme is light. Change opens a filterable list with a live preview.', h('span', { class: 'fl-btn' }, 'Change'), 'Light Modern')),
      section('Import', srow('VS Code theme', 'Reads a theme file, shows how each colour maps, and saves it after you confirm.', h('span', { class: 'fl-btn' }, 'Import VS Code theme…'))),
    ];
  }
  // themes.css .tp-opt reads --tm-*: the tile's own roles.
  const tm = (r) => ({ '--tm-panel': r.panel, '--tm-sel': r.sel, '--tm-text': r.text, '--tm-muted': r.muted, '--tm-accent': r.accent, '--tm-line': r.line, '--tm-bg': r.bg });

  // Prefixes.tsx:98-150 with prefixGroups.ts:15-42; feature titles and descriptions are the Rust strings (crates/features/src/*/mod.rs).
  const GROUPS = [
    { key: '/', label: 'Open', desc: 'apps, programs, recent files, files and folders', toggle: 'Files and folders', features: [['nlfind', 'Natural-language finder', 'Find files by describing them. Opens only a clear winner of a safe type; engines are optional.'], ['recent', 'Recent files', 'Show the files you opened lately at the top of Open when their name matches.']] },
    { key: '=', label: 'Calc', desc: 'math, units, currency, time zones and developer tools', features: [['math', 'Inline math and units', 'Results while you type after `=`: math, units, time zones and currency.'], ['devutils', 'Developer utilities', 'After `=`: UUID, ULID, passwords, base64, URL encoding, SHA hashes, timestamps and JSON.']] },
    { key: '<', label: 'Clipboard', desc: 'clipboard history', features: [['clipboard', 'Clipboard history', 'After `<`: paste something you copied earlier. Stored on this PC only; off by default.']] },
    { key: ':', label: 'Emoji', desc: 'emojis and symbols', features: [['emoji', 'Emoji and symbols', 'After `:`: find emojis and symbols by name, paste them, or look up Alt codes.']] },
  ];
  const sentence = (t) => t.charAt(0).toUpperCase() + t.slice(1);
  function prefixes(s) {
    return [header('prefixes', 'Prefixes', 'Each prefix searches its own modules. A module that is off stops completely.'),
      ...GROUPS.map((g) => h('section', { class: 'fl-s-sec' },
        h('h2', { class: 'fl-s-h2 fl-f-head' }, h('span', { class: 'fl-f-key', text: g.key }), g.label),
        h('p', { class: 'fl-s-cap', text: sentence(g.desc) }),
        h('div', { class: 'fl-s-card' },
          g.toggle ? srow(g.toggle, 'Turns this search on or off. Off stops it completely.', sw(s.on['mode:' + g.key] !== false)) : null,
          ...g.features.map(([id, title, d]) => srow(title, sentence(d), sw(s.on[id] != null ? s.on[id] : id !== 'clipboard'))))))];
  }

  // Keycaps rendered inline inside Settings > Snip rows.
  const kcaps = (combo) => combo
    ? h('span', { class: 'fl-s-kcap' }, combo.split('+').map((k) => h('kbd', { class: 'fl-s-kbd', text: k })))
    : h('span', { class: 'fl-s-cap', text: 'Not set' });

  // Settings > Snip: apps/desktop/src/settings/Snip.tsx, snipGroups.ts, crates/features/src/snip.rs.
  const SNIP_ROWS = [
    ['text', 'Copy text', 'Reads the text in an area or a window and copies it. Works offline.', 'Alt+Shift+T', true],
    ['shot', 'Screenshot', 'Copies an area, a window or the screen and saves it to the capture folder. (png · rectangle)', 'Alt+Shift+S', true],
    ['colour', 'Copy colour', 'Copies the colour of the pixel you click. (hex)', 'Alt+Shift+C', true],
    ['record', 'Record', 'Records an area, a window or the screen to the capture folder. Same hotkey or Esc stops.', 'Alt+Shift+R', true],
  ];
  const SNIP_AI_ROWS = [
    ['ai_text', 'Text to AI', 'Reads text locally, then sends it with your prompt to your model. Off until you turn it on.', '', false],
    ['ai_shot', 'Screenshot to AI', 'Sends the image of an area with your prompt to your model. Off until you turn it on.', 'Alt+Shift+A', false],
    ['ai_video', 'Recording to AI', 'Records like Record, then sends the whole recording to your model. Off until you turn it on.', '', false],
  ];
  function snipPage(s) {
    const r = ([id, title, desc, key, dflt]) => srow(title, desc, sw(s.on[id] != null ? s.on[id] : dflt), kcaps(key));
    return [
      header('snip', 'Snip', 'Offline hotkeys for text, screenshots, colours and recording. Optional AI functions are separate and off by default.'),
      section('Capture folder', srow('Saves to', 'Pictures\\Flick', h('span', { class: 'fl-btn', text: 'Change' }))),
      section('Offline tools', ...SNIP_ROWS.map(r)),
      section('AI tools (off by default)', ...SNIP_AI_ROWS.map(r)),
    ];
  }

  // Settings > Providers: apps/desktop/src/settings/Providers.tsx:18-22, crates/providers/src/presets.rs:67-158.
  const PROV_GROUPS = [
    ['Local', [
      ['ollama', 'Ollama', 'Runs on this computer at localhost.', 'Not running'],
      ['lmstudio', 'LM Studio', 'Runs on this computer at localhost.', 'Not running'],
    ]],
    ['Your own key', [
      ['anthropic', 'Anthropic', 'Uses your own API key, sent only to api.anthropic.com.', 'No key'],
      ['openai', 'OpenAI', 'Uses your own API key, sent only to api.openai.com.', 'No key'],
    ]],
  ];
  function providersPage(s) {
    return [
      header('providers', 'Providers', 'Flick ships no models and no keys. ? and ?= appear in the bar once a provider is turned on.'),
      ...PROV_GROUPS.map(([title, rows]) => section(title,
        ...rows.map(([id, name, desc, pill]) => {
          const isOn = !!s.on[id];
          const shownPill = isOn ? (id === 'ollama' ? 'Detected' : 'Key saved') : pill;
          return srow(name, desc, sw(isOn), h('span', { class: 'fl-s-pill' + (isOn ? ' ok' : ''), text: shownPill }));
        }))),
    ];
  }

  const nameOf = (id) => (THEMES.find((t) => t.id === id) || THEMES[0]).name;
  const idx = (v, dflt) => (typeof v === 'number' ? v : v == null ? dflt : THEMES.findIndex((t) => t.id === v));

  function mount(root) {
    const main = h('main', { class: 'fl-s-main' });
    const shell = h('div', { class: 'fl-s-shell' });
    const title = h('div', { class: 'fl-titlebar', text: 'Flick Settings' });
    const el = root.appendChild(h('div', { class: 'fl-settings' }, title, shell));
    function set(state) {
      const s0 = state || {};
      const page = s0.page || 'appearance';
      const sel = idx(s0.selected, 0);
      const s = { sel, hi: idx(s0.hover, -1), scheme: s0.scheme || 'dark', saved: s0.saved || 'dark-modern', on: s0.on || {} };
      // The selected theme paints the whole window (Appearance.tsx applyTheme); only the Appearance page previews.
      const t = THEMES[sel] || THEMES[0];
      const r = page === 'appearance' ? t.roles : THEMES[0].roles;
      const v = { bg: r.bg, panel: r.panel, surface: r.surface, sel: r.sel, line: r.line, text: r.text, muted: r.muted, accent: r.accent, 'accent-text': r.accentText, 'on-accent': r.onAccent };
      for (const k of Object.keys(v)) el.style.setProperty('--l-' + k, v[k]);
      el.style.setProperty('--l-muted-strong', 'var(--l-muted)');
      const open = clamp(s0.open == null ? 1 : s0.open);
      el.style.opacity = String(clamp(open * 2.5));
      el.style.transform = `translateY(${((1 - easeOut(open)) * 24).toFixed(2)}px) scale(var(--f-settings-scale))`;

      const sig = `${page}|${s.sel}|${s.hi}|${s.scheme}|${s.saved}|${JSON.stringify(s.on)}`;
      sync(shell, sig, () => {
        const content = page === 'prefixes' ? prefixes(s) : page === 'snip' ? snipPage(s) : page === 'providers' ? providersPage(s) : appearance(s);
        main.replaceChildren(h('div', { class: 'fl-s-page' }, ...content));
        return [nav(page), main];
      });
      main.scrollTop = 0;
      main.firstChild.style.transform = `translateY(${-(s0.scroll == null ? (page === 'appearance' ? 250 : 0) : s0.scroll)}px)`;
    }
    set({});
    return { el, set };
  }

  FL.settings = { mount, THEMES };
})();
