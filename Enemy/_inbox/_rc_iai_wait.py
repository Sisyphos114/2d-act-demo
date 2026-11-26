# -*- coding: utf-8 -*-
"""续等出片（前一次 wait 超时后接续）：回到本会话 → 等「生成好了」→ 点播放器取直链 → 下载。"""
import argparse
import asyncio
import json
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp
import _gen
import _gen_ai as G

ROOT = r"E:\Unity\Project\2D ACT Demo"
TAG = "rc_iai"
PROMPT = os.path.join(ROOT, r"Enemy\_inbox\prompts\w1_rc_ibaraslash_v2.txt")


async def main(conv, out, waits):
    snippet = json.dumps(open(PROMPT, encoding="utf-8").read().strip()[:24])
    async with _cdp.CDP() as c:
        href = await c.js("location.href") or ""
        G.log(f"当前页 {href}")
        if conv and not href.startswith(conv):
            G.log(f"导航回本会话 {conv}")
            await c.nav(conv)
            await asyncio.sleep(8)
            await c.keep_alive()
        G.log("⑧ 续等出片")
        st = await _gen.wait_video_done(c, waits, gap=15)
        await c.shot(os.path.join(G.SHOTS, f"{TAG}_done2.png"))
        G.log(f"  等待结果 {st}")
        if st != "done":
            return f"fail:{st}"
        if not await c.js(f"document.body.innerText.includes({snippet})"):
            G.log("  ⚠ 会话里不含该 prompt 片段")
            return "fail:wrong-conversation"
        try:
            xy = await c.js("""(() => {
                const el = document.querySelector('[class*="play-icon-wrapper"]')
                    || document.querySelector('[class*="video-player-wrapper"]')
                    || document.querySelector('img[class*="cover"]');
                if (!el) return null;
                const b = el.getBoundingClientRect();
                if (b.width === 0 || b.height === 0) return null;
                return [Math.round(b.x + b.width / 2), Math.round(b.y + b.height / 2)];
            })()""")
            if xy:
                await c.js("window.scrollTo(0,0)")
                await asyncio.sleep(1)
                await c.send("Page.bringToFront")
                await c.click_at(*xy)
                G.log(f"  点击播放器 @ {xy}")
                await asyncio.sleep(5)
        except Exception as e:
            G.log(f"  播放器点击异常: {e}")
        url = await _gen.wait_video_src(c)
        if not url:
            return "fail:no-url"
        size = await _gen.download(url, out)
        G.log(f"⑩ 下载完成 {out} ({size/1024/1024:.2f} MB)")
        G.log(f"  直链 {url[:120]}")
        os.makedirs(os.path.join(ROOT, r"Enemy\_inbox\_urls"), exist_ok=True)
        open(os.path.join(ROOT, r"Enemy\_inbox\_urls", TAG + ".txt"), "w",
             encoding="utf-8").write(url)
        return "ok"


if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    ap.add_argument("--conv", default="https://www.doubao.com/chat/38454491974714882")
    ap.add_argument("--out", required=True)
    ap.add_argument("--waits", type=int, default=80)
    p = ap.parse_args()
    print(asyncio.run(main(p.conv, p.out, p.waits)))
