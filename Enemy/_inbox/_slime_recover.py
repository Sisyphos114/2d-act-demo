# -*- coding: utf-8 -*-
"""
从**已生成**的豆包会话页取回视频（不重新生成、不重烧额度）。

为什么需要这个：
  Seedance 出片后，`_gen_ai.py` 的「⑨ 取直链」依赖页面里的 <video> 元素。
  实测（2026-11-06 史莱姆 Walk）出片后 DOM 里 video 数量是 0 ——
  播放器是懒加载的，而且脚本已经退出、Chrome 进程被连带杀掉，
  视频明明生成好了却取不回来。这个脚本负责：重开会话 → 唤醒播放器 → 抓直链 → 下载。

取直链的三条路（按可靠性排序）：
  1. <video> 的 currentSrc / src（最正）
  2. performance.getEntriesByType('resource') 里带 .mp4 的 URL（兜底，能捞到预加载）
  3. 结果卡片的 <img> 封面 —— 只是封面图，**不能当视频**，仅用于定位卡片

用法：
    E:/anaconda3/python.exe _slime_recover.py --url https://www.doubao.com/chat/xxx --out Enemy/_inbox/史莱姆/Walk.mp4
"""
import argparse
import asyncio
import os
import subprocess
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, HERE)
import _cdp
import _gen


def log(m):
    print(f"[{time.strftime('%H:%M:%S')}] {m}", flush=True)


E_VIDEO_SRC = """(() => {
    const vs = [...document.querySelectorAll('video')];
    const s = [];
    for (const v of vs) {
        const u = v.currentSrc || v.src || (v.querySelector('source') ? v.querySelector('source').src : '');
        if (u && /^https?:/.test(u)) s.push(u);
    }
    return s;
})()"""

E_RES_MP4 = """(() => {
    const out = [];
    for (const e of performance.getEntriesByType('resource')) {
        const n = e.name || '';
        if (/\\.mp4/i.test(n) || /video/i.test(n) && /doubao|byteimg|volc/i.test(n)) out.push(n);
    }
    return out.slice(-12);
})()"""

E_COVER = """(() => {
    const el = document.querySelector('[class*="play-icon-wrapper"]')
        || document.querySelector('[class*="video-player-wrapper"]')
        || document.querySelector('img[class*="cover"]');
    if (!el) return '';
    const b = el.getBoundingClientRect();
    if (!b.width || !b.height) return '';
    return [Math.round(b.x + b.width / 2), Math.round(b.y + b.height / 2)].join(',');
})()"""


async def run(a):
    async with _cdp.CDP() as c:
        log("当前页: " + c.cur)
        # ⚠️ 一律重新导航，不要在"就地"状态下取。
        # 实测（2026-11-06）：_gen_ai 取直链失败时页面已经被乱点过（点到了输入框区域），
        # 就地继续找 video 永远是 0 条；而**重新加载同一条会话页**后封面可点、video 立刻挂上 DOM。
        # 不传 --url 时就用当前页 URL 刷新自己。
        url = a.url or c.cur
        if url and "/chat/" in url:
            await c.send("Page.enable")
            await c.send("Page.navigate", url=url)
            log("已 (重新) 导航到会话页，等待加载")
            await asyncio.sleep(8)
        else:
            log("!! 当前页不是会话页，也没有给 --url，硬着头皮就地找")

        # 滚动到底，触发懒加载
        for _ in range(8):
            await c.js("window.scrollBy(0, 2500)")
            await asyncio.sleep(1)
        await asyncio.sleep(2)

        # 点一下播放器（懒加载的 video 通常在点击后才挂 DOM）
        for attempt in range(6):
            xy = await c.js(E_COVER)
            if xy:
                try:
                    x, y = [int(v) for v in str(xy).split(",")]
                    await c.click_at(x, y)
                    log(f"  点击封面 @ ({x},{y})，第 {attempt + 1} 次")
                except Exception as e:
                    log(f"  点击失败: {e}")
            await asyncio.sleep(3)

            srcs = await c.js(E_VIDEO_SRC)
            if srcs:
                log("  ✓ 拿到 <video> 直链（%d 条）" % len(srcs))
                size = await _gen.download(srcs[0], a.out)
                log("⑩ 下载完成 %.2f MB" % (size / 1024 / 1024))
                return "ok"

        # 兜底：performance 资源
        res = await c.js(E_RES_MP4)
        if res:
            log("  ﴾兜底﴿ 资源里找到 %d 条候选" % len(res))
            for u in res:
                try:
                    size = await _gen.download(u, a.out)
                    log("⑩ 下载完成 %.2f MB（%s）" % (size / 1024 / 1024, u[:80]))
                    return "ok"
                except Exception as e:
                    log("  这条不行: " + str(e)[:120])
        return "fail:no-url"


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--url", default="", help="会话页 URL；留空表示就地取当前页")
    ap.add_argument("--out", required=True)
    a = ap.parse_args()

    r = subprocess.run([sys.executable, os.path.join(ROOT, "Tools", "pipeline", "ensure_chrome.py"), "--minimized"])
    if r.returncode != 0:
        print("[recover] Chrome 起不来")
        return 1
    res = asyncio.run(run(a))
    print("RESULT:", res)
    return 0 if res == "ok" else 1


if __name__ == "__main__":
    sys.exit(main())
