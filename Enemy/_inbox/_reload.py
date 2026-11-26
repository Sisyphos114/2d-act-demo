# -*- coding: utf-8 -*-
"""重载豆包页面并确认状态健康（用于 Target crashed 之后）。"""
import asyncio, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _cdp import CDP

async def main():
    async with CDP() as c:
        try:
            await c.send("Page.reload", ignoreCache=True)
            print("reload ok")
        except Exception as e:
            print("reload err:", e)
    await asyncio.sleep(9)
    async with CDP() as c:
        vis = await c.js("document.visibilityState")
        txt = await c.js("document.body.innerText.slice(0,200)")
        print("visibility:", vis)
        print("text head:", (txt or "").replace("\n", " ")[:160])
        OUT = r"E:/Unity/Project/2D ACT Demo/Enemy/_inbox/_captures/after_reload.png"
        os.makedirs(os.path.dirname(OUT), exist_ok=True)
        await c.shot(OUT)
        print("shot ->", OUT)

asyncio.run(main())
