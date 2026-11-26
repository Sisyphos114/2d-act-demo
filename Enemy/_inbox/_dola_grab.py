# -*- coding: utf-8 -*-
"""从 Dola 会话里抓「新生成的那一条」视频：遍历所有视频卡片 → 逐条下载 → 哈希查重取新的。

三次踩坑记录（都踩过）：
  1) 直接取 document.querySelectorAll('video') 的最后一个 → 拿到上一条的（旧播放器一直挂着）；
  2) 只看「最后一条 data-message-id」→ 新消息播放器还没重挂时仍指向旧视频；
  3) data-message-id 的 DOM 顺序既不等于时间顺序也不等于视觉顺序（刷新后第一条反而是最新回复）。
所以改成：不猜顺序，把所有卡片的直链都拿一遍，逐个真下载算 sha256，取「不在已知哈希里」的那条。

用法：python _dola_grab.py --action LightB --outdir _outbox_dola/武士/LightB
"""
import argparse
import asyncio
import glob
import hashlib
import json
import os
import sys
import time
import urllib.request

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _cdp import CDP

BASE = os.path.dirname(os.path.abspath(__file__))
SHOTS = os.path.join(BASE, "_shots")

POSTERS = r"""
(() => {
  const seen = new Set(), out = [];
  [...document.querySelectorAll('img[src*="flow-image-sign"]')].forEach(im => {
    if (seen.has(im.src)) return;
    const r = im.getBoundingClientRect();
    if (r.width < 40 || r.height < 40) return;
    seen.add(im.src);
    out.push({src: im.src, rect: [Math.round(r.x + r.width/2), Math.round(r.y + r.height/2)]});
  });
  const vids = [];
  [...document.querySelectorAll('video')].forEach(v => {
    const s = v.currentSrc || v.src;
    if (s) vids.push(s);
  });
  return {posters: out, videos: vids};
})()
"""

PANEL_VIDEO = r"""
(() => {
  const vs = [...document.querySelectorAll('video')].filter(v => v.currentSrc || v.src);
  if (!vs.length) return null;
  vs.sort((a, b) => b.getBoundingClientRect().y - a.getBoundingClientRect().y);
  return vs[0].currentSrc || vs[0].src;
})()
"""


def sha256(p):
    h = hashlib.sha256()
    with open(p, "rb") as f:
        for b in iter(lambda: f.read(1 << 20), b""):
            h.update(b)
    return h.hexdigest()


def known_hashes(outdir):
    """已知成品哈希表。

    2026-11-12 修：原来只扫「同角色兄弟目录」（sib = outdir 的上一级），
    结果跨角色重复的视频（新对话没建成、在同一条会话里又出了一条）
    抓到的还是上一条的 mp4，哈希去重完全失效 —— 现在扫全部 _outbox_dola 与 _outbox。
    """
    me = os.path.abspath(os.path.join(outdir, "dola_raw.mp4"))
    out = {}
    roots = [os.path.join(BASE, "_outbox_dola"), os.path.join(BASE, "_outbox")]
    for root in roots:
        for p in glob.glob(os.path.join(root, "**", "dola_raw.mp4"), recursive=True):
            if os.path.abspath(p) == me:
                continue
            out[sha256(p)] = p
    return out


def download(src, dest):
    req = urllib.request.Request(src, headers={
        "User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 "
                      "(KHTML, like Gecko) Chrome/157.0.0.0 Safari/537.36",
        "Referer": "https://www.dola.com/", "Accept": "*/*"})
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
    with opener.open(req, timeout=180) as r, open(dest, "wb") as f:
        while True:
            chunk = r.read(1 << 16)
            if not chunk:
                break
            f.write(chunk)
    return os.path.getsize(dest)


async def esc(c):
    for t in ("keyDown", "keyUp"):
        await c.send("Input.dispatchKeyEvent", type=t, key="Escape", code="Escape",
                     windowsVirtualKeyCode=27, nativeVirtualKeyCode=27)
    await asyncio.sleep(1)


