# -*- coding: utf-8 -*-
"""补下载：对着「已经生成好、但下载失败」的豆包会话，重新抓直链把片子捞回来。

背景（2026-11-16 实测）：豆包 CDN 有好几组节点（v11-vdl / v26-vdl / ...），
**v11-vdl.doubao.com 这组在本机连不通** —— urllib 报 WinError 10060、
curl 报 rc=7（failed to connect，不是超时也不是 403）。而同一时刻 v26-vdl 秒下。
所以「生成失败」其实常常只是「下不下来」，片子好好躺在会话里、额度也照扣。

补救顺序（三道，越往后越兜底）：
  1. urllib 直连（挂 ProxyHandler({}) 绕系统代理）
  2. curl（本机 curl 有时能过 urllib 过不去的墙）
  3. **浏览器内 fetch → base64 → 落盘**：Chrome 渲染进程自己能播这个视频就一定能 fetch，
     它走的网络栈（含代理/QUIC）和 Python/curl 不是一回事。这是 v11 节点的唯一解。

用法：
    py -3 _regrab.py --chat https://www.doubao.com/chat/38454103181158402 \
                     --out ../_inbox/蝙蝠/Walk.mp4
"""
import argparse
import asyncio
import base64
import os
import subprocess
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp


def log(*a):
    print(time.strftime("[%H:%M:%S]"), *a, flush=True)


COVER_JS = """(() => {
    const ms = [...document.querySelectorAll('[data-message-id]')];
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
})()"""

SRC_JS = """(() => {
    const v = [...document.querySelectorAll('video')]
        .map(x => x.currentSrc || x.src || '')
        .filter(u => u && /^https?:/.test(u));
    return v[v.length-1] || '';
})()"""


def try_python(url, out):
    import urllib.request
    hdr = {"Referer": "https://www.doubao.com/",
           "User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 "
                         "(KHTML, like Gecko) Chrome/157.0.0.0 Safari/537.36"}
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
    try:
        req = urllib.request.Request(url, headers=hdr)
        with opener.open(req, timeout=40) as r, open(out, "wb") as f:
            f.write(r.read())
        if os.path.getsize(out) > 20000:
            log(f"  ✓ urllib 下载 {os.path.getsize(out)/1048576:.2f} MB")
            return True
    except Exception as e:
        log(f"  urllib 失败 {type(e).__name__}: {str(e)[:80]}")
    return False


def try_curl(url, out):
    try:
        rc = subprocess.call(["curl", "-sL", "--max-time", "120", "--retry", "2",
                              "--retry-all-errors", "-o", out, url])
        if rc == 0 and os.path.exists(out) and os.path.getsize(out) > 20000:
            log(f"  ✓ curl 下载 {os.path.getsize(out)/1048576:.2f} MB")
            return True
        log(f"  curl 失败 rc={rc}")
    except Exception as e:
        log(f"  curl 异常 {e}")
    return False


async def try_browser(c, url, out):
    """浏览器内 fetch → base64。分段返回，避免单次 evaluate 返回值过大。"""
    expr = """(async () => {
        try {
            const r = await fetch(%s, {credentials: 'include'});
            if (!r.ok) return 'HTTP ' + r.status;
            const b = await r.arrayBuffer();
            const u8 = new Uint8Array(b);
            let s = '';
            const CH = 0x8000;
            for (let i = 0; i < u8.length; i += CH)
                s += String.fromCharCode.apply(null, u8.subarray(i, i + CH));
            return btoa(s);
        } catch (e) { return 'ERR ' + e; }
    })()""" % __import__("json").dumps(url)
    v = await c.js(expr, await_=True)
    if not isinstance(v, str) or not v or (v.startswith("HTTP ") or v.startswith("ERR ")):
        log(f"  浏览器 fetch 失败: {str(v)[:120]}")
        return False
    try:
        data = base64.b64decode(v)
    except Exception as e:
        log(f"  base64 解码失败 {e}")
        return False
    if len(data) < 20000:
        log(f"  浏览器 fetch 拿到 {len(data)} 字节，过小")
        return False
    with open(out, "wb") as f:
        f.write(data)
    log(f"  ✓ 浏览器内 fetch 下载 {len(data)/1048576:.2f} MB")
    return True


async def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--chat", required=True, help="会话 URL")
    ap.add_argument("--out", required=True)
    a = ap.parse_args()
    os.makedirs(os.path.dirname(os.path.abspath(a.out)), exist_ok=True)

    async with _cdp.CDP() as c:
        log(f"导航 {a.chat}")
        await c.nav(a.chat)
        await asyncio.sleep(6)
        for _ in range(15):
            if await c.js("!!document.querySelector('[data-message-id]')"):
                break
            await asyncio.sleep(2)
        await asyncio.sleep(2)

        xy = await c.js(COVER_JS)
        log(f"封面坐标 {xy}")
        if not xy:
            log("!! 找不到封面")
            return 4
        await c.click_at(xy[0], xy[1])
        src = ""
        for i in range(15):
            await asyncio.sleep(2)
            src = await c.js(SRC_JS) or ""
            if src:
                break
        if not src:
            await c.key("Escape", "Escape", 27)
            await asyncio.sleep(3)
            src = await c.js(SRC_JS) or ""
        if not src:
            log("!! 未取到直链")
            await c.shot(os.path.join(os.path.dirname(os.path.abspath(a.out)), "_regrab_fail.png"))
            return 4
        log(f"直链 {src[:100]}")
        with open(a.out + ".url", "w", encoding="utf-8") as f:
            f.write(src)

        if try_python(src, a.out):
            return 0
        if try_curl(src, a.out):
            return 0
        if await try_browser(c, src, a.out):
            return 0
    return 5


if __name__ == "__main__":
    sys.exit(asyncio.run(main()))
