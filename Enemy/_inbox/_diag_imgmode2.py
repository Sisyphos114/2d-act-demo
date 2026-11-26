# -*- coding: utf-8 -*-
"""点「图像生成」chip 后到底变成什么样：dump 输入框附近整棵可见元素树。"""
import asyncio
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp

CHIP_JS = r"""(() => {
    for (const el of document.querySelectorAll('button,[role=button],div,span')) {
        if ((el.innerText || '').trim() !== '图像生成') continue;
        const r = el.getBoundingClientRect();
        if (r.width > 30 && r.height > 20 && r.y > innerHeight * 0.6)
            return [Math.round(r.x + r.width / 2), Math.round(r.y + r.height / 2)];
    }
    return null;
})()"""

NEAR = r"""(() => {
    const out = [];
    const H = innerHeight, W = innerWidth;
    for (const el of document.querySelectorAll('*')) {
        const r = el.getBoundingClientRect();
        if (r.width < 14 || r.height < 12) continue;
        if (r.y < H * 0.72 || r.y > H) continue;
        const t = (el.innerText || '').trim().replace(/\s+/g, ' ');
        if (t.length > 30 || el.children.length > 3) continue;
        out.push({t: t, x: Math.round(r.x), y: Math.round(r.y), w: Math.round(r.width), h: Math.round(r.height),
                  tag: el.tagName, aria: el.getAttribute('aria-label') || '', z: getComputedStyle(el).zIndex});
    }
    out.sort((a, b) => a.y - b.y || a.x - b.x);
    return {vp: [W, H], items: out};
})()"""


async def main():
    async with _cdp.CDP() as c:
        await c.nav("https://www.doubao.com/chat/")
        await asyncio.sleep(9)
        for _ in range(10):
            if await c.js("!!document.querySelector('[contenteditable=true]')"):
                break
            await asyncio.sleep(2)
        xy = await c.js(CHIP_JS)
        print("图像生成 chip =", xy)
        await c.click_at(xy[0], xy[1])
        await asyncio.sleep(5)
        await c.shot("_shots/diag_imgmode2.png")
        d = await c.js(NEAR)
        print("视口:", d["vp"])
        for e in d["items"]:
            print("  y=%4d x=%4d %3dx%-3d %-6s aria=%-14r %r" % (e["y"], e["x"], e["w"], e["h"], e["tag"], e["aria"], e["t"]))
        print("Seedream in body:", await c.js("/Seedream/.test(document.body.innerText)"))


asyncio.run(main())
