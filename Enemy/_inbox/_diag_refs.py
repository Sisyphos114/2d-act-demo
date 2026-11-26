# -*- coding: utf-8 -*-
"""确认 composer 里还挂着几张参考图（缩略图 img）。"""
import asyncio, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _cdp import CDP

JS = r"""(() => {
  const imgs = [...document.querySelectorAll('img')]
    .map(e => { const r = e.getBoundingClientRect();
      return {src: (e.src || '').slice(0, 60), w: Math.round(r.width), h: Math.round(r.height),
              y: Math.round(r.y), x: Math.round(r.x)}; })
    .filter(o => o.w > 20 && o.h > 20 && o.y > innerHeight * 0.4);
  const cele = document.querySelectorAll('[contenteditable=true]').length;
  return {imgs, cele};
})()"""

async def main():
    async with CDP() as c:
        d = await c.js(JS)
        print("contenteditable:", d["cele"])
        print("imgs:", len(d["imgs"]))
        for i in d["imgs"]:
            print("  ", i)

asyncio.run(main())
