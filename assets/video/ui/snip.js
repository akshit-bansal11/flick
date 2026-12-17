// Snip, rebuilt from crates/features/src/snip.rs and apps/desktop/src/snip (SnipApp.tsx, Selection.tsx, Loupe.tsx,
// ResultCard.tsx, CardBody.tsx, copy.ts, snip.css, card.css). FL.snip.mount(root) returns { el, set(state) } and draws a
// 1920 x 1080 monitor: the invented Windows desktop with warehouse-notes.txt in front, and the Snip overlay on top.
// Each Snip function has its own switch and hotkey; Ask about this snip, Translate mode and Ask mode are gone.
//
// state = { dim 0..1        the scrim on the desktop while picking or showing a card
//           kind            'text' | 'shot' | 'colour' | 'record' | 'ai_shot'  (Rust SnipFn / types.ts:4)
//           area            'rectangle' | 'window' | 'screen' (default 'rectangle'; Tab switches rectangle <-> window)
//           rect            optional override {x,y,w,h} in monitor px
//           draw 0..1       how far the rectangle drag has gone, from its top-left corner
//           point           {x,y} pixel under the pointer in colour mode; default FL.snip.PICK.point
//           loupe 0..1      opacity of the 9 x 9 colour loupe
//           rec 0..1        > 0 while Record is actively recording (overlay gone, tray tooltip + subtle frame/badge)
//           recTime         string like '00:03' shown in the film-only REC badge
//           card 0..1       the result card growing out of the selection (toast or two-column AI card)
//           stopped         bool: for 'record', shows the saved notification toast once stopped
//           copied          true when the AI card's Copy button shows its "Copied" face }
(function () {
  const { h, sync, clamp, ease, lerp } = FL;
  const SCREEN = { w: 1920, h: 1080 };

  // The invented document in front of the background desktop windows. REGION is the two lines the film snips.
  const DOC = { x: 360, y: 140, w: 1200, h: 780, pad: 64, top: 240, step: 56 };
  const LINES = [
    { t: 'Warehouse notes', c: 'h' },
    { t: 'Week 51, dock schedule', c: 'sub' },
    { t: 'Order 4417 ships Friday' },
    { t: 'Dock 6, carrier pickup at 9:30' },
    { t: 'Order 4420 is on hold until the invoice clears.' },
    { t: 'Order 4431 needs a signature on delivery.' },
    { t: 'Count the pallets twice before the truck leaves.' },
  ];
  const REGION = { x: DOC.x + DOC.pad - 16, y: DOC.top + DOC.step * 2 - 6, w: 520, h: DOC.step * 2 + 4 };
  const REC_RECT = { x: DOC.x + DOC.pad - 16, y: DOC.top + DOC.step * 2 - 6, w: DOC.w - DOC.pad * 2 + 32, h: DOC.step * 5 + 8 };
  const FULL_SCREEN = { x: 0, y: 0, w: SCREEN.w, h: SCREEN.h };
  const CHIP_HEX = FL.TOK['--f-doc-chip']; // '#D9822B' (uppercase hex, matching src-tauri/src/snip.rs:665)
  const CHIP = { x: 1290, y: DOC.top + DOC.step * 4 + 8, w: 150, h: 36, hex: CHIP_HEX };
  const PICK = { point: { x: CHIP.x + CHIP.w / 2, y: CHIP.y + CHIP.h / 2 }, hex: CHIP.hex };

  // apps/desktop/src/snip/types.ts:15-23 KIND_LABEL.
  const KIND_LABEL = {
    text: 'Copy text',
    shot: 'Screenshot',
    colour: 'Copy colour',
    record: 'Record',
    ai_text: 'Text to AI',
    ai_shot: 'Screenshot to AI',
    ai_video: 'Recording to AI',
  };
  const HANDLES = ['nw', 'n', 'ne', 'e', 'se', 's', 'sw', 'w'];
  const CARD_W = 520; // snip.css --snip-card-w
  const AI_CARD_W = CARD_W * 1.6; // card.css:168 .snip-card--ai
  const CARD_GAP = 8; // geometry.ts:19
  const SHOT_FILE = 'shot-20261217-094210.png';
  const REC_SAVED = 'Saved rec-20261217-094230.mp4 in Pictures\\Flick';
  const REC_TIP = 'Recording. Alt+Shift+R, Esc or a click here stops'; // src-tauri/src/recording.rs:129
  const AI_TRANSLATION = 'La commande 4417 part vendredi.\nQuai 6, enlèvement par le transporteur à 9 h 30.';

  // apps/desktop/src/snip/copy.ts:61-77 hintFor(kind, area).
  function hintFor(kind, area) {
    if (kind === 'colour') {
      return 'Move to a pixel · Click or Enter copies its colour · Arrows nudge · Esc cancels';
    }
    if (kind === 'record' || kind === 'ai_video') {
      const how = area === 'window'
        ? 'Point at a window · Click or Enter records it · Tab: rectangle'
        : 'Drag to select · Enter records · Tab: window';
      return `Recording starts when you choose the area · ${how} · Esc cancels`;
    }
    if (area === 'window') {
      return 'Point at a window · Click or Enter snips it · Tab: rectangle · Esc cancels';
    }
    if (area === 'screen') return 'Enter snips the whole screen · Esc cancels';
    return 'Drag to select · Arrows move · Shift+Arrows resize · Enter snips · Tab: window · Esc cancels';
  }

  const box = (x, y, w, hh) => ({ left: x + 'px', top: y + 'px', width: Math.max(0, w) + 'px', height: Math.max(0, hh) + 'px' });

  // The sample screen: the same invented Windows desktop behind warehouse-notes.txt, plus its taskbar.
  function screen() {
    const win = h('div', { class: 'fl-doc', style: box(DOC.x, DOC.y, DOC.w, DOC.h) },
      h('div', { class: 'fl-doc-bar' },
        h('span', { class: 'fl-doc-name', text: 'Alder Notes — warehouse-notes.txt' }),
        h('span', { class: 'fl-win-ctls', 'aria-hidden': 'true' },
          h('span', { class: 'fl-win-ctl', text: '─' }),
          h('span', { class: 'fl-win-ctl', text: '□' }),
          h('span', { class: 'fl-win-ctl', text: '×' }))));
    LINES.forEach((l, i) => win.append(h('div', { class: 'fl-doc-line' + (l.c ? ' ' + l.c : ''), style: { left: DOC.pad + 'px', top: DOC.top - DOC.y + DOC.step * i + 'px' }, text: l.t })));
    win.append(h('span', { class: 'fl-doc-chip', style: box(CHIP.x - DOC.x, CHIP.y - DOC.y, CHIP.w, CHIP.h), text: 'ON HOLD' }));
    const tb = FL.desktop.taskbar();
    const scr = h('div', { class: 'fl-screen' },
      FL.desktop.wallpaper(),
      FL.desktop.shortcuts(),
      FL.desktop.codeWindow({ left: '96px', top: '88px', width: '620px', height: '520px' }),
      FL.desktop.notesWindow({ left: '44px', top: '530px', width: '580px', height: '420px' }),
      FL.desktop.browserWindow({ left: '1210px', top: '112px', width: '676px', height: '790px' }),
      win,
      tb);
    FL.desktop.applyLight(scr, 1);
    return { scr, tbTip: tb.querySelector('[data-tb-tip]'), tbDot: tb.querySelector('[data-tb-rec]') };
  }

  const btn = (cls, copied, ...kids) => h('span', { class: 'fl-snip-btn' + (cls ? ' ' + cls : '') },
    h('span', { class: 'fl-snip-face' },
      h('span', { class: 'fl-snip-face-part' + (copied ? ' off' : '') }, ...kids),
      h('span', { class: 'fl-snip-face-part' + (copied ? '' : ' off') },
        FL.svg('svg', { class: 'fl-snip-check', viewBox: '0 0 24 24', fill: 'none', stroke: 'currentColor', 'stroke-width': '2', 'stroke-linecap': 'round', 'stroke-linejoin': 'round' },
          FL.svg('polyline', { points: '20 6 9 17 4 12' })), 'Copied')));

  // ResultCard.tsx:129-160 and CardBody.tsx:151-183.
  function cardFor(kind, stopped, copied) {
    if (kind === 'text') {
      return h('section', { class: 'fl-snip-card toast' },
        h('p', { class: 'fl-snip-toast', text: 'Copied 2 lines.' }));
    }
    if (kind === 'shot') {
      return h('section', { class: 'fl-snip-card toast' },
        h('p', { class: 'fl-snip-toast', text: `Screenshot copied and saved: ${SHOT_FILE}` }));
    }
    if (kind === 'colour') {
      return h('section', { class: 'fl-snip-card toast' },
        h('p', { class: 'fl-snip-toast' },
          h('span', { class: 'fl-snip-swatch-sm', style: { background: PICK.hex } }),
          `Copied ${PICK.hex}`));
    }
    if (kind === 'record') {
      return h('section', { class: 'fl-snip-card toast' },
        h('p', { class: 'fl-snip-toast', text: stopped ? REC_SAVED : 'Recording started.' }));
    }
    if (kind === 'ai_shot') {
      // Two-column AI card: Original thumbnail on the left, translated Result on the right.
      return h('section', { class: 'fl-snip-card ai' },
        h('header', { class: 'fl-snip-head' },
          h('div', { class: 'fl-snip-title' }, h('h2', { text: KIND_LABEL.ai_shot })),
          h('span', { class: 'fl-snip-btn ghost' }, 'Close ', h('kbd', { class: 'fl-snip-key', text: 'esc' }))),
        h('div', { class: 'fl-snip-body' },
          h('div', { class: 'fl-snip-ai' },
            h('section', { class: 'fl-snip-sec fl-snip-ai-col' },
              h('h3', { class: 'fl-snip-label', text: 'Original' }),
              h('div', { class: 'fl-snip-ai-thumb' },
                h('div', { text: 'Order 4417 ships Friday' }),
                h('div', { text: 'Dock 6, carrier pickup at 9:30' }))),
            h('div', { class: 'fl-snip-ai-col' },
              h('section', { class: 'fl-snip-sec' },
                h('div', { class: 'fl-snip-sec-head' },
                  h('h3', { class: 'fl-snip-label', text: 'Result' }),
                  btn('primary', copied, 'Copy ', h('kbd', { class: 'fl-snip-key', text: 'enter' }))),
                h('p', { class: 'fl-snip-text', text: AI_TRANSLATION }))))),
        h('footer', { class: 'fl-snip-foot' },
          h('div', { class: 'fl-snip-meta' }, h('p', { class: 'fl-snip-note', text: 'AI generated · Local model' }))));
    }
    return null;
  }

  // Loupe.tsx:30-45: 9 x 9 cells, the middle one outlined.
  function loupe(hex) {
    const grid = h('div', { class: 'fl-snip-loupe-grid' });
    const bg = FL.TOK['--f-loupe-bg'];
    for (let i = 0; i < 81; i++) {
      const dx = (i % 9) - 4, dy = Math.floor(i / 9) - 4;
      grid.append(h('span', { class: 'fl-snip-loupe-cell' + (i === 40 ? ' mid' : ''), style: { background: Math.abs(dx) <= 3 && Math.abs(dy) <= 3 ? hex : bg } }));
    }
    return h('div', { class: 'fl-snip-loupe' }, grid, h('span', { class: 'fl-snip-loupe-hex', text: hex }));
  }

  function mount(root) {
    const { scr, tbTip, tbDot } = screen();
    const scrim = h('div', { class: 'fl-snip-scrim' }, h('div'), h('div'), h('div'), h('div'));
    const hint = h('p', { class: 'fl-snip-hint' });
    const frame = h('div', { class: 'fl-snip-frame' }, ...HANDLES.map((s) => h('span', { class: 'fl-snip-handle ' + s })), h('span', { class: 'fl-snip-size' }));
    const recBadge = h('div', { class: 'fl-snip-rec-badge' }, h('span', { class: 'fl-snip-rec-dot' }), h('span', { 'data-rec-text': '' }));
    const recText = recBadge.querySelector('[data-rec-text]');
    const loupeBox = h('div', { class: 'fl-snip-loupe-slot' });
    const cardBox = h('div', { class: 'fl-snip-card-slot' });
    const over = h('div', { class: 'fl-snip' }, scrim, hint, frame, recBadge, loupeBox, cardBox);
    const el = root.appendChild(h('div', { class: 'fl-monitor' }, scr, over));
    const sizeEl = frame.querySelector('.fl-snip-size');

    function set(state) {
      const s = state || {};
      const kind = s.kind || 'text';
      const area = kind === 'colour' ? 'rectangle' : (s.area || 'rectangle');
      const dim = clamp(s.dim == null ? 0 : s.dim);
      const card = clamp(s.card || 0);
      const rec = clamp(s.rec || 0);
      const stopped = !!s.stopped;
      const draw = ease(s.draw == null ? 1 : s.draw);
      const base = s.rect || (kind === 'colour' ? null : area === 'screen' ? FULL_SCREEN : area === 'window' ? DOC : kind === 'record' ? REC_RECT : REGION);
      const r = base ? (area === 'rectangle' ? { x: base.x, y: base.y, w: base.w * draw, h: base.h * draw } : base) : { x: 0, y: 0, w: 0, h: 0 };
      const active = dim > 0 || rec > 0 || card > 0;
      over.style.visibility = active ? 'visible' : 'hidden';

      // Scrim: 42% while picking, 22% with a card open, hidden while actively recording (the overlay closes in the app).
      over.style.setProperty('--snip-scrim', `${lerp(42, 22, card)}%`);
      scrim.style.opacity = String(rec > 0 ? 0 : dim);
      const q = [box(0, 0, SCREEN.w, r.y), box(0, r.y, r.x, r.h), box(r.x + r.w, r.y, SCREEN.w - r.x - r.w, r.h), box(0, r.y + r.h, SCREEN.w, SCREEN.h - r.y - r.h)];
      scrim.childNodes.forEach((n, i) => Object.assign(n.style, q[i]));

      // Hint pill: real copy from apps/desktop/src/snip/copy.ts. No mode strip.
      hint.textContent = hintFor(kind, area);
      hint.style.opacity = String(rec > 0 ? 0 : dim * (1 - clamp(card * 4)));

      // Selection / recording frame.
      const showFrame = base && r.w > 0 && r.h > 0 && (dim > 0 || rec > 0);
      frame.style.visibility = showFrame ? 'visible' : 'hidden';
      frame.classList.toggle('rec', rec > 0);
      frame.classList.toggle('screen', area === 'screen' && rec === 0);
      if (showFrame) {
        Object.assign(frame.style, box(r.x, r.y, r.w, r.h));
        frame.style.opacity = String(rec > 0 ? rec : (area === 'screen' ? dim : dim * (1 - clamp(card * 3))));
        frame.querySelectorAll('.fl-snip-handle').forEach((hd) => { hd.style.visibility = rec > 0 || area !== 'rectangle' ? 'hidden' : 'visible'; });
        sizeEl.style.visibility = rec > 0 ? 'hidden' : 'visible';
        sizeEl.textContent = `${Math.round(r.w)} × ${Math.round(r.h)}`;
        sizeEl.className = 'fl-snip-size' + (area === 'screen' || r.y < 24 ? ' in' : area === 'window' ? ' win' : '');
      }

      // Film-only REC badge + real tray tooltip text from src-tauri/src/recording.rs:129.
      recBadge.style.visibility = rec > 0 ? 'visible' : 'hidden';
      recBadge.style.opacity = String(rec);
      recText.textContent = `REC ${s.recTime || '00:02'}`;
      if (rec > 0 && base) {
        const bw = recBadge.offsetWidth || 220;
        const bh = recBadge.offsetHeight || 52;
        recBadge.style.left = clamp(r.x + r.w - bw, 16, SCREEN.w - bw - 16) + 'px';
        recBadge.style.top = (r.y - bh - 12 >= 16 ? r.y - bh - 12 : r.y + 12) + 'px';
      }
      tbDot.classList.toggle('on', rec > 0);
      tbTip.classList.toggle('on', rec > 0);
      tbTip.textContent = rec > 0 ? REC_TIP : '';

      // Loupe (Copy colour, before the toast).
      const pt = s.point || PICK.point;
      sync(loupeBox, PICK.hex, () => loupe(PICK.hex));
      const lo = loupeBox.firstChild;
      const lx = pt.x + 24 + 160 > SCREEN.w ? pt.x - 24 - 160 : pt.x + 24;
      const ly = pt.y + 24 + 184 > SCREEN.h ? pt.y - 24 - 184 : pt.y + 24;
      lo.style.left = lx + 'px';
      lo.style.top = ly + 'px';
      loupeBox.style.opacity = String(kind === 'colour' ? clamp(s.loupe == null ? 1 : s.loupe) * (1 - clamp(card * 4)) * dim : 0);

      // Result card: toast for plain functions, two-column card for Screenshot to AI.
      sync(cardBox, `${kind}|${stopped ? 1 : 0}|${s.copied ? 1 : 0}`, () => cardFor(kind, stopped, !!s.copied));
      const c = cardBox.firstChild;
      cardBox.style.visibility = c && card > 0 ? 'visible' : 'hidden';
      if (c && card > 0) {
        const sel = kind === 'colour' ? { x: pt.x - 8, y: pt.y - 8, w: 16, h: 16 } : (base || { x: 480, y: 270, w: 960, h: 540 });
        const isToast = c.classList.contains('toast');
        const cw = isToast ? c.offsetWidth : (c.classList.contains('ai') ? AI_CARD_W : CARD_W);
        const ch = c.offsetHeight;
        const below = sel.y + sel.h + CARD_GAP;
        const k = ease(card);
        if (isToast) {
          // System toast: always bottom-right below the document window, never over document text.
          const y = Math.min(SCREEN.h - ch - 56, DOC.y + DOC.h + 16);
          c.style.left = 'auto';
          c.style.right = '40px';
          c.style.top = y + 'px';
          c.style.opacity = String(clamp(card * 3));
          c.style.transform = `translateY(${((1 - k) * 16).toFixed(1)}px)`;
        } else {
          const x = Math.max(Math.min(sel.x, SCREEN.w - cw), 0);
          const y = area === 'screen' ? Math.round(SCREEN.h - ch - 64) : (below + ch <= SCREEN.h ? below : Math.max(sel.y - ch - CARD_GAP, 0));
          const sx = Math.max(0.1, sel.w / Math.max(cw, 1)), sy = Math.max(0.1, sel.h / Math.max(ch, 1));
          c.style.right = '';
          c.style.left = x + 'px';
          c.style.top = y + 'px';
          c.style.opacity = String(clamp(card * 3));
          c.style.transform = `translate(${(sel.x - x) * (1 - k)}px, ${(sel.y - y) * (1 - k)}px) scale(${lerp(sx, 1, k)}, ${lerp(sy, 1, k)})`;
        }
      }
    }
    set({});
    return { el, set };
  }

  FL.snip = { mount, REGION, PICK, DOC, SCREEN, KIND_LABEL };
})();
