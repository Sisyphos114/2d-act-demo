# -*- coding: utf-8 -*-
"""强刷 AI 创作页 → 长等待 → 探测参数 chip 是否回来"""
import asyncio
import json
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp
import websockets

CHIP = "(() => { const e=[...document.querySelectorAll('div')].find(e=>String(e.className).includes('overflow-visible-item') && /(自动|\\d+s)/.test(e.textContent) && e.textContent.trim().length<20); return e? e.textContent.trim():'NONE'; })()"


async def main():
    tabs = [t for t in _cdp.http_json("/json/list") if t.get("type") == "page"]
    t = tabs[0]
    async with websockets.connect(t["webSocketDebuggerUrl"], max_size=None, ping_interval=None) as ws:
        i = [0]

        async def js(expr):
            i[0] += 1
            await ws.send(json.dumps({"id": i[0], "method": "Runtime.evaluate",
                                      "params": {"expression": expr, "returnByValue": True}}))
            while True:
                m = json.loads(await asyncio.wait_for(ws.recv(), timeout=30))
                if m.get("id") == i[0]:
                    return m.get("result", {}).get("result", {}).get("value")

        await ws.send(json.dumps({"id": 900, "method": "Page.reload", "params": {"ignoreCache": True}}))
        print("已强刷，等 40s……")
        await asyncio.sleep(40)
        ED = "(() => { const e=[...document.querySelectorAll('[contenteditable=true]')].filter(e=>{const r=e.getBoundingClientRect();return r.width>100&&r.height>10;})[0]; return !!e; })()"
        for round_ in range(5):
            state = await js("document.readyState")
            chip = await js(CHIP)
            ed = await js(ED)
            body = await js("document.body.innerText") or ""
            print(f"[round {round_}] readyState={state} chip={chip} 输入框可见={ed} 加载失败={'加载失败' in body}")
            if chip != "NONE":
                break
            await asyncio.sleep(10)


asyncio.run(main())
