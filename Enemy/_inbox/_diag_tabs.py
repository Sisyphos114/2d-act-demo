# -*- coding: utf-8 -*-
"""诊断：枚举所有 Chrome tab，看哪页有 video / 额度提示（只读，零额度零副作用）。
用法（同一条命令内先 ensure_chrome 再跑本脚本，见坑 13）：
    python _diag_tabs.py
"""
import asyncio
import json
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp
import websockets

KEYWORDS = ["免费额度", "已用完", "付费", "生成中", "正在生成", "确认生成", "额度"]


async def probe(t):
    ws_url = t["webSocketDebuggerUrl"]
    state = {"i": 0}

    async def js(expr):
        state["i"] += 1
        i = state["i"]
        await ws_url and None
        return None

    async def js_real(ws, expr):
        state["i"] += 1
        i = state["i"]
        await ws.send(json.dumps({"id": i, "method": "Runtime.evaluate",
                                  "params": {"expression": expr, "returnByValue": True}}))
        while True:
            msg = json.loads(await asyncio.wait_for(ws.recv(), timeout=30))
            if msg.get("id") == i:
                res = msg.get("result", {}).get("result", {})
                return res.get("value")

    try:
        async with websockets.connect(ws_url, max_size=None, ping_interval=None) as ws:
            n = await js_real(ws, "document.querySelectorAll('video').length")
            srcs = await js_real(ws, "[...document.querySelectorAll('video')].map(v=>v.currentSrc||v.src||'').filter(Boolean).slice(0,3)")
            body = await js_real(ws, "document.body ? document.body.innerText : ''")
            kws = sorted({k for k in KEYWORDS if body and k in body})
            print(f"--- tab: {t.get('title','')[:50]} | {t.get('url','')[:80]}")
            print(f"    video元素数={n}  srcs={srcs}  关键词={kws}")
            if body and ("视频" in body or kws):
                tail = body[-600:].replace("\n", " | ")
                print(f"    页面尾部: {tail}")
    except Exception as e:
        print(f"--- tab: {t.get('title','')[:50]}  探测失败: {e}")


async def main():
    for t in _cdp.http_json("/json/list"):
        if t.get("type") == "page":
            await probe(t)


asyncio.run(main())
