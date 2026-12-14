// The keycap overlay. The app draws chords as plain mono text (apps/desktop/src/keycaps.css:1-5), so the caps themselves are film-only
// (DESIGN.md "Keycaps"). FL.keys.mount(root) returns { el, set({keys, press, show}) }.
//   keys   array of labels, a chord is several caps joined by "+": ['Alt', 'Space'], ['Ctrl', 'Alt', 'C'], ['/'].
//   press  0..1, 0 = up, 1 = fully down (the director holds the press tier: down 60 ms, up 90 ms).
//   show   0..1 fade of the whole overlay, default 1 when there are keys.
// Idempotent: the same state gives the same DOM.
(function () {
  const { h, sync, clamp } = FL;

  function mount(root) {
    const el = root.appendChild(h('div', { class: 'fl-keys' }));
    function set(state) {
      const keys = (state && state.keys) || [];
      const press = clamp((state && state.press) || 0);
      const show = keys.length ? clamp(state && state.show != null ? state.show : 1) : 0;
      sync(el, keys.join('\u0001'), () => keys.flatMap((k, i) => [
        i ? h('span', { class: 'fl-key-plus', text: '+' }) : null,
        h('kbd', { class: 'fl-keycap' + (k.length > 2 ? ' wide' : ''), text: k }),
      ]));
      el.style.opacity = String(show);
      el.style.setProperty('--press', String(press));
      el.style.visibility = show > 0 ? 'visible' : 'hidden';
    }
    set({});
    return { el, set };
  }

  FL.keys = { mount };
})();
