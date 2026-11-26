# -*- coding: utf-8 -*-
"""豆包国内线抓片：监听网络事件，点开成品封面，捕获 mp4 直链并下载。

用法：python _db_grab.py --out <mp4路径>
2026-11-12 实测：豆包成品消息里只有一张 183×183 的封面 <img>，
页面上既没有 <video> 也没有 <canvas>（`performance.getEntriesByType` 也不含 mp4），
所以必须开 Network 监听、点开封面触发播放器，才能拿到 v26-vdl.doubao.com 的直链。
"""
import argparse, asyncio, json, os, sys, time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import websockets
import _cdp


def log(*a):
    print(time.strftime("[%H:%M:%S]"), *a, flush=True)


async def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", required=True)
    ap.add_argument("--wait", type=float, default=14.0)
    a = ap.parse_args()

    url, cur, title = _cdp.page_ws()
    log(f"page: {title} | {cur}")
    ws = await websockets.connect(url, max_size=None, ping_interval=None)
    mid = 0
    hits = []

    def handle(msg):
        m = msg.get("method", "")
        p = msg.get("params", {})
        if m == "Network.responseReceived":
            r = p.get("response", {})
            u, mt = r.get("url", ""), r.get("mimeType", "")
            if ("video" in mt) or (".mp4" in u and "mime_type" in u) or (".mp4" in u and "byteimg" not in u):
                hits.append((mt, u))
                log(f"  hit[{mt}] {u[:110]}")
        elif m == "Network.requestWillBeSent":
            u = p.get("request", {}).get("url", "")
            if ".mp4" in u or "mime_type=video" in u:
                hits.append(("req", u))
                log(f"  req {u[:110]}")

    async def send(method, **params):
        nonlocal mid
        mid += 1
        my = mid
        await ws.send(json.dumps({"id": my, "method": method, "params": params}))
        while True:
            msg = json.loads(await ws.recv())
            if msg.get("id") == my:
                if "error" in msg:
                    raise RuntimeError(f"{method}: {msg['error']}")
                return msg.get("result")

    async def pump(sec):
        end = time.time() + sec
        while time.time() < end:
            try:
                msg = json.loads(await asyncio.wait_for(ws.recv(), timeout=1.0))
                if msg.get("id") is None:
                    handle(msg)
            except asyncio.TimeoutError:
                pass

    await send("Network.enable")
    # 关掉可能开着的查看器
    await send("Runtime.evaluate", expression=(
        "(()=>{const b=[...document.querySelectorAll('button')]"
        ".find(x=>(x.getAttribute('aria-label')||'').includes('关闭')"
        "||String(x.className).includes('close')); if(b){b.click();return 1;} return 0;})()"
    ), returnByValue=True)
    await asyncio.sleep(1)

    r = await send("Runtime.evaluate", expression="""(() => {
        const ms = [...document.querySelectorAll('[data-message-id]')];
        // 从最后一条往前找「含大图」的消息：出片消息后面还可能追加一条纯文本「你的视频生成好了」，
        // 直接取最后一条会拿到小图，坐标算到左边栏去（2026-11-12 Throw 实测）。
        // 尺寸一律用 getBoundingClientRect，HTMLImageElement.width 在未布局时是 0/属性值，不可信。
        for (let k = ms.length - 1; k >= 0; k--) {
            const ims = [...ms[k].querySelectorAll('img')]
                .map(i => ({i, r: i.getBoundingClientRect()}))
                .filter(o => o.r.width > 120 && o.r.height > 120)
                .sort((a, b) => b.r.width - a.r.width);
            if (!ims.length) continue;
            ims[0].i.scrollIntoView({block: 'center'});
            const b = ims[0].i.getBoundingClientRect();
            if (b.width < 60) continue;
            return [Math.round(b.x + b.width/2), Math.round(b.y + b.height/2), Math.round(b.width)];
        }
        return null;
    })()""", returnByValue=True)
    xy = (r or {}).get("result", {}).get("value")
    log(f"封面坐标 {xy}")
    if not xy:
        log("!! 找不到封面")
        await ws.close()
        return 4

    for t in ("mousePressed", "mouseReleased"):
        await send("Input.dispatchMouseEvent", type=t, x=xy[0], y=xy[1],
                   button="left", clickCount=1)
        await asyncio.sleep(0.12)
    await pump(a.wait)

    async def video_src():
        r2 = await send("Runtime.evaluate", expression=(
            "(() => {const v = [...document.querySelectorAll('video')]"
            ".map(x => x.currentSrc || x.src || '')"
            ".filter(u => u && /^https?:/.test(u)); return v[v.length-1] || '';})()"
        ), returnByValue=True)
        return (r2 or {}).get("result", {}).get("value") or ""

    if not hits:
        # 2026-11-12 Throw 实测：点封面会先打开右侧「创建画布」面板（灰底转圈），
        # 这时既没有 mp4 请求也没挂出播放器；按 Esc 关掉该面板后 <video> 立刻出现、直链可读。
        log("!! 未捕获 mp4 请求 → 按 Esc 关掉可能的「创建画布」面板再取")
        await send("Input.dispatchKeyEvent", type="keyDown", key="Escape", code="Escape",
                   windowsVirtualKeyCode=27, nativeVirtualKeyCode=27)
        await send("Input.dispatchKeyEvent", type="keyUp", key="Escape", code="Escape",
                   windowsVirtualKeyCode=27, nativeVirtualKeyCode=27)
        await asyncio.sleep(3)
        await pump(5)

    src = ""
    if not hits:
        src = await video_src()
        if src:
            log(f"从 <video>.currentSrc 取到直链（{len(src)} 字符）")
    if not src:
        if not hits:
            log("!! 仍未拿到直链")
            await ws.close()
            return 4
        url = [u for mt, u in hits if "video" in mt] or [u for _, u in hits]
        src = url[-1]
        log(f"直链 {len(src)} 字符")
    await ws.close()
    os.makedirs(os.path.dirname(os.path.abspath(a.out)), exist_ok=True)
    import urllib.request
    hdr = {"Referer": "https://www.doubao.com/",
           "User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 "
                         "(KHTML, like Gecko) Chrome/155.0.0.0 Safari/537.36"}
    # 必须绕开系统代理：本机 127.0.0.1 与 CDN 直链走代理都会 10061/502（_cdp 里同一个坑）
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
    for t in range(6):
        try:
            req = urllib.request.Request(src, headers=hdr)
            with opener.open(req, timeout=180) as r2, open(a.out, "wb") as f:
                f.write(r2.read())
            log(f"✓ 下载 {os.path.getsize(a.out)/1048576:.2f} MB -> {a.out}")
            return 0
        except Exception as e:
            log(f"  下载失败（{e}）第 {t+1}/6，等 8s")
            await asyncio.sleep(8)
    # 2026-11-15：本机 urllib 直连 CDN 常报 WinError 10060（6 次全废、每条白等 3 分钟），
    # 但同一台机器的 curl 却能秒下（urllib 即使挂了 ProxyHandler({}) 也不走系统代理）。
    # 片子已经生成好了，绝不能因为下载器的问题判废 —— 切 curl 兜底。
    import subprocess
    try:
        rc = subprocess.call(["curl", "-sL", "--max-time", "180", "--retry", "3",
                              "--retry-all-errors", "-o", a.out, src])
        if rc == 0 and os.path.exists(a.out) and os.path.getsize(a.out) > 20000:
            log(f"✓ curl 兜底下载 {os.path.getsize(a.out) / 1048576:.2f} MB -> {a.out}")
            return 0
        log(f"!! curl 兜底失败 rc={rc}")
    except Exception as e:
        log(f"!! curl 兜底异常 {e}")
    return 5


if __name__ == "__main__":
    sys.exit(asyncio.run(main()))
