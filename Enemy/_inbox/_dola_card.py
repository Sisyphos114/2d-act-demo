FIND_CARD = r"""
(() => {
  const vs = [...document.querySelectorAll('video')];
  let rect = null;
  const w = document.querySelector('[class*="video-player-wrapper"]');
  if (w) {
    const r = w.getBoundingClientRect();
    if (r.width > 40 && r.height > 40) {
      rect = [Math.round(r.x + r.width/2), Math.round(r.y + r.height/2)];
    }
  }
  const imgs = [...document.querySelectorAll('img')].filter(i => (i.src||'').includes('flow-image-sign'));
  if (!rect) {
    for (let k = imgs.length - 1; k >= 0; k--) {
      const r = imgs[k].getBoundingClientRect();
      if (r.width > 80 && r.height > 80) {
        rect = [Math.round(r.x + r.width/2), Math.round(r.y + r.height/2)];
        break;
      }
    }
  }
  const last = vs.length ? vs[vs.length - 1] : null;
  const src = last ? (last.currentSrc || last.src) : null;
  return {hasVideo: !!src, src: src, imgCount: imgs.length, rect: rect};
})()
"""
