# -*- coding: utf-8 -*-
import asyncio, os, sys, json
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _cdp import CDP

async def main():
    async with CDP() as c:
        print("state text:", (await c.js("document.body.innerText")).split("\n")[-6:])
        # 点开比例 chip
        chip = ("[...document.querySelectorAll('button')]"
                ".filter(e=>e.offsetParent && /^\\d+:\\d+ · \\d+s$/.test((e.innerText||'').trim()))[0] || null")
        xy = await c.center_of(chip)
        print("chip xy:", xy)
        if xy:
            await c.click_at(*xy); await asyncio.sleep(1.5)
        await c.shot("_shots/_ratio_popup.png")
        dump = await c.js(r"""
        (() => {
          const bs=[...document.querySelectorAll('button,[role=button],div,span')].filter(e=>e.offsetParent);
          const out=[];
          for (const b of bs) {
            const t=(b.innerText||'').trim();
            if (!t || t.length>14) continue;
            if (!/^(\d+:\d+|自动|比例|时长|\d+s)/.test(t)) continue;
            const r=b.getBoundingClientRect();
            if (r.width<8||r.height<8) continue;
            out.push({t, x:Math.round(r.x+r.width/2), y:Math.round(r.y+r.height/2), w:Math.round(r.width)});
          }
          return out;
        })()
        """)
        for o in dump or []: print(o)
asyncio.run(main())
