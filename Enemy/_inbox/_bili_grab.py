# -*- coding: utf-8 -*-
"""从当前调试浏览器里「边播边抓」B 站视频流。

背景：yt-dlp 直连 B 站会被 567 反爬挡掉；页面里也没有 __playinfo__ 直链。
但只要在真实浏览器里播放，播放器必然会向后端请求 m4s 分片——把它抓下来即可。

用法：
  python _bili_grab.py --url "https://www.bilibili.com/video/BV1ZJeU6pESc/" \
      --outdir "_ref_bili" --wait 40
"""
import argparse
import asyncio
import json
import os
import subprocess
import sys
import urllib.request

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _cdp import CDP  # noqa: E402

UA = ("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 "
      "(KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36")


async def grab(url, seconds):
    cdp = CDP()
    await cdp.__aenter__()
    hits = []

    async def pump(stop_at):
        while True:
            left = stop_at - asyncio.get_event_loop().time()
            if left <= 0:
                return
            try:
                raw = await asyncio.wait_for(cdp.ws.recv(), timeout=min(2.0, left))
            except asyncio.TimeoutError:
                continue
            try:
                msg = json.loads(raw)
            except Exception:
                continue
            if msg.get("method") == "Network.requestWillBeSent":
                u = msg["params"]["request"]["url"]
                if "bilivideo" in u and (".m4s" in u or "m4s" in u):
                    hits.append(u)

    await cdp.send("Network.enable")
    await cdp.nav(url)
    await asyncio.sleep(6)
    # 静音 + 播放，逼播放器拉流
    await cdp.js("(() => {const v=document.querySelector('video');"
                 "if(v){v.muted=true;v.play();return 'play'}return 'no video'})()")
    t0 = asyncio.get_event_loop().time()
    await pump(t0 + seconds)
    await cdp.__aexit__(None, None, None)

    uniq = []
    for u in hits:
        if u not in uniq:
            uniq.append(u)
    print(f"captured {len(hits)} m4s requests, {len(uniq)} unique")
    for u in uniq[:12]:
        print("  ", u[:140])
    return uniq


def download(url, path):
    req = urllib.request.Request(url, headers={
        "User-Agent": UA,
        "Referer": "https://www.bilibili.com/",
        "Origin": "https://www.bilibili.com",
        "Range": "bytes=0-",
    })
    with urllib.request.urlopen(req, timeout=60) as r, open(path, "wb") as f:
        while True:
            chunk = r.read(1 << 16)
            if not chunk:
                break
            f.write(chunk)
    return os.path.getsize(path)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--url", required=True)
    ap.add_argument("--outdir", default="_ref_bili")
    ap.add_argument("--wait", type=int, default=40)
    a = ap.parse_args()

    os.makedirs(a.outdir, exist_ok=True)
    urls = asyncio.run(grab(a.url, a.wait))
    if not urls:
        print("没抓到 m4s，可能是没自动播放或被墙")
        return

    # 视频流通常比音频流大且先请求；按路径里的 -1- / -2- 区分（B 站习惯：-1-=视频 -2-=音频）
    video = next((u for u in urls if "30280" in u or "30216" in u), None)
    audio = None
    # 用体积判断更稳：下载两个候选再看
    cand = urls[:6]
    got = []
    for i, u in enumerate(cand):
        p = os.path.join(a.outdir, f"seg{i}.m4s")
        try:
            n = download(u, p)
            got.append((n, u, p))
            print(f"  seg{i} {n/1e6:.2f}MB")
        except Exception as e:
            print(f"  seg{i} fail {e}")
    got.sort(reverse=True)
    if not got:
        return
    vsize, vurl, vpath = got[0]
    apath = None
    for n, u, p in got[1:]:
        if n < vsize * 0.5:           # 音频流远小于视频流
            apath = p
            break
    out = os.path.join(a.outdir, "bili.mp4")
    if apath:
        subprocess.run(["ffmpeg", "-y", "-v", "error", "-i", vpath, "-i", apath,
                        "-c", "copy", out], check=False)
    else:
        subprocess.run(["ffmpeg", "-y", "-v", "error", "-i", vpath, "-c", "copy", out], check=False)
    print("->", out, os.path.getsize(out) if os.path.exists(out) else "MISSING")


if __name__ == "__main__":
    main()
