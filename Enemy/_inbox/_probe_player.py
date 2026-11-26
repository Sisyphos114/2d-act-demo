# -*- coding: utf-8 -*-
"""探测豆包成品播放器里有没有「下载」入口（把片子交给豆包自家服务端转存，
绕开本机连不通的 v11-vdl 边缘节点）。只读探测，不点任何付费/升级按钮。"""
import asyncio
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp

COVER_JS = """(() => {
    const ms = [...document.querySelectorAll('[data-message-id]')];
    for (let k = ms.length - 1; k >= 0; k--) {
        const ims = [...ms[k].querySelectorAll('img')]
            .map(i => ({i, r: i.getBoundingClientRect()}))
            .filter(o => o.r.width > 120 && o.r.height > 120)
            .sort((a, b) => b.r.width - a.r.width);
        if (!ims.length) continue;
        ims[0].i.scrollIntoView({block: 'center'});
        const b = ims[0].i.getBoundingClientRect();
        if (b.width < 60) continue;
        return [Math.round(b.x + b.width/2), Math.round(b.y + b.height/2), Math.round(b.width)];
    }
    return null;
})()"""

DUMP_JS = """(() => {
    const out = [];
    for (const el of document.querySelectorAll('button,[role=button],a,[class*=download],[class*=Download]')) {
        const r = el.getBoundingClientRect();
        if (r.width < 8 || r.height < 8) continue;
        const t = (el.innerText || '').trim().slice(0, 24);
        const al = el.getAttribute('aria-label') || '';
        const ti = el.getAttribute('title') || '';
        const cls = String(el.className || '').slice(0, 70);
        if (!t && !al && !ti && !/download/i.test(cls)) continue;
        out.push({t, al, ti, cls, x: Math.round(r.x + r.width/2), y: Math.round(r.y + r.height/2)});
    }
    return out;
})()"""


async def main():
    chat = sys.argv[1]
    async with _cdp.CDP() as c:
        await c.nav(chat)
        await asyncio.sleep(6)
        for _ in range(12):
            if await c.js("!!document.querySelector('[data-message-id]')"):
                break
            await asyncio.sleep(2)
        await asyncio.sleep(2)
        xy = await c.js(COVER_JS)
        print("cover:", xy, flush=True)
        if not xy:
            return
        await c.click_at(xy[0], xy[1])
        await asyncio.sleep(5)
        items = await c.js(DUMP_JS) or []
        print(f"按钮 {len(items)} 个：", flush=True)
        for it in items:
            print("  ", it, flush=True)
        await c.shot(os.path.join(os.path.dirname(os.path.abspath(__file__)), "_captures", "_player_dump.png"))


asyncio.run(main())
