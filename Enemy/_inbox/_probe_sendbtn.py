# -*- coding: utf-8 -*-
import asyncio, os, sys, json
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _cdp import CDP

JS = r"""
(() => {
  const bs = [...document.querySelectorAll('button')].filter(b=>b.offsetParent);
  return bs.map(b=>{const r=b.getBoundingClientRect();
    return {y:Math.round(r.y),x:Math.round(r.x),w:Math.round(r.width),h:Math.round(r.height),
            dis:b.disabled, al:b.getAttribute('aria-label')||'', t:(b.innerText||'').trim().slice(0,12),
            cls:(b.className||'').toString().slice(0,40)};})
   .filter(o=>o.y>420).sort((a,b)=>b.y-a.y);
})()
"""
async def main():
    async with CDP() as c:
        print("vp:", await c.js("[innerWidth, innerHeight]"))
        print("editor:", await c.js("(document.querySelector('.ProseMirror')||{innerText:''}).innerText.length"))
        for o in await c.js(JS) or []:
            print(o)
asyncio.run(main())
