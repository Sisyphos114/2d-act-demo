# -*- coding: utf-8 -*-
"""
补救：会话里视频已经生成但取直链阶段崩了（Runtime.evaluate 对象链过长）。
直接在**当前会话页**找 <video> 的 CDN 直链并下载，不重新生成、不耗额度。

用法：
    E:/anaconda3/python.exe _recover_video.py --out "Enemy/_inbox/哥布林/Walk.mp4"
"""
import argparse
import asyncio
import os
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp
import _gen


def log(m):
    print(f"[{time.strftime('%H:%M:%S')}] {m}", flush=True)


async def run(a):
    async with _cdp.CDP() as c:
        log(f"当前页: {c.cur}")
        # 滚到底，让结果区的 <video> 进入 DOM（懒加载坑 #6）
        for _ in range(6):
            await c.js("window.scrollBy(0, 2000)")
            await asyncio.sleep(1)
        n = await c.js("document.querySelectorAll('video').length")
        log(f"video 元素数: {n}")

        # 点一下播放器触发懒加载
        try:
            xy = await c.center_of(_gen.E_PLAYER)
            if xy:
                await c.js(f"{_gen.E_PLAYER}.scrollIntoView({{block:'center'}})")
                await asyncio.sleep(1)
                xy = await c.center_of(_gen.E_PLAYER)
                if xy:
                    await c.send("Page.bringToFront")
                    await c.click_at(*xy)
                    log(f"点击播放器 @ {xy}")
        except Exception as e:
            log(f"点播放器失败（不致命）: {e}")
        await asyncio.sleep(4)

        url = await _gen.wait_video_src(c, tries=10, gap=3)
        if not url:
            # 兜底：直接列所有 video 的 src
            allsrc = await c.js("[...document.querySelectorAll('video')].map(x=>x.currentSrc||x.src||'')")
            log(f"全部 video src: {allsrc}")
            return "fail:no-url"
        size = await _gen.download(url, a.out)
        log(f"下载完成 {a.out} ({size/1024/1024:.2f} MB)")
        return "ok"


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", required=True)
    a = ap.parse_args()
    res = asyncio.run(run(a))
    print("RESULT:", res)
    sys.exit(0 if res == "ok" else 1)


if __name__ == "__main__":
    main()
