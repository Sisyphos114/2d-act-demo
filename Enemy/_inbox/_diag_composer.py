# -*- coding: utf-8 -*-
"""诊断豆包 AI 创作页 composer 区域：枚举可点元素 + 找参数 chip/面板入口（只读零副作用）"""
import asyncio
import json
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp
import websockets

DUMP = """[...document.querySelectorAll('button,div[role=button],span,div')]
.filter(e => e.offsetParent && e.textContent.trim() && e.textContent.trim().length < 14
          && e.children.length <= 2)
.map(e => { const r = e.getBoundingClientRect();
  return {t: e.textContent.trim().slice(0,14), tag: e.tagName,
          c: String(e.className).slice(0,50),
          x: r.x|0, y: r.y|0, w: r.width|0, h: r.height|0}; })
.filter(e => e.w > 0 && e.h > 0 && e.h < 60 && e.y > 100 && e.y < 420 && e.x > 280)
.sort((a,b) => a.y - b.y || a.x - b.x)
.slice(0, 60)"""


async def main():
    tabs = [t for t in _cdp.http_json("/json/list") if t.get("type") == "page"]
    if not tabs:
        print("NO_CHROME")
        return
    t = tabs[0]
    print("tab:", t.get("title"), "|", t.get("url"))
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

        rows = await js(DUMP)
        for r in rows:
            print(f"  y={r['y']:>4} x={r['x']:>4} {r['w']:>3}x{r['h']:<3} <{r['tag']}> {r['t']!r}  cls={r['c']}")
        print("chip(overflow-visible-item + 秒数):", await js(
            "(() => { const e=[...document.querySelectorAll('div')].find(e=>String(e.className).includes('overflow-visible-item') && /(自动|\\\\d+s)/.test(e.textContent)); return e? e.textContent.trim():'NONE'; })()"))
        print("slider:", await js("!!document.querySelector('[role=slider]')"))


asyncio.run(main())
