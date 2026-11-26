"""dump Dola 新版首页结构：功能芯片、输入框、底部按钮。只读。"""
import asyncio, os, sys, json
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _cdp import CDP

BASE = os.path.dirname(os.path.abspath(__file__))

DUMP = r"""(() => {
  const out = {url: location.href, chips: [], btns: [], editor: null};
  for (const el of document.querySelectorAll('button,[role=button],div,span,a')) {
    const r = el.getBoundingClientRect();
    if (r.width < 10 || r.height < 10) continue;
    if (r.top > innerHeight) continue;
    const t = (el.innerText || '').trim();
    if (!t || t.length > 24 || t.includes('\n')) continue;
    const rec = {t: t, x: Math.round(r.x), y: Math.round(r.y),
                 w: Math.round(r.width), h: Math.round(r.height), tag: el.tagName};
    if (/视频生成|图像生成|帮我写作|更多|对话|工作|Seedance|自动|\\d+s|\\d+:\\d+/.test(t)) out.chips.push(rec);
    else if (r.y > innerHeight * 0.55) out.btns.push(rec);
  }
  const seen = new Set();
  out.chips = out.chips.filter(o => { const k = o.t + o.x + o.y; if (seen.has(k)) return false; seen.add(k); return true; });
  out.btns = out.btns.filter(o => { const k = o.t + o.x + o.y; if (seen.has(k)) return false; seen.add(k); return true; }).slice(0, 20);
  const e = document.querySelector('[contenteditable=true], textarea');
  if (e) { const r = e.getBoundingClientRect();
    out.editor = {x: Math.round(r.x), y: Math.round(r.y), w: Math.round(r.width), h: Math.round(r.height), tag: e.tagName}; }
  return out;
})()"""

async def main():
    async with CDP() as c:
        await c.nav("https://www.dola.com/chat/")
        await asyncio.sleep(8)
        for i in range(3):
            d = await c.js(DUMP)
            if (d.get("url") or "").find("dola.com") >= 0 and d.get("editor"):
                break
            await asyncio.sleep(5)
        print("URL:", d.get("url"))
        print("EDITOR:", d.get("editor"))
        print("--- chips ---")
        for o in d.get("chips", [])[:26]:
            print(f"  {o['t'][:20]:22s} x={o['x']:4d} y={o['y']:4d} {o['w']}x{o['h']} {o['tag']}")
        print("--- 底部按钮 ---")
        for o in d.get("btns", [])[:16]:
            print(f"  {o['t'][:20]:22s} x={o['x']:4d} y={o['y']:4d} {o['w']}x{o['h']} {o['tag']}")
        await c.shot(os.path.join(BASE, "_shots", "dola_ui.png"))

asyncio.run(main())
