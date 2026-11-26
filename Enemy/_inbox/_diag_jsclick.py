# -*- coding: utf-8 -*-
"""用 JS el.click() 点「视频」toggle 和参数图标，逐步探测参数面板"""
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

        # ① 点「视频」按钮
        r = await js("""(() => {
            const b = [...document.querySelectorAll('button')].find(e => e.offsetParent && e.textContent.trim() === '视频');
            if (!b) return 'NO_BTN';
            b.click();
            return 'CLICKED:' + String(b.className).slice(0,40);
        })()""")
        print("① 视频按钮:", r)
        await asyncio.sleep(2)
        # ② 点 toggle 右侧图标按钮
        r2 = await js("""(() => {
            const cand = [...document.querySelectorAll('button')].find(e => { const r = e.getBoundingClientRect();
                return e.offsetParent && r.width>=24 && r.width<=44 && r.height>=24 && r.height<=44
                    && r.y>300 && r.y<360 && r.x>725 && r.x<760; });
            if (!cand) return 'NO_BTN';
            cand.click();
            return 'CLICKED:' + String(cand.className).slice(0,50);
        })()""")
        print("② 参数图标:", r2)
        await asyncio.sleep(2)
        body = await js("document.body.innerText")
        for kw in ["时长", "秒s", "比例", "分辨率", "模型", "Seedance", "1:1", "16:9", "清晰度"]:
            k = kw.rstrip("s")
            print(f"  关键词 {k!r}: {'有' if k in body else '无'}")
        print("slider:", await js("!!document.querySelector('[role=slider]')"))
        # 找 aria-expanded=true 或新弹层
        dump = await js("""[...document.querySelectorAll('[aria-expanded=true]')].map(e=>({t:(e.textContent||'').trim().slice(0,20), c:String(e.className).slice(0,40)})).slice(0,10)""")
        print("aria-expanded=true:", dump)
        import base64
        await ws.send(json.dumps({"id": 950, "method": "Page.captureScreenshot", "params": {"format": "png"}}))
        while True:
            m = json.loads(await asyncio.wait_for(ws.recv(), timeout=30))
            if m.get("id") == 950:
                open(os.path.join("_shots", "diag_jsclick.png"), "wb").write(base64.b64decode(m["result"]["data"]))
                print("截图: _shots/diag_jsclick.png")
                break


asyncio.run(main())
