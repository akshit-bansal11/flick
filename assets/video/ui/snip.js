// Snip, rebuilt from apps/desktop/src/snip (SnipApp.tsx, Selection.tsx, Loupe.tsx, ResultCard.tsx, CardBody.tsx, snip.css, card.css).
// FL.snip.mount(root) returns { el, set(state) } and draws a 1920 x 1080 monitor: a sample "screen" (an invented document the OCR reads)
// with the Snip overlay on top. The director scales and crops the monitor for each cut. set is idempotent.
//
// state = { dim 0..1        the scrim on the desktop
//           mode            'copy' | 'translate' | 'ask' | 'colour'  (types.ts:3-14; Tab changes mode)
//           rect            the selection {x,y,w,h} in monitor px; defaults to FL.snip.REGION for text modes, none for colour
//           draw 0..1       how far the drag has gone, from the rect's top-left corner
//           point           {x,y} the pixel under the pointer in colour mode; default FL.snip.PICK.point
//           loupe 0..1      opacity of the colour loupe
//           card 0..1       the result card growing out of the selection (snip.css:197-216, the FLIP morph)
//           copied          label of the card button showing its "Copied" face, or '' }
(function () {
  const { h, sync, clamp, ease, lerp } = FL;
  const SCREEN = { w: 1920, h: 1080 };

  // The invented document the OCR reads. Lines are 56 px apart from y 240; REGION is the two lines the film snips.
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
  // The status chip the colour picker lands on (an invented, ordinary warm tone).
  const CHIP = { x: 1290, y: DOC.top + DOC.step * 4 + 8, w: 150, h: 36, hex: '#d9822b' };
  const PICK = { point: { x: CHIP.x + CHIP.w / 2, y: CHIP.y + CHIP.h / 2 }, hex: CHIP.hex };

  // snip/types.ts:9-14 MODE_LABEL; SnipApp.tsx:10-13 AREA_HINT and COLOUR_HINT; ResultCard.tsx:76-80 titles; copy.ts none needed.
  const MODE_LABEL = { copy: 'Copy text', translate: 'Translate', ask: 'Ask about this', colour: 'Pick colour' };
  const AREA_HINT = 'Drag to select · Arrows move · Shift+Arrows resize · Enter snips · Tab changes mode · Esc cancels';
  const COLOUR_HINT = 'Move to a pixel · Click or Enter copies its colour · Arrows nudge · Tab changes mode · Esc cancels';
  const HANDLES = ['nw', 'n', 'ne', 'e', 'se', 's', 'sw', 'w'];
  const CARD_W = 520; // snip.css --snip-card-w
  const CARD_GAP = 8; // geometry.ts:19
  const TARGET = 'French'; // fixture: the language the film translates into

  // snip/colour.ts:1-24, ported as is.
  const lin = (c) => { const v = c / 255; return v <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4; };
  const round = (v, d) => Number(v.toFixed(d));
  const rgbOf = (hex) => [1, 3, 5].map((i) => parseInt(hex.slice(i, i + 2), 16));
  const rgbText = ([r, g, b]) => `rgb(${r}, ${g}, ${b})`;
  const oklchText = ([r, g, b]) => {
    const [lr, lg, lb] = [r, g, b].map(lin);
    const l = Math.cbrt(0.4122214708 * lr + 0.5363325363 * lg + 0.0514459929 * lb);
    const m = Math.cbrt(0.2119034982 * lr + 0.6806995451 * lg + 0.1073969566 * lb);
    const s = Math.cbrt(0.0883024619 * lr + 0.2817188376 * lg + 0.6299787005 * lb);
    const L = 0.2104542553 * l + 0.793617785 * m - 0.0040720468 * s;
    const a = 1.9779984951 * l - 2.428592205 * m + 0.4505937099 * s;
    const bb = 0.0259040371 * l + 0.7827717662 * m - 0.808675766 * s;
    const C = Math.hypot(a, bb);
    const H = C < 0.0004 ? 0 : ((Math.atan2(bb, a) * 180) / Math.PI + 360) % 360;
    return `oklch(${round(L, 3)} ${round(C, 3)} ${round(H, 1)})`;
  };

  const box = (x, y, w, hh) => ({ left: x + 'px', top: y + 'px', width: Math.max(0, w) + 'px', height: Math.max(0, hh) + 'px' });

  // The sample screen: the desktop, one document window, and the status chip.
  function screen() {
    const win = h('div', { class: 'fl-doc', style: box(DOC.x, DOC.y, DOC.w, DOC.h) },
      h('div', { class: 'fl-doc-bar' }, h('span', { class: 'fl-doc-dots' }, h('i'), h('i'), h('i')), h('span', { class: 'fl-doc-name', text: 'warehouse-notes.txt' })));
    LINES.forEach((l, i) => win.append(h('div', { class: 'fl-doc-line' + (l.c ? ' ' + l.c : ''), style: { left: DOC.pad + 'px', top: DOC.top - DOC.y + DOC.step * i + 'px' }, text: l.t })));
    win.append(h('span', { class: 'fl-doc-chip', style: { ...box(CHIP.x - DOC.x, CHIP.y - DOC.y, CHIP.w, CHIP.h), background: CHIP.hex }, text: 'ON HOLD' }));
    return h('div', { class: 'fl-screen' }, win);
  }

  const btn = (label, cls, copied, ...kids) => h('span', { class: 'fl-snip-btn' + (cls ? ' ' + cls : ''), 'data-label': label },
    h('span', { class: 'fl-snip-face' },
      h('span', { class: 'fl-snip-face-part' + (copied ? ' off' : '') }, ...kids),
      h('span', { class: 'fl-snip-face-part' + (copied ? '' : ' off') }, FL.svg('svg', { class: 'fl-snip-check', viewBox: '0 0 24 24', fill: 'none', stroke: 'currentColor', 'stroke-width': '2', 'stroke-linecap': 'round', 'stroke-linejoin': 'round' }, FL.svg('polyline', { points: '20 6 9 17 4 12' })), 'Copied')));

  // CardBody.tsx:62-86 Section; :90-110 Translated; :112-126 Disclosure; :128-148 ColourRows.
  const section = (title, text, copied, primary) => h('section', { class: 'fl-snip-sec' },
    h('div', { class: 'fl-snip-sec-head' }, h('h3', { class: 'fl-snip-label', text: title }), btn('Copy ' + title.toLowerCase(), primary ? 'primary' : '', copied, 'Copy', primary ? h('kbd', { class: 'fl-snip-key', text: 'enter' }) : null)),
    h('p', { class: 'fl-snip-text', text }));
  const head = (title, pill) => h('header', { class: 'fl-snip-head' },
    h('div', { class: 'fl-snip-title' }, h('h2', { text: title }), pill ? h('span', { class: 'fl-snip-pill', text: pill }) : null),
    h('span', { class: 'fl-snip-btn ghost' }, 'Close ', h('kbd', { class: 'fl-snip-key', text: 'esc' })));

  function cardFor(result, copied) {
    if (result === 'copy') return h('section', { class: 'fl-snip-card toast' }, h('p', { text: 'Copied 2 lines.' }));
    if (result === 'translate') {
      return h('section', { class: 'fl-snip-card' }, head('Translation', `Into ${TARGET}`),
        h('div', { class: 'fl-snip-body' },
          h('section', { class: 'fl-snip-sec' }, h('h3', { class: 'fl-snip-label', text: 'Original · English' }), h('p', { class: 'fl-snip-source', text: 'Order 4417 ships Friday\nDock 6, carrier pickup at 9:30' })),
          section('Natural', 'La commande 4417 part vendredi.\nQuai 6, enlèvement par le transporteur à 9 h 30.', copied === 'Copy natural', true),
          section('Literal', 'Commande 4417 expédie vendredi.\nQuai 6, ramassage transporteur à 9:30.', copied === 'Copy literal', false)),
        h('footer', { class: 'fl-snip-foot' },
          h('div', { class: 'fl-snip-meta' }, h('p', { class: 'fl-snip-note', text: 'AI generated · Local model' })),
          h('div', { class: 'fl-snip-actions' }, btn('Copy image', '', false, 'Copy image'), btn('Save PNG', '', false, 'Save PNG'), btn('Ask about this', '', false, 'Ask about this'))));
    }
    if (result === 'colour') {
      const rgb = rgbOf(PICK.hex);
      return h('section', { class: 'fl-snip-card' }, head(`Picked ${PICK.hex}`),
        h('div', { class: 'fl-snip-body' }, h('div', { class: 'fl-snip-colour' },
          h('span', { class: 'fl-snip-swatch', style: { background: PICK.hex } }),
          h('dl', { class: 'fl-snip-colour-rows' }, [['Hex', PICK.hex], ['RGB', rgbText(rgb)], ['OKLCH', oklchText(rgb)]].map(([k, v]) => h('div', {}, h('dt', { text: k }), h('dd', { text: v })))))),
        h('footer', { class: 'fl-snip-foot' }, h('div', { class: 'fl-snip-actions' },
          btn('Copy hex', 'primary', copied === 'Copy hex', 'Copy hex', h('kbd', { class: 'fl-snip-key', text: 'enter' })),
          btn('Copy rgb', '', copied === 'Copy rgb', 'Copy rgb'), btn('Copy oklch', '', copied === 'Copy oklch', 'Copy oklch'))));
    }
    return null;
  }

  // Loupe.tsx:30-45: 9 x 9 cells, the middle one outlined; the cells are the invented chip against the document.
  function loupe(hex) {
    const grid = h('div', { class: 'fl-snip-loupe-grid' });
    for (let i = 0; i < 81; i++) {
      const dx = (i % 9) - 4, dy = Math.floor(i / 9) - 4;
      grid.append(h('span', { class: 'fl-snip-loupe-cell' + (i === 40 ? ' mid' : ''), style: { background: Math.abs(dx) <= 3 && Math.abs(dy) <= 3 ? hex : '#1b1b1d' } }));
    }
    return h('div', { class: 'fl-snip-loupe' }, grid, h('span', { class: 'fl-snip-loupe-hex', text: hex }));
  }

  function mount(root) {
    const scr = screen();
    const scrim = h('div', { class: 'fl-snip-scrim' }, h('div'), h('div'), h('div'), h('div'));
    const hint = h('p', { class: 'fl-snip-hint' });
    const modes = h('div', { class: 'fl-snip-modes' });
    const frame = h('div', { class: 'fl-snip-frame' }, ...HANDLES.map((s) => h('span', { class: 'fl-snip-handle ' + s })), h('span', { class: 'fl-snip-size' }));
    const loupeBox = h('div', { class: 'fl-snip-loupe-slot' });
    const cardBox = h('div', { class: 'fl-snip-card-slot' });
    const over = h('div', { class: 'fl-snip' }, scrim, hint, modes, frame, loupeBox, cardBox);
    const el = root.appendChild(h('div', { class: 'fl-monitor' }, scr, over));
    const sizeEl = frame.querySelector('.fl-snip-size');

    function set(state) {
      const s = state || {};
      const mode = s.mode || 'copy';
      const dim = clamp(s.dim == null ? 0 : s.dim);
      const card = clamp(s.card || 0);
      const draw = ease(s.draw == null ? 1 : s.draw);
      const full = s.rect || (mode === 'colour' ? null : REGION);
      const r = full ? { x: full.x, y: full.y, w: full.w * draw, h: full.h * draw } : { x: 0, y: 0, w: 0, h: 0 };
      over.style.visibility = dim > 0 ? 'visible' : 'hidden';

      // scrim: four rects around the selection (Selection.tsx:17-26), 42% then 22% once a card is open (snip.css:12-21).
      over.style.setProperty('--snip-scrim', `${lerp(42, 22, card)}%`);
      scrim.style.opacity = String(dim);
      const q = [box(0, 0, SCREEN.w, r.y), box(0, r.y, r.x, r.h), box(r.x + r.w, r.y, SCREEN.w - r.x - r.w, r.h), box(0, r.y + r.h, SCREEN.w, SCREEN.h - r.y - r.h)];
      scrim.childNodes.forEach((n, i) => Object.assign(n.style, q[i]));

      // hint pill, plus the film-only mode strip (DESIGN.md): the app does not show the mode name.
      hint.textContent = mode === 'colour' ? COLOUR_HINT : AREA_HINT;
      hint.style.opacity = String(dim * (1 - clamp(card * 4)));
      sync(modes, mode, () => Object.keys(MODE_LABEL).map((m) => h('span', { class: m === mode ? 'on' : '', text: MODE_LABEL[m] })));
      modes.style.opacity = hint.style.opacity;

      // frame (Selection.tsx:30-54): hidden in colour mode and once the card is open.
      const showFrame = full && r.w > 0 && r.h > 0;
      frame.style.visibility = showFrame ? 'visible' : 'hidden';
      if (showFrame) {
        Object.assign(frame.style, box(r.x, r.y, r.w, r.h));
        frame.style.opacity = String(dim * (1 - clamp(card * 3)));
        sizeEl.textContent = `${Math.round(r.w)} × ${Math.round(r.h)}`;
        sizeEl.className = 'fl-snip-size' + (r.y < 24 ? ' in' : '');
      }

      // loupe (colour mode, before the card)
      const pt = s.point || PICK.point;
      sync(loupeBox, PICK.hex, () => loupe(PICK.hex));
      const lo = loupeBox.firstChild;
      const lx = pt.x + 24 + 160 > SCREEN.w ? pt.x - 24 - 160 : pt.x + 24; // geometry.ts:96-100 loupePosition
      const ly = pt.y + 24 + 184 > SCREEN.h ? pt.y - 24 - 184 : pt.y + 24;
      lo.style.left = lx + 'px';
      lo.style.top = ly + 'px';
      loupeBox.style.opacity = String(mode === 'colour' ? clamp(s.loupe == null ? 1 : s.loupe) * (1 - clamp(card * 4)) * dim : 0);

      // result card (ResultCard.tsx:82-215): copy -> toast, translate -> dialog, colour -> dialog, ask closes the overlay (no card).
      const result = mode === 'copy' ? 'copy' : mode === 'translate' ? 'translate' : mode === 'colour' ? 'colour' : '';
      sync(cardBox, `${result}|${s.copied || ''}`, () => cardFor(result, s.copied || ''));
      const c = cardBox.firstChild;
      cardBox.style.visibility = c && card > 0 ? 'visible' : 'hidden';
      if (c && card > 0) {
        const sel = full || { x: 480, y: 270, w: 960, h: 540 }; // centred(screen), geometry.ts:50-54
        const cw = c.classList.contains('toast') ? c.offsetWidth : CARD_W;
        const ch = c.offsetHeight;
        const x = Math.max(Math.min(sel.x, SCREEN.w - cw), 0);
        const below = sel.y + sel.h + CARD_GAP;
        const y = below + ch <= SCREEN.h ? below : Math.max(sel.y - ch - CARD_GAP, 0); // geometry.ts:66-71 cardPosition
        const k = ease(card);
        const sx = sel.w / cw, sy = sel.h / ch;
        c.style.left = x + 'px';
        c.style.top = y + 'px';
        c.style.opacity = String(clamp(card * 3));
        c.style.transform = `translate(${(sel.x - x) * (1 - k)}px, ${(sel.y - y) * (1 - k)}px) scale(${lerp(sx, 1, k)}, ${lerp(sy, 1, k)})`;
      }
    }
    set({});
    return { el, set };
  }

  FL.snip = { mount, REGION, PICK, SCREEN, MODE_LABEL };
})();
