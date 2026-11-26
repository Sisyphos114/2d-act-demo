# -*- coding: utf-8 -*-
import asyncio, os, sys, json
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _cdp import CDP

async def main():
    async with CDP() as c:
        print("URL:", await c.js("location.href"))
        txt = await c.js("document.body.innerText.slice(0,1200)")
        print("TEXT:/n", txt)
        p = os.path.join("_shots", "_state_now.png")
        os.makedirs("_shots", exist_ok=True)
        await c.shot(p)
        print("SHOT:", os.path.abspath(p))

asyncio.run(main())
