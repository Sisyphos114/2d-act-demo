# -*- coding: utf-8 -*-
"""在页面内把视频拉成 Blob 再触发浏览器下载（绕过 CDN 的 Referer/Cookie 反爬）。

用法：
  python _bili_dl.py --outdir "E:/.../_ref_bili"
依赖：调试 Chrome 已停在 B 站视频页，window.__pu 里已有 playurl 结果。
"""
import argparse
import asyncio
import os
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _cdp import CDP  # noqa: E402

FETCH = r"""
(() => {
  window.__blobState = 'fetching';
  const url = window.__pu && window.__pu.data && window.__pu.data.durl[0].url;
  if (!url) { window.__blobState = 'no-url'; return 'no-url'; }
  fetch(url, {credentials: 'include'}).then(r => {
    window.__blobState = 'progress:' + r.status;
    return r.blob();
  }).then(b => {
    const a = document.createElement('a');
    a.href = URL.createObjectURL(b);
    a.download = 'bili_ref.mp4';
    document.body.appendChild(a);
    a.click();
    window.__blobState = 'clicked:' + b.size;
  }).catch(e => { window.__blobState = 'err:' + String(e); });
  return 'fired';
})()
"""


async def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--outdir", required=True)
    ap.add_argument("--timeout", type=int, default=180)
    a = ap.parse_args()
    outdir = os.path.abspath(a.outdir)
    os.makedirs(outdir, exist_ok=True)

    async with CDP() as c:
        await c.set_download_dir(outdir)
        print(await c.js(FETCH), flush=True)
        t0 = time.time()
        last = None
        while time.time() - t0 < a.timeout:
            await asyncio.sleep(3)
            st = await c.js("window.__blobState")
            if st != last:
                print("  state:", st, flush=True)
                last = st
            files = [f for f in os.listdir(outdir) if f.lower().endswith(".mp4")]
            if files and st and str(st).startswith("clicked"):
                done = [f for f in files if os.path.getsize(os.path.join(outdir, f)) > 1 << 20]
                if done and not any(f.endswith(".crdownload") for f in os.listdir(outdir)):
                    print("  got:", done, flush=True)
                    break
        for f in sorted(os.listdir(outdir)):
            p = os.path.join(outdir, f)
            print(f"  {f}  {os.path.getsize(p)}")


if __name__ == "__main__":
    asyncio.run(main())
