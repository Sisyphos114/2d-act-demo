# -*- coding: utf-8 -*-
"""上传参考图之后，底部 chip 到底长什么样。"""
import asyncio, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _cdp import CDP

DUMP = r"""(() => {
  const out = [];
  for (const e of document.querySelectorAll('button,[role=button],div,span')) {
    const t = (e.textContent || '').trim();
    if (!t || t.length > 26) continue;
    const r = e.getBoundingClientRect();
    if (r.width < 18 || r.height < 12) continue;
    if (r.top < 700) continue;              // 只看靠近底部输入区
    out.push([t, Math.round(r.x), Math.round(r.y), Math.round(r.width), Math.round(r.height)]);
  }
  // 去重
  const seen = new Set(), uniq = [];
  for (const a of out) { const k = a[0] + '@' + a[1] + ',' + a[2]; if (!seen.has(k)) { seen.add(k); uniq.push(a); } }
  return {vp: [innerWidth, innerHeight], items: uniq.slice(0, 40),
          thumbs: document.querySelectorAll('[class*="attachment"], [class*="upload"]').length};
})()"""

async def main():
    async with CDP() as c:
        d = await c.js(DUMP)
        print("viewport:", d["vp"], "attach-ish nodes:", d["thumbs"])
        for it in d["items"]:
            print("  ", it)
        OUT = r"E:/Unity/Project/2D ACT Demo/Enemy/_inbox/_captures/chips_after_upload.png"
        await c.shot(OUT)
        print("shot ->", OUT)

asyncio.run(main())
