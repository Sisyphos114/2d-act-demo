"""定位「自动 · Ns」chip 的所有候选，取正确那个点开参数面板。"""
import asyncio, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _cdp import CDP

BASE = os.path.dirname(os.path.abspath(__file__))

CAND = r"""(() => {
  const out = [];
  for (const e of document.querySelectorAll('span,div,button')) {
    const t = (e.innerText||'').trim();
    if (!/^自动\s*·\s*\d+s$/.test(t)) continue;
    const r = e.getBoundingClientRect();
    out.push({t: t, vis: !!e.offsetParent, x: Math.round(r.x), y: Math.round(r.y),
              w: Math.round(r.width), h: Math.round(r.height), tag: e.tagName});
  }
  return {ih: innerHeight, iw: innerWidth, out: out};
})()"""

async def main():
    async with CDP() as c:
        await c.nav("https://www.dola.com/chat/")
        await asyncio.sleep(8)
        xy = await c.js("""(() => {
            for (const e of document.querySelectorAll('span,div,button')) {
              if ((e.innerText||'').trim() !== '视频生成' || !e.offsetParent) continue;
              const r = e.getBoundingClientRect();
              if (r.width > 60 && r.height > 24 && r.top > innerHeight*0.6)
                return [Math.round(r.x + r.width/2), Math.round(r.y + r.height/2)];
            }
            return null;
        })()""")
        print("视频生成 @", xy)
        if xy:
            await c.click_at(*xy)
            await asyncio.sleep(3.5)
        d = await c.js(CAND)
        print("视口 %dx%d" % (d["iw"], d["ih"]))
        for o in d["out"]:
            print("  候选", o)
        # 取可见、y 最大、宽度最大（外层）
        cand = [o for o in d["out"] if o["vis"] and o["y"] < d["ih"]]
        if cand:
            cand.sort(key=lambda o: (o["y"], o["w"]), reverse=True)
            t = cand[0]
            cx, cy = t["x"] + t["w"] // 2, t["y"] + t["h"] // 2
            print("点击", t["t"], "@", (cx, cy))
            await c.click_at(cx, cy)
            await asyncio.sleep(3)
        await c.shot(os.path.join(BASE, "_shots", "dola_panel2.png"))
        D = await c.js(r"""(() => {
          const out = [];
          for (const el of document.querySelectorAll('button,[role=button],div,span')) {
            const r = el.getBoundingClientRect();
            if (r.width < 10 || r.height < 10 || !el.offsetParent) continue;
            const t = (el.innerText || '').trim();
            if (!t || t.length > 20 || t.includes('\n')) continue;
            out.push(t + ' @' + Math.round(r.x + r.width/2) + ',' + Math.round(r.y + r.height/2)
                     + ' ' + Math.round(r.width) + 'x' + Math.round(r.height) + ' ' + el.tagName);
          }
          return [...new Set(out)];
        })()""")
        print("--- 全页文本节点（去重，按下半屏过滤）---")
        for s in D:
            print("  ", s)

asyncio.run(main())
