// The director: one cut (window.CUT) from its narration timing (window.TIMING, written by voice.py) and its beats (window.BEATS, ui/beats.js).
// The text (headline words, sub-lines, captions) is DOM revealed by one paused GSAP timeline; the screens (bar, keys, Snip, Settings, ident,
// camera) are set from a proxy tween's onUpdate. Every frame is a pure function of the timeline's time, so HyperFrames can seek anywhere.
//
// CUT = { id, script, w, h, base } for a film; { id, cover: true, w, h, headline } for a still cover. The layout comes from the canvas size.
// Still check: ?t=seconds, or ?line=N&f=0..1 for a point through line N (0-based).
(function () {
  const { lerp, clamp, ease, seg } = FL;
  const CUT = window.CUT;
  const W = CUT.w, H = CUT.h, TALL = H > W;
  const LAYOUT = W > H ? '' : H / W > 1.6 ? '916' : '34';
  const MK = LAYOUT ? 0.5625 : 1; // the monitor's scale in this layout (DESIGN.md)
  const LEAD = 0.45; // a line's screen starts this long before its first word
  const COVER = !!CUT.cover;
  const T = COVER ? { duration: 1, lines: [] } : window.TIMING;
  const DUR = T.duration, LINES = T.lines;
  const BEATS = COVER ? [] : window.BEATS[CUT.script || CUT.id];
  if (!COVER && BEATS.length !== LINES.length) console.error(`beats: ${BEATS.length} for ${LINES.length} lines in ${CUT.script}`);

  // ---- stage: the layout is the stage's data-layout; the world is what the camera moves ----
  const root = document.getElementById('root');
  const stage = FL.h('div', { class: 'fl-stage' });
  if (LAYOUT) stage.dataset.layout = LAYOUT;
  if (!TALL) { stage.style.setProperty('--f-sub-fs', '40px'); stage.style.setProperty('--f-cap-gap', '14px'); } // 16:9 lays the sub-lines in a row under the headline
  if (!TALL && W !== 1920) { stage.style.transformOrigin = '0 0'; stage.style.transform = `scale(${W / 1920})`; }
  if (CUT.headlineSize) stage.style.setProperty('--f-h-fs', CUT.headlineSize);
  root.prepend(stage);
  const world = stage.appendChild(FL.h('div', { class: 'fl-world', style: { left: '0px', top: '0px', width: `${LAYOUT ? W : 1920}px`, height: `${LAYOUT ? H : 1080}px` } }));
  const SW = LAYOUT ? W : 1920, SH = LAYOUT ? H : 1080; // the stage's own pixels (the covers scale it)
  stage.insertBefore(FL.desktop.wallpaper(), world);

  // Invented Windows desktop behind the bar: subtle shortcut icons, code editor, notes doc, browser page (no real brands/logos/people).
  const deskIcons = TALL ? null : world.appendChild(FL.desktop.shortcuts());
  const winBoxes = TALL
    ? [
        { left: `${Math.round(0.04 * SW)}px`, top: `${Math.round(0.04 * SH)}px`, width: `${Math.round(0.64 * SW)}px`, height: `${Math.round(0.28 * SH)}px` },
        { left: `${Math.round(0.05 * SW)}px`, top: `${Math.round(0.66 * SH)}px`, width: `${Math.round(0.72 * SW)}px`, height: `${Math.round(0.22 * SH)}px` },
        { left: `${Math.round(0.32 * SW)}px`, top: `${Math.round(0.19 * SH)}px`, width: `${Math.round(0.64 * SW)}px`, height: `${Math.round(0.29 * SH)}px` },
      ]
    : [
        { left: '96px', top: '88px', width: '620px', height: '520px' },
        { left: '44px', top: '530px', width: '580px', height: '420px' },
        { left: '1210px', top: '112px', width: '676px', height: '790px' },
      ];
  const wins = [
    world.appendChild(FL.desktop.codeWindow(winBoxes[0])),
    world.appendChild(FL.desktop.notesWindow(winBoxes[1])),
    world.appendChild(FL.desktop.browserWindow(winBoxes[2])),
  ];
  // Dim veil sits between the invented windows and Flick's own UI so the bar always reads first.
  const winVeil = world.appendChild(FL.h('div', { class: 'fl-desk-veil', 'aria-hidden': 'true' }));
  const settings = FL.settings.mount(world);
  const bar = FL.bar.mount(world);
  const snip = FL.snip.mount(world);
  // film.css positions only the stage's direct children (`.fl-stage > *`), so what lives in the world is placed here.
  [deskIcons, ...wins, winVeil, settings.el, bar.el, snip.el].filter(Boolean).forEach((e) => { e.style.position = 'absolute'; });
  const taskbar = stage.appendChild(FL.desktop.taskbar());
  const keys = FL.keys.mount(stage);
  const identEl = stage.appendChild(FL.h('div'));
  const titleCardEl = stage.appendChild(FL.h('div'));
  const capLayer = stage.appendChild(FL.h('div', { style: { left: '0px', top: '0px', width: `${SW}px`, height: `${SH}px`, pointerEvents: 'none' } }));

  // Camera presets per layout, and a camera on the Snip monitor: mon(mx, my, s, fy) puts monitor pixel (mx, my) at the stage's
  // (centre, fy of the height) at zoom s (landscape; portrait is below).
  const P = TALL
    ? { bar: { s: 1, x: 0, y: 0 }, wide: { s: 0.8, x: 0, y: 60 }, set: { s: 1, x: 0, y: 20 } }
    : { bar: { s: 0.72, x: 0, y: 70 }, wide: { s: 0.6, x: 0, y: 170 }, set: { s: 0.71, x: 0, y: 81 } };
  // Portrait keeps the whole monitor in the 1080-wide frame and its top edge (the Snip hint and mode strip) below the headline and
  // sub-lines: a fixed top (MON_TOP), the monitor centred, and zoom 1 (all of it) or 1.2 (the box and card), never more.
  const MON_TOP = LAYOUT === '916' ? 800 : 580;
  const mon = (mx, my, s, fy = 0.6) => {
    if (TALL) {
      const z = s < 1 ? 1 : 1.2;
      return { s: z, x: 0, y: MON_TOP - SH / 2 + z * 540 * MK };
    }
    return { s, x: SW / 2 - (SW / 2 + (mx - 960) * MK * s), y: SH * fy - (SH / 2 + (my - 540) * MK * s) };
  };
  const norm = (s) => s.toLowerCase().replace(/[^a-z0-9]/g, '');
  const missing = [];
  const ctxs = LINES.map((line, i) => {
    const S = line.start;
    const words = line.words.map(([tok, a, b]) => [norm(tok), a - S, b - S]);
    const span = line.end - S;
    const w = (name, n = 1) => {
      let seen = 0;
      const hit = words.find((x) => x[0].startsWith(name) && ++seen === n);
      if (!hit) { missing.push(`${i + 1}:${name}#${n}`); return span * 0.5; }
      return hit[1];
    };
    return { w, span, P, mon, D: (i + 1 < LINES.length ? LINES[i + 1].start - LEAD : DUR) - S, L: { W, H, tall: TALL } };
  });

  // The ground follows the picked theme (the stage's tokens cross-fade from Dark Modern to the pick and back).
  const bgOf = (i) => FL.settings.THEMES[i].roles.bg;
  const mixCam = (a, b, k) => ({ s: lerp(a.s, b.s, k), x: lerp(a.x, b.x, k), y: lerp(a.y, b.y, k) });

  function show(m, on) { m.el.style.display = on ? '' : 'none'; return on; }
  function drawState(a) {
    const cam = a.cam || P.bar;
    world.style.transform = `translate(${cam.x.toFixed(2)}px, ${cam.y.toFixed(2)}px) scale(${cam.s.toFixed(4)})`;
    const desk = a.desk == null ? 1 : a.desk;
    FL.desktop.applyLight(stage, desk);
    winVeil.style.opacity = (0.08 + 0.92 * desk).toFixed(3);
    const lightK = clamp((1 - desk) * 1.25);
    stage.style.setProperty('--f-cap-bg-p', `${(lightK * 92).toFixed(1)}%`);
    stage.style.setProperty('--f-cap-line-p', `${(lightK * 100).toFixed(1)}%`);
    stage.style.setProperty('--f-cap-sh-p', `${(lightK * 45).toFixed(1)}%`);
    let ground = FL.TOK['--f-ground'], deskC = FL.TOK['--f-desk'];
    if (a.theme) {
      const m = `color-mix(in oklab, ${bgOf(a.theme.to)} ${(a.theme.k * 100).toFixed(1)}%, ${bgOf(a.theme.from)})`;
      ground = `color-mix(in oklab, ${m} 22%, ${ground})`;
      deskC = `color-mix(in oklab, ${m} 30%, ${deskC})`;
      stage.style.setProperty('--wp-base-now', `color-mix(in oklab, ${m} 34%, var(--f-wp-base))`);
      stage.style.setProperty('--wp-a-now', `color-mix(in oklab, ${m} 36%, var(--f-wp-a))`);
    }
    stage.style.setProperty('--f-ground', ground);
    stage.style.setProperty('--f-desk', deskC);
    const s = a.settings;
    if (show(settings, !!s && s.open > 0)) settings.set(s);
    if (show(bar, !!a.bar && a.bar.open > 0)) bar.set(a.bar);
    const snipOn = show(snip, !!a.snip && a.snipShow > 0);
    if (snipOn) { snip.el.style.opacity = String(a.snipShow); snip.set(a.snip); }
    // The stage taskbar sits under Flick's UI; hide it while Snip shows its own full-monitor desktop.
    taskbar.style.opacity = snipOn ? String(clamp(1 - a.snipShow)) : '1';
    keys.set(a.keys || {});
    const idn = a.ident;
    if (show({ el: identEl }, !!idn && idn.show > 0)) { FL.ident.draw(identEl, idn.t); identEl.style.opacity = String(idn.show); }
    const tc = a.titleCard;
    const tcShow = tc ? clamp(tc.show || 0) : 0;
    if (show({ el: titleCardEl }, tcShow > 0)) {
      titleCardEl.className = 'fl-tcard';
      const lines = tc.lines || [];
      FL.sync(titleCardEl, lines.map((l) => l.t).join('|'), () => lines.map((l) => {
        const row = FL.h('h2', { class: 'fl-tcard-line' });
        l.t.split('*').forEach((part, k) => { if (part) row.append(k % 2 ? FL.h('b', { text: part }) : document.createTextNode(part)); });
        return row;
      }));
      [...titleCardEl.children].forEach((row, idx) => {
        const k = lines[idx] ? clamp(lines[idx].k) : 1;
        row.style.opacity = String(k);
        row.style.transform = `translateY(${((1 - ease(k)) * 18).toFixed(1)}px)`;
      });
      titleCardEl.style.opacity = String(tcShow);
      titleCardEl.style.transform = `translate(-50%, -50%) scale(${(0.96 + 0.04 * ease(tcShow)).toFixed(4)})`;
    }
    capLayer.style.opacity = String(clamp(1 - tcShow * 4));
    (chipEls || []).forEach((c, i) => { const k = a.chips ? a.chips[i] || 0 : 0; c.style.opacity = String(k); c.style.transform = `translateY(${((1 - k) * 24).toFixed(1)}px)`; });
  }

  function drawAt(time) {
    let i = 0;
    LINES.forEach((l, k) => { if (time >= l.start - LEAD) i = k; });
    const a = BEATS[i].act(time - LINES[i].start, ctxs[i]);
    if (i > 0 && time < LINES[i].start) {
      // Between two lines the camera eases from where the last one ended to where this one starts: no cut.
      const p = BEATS[i - 1].act(time - LINES[i - 1].start, ctxs[i - 1]);
      a.cam = mixCam(p.cam || P.bar, a.cam || P.bar, ease(seg(time, LINES[i].start - LEAD, LINES[i].start)));
    }
    drawState(a);
  }

  // ---- text: the headline words land on the voice's words ----
  const el = (tag, cls, style) => FL.h(tag, { class: cls, style });
  // `*keyword*` is the accent word, `|` breaks a line; every word is its own span so it can land alone.
  function parse(text, tag, cls) {
    const out = el(tag, cls);
    const ws = [];
    text.split('|').forEach((line) => {
      const row = el('span', 'fl-h-line');
      line.split('*').forEach((part, k) => part.split(' ').filter(Boolean).forEach((wd) => {
        const s = FL.h('span', { style: { display: 'inline-block', whiteSpace: 'pre' }, text: wd });
        if (k % 2) s.style.color = 'var(--l-accent-text)';
        ws.push(s);
        row.append(s, document.createTextNode(' '));
      }));
      out.append(row);
    });
    return { el: out, ws };
  }
  let chipEls = null;

  function buildText(tl) {
    const groups = [];
    let cur = null;
    BEATS.forEach((b, i) => {
      const line = LINES[i], S = line.start, c = ctxs[i];
      const wordAt = (ref) => {
        const [name, num] = String(ref).split('#');
        return c.w(name, num ? +num : 1);
      };
      const step = Math.min(0.26, Math.max(0.12, (0.5 * (line.end - S)) / 4));
      let stageT0 = [];
      if (b.h === '') cur = null;
      else if (b.h !== 'keep') {
        const cap = el('div', 'fl-cap');
        const stack = cap.appendChild(el('div', '', { display: 'grid', justifyItems: 'center' }));
        const subs = cap.appendChild(el('div', 'fl-subs', TALL ? {} : { flexDirection: 'row', flexWrap: 'wrap', justifyContent: 'center', gap: '12px 44px' }));
        stage.append(cap);
        cur = { cap, subs, start: S - 0.05, end: line.end };
        groups.push(cur);
        const stages = Array.isArray(b.h) ? b.h : [{ t: b.h }];
        const parsed = stages.map((sg) => ({ sg, h: parse(sg.t, 'h1', 'fl-h') }));
        stageT0 = parsed.map(({ sg, h }) => (sg.at ? Math.max(S - 0.05, S + wordAt(sg.at) - Math.max(0, h.ws.length - 1) * step) : S - 0.05));
        parsed.forEach(({ h }, si) => {
          h.el.style.gridArea = '1 / 1';
          stack.append(h.el);
          const t0 = stageT0[si];
          h.ws.forEach((s, j) => tl.fromTo(s, { opacity: 0, y: 26, filter: 'blur(14px)' }, { opacity: 1, y: 0, filter: 'blur(0px)', duration: 0.5, ease: 'power3.out' }, t0 + j * step));
          if (si + 1 < parsed.length) {
            const outEnd = stageT0[si + 1] - 0.06;
            const outStart = Math.max(t0 + 0.02, outEnd - 0.18);
            const dur = Math.max(0.01, outEnd - outStart);
            tl.fromTo(h.el, { opacity: 1 }, { opacity: 0, duration: dur, ease: 'power1.in', immediateRender: false }, outStart);
            tl.set(h.el, { opacity: 0, visibility: 'hidden' }, outEnd);
          }
        });
      } else if (cur) {
        cur.end = line.end;
      }
      if (cur) {
        b.subs.forEach(([text, word, until]) => {
          const sub = parse(text, 'div', 'fl-sub');
          cur.subs.append(sub.el);
          const inAt = S + wordAt(word) - 0.05;
          const outEnd = until
            ? (String(until).startsWith('stage:') ? stageT0[+String(until).slice(6)] - 0.06 : S + wordAt(until) - 0.06)
            : null;
          const inDur = outEnd != null ? Math.min(0.35, Math.max(0.05, outEnd - inAt - 0.06)) : 0.35;
          tl.fromTo(sub.el, { opacity: 0, y: 18 }, { opacity: 1, y: 0, duration: inDur, ease: 'power3.out' }, inAt);
          if (outEnd != null) {
            const outStart = Math.max(inAt + 0.02, outEnd - 0.16);
            const dur = Math.max(0.01, outEnd - outStart);
            tl.fromTo(sub.el, { opacity: 1 }, { opacity: 0, duration: dur, ease: 'power1.in', immediateRender: false }, outStart);
            tl.set(sub.el, { opacity: 0, display: 'none' }, outEnd);
          }
        });
      }
    });
    // Each group fades out completely before the next comes in (and after its last line ends); the last stays to the end.
    groups.forEach((g, i) => {
      if (i + 1 < groups.length) {
        const outEnd = Math.min(groups[i + 1].start - 0.06, g.end + 0.05);
        const outStart = Math.max(g.start + 0.05, outEnd - 0.2);
        const dur = Math.max(0.01, outEnd - outStart);
        tl.fromTo(g.cap, { opacity: 1, y: 0 }, { opacity: 0, y: -24, duration: dur, ease: 'power2.in', immediateRender: false }, outStart);
        tl.set(g.cap, { opacity: 0, visibility: 'hidden' }, outEnd);
      }
    });
    buildChips();
    buildCaptions(tl);
  }

  // Three OS chips (dark cards with the name in text, no OS logos) rise over the bar on the words.
  function buildChips() {
    const row = stage.appendChild(el('div', '', { left: '0px', right: '0px', top: `${Math.round(SH * (TALL ? 0.62 : 0.6))}px`, display: 'flex', justifyContent: 'center', gap: '24px' }));
    chipEls = ['Windows', 'Mac', 'Linux'].map((n) => row.appendChild(FL.h('div', { style: {
      padding: '14px 32px', borderRadius: 'var(--l-r-card)', background: 'var(--l-panel)', border: 'var(--l-border)', color: 'var(--f-ink)',
      font: `500 ${TALL ? 30 : 34}px var(--l-ui)`, opacity: '0', boxShadow: 'var(--l-shadow-overlay)' }, text: n })));
  }

  // The caption pill (Edgepad's treatment): two to four words at a time; said words in ink, the one being said in the accent, the rest muted.
  const CAP = { size: TALL ? 38 : 32, cy: LAYOUT === '916' ? SH - 500 : LAYOUT === '34' ? SH - 255 : SH - 72 };
  const measure = document.createElement('canvas').getContext('2d');
  const widthOf = (text) => { measure.font = `600 ${CAP.size}px "IBM Plex Sans"`; return measure.measureText(text).width; };
  const headsOf = (b) => {
    const stages = b.h && b.h !== 'keep' ? (Array.isArray(b.h) ? b.h : [{ t: b.h }]) : [];
    const out = stages.map((sg) => norm(sg.t)).filter(Boolean);
    if (Array.isArray(b.capHide)) b.capHide.forEach((s) => { const n = norm(s); if (n) out.push(n); });
    return out;
  };
  function buildCaptions(tl) {
    const INK = FL.TOK['--f-ink'], ACC = FL.TOK['--l-accent-text'], MUTE = FL.TOK['--l-muted'];
    const all = [];
    LINES.forEach((line, li) => {
      const hidden = new Set(headsOf(BEATS[li]));
      const chunks = [];
      let run = [];
      line.words.forEach((w, i) => {
        run.push(w);
        const left = line.words.length - 1 - i;
        if (left === 0 || run.length >= 4 || (/[.,?!:]$/.test(w[0]) && run.length >= 2 && left !== 1)) { chunks.push(run); run = []; }
      });
      if (chunks.length > 1 && chunks[chunks.length - 1].length === 1 && chunks[chunks.length - 2].length < 4) chunks[chunks.length - 2].push(...chunks.pop());
      all.push(...chunks.filter((ch) => !hidden.has(norm(ch.map((w) => w[0]).join('')))));
    });
    all.forEach((c, ci) => {
      const width = widthOf(c.map((w) => w[0]).join(' ')) + 64;
      const pill = capLayer.appendChild(FL.h('div', { style: {
        position: 'absolute', left: `${(SW - width) / 2}px`, top: `${CAP.cy - CAP.size * 0.75}px`, width: `${width}px`, height: `${CAP.size * 1.5}px`, lineHeight: `${CAP.size * 1.5}px`,
        boxSizing: 'border-box', border: 'var(--l-border)', background: 'var(--l-panel)', borderRadius: '999px', textAlign: 'center', whiteSpace: 'nowrap',
        font: `600 ${CAP.size}px/${CAP.size * 1.5}px var(--l-prose)`, color: MUTE, opacity: '0', visibility: 'hidden' } }));
      const spans = c.map((w, i) => { const s = FL.h('span', { text: w[0] }); pill.append(s); if (i < c.length - 1) pill.append(' '); return s; });
      const start = c[0][1];
      const nextStart = ci + 1 < all.length ? all[ci + 1][0][1] : DUR;
      const inAt = Math.max(0, start - 0.02);
      const nextInAt = ci + 1 < all.length ? Math.max(0, nextStart - 0.02) : DUR;
      const outEnd = Math.max(inAt, Math.min(nextInAt - 0.01, c[c.length - 1][2] + 0.4));
      const span = Math.max(0, outEnd - inAt);
      const fi = Math.min(0.08, span * 0.25);
      const fo = Math.min(0.08, span * 0.25);
      const outStart = Math.max(inAt + fi, outEnd - fo);
      tl.fromTo(pill, { opacity: 0, y: 8, visibility: 'visible' }, { opacity: 1, y: 0, duration: Math.max(0.01, fi), ease: 'power2.out', immediateRender: false }, inAt);
      tl.fromTo(pill, { opacity: 1 }, { opacity: 0, duration: Math.max(0.01, fo), ease: 'power1.in', immediateRender: false }, outStart);
      tl.set(pill, { opacity: 0, visibility: 'hidden' }, outEnd);
      spans.forEach((s, i) => {
        tl.set(s, { color: ACC }, c[i][1]);
        if (i + 1 < spans.length) tl.set(s, { color: INK }, c[i + 1][1]);
        else tl.set(s, { color: INK }, c[i][2]);
      });
    });
  }

  // The still covers: the bar with a typed query and its result, and the headline.
  function buildCover() {
    const cap = stage.appendChild(el('div', 'fl-cap'));
    cap.append(parse(CUT.headline, 'h1', 'fl-h').el);
    drawState({
      cam: P.bar,
      bar: { open: 1, query: '= 2.5 kg to lb', caret: true, prefix: '=', selected: 0, rows: [{ icon: 'calc', title: '5.51 lb', subtitle: '2.5 kg to lb', hint: 'Result' }] },
      keys: { keys: ['Alt', 'Space'], press: 1 },
    });
  }

  // ---- build, then register: fonts first, so no frame is drawn before they are there ----
  window.__filmReady = (async () => {
    await Promise.all(['400 40px "IBM Plex Sans"', '500 40px "IBM Plex Sans"', '600 40px "IBM Plex Sans"', '400 40px "IBM Plex Mono"', '500 40px "IBM Plex Mono"'].map((f) => document.fonts.load(f)));
    const tl = gsap.timeline({ paused: true });
    if (COVER) {
      buildCover();
      tl.to({}, { duration: 1 }, 0);
      return tl;
    }
    buildText(tl);
    const clock = { t: 0 };
    tl.to(clock, { t: DUR, duration: DUR, ease: 'none', onUpdate: () => drawAt(clock.t) }, 0);
    drawAt(0);
    if (missing.length) console.warn(`beats: words not found in the take: ${missing.join(' ')}`);
    const q = new URLSearchParams(location.search);
    if (q.has('t') || q.has('line')) {
      const at = q.has('line') ? ((l) => l.start + parseFloat(q.get('f') || '0.5') * (l.end - l.start))(LINES[+q.get('line')]) : parseFloat(q.get('t'));
      tl.seek(at, false);
      drawAt(at);
    }
    return tl; // the composition registers it inline, once built: an early, empty registration renders blank
  })().catch((e) => {
    // A failed build would otherwise be a silent blank frame: say why where a screenshot or the DOM shows it.
    document.documentElement.dataset.filmError = String(e && e.stack ? e.stack : e);
    throw e;
  });
})();
