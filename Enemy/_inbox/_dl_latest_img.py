# -*- coding: utf-8 -*-
"""把当前会话里「刚生成的那张图」下载下来。

要点（2026-11-16）：
  * 成品图在 `p11-flow-imagex-sign.byteimg.com`，页面上只显示 235px 缩略。
    同一张图有多个 tplv 变体：`cgen_lwm3` 是**全尺寸生成图**、`cthumb_lwm3` 是缩略、
    `rc/icon/...` 是界面小图标 —— 只认 cgen。
  * 该域名**不允许跨域 fetch**（`TypeError: Failed to fetch`），
    所以不能用「浏览器内 fetch 转 base64」那招，必须走 urllib/curl 直连。
  * 页面上还有一张 200×200 的 blob 图，那是上传的参考图预览（在会话顶部），别抓错。

用法：
    py -3 _dl_latest_img.py --out xx.png [--all]
"""
import argparse
import os
import sys
import urllib.request

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp
import asyncio


GET_SRCS_JS = r"""(() => [...document.querySelectorAll('img')]
    .map(i => ({s: i.currentSrc || i.src || '', b: i.getBoundingClientRect()}))
    .filter(o => /p11-flow-imagex/.test(o.s) && o.b.y > 250)
    .map(o => o.s))()"""


def download(url, out):
    hdr = {"Referer": "https://www.doubao.com/",
           "User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 "
                         "(KHTML, like Gecko) Chrome/157.0.0.0 Safari/537.36"}
    op = urllib.request.build_opener(urllib.request.ProxyHandler({}))
    try:
        req = urllib.request.Request(url, headers=hdr)
        with op.open(req, timeout=60) as r:
            data = r.read()
        if len(data) < 5000:
            return 0
        with open(out, "wb") as f:
            f.write(data)
        return len(data)
    except Exception as e:
        print(f"  FAIL {type(e).__name__}: {str(e)[:70]}")
        return 0


async def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", required=True)
    a = ap.parse_args()
    os.makedirs(os.path.dirname(os.path.abspath(a.out)), exist_ok=True)

    async with _cdp.CDP() as c:
        srcs = await c.js(GET_SRCS_JS) or []
        cgen = [s for s in srcs if "cgen" in s]
        print(f"候选 {len(srcs)}，cgen {len(cgen)}")
        if not cgen:
            print("!! 没有 cgen 图")
            return 4
        n = download(cgen[-1], a.out)
        if not n:
            print("!! 下载失败")
            return 5
        print(f"✓ {n/1024:.0f} KB -> {a.out}")
        return 0


if __name__ == "__main__":
    sys.exit(asyncio.run(main()))
