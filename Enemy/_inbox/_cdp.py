# -*- coding: utf-8 -*-
"""极简 CDP 驱动：直接控制已开启调试端口的 Chrome（豆包网页自动化用）"""
import sys
import os
import json
import time
import base64
import asyncio
import urllib.request

import websockets

PORT = 9222


# 本机 127.0.0.1 绝不能走系统代理：否则 /json/list 会被代理返回 502 Bad Gateway
# （踩过：curl /json/version 通、urllib 却 502，排查很久）
_opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))


def http_json(path):
    with _opener.open(f"http://127.0.0.1:{PORT}{path}", timeout=5) as r:
        return json.load(r)


def page_ws():
    for t in http_json("/json/list"):
        if t.get("type") == "page":
            return t["webSocketDebuggerUrl"], t.get("url", ""), t.get("title", "")
    raise RuntimeError("no page target")


class CDP:
    def __init__(self):
        self.url, self.cur, self.title = page_ws()
        self.ws = None
        self.i = 0

    async def __aenter__(self):
        self.ws = await websockets.connect(self.url, max_size=None, ping_interval=None)
        await self.keep_alive()
        return self

    async def keep_alive(self):
        """让渲染进程始终认为页面「可见且聚焦」。

        2026-11-12 血案：Chrome 窗口被挡住/最小化时，`document.visibilityState` 会变成
        `hidden`，此时 **`el.focus()` 静默失效、`Input.insertText` 直接被丢掉** ——
        表现就是「prompt 写了 3 次都是 0 字」，连废数轮。`Page.bringToFront` 也救不回来。
        `Emulation.setFocusEmulationEnabled` 能把 visibilityState 强行翻成 visible，
        实测 `before hidden → after visible → focus True → insertText 成功`。
        """
        try:
            await self.send("Page.enable")
        except Exception:
            pass
        try:
            await self.send("Emulation.setFocusEmulationEnabled", enabled=True)
        except Exception as e:
            print(f"[cdp] setFocusEmulationEnabled 失败: {e}", file=sys.stderr)
        try:
            await self.send("Page.bringToFront")
        except Exception:
            pass
        vis = await self.js("document.visibilityState")
        if vis != "visible":
            print(f"[cdp] 警告：页面仍为 {vis}，输入会被吞", file=sys.stderr)
        return self

    async def __aexit__(self, *a):
        await self.ws.close()

    async def send(self, method, _timeout=120, **params):
        self.i += 1
        await self.ws.send(json.dumps({"id": self.i, "method": method, "params": params}))
        while True:
            msg = json.loads(await asyncio.wait_for(self.ws.recv(), timeout=_timeout))
            if msg.get("id") == self.i:
                if "error" in msg:
                    raise RuntimeError(f"{method}: {msg['error']}")
                return msg.get("result", {})
            # 忽略事件

    async def js(self, expr, await_=False, timeout=120):
        """执行 JS。渲染进程崩了（网络差时常见）自动 Ctrl+R 重载后重试一次。

        2026-11-17 用户确认：崩了刷一下就好。崩溃时报的是
        `Runtime.evaluate: {'code': -32000, 'message': 'Target crashed'}`。
        """
        for attempt in (1, 2):
            try:
                r = await self.send("Runtime.evaluate", _timeout=timeout, expression=expr,
                                    returnByValue=True, awaitPromise=await_)
            except RuntimeError as e:
                msg = str(e)
                if attempt == 1 and ("Target crashed" in msg or "Inspector.detached" in msg
                                     or "Session closed" in msg):
                    print("  [recover] 渲染进程崩溃 → 重载页面后重试", flush=True)
                    try:
                        await self.send("Page.reload", ignoreCache=False, _timeout=30)
                    except Exception:
                        pass
                    await asyncio.sleep(9)
                    continue
                raise
            if r.get("exceptionDetails"):
                return {"__error": r["exceptionDetails"]}
            return r.get("result", {}).get("value")

    async def shot(self, path):
        await self.send("Page.bringToFront")
        r = await self.send("Page.captureScreenshot", format="png", fromSurface=True)
        open(path, "wb").write(base64.b64decode(r["data"]))
        return path

    async def nav(self, url):
        await self.send("Page.navigate", url=url)
        # 导航后重新确保页面被当成可见（否则 focus/insertText 又会被吞）
        try:
            await self.send("Emulation.setFocusEmulationEnabled", enabled=True)
            await self.send("Page.bringToFront")
        except Exception:
            pass

    async def upload(self, selector, files):
        doc = await self.send("DOM.getDocument", depth=1)
        n = await self.send("DOM.querySelector", nodeId=doc["root"]["nodeId"], selector=selector)
        if not n.get("nodeId"):
            return {"ok": False, "err": "selector not found"}
        await self.send("DOM.setFileInputFiles", files=files, nodeId=n["nodeId"])
        return {"ok": True, "nodeId": n["nodeId"]}

    # ---- 文件选择器拦截（2026-11-17 起的主路径）--------------------------------
    # 直接 DOM.setFileInputFiles 打隐藏 input[type=file]，豆包组件收不到 change：
    # 底栏 chip 一直停在「自动 · 10s」（= 参考图压根没挂上），偶发还会把渲染进程拖死。
    # 唯一可靠路径 = 点页面自己的 `+`，让页面自己创建 input，再往那个 input 塞文件。
    async def wait_event(self, method, timeout=15):
        end = time.time() + timeout
        while time.time() < end:
            left = max(0.05, min(1.0, end - time.time()))
            try:
                msg = json.loads(await asyncio.wait_for(self.ws.recv(), timeout=left))
            except asyncio.TimeoutError:
                continue
            if msg.get("method") == method:
                return msg.get("params", {}) or {}
        return None

    async def upload_via_chooser(self, xy, files):
        """点「+」上传。两条路径（2026-12-05 补）：

        * AI 创作页（/chat/create-image）：`+` 直接开系统文件选择器；
        * 会话页（/chat/<id>）：`+` 弹菜单，必须再点「上传文件或图片」。
          且该页的 BUTTON 对 `Input.dispatchMouseEvent` 不响应（点了不弹菜单），
          必须先对 BUTTON 派发完整指针事件序列把菜单顶出来，
          再用真实鼠标点菜单项 —— 菜单项反过来只认真实鼠标。
        """
        await self.send("Page.enable")
        await self.send("Page.setInterceptFileChooserDialog", enabled=True)
        await self.click_at(*xy)
        ev = await self.wait_event("Page.fileChooserOpened", timeout=8)

        if not ev or not ev.get("backendNodeId"):
            # 兜底：会话页菜单路径。
            # 注意：上面的 click_at 有可能**已经**把菜单顶出来了（不同时刻行为不一致），
            # 此时再补一次 tap 会把它切回去 —— 所以先查菜单，只有没有菜单才补 tap。
            MENU = r"""(() => {
              const kw = /上传文件|上传图片/;
              const cand = [];
              for (const el of document.querySelectorAll('div,span,li,button')) {
                const t = (el.innerText || '').trim();
                if (!t || t.length > 16 || !kw.test(t)) continue;
                const b = el.getBoundingClientRect();
                if (!b.width || !b.height) continue;
                cand.push([b.width * b.height, Math.round(b.x + b.width / 2),
                           Math.round(b.y + b.height / 2)]);
              }
              cand.sort((a, b) => a[0] - b[0]);
              return cand[0] ? [cand[0][1], cand[0][2]] : null;
            })()"""
            item = await self.js(MENU)
            if not item:
                await self._tap_expr(xy[0], xy[1])
                await asyncio.sleep(1.2)
                item = await self.js(MENU)
            if item:
                await self.click_at(item[0], item[1])
                ev = await self.wait_event("Page.fileChooserOpened", timeout=12)

        try:
            await self.send("Page.setInterceptFileChooserDialog", enabled=False)
        except Exception:
            pass
        if not ev or not ev.get("backendNodeId"):
            return {"ok": False, "err": "no fileChooserOpened", "xy": xy}
        paths = [os.path.abspath(f) for f in files]
        await self.send("DOM.setFileInputFiles", files=paths,
                        backendNodeId=ev["backendNodeId"])
        return {"ok": True, "backendNodeId": ev["backendNodeId"], "xy": xy,
                "files": [os.path.basename(p) for p in paths]}

    async def _tap_expr(self, x, y):
        """对坐标下的 BUTTON 派发完整指针事件序列（React 会响应，CDP 鼠标不会）"""
        return await self.js(r"""(() => {
          const e = document.elementFromPoint(%d, %d);
          const b = e && (e.closest('button,[role=button],li') || e);
          if (!b) return null;
          const r = b.getBoundingClientRect();
          const cx = r.x + r.width / 2, cy = r.y + r.height / 2;
          const o = {bubbles: true, cancelable: true, composed: true,
                     clientX: cx, clientY: cy, view: window, button: 0, pointerId: 1};
          for (const t of ['pointerover', 'pointerenter', 'pointerdown', 'mousedown',
                           'pointerup', 'mouseup', 'click'])
            b.dispatchEvent(new (t.startsWith('pointer') ? PointerEvent : MouseEvent)(t, o));
          return b.tagName;
        })()""" % (x, y))

    async def focus_type(self, selector, text):
        """聚焦输入框并用原生输入方式写入（兼容 React）"""
        await self.js(f"""
            (() => {{
              const el = document.querySelector({json.dumps(selector)});
              if (!el) return false;
              el.focus();
              el.scrollIntoView({{block:'center'}});
              return true;
            }})()
        """)
        await self.send("Input.insertText", text=text)
        return True

    async def key(self, key="Enter", code="Enter", vk=13):
        for t in ("keyDown", "keyUp"):
            await self.send("Input.dispatchKeyEvent", type=t, key=key, code=code,
                            windowsVirtualKeyCode=vk, nativeVirtualKeyCode=vk)

    async def click_at(self, x, y):
        """真实鼠标点击（js 的 el.click() 对部分 React 组件不生效）"""
        await self.send("Input.dispatchMouseEvent", type="mouseMoved", x=x, y=y)
        for t in ("mousePressed", "mouseReleased"):
            await self.send("Input.dispatchMouseEvent", type=t, x=x, y=y,
                            button="left", clickCount=1)
        return {"x": x, "y": y}

    async def hover_at(self, x, y):
        await self.send("Input.dispatchMouseEvent", type="mouseMoved", x=x, y=y)
        return {"x": x, "y": y}

    async def center_of(self, expr):
        """expr 返回元素，取其中心坐标"""
        return await self.js(f"""
            (() => {{
              const el = {expr};
              if (!el) return null;
              const t = el.closest('button,[role=button],a') || el;
              const r = t.getBoundingClientRect();
              if (r.width === 0 || r.height === 0) return null;
              return [Math.round(r.x + r.width / 2), Math.round(r.y + r.height / 2)];
            }})()
        """)

    async def click_text(self, text, exact=True):
        """按可见文本点击（真实鼠标事件）"""
        cond = (f"e.textContent.trim() === {json.dumps(text)}" if exact
                else f"e.textContent.includes({json.dumps(text)})")
        expr = (f"[...document.querySelectorAll('button,[role=button],li,span,div')]"
                f".filter(e => e.offsetParent && {cond})"
                f".sort((a,b) => a.textContent.length - b.textContent.length)[0] || null")
        xy = await self.center_of(expr)
        if not xy:
            return {"ok": False, "err": "text not found", "text": text}
        await self.click_at(*xy)
        return {"ok": True, "xy": xy}

    async def clear_input(self, selector):
        """清空 contenteditable / textarea（Ctrl+A + Backspace）"""
        ok = await self.js(f"""
            (() => {{
              const el = document.querySelector({json.dumps(selector)});
              if (!el) return false;
              el.focus();
              return true;
            }})()
        """)
        if not ok:
            return False
        for t in ("keyDown", "keyUp"):
            await self.send("Input.dispatchKeyEvent", type=t, modifiers=2, key="a",
                            code="KeyA", windowsVirtualKeyCode=65, nativeVirtualKeyCode=65)
        for t in ("keyDown", "keyUp"):
            await self.send("Input.dispatchKeyEvent", type=t, key="Backspace",
                            code="Backspace", windowsVirtualKeyCode=8, nativeVirtualKeyCode=8)
        return True

    async def set_download_dir(self, path):
        os.makedirs(path, exist_ok=True)
        await self.send("Page.setDownloadBehavior", behavior="allow", downloadPath=path)
        try:
            await self.send("Browser.setDownloadBehavior", behavior="allow",
                            downloadPath=path, eventsEnabled=True)
        except Exception:
            pass  # page 级 ws 不一定支持 Browser 域，Page 域已够用
        return path

    async def drag(self, x1, y1, x2, y2, steps=12):
        """按下 → 分步移动 → 松开（拖滑块用）"""
        await self.send("Input.dispatchMouseEvent", type="mouseMoved", x=x1, y=y1)
        await self.send("Input.dispatchMouseEvent", type="mousePressed", x=x1, y=y1,
                        button="left", clickCount=1)
        for k in range(1, steps + 1):
            x = x1 + (x2 - x1) * k / steps
            y = y1 + (y2 - y1) * k / steps
            await self.send("Input.dispatchMouseEvent", type="mouseMoved", x=x, y=y,
                            button="left")
            await asyncio.sleep(0.02)
        await self.send("Input.dispatchMouseEvent", type="mouseReleased", x=x2, y=y2,
                        button="left", clickCount=1)
        return {"from": [x1, y1], "to": [x2, y2]}


