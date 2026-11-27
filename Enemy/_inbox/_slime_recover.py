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


def md5_of(path):
    import hashlib
    h = hashlib.md5()
    with open(path, "rb") as f:
        for blk in iter(lambda: f.read(1 << 20), b""):
            h.update(blk)
    return h.hexdigest()


def dup_target(path):
    """同一角色目录里已经有 md5 完全相同的 mp4 → 说明这是上一条 job 的片子。

    2026-11-28 事故：机甲 MissileFire.mp4 与 MatrixCharge.mp4 md5 相同
    （c4b10ffd75b152caa60bb101c8214dba），MatrixCharge 的兜底取回抓到的是
    MissileFire 的会话页。两条都是 4s / 1:1，probe_video 的时长画幅校验拦不住，
    必须靠「同目录已有同 md5」这条判据。
    """
    me = os.path.abspath(path)
    d = os.path.dirname(me)
    if not os.path.isdir(d):
        return None
    h = md5_of(me)
    for n in sorted(os.listdir(d)):
        if not n.lower().endswith(".mp4"):
            continue
        p = os.path.join(d, n)
        if os.path.abspath(p) == me:
            continue
        try:
            if md5_of(p) == h:
                return n
        except Exception:
            continue
    return None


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
    // 取**最后一张**视频封面 = 会话里最新的一条。
    // 2026-11-28：原来用 document.querySelector 取第一条，等于永远点最老的那张卡片，
    // 会话里有多条视频时必然抓错（机甲 MissileFire / MatrixCharge 串台事故）。
    const els = [...document.querySelectorAll('[class*="play-icon-wrapper"], [class*="video-player-wrapper"], img[class*="cover"]')];
    for (let i = els.length - 1; i >= 0; i--) {
        const b = els[i].getBoundingClientRect();
        if (b.width > 8 && b.height > 8) {
            return [Math.round(b.x + b.width / 2), Math.round(b.y + b.height / 2)].join(',');
        }
    }
    return '';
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
                for i, u in enumerate(srcs):
                    log("    [%d] %s" % (i, u[:110]))
                pick = srcs[a.index] if -len(srcs) <= a.index < len(srcs) else srcs[-1]
                log("  → 取索引 %d（共 %d 条）" % (srcs.index(pick), len(srcs)))
                size = await _gen.download(pick, a.out)
                log("⑩ 下载完成 %.2f MB" % (size / 1024 / 1024))
                dup = dup_target(a.out)
                if dup:
                    # 不删、改后缀：目标路径必须保持不存在，batch 才会判这条 job 失败，
                    # 而不是把上一条的片子当成新片接进流水线。
                    bad = a.out + ".dup"
                    try:
                        if os.path.exists(bad):
                            os.remove(bad)
                        os.rename(a.out, bad)
                    except Exception as e:
                        log("  改后缀失败: %s" % e)
                    log("!! 抓到的是重复片子（与 %s 同 md5），已改名为 %s" % (dup, os.path.basename(bad)))
                    return "fail:dup(%s)" % dup
                return "ok"

        # 兜底：performance 资源
        res = await c.js(E_RES_MP4)
        if res:
            log("  ﴾兜底﴿ 资源里找到 %d 条候选" % len(res))
            for u in res:
                try:
                    size = await _gen.download(u, a.out)
                    log("⑩ 下载完成 %.2f MB（%s）" % (size / 1024 / 1024, u[:80]))
                    dup = dup_target(a.out)
                    if dup:
                        bad = a.out + ".dup"
                        try:
                            if os.path.exists(bad):
                                os.remove(bad)
                            os.rename(a.out, bad)
                        except Exception as e:
                            log("  改后缀失败: %s" % e)
                        log("!! 兜底抓到的也是重复片子（与 %s 同 md5）" % dup)
                        return "fail:dup(%s)" % dup
                    return "ok"
                except Exception as e:
                    log("  这条不行: " + str(e)[:120])
        return "fail:no-url"


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--url", default="", help="会话页 URL；留空表示就地取当前页")
    ap.add_argument("--out", required=True)
    ap.add_argument("--index", type=int, default=-1,
                    help="取第几条 <video>；默认 -1 = 最新一条（原来固定 srcs[0]，会抓最老的）")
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
