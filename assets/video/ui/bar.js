// The launcher bar, rebuilt from apps/desktop/src/launcher (InputBar, ModeTabs, Results, ResultRow, DetailPane, StatusLine) and
// apps/desktop/src/query/QueryView.tsx. FL.bar.mount(root) returns { el, set(state) }; set is idempotent: the same state gives the same DOM.
//
// state = { open 0..1, query, caret, prefix, rows:[{icon, glyph?, title, subtitle, hint, in?}], selected,
//           answer: string | {text, reveal 0..1, provider?}, footer: {count?, hints?, toast?}, welcome?, placeholder? }
(function () {
  const { h, icon, sync, clamp, easeOut, highlight } = FL;

  // MODES: apps/desktop/src/launcher/reducer.ts:253-337 (prefix, label, placeholder, desc). Order is the tab order.
  const MODES = [
    { id: 'find', prefix: '/', label: 'Open', placeholder: 'Open an app, file or folder', desc: 'apps, programs, recent files, files and folders' },
    { id: 'commands', prefix: '>', label: 'Commands', placeholder: 'Run a command or web shortcut', desc: 'system, Windows settings, web shortcuts, media, ports and capture' },
    { id: 'calc', prefix: '=', label: 'Calc', placeholder: 'Math, units, currency or time zones', desc: 'math, units, currency, time zones and developer tools' },
    { id: 'query', prefix: '?', label: 'Ask', placeholder: 'Ask anything', desc: 'your AI providers' },
    { id: 'translate', prefix: '?=', label: 'Translate', placeholder: 'Text to translate', desc: 'text into your language, with your AI providers' },
    { id: 'windows', prefix: '@', label: 'Windows', placeholder: 'Switch to an open window', desc: 'open windows' },
    { id: 'snippets', prefix: ';', label: 'Snippets', placeholder: 'Paste a saved snippet', desc: 'saved text snippets' },
    { id: 'clipboard', prefix: '<', label: 'Clipboard', placeholder: 'Paste from clipboard history', desc: 'clipboard history' },
    { id: 'emoji', prefix: ':', label: 'Emoji', placeholder: 'Find an emoji or symbol', desc: 'emojis and symbols' },
  ];
  // InputBar.tsx:5-7: the placeholder of the blank "all" tab lists every prefix.
  const NONE_PLACEHOLDER = 'Search apps and commands, or type ' + MODES.map((m) => m.prefix).join(' ');
  // kinds.ts:4-34 GROUP and NAME, keyed here by icon name (an icon is a row kind).
  const GROUP = { app: 'Apps', file: 'Files', folder: 'Folders', command: 'Commands', calc: 'Results', ask: 'Results', snippet: 'Snippets', emoji: 'Symbols', window: 'Windows', clipboard: 'Clipboard' };
  const NAME = { app: 'Application', file: 'File', folder: 'Folder', command: 'Command', calc: 'Result', ask: 'Result', snippet: 'Snippet', emoji: 'Symbol', window: 'Window', clipboard: 'Clip' };
  // status.ts:20-34 NOUN: [singular, plural].
  const NOUN = { app: ['app', 'apps'], file: ['file', 'files'], folder: ['folder', 'folders'], command: ['command', 'commands'], calc: ['result', 'results'], ask: ['result', 'results'], snippet: ['snippet', 'snippets'], emoji: ['symbol', 'symbols'], window: ['window', 'windows'], clipboard: ['clip', 'clips'] };
  // shortcuts.ts: the foot labels of the keys each mode shows (Enter 'open', Enter 'ask' :98, 'translate' :131, 'focus' :107, 'paste' :121, 'copy' :138).
  const HINTS = {
    none: [['↑↓', 'move'], ['enter', 'open']],
    find: [['↑↓', 'move'], ['enter', 'open']],
    commands: [['↑↓', 'move'], ['enter', 'open']],
    calc: [['↑↓', 'move'], ['enter', 'copy']],
    query: [['enter', 'ask'], ['ctrl+t', 'model'], ['shift+tab', 'effort']],
    translate: [['enter', 'translate']],
    windows: [['↑↓', 'move'], ['enter', 'focus']],
    snippets: [['↑↓', 'move'], ['enter', 'paste']],
    clipboard: [['↑↓', 'move'], ['enter', 'paste']],
    emoji: [['↑↓', 'move'], ['enter', 'paste']],
  };

  const modeOf = (prefix) => MODES.find((m) => m.prefix === prefix) || null;
  const countText = (rows) => {
    const out = [];
    for (const r of rows) {
      const hit = out.find((c) => c.icon === r.icon);
      if (hit) hit.n += 1; else out.push({ icon: r.icon, n: 1 });
    }
    return out.map((c) => `${c.n} ${(NOUN[c.icon] || ['item', 'items'])[c.n === 1 ? 0 : 1]}`).join(' · ');
  };

  // Detail pane data of the selected row: detail.ts:80-103 (path / about fact), :150-199 (title, tag, open action).
  const detailOf = (row, mode) => {
    const kind = (row.hint || NAME[row.icon] || 'item').toLowerCase();
    const path = row.icon === 'file' || row.icon === 'folder' || row.icon === 'app';
    const facts = row.subtitle ? [{ label: path ? 'path' : 'about', value: row.subtitle }] : [];
    const label = mode && mode.id === 'calc' ? 'copy result' : row.icon === 'command' ? 'run' : 'open';
    return { title: row.title, tag: kind, facts, actions: [{ label, keys: 'enter', primary: true }] };
  };

  const rowEl = (r, selected, query) => {
    const title = h('span', { class: 'fl-row-title' });
    for (const s of highlight(r.title, query)) title.append(s.hit ? h('mark', { text: s.text }) : document.createTextNode(s.text));
    return h('div', { class: selected ? 'fl-row sel' : 'fl-row', role: 'option' },
      h('span', { class: 'fl-row-mark', text: selected ? '›' : '' }),
      h('span', { class: 'fl-row-glyph' }, r.glyph ? r.glyph : r.icon ? icon(r.icon) : null),
      title,
      h('span', { class: 'fl-row-meta', text: r.hint || NAME[r.icon] || '' }));
  };

  const listView = (s, mode) => {
    const left = h('div', { class: 'fl-left', role: 'listbox' });
    let prev = null;
    s.rows.forEach((r, i) => {
      const g = GROUP[r.icon] || '';
      if (g !== prev) left.append(h('div', { class: 'fl-group', text: `# ${g.toLowerCase()}` }));
      prev = g;
      left.append(rowEl(r, i === s.selected, s.q));
    });
    const right = h('div', { class: 'fl-right' });
    const sel = s.rows[s.selected];
    if (sel) {
      const d = detailOf(sel, mode);
      right.append(h('div', { class: 'fl-rh' }, h('h2', { class: 'fl-detail-title', text: d.title }), h('span', { class: 'fl-tag', text: d.tag })));
      if (d.facts.length) right.append(h('dl', { class: 'fl-facts' }, d.facts.map((f) => h('div', { class: 'fl-fact' }, h('dt', { text: f.label }), h('dd', { text: f.value })))));
      right.append(h('div', { class: 'fl-detail-acts' }, d.actions.map((a) => h('div', { class: 'fl-detail-act pri' }, a.label, h('span', { class: 'fl-detail-keys', text: a.keys })))));
    } else if (mode && !s.q.trim()) right.append(h('div', { class: 'fl-empty', text: mode.desc }));
    return h('div', { class: 'fl-split' }, left, right);
  };

  // QueryView.tsx:62-118: the right pane holds the question, the AI disclosure and the answer; the answer is its own node so reveal updates cheaply.
  const askView = (s, mode) => {
    const right = h('div', { class: 'fl-right' });
    if (s.q) right.append(h('div', { class: 'fl-query-q', text: s.q }));
    if (s.answer) right.append(h('p', { class: 'fl-ai-mark', text: ['AI answer', s.answer.provider || 'Local model'].join(' · ') }), h('div', { class: 'fl-answer', 'data-answer': '' }));
    else if (!s.q) right.append(h('div', { class: 'fl-empty', text: mode.desc }));
    return h('div', { class: 'fl-split' }, h('div', { class: 'fl-left' }), right);
  };

  // Welcome.tsx:15-35 (the blank "all" tab).
  const welcomeView = () => h('section', { class: 'fl-welcome' },
    h('h1', { class: 'fl-welcome-title', text: 'Flick' }),
    h('p', { text: 'Open apps, run commands, do math and ask your own AI from one bar.' }),
    h('ul', { class: 'fl-welcome-list' }, MODES.map((m) => h('li', {}, h('kbd', { text: m.prefix }), ' ' + m.label.toLowerCase(), h('span', { class: 'fl-welcome-desc', text: m.desc })))),
    h('p', { class: 'fl-welcome-keys' }, h('kbd', { text: 'ctrl+,' }), ' settings ', h('kbd', { text: 'f1' }), ' shortcuts'));

  function mount(root) {
    const prompt = h('span', { class: 'fl-prompt', text: '›' });
    const typed = h('span', { class: 'fl-typed' });
    const ph = h('span', { class: 'fl-placeholder' });
    const caret = h('span', { class: 'fl-caret' });
    const note = h('span', { class: 'fl-bar-note' });
    const input = h('div', { class: 'fl-inputbar' }, prompt, h('div', { class: 'fl-input' }, ph, typed, caret), note);
    const tabs = h('div', { class: 'fl-tabs fl-tabs-compact', role: 'tablist' });
    const body = h('div', { class: 'fl-launcher-body' });
    const brand = h('span', { class: 'fl-brand', text: 'Flick' });
    const count = h('span', { class: 'fl-count' });
    const acts = h('span', { class: 'fl-acts' });
    const foot = h('div', { class: 'fl-foot' }, brand, count, acts);
    const launcher = h('div', { class: 'fl-launcher' }, input, tabs, body, foot);
    const el = root.appendChild(h('div', { class: 'fl-bar' }, launcher));

    function set(state) {
      const s0 = state || {};
      const rows = s0.rows || [];
      const modeP = modeOf(s0.prefix || '');
      let q = s0.query || '';
      if (modeP && q.startsWith(modeP.prefix)) q = q.slice(modeP.prefix.length);
      const ans = s0.answer ? (typeof s0.answer === 'string' ? { text: s0.answer, reveal: 1 } : s0.answer) : null;
      const s = { rows, selected: s0.selected || 0, q, answer: ans };

      // reveal: InputBar's 120 ms drop (launcher.css:67-76, translateY -6px from opacity .85), made seekable.
      const open = clamp(s0.open == null ? 1 : s0.open);
      launcher.style.opacity = String(clamp(open * 2.5));
      launcher.style.transform = `translateY(${(-(1 - easeOut(open)) * FL.num('--l-sp-3')).toFixed(2)}px)`;

      // input bar (InputBar.tsx:27-60)
      prompt.textContent = modeP ? modeP.prefix : '›';
      ph.textContent = s0.placeholder || (modeP ? modeP.placeholder : NONE_PLACEHOLDER);
      ph.style.display = q === '' ? '' : 'none';
      typed.textContent = q;
      caret.style.visibility = s0.caret ? 'visible' : 'hidden';
      sync(note, `${!!modeP}|${q !== ''}`, () => (!modeP ? [h('em', { text: 'ctrl+,' }), ' settings'] : q !== '' ? [h('em', { text: 'esc' }), ' clear'] : []));

      // tabs (ModeTabs.tsx:19-62): compact, the selected one shows its name.
      sync(tabs, s0.prefix || '', () => [
        h('span', { class: 'fl-tab', 'aria-selected': String(!modeP), text: 'all' }),
        ...MODES.map((m) => h('span', { class: 'fl-tab', 'aria-selected': String(m === modeP) }, h('b', { text: m.prefix }), m === modeP ? m.label.toLowerCase() : null)),
        h('span', { class: 'bar-note fl-bar-note fl-tabs-note' }, h('em', { text: 'ctrl+1' }), '…', h('em', { text: '9' })),
      ]);

      // body
      const conv = modeP && (modeP.id === 'query' || modeP.id === 'translate');
      const view = s0.welcome ? 'welcome' : conv ? 'ask' : 'list';
      const sig = `${view}|${s0.prefix || ''}|${q}|${s.selected}|${rows.map((r) => `${r.icon}/${r.glyph || ''}/${r.title}/${r.hint || ''}/${r.subtitle || ''}`).join(';')}|${!!ans}`;
      sync(body, sig, () => (view === 'welcome' ? welcomeView() : view === 'ask' ? askView(s, modeP) : listView(s, modeP)));
      if (view === 'list') {
        const els = body.querySelectorAll('.fl-row');
        rows.forEach((r, i) => {
          const e = els[i];
          if (!e) return;
          const k = r.in == null ? 1 : clamp(r.in);
          e.style.opacity = String(k);
          e.style.transform = k < 1 ? `translateY(${((1 - k) * 4).toFixed(2)}px)` : '';
        });
      }
      // The Ask answer grows with `reveal`: whole characters, so the text itself is never animated (query.css:60-66).
      const ansEl = body.querySelector('[data-answer]');
      if (ansEl && ans) {
        const n = Math.round(ans.text.length * clamp(ans.reveal == null ? 1 : ans.reveal));
        ansEl.textContent = ans.text.slice(0, n);
        ansEl.classList.toggle('busy', n < ans.text.length);
      }

      // status line (StatusLine.tsx:16-46)
      const mid = modeP ? modeP.id : 'none';
      const f = s0.footer || {};
      count.textContent = f.count != null ? f.count : conv ? '' : countText(rows);
      const hints = f.hints || HINTS[mid].map(([keys, label]) => ({ keys, label }));
      sync(acts, JSON.stringify([hints, f.toast || '']), () => [
        f.toast ? h('span', { class: 'fl-copied', text: f.toast }) : null,
        ...hints.map((x) => h('span', { class: 'fl-act' }, h('span', { class: 'fl-hint-keys', text: x.keys }), ' ' + x.label)),
      ]);
    }
    return { el, set };
  }

  FL.bar = { mount, MODES };
})();
