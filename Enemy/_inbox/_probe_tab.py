# -*- coding: utf-8 -*-
"""读指定站点标签页的可见文本，确认登录/页面状态。

用法：py -3 _probe_tab.py doubao
"""
import asyncio
import json
import sys

import websockets

sys.path.insert(0, ".")
from _cdp import http_json  # noqa: E402

KEY = sys.argv[1] if len(sys.argv) > 1 else "doubao"


async def main():
    tabs = [t for t in http_json("/json/list")
            if t.get("type") == "page" and KEY in t.get("url", "")]
    if not tabs:
        print("NO_TAB for", KEY)
        return
    t = tabs[0]
    print("URL:", t["url"])
    print("TITLE:", t["title"])
    ws = await websockets.connect(t["webSocketDebuggerUrl"], max_size=None, ping_interval=None)
    n = [0]

    async def send(method, **params):
        n[0] += 1
        await ws.send(json.dumps({"id": n[0], "method": method, "params": params}))
        while True:
            m = json.loads(await ws.recv())
            if m.get("id") == n[0]:
                return m

    for expr in ["document.visibilityState",
                 "document.body.innerText.slice(0,600)",
                 "(document.querySelector('textarea, [contenteditable=true]')?'EDITOR_YES':'EDITOR_NO')"]:
        r = await send("Runtime.evaluate", expression=expr, returnByValue=True)
        v = r.get("result", {}).get("result", {}).get("value")
        print("---", expr.split("[")[0][:40], "=>", repr(v)[:700])
    await ws.close()


asyncio.run(main())
