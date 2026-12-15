// THE script behind bootstrap-removal-measurement.md, beside it. Run in the page, dev server on :5255, Debug.
// Compares 37 computed properties plus a bounding rect for every element, with the
// Bootstrap stylesheet enabled and then disabled, over seven routes with every
// <details> forced open. Blind spot: getComputedStyle(el) cannot see pseudo-element
// rules -- ::file-selector-button was missed this way. Enumerate those separately.
//
// READ THE ELEMENT COUNT BEFORE YOU BELIEVE A ZERO. A stale dev server that 404s on its
// _framework hash never boots the app, so this script walks the boot shell alone and
// returns a clean zero over ~259 elements. That is indistinguishable from a real pass
// unless you look at the element count. This happened during the Bootstrap removal and was
// caught only by eye. Expect ~3140 over the seven routes. This script THROWS rather than
// return a zero it cannot stand behind, and it checks each route separately: a partial boot
// that drops only the small routes still clears any total-only floor.
(async () => {
  const props = ['box-sizing','display','position','margin-top','margin-right','margin-bottom','margin-left','padding-top','padding-left','font-size','font-weight','line-height','font-family','text-align','text-transform','white-space','vertical-align','text-decoration-line','border-top-width','border-left-width','border-radius','color','background-color','overflow','overflow-wrap','clip','cursor','float','width','appearance','outline-offset','resize','list-style-type','-webkit-text-size-adjust','scroll-behavior','min-width','text-indent'];
  const sheet = [...document.styleSheets].find(s => (s.href || '').includes('bootstrap'));
  const go = async (route) => {
    history.pushState({}, '', route);
    window.dispatchEvent(new PopStateEvent('popstate'));
    await new Promise(r => setTimeout(r, 2600));
    [...document.querySelectorAll('details')].forEach(x => x.open = true);
    await new Promise(r => setTimeout(r, 400));
  };
  const key = el => {
    const t = el.tagName.toLowerCase();
    const c = (el.className && typeof el.className === 'string')
      ? '.' + el.className.trim().split(/\s+/).filter(x => !/^b-/.test(x)).slice(0, 2).join('.') : '';
    return t + c;
  };
  const snap = () => [...document.querySelectorAll('*')].map(el => {
    const cs = getComputedStyle(el), r = el.getBoundingClientRect();
    return { k: key(el), rect: [Math.round(r.x), Math.round(r.y), Math.round(r.width), Math.round(r.height)],
             v: props.map(p => cs.getPropertyValue(p)) };
  });
  const routes = ['/', '/tv', '/lists', '/not-found', '/editor', '/tv/24', '/movies/4951-97'];
  const diffs = new Map(), rectMoves = new Map(), routeCounts = new Map();
  let totalEls = 0;
  for (const route of routes) {
    await go(route);
    sheet.disabled = false; await new Promise(r => setTimeout(r, 250)); const a = snap();
    sheet.disabled = true;  await new Promise(r => setTimeout(r, 250)); const b = snap();
    sheet.disabled = false;
    totalEls += a.length;
    routeCounts.set(route, a.length);
    if (a.length !== b.length) { diffs.set('ELEMENT COUNT CHANGED on ' + route, new Set([a.length + ' -> ' + b.length])); continue; }
    for (let i = 0; i < a.length; i++) {
      for (let p = 0; p < props.length; p++) {
        if (a[i].v[p] !== b[i].v[p]) {
          const k = props[p] + '  @ ' + a[i].k;
          if (!diffs.has(k)) diffs.set(k, new Set());
          diffs.get(k).add(a[i].v[p] + ' -> ' + b[i].v[p]);
        }
      }
      if (a[i].rect.join() !== b[i].rect.join()) {
        const k = a[i].k;
        if (!rectMoves.has(k)) rectMoves.set(k, new Set());
        rectMoves.get(k).add(a[i].rect.join() + ' -> ' + b[i].rect.join());
      }
    }
  }
  // Per-route floors, set well under the counts a booted app gives (944/893/73/53/83/912/182).
  // A route that renders its shell but not its content lands far below its own floor even when
  // the total still looks healthy, which a total-only check would wave through.
  const floors = { '/': 400, '/tv': 400, '/lists': 30, '/not-found': 20, '/editor': 30, '/tv/24': 400, '/movies/4951-97': 80 };
  const perRoute = Object.fromEntries(routeCounts);
  const starved = Object.entries(floors)
    .filter(([r, min]) => (routeCounts.get(r) || 0) < min)
    .map(([r, min]) => r + ' walked ' + (routeCounts.get(r) || 0) + ', floor ' + min);
  if (starved.length) {
    throw new Error(
      'INVALID RUN -- the app did not render on ' + starved.length + ' route(s), so a zero here means '
      + 'nothing. Most often a stale dev server: check for a 404 on the _framework hash, restart it, and '
      + 'run again. Starved routes: ' + starved.join(' | ') + '. Total walked: ' + totalEls + '.');
  }
  return JSON.stringify({
    verdict: 'valid run -- every route cleared its floor',
    totalElementsCompared: totalEls, perRoute,
    propertyDiffGroups: diffs.size, rectMovedSelectors: rectMoves.size,
    propertyDiffs: [...diffs].map(([k, v]) => k + '   ' + [...v].slice(0, 3).join(' ; ')) });
})()
