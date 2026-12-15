// The beats: one entry per script line, for both scripts (the storyboard). window.BEATS = { demo: [...24], reel: [...9] }.
// A beat is { h, subs, act }.
//   h     headline: 'text' with one *keyword*, `|` breaks a line; 'keep' leaves the last one up; '' shows none; or a list of {t, at} stages
//         (each replaces the last, `at` is the spoken word it lands on).
//   subs  [[text, word], ...] sub-lines, each shown when the voice says `word`.
//   act   (t, c) -> the state of every module at t seconds from the line's first word (t runs from -0.45, the lead-in before the line).
//         { bar, keys, snip, snipShow, settings, ident, chips, desk, theme, cam }. A pure function: no clocks, no randomness.
// c = { w(word) local time of the word, D local time the line hands over, span, P camera presets, mon(mx, my, s, fy) a camera on the Snip monitor }.
(function () {
  const { clamp, seg, ease, lerp } = FL;
  const MODES = FL.bar.MODES;
  const SP = 0.09; // seconds per typed character, as the sound cues are laid out

  // ---- typing: the text appears character by character between two times ----
  const rate = (len, t0, t1) => (t1 == null ? SP : clamp((t1 - t0) / Math.max(len - 1, 1), 0.03, SP));
  const nTyped = (txt, t, t0, t1) => clamp(Math.floor((t - t0) / rate(txt.length, t0, t1)) + 1, 0, txt.length);
  const endOf = (txt, t0, t1) => t0 + (txt.length - 1) * rate(txt.length, t0, t1);
  const prefixOf = (q) => MODES.reduce((best, m) => (q.startsWith(m.prefix) && m.prefix.length > best.length ? m.prefix : best), '');
  // Rows land staggered 40 ms apart.
  const land = (rows, t, t0) => rows.map((r, i) => ({ ...r, in: seg(t, t0 + i * 0.04, t0 + i * 0.04 + 0.12) }));

  // The bar over a line: steps [{text, t0, t1?, rows?, sel?, answer?{text, to, from?}, toast?[time, label], lag?}], each typed from t0 and wiped
  // 250 ms before the next one. o = { D, open0 (time the bar drops in; absent = already open), end 'close'|'erase'|'keep', closeLen, closeAt }.
  function seq(t, steps, o) {
    const list = steps.length ? steps : [{ text: '', t0: 0 }];
    let k = 0;
    list.forEach((s, j) => { if (s.t0 <= t) k = j; });
    const s = list[k], nxt = list[k + 1];
    const gone = nxt ? [nxt.t0 - 0.25, nxt.t0] : o.end === 'erase' ? [o.D - 0.3, o.D] : null;
    const full = s.text || '';
    let n = nTyped(full, t, s.t0, s.t1);
    const typedAll = n === full.length;
    if (gone) n = Math.ceil(n * (1 - seg(t, gone[0], gone[1])));
    const q = full.slice(0, n);
    const live = typedAll && !(gone && t >= gone[0]);
    const at = endOf(full, s.t0, s.t1) + (s.lag == null ? 0.06 : s.lag);
    let open = o.open0 == null ? 1 : seg(t, o.open0, o.open0 + 0.12);
    if (o.end === 'close') open *= 1 - seg(t, o.D - (o.closeLen || 0.3), o.D);
    if (o.closeAt != null) open *= 1 - seg(t, o.closeAt, o.closeAt + 0.25);
    return {
      open, query: q, caret: true, prefix: prefixOf(q), selected: s.sel || 0,
      rows: live && s.rows ? land(s.rows, t, at) : [],
      answer: live && s.answer ? { text: s.answer.text, reveal: seg(t, s.answer.from == null ? at + 0.15 : s.answer.from, s.answer.to), provider: 'Local model' } : null,
      footer: s.toast && t >= s.toast[0] ? { toast: s.toast[1] } : {},
    };
  }

  // Keycaps: down 60 ms, up 90 ms, shown from 120 ms before the press to 750 ms after it.
  const K = (t, list) => {
    for (const [keys, t0] of list) {
      if (t >= t0 - 0.12 && t <= t0 + 0.75) return { keys, press: seg(t, t0, t0 + 0.06) * (1 - seg(t, t0 + 0.2, t0 + 0.29)), show: seg(t, t0 - 0.12, t0 - 0.02) * (1 - seg(t, t0 + 0.55, t0 + 0.75)) };
    }
    return { keys: [] };
  };

  // Camera: [[time, cam], ...] with the in-out ease between neighbours. push is the slow drift on a held bar.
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
  const push = (cam, t, c) => ({ ...cam, s: cam.s * (1 + 0.035 * clamp((t + 0.45) / (c.D + 0.45))) });

  // Theme switch: [[time, themeIndex], ...] -> the selected tile and the stage tokens cross-fading from the last to the new one.
  const themes = (t, list) => {
    let k = 0;
    list.forEach((s, j) => { if (s[0] <= t) k = j; });
    const to = list[k][1], from = k ? list[k - 1][1] : to;
    return { selected: to, theme: { from, to, k: k ? ease(seg(t, list[k][0], list[k][0] + 0.45)) : 1 } };
  };
  // Switches: [[id, offAt, onAt]]: on until offAt, off until onAt. The clipboard one is the reverse (off by default): [id, onAt].
  const flicks = (t, list) => Object.fromEntries(list.map(([id, a, b]) => [id, b == null ? t >= a : !(t >= a && t < b)]));

  // ---- the rows the film types for (names are invented and ordinary; the values are what the app returns) ----
  const cmd = (title, subtitle) => ({ icon: 'command', title, subtitle, hint: 'Command' });
  const R = {
    kg: [{ icon: 'calc', title: '5.51 lb', subtitle: '2.5 kg to lb', hint: 'Result' }],
    inv: [
      { icon: 'file', title: 'invoice-march.pdf', subtitle: 'C:\\Users\\Public\\Documents\\invoice-march.pdf', hint: 'File' },
      { icon: 'file', title: 'Inventory.xlsx', subtitle: 'C:\\Users\\Public\\Documents\\Inventory.xlsx', hint: 'File' },
      { icon: 'folder', title: 'Invoices', subtitle: 'C:\\Users\\Public\\Documents\\Invoices', hint: 'Folder' },
      { icon: 'app', title: 'Invoicer', subtitle: 'C:\\Program Files\\Invoicer', hint: 'Application' },
    ],
    dark: [cmd('Dark mode on', 'Switch Windows to the dark colour mode'), cmd('Dark mode off', 'Switch Windows to the light colour mode'), cmd('Toggle dark mode', 'Flip between dark and light')],
    port: [cmd('Port 3000', 'Show what is using port 3000')],
    lock: [cmd('Lock', 'Lock this PC')],
    time: [{ icon: 'calc', title: '3:30 am', subtitle: '5pm IST in PST', hint: 'Result' }],
    cur: [{ icon: 'calc', title: '250 USD to INR', subtitle: 'Converted at the live rate', hint: 'Result' }], // no figure: a rate is not written in this file
    sign: [{ icon: 'snippet', title: 'Sign-off', subtitle: 'Thanks, and talk soon.', hint: 'Snippet' }],
    rocket: [{ icon: 'emoji', title: 'rocket', subtitle: 'Symbol', hint: 'Symbol' }],
    notes: [{ icon: 'window', title: 'Meeting notes', subtitle: 'Text editor', hint: 'Window' }],
    clip: [
      { icon: 'clipboard', title: 'hello@example.com', hint: 'Clip' },
      { icon: 'clipboard', title: 'Meeting notes', hint: 'Clip' },
      { icon: 'clipboard', title: 'https://example.com', hint: 'Clip' },
    ],
  };
  const CHMOD = { text: 'It sets permissions: the owner can read, write and run the file; everyone else can read and run it.' };
  const ASKQ = '? what does chmod 755 mean';

  // ---- beat factories ----
  // The bar drops in empty on Alt+Space (the sound cue is 0.4 s before the line, the whoosh 0.3 s).
  const drop = (h) => ({ h, subs: [], act: (t, c) => ({ keys: K(t, [[['Alt', 'Space'], -0.4]]), bar: seq(t, [], { D: c.D, open0: -0.3 }), cam: push(c.P.bar, t, c) }) });
  // A line on the bar with typed steps: steps(c) builds them from the word times.
  const bar = (h, subs, keys, steps, o = {}) => ({
    h, subs,
    act: (t, c) => ({
      keys: K(t, keys(c)),
      bar: seq(t, steps(c), { D: c.D, end: o.end, closeAt: o.closeAt && o.closeAt(c) }),
      cam: o.cam ? o.cam(t, c) : push(c.P.bar, t, c),
      ...(o.extra ? o.extra(t, c) : {}),
    }),
  });

  // Snip: the box is drawn, the card rises, the mode flips with the words (copy, translate, ask, colour).
  const snipBeat = (h, subs, colour, keyT) => ({
    h, subs,
    act: (t, c) => {
      const tc = c.w('copy'), tt = c.w('translate') - 0.05, ta = c.w('ask') - 0.05, tl = colour ? c.w('colour') - 0.05 : 1e9;
      const mode = t >= tl ? 'colour' : t >= ta ? 'ask' : t >= tt ? 'translate' : 'copy';
      const card = mode === 'colour' ? seg(t, tl + 0.7, tl + 1.1) : mode === 'translate' ? seg(t, tt + 0.05, tt + 0.5) : mode === 'copy' ? seg(t, tc, tc + 0.35) : 0;
      const copied = mode === 'translate' && t > tt + 1.1 ? 'Copy natural' : mode === 'colour' && t > tl + 1.5 ? 'Copy hex' : '';
      const draw0 = c.w('drag'), draw1 = c.w('box') + 0.5;
      const near = c.mon(700, 540, 1.5), far = c.mon(1100, 640, 1.3);
      return {
        keys: K(t, [[['Ctrl', 'Alt', 'C'], keyT]]),
        snip: { dim: seg(t, -0.2, 0.1), mode, draw: seg(t, draw0, draw1), card, copied, loupe: seg(t, tl, tl + 0.25) },
        snipShow: 1 - seg(t, c.D - 0.35, c.D),
        cam: kf(t, [[-0.45, c.mon(960, 540, 0.9, 0.62)], [draw0 - 0.3, c.mon(960, 540, 0.9, 0.62)], [draw0 + 0.2, near], [tl - 0.1, near], [tl + 0.5, far]]),
      };
    },
  });

  // ---- the demo, 24 lines ----
  const demo = [
    // Hook
    { h: '', subs: [], act: (t, c) => ({ keys: K(t, [[['Alt', 'Space'], -0.4]]), bar: seq(t, [{ text: '= 2.5 kg to lb', t0: c.w('two'), rows: R.kg }], { D: c.D, open0: -0.3, end: 'erase' }), cam: push(c.P.bar, t, c) }) },
    // Meet
    { h: [{ t: 'This is *Flick.*' }, { t: 'Flick to *anything.*', at: 'anything' }], subs: [], act: (t, c) => ({ bar: seq(t, [], { D: c.D }), cam: kf(t, [[-0.45, c.P.bar], [c.w('anything') - 0.3, c.P.bar], [c.w('anything') + 0.6, c.P.wide]]) }) },
    { h: 'keep', subs: [['Free and *open source*', 'free'], ['Apps · files · maths · *your own AI*', 'apps'], ['Windows · Mac · *Linux*', 'windows']],
      act: (t, c) => ({ bar: seq(t, [], { D: c.D, end: 'close' }), cam: c.P.wide, chips: [c.w('windows'), c.w('mac'), c.w('linux')].map((w) => seg(t, w, w + 0.3) * (1 - seg(t, c.D - 0.35, c.D))) }) },
    // Open
    drop('Where did I *save* that?'),
    bar('*/* and a few letters', [['*Apps*', 'apps'], ['*Files*', 'files'], ['*Folders*', 'folders'], ['*Recent*', 'recent']], (c) => [[['/'], c.w('slash')]],
      (c) => [{ text: '/inv', t0: c.w('slash') + 0.05, t1: c.w('letters') + 0.2, rows: R.inv, toast: [c.w('list') + 0.3, 'Opening'] }], { end: 'close' }),
    // Commands
    drop('Dark mode, *no digging.*'),
    { h: '*>* then what you want', subs: [['*Dark mode*', 'dark'], ['*A port*', 'port'], ['*A lock*', 'lock']],
      act: (t, c) => {
        const flip = c.w('dark') + 0.35;
        return {
          keys: K(t, [[['>'], c.w('greater')]]),
          bar: seq(t, [
            { text: '> dark mode on', t0: c.w('greater') + 0.15, t1: c.w('want'), rows: R.dark, toast: [c.w('dark') + 0.3, 'Dark mode on'] },
            { text: '> port 3000', t0: c.w('port') - 0.25, rows: R.port },
            { text: '> lock', t0: c.w('lock') - 0.25, rows: R.lock },
          ], { D: c.D, end: 'close' }),
          desk: 1 - 0.88 * seg(t, -0.4, 0.1) + 0.88 * seg(t, flip, flip + 0.4),
          cam: kf(t, [[-0.45, c.P.bar], [c.w('dark') + 0.4, c.P.bar], [c.w('dark') + 1.1, c.P.wide], [c.w('port') - 0.3, c.P.wide], [c.w('port') + 0.3, c.P.bar]]),
        };
      } },
    // Calc
    drop('Five p.m. *there.*'),
    bar('*=* then the sum', [['*Time zones*', 'time'], ['*Units*', 'units'], ['*Currency*', 'currency']], (c) => [[['='], c.w('equals')]],
      (c) => [{ text: '= 5pm ist in pst', t0: c.w('equals') + 0.1, t1: c.w('then') + 0.7, rows: R.time, toast: [c.w('time') + 0.2, 'Copied'] }, { text: '= 250 usd in inr', t0: c.w('units') - 0.3, rows: R.cur }], { end: 'close' }),
    // Ask
    drop('Ask *without* leaving the keys'),
    bar('*?* then your question', [['A *local model*', 'local'], ['Or *your own key*', 'key']], (c) => [[['?'], c.w('question')]],
      (c) => [{ text: ASKQ, t0: c.w('question') + 0.1, t1: c.w('local') - 0.1, answer: { ...CHMOD, to: c.w('key') + 0.9 } }]),
    { h: 'AI is *off* until you say', subs: [['*No models*', 'models'], ['*No keys*', 'keys']],
      act: (t, c) => ({
        keys: K(t, [[['Ctrl', ','], -0.1]]),
        bar: seq(t, [{ text: ASKQ, t0: -99, answer: { ...CHMOD, from: -100, to: -98 } }], { D: c.D, closeAt: 0 }),
        settings: { page: 'prefixes', open: seg(t, -0.25, 0.3) * (1 - seg(t, c.D - 0.25, c.D)), scroll: 0, on: flicks(t, [['nlfind', c.w('models'), c.w('keys') + 0.5]]) },
        cam: kf(t, [[-0.45, c.P.bar], [0.2, c.P.set]]),
      }) },
    // Snip
    { h: 'Can’t *copy* it?', subs: [], act: (t, c) => ({ snip: { dim: 0 }, snipShow: seg(t, -0.4, -0.05), cam: c.mon(960, 540, 0.9, 0.62) }) },
    snipBeat('*Snip* it', [['*Copy*', 'copy'], ['*Translate*', 'translate'], ['*Ask*', 'ask'], ['*Pick a colour*', 'colour']], true, -0.35),
    // Small things
    drop('What *else?*'),
    bar('Four more *prefixes.*', [['*;* snippets', 'semicolon'], ['*:* emoji', 'colon'], ['*@* windows', 'atsign'], ['*?=* translate', 'questionequals']],
      (c) => [[[';'], c.w('semicolon')], [[':'], c.w('colon')], [['@'], c.w('atsign')], [['?', '='], c.w('questionequals')]],
      (c) => [
        { text: '; sign', t0: c.w('semicolon') + 0.05, rows: R.sign, toast: [c.w('semicolon') + 1.0, 'Pasted'] },
        { text: ': rocket', t0: c.w('colon') + 0.05, rows: R.rocket },
        { text: '@ notes', t0: c.w('atsign') + 0.05, rows: R.notes },
        { text: '?= bonjour', t0: c.w('questionequals') + 0.05 },
      ], { end: 'erase' }),
    { h: '*<* clipboard, off by default', subs: [],
      act: (t, c) => {
        const sw = c.w('switch');
        return {
          keys: K(t, [[['<'], c.w('less')]]),
          bar: seq(t, [{ text: '<', t0: c.w('less') + 0.05, rows: R.clip }], { D: c.D, closeAt: sw - 0.1 }),
          settings: { page: 'prefixes', open: seg(t, sw - 0.1, sw + 0.3) * (1 - seg(t, c.D - 0.25, c.D)), scroll: 780, on: flicks(t, [['clipboard', sw + 0.9]]) },
          cam: kf(t, [[-0.45, c.P.bar], [sw - 0.2, c.P.bar], [sw + 0.5, c.P.set]]),
        };
      } },
    // Yours
    { h: '*Your* way', subs: [], act: (t, c) => ({ keys: K(t, [[['Ctrl', ','], -0.1]]), settings: { page: 'appearance', open: seg(t, -0.25, 0.3), selected: 0 }, theme: { from: 0, to: 0, k: 1 }, cam: c.P.set }) },
    { h: 'Dark Modern, *or yours*', subs: [['*Dark Modern*', 'dark'], ['*Another theme*', 'another'], ['*Import*', 'import'], ['*Every feature a switch*', 'switch']],
      act: (t, c) => {
        const sw = c.w('switch') - 0.15;
        const th = themes(t, [[-99, 0], [c.w('another') + 0.1, 10], [c.w('import') - 0.1, 7], [c.w('import') + 0.9, 0]]);
        return {
          settings: { page: t >= sw ? 'prefixes' : 'appearance', open: 1 - seg(t, c.D - 0.25, c.D), selected: th.selected, scroll: t >= sw ? 0 : 250, on: flicks(t, [['nlfind', sw + 0.35, sw + 0.9], ['math', sw + 0.6, sw + 1.2], ['devutils', sw + 0.85, sw + 1.4]]) },
          theme: th.theme,
          cam: c.P.set,
        };
      } },
    { h: 'No *telemetry.* No *account.*', subs: [], act: (t, c) => ({ cam: c.P.wide }) },
    // Get it
    { h: '*Get* it', subs: [], act: (t, c) => ({ cam: c.P.wide }) },
    { h: '*Flick.*', subs: [['Free and *open source*', 'free'], ['*github.com/akshit-bansal11/flick*', 'github'], ['*flicksearch.app*', 'flicksearch']],
      act: (t, c) => ({ ident: { t: Math.min(t + 0.3, 1.95), show: 1 }, cam: c.P.wide }) },
    { h: 'keep', subs: [['Windows · Mac · Linux', 'mac'], ['*Mac and Linux* are new', 'new']], act: (t, c) => ({ ident: { t: Math.min(t + 0.3, 1.95), show: 1 - seg(t, c.D - 0.1, c.D) }, cam: kf(t, [[-0.45, c.P.wide], [c.D - 0.4, c.P.wide], [c.D, c.P.bar]]) }) },
    { h: 'Flick to *anything.*', subs: [],
      act: (t, c) => ({ keys: K(t, [[['Alt', 'Space'], -0.4]]), ident: { t: 1.95, show: 1 - seg(t, -0.45, -0.1) }, bar: seq(t, [], { D: c.D, open0: -0.3, end: 'close', closeLen: 0.6 }), cam: push(c.P.bar, t, c) }) },
  ];

  // ---- the reel, 9 lines ----
  const reel = [
    { h: '', subs: [], act: (t, c) => ({ keys: K(t, [[['Alt', 'Space'], -0.4]]), bar: seq(t, [{ text: '= 2.5 kg to lb', t0: c.w('two'), rows: R.kg }], { D: c.D, open0: -0.3, end: 'erase' }), cam: push(c.P.bar, t, c) }) },
    { h: 'This is *Flick.*', subs: [['Free and *open source*', 'free'], ['Windows · Mac · *Linux*', 'windows']],
      act: (t, c) => ({ bar: seq(t, [], { D: c.D }), cam: kf(t, [[-0.45, c.P.bar], [c.w('windows') - 0.2, c.P.bar], [c.w('windows') + 0.6, c.P.wide], [c.D - 0.4, c.P.wide], [c.D, c.P.bar]]), chips: [c.w('windows'), c.w('mac'), c.w('linux')].map((w) => seg(t, w, w + 0.3) * (1 - seg(t, c.D - 0.35, c.D))) }) },
    bar('*/* apps and files', [], (c) => [[['/'], -0.1]], (c) => [{ text: '/inv', t0: 0.05, t1: c.w('slash') + 1.0, rows: R.inv }], { end: 'erase' }),
    bar('*>* run things', [], (c) => [[['>'], -0.1]],
      (c) => [{ text: '> dark mode on', t0: 0.05, t1: c.w('port') - 0.3, rows: R.dark }, { text: '> port 3000', t0: c.w('port') - 0.25, rows: R.port }, { text: '> lock', t0: c.w('lock') - 0.2, rows: R.lock }], { end: 'erase' }),
    bar('*=* answers', [], (c) => [[['='], -0.1]],
      (c) => [{ text: '= 5pm ist in pst', t0: 0.05, t1: c.w('units') - 0.3, rows: R.time }, { text: '= 250 usd in inr', t0: c.w('units') - 0.2, rows: R.cur }], { end: 'erase' }),
    { h: '*?* your own AI', subs: [['*Off* until you turn it on', 'off']],
      act: (t, c) => {
        const off = c.w('off');
        return {
          keys: K(t, [[['?'], -0.1]]),
          bar: seq(t, [{ text: ASKQ, t0: 0.05, t1: c.w('question') + 0.3, answer: { ...CHMOD, to: off - 0.1 } }], { D: c.D, closeAt: off - 0.1 }),
          settings: { page: 'prefixes', open: seg(t, off - 0.1, off + 0.3) * (1 - seg(t, c.D - 0.25, c.D)), scroll: 0, on: flicks(t, [['nlfind', off + 0.1, off + 0.9]]) },
          cam: kf(t, [[-0.45, c.P.bar], [off - 0.2, c.P.bar], [off + 0.5, c.P.set]]),
        };
      } },
    snipBeat('*Snip* the screen', [['*Copy*', 'copy'], ['*Translate*', 'translate'], ['*Ask*', 'ask']], false, -0.35),
    { h: '*Switches.* No *telemetry.*', subs: [['No *account*', 'account']],
      act: (t, c) => ({
        settings: { page: 'prefixes', open: seg(t, -0.25, 0.3) * (1 - seg(t, c.D - 0.25, c.D)), scroll: 0, on: flicks(t, [['nlfind', 0.5, 1.1], ['recent', 0.9, 1.5], ['math', 1.3, 1.9], ['devutils', 1.7, 2.3]]) },
        cam: c.P.set,
      }) },
    { h: 'Flick to *anything.*', subs: [['*github.com/akshit-bansal11/flick*', 'github'], ['*flicksearch.app*', 'flicksearch']],
      act: (t, c) => ({ keys: K(t, [[['Alt', 'Space'], -0.4]]), bar: seq(t, [], { D: c.D, open0: -0.3, end: 'close', closeLen: 0.6 }), cam: push(c.P.bar, t, c) }) },
  ];

  window.BEATS = { demo, reel };
})();
