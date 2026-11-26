"""扫描 Dola 侧栏最近会话，列出标题与 URL。只读。"""
import asyncio, os, sys, json
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _cdp import CDP

JS = r"""(() => {
  const out = {cur: location.href, title: document.title, convs: [], card: null};
  for (const a of document.querySelectorAll('a[href*="/chat/"]')) {
    const t = (a.innerText || '').trim().replace(/\s+/g, ' ');
    const r = a.getBoundingClientRect();
    if (r.width < 40) continue;
    if (!t || t.length > 40) continue;
    out.convs.push({t: t, href: a.href});
  }
  const w = document.querySelector('[class*="video-player-wrapper"]');
  if (w) { const r = w.getBoundingClientRect();
    out.card = {x: Math.round(r.x), y: Math.round(r.y), w: Math.round(r.width), h: Math.round(r.height)}; }
  return out;
})()"""

async def main():
    async with CDP() as c:
        d = await c.js(JS)
        print("当前:", d["cur"], "|", d["title"])
        print("当前页卡片:", d["card"])
        seen = set()
        for o in d["convs"]:
            if o["t"] in seen: continue
            seen.add(o["t"])
            print("  ", o["t"][:28], "->", o["href"][:60])

asyncio.run(main())
