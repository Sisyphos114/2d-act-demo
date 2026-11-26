# -*- coding: utf-8 -*-
"""关掉豆包弹出的「用于穿戴的物品」参考图面板，并清掉失败的那条消息状态。"""
import asyncio, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _cdp import CDP

CLOSE_JS = r"""(() => {
  const hit = [];
  // 1) 优先找弹窗里的「退出」按钮
  for (const el of document.querySelectorAll('button,[role=button],div,span')) {
    const t = (el.innerText || '').trim();
    if (t === '退出') {
      const r = el.getBoundingClientRect();
      if (r.width > 20 && r.height > 15) {
        el.click();
        hit.push(['exit', Math.round(r.x + r.width/2), Math.round(r.y + r.height/2)]);
      }
    }
  }
  // 2) 兜底：找「用于穿戴的物品」附近 aria-label 含关闭的按钮
  if (!hit.length) {
    for (const el of document.querySelectorAll('[aria-label*="关闭"], [class*="close"]')) {
      const r = el.getBoundingClientRect();
      if (r.width > 10 && r.width < 60 && r.y > 80 && r.y < 400) {
        el.click();
        hit.push(['x', Math.round(r.x + r.width/2), Math.round(r.y + r.height/2)]);
      }
    }
  }
  return hit;
})()"""

async def main():
    async with CDP() as c:
        r = await c.js(CLOSE_JS)
        print("clicked:", r)
        await asyncio.sleep(1.2)
        txt = await c.js("document.body.innerText")
        print("still has panel:", "用于穿戴的物品" in (txt or ""))
        OUT = r"E:/Unity/Project/2D ACT Demo/Enemy/_inbox/_captures/after_close.png"
        os.makedirs(os.path.dirname(OUT), exist_ok=True)
        await c.shot(OUT)
        print("shot ->", OUT)

asyncio.run(main())
