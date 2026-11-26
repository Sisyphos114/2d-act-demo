# -*- coding: utf-8 -*-
"""只测「写入 prompt → 回读比对」，不发送，不消耗额度"""
import asyncio
import json
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _gen  # 复用里面的 ensure_typed
import _cdp

TXT = "".join(open(r"E:/Unity/Project/2D ACT Demo/Enemy/_inbox/prompts/goblin_walk.txt",
                   encoding="utf-8").read().split())


async def main():
    async with _cdp.CDP() as c:
        await c.send("Page.bringToFront")
        before = await _gen.get_input_text(c)
        print("回读前长度:", len(before or ""))
        ok = await _gen.ensure_typed(c, TXT, "prompt")
        after = await _gen.get_input_text(c)
        print("结果:", ok)
        print("回读长度:", len(after or ""), "期望:", len(TXT))
        print("前 30 字一致:", "".join((after or "").split())[:30] == TXT[:30])
        # 清理，别留垃圾
        await c.clear_input("[contenteditable=true]")
        await asyncio.sleep(0.5)
        print("清理后长度:", len(await _gen.get_input_text(c) or ""))


asyncio.run(main())
