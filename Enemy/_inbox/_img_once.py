# -*- coding: utf-8 -*-
"""豆包图像生成 · 一次性跑完整条：进模式 → 上传参考图 → 写 prompt → 发 → 等图 → 下载。

**必须单条 CDP 连接跑完**（2026-11-16 实测）：图像模式的状态很脆，脚本一断开
ws，底部 chip 就会退回普通对话模式；分两个脚本跑的话第二个脚本会判定「不在图像模式」。

三个已踩的坑都写进这里了：
  1. 普通对话模式下 `+` 是「新建项目」→ 必须先点「图像生成」
  2. 直接 `DOM.setFileInputFiles` 打 `input[type=file]` 会让渲染进程死锁 → 走
     `Page.setInterceptFileChooserDialog` + 点 `+` + `Page.fileChooserOpened` 的 backendNodeId
  3. 成品图在页面上只有 ~140px 宽，出图判定阈值必须 < 300

用法：
    py -3 _img_once.py --prompt p.txt --out out.png [--ref 参考图] [--ratio 1:1]
"""
import argparse
import asyncio
import base64
import json
import os
import subprocess
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import websockets
import _cdp


def log(*a):
    print(time.strftime("[%H:%M:%S]"), *a, flush=True)


ENTER_MODE_JS = r"""(() => {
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

PLUS_JS = r"""(() => {
    let baseY = null;
    for (const el of document.querySelectorAll('div,span,button')) {
        const t = (el.innerText || '').trim();
        if (t === 'Seedream 5.0 Flash' || /^模型[\s\S]*Seedream/.test(t)) {
            const r = el.getBoundingClientRect();
            if (r.height > 10) { baseY = r.y + r.height/2; break; }
        }
    }
    if (baseY === null) return null;
    const cand = [];
    for (const el of document.querySelectorAll('button,[role=button]')) {
        const r = el.getBoundingClientRect();
        if (r.width < 18 || r.width > 56 || r.height < 18 || r.height > 56) continue;
        if (Math.abs(r.y + r.height/2 - baseY) > 26) continue;
        if (r.x < 320) continue;
        if ((el.innerText || '').trim()) continue;
        cand.push({x: Math.round(r.x + r.width/2), y: Math.round(r.y + r.height/2)});
    }
    if (!cand.length) return null;
    cand.sort((a, b) => a.x - b.x);
    return cand[0];
})()"""

MODE_OK_JS = "/Seedream/.test(document.body.innerText)"

GATE_JS = r"""(() => {
    const t = document.body.innerText;
    if (/当前免费体验套餐不可用于创作使用|需升级正式订阅|体验套餐不可用于创作/.test(t)) return 'plan';
    if (/消耗付费额度|免费额度已用完|余额不足|额度用完了|额度已用完|升级你的订阅套餐|积分不足/.test(t)) return 'quota';
    return '';
})()"""

RESULT_IMG_JS = r"""(() => {
    const out = [];
    for (const im of document.querySelectorAll('img')) {
        const r = im.getBoundingClientRect();
        const src = im.currentSrc || im.src || '';
        if (r.width >= 100 && r.width <= 700 && r.y < 830 && src
            && !src.startsWith('data:') && !src.startsWith('blob:')
            && /rc_gen_image|flow-imagex/.test(src))
            out.push({src, w: Math.round(r.width), h: Math.round(r.height)});
    }
    return out;
})()"""

INPUT_LEN_JS = """(() => {
    const e = document.querySelector("[contenteditable=true][data-wb-input='1']")
           || document.querySelector('[contenteditable=true]');
    return e ? (e.innerText || '').length : -1;
})()"""


def full_size_url(u):
    """把 cthumb 缩略图变体换成 cgen_lwm3 全尺寸变体（豆包只有这个变体给原图）。"""
    import re
    return re.sub(r"~tplv-([a-z0-9]+)-[a-z0-9_]+\.", r"~tplv-\1-cgen_lwm3.", u)


def http_get(url, out):
    import urllib.request
    hdr = {"Referer": "https://www.doubao.com/",
           "User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 "
                         "(KHTML, like Gecko) Chrome/157.0.0.0 Safari/537.36"}
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
    for _ in range(3):
        try:
            req = urllib.request.Request(url, headers=hdr)
            with opener.open(req, timeout=60) as r, open(out, "wb") as f:
                f.write(r.read())
            if os.path.getsize(out) > 5000:
                return True
        except Exception as e:
            log(f"  urllib 失败 {type(e).__name__}: {str(e)[:50]}")
            time.sleep(2)
    try:
        rc = subprocess.call(["curl", "-sL", "--max-time", "60", "-o", out, url])
        if rc == 0 and os.path.exists(out) and os.path.getsize(out) > 5000:
            return True
        log(f"  curl 失败 rc={rc}")
    except Exception as e:
        log(f"  curl 异常 {e}")
    return False


async def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--prompt", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--ref", default="")
    ap.add_argument("--ratio", default="")
    ap.add_argument("--waits", type=int, default=48)
    ap.add_argument("--tag", default="img")
    a = ap.parse_args()
    text = open(a.prompt, encoding="utf-8").read().strip()
    os.makedirs(os.path.dirname(os.path.abspath(a.out)), exist_ok=True)

    url, cur, title = _cdp.page_ws()
    log(f"page: {title[:40]} | {cur[:60]}")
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

    async def js(expr, await_=False):
        r = await send("Runtime.evaluate", expression=expr, returnByValue=True,
                       awaitPromise=await_)
        if r.get("exceptionDetails"):
            return None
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

    try:
        await send("Page.enable")
        await send("Emulation.setFocusEmulationEnabled", enabled=True)
        await send("Page.bringToFront")
        await send("Page.setInterceptFileChooserDialog", enabled=True)

        log("① 新对话")
        await send("Page.navigate", url="https://www.doubao.com/chat/")
        await asyncio.sleep(7)
        for _ in range(10):
            if await js("!!document.querySelector('[contenteditable=true]')"):
                break
            await asyncio.sleep(2)

        log("② 进入图像生成")
        m = await js(ENTER_MODE_JS)
        log(f"   {m}")
        if not isinstance(m, list):
            log("!! 找不到「图像生成」入口")
            return 2
        await click(m[1], m[2])
        await asyncio.sleep(4)
        if not await js(MODE_OK_JS):
            log("!! 模式没切过去")
            return 2
        log("   ✓ 已在图像生成模式")

        if a.ref:
            log(f"③ 上传参考图 {os.path.basename(a.ref)}")
            pos = await js(PLUS_JS)
            log(f"   plus = {pos}")
            if not pos:
                log("!! 定位不到 +")
                return 3
            await click(pos["x"], pos["y"])
            for _ in range(6):
                await pump(2)
                if chooser.get("backendNodeId"):
                    break
            if not chooser.get("backendNodeId"):
                log("!! 没等到 fileChooserOpened")
                return 3
            await send("DOM.setFileInputFiles", files=[os.path.abspath(a.ref)],
                       backendNodeId=chooser["backendNodeId"])
            await pump(6)
            thumb = await js("""(() => [...document.querySelectorAll('img')]
                .filter(i => { const r = i.getBoundingClientRect();
                               return r.width > 30 && r.width < 220 && r.y > 830; }).length)()""")
            log(f"   composer 缩略图 {thumb} 个")

        if a.ratio:
            log(f"④ 比例 {a.ratio}")
            rp = await js("""(() => {
                for (const el of document.querySelectorAll('div,button,span')) {
                    const t=(el.innerText||'').trim();
                    if (/^比例/.test(t)) { const r=el.getBoundingClientRect();
                        if(r.width>20&&r.height>15) return [Math.round(r.x+r.width/2), Math.round(r.y+r.height/2)]; }
                }
                return null;
            })()""")
            log(f"   比例 chip {rp}")
            if rp:
                await click(rp[0], rp[1])
                await pump(2)
                await js("""(() => {
                    for (const el of document.querySelectorAll('div,button,span,li')) {
                        if ((el.innerText||'').trim() === %s) { el.click(); return true; }
                    }
                    return false;
                })()""" % json.dumps(a.ratio))
                await pump(2)

        log("⑤ 写 prompt")
        await js("""(() => {
            const e = document.querySelector("[contenteditable=true][data-wb-input='1']")
                   || document.querySelector('[contenteditable=true]');
            if (e) { e.focus(); e.scrollIntoView({block:'center'}); }
            return !!e;
        })()""")
        await send("Input.insertText", text=text)
        await asyncio.sleep(2)
        n = await js(INPUT_LEN_JS)
        log(f"   已写入 {n} 字（期望 {len(text)}）")

        before = await js(RESULT_IMG_JS) or []
        log(f"⑥ 发送（聊天区已有图 {len(before)}）")
        await send("Input.dispatchKeyEvent", type="keyDown", key="Enter", code="Enter",
                   windowsVirtualKeyCode=13, nativeVirtualKeyCode=13)
        await send("Input.dispatchKeyEvent", type="keyUp", key="Enter", code="Enter",
                   windowsVirtualKeyCode=13, nativeVirtualKeyCode=13)
        await asyncio.sleep(5)
        cur_len = await js(INPUT_LEN_JS) or 0
        if cur_len and cur_len > 20:
            log("   Enter 未发出，点发送按钮")
            sp = await js("""(() => {
                const bs=[...document.querySelectorAll('button')]
                  .map(b=>({r:b.getBoundingClientRect()}))
                  .filter(o=>o.r.width>20&&o.r.height>20&&o.r.y>960&&o.r.y<1040&&o.r.x>1400)
                  .sort((a,b)=>b.r.x-a.r.x);
                if(!bs.length) return null;
                return [Math.round(bs[0].r.x+bs[0].r.width/2), Math.round(bs[0].r.y+bs[0].r.height/2)];
            })()""")
            log(f"   按钮 {sp}")
            if sp:
                await click(sp[0], sp[1])

        log("⑦ 等出图")
        src = ""
        for i in range(a.waits):
            await asyncio.sleep(10)
            g = await js(GATE_JS)
            if g:
                log(f"  ✗ 闸门命中：{g}")
                return 4
            now = await js(RESULT_IMG_JS) or []
            if len(now) > len(before):
                src = now[-1]["src"]
                log(f"  ✓ 出图（第 {i+1} 次）{now[-1]['w']}x{now[-1]['h']}")
                break
            if (i + 1) % 3 == 0:
                log(f"  … 等待 {int((i+1)*10)}s（聊天区图 {len(now)}）")
        if not src:
            log("  !! 超时")
            r = await send("Page.captureScreenshot", format="png", fromSurface=True)
            open(os.path.join(os.path.dirname(os.path.abspath(a.out)),
                              f"{a.tag}_timeout.png"), "wb").write(
                base64.b64decode(r["data"]))
            return 5

        log("⑧ 下载")
        ok = http_get(full_size_url(src), a.out)
        if not ok:
            ok = http_get(src, a.out)
        if not ok:
            expr = """(async () => {
                try {
                    const r = await fetch(%s, {credentials:'include'});
                    if (!r.ok) return 'HTTP ' + r.status;
                    const b = await r.arrayBuffer(); const u8 = new Uint8Array(b);
                    let s = ''; const CH = 0x8000;
                    for (let i = 0; i < u8.length; i += CH)
                        s += String.fromCharCode.apply(null, u8.subarray(i, i + CH));
                    return btoa(s);
                } catch (e) { return 'ERR ' + e; }
            })()""" % json.dumps(full_size_url(src))
            v = await js(expr, await_=True)
            if isinstance(v, str) and not v.startswith(("HTTP ", "ERR ")):
                data = base64.b64decode(v)
                with open(a.out, "wb") as f:
                    f.write(data)
                ok = len(data) > 5000
                log(f"  浏览器内 fetch {len(data)/1024:.0f} KB")
        if not ok:
            log("!! 下载失败")
            return 6
        log(f"✓ {os.path.getsize(a.out)/1024:.0f} KB -> {a.out}")
        return 0
    finally:
        await ws.close()


if __name__ == "__main__":
    sys.exit(asyncio.run(main()))
