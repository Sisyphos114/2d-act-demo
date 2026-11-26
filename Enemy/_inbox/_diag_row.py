# -*- coding: utf-8 -*-
"""诊断：把 composer 那一行附近所有可点元素（含位置、尺寸、文本）打出来"""
import asyncio
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp
import _gen_ai as G

JS = r"""(() => {
    const out = [];
    const anchors = [];
    for (const el of document.querySelectorAll('div,span,button')) {
        const t = (el.innerText || '').trim();
        if (t.length > 40) continue;
        if (/Seedance/.test(t) || /^自动\s*·\s*\d+\s*s$/.test(t) || /^\d+\s*s$/.test(t) || t === '1:1') {
            const r = el.getBoundingClientRect();
            if (r.height > 8 && r.width > 8) anchors.push([Math.round(r.x), Math.round(r.y), Math.round(r.width), Math.round(r.height), t.slice(0, 20)]);
        }
    }
    const ys = anchors.map(a => a[1] + a[3] / 2);
    const rowY = ys.length ? ys.sort((a,b)=>a-b)[Math.floor(ys.length/2)] : null;
    for (const el of document.querySelectorAll('button,[role=button],svg,div')) {
        const r = el.getBoundingClientRect();
        if (r.width < 14 || r.width > 70 || r.height < 14 || r.height > 70) continue;
        if (rowY !== null && Math.abs(r.y + r.height / 2 - rowY) > 30) continue;
        const t = (el.innerText || '').trim();
        if (t.length > 20) continue;
        out.push({x: Math.round(r.x), y: Math.round(r.y), w: Math.round(r.width), h: Math.round(r.height),
                  tag: el.tagName, txt: t, cls: String(el.className).slice(0, 60)});
    }
    return {rowY, anchors, cands: out, vw: innerWidth, vh: innerHeight};
})()"""


async def main():
    async with _cdp.CDP() as c:
        d = await c.js(JS)
        print("viewport", d["vw"], d["vh"], "rowY", d["rowY"])
        print("--- anchors ---")
        for a in d["anchors"]:
            print("  ", a)
        print("--- candidates (按 x 排序) ---")
        for a in sorted(d["cands"], key=lambda z: z["x"]):
            print("  ", a)


asyncio.run(main())
