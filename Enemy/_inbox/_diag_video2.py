# -*- coding: utf-8 -*-
"""精确诊断：视口尺寸 + 所有「视频生成」节点的矩形 + 点击后 chip 变化。"""
import asyncio, json, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _cdp import CDP

RECTS = r"""(() => {
  const vp = [innerWidth, innerHeight, devicePixelRatio];
  const arr = [];
  for (const e of document.querySelectorAll('*')) {
    if ((e.textContent || '').trim() !== '视频生成') continue;
    if (e.children.length > 2) continue;
    const r = e.getBoundingClientRect();
    arr.push([e.tagName, e.className.toString().slice(0, 40),
              Math.round(r.x), Math.round(r.y), Math.round(r.width), Math.round(r.height)]);
  }
  return {vp, arr};
})()"""

CHIPS = r"""(() => {
  const out = [];
  for (const e of document.querySelectorAll('button,[role=button],div,span')) {
    const t = (e.textContent || '').trim();
    if (!t || t.length > 30) continue;
    if (!/自动|秒|Seedance|Mini|Fast|^\d+:\d+$|倍/.test(t)) continue;
    const r = e.getBoundingClientRect();
    if (r.width < 20 || r.height < 12) continue;
    out.push([t, Math.round(r.x), Math.round(r.y), Math.round(r.width)]);
  }
  return out.slice(0, 20);
})()"""

async def main():
    async with CDP() as c:
        d = await c.js(RECTS)
        print("viewport:", d["vp"])
        for a in d["arr"]:
            print("  rect:", a)
        print("chips before:", await c.js(CHIPS))
        # 用真实指针事件点最小的那个可见节点
        r = await c.js(r"""(() => {
          const cands = [...document.querySelectorAll('*')].filter(e => {
            if ((e.textContent || '').trim() !== '视频生成') return false;
            if (e.children.length > 2) return false;
            const r = e.getBoundingClientRect();
            return r.width > 20 && r.height > 12;
          }).sort((a,b) => a.getBoundingClientRect().width - b.getBoundingClientRect().width);
          if (!cands.length) return null;
          const el = cands[0], r = el.getBoundingClientRect();
          return [Math.round(r.x + r.width/2), Math.round(r.y + r.height/2), Math.round(r.width), Math.round(r.height)];
        })()""")
        print("target:", r)
        if r:
            x, y = r[0], r[1]
            for t in ("mouseMoved", "mousePressed", "mouseReleased"):
                await c.send("Input.dispatchMouseEvent", type=t, x=x, y=y,
                             button="left", clickCount=1)
            print("dispatched mouse at", x, y)
        await asyncio.sleep(3.5)
        print("chips after:", await c.js(CHIPS))
        OUT = r"E:/Unity/Project/2D ACT Demo/Enemy/_inbox/_captures/video_mode2.png"
        await c.shot(OUT)
        print("shot ->", OUT)

asyncio.run(main())
