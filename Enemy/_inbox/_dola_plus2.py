"""以「视频生成」chip 为基准，找 composer 里的加号按钮。只读。"""
import asyncio, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _cdp import CDP

JS = r"""(() => {
  // 「视频生成」chip 取最外层（宽度最大的可见节点）
  let chip = null;
  for (const e of document.querySelectorAll('button,[role=button],div,span')) {
    if (!e.offsetParent) continue;
    if ((e.innerText || '').trim() !== '视频生成') continue;
    const r = e.getBoundingClientRect();
    if (r.width < 60 || r.height < 24) continue;
    if (!chip || r.width > chip.w) chip = {x: r.x, y: r.y, w: r.width, h: r.height};
  }
  if (!chip) return {err: 'no chip'};
  const cy = chip.y + chip.h / 2;
  const cand = [];
  for (const e of document.querySelectorAll('button,[role=button],div,span')) {
    if (!e.offsetParent) continue;
    if ((e.innerText || '').trim()) continue;
    const r = e.getBoundingClientRect();
    if (r.width < 16 || r.width > 48 || r.height < 16 || r.height > 48) continue;
    if (r.x + r.width > chip.x + 4) continue;          // 必须在 chip 左侧
    if (Math.abs((r.y + r.height / 2) - cy) > 24) continue;
    cand.push({x: Math.round(r.x + r.width / 2), y: Math.round(r.y + r.height / 2),
               w: Math.round(r.width), h: Math.round(r.height), tag: e.tagName});
  }
  cand.sort((a, b) => b.x - a.x);                      // 离 chip 最近的
  return {chip: chip, cand: cand, ih: innerHeight, iw: innerWidth};
})()"""

async def main():
    async with CDP() as c:
        await c.nav("https://www.dola.com/chat/")
        await asyncio.sleep(8)
        # 确保视频模式
        d0 = await c.js(JS)
        if d0.get("err"):
            xy = await c.js("""(() => {
                for (const e of document.querySelectorAll('span,div,button')) {
                  if ((e.innerText||'').trim() !== '视频生成' || !e.offsetParent) continue;
                  const r = e.getBoundingClientRect();
                  if (r.width > 60 && r.height > 24 && r.top > innerHeight*0.6)
                    return [Math.round(r.x + r.width/2), Math.round(r.y + r.height/2)];
                }
                return null;
            })()""")
            print("先切视频模式 @", xy)
            if xy:
                await c.click_at(*xy)
                await asyncio.sleep(4)
            d0 = await c.js(JS)
        print("视口 %sx%s" % (d0.get("iw"), d0.get("ih")))
        print("chip:", d0.get("chip"))
        for o in d0.get("cand", []):
            print("  候选", o)
        await c.shot(os.path.join(os.path.dirname(os.path.abspath(__file__)), "_shots", "dola_plus2.png"))

asyncio.run(main())
