"""点「视频生成」芯片，dump 切换后的底栏参数。只读（不发送）。"""
import asyncio, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _cdp import CDP

BASE = os.path.dirname(os.path.abspath(__file__))

DUMP = r"""(() => {
  const out = {url: location.href, items: [], slider: null, icons: []};
  const seen = new Set();
  for (const el of document.querySelectorAll('button,[role=button],div,span')) {
    const r = el.getBoundingClientRect();
    if (r.width < 10 || r.height < 10) continue;
    if (r.top < innerHeight * 0.62) continue;
    if (r.bottom > innerHeight) continue;
    const t = (el.innerText || '').trim();
    if (t && t.length <= 24 && !t.includes('\n')) {
      const k = t + Math.round(r.x) + Math.round(r.y);
      if (!seen.has(k)) { seen.add(k);
        out.items.push({t: t, x: Math.round(r.x), y: Math.round(r.y),
                        w: Math.round(r.width), h: Math.round(r.height), tag: el.tagName}); }
    } else if (!t) {
      out.icons.push({x: Math.round(r.x), y: Math.round(r.y),
                      w: Math.round(r.width), h: Math.round(r.height), tag: el.tagName,
                      cls: String(el.className||'').slice(0,26)});
    }
  }
  const s = document.querySelector('[role=slider], input[type=range]');
  if (s) { const r = s.getBoundingClientRect();
    out.slider = {tag: s.tagName, now: s.getAttribute('aria-valuenow'),
                  x: Math.round(r.x), y: Math.round(r.y),
                  w: Math.round(r.width), h: Math.round(r.height)}; }
  return out;
})()"""

async def main():
    async with CDP() as c:
        await c.nav("https://www.dola.com/chat/")
        await asyncio.sleep(8)
        # 点「视频生成」芯片
        xy = await c.js("""(() => {
            const els = [...document.querySelectorAll('span,div,button')]
              .filter(e => (e.innerText||'').trim() === '视频生成' && e.offsetParent);
            for (const e of els) {
              const r = e.getBoundingClientRect();
              if (r.width > 60 && r.height > 24 && r.top > innerHeight*0.6)
                return [Math.round(r.x + r.width/2), Math.round(r.y + r.height/2)];
            }
            return null;
        })()""")
        print("视频生成芯片 @", xy)
        if xy:
            await c.click_at(*xy)
            await asyncio.sleep(4)
        await c.shot(os.path.join(BASE, "_shots", "dola_vmode.png"))
        d = await c.js(DUMP)
        print("URL:", d.get("url"))
        print("--- 文本项 ---")
        for o in d.get("items", [])[:30]:
            print(f"  {o['t'][:22]:24s} x={o['x']:4d} y={o['y']:4d} {o['w']}x{o['h']} {o['tag']}")
        print("--- 无字图标 ---")
        for o in d.get("icons", [])[:14]:
            print(f"  x={o['x']:4d} y={o['y']:4d} {o['w']}x{o['h']} {o['tag']} {o['cls']}")
        print("SLIDER:", d.get("slider"))

asyncio.run(main())
