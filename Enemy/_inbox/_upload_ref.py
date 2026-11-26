# -*- coding: utf-8 -*-
"""给豆包「图像生成」模式上传参考图 —— 用 Page.fileChooserOpened 拦截的正统路子。

三个坑（2026-11-16 全部踩过）：
  1. **必须先进图像模式再点 `+`**。普通对话模式下 composer 左下的 `+` 是「新建项目」，
     点出来是「创建项目」对话框，不是文件选择器。
  2. **不要直接 `DOM.setFileInputFiles` 打 `input[type=file]`**：图像模式 composer 里有不止
     一个 file input，`querySelector` 抓到隐藏的那个，设置完组件收不到 change，
     **渲染进程直接死锁**（`Runtime.evaluate` 80s 无响应，只能重启 Chrome）。
  3. `+` 按钮没有 aria-label 和文字，只能按「composer 那一行最靠左的空文字 button」定位，
     记住排除 x<320 的左侧会话栏。

正确流程：
  1. 点「图像生成」，等底部出现 Seedream chip
  2. Page.setInterceptFileChooserDialog(enabled=True)
  3. 真实鼠标点 `+`
  4. 等 Page.fileChooserOpened 拿 backendNodeId
  5. DOM.setFileInputFiles(files=[...], backendNodeId=...)

用法：
    py -3 _upload_ref.py --file "E:/.../08_兽人弓手_远程_p1_pad.png"
    py -3 _upload_ref.py --file "..." --no-mode     # 已在该模式里，不重复点
"""
import argparse
import asyncio
import json
import os
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import websockets
import _cdp


def log(*a):
    print(time.strftime("[%H:%M:%S]"), *a, flush=True)


ENTER_MODE_JS = r"""(() => {
    if (/Seedream/.test(document.body.innerText)) return 'already';
    for (const el of document.querySelectorAll('button,[role=button],div,span')) {
        const t = (el.innerText || '').trim();
        if (t === '图像生成' || t === 'AI 绘画') {
            const r = el.getBoundingClientRect();
            if (r.width > 30 && r.height > 20)
                return [t, Math.round(r.x + r.width/2), Math.round(r.y + r.height/2)];
        }
    }
    return null;
})()"""

# 以 Seedream chip 所在行为基准，取该行最靠左、无文字、宽 18~56 的 button
PLUS_JS = r"""(() => {
    let baseY = null;
    for (const el of document.querySelectorAll('div,span,button')) {
        const t = (el.innerText || '').trim();
        if (/^模型[\s\S]*Seedream/.test(t) || t === 'Seedream 5.0 Flash') {
            const r = el.getBoundingClientRect();
            if (r.height > 10) { baseY = r.y + r.height/2; break; }
        }
    }
    if (baseY === null) return null;
    const cand = [];
    for (const el of document.querySelectorAll('button,[role=button]')) {
        const r = el.getBoundingClientRect();
        if (r.width < 18 || r.width > 56 || r.height < 18 || r.height > 56) continue;
        if (Math.abs(r.y + r.height/2 - baseY) > 26) continue;   // 同一行
        if (r.x < 320) continue;                                  // 排除左侧会话栏
        if ((el.innerText || '').trim()) continue;
        cand.push({x: Math.round(r.x + r.width/2), y: Math.round(r.y + r.height/2),
                   cls: String(el.className || '').slice(0, 40)});
    }
    if (!cand.length) return {baseY: baseY, none: true};
    cand.sort((a, b) => a.x - b.x);
    return cand[0];
})()"""


async def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--file", required=True)
    ap.add_argument("--no-mode", action="store_true")
    a = ap.parse_args()
    path = os.path.abspath(a.file)
    if not os.path.exists(path):
        log(f"!! 文件不存在 {path}")
        return 2
    log(f"文件 {os.path.basename(path)} {os.path.getsize(path)/1024:.0f} KB")

    url, cur, title = _cdp.page_ws()
    log(f"page: {title[:44]} | {cur[:70]}")
    ws = await websockets.connect(url, max_size=None, ping_interval=None)
    mid = 0
    chooser = {}

    def take_event(msg):
        if msg.get("method") == "Page.fileChooserOpened":
            chooser.update(msg.get("params", {}))
            log(f"  ★ fileChooserOpened backendNodeId={chooser.get('backendNodeId')}")

    async def send(method, **params):
        nonlocal mid
        mid += 1
        my = mid
        await ws.send(json.dumps({"id": my, "method": method, "params": params}))
        while True:
            msg = json.loads(await asyncio.wait_for(ws.recv(), timeout=120))
            if msg.get("id") == my:
                if "error" in msg:
                    raise RuntimeError(f"{method}: {msg['error']}")
                return msg.get("result")
            take_event(msg)

    async def js(expr):
        r = await send("Runtime.evaluate", expression=expr, returnByValue=True)
        return r.get("result", {}).get("value")

    async def pump(sec):
        end = time.time() + sec
        while time.time() < end:
            try:
                take_event(json.loads(await asyncio.wait_for(ws.recv(), timeout=1.0)))
            except asyncio.TimeoutError:
                pass

    async def click(x, y):
        for t in ("mouseMoved", "mousePressed", "mouseReleased"):
            await send("Input.dispatchMouseEvent", type=t, x=x, y=y,
                       button="left", clickCount=1)
            await asyncio.sleep(0.1)

    await send("Page.enable")
    await send("Page.setInterceptFileChooserDialog", enabled=True)

    if not a.no_mode:
        log("① 进入图像生成模式")
        m = await js(ENTER_MODE_JS)
        log(f"   {m}")
        if isinstance(m, list):
            await click(m[1], m[2])
            await asyncio.sleep(4)
        ok = await js("/Seedream/.test(document.body.innerText)")
        log(f"   已在图像模式 = {ok}")
        if not ok:
            log("!! 进不去图像模式")
            await ws.close()
            return 3

    pos = await js(PLUS_JS)
    log(f"② plus 按钮 {pos}")
    if not pos or pos.get("none"):
        log("!! 定位不到 +（可能不在图像模式）")
        await ws.close()
        return 4

    await click(pos["x"], pos["y"])
    for _ in range(6):
        await pump(2)
        if chooser.get("backendNodeId"):
            break

    if not chooser.get("backendNodeId"):
        log("!! 没等到 fileChooserOpened")
        await ws.close()
        return 5

    log("③ 设置文件")
    await send("DOM.setFileInputFiles", files=[path],
               backendNodeId=chooser["backendNodeId"])
    await pump(6)

    for i in range(10):
        await asyncio.sleep(2)
        st = await js("""(() => {
            const imgs = [...document.querySelectorAll('img')]
                .filter(i => { const r = i.getBoundingClientRect();
                               return r.width > 30 && r.width < 220 && r.y > 830; });
            return {imgs: imgs.length, seedream: /Seedream/.test(document.body.innerText)};
        })()""")
        log(f"   +{(i+1)*2}s {st}")
        if st and st.get("imgs"):
            log("✓ 参考图已进 composer")
            await ws.close()
            return 0
    log("!! 没看到缩略图")
    await ws.close()
    return 6


if __name__ == "__main__":
    sys.exit(asyncio.run(main()))
