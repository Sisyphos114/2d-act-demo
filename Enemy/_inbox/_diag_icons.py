# -*- coding: utf-8 -*-
"""dump composer 容器内全部元素（含无文字图标），找设置/滑杆类入口"""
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

        dump = await js("""[...document.querySelectorAll('div,button,span,svg')]
.filter(e => e.offsetParent)
.map(e => { const r = e.getBoundingClientRect(); return {t: (e.textContent||'').trim().slice(0,16),
          tag: e.tagName, x: r.x|0, y: r.y|0, w: r.width|0, h: r.height|0,
          c: String(e.className).slice(0,60), aria: e.getAttribute && e.getAttribute('aria-label')}; })
.filter(e => e.w > 0 && e.h > 0 && e.y > 150 && e.y < 380 && e.x > 560 && e.x < 1360
          && (e.tag === 'BUTTON' || e.tag === 'SVG' || e.aria || (e.h < 45 && e.w < 120)))
.sort((a,b) => a.y - b.y || a.x - b.x).slice(0, 60)""")
        for d in dump:
            print(f"  y={d['y']:>4} x={d['x']:>4} {d['w']:>3}x{d['h']:<3} <{d['tag']}> t={d['t']!r} aria={d['aria']!r} cls={d['c']}")


asyncio.run(main())