async def main():
    cmd = sys.argv[1]
    async with CDP() as c:
        if cmd == "info":
            print(json.dumps({"url": c.cur, "title": c.title}, ensure_ascii=False))
        elif cmd == "nav":
            await c.nav(sys.argv[2])
            await asyncio.sleep(4)
            print("navigated", sys.argv[2])
        elif cmd == "shot":
            p = await c.shot(sys.argv[2])
            print("saved", p)
        elif cmd == "js":
            print(json.dumps(await c.js(sys.argv[2]), ensure_ascii=False, indent=1))
        elif cmd == "jsf":
            # 从文件读 JS 表达式，彻底避开 shell 引号转义地狱
            src = open(sys.argv[2], encoding="utf-8").read()
            await_ = len(sys.argv) > 3 and sys.argv[3] == "--await"
            print(json.dumps(await c.js(src, await_=await_), ensure_ascii=False, indent=1))
        elif cmd == "upload":
            sel, files = sys.argv[2], sys.argv[3:]
            print(json.dumps(await c.upload(sel, files), ensure_ascii=False))
        elif cmd == "type":
            sel, text = sys.argv[2], sys.argv[3]
            if len(sys.argv) > 4 and sys.argv[4] == "--clear":
                await c.clear_input(sel)
            print(await c.focus_type(sel, text))
        elif cmd == "enter":
            await c.key()
            print("enter")
        elif cmd == "click":
            print(json.dumps(await c.click_at(int(sys.argv[2]), int(sys.argv[3]))))
        elif cmd == "hover":
            print(json.dumps(await c.hover_at(int(sys.argv[2]), int(sys.argv[3]))))
        elif cmd == "clicktext":
            exact = "--fuzzy" not in sys.argv
            print(json.dumps(await c.click_text(sys.argv[2], exact=exact), ensure_ascii=False))
        elif cmd == "at":
            print(json.dumps(await c.center_of(sys.argv[2]), ensure_ascii=False))
        elif cmd == "clear":
            print(await c.clear_input(sys.argv[2]))
        elif cmd == "dl":
            print(await c.set_download_dir(sys.argv[2]))
        elif cmd == "drag":
            print(json.dumps(await c.drag(*[int(v) for v in sys.argv[2:6]])))


if __name__ == "__main__":
    asyncio.run(main())
