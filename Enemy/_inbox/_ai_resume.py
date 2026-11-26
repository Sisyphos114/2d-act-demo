# -*- coding: utf-8 -*-
"""补确认已挂着的「视频生成参数确认」卡，然后等出片并下载。

用途（2026-11-15 事故之后）：
    batch.py 走完整链路时，如果确认卡回得太慢（实测 9 分钟）会错过二次确认，
    片子根本没开始生成；但卡还留在会话里。这个脚本回去补一句确认，把这条
    已经付过「提交」的片子捡回来，不重发 prompt、不重新上传参考图。

用法：
    python _ai_resume.py --conv <会话URL> --out <mp4> --sec 4 --waits 120 --tag xxx
"""
import argparse
import asyncio
import json
import os
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp
import _gen
import _gen_ai

SHOTS = _gen_ai.SHOTS
LOG = []


def log(m):
    line = f"[{time.strftime('%H:%M:%S')}] {m}"
    print(line, flush=True)
    LOG.append(line)


async def main(a):
    async with _cdp.CDP() as c:
        href = await c.js("location.href") or ""
        conv = a.conv.split("?")[0]
        if not href.startswith(conv):
            log(f"导航到目标会话 {conv}")
            await c.send("Page.navigate", url=conv)
            for _ in range(20):
                await asyncio.sleep(2)
                if await c.js("!!document.querySelector('[contenteditable=true]')"):
                    break
            await c.keep_alive()
            await asyncio.sleep(3)

        t = await c.js("document.body.innerText") or ""
        has_card = "确认后我再开始生成视频" in t
        log(f"含确认卡 = {has_card}｜含『生成好了』= {'生成好了' in t}")
        if not has_card and "生成好了" not in t:
            log("!! 会话里既没有确认卡也没有已出片，退出（需要重跑整条链路）")
            return "fail:no-card"

        snippet = json.dumps(a.snippet)

        # 补确认（最多 3 次；豆包可能又回一张卡）
        for k in range(3):
            t = await c.js("document.body.innerText") or ""
            if "确认后我再开始生成视频" not in t:
                log(f"  第 {k+1} 轮：页面上已无确认卡，跳过")
                break
            log(f"⑦ 补发确认（第 {k+1} 次）")
            if not await _gen_ai.type_verified(c, "参数正确，开始生成", "确认语"):
                return "fail:confirm-not-typed"
            if not await _gen_ai.send_checked(c, "确认语发送"):
                return "fail:confirm-not-sent"
            await c.shot(os.path.join(SHOTS, f"{a.tag}_resume_sent{k+1}.png"))
            await asyncio.sleep(10)

        log("⑧ 等待出片")
        done = False
        for i in range(a.waits):
            await asyncio.sleep(15)
            t = await c.js("document.body.innerText") or ""
            # 又冒出新卡 → 再补一次确认
            if "确认后我再开始生成视频" in t:
                log("  ↻ 又出现确认卡，补发确认")
                if await _gen_ai.type_verified(c, "参数正确，开始生成", "确认语"):
                    await _gen_ai.send_checked(c, "确认语再发")
                continue
            q = await _gen.quota_exhausted(c)
            if q:
                log(f"  ✗ 闸门命中：{q}")
                return q
            if "生成好了" in t and await c.js(f"document.body.innerText.includes({snippet})"):
                log(f"  ✓ 出片（第 {i+1} 次轮询）")
                done = True
                break
            if (i + 1) % 4 == 0:
                log(f"  … 等待中 {int((i+1)*15)}s / {int(a.waits*15)}s")
            if (i + 1) % 8 == 0:
                try:
                    await c.send("Page.reload", ignoreCache=False)
                    await asyncio.sleep(12)
                    await c.keep_alive()
                except Exception as e:
                    log(f"  刷新异常（忽略）: {str(e)[:60]}")
        if not done:
            await c.shot(os.path.join(SHOTS, f"{a.tag}_resume_timeout.png"))
            return "fail:timeout"

        await c.shot(os.path.join(SHOTS, f"{a.tag}_resume_done.png"))

        log("⑨ 取直链")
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
                log(f"  点击播放器 @ {xy}")
                await asyncio.sleep(5)
        except Exception as e:
            log(f"  播放器点击异常（继续试直链）: {e}")

        url = await _gen.wait_video_src(c)
        if not url:
            return "fail:no-url"
        size = await _gen.download(url, a.out)
        log(f"⑩ 下载完成 {a.out} ({size/1024/1024:.2f} MB)")
        bad = _gen_ai.probe_video(a.out, a.sec)
        if bad:
            log(f"  ✗ 片子不合格：{bad}")
            os.replace(a.out, a.out.replace(".mp4", ".rejected.mp4"))
            return f"fail:bad-video({bad})"
        return "ok"


if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    ap.add_argument("--conv", required=True, help="会话 URL")
    ap.add_argument("--out", required=True)
    ap.add_argument("--sec", type=int, default=4)
    ap.add_argument("--waits", type=int, default=120)
    ap.add_argument("--tag", default="resume")
    ap.add_argument("--snippet", default="生成一段 4 秒的像素风格",
                    help="用来确认『生成好了』属于本条 prompt 的前缀片段")
    a = ap.parse_args()
    res = asyncio.run(main(a))
    print("RESULT:", res)
    os.makedirs(SHOTS, exist_ok=True)
    open(os.path.join(SHOTS, f"{a.tag}_RESUME_LOG.txt"), "w",
         encoding="utf-8").write("\n".join(LOG))
    sys.exit(0 if res == "ok" else 1)
