# -*- coding: utf-8 -*-
"""拔刀斩 —— 发送 + 等片 + 下载（参考图与 prompt 已就位时执行）。"""
import argparse
import asyncio
import os
import sys
import types

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp
import _gen
import _gen_ai as G

ROOT = r"E:\Unity\Project\2D ACT Demo"
TAG = "rc_iai"
SEC = 4


async def main(out, sec, waits):
    a = types.SimpleNamespace(paid_credits=False, tag=TAG, sec=sec, out=out, url_out="")
    prompt_text = open(os.path.join(ROOT, r"Enemy\_inbox\prompts\w1_rc_ibaraslash_v2.txt"),
                       encoding="utf-8").read().strip()
    a.prompt_text = prompt_text
    gate = {}
    async with _cdp.CDP() as c:
        href = await c.js("location.href") or ""
        G.log(f"当前页 {href}")
        if "/chat/create-image" not in href:
            return "fail:left-crate-page"
        n = await G.visible_composer_len(c)
        G.log(f"输入框字数 {n}（目标 {len(prompt_text)}）")
        if n < len(prompt_text) * 0.95:
            return "fail:prompt-gone"
        if not await G.chip_seconds_ok(c, sec):
            # 落地页布局下 chip_seconds_ok 读不到（它只认底部区域），不算致命
            G.log("  chip 复核跳过（落地页布局）")

        G.log("⑥ 发送")
        if not await G.send_checked(c, "prompt 发送"):
            await c.shot(os.path.join(G.SHOTS, f"{TAG}_sendfail.png"))
            return "fail:send-not-effective"
        await c.shot(os.path.join(G.SHOTS, f"{TAG}_sent1.png"))

        g = await G.paid_gate(c, a, "sent1", gate)
        if g:
            return g

        need_confirm = False
        conv_url = ""
        for _ in range(40):
            await asyncio.sleep(15)
            href = await c.js("location.href") or ""
            if "/chat/" in href and not conv_url:
                conv_url = href.split("?")[0]
                G.log(f"  本会话 {conv_url}")
            t = await c.js("document.body.innerText") or ""
            if "确认后我再开始生成视频" in t:
                need_confirm = True
                break
            if "生成好了" in t or any(k in t for k in ("预计等待", "生成中", "排队中", "生成视频中")):
                G.log("  未出确认卡，已进入生成队列")
                break
        else:
            G.log("  !! 10 分钟既没确认卡也没进队列")

        if not conv_url:
            href = await c.js("location.href") or ""
            if "/chat/" in href:
                conv_url = href.split("?")[0]

        if need_confirm:
            card = await _gen.card_seconds(c)
            G.log(f"  确认卡时长 = {card or '?'}s")
            if card and int(card) != sec:
                return f"fail:wrong-seconds({card})"
            for k in range(3):
                if not await G.type_verified(c, "参数正确，开始生成", "确认语"):
                    return "fail:confirm-not-typed"
                if not await G.send_checked(c, "确认语发送"):
                    return "fail:confirm-not-sent"
                await c.shot(os.path.join(G.SHOTS, f"{TAG}_sent2_{k+1}.png"))
                g = await G.paid_gate(c, a, f"sent2_{k+1}", gate)
                if g:
                    return g
                stt = await G.settle_after_confirm(c)
                G.log(f"  确认后状态：{stt}")
                if stt != "new-card":
                    break

        G.log("⑧ 等待出片")
        st = await _gen.wait_video_done(c, waits, gap=15)
        await c.shot(os.path.join(G.SHOTS, f"{TAG}_done.png"))
        if st != "done":
            return f"fail:{st}"

        snippet = __import__("json").dumps(prompt_text[:24])
        if not await c.js(f"document.body.innerText.includes({snippet})"):
            G.log("  ⚠ 本会话不含该 prompt 片段，刷新复查")
            try:
                await c.send("Page.reload", ignoreCache=False)
                await asyncio.sleep(12)
                await c.keep_alive()
            except Exception:
                pass
            if not await c.js(f"document.body.innerText.includes({snippet})"):
                return "fail:wrong-conversation"

        G.log("⑨ 取直链")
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
    ap.add_argument("--out", required=True)
    ap.add_argument("--sec", type=int, default=SEC)
    ap.add_argument("--waits", type=int, default=24)
    p = ap.parse_args()
    print(asyncio.run(main(p.out, p.sec, p.waits)))
