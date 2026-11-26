# -*- coding: utf-8 -*-
import asyncio, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _cdp import CDP

JS = r"""
(() => {
  const out=[];
  document.querySelectorAll('button').forEach((e,i)=>{
    const t=(e.innerText||'').trim();
    if (t!=='1:1') return;
    const b=e.getBoundingClientRect();
    const cs=getComputedStyle(e);
    out.push({i, x:Math.round(b.x), y:Math.round(b.y), w:Math.round(b.width), h:Math.round(b.height),
              vis:e.checkVisibility?e.checkVisibility({checkOpacity:true,checkVisibilityCSS:true}):true,
              op:cs.opacity, disp:cs.display, off:e.offsetParent!==null,
              cls:(e.className||'').toString().slice(0,36)});
  });
  return out;
})()
"""

async def main():
    async with CDP() as c:
        for o in await c.js(JS) or []:
            print(o)

asyncio.run(main())