async def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--action", required=True)
    ap.add_argument("--outdir", required=True)
    a = ap.parse_args()
    outdir = a.outdir if os.path.isabs(a.outdir) else os.path.join(BASE, a.outdir)
    os.makedirs(outdir, exist_ok=True)
    tmp = os.path.join(outdir, "_cand.mp4")

    async with CDP() as c:
        await c.js("window.scrollTo(0, document.body.scrollHeight)")
        await asyncio.sleep(1)
        inv = await c.js(POSTERS)
        print(f"posters={len(inv['posters'])} videos={len(inv['videos'])}", flush=True)

        known = known_hashes(outdir)
        print("known hashes:", len(known), flush=True)

        cands = list(inv["videos"])
        # 点开每个封面，拿它对应的播放器直链（必须先 scrollIntoView，否则坐标在可视区外点空）
        # 2026-11-12 修：原来按下标去重新查 `img[src*=flow-image-sign]`，两次查询的集合不一样
        # （小头像也被算进去），下标错位 → 点到可视区外的 20x20 图标，永远拿不到播放器。
        # 改成用 src 精确定位同一个元素。
        for idx, p in enumerate(inv["posters"]):
            src_key = json.dumps(p["src"])
            await c.js("(() => {const s=%s; const im=[...document.querySelectorAll"
                       "('img[src*=\"flow-image-sign\"]')].find(x=>x.src===s);"
                       "if(im) im.scrollIntoView({block:'center'}); return !!im;})()" % src_key)
            await asyncio.sleep(0.8)
            rect = await c.js("(() => {const s=%s; const im=[...document.querySelectorAll"
                              "('img[src*=\"flow-image-sign\"]')].find(x=>x.src===s);"
                              "if(!im) return null; const r=im.getBoundingClientRect();"
                              "return [Math.round(r.x+r.width/2), Math.round(r.y+r.height/2),"
                              "Math.round(r.width), Math.round(r.height)];})()" % src_key)
            print(f"  poster[{idx}] rect={rect}", flush=True)
            if not rect:
                continue
            await c.click_at(rect[0], rect[1])
            src = None
            for _ in range(10):
                await asyncio.sleep(2)
                src = await c.js(PANEL_VIDEO)
                if src:
                    break
            print("  poster ->", (src or "none")[:60], flush=True)
            if src:
                cands.append(src)
            await esc(c)

        seen = set()
        uniq = []
        for s in cands:
            key = s.split("?")[0]
            if key in seen:
                continue
            seen.add(key)
            uniq.append(s)
        print("unique candidate urls:", len(uniq), flush=True)

        accepted = None
        for i, s in enumerate(uniq):
            try:
                size = download(s, tmp)
            except Exception as e:
                print(f"  dl[{i}] fail: {e}", flush=True)
                continue
            h = sha256(tmp)
            dup = h in known
            print(f"  dl[{i}] {size}B sha={h[:12]} {'DUP' if dup else 'NEW'}", flush=True)
            if not dup:
                accepted = (s, size, h)
                break

        if not accepted:
            await c.shot(os.path.join(SHOTS, f"dola_{a.action}_grab_fail.png"))
            raise SystemExit("所有候选都与已知哈希相同 / 没下到（未拿到新文件）")

        src, size, h = accepted
        mp4 = os.path.join(outdir, "dola_raw.mp4")
        os.replace(tmp, mp4)
        json.dump({"action": a.action, "mp4": mp4, "bytes": size, "sha256": h, "url": src,
                   "at": time.strftime("%Y-%m-%d %H:%M:%S")},
                  open(os.path.join(outdir, "_gen_log.json"), "w", encoding="utf-8"),
                  ensure_ascii=False, indent=1)
        print("ACCEPTED %s %d bytes sha=%s" % (a.action, size, h[:16]), flush=True)


asyncio.run(main())
