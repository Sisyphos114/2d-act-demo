# -*- coding: utf-8 -*-
"""点「+」按钮 → dump 弹出菜单内容（找时长/比例/分辨率参数入口）"""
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
        xy = await js("(() => { const es=[...document.querySelectorAll('button')].filter(e=>e.offsetParent && e.textContent.trim()==='+'); if(!es.length) return null; const r=es[0].getBoundingClientRect(); return [r.x+r.width/2|0, r.y+r.height/2|0]; })()")
        print("加号按钮:", xy)
        if xy:
            await ws.send(json.dumps({"id": 901, "method": "Input.dispatchMouseEvent",
                                      "params": {"type": "mousePressed", "x": xy[0], "y": xy[1],
                                                 "button": "left", "clickCount": 1}}))
            await ws.send(json.dumps({"id": 902, "method": "Input.dispatchMouseEvent",
                                      "params": {"type": "mouseReleased", "x": xy[0], "y": xy[1],
                                                 "button": "left", "clickCount": 1}}))
            await asyncio.sleep(2)
        body = await js("document.body.innerText")
        # 找与参数相关的关键词
        for kw in ["时长", "秒", "比例", "分辨率", "清晰", "模型", "运镜", "横屏", "竖屏", "1:1", "16:9"]:
            idx = body.find(kw)
            print(f"  关键词 {kw!r}: {'有' if idx >= 0 else '无'}")
        # dump 弹层（portal 常挂 body 尾部）
        dump = await js("""[...document.querySelectorAll('div')]
.filter(e => e.offsetParent && e.textContent.trim() && e.textContent.trim().length < 30 && e.children.length <= 3)
.map(e => { const r = e.getBoundingClientRect(); return {t: e.textContent.trim().slice(0,26),
          x: r.x|0, y: r.y|0, w: r.width|0, h: r.height|0, z: getComputedStyle(e).zIndex}; })
.filter(e => e.w > 0 && e.z !== 'auto' && e.z !== '0' && e.h > 20)
.sort((a,b) => a.y - b.y).slice(0, 40)""")
        for d in dump:
            print(f"  y={d['y']:>4} x={d['x']:>4} {d['w']:>4}x{d['h']:<4} z={d['z']} {d['t']!r}")


asyncio.run(main())
