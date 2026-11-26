# -*- coding: utf-8 -*-
import asyncio, os, sys, json
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _cdp import CDP

async def main():
    async with CDP() as c:
        r = await c.js(r"""
        (() => {
          const out=[];
          document.querySelectorAll('*').forEach(e=>{
            const t=(e.textContent||'').trim();
            if (t!=='1:1' && t!=='21:9' && t!=='4s' && t!=='10s') return;
            if (e.children.length) return;
            const b=e.getBoundingClientRect();
            out.push({t, tag:e.tagName, x:Math.round(b.x), y:Math.round(b.y),
                      w:Math.round(b.width), h:Math.round(b.height),
                      cls:(e.className||'').toString().slice(0,50),
                      par:(e.parentElement.className||'').toString().slice(0,50)});
          });
          return out;
        })()
        """)
        for o in r or []: print(o)
        await c.shot("_shots/_ratio_popup2.png")
asyncio.run(main())
