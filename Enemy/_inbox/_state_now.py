# -*- coding: utf-8 -*-
"""只探状态不改动：是否在 AI 创作页、是否视频模式、参数 chip、输入框字数、参考图缩略图"""
import asyncio
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp
import _gen_ai as G

SHOTS = G.SHOTS


async def main():
    async with _cdp.CDP() as c:
        print("url   =", await c.js("location.href"))
        print("title =", await c.js("document.title"))
        print("视频tab active =", await c.js(G.E_VIDEO_ACTIVE))
        print("chip  =", repr(await c.js(G.JS_CHIP)))
        print("slider=", await c.js("(document.querySelector('[role=slider]')||{}).getAttribute ? document.querySelector('[role=slider]').getAttribute('aria-valuenow') : null"))
        print("composer_len =", await G.visible_composer_len(c))
        print("blob 缩略图 =", await c.js("document.querySelectorAll('[contenteditable=true] img[src^=\"blob:\"]').length"))
        print("composer imgs =", await c.js("document.querySelectorAll('img').length"))
        print("msg nodes =", await c.js("document.querySelectorAll('[data-message-id]').length"))
        print("model chip =", await c.js("""(() => {
            const e = [...document.querySelectorAll('*')].find(x => x.offsetParent && /Seedance|Dreamina|模型/.test((x.textContent||'').trim()) && x.textContent.trim().length < 30 && x.childElementCount <= 2);
            return e ? e.textContent.trim() : '';
        })()"""))
        vp = await c.js("({w: innerWidth, h: innerHeight})")
        print("viewport =", vp)
        p = await c.shot(os.path.join(SHOTS, "state_now.png"))
        print("shot =", p)


asyncio.run(main())
