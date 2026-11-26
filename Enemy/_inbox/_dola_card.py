"""看 Dola 生成完成后的页面：找视频/封面元素与直链。只读。"""
import asyncio, os, sys, json
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _cdp import CDP

BASE = os.path.dirname(os.path.abspath(__file__))

JS = r"""(() => {
  const out = {videos: [], imgs: [], vids2: [], plays: []};
  for (const v of document.querySelectorAll('video')) {
    const r = v.getBoundingClientRect();
    out.videos.push({src: v.currentSrc || v.src, poster: v.poster,
                     w: Math.round(r.width), h: Math.round(r.height),
                     x: Math.round(r.x), y: Math.round(r.y)});
  }
  for (const i of document.querySelectorAll('img')) {
    const s = i.src || '';
    if (!/blob:|flow-image|video|cover|poster/.test(s)) continue;
    const r = i.getBoundingClientRect();
    out.imgs.push({src: s.slice(0, 150), w: Math.round(r.width), h: Math.round(r.height),
                   x: Math.round(r.x), y: Math.round(r.y)});
  }
  for (const e of document.querySelectorAll('[class*="play"],[class*="video-player"],[class*="cover"]')) {
    const r = e.getBoundingClientRect();
    if (r.width < 60 || r.height < 40) continue;
    out.plays.push({cls: String(e.className).slice(0, 50),
                    x: Math.round(r.x), y: Math.round(r.y),
                    w: Math.round(r.width), h: Math.round(r.height)});
  }
  return out;
})()"""

async def main():
    async with CDP() as c:
        d = await c.js(JS)
        print("videos:", json.dumps(d.get("videos"), ensure_ascii=False, indent=1))
        print("--- plays ---")
        for o in (d.get("plays") or [])[:10]:
            print("  ", o)
        print("--- imgs ---")
        for o in (d.get("imgs") or [])[:10]:
            print("  ", o)
        await c.shot(os.path.join(BASE, "_shots", "dola_card.png"))

asyncio.run(main())
