# -*- coding: utf-8 -*-
"""在豆包标签页里跑 _gen_img.py（图生图）。

_gen_img.py 用 _cdp.page_ws() 取第一个 page，浏览器里同时有 Dola 标签时会选错，
所以这里先把 page_ws 钉到 doubao.com 那一个标签，再 import 运行。

用法：
    py -3 _run_img_doubao.py --prompt prompts/mecha_v2_head_ac6.txt \
        --ref "E:/.../机甲原型/mecha_v1_04.jpg" --out "E:/.../机甲原型/mecha_v2_01.png" --ratio 3:4
"""
import asyncio
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp  # noqa: E402

tabs = [t for t in _cdp.http_json("/json/list")
        if t.get("type") == "page" and "doubao.com" in t.get("url", "")]
if not tabs:
    raise SystemExit("没有豆包标签页")
tab = tabs[0]
_cdp.page_ws = lambda: (tab["webSocketDebuggerUrl"], tab.get("url", ""), tab.get("title", ""))
print("[tab] %s | %s" % (tab.get("title", "")[:30], tab.get("url", "")[:60]), flush=True)

import _gen_img  # noqa: E402

sys.exit(asyncio.run(_gen_img.main()))
