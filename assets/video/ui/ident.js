// The Flick ident: the mark (assets/logo/mark.svg) pops in part by part on a spring, slides left as the wordmark (assets/logo/wordmark.svg)
// pops in beside it (the lockup, assets/logo/lockup.svg: tile at 0, wordmark at x 78 of 207), then "Flick to anything." holds.
// FL.ident.draw(el, t): a pure function of t in seconds; it builds the SVG on first use and only sets attributes after that.
(function () {
  const { h, svg, clamp, seg, ease, easeOut, spring, lerp } = FL;
  const DURATION = 3.2;

  // Paths copied from assets/logo/mark.svg and wordmark.svg; c is the centre each part scales about; role: i ink, a accent.
  const MARK = [
    { d: 'M20.5 40.5H29.5V50A4.5 4.5 0 0 1 20.5 50Z', c: [25, 45], r: 'i' },
    { d: 'M20.5 25.5V24A13.5 13.5 0 0 1 34 10.5H35A4.5 4.5 0 0 1 35 19.5H34A4.5 4.5 0 0 0 29.5 24V25.5Z', c: [28, 22], r: 'i' },
    { d: 'M16 28.5H46A4.5 4.5 0 0 1 46 37.5H16A4.5 4.5 0 0 1 16 28.5Z', c: [31, 33], r: 'a' },
    { d: 'M44.5 15A4.5 4.5 0 1 1 53.5 15A4.5 4.5 0 1 1 44.5 15Z', c: [49, 15], r: 'a' },
  ];
  // Pop order of the wordmark: F, its bar, l, i and its dot, c, k.
  const WORD = [
    { d: 'M8.5 40.5H17.5V50A4.5 4.5 0 0 1 8.5 50Z', c: [13, 45], r: 'i' },
    { d: 'M8.5 25.5V24A13.5 13.5 0 0 1 22 10.5H23A4.5 4.5 0 0 1 23 19.5H22A4.5 4.5 0 0 0 17.5 24V25.5Z', c: [16, 22], r: 'i' },
    { d: 'M7 28.5H27A4.5 4.5 0 0 1 27 37.5H7A4.5 4.5 0 0 1 7 28.5Z', c: [17, 33], r: 'a' },
    { d: 'M34.5 15A4.5 4.5 0 0 1 43.5 15V41A4.5 4.5 0 0 0 48 45.5H49A4.5 4.5 0 0 1 49 54.5H48A13.5 13.5 0 0 1 34.5 41Z', c: [41, 35], r: 'i' },
    { d: 'M60.5 33A4.5 4.5 0 0 1 69.5 33V50A4.5 4.5 0 0 1 60.5 50Z', c: [65, 41], r: 'i' },
    { d: 'M60.5 15A4.5 4.5 0 1 1 69.5 15A4.5 4.5 0 1 1 60.5 15Z', c: [65, 15], r: 'a' },
    { d: 'M99.96 49.86A13 13 0 1 1 99.96 33.14A4.5 4.5 0 0 1 93.06 38.93A4 4 0 1 0 93.06 44.07A4.5 4.5 0 0 1 99.96 49.86Z', c: [93, 41.5], r: 'i' },
    { d: 'M104.5 15A4.5 4.5 0 0 1 113.5 15V50A4.5 4.5 0 0 1 104.5 50Z', c: [109, 32], r: 'i' },
    { d: 'M113.107 46.7551L124.107 36.2551A4.5 4.5 0 0 0 117.893 29.7449L106.893 40.2449A4.5 4.5 0 0 0 113.107 46.7551Z', c: [115, 38], r: 'i' },
    { d: 'M111.174 41.8686L117.674 52.3686A4.5 4.5 0 0 0 125.326 47.6314L118.826 37.1314A4.5 4.5 0 0 0 111.174 41.8686Z', c: [118, 45], r: 'i' },
  ];
  const T = { tile: [0, 0.35], mark: 0.05, markStep: 0.04, slide: [0.45, 0.85], word: 0.6, wordStep: 0.03, pop: 0.28, tag: [2.0, 2.6] };

  const part = (p) => svg('path', { d: p.d, class: 'fl-ident-' + p.r });

  function build(el) {
    const tile = svg('rect', { width: '64', height: '64', rx: '15', class: 'fl-ident-tile' });
    const markG = svg('g', {}, ...MARK.map(part));
    const wordG = svg('g', {}, ...WORD.map(part));
    const lock = svg('svg', { class: 'fl-ident-svg', viewBox: '0 0 207 64', 'aria-hidden': 'true' }, svg('g', { class: 'fl-ident-mark' }, tile, markG), wordG);
    const tag = h('div', { class: 'fl-ident-tag' }, 'Flick to ', h('b', { text: 'anything.' }));
    el.classList.add('fl-ident');
    el.replaceChildren(lock, tag);
    el.__ident = { tile, markG, wordG, mark: lock.firstChild, tag, markP: [...markG.children], wordP: [...wordG.children] };
    return el.__ident;
  }

  // A part's pop: scale 0.55 -> 1 on the spring, fading in over the first quarter (the Edgepad ident's pop, MOTION.md M-IDENT).
  const pop = (node, p, t, start) => {
    const x = clamp((t - start) / T.pop);
    const k = 0.55 + 0.45 * spring(x);
    node.setAttribute('transform', `translate(${p.c[0]} ${p.c[1]}) scale(${k.toFixed(4)}) translate(${-p.c[0]} ${-p.c[1]})`);
    node.style.opacity = String(clamp(x / 0.25));
  };

  function draw(el, t) {
    const s = el.__ident || build(el);
    t = Math.max(0, +t || 0);
    const tk = seg(t, T.tile[0], T.tile[1]);
    const tileK = 0.55 + 0.45 * spring(tk);
    s.tile.setAttribute('transform', `translate(32 32) scale(${tileK.toFixed(4)}) translate(-32 -32)`);
    s.tile.style.opacity = String(clamp(tk / 0.25));
    s.markP.forEach((n, i) => pop(n, MARK[i], t, T.mark + i * T.markStep));
    // The mark starts centred in the lockup (207 - 64) / 2 and slides to x 0 as the wordmark arrives.
    const slide = ease(seg(t, T.slide[0], T.slide[1]));
    s.mark.setAttribute('transform', `translate(${lerp((207 - 64) / 2, 0, slide).toFixed(3)} 0)`);
    s.wordG.setAttribute('transform', 'translate(78 0)');
    s.wordP.forEach((n, i) => pop(n, WORD[i], t, T.word + i * T.wordStep));
    const g = easeOut(seg(t, T.tag[0], T.tag[1]));
    s.tag.style.opacity = String(g);
    s.tag.style.transform = `translateY(${((1 - g) * 18).toFixed(2)}px)`;
  }

  FL.ident = { draw, DURATION };
})();
