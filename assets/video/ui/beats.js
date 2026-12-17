// The beats: one entry per script line, for both scripts. window.BEATS = { demo: [...26], reel: [...9] }.
// Every line describes exactly what is on screen while it is spoken, and every on-screen action is spoken.
// A beat is { h, subs, act }.
//   h     headline: 'text' with one *keyword*, `|` breaks a line; 'keep' leaves the last one up; '' shows none; or [{t, at}, ...]
//   subs  [[text, word], ...] sub-lines, each shown when the voice says `word`.
//   act   (t, c) -> { bar, keys, snip, snipShow, settings, ident, chips, desk, theme, cam }. Pure function of t; no clocks or randomness.
// c = { w(word) local time of the word, D local time the line hands over, span, P camera presets, mon(mx, my, s, fy) camera on the Snip monitor }.
(function () {
  const { clamp, seg, ease, lerp } = FL;
  const MODES = FL.bar.MODES;
  const SP = 0.085; // seconds per typed character

  // ---- typing helpers ----
  const rate = (len, t0, t1) => (t1 == null ? SP : clamp((t1 - t0) / Math.max(len - 1, 1), 0.015, SP));
  const nTyped = (txt, t, t0, t1) => clamp(Math.floor((t - t0) / rate(txt.length, t0, t1)) + 1, 0, txt.length);
  const endOf = (txt, t0, t1) => t0 + (txt.length - 1) * rate(txt.length, t0, t1);
  const prefixOf = (q) => MODES.reduce((best, m) => (q.startsWith(m.prefix) && m.prefix.length > best.length ? m.prefix : best), '');
  const land = (rows, t, t0) => rows.map((r, i) => ({ ...r, in: seg(t, t0 + i * 0.04, t0 + i * 0.04 + 0.12) }));
  const pickAt = (t, list, fallback) => {
    let val = fallback;
    if (list) list.forEach(([at, v]) => { if (t >= at) val = v; });
    return val;
  };

  // The bar over a line: steps [{text, t0, t1?, rows?, sel?, models?, modelAt?, effortAt?, answer?, translation?, toast?, lag?}].
  // o = { D, open0?, end 'close'|'erase'|'keep', closeLen?, closeAt?, ai?, clip?, aiAt? }.
  function seq(t, steps, o) {
    const list = steps.length ? steps : [{ text: '', t0: 0 }];
    let k = 0;
    list.forEach((s, j) => { if (s.t0 <= t) k = j; });
    const s = list[k], nxt = list[k + 1];
    const gone = nxt ? [nxt.t0 - 0.2, nxt.t0] : o.end === 'erase' ? [o.D - 0.28, o.D] : null;
    const full = s.text || '';
    let n = s.instant ? (t >= s.t0 ? full.length : 0) : nTyped(full, t, s.t0, s.t1);
    const typedAll = n === full.length;
    if (gone && !s.instant) n = Math.ceil(n * (1 - seg(t, gone[0], gone[1])));
    const q = full.slice(0, n);
    const live = typedAll && !(gone && !s.instant && t >= gone[0]);
    const showRows = s.rows && !(gone && !s.instant && t >= gone[0]) && (s.liveRows ? q.length > 0 : live);
    const at = s.instant ? s.t0 : endOf(full, s.t0, s.t1) + (s.lag == null ? 0.06 : s.lag);
    let open = o.open0 == null ? 1 : seg(t, o.open0, o.open0 + 0.12);
    if (o.end === 'close') open *= 1 - seg(t, o.D - (o.closeLen || 0.3), o.D);
    if (o.closeAt != null) open *= 1 - seg(t, o.closeAt, o.closeAt + 0.25);
    const ai = o.aiAt != null ? t >= o.aiAt : !!o.ai;
    const modelIndex = pickAt(t, s.modelAt, 0);
    const effort = pickAt(t, s.effortAt, 'auto');
    const ans = live && s.answer && (s.answer.showAt == null || t >= s.answer.showAt)
      ? {
          text: s.answer.text,
          reveal: seg(t, s.answer.from == null ? at + 0.15 : s.answer.from, s.answer.to),
          provider: s.answer.provider,
          model: s.answer.model,
        }
      : null;
    const tr = live && s.translation && t >= s.translation.at ? s.translation : null;
    return {
      open, query: q, caret: true, prefix: prefixOf(q), selected: s.sel || 0,
      ai, clip: !!o.clip,
      models: s.models || [], modelIndex, effort,
      rows: showRows ? land(s.rows, t, s.liveRows ? s.t0 : at) : [],
      answer: ans,
      translation: tr,
      footer: s.toast && t >= s.toast[0] ? { toast: s.toast[1] } : {},
    };
  }

  // Keycaps: down 60 ms, up 90 ms, shown from 120 ms before the press to 750 ms after it.
  const K = (t, list) => {
    for (const [keys, t0] of list) {
      if (t >= t0 - 0.12 && t <= t0 + 0.72) {
        return {
          keys,
          press: seg(t, t0, t0 + 0.06) * (1 - seg(t, t0 + 0.2, t0 + 0.29)),
          show: seg(t, t0 - 0.12, t0 - 0.02) * (1 - seg(t, t0 + 0.52, t0 + 0.72)),
        };
      }
    }
    return { keys: [] };
  };

  // Camera keyframes with smooth in-out easing between neighbours.
  const kf = (t, list) => {
    if (t <= list[0][0]) return list[0][1];
    for (let i = 1; i < list.length; i++) {
      if (t <= list[i][0]) {
        const [a, ca] = list[i - 1], [b, cb] = list[i], k = ease(seg(t, a, b));
        return { s: lerp(ca.s, cb.s, k), x: lerp(ca.x, cb.x, k), y: lerp(ca.y, cb.y, k) };
      }
    }
    return list[list.length - 1][1];
  };
  const push = (cam, t, c) => ({ ...cam, s: cam.s * (1 + 0.03 * clamp((t + 0.45) / (c.D + 0.45))) });
  const themes = (t, list) => {
    let k = 0;
    list.forEach((s, j) => { if (s[0] <= t) k = j; });
    const to = list[k][1], from = k ? list[k - 1][1] : to;
    return { selected: to, theme: { from, to, k: k ? ease(seg(t, list[k][0], list[k][0] + 0.45)) : 1 } };
  };
  // Switches: [id, offAt, onAt] (on until offAt, off until onAt); or [id, onAt] (off until onAt).
  const flicks = (t, list) => Object.fromEntries(list.map(([id, a, b]) => [id, b == null ? t >= a : !(t >= a && t < b)]));

  // ---- fixture rows and models (true to app formats and labels) ----
  const cmd = (title, subtitle) => ({ icon: 'command', title, subtitle, hint: 'Command' });
  const R = {
    kg: [{ icon: 'calc', title: '5.51 lb', subtitle: '2.5 kg to lb', hint: 'Result' }],
    inv: [
      { icon: 'file', title: 'invoice-march.pdf', subtitle: 'C:\\Users\\Public\\Documents\\invoice-march.pdf', hint: 'File' },
      { icon: 'file', title: 'Inventory.xlsx', subtitle: 'C:\\Users\\Public\\Documents\\Inventory.xlsx', hint: 'File' },
      { icon: 'folder', title: 'Invoices', subtitle: 'C:\\Users\\Public\\Documents\\Invoices', hint: 'Folder' },
      { icon: 'app', title: 'Invoicer', subtitle: 'C:\\Program Files\\Invoicer', hint: 'Application' },
    ],
    dark: [
      cmd('Dark mode on', 'Switch between dark and light'),
      cmd('Dark mode off', 'Switch between dark and light'),
      cmd('Toggle dark mode', 'Switch between dark and light'),
    ],
    port: [cmd('Port 3000', 'Show what is using port 3000')],
    lock: [cmd('Lock', 'Lock this PC')],
    time: [{ icon: 'calc', title: '3:30 am', subtitle: '5pm IST in PST', hint: 'Result' }],
    cur: [{ icon: 'calc', title: '₹20,812.50', subtitle: '250 USD to INR · live rate', hint: 'Result' }],
    sign: [
      { icon: 'snippet', title: 'Signature', subtitle: 'Best, Sam', hint: 'Snippet' },
      { icon: 'snippet', title: 'Sign-off', subtitle: 'Thanks, and talk soon.', hint: 'Snippet' },
    ],
    party: [
      { icon: 'emoji', glyph: '🎉', title: 'party popper', subtitle: 'tada, celebration, confetti', hint: 'Symbol' },
      { icon: 'emoji', glyph: '🥳', title: 'partying face', subtitle: 'party, hat, horn', hint: 'Symbol' },
      { icon: 'emoji', glyph: '🎊', title: 'confetti ball', subtitle: 'party, celebration', hint: 'Symbol' },
    ],
    notes: [{ icon: 'window', title: 'Shift handover — Week 51', subtitle: 'Alder Notes — shift-notes.md', hint: 'Window' }],
    clip: [
      { icon: 'clipboard', title: 'hello@example.com', hint: 'Clip' },
      { icon: 'clipboard', title: 'Meeting notes', hint: 'Clip' },
      { icon: 'clipboard', title: 'https://example.com', hint: 'Clip' },
    ],
  };
  // Ask fixtures: Ollama (local, no effort levels) + Anthropic (config.rs:706 default model, supports effort).
  const ASK_MODELS = [
    { label: 'Ollama/local-model', provider: 'Ollama', model: 'local-model', local: true, efforts: [] },
    { label: 'Anthropic/claude-haiku-5-5', provider: 'Anthropic', model: 'claude-haiku-5-5', local: false, efforts: ['low', 'high'] },
  ];
  const ASKQ = '? what does chmod 755 mean';
  const CHMOD = 'It sets permissions: the owner can read, write and run the file; everyone else can read and run it.';
  const TRANS_FIXTURE = {
    target: 'English',
    sourceLang: 'French',
    source: 'bonjour',
    natural: 'Hello',
    literal: 'Good day',
    provider: 'Local model',
  };

  // ---- beat helpers ----
  const drop = (h, extra = {}) => ({
    h, subs: [],
    act: (t, c) => ({
      keys: K(t, [[['Alt', 'Space'], -0.4]]),
      bar: seq(t, [], { D: c.D, open0: -0.3, ai: extra.ai }),
      desk: extra.desk,
      cam: push(c.P.bar, t, c),
    }),
  });
  const bar = (h, subs, keys, steps, o = {}) => ({
    h, subs,
    act: (t, c) => ({
      keys: K(t, keys(c)),
      bar: seq(t, steps(c), { D: c.D, end: o.end, closeLen: o.closeLen, closeAt: o.closeAt && o.closeAt(c), ai: o.ai, clip: o.clip }),
      cam: o.cam ? o.cam(t, c) : push(c.P.bar, t, c),
      ...(o.extra ? o.extra(t, c) : {}),
    }),
  });

  // ---- demo, 26 lines ----
  const demo = [
    // Ch 1: Hook
    // 1: "Alt Space. Two point five kilos in pounds: five point five one."
    {
      h: '', subs: [],
      act: (t, c) => ({
        keys: K(t, [[['Alt', 'Space'], -0.35]]),
        bar: seq(t, [{ text: '= 2.5 kg to lb', t0: c.w('two'), t1: c.w('pounds') + 0.1, rows: R.kg }], { D: c.D, open0: -0.25, end: 'erase' }),
        cam: push(c.P.bar, t, c),
      }),
    },
    // Ch 2: Meet
    // 2: "This is Flick. Flick to anything."
    {
      h: [{ t: 'This is *Flick.*' }, { t: 'Flick to *anything.*', at: 'anything' }], subs: [],
      act: (t, c) => ({
        bar: seq(t, [], { D: c.D }),
        cam: kf(t, [[-0.45, c.P.bar], [c.w('anything') - 0.3, c.P.bar], [c.w('anything') + 0.55, c.P.wide]]),
      }),
    },
    // 3: "Free, open source, for Windows, with new Mac and Linux apps."
    {
      h: 'keep',
      subs: [['Free and *open source*', 'free'], ['Windows · Mac · *Linux* (new)', 'windows']],
      act: (t, c) => ({
        bar: seq(t, [], { D: c.D, end: 'close' }),
        cam: c.P.wide,
        chips: [c.w('windows'), c.w('mac'), c.w('linux')].map((w) => seg(t, w, w + 0.3) * (1 - seg(t, c.D - 0.35, c.D))),
      }),
    },
    // Ch 3: Open
    // 4: "Open the bar over your desktop."
    drop('Open the *bar*'),
    // 5: "Slash, then inv: files, folders, and apps."
    bar(
      '*/* then *inv*',
      [['*Files*', 'files'], ['*Folders*', 'folders'], ['*Apps*', 'apps']],
      (c) => [[['/'], c.w('slash')]],
      (c) => [{ text: '/inv', t0: c.w('slash') + 0.05, t1: c.w('letters'), rows: R.inv }],
      { end: 'close' },
    ),
    // Ch 4: Commands
    // 6: "Want dark mode without digging through Settings?"
    {
      h: 'Dark mode, *no digging.*', subs: [],
      act: (t, c) => ({
        keys: K(t, [[['Alt', 'Space'], -0.4]]),
        bar: seq(t, [], { D: c.D, open0: -0.3 }),
        desk: 1 - ease(seg(t, -0.45, 0.15)),
        cam: push(c.P.bar, t, c),
      }),
    },
    // 7: "Greater-than dark mode on flips it. Check a port, or lock."
    {
      h: '*>* commands',
      subs: [['*Dark mode on*', 'dark'], ['*Port 3000*', 'port'], ['*Lock*', 'lock']],
      act: (t, c) => {
        const flip = c.w('flips');
        return {
          keys: K(t, [[['>'], c.w('greater')], [['Enter'], flip - 0.05]]),
          bar: seq(t, [
            { text: '> dark mode on', t0: c.w('greater') + 0.05, t1: c.w('mode') + 0.1, lag: 0.02, rows: R.dark, toast: [flip, 'Dark mode on'] },
            { text: '> port 3000', t0: c.w('check') - 0.15, t1: c.w('port') - 0.1, lag: 0.02, rows: R.port },
            { text: '> lock', t0: c.w('lock') - 0.26, t1: c.w('lock') - 0.08, lag: 0.02, rows: R.lock },
          ], { D: c.D, end: 'close', closeLen: 0.15 }),
          desk: ease(seg(t, flip, flip + 0.45)),
          cam: kf(t, [[-0.45, c.P.bar], [flip - 0.1, c.P.bar], [flip + 0.5, c.P.wide], [c.w('check') - 0.2, c.P.wide], [c.w('check') + 0.35, c.P.bar]]),
        };
      },
    },
    // Ch 5: Calc
    // 8: "Need another time zone or rate?"
    drop('Time zones & *rates*'),
    // 9: "Equals converts five p.m. India to Pacific, and two fifty dollars to rupees."
    bar(
      '*=* answers',
      [['*5pm IST → PST*', 'india', 'two'], ['*250 USD → INR*', 'two']],
      (c) => [[['='], c.w('equals')]],
      (c) => [
        { text: '= 5pm ist in pst', t0: c.w('equals') + 0.05, t1: c.w('california') - 0.08, lag: 0.02, rows: R.time },
        { text: '= 250 usd in inr', t0: c.w('two') - 0.12, t1: c.w('dollars') - 0.05, lag: 0.02, rows: R.cur },
      ],
      { end: 'close', closeLen: 0.15 },
    ),
    // Ch 6: Ask
    // 10: "Without a provider, question mark and question-equals stay hidden."
    {
      h: 'No *?* until you add one',
      subs: [['*No provider* yet', 'provider'], ['*? and ?=* hidden', 'hidden']],
      act: (t, c) => ({
        keys: K(t, [[['Alt', 'Space'], -0.35]]),
        bar: seq(t, [], { D: c.D, open0: -0.25, ai: false, closeAt: c.D - 0.28 }),
        cam: push(c.P.bar, t, c),
      }),
    },
    // 11: "Add one in Settings, and both appear."
    {
      h: 'Add a *provider*',
      subs: [['*Settings > Providers*', 'settings'], ['*? and ?=* appear', 'show']],
      act: (t, c) => {
        const back = c.w('they') - 0.12;
        return {
          keys: K(t, [[['Ctrl', ','], -0.15]]),
          settings: {
            page: 'providers',
            open: seg(t, -0.25, 0.2) * (1 - seg(t, back - 0.15, back + 0.08)),
            scroll: 0,
            on: flicks(t, [['ollama', c.w('add') + 0.2], ['anthropic', c.w('in') + 0.25]]),
          },
          bar: t >= back ? seq(t, [], { D: c.D, open0: back, ai: true }) : undefined,
          cam: kf(t, [[-0.45, c.P.set], [back - 0.2, c.P.set], [back + 0.25, c.P.bar]]),
        };
      },
    },
    // 12: "Question mark asks. Ctrl T switches model; Shift Tab, effort; Enter answers."
    {
      h: '*?* Ask',
      subs: [['*Ctrl+T* model', 'control'], ['*Shift+Tab* effort', 'shift'], ['*Enter* answers', 'enter']],
      act: (t, c) => {
        const tCtrl = c.w('control'), tShift = c.w('shift'), tEnter = c.w('enter');
        return {
          keys: K(t, [[['?'], c.w('question')], [['Ctrl', 'T'], tCtrl], [['Shift', 'Tab'], tShift], [['Enter'], tEnter]]),
          bar: seq(t, [{
            text: ASKQ, t0: c.w('question') + 0.05, t1: c.w('asks') + 0.25,
            models: ASK_MODELS,
            modelAt: [[tCtrl + 0.06, 1]],
            effortAt: [[tShift + 0.06, 'low']],
            answer: { text: CHMOD, showAt: tEnter + 0.05, from: tEnter + 0.08, to: c.w('answer') + 0.75, provider: 'Anthropic', model: 'claude-haiku-5-5' },
          }], { D: c.D, ai: true, end: 'close' }),
          cam: push(c.P.bar, t, c),
        };
      },
    },
    // Ch 7: Snip
    // 13: "Snip keeps offline tools separate from AI, each with its own switch and hotkey."
    {
      h: '*Snip* settings',
      subs: [['*Offline tools* on', 'plain'], ['*AI tools* off', 'ai'], ['Switch + *hotkey*', 'switch']],
      act: (t, c) => ({
        keys: K(t, [[['Ctrl', ','], -0.15]]),
        settings: {
          page: 'snip',
          open: seg(t, -0.25, 0.25) * (1 - seg(t, c.D - 0.25, c.D)),
          scroll: lerp(120, 390, ease(seg(t, c.w('tools'), c.w('each') + 0.25))),
          on: {},
        },
        cam: c.P.set,
      }),
    },
    // 14: "Alt Shift T copies text offline."
    {
      h: '*Alt+Shift+T* copy text',
      subs: [['Offline *OCR*', 'right']],
      act: (t, c) => {
        const d0 = 0.2, d1 = c.w('copies') - 0.05;
        return {
          keys: K(t, [[['Alt', 'Shift', 'T'], -0.2]]),
          snip: { kind: 'text', area: 'rectangle', dim: seg(t, -0.2, 0.08), draw: seg(t, d0, d1), card: seg(t, c.w('copies'), c.w('copies') + 0.3) },
          snipShow: seg(t, -0.35, -0.05),
          cam: kf(t, [[-0.45, c.mon(960, 540, 0.9, 0.6)], [d0, c.mon(960, 520, 0.95, 0.58)]]),
        };
      },
    },
    // 15: "Alt Shift S screenshots to clipboard and folder: rectangle, window, or screen."
    {
      h: '*Alt+Shift+S* screenshot',
      subs: [['*Rectangle*', 'box'], ['*Window*', 'window'], ['*Screen*', 'whole']],
      act: (t, c) => {
        const tWin = c.w('window'), tOr = c.w('or') - 0.05, tWhole = c.w('whole') - 0.05, tScr = c.w('screen', 2), tClip = c.w('clipboard');
        const area = t >= tWhole ? 'screen' : t >= tWin ? 'window' : 'rectangle';
        const showToast = seg(t, tClip, tClip + 0.25) * (1 - seg(t, c.w('box') - 0.15, c.w('box')));
        return {
          keys: K(t, [[['Alt', 'Shift', 'S'], -0.2], [['Tab'], tWin - 0.05]]),
          snip: { kind: 'shot', area, dim: 1, draw: 1, card: t >= tWhole ? seg(t, tScr + 0.15, tScr + 0.35) : showToast },
          snipShow: 1,
          cam: kf(t, [[-0.45, c.mon(960, 520, 0.95, 0.58)], [tWin - 0.1, c.mon(960, 540, 0.92, 0.58)], [tOr, c.mon(960, 540, 0.92, 0.58)], [tWhole + 0.15, c.mon(960, 540, 0.65, 0.575)]]),
        };
      },
    },
    // 16: "Alt Shift C copies hex colour. Alt Shift R records until pressed again or Escape."
    {
      h: [{ t: '*Alt+Shift+C* colour' }, { t: '*Alt+Shift+R* record', at: 'alt#2' }],
      subs: [['Hex *#D9822B*', 'hex', 'stage:1'], ['*Same key* or *Esc* stops', 'records']],
      act: (t, c) => {
        const tRecKey = c.w('alt', 2);
        const isRec = t >= tRecKey;
        const tStop = c.w('escape');
        const tRecStart = c.w('records') + 0.3;
        if (t < -0.18) {
          return {
            keys: K(t, []),
            snip: { kind: 'shot', area: 'screen', dim: 1, draw: 1, card: 1 },
            snipShow: 1,
            cam: c.mon(960, 540, 0.65, 0.575),
          };
        }
        if (!isRec) {
          return {
            keys: K(t, [[['Alt', 'Shift', 'C'], 0.0]]),
            snip: { kind: 'colour', dim: 1, loupe: seg(t, -0.12, 0.12), card: seg(t, c.w('hex'), c.w('hex') + 0.28) },
            snipShow: 1,
            cam: kf(t, [[-0.18, c.mon(960, 540, 0.65, 0.575)], [0.18, c.mon(960, 520, 0.95, 0.58)]]),
          };
        }
        const recording = t >= tRecStart && t < tStop;
        const secs = Math.max(1, Math.min(9, Math.floor(t - tRecStart) + 1));
        return {
          keys: K(t, [[['Alt', 'Shift', 'R'], tRecKey], [['Esc'], tStop]]),
          snip: {
            kind: 'record', area: 'rectangle',
            dim: recording ? 0 : t >= tStop ? 0.35 : 1,
            draw: seg(t, tRecKey + 0.15, tRecStart - 0.05),
            rec: recording ? 1 : 0,
            recTime: `00:0${secs}`,
            stopped: t >= tStop,
            card: t >= tStop ? seg(t, tStop + 0.1, tStop + 0.35) : 0,
          },
          snipShow: 1,
          cam: c.mon(960, 520, 0.95, 0.58),
        };
      },
    },
    // 17: "AI stays off by default. Alt Shift A sends a screenshot and shows its translation beside the original."
    {
      h: [{ t: 'AI stays *off*' }, { t: '*Alt+Shift+A* AI snip', at: 'alt' }],
      subs: [['*Off* by default', 'off', 'stage:1'], ['*Original* + translation', 'translation']],
      act: (t, c) => {
        const tKey = c.w('alt');
        const d0 = tKey + 0.15, d1 = c.w('screenshot') + 0.05;
        const showCard = seg(t, c.w('translation') - 0.25, c.w('translation') + 0.15);
        const setOpen = t < tKey + 0.05 ? seg(t, -0.25, 0.1) * (1 - seg(t, tKey - 0.12, tKey + 0.05)) : 0;
        return {
          keys: K(t, [[['Alt', 'Shift', 'A'], tKey]]),
          settings: setOpen > 0 ? { page: 'snip', open: setOpen, scroll: 390, on: {} } : undefined,
          snip: t >= tKey - 0.08 ? { kind: 'ai_shot', area: 'rectangle', dim: seg(t, tKey - 0.08, tKey + 0.12), draw: seg(t, d0, d1), card: showCard } : undefined,
          snipShow: t >= tKey - 0.08 ? seg(t, tKey - 0.08, tKey + 0.12) * (1 - seg(t, c.D - 0.3, c.D)) : 0,
          cam: kf(t, [[-0.45, c.P.set], [tKey - 0.15, c.P.set], [tKey + 0.15, c.mon(960, 540, 0.9, 0.58)], [d1, c.mon(960, 520, 0.95, 0.58)]]),
        };
      },
    },
    // Ch 8: Small things
    // 18: "What else is in the bar?"
    drop('What *else?*', { ai: true }),
    // 19: "Semicolon pastes snippets. Colon, emoji. At-sign, windows. Question-equals translates."
    bar(
      'Four more *prefixes.*',
      [['*;* snippets', 'semicolon'], ['*:* emoji', 'colon'], ['*@* windows', 'atsign'], ['*?=* translate', 'questionequals']],
      (c) => [[[';'], c.w('semicolon')], [[':'], c.w('colon')], [['@'], c.w('atsign')], [['?', '='], c.w('questionequals')]],
      (c) => [
        { text: '; sig', t0: c.w('semicolon') + 0.05, t1: c.w('semicolon') + 0.35, lag: 0.02, liveRows: true, rows: R.sign, toast: [c.w('snippet'), 'Pasted'] },
        { text: ': party', t0: c.w('colon') + 0.05, t1: c.w('colon') + 0.45, lag: 0.02, liveRows: true, rows: R.party, toast: [c.w('emoji'), 'Pasted'] },
        { text: '@ shift', t0: c.w('atsign') + 0.05, t1: c.w('atsign') + 0.45, lag: 0.02, liveRows: true, rows: R.notes },
        { text: '?= bonjour', t0: c.w('questionequals') + 0.05, t1: c.w('translates') - 0.18, lag: 0.02, translation: { ...TRANS_FIXTURE, at: c.w('translates') - 0.05 } },
      ],
      { ai: true, end: 'close', closeLen: 0.15 },
    ),
    // 20: "Less-than shows clipboard history, local only, off until switched on."
    {
      h: '*<* clipboard',
      subs: [['*Local only*', 'stays'], ['*Off* by default', 'off']],
      act: (t, c) => {
        const sw = c.w('off') - 0.15;
        return {
          keys: K(t, [[['<'], c.w('less')]]),
          bar: seq(t, [{ text: '<', t0: c.w('less') + 0.05, rows: R.clip }], { D: c.D, ai: true, clip: true, closeAt: sw - 0.1 }),
          settings: { page: 'prefixes', open: seg(t, sw - 0.1, sw + 0.25) * (1 - seg(t, c.D - 0.25, c.D)), scroll: 350, on: flicks(t, [['clipboard', c.w('switch')]]) },
          cam: kf(t, [[-0.45, c.P.bar], [sw - 0.2, c.P.bar], [sw + 0.35, c.P.set]]),
        };
      },
    },
    // Ch 9: Yours
    // 21: "Ctrl comma opens Settings."
    { h: '*Your* way', subs: [], act: (t, c) => ({ keys: K(t, [[['Ctrl', ','], -0.15]]), settings: { page: 'appearance', open: seg(t, -0.25, 0.25), selected: 0 }, theme: { from: 0, to: 0, k: 1 }, cam: c.P.set }) },
    // 22: "Dark Modern is default. Pick another theme, or import a VS Code one."
    {
      h: 'Dark Modern, *or yours*',
      subs: [['*Dark Modern*', 'dark'], ['*Another theme*', 'another'], ['*Import VS Code*', 'bring']],
      act: (t, c) => {
        const th = themes(t, [[-99, 0], [c.w('another'), 10], [c.w('bring') + 0.2, 0]]);
        const scr = lerp(250, 500, ease(seg(t, c.w('bring') - 0.2, c.w('bring') + 0.3)));
        return {
          settings: { page: 'appearance', open: 1, selected: th.selected, scroll: scr, on: {} },
          theme: th.theme,
          cam: c.P.set,
        };
      },
    },
    // 23: "Every feature is a switch. No telemetry, no account."
    {
      h: [{ t: 'Every feature a *switch.*' }, { t: '', at: 'no' }],
      capHide: ['No telemetry.', 'No account.'],
      subs: [],
      act: (t, c) => {
        const startPref = -0.05;
        const out = c.w('no') - 0.12;
        if (t < startPref) {
          return {
            settings: { page: 'appearance', open: 1, selected: 0, scroll: 500, on: {} },
            theme: { from: 0, to: 0, k: 1 },
            cam: c.P.set,
          };
        }
        return {
          settings: {
            page: 'prefixes',
            open: 1 - seg(t, out - 0.15, out + 0.15),
            scroll: 0,
            on: flicks(t, [['nlfind', 0.2, 0.7], ['math', 0.5, 1.0], ['devutils', 0.8, 1.3]]),
          },
          titleCard: {
            show: seg(t, out - 0.05, out + 0.15) * (1 - seg(t, c.D - 0.15, c.D)),
            lines: [
              { t: 'No *telemetry.*', k: seg(t, out, c.w('telemetry') + 0.15) },
              { t: 'No *account.*', k: seg(t, c.w('account') - 0.12, c.w('account') + 0.18) },
            ],
          },
          cam: kf(t, [[-0.45, c.P.set], [out - 0.2, c.P.set], [out + 0.4, c.P.wide]]),
        };
      },
    },
    // Ch 10: Get it
    // 24: "Free and open source. GitHub, and flicksearch dot app."
    {
      h: '*Flick.*',
      subs: [['Free and *open source*', 'free'], ['*github.com/akshit-bansal11/flick*', 'github'], ['*flicksearch.app*', 'flicksearch']],
      act: (t, c) => ({ ident: { t: Math.min(t + 0.45, 1.95), show: 1 }, cam: c.P.wide }),
    },
    // 25: "Mac and Linux are new, so report rough edges."
    {
      h: 'keep',
      subs: [['Windows · Mac · Linux', 'mac'], ['*Mac and Linux* are new', 'new']],
      act: (t, c) => ({
        ident: { t: 1.95, show: 1 - seg(t, c.D - 0.1, c.D) },
        cam: kf(t, [[-0.45, c.P.wide], [c.D - 0.4, c.P.wide], [c.D, c.P.bar]]),
      }),
    },
    // 26: "Flick to anything."
    {
      h: 'Flick to *anything.*', subs: [],
      act: (t, c) => ({
        keys: K(t, [[['Alt', 'Space'], -0.4]]),
        ident: { t: 1.95, show: 1 - seg(t, -0.45, -0.1) },
        bar: seq(t, [], { D: c.D, open0: -0.3, end: 'close', closeLen: 0.6 }),
        cam: push(c.P.bar, t, c),
      }),
    },
  ];

  // ---- reel, 9 lines ----
  const reel = [
    // 1: "Alt Space. Two point five kilos in pounds: five point five one."
    {
      h: '', subs: [],
      act: (t, c) => ({
        keys: K(t, [[['Alt', 'Space'], -0.35]]),
        bar: seq(t, [{ text: '= 2.5 kg to lb', t0: c.w('two'), t1: c.w('pounds') + 0.1, rows: R.kg }], { D: c.D, open0: -0.25, end: 'erase' }),
        cam: push(c.P.bar, t, c),
      }),
    },
    // 2: "This is Flick. Open source, for Windows, with new Mac and Linux."
    {
      h: 'This is *Flick.*',
      subs: [['Free and *open source*', 'open'], ['Windows · Mac · *Linux* (new)', 'windows']],
      act: (t, c) => ({
        bar: seq(t, [], { D: c.D }),
        cam: kf(t, [[-0.45, c.P.bar], [c.w('windows') - 0.2, c.P.bar], [c.w('windows') + 0.55, c.P.wide], [c.D - 0.4, c.P.wide], [c.D, c.P.bar]]),
        chips: [c.w('windows'), c.w('mac'), c.w('linux')].map((w) => seg(t, w, w + 0.3) * (1 - seg(t, c.D - 0.35, c.D))),
      }),
    },
    // 3: "Slash finds files, folders, and apps."
    bar('*/* files, folders, apps', [], (c) => [[['/'], -0.1]], (c) => [{ text: '/inv', t0: 0.05, t1: c.w('files') + 0.2, rows: R.inv }], { end: 'erase' }),
    // 4: "Greater-than flips dark mode, checks a port, or locks."
    {
      h: '*>* commands', subs: [],
      act: (t, c) => {
        const flip = c.w('flips');
        return {
          keys: K(t, [[['>'], -0.1], [['Enter'], flip]]),
          bar: seq(t, [
            { text: '> dark mode on', t0: 0.02, t1: Math.max(0.25, flip - 0.15), lag: 0.02, rows: R.dark, toast: [flip, 'Dark mode on'] },
            { text: '> port 3000', t0: c.w('checks') - 0.15, t1: c.w('port') - 0.1, lag: 0.02, rows: R.port },
            { text: '> lock', t0: c.w('locks') - 0.32, t1: c.w('locks') - 0.1, lag: 0.02, rows: R.lock },
          ], { D: c.D, end: 'close', closeLen: 0.15 }),
          desk: 1 - ease(seg(t, -0.45, -0.05)) + ease(seg(t, flip, flip + 0.35)),
          cam: push(c.P.bar, t, c),
        };
      },
    },
    // 5: "Equals handles time zones and currency."
    bar(
      '*=* answers', [], (c) => [[['='], -0.1]],
      (c) => [
        { text: '= 5pm ist in pst', t0: -0.05, instant: true, rows: R.time },
        { text: '= 250 usd in inr', t0: c.w('and') - 0.05, instant: true, rows: R.cur },
      ],
      { end: 'close', closeLen: 0.15 },
    ),
    // 6: "Add a provider and question mark asks. Ctrl T switches model; Shift Tab, effort."
    {
      h: '*?* your own AI',
      subs: [['*Ctrl+T* model', 'control'], ['*Shift+Tab* effort', 'shift']],
      act: (t, c) => {
        const tBar = c.w('question') - 0.12;
        const tCtrl = c.w('control'), tShift = c.w('shift');
        return {
          keys: K(t, [[['?'], c.w('question')], [['Ctrl', 'T'], tCtrl], [['Shift', 'Tab'], tShift]]),
          settings: t < tBar ? {
            page: 'providers', open: seg(t, -0.25, 0.1) * (1 - seg(t, tBar - 0.1, tBar)),
            scroll: 0, on: flicks(t, [['ollama', c.w('add') + 0.15], ['anthropic', c.w('provider')]]),
          } : undefined,
          bar: t >= tBar ? seq(t, [{
            text: ASKQ, t0: tBar + 0.05, t1: c.w('asks') + 0.25,
            models: ASK_MODELS,
            modelAt: [[tCtrl + 0.05, 1]],
            effortAt: [[tShift + 0.05, 'low']],
            answer: { text: CHMOD, showAt: c.w('asks') + 0.25, from: c.w('asks') + 0.3, to: c.D - 0.15, provider: 'Anthropic', model: 'claude-haiku-5-5' },
          }], { D: c.D, open0: tBar, ai: true, end: 'close' }) : undefined,
          cam: kf(t, [[-0.45, c.P.set], [tBar - 0.12, c.P.set], [tBar + 0.2, c.P.bar]]),
        };
      },
    },
    // 7: "Snip offline: text, screenshot, colour, record. AI screenshot translate stays off."
    {
      h: '*Snip* offline + optional AI',
      subs: [['*Alt+Shift+T/S/C/R*', 'text', 'its'], ['*Alt+Shift+A* off by default', 'ai']],
      act: (t, c) => {
        const tText = c.w('text'), tShot = c.w('screenshot'), tCol = c.w('colour'), tRec = c.w('record'), tAiShow = c.w('its') - 0.05;
        if (t >= tAiShow) {
          return {
            settings: {
              page: 'snip',
              open: seg(t, tAiShow, tAiShow + 0.2) * (1 - seg(t, c.D - 0.25, c.D)),
              scroll: 390,
              on: {},
            },
            snipShow: 0,
            cam: c.P.set,
          };
        }
        if (t >= tRec) {
          return {
            keys: K(t, [[['Alt', 'Shift', 'R'], tRec]]),
            snip: { kind: 'record', area: 'rectangle', dim: 0, draw: 1, rec: 1, recTime: '00:02' },
            snipShow: 1,
            cam: c.mon(960, 520, 0.95, 0.58),
          };
        }
        if (t >= tCol) {
          return {
            keys: K(t, [[['Alt', 'Shift', 'C'], tCol]]),
            snip: { kind: 'colour', dim: 1, loupe: 1, card: seg(t, tCol + 0.15, tCol + 0.35) },
            snipShow: 1,
            cam: c.mon(960, 520, 0.95, 0.58),
          };
        }
        if (t >= tShot) {
          return {
            keys: K(t, [[['Alt', 'Shift', 'S'], tShot]]),
            snip: { kind: 'shot', area: 'window', dim: 1, draw: 1, card: seg(t, tShot + 0.18, tShot + 0.36) },
            snipShow: 1,
            cam: c.mon(960, 520, 0.95, 0.58),
          };
        }
        return {
          keys: K(t, [[['Alt', 'Shift', 'T'], tText - 0.25]]),
          snip: { kind: 'text', area: 'rectangle', dim: seg(t, -0.2, 0.05), draw: seg(t, 0.0, Math.max(0.25, tText)), card: seg(t, tText, tText + 0.25) },
          snipShow: seg(t, -0.25, 0.0),
          cam: c.mon(960, 520, 0.95, 0.58),
        };
      },
    },
    // 8: "Every feature is a switch. No telemetry, no account."
    {
      h: '*Switches.* No *telemetry.*',
      subs: [['No *account*', 'account']],
      act: (t, c) => ({
        settings: { page: 'prefixes', open: seg(t, -0.25, 0.25) * (1 - seg(t, c.D - 0.25, c.D)), scroll: 0, on: flicks(t, [['nlfind', 0.35, 0.9], ['recent', 0.65, 1.2], ['math', 0.95, 1.5], ['devutils', 1.25, 1.8]]) },
        cam: c.P.set,
      }),
    },
    // 9: "Flick to anything. Free on GitHub and flicksearch dot app."
    {
      h: 'Flick to *anything.*',
      subs: [['*github.com/akshit-bansal11/flick*', 'github'], ['*flicksearch.app*', 'flicksearch']],
      act: (t, c) => ({
        keys: K(t, [[['Alt', 'Space'], -0.4]]),
        bar: seq(t, [], { D: c.D, open0: -0.3, end: 'close', closeLen: 0.6 }),
        cam: push(c.P.bar, t, c),
      }),
    },
  ];

  window.BEATS = { demo, reel };
})();
