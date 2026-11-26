# -*- coding: utf-8 -*-
import asyncio, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _cdp import CDP

async def main():
    async with CDP() as c:
        print("inner:", await c.js("[innerWidth, innerHeight]"))
        await c.send("Emulation.setDeviceMetricsOverride", width=1282, height=722,
                     deviceScaleFactor=1, mobile=False)
        await asyncio.sleep(1.5)
        print("after:", await c.js("[innerWidth, innerHeight]"))
        p = os.path.join("_shots", "_state_1282.png")
        await c.shot(p)
        print("SHOT:", os.path.abspath(p))

asyncio.run(main())
