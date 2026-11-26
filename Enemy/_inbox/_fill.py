# -*- coding: utf-8 -*-
"""把 prompt 写进当前输入框并回读校验（不发送）"""
import asyncio
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _gen
import _cdp

if len(sys.argv) > 2 and sys.argv[1] == "--text":
    TXT = sys.argv[2]
else:
    p = sys.argv[1] if len(sys.argv) > 1 else "prompts/goblin_walk.txt"
    TXT = open(p, encoding="utf-8").read().strip()


async def main():
    async with _cdp.CDP() as c:
        await c.send("Page.bringToFront")
        ok = await _gen.ensure_typed(c, TXT, "prompt")
        print("写入结果:", ok, "字数:", len("".join(TXT.split())))
        await c.shot(r"E:/Unity/Project/2D ACT Demo/Enemy/_inbox/_shots/ai_fill.png")
        return ok


sys.exit(0 if asyncio.run(main()) else 1)
