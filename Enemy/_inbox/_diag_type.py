# -*- coding: utf-8 -*-
"""往输入框打测试文字 → 探测参数 chip 是否出现；结束后清空输入框"""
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

        await ws.send(json.dumps({"id": 900, "method": "Page.bringToFront", "params": {}}))
        # 聚焦输入框
        xy = await js("(() => { const e=[...document.querySelectorAll('[contenteditable=true]')].filter(e=>{const r=e.getBoundingClientRect();return r.width>100&&r.height>10;})[0]; if(!e) return null; const r=e.getBoundingClientRect(); return [r.x+40, r.y+r.height/2]; })()")
        print("输入框左端:", xy)
        await ws.send(json.dumps({"id": 901, "method": "Input.dispatchMouseEvent",
                                  "params": {"type": "mousePressed", "x": xy[0], "y": xy[1],
                                             "button": "left", "clickCount": 1}}))
        await ws.send(json.dumps({"id": 902, "method": "Input.dispatchMouseEvent",
                                  "params": {"type": "mouseReleased", "x": xy[0], "y": xy[1],
                                             "button": "left", "clickCount": 1}}))
        await asyncio.sleep(0.8)
        await ws.send(json.dumps({"id": 903, "method": "Input.insertText",
                                  "params": {"text": "测试参数面板"}}))
        await asyncio.sleep(2)
        print("打字后 chip:", await js(CHIP))
        print("打字后 slider:", await js("!!document.querySelector('[role=slider]')"))
        # 看 composer 下方一整行有什么
        dump = await js("""[...document.querySelectorAll('div,button,span')]
.filter(e => e.offsetParent && e.textContent.trim() && e.textContent.trim().length < 20 && e.children.length <= 2)
.map(e => { const r = e.getBoundingClientRect(); return {t: e.textContent.trim().slice(0,18), tag: e.tagName,
          x: r.x|0, y: r.y|0, w: r.width|0, h: r.height|0, c: String(e.className).slice(0,40)}; })
.filter(e => e.w > 0 && e.h > 0 && e.h < 50 && e.y > 200 && e.y < 300 && e.x > 280)
.sort((a,b) => a.y - b.y || a.x - b.x).slice(0, 30)""")
        for d in dump:
            print(f"  y={d['y']:>4} x={d['x']:>4} {d['w']:>3}x{d['h']:<3} <{d['tag']}> {d['t']!r} cls={d['c']}")
        # 清空输入框（全选+删除）
        for t2 in ("keyDown", "keyUp"):
            await ws.send(json.dumps({"id": 910, "method": "Input.dispatchKeyEvent",
                                      "params": {"type": t2, "key": "a", "code": "KeyA",
                                                 "windowsVirtualKeyCode": 65, "nativeVirtualKeyCode": 65,
                                                 "modifiers": 2}}))
        for t2 in ("keyDown", "keyUp"):
            await ws.send(json.dumps({"id": 911, "method": "Input.dispatchKeyEvent",
                                      "params": {"type": t2, "key": "Backspace", "code": "Backspace",
                                                 "windowsVirtualKeyCode": 8, "nativeVirtualKeyCode": 8}}))
        await asyncio.sleep(0.5)
        print("清空后输入框:", await js("[...document.querySelectorAll('[contenteditable=true]')].filter(e=>{const r=e.getBoundingClientRect();return r.width>100;})[0] ? [...document.querySelectorAll('[contenteditable=true]')].filter(e=>{const r=e.getBoundingClientRect();return r.width>100;})[0].textContent : ''"))


asyncio.run(main())
