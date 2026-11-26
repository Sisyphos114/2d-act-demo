# -*- coding: utf-8 -*-
"""点击 composer 左侧「+」(x≈591,y≈345) → dump 弹出菜单"""
import asyncio
import json
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp
import websockets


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
        xy = await js("(() => { const e=[...document.querySelectorAll('button')].find(b=>b.offsetParent && !b.textContent.trim() && (()=>{const r=b.getBoundingClientRect(); return r.y>300&&r.y<360&&r.x>560&&r.x<620;})()); if(!e) return null; const r=e.getBoundingClientRect(); return [r.x+r.width/2|0, r.y+r.height/2|0]; })()")
        print("+ 按钮:", xy)
        if not xy:
            return
        await ws.send(json.dumps({"id": 901, "method": "Input.dispatchMouseEvent",
                                  "params": {"type": "mousePressed", "x": xy[0], "y": xy[1],
                                             "button": "left", "clickCount": 1}}))
        await ws.send(json.dumps({"id": 902, "method": "Input.dispatchMouseEvent",
                                  "params": {"type": "mouseReleased", "x": xy[0], "y": xy[1],
                                             "button": "left", "clickCount": 1}}))
        await asyncio.sleep(2)
        body = await js("document.body.innerText")
        for kw in ["时长", "秒", "比例", "分辨率", "模型", "Seedance", "1:1", "16:9", "上传", "参考图", "图片"]:
            print(f"  关键词 {kw!r}: {'有' if kw in body else '无'}")
        dump = await js("""[...document.querySelectorAll('div')]
.filter(e => e.offsetParent && e.textContent.trim() && e.textContent.trim().length < 30 && e.children.length <= 2)
.map(e => { const r = e.getBoundingClientRect(); const z = getComputedStyle(e).zIndex;
  return {t: e.textContent.trim().slice(0,24), x: r.x|0, y: r.y|0, w: r.width|0, h: r.height|0, z: z}; })
.filter(e => e.w > 0 && e.h > 0 && e.h < 60 && e.z !== 'auto' && parseInt(e.z||0) >= 1)
.sort((a,b) => a.y - b.y || a.x - b.x).slice(0, 40)""")
        for d in dump:
            print(f"  y={d['y']:>4} x={d['x']:>4} {d['w']:>4}x{d['h']:<4} z={d['z']} {d['t']!r}")
        import base64
        await ws.send(json.dumps({"id": 950, "method": "Page.captureScreenshot", "params": {"format": "png"}}))
        while True:
            m = json.loads(await asyncio.wait_for(ws.recv(), timeout=30))
            if m.get("id") == 950:
                open(os.path.join("_shots", "diag_plus_menu.png"), "wb").write(base64.b64decode(m["result"]["data"]))
                print("截图: _shots/diag_plus_menu.png")
                break


asyncio.run(main())
