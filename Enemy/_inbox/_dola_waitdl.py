# -*- coding: utf-8 -*-
"""等 Dola 出片 → 取直链 → 下载 mp4。用于「已经手工发出去」的那一条。

用法：python _dola_waitdl.py --action Landing --outdir _outbox_dola/武士/Landing [--timeout 900]
"""
import argparse
import asyncio
import json
import os
import sys
import time
import urllib.request

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _cdp import CDP

BASE = os.path.dirname(os.path.abspath(__file__))
SHOTS = os.path.join(BASE, "_shots")
GATE_WORDS = ["额度已用完", "今日免费额度已用完", "额度不足", "升级会员", "升级正式",
              "不可用于创作", "生成失败", "内容不合规", "审核未通过"]
DONE_WORDS = ["你的视频生成好了", "视频生成好了", "生成完成"]


async def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--action", required=True)
    ap.add_argument("--outdir", required=True)
    ap.add_argument("--timeout", type=int, default=900)
    a = ap.parse_args()
    outdir = a.outdir if os.path.isabs(a.outdir) else os.path.join(BASE, a.outdir)
    os.makedirs(outdir, exist_ok=True)
    os.makedirs(SHOTS, exist_ok=True)

    async with CDP() as c:
        deadline = time.time() + a.timeout
        beat = 0
        state = "waiting"
        while time.time() < deadline:
            beat += 1
            body = await c.js("document.body.innerText")
            tail = (body or "")[-900:]
            gate = [w for w in GATE_WORDS if w in tail]
            done = [w for w in DONE_WORDS if w in tail]
            print(f"[{beat}] done={done} gate={gate}", flush=True)
            if gate and not done:
                state = "gated"
                await c.shot(os.path.join(SHOTS, f"dola_{a.action}_gate.png"))
                print("GATE:", gate, flush=True)
                break
            if done:
                state = "done"
                break
            await asyncio.sleep(12)

        if state != "done":
            raise SystemExit(f"未完成：state={state}")

        await asyncio.sleep(2)
        info = await c.js(r"""(() => {
            const v = document.querySelectorAll('video');
            const imgs = [...document.querySelectorAll('img')].filter(i => (i.src||'').includes('flow-image-sign'));
            const im = imgs[imgs.length - 1];
            let rect = null;
            if (im) { const r = im.getBoundingClientRect(); rect = [Math.round(r.x+r.width/2), Math.round(r.y+r.height/2)]; }
            return {hasVideo: v.length>0, src: v.length ? (v[v.length-1].currentSrc || v[v.length-1].src) : null, rect};
        })()""")
        print("card:", {k: (v[:80] if isinstance(v, str) else v) for k, v in info.items()}, flush=True)
        if not info.get("hasVideo") and info.get("rect"):
            await c.click_at(*info["rect"])
            await asyncio.sleep(4)
            info = await c.js(r"""(() => {
                const v = document.querySelectorAll('video');
                return {hasVideo: v.length>0, src: v.length ? (v[v.length-1].currentSrc || v[v.length-1].src) : null};
            })()""")
            print("after click:", {k: (v[:80] if isinstance(v, str) else v) for k, v in info.items()}, flush=True)
        if not info.get("hasVideo") or not info.get("src"):
            await c.shot(os.path.join(SHOTS, f"dola_{a.action}_novideo.png"))
            raise SystemExit("没拿到 video 直链")

        url = info["src"]
        mp4 = os.path.join(outdir, "dola_raw.mp4")
        req = urllib.request.Request(url, headers={
            "User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 "
                          "(KHTML, like Gecko) Chrome/157.0.0.0 Safari/537.36",
            "Referer": "https://www.dola.com/", "Accept": "*/*"})
        opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
        with opener.open(req, timeout=180) as r, open(mp4, "wb") as f:
            while True:
                chunk = r.read(1 << 16)
                if not chunk:
                    break
                f.write(chunk)
        log = {"action": a.action, "mp4": mp4, "bytes": os.path.getsize(mp4),
               "url": url, "at": time.strftime("%Y-%m-%d %H:%M:%S")}
        json.dump(log, open(os.path.join(outdir, "_gen_log.json"), "w", encoding="utf-8"),
                  ensure_ascii=False, indent=1)
        print("saved", mp4, log["bytes"], "bytes", flush=True)


asyncio.run(main())
