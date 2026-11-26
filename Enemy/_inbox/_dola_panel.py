"""点「自动 · 10s」打开参数面板，dump 比例/时长控件。只读。"""
import asyncio, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _cdp import CDP

BASE = os.path.dirname(os.path.abspath(__file__))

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
        if xy:
            await c.click_at(*xy)
            await asyncio.sleep(3.5)
        # 点「自动 · 10s」
        xy2 = await c.js("""(() => {
            for (const e of document.querySelectorAll('span,div,button')) {
              const t = (e.innerText||'').trim();
              if (!/自动\\s*·\\s*\\d+s/.test(t) || !e.offsetParent) continue;
              const r = e.getBoundingClientRect();
              if (r.width > 60 && r.height > 24 && r.top > innerHeight*0.6)
                return [Math.round(r.x + r.width/2), Math.round(r.y + r.height/2)];
            }
            return null;
        })()""")
        print("自动·10s @", xy2)
        if xy2:
            await c.click_at(*xy2)
            await asyncio.sleep(3)
        await c.shot(os.path.join(BASE, "_shots", "dola_panel.png"))
        d = await c.js(r"""(() => {
          const out = {items: [], slider: []};
          const seen = new Set();
          for (const el of document.querySelectorAll('button,[role=button],div,span')) {
            const r = el.getBoundingClientRect();
            if (r.width < 10 || r.height < 10) continue;
            const t = (el.innerText || '').trim();
            if (!t || t.length > 20 || t.includes('\n')) continue;
            const k = t + Math.round(r.x) + Math.round(r.y);
            if (seen.has(k)) continue; seen.add(k);
            out.items.push({t: t, x: Math.round(r.x), y: Math.round(r.y),
                            w: Math.round(r.width), h: Math.round(r.height), tag: el.tagName});
          }
          for (const s of document.querySelectorAll('[role=slider],[aria-valuenow],input[type=range]')) {
            const r = s.getBoundingClientRect();
            out.slider.push({tag: s.tagName, now: s.getAttribute('aria-valuenow'),
                             min: s.getAttribute('aria-valuemin'), max: s.getAttribute('aria-valuemax'),
                             x: Math.round(r.x), y: Math.round(r.y),
                             w: Math.round(r.width), h: Math.round(r.height)});
          }
          return out;
        })()""")
        print("--- 面板项 ---")
        for o in d.get("items", []):
            if o["y"] < 300: continue
            print(f"  {o['t'][:22]:24s} x={o['x']:4d} y={o['y']:4d} {o['w']}x{o['h']} {o['tag']}")
        print("SLIDER:", d.get("slider"))

asyncio.run(main())
