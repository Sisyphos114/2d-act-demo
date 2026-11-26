# -*- coding: utf-8 -*-
"""看「图像生成」模式下的 composer 底栏结构：chip、+ 按钮、input[type=file]、附件缩略图。"""
import asyncio
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp

MODE_JS = r"""(() => {
    for (const el of document.querySelectorAll('button,[role=button],div,span')) {
        const t = (el.innerText || '').trim();
        if (t === '图像生成') {
            const r = el.getBoundingClientRect();
            if (r.width > 30 && r.height > 20) return [Math.round(r.x + r.width/2), Math.round(r.y + r.height/2)];
        }
    }
    return null;
})()"""

DUMP = r"""(() => {
    const H = innerHeight, W = innerWidth;
    const out = {chips: [], btns: [], files: [], blobs: [], vp: [W, H]};
    for (const el of document.querySelectorAll('button,[role=button],div,span')) {
        const r = el.getBoundingClientRect();
        const t = (el.innerText || '').trim();
        if (r.y < H * 0.72 || r.width < 12 || r.height < 12) continue;
        if (t && t.length < 24 && el.children.length <= 2)
            out.chips.push({t: t, x: Math.round(r.x), y: Math.round(r.y), w: Math.round(r.width), h: Math.round(r.height)});
    }
    out.chips.sort((a, b) => a.y - b.y || a.x - b.x);
    for (const el of document.querySelectorAll('button,[role=button]')) {
        const r = el.getBoundingClientRect();
        if (r.y < H * 0.72) continue;
        out.btns.push({t: (el.innerText || '').trim().slice(0, 12), x: Math.round(r.x), y: Math.round(r.y),
                       w: Math.round(r.width), h: Math.round(r.height),
                       aria: el.getAttribute('aria-label') || ''});
    }
    for (const f of document.querySelectorAll('input[type=file]')) {
        const r = f.getBoundingClientRect();
        out.files.push({acc: f.accept, multi: f.multiple, x: Math.round(r.x), y: Math.round(r.y),
                        w: Math.round(r.width), h: Math.round(r.height)});
    }
    for (const im of document.querySelectorAll('img')) {
        const s = im.currentSrc || im.src || '';
        const r = im.getBoundingClientRect();
        if (s.startsWith('blob:')) out.blobs.push({x: Math.round(r.x), y: Math.round(r.y),
                                                   w: Math.round(r.width), h: Math.round(r.height)});
    }
    return out;
})()"""


async def main():
    async with _cdp.CDP() as c:
        await c.nav("https://www.doubao.com/chat/")
        await asyncio.sleep(8)
        m = await c.js(MODE_JS)
        print("图像生成按钮:", m)
        if m:
            await c.click_at(m[0], m[1])
            await asyncio.sleep(4)
        print("Seedream 在页面上:", await c.js("/Seedream/.test(document.body.innerText)"))
        d = await c.js(DUMP)
        print("视口:", d["vp"])
        print("--- 底栏文本块 ---")
        for e in d["chips"]:
            print("  y=%4d x=%4d %3dx%-3d %r" % (e["y"], e["x"], e["w"], e["h"], e["t"]))
        print("--- 底栏按钮 ---")
        for e in d["btns"]:
            print("  y=%4d x=%4d %3dx%-3d aria=%-16r text=%r" % (e["y"], e["x"], e["w"], e["h"], e["aria"], e["t"]))
        print("--- input[type=file] ---")
        for e in d["files"]:
            print("  ", e)
        print("--- blob 缩略图 ---")
        for e in d["blobs"]:
            print("  ", e)
        await c.shot("_shots/diag_imgmode.png")


asyncio.run(main())
