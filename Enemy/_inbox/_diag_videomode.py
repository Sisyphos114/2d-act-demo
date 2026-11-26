# -*- coding: utf-8 -*-
"""点「视频」toggle 进入视频模式，然后探测参数 chip / slider / Seedance 标识"""
import asyncio
import json
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp
import websockets

BTN = "[...document.querySelectorAll('button')].find(e => e.offsetParent && e.textContent.trim() === '视频' && !String(e.className).includes('send'))"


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

        xy = await js(f"(() => {{ const e={BTN}; if(!e) return null; const r=e.getBoundingClientRect(); return [r.x+r.width/2|0, r.y+r.height/2|0]; }})()")
        print("视频按钮坐标:", xy)
        if not xy:
            return
        await ws.send(json.dumps({"id": 999, "method": "Page.bringToFront", "params": {}}))
        await asyncio.sleep(0.5)
        await ws.send(json.dumps({"id": 998, "method": "Input.dispatchMouseEvent",
                                  "params": {"type": "mousePressed", "x": xy[0], "y": xy[1],
                                             "button": "left", "clickCount": 1}}))
        await ws.send(json.dumps({"id": 997, "method": "Input.dispatchMouseEvent",
                                  "params": {"type": "mouseReleased", "x": xy[0], "y": xy[1],
                                             "button": "left", "clickCount": 1}}))
        print("已点击 视频 toggle，等 3s")
        await asyncio.sleep(3)

        for _ in range(6):
            chip = await js("(() => { const e=[...document.querySelectorAll('div')].find(e=>String(e.className).includes('overflow-visible-item') && /(自动|\\d+s)/.test(e.textContent) && e.textContent.trim().length<20); return e? e.textContent.trim():'NONE'; })()")
            slider = await js("!!document.querySelector('[role=slider]')")
            seed = await js("[...document.querySelectorAll('div')].some(e=>String(e.className).includes('overflow-visible-item') && /Seedance/.test(e.textContent))")
            if chip != "NONE" or slider or seed:
                break
            await asyncio.sleep(1)
        print("chip:", chip, "| slider:", slider, "| seedance:", seed)
        # 面板可能要点 chip 展开；先看看 chip 附近有没有（点它）
        if chip != "NONE":
            cxy = await js("(() => { const e=[...document.querySelectorAll('div')].find(e=>String(e.className).includes('overflow-visible-item') && /(自动|\\d+s)/.test(e.textContent) && e.textContent.trim().length<20); const r=e.getBoundingClientRect(); return [r.x+r.width/2|0, r.y+r.height/2|0]; })()")
            print("chip 坐标:", cxy)
            await ws.send(json.dumps({"id": 996, "method": "Input.dispatchMouseEvent",
                                      "params": {"type": "mousePressed", "x": cxy[0], "y": cxy[1],
                                                 "button": "left", "clickCount": 1}}))
            await ws.send(json.dumps({"id": 995, "method": "Input.dispatchMouseEvent",
                                      "params": {"type": "mouseReleased", "x": cxy[0], "y": cxy[1],
                                                 "button": "left", "clickCount": 1}}))
            await asyncio.sleep(2)
            print("点 chip 后 slider:", await js("!!document.querySelector('[role=slider]')"))
            print("面板文本:", (await js("document.body.innerText.slice(0,800)")).replace("\n", " | "))


asyncio.run(main())
