# -*- coding: utf-8 -*-
"""续跑：上一次 batch 卡在「二次确认语已写入输入框但发送点击没生效」的状态。
本脚本接管：校验输入框内容 → 点发送 → 付费闸门 → 等出片 → 取直链 → 下载。
不重新写 prompt、不重新生成 —— 只补一次发送。零额外额度（成功那条本来就该生成）。

用法（同一条命令内先 ensure_chrome 再跑本脚本，坑 13）：
    python _resume_confirm.py --out "E:/.../Attack.mp4"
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
from _gen import E_INPUT
from _gen_ai import E_SEND, paid_prompt_shown

CONFIRM = "参数正确，开始生成"


def log(m):
    print(f"[{time.strftime('%H:%M:%S')}] {m}", flush=True)


async def click_send(c, name):
    xy = await c.center_of(E_SEND)
    if xy:
        await c.send("Page.bringToFront")
        await c.click_at(*xy)
        await asyncio.sleep(8)
        log(f"  点击 {name} @ {xy}")
        return True
    # 兜底：找不到发送按钮 → 聚焦输入框按回车（ProseMirror 回车即发送）
    log(f"  未找到: {name}，改用输入框回车兜底")
    diag = await c.js("""[...document.querySelectorAll('button')]
        .map(b=>{const r=b.getBoundingClientRect();
                 return [Math.round(r.x),Math.round(r.y),Math.round(r.width),Math.round(r.height),(b.innerText||'').slice(0,10)];})
        .filter(([x,y,w,h])=>w>0&&h>0&&x>innerWidth*0.7&&y>innerHeight*0.6).slice(0,10)""")
    log(f"  右下角按钮几何: {diag}")
    await c.js(f"document.querySelector({json.dumps(E_INPUT)}).focus()")
    await asyncio.sleep(1)
    await c.send("Page.bringToFront")
    await c.key("Enter")
    await asyncio.sleep(8)
    txt = await c.js(f"(document.querySelector({json.dumps(E_INPUT)})||{{}}).innerText||''")
    log(f"  回车后输入框: {txt[:40]!r}（{len(txt)} 字）")
    return CONFIRM not in txt


async def run(a):
    async with _cdp.CDP() as c:
        log(f"当前页: {c.cur}")
        if "create-image" not in c.cur:
            await c.nav("https://www.doubao.com/chat/create-image")
            await asyncio.sleep(3)

        # 先滚动到底看结果区（懒加载坑 #6）
        for _ in range(4):
            await c.js("window.scrollBy(0, 2000)")
            await asyncio.sleep(1)
        n = await c.js("document.querySelectorAll('video').length")
        log(f"video 元素数: {n}")
        if not n:
            # 回到输入区，看确认语还在不在输入框里
            txt = await c.js(
                f"(document.querySelector({json.dumps(E_INPUT)})||{{}}).innerText||''")
            log(f"输入框内容: {txt[:60]!r}（{len(txt)} 字）")
            if CONFIRM in txt:
                log("确认语仍在输入框 —— 补点发送")
                if not await click_send(c, "发送(补)"):
                    return "fail:send-not-effective"
            else:
                log("输入框没有确认语，可能已发出 —— 直接等出片")
        else:
            log("页面上已有 video —— 直接走取直链")

        if await paid_prompt_shown(c):
            log("⛔ 出现付费提示 —— 拦截，不点确认")
            return "blocked:paid-quota"

        log("等待出片…")
        st = await _gen.wait_video_done(c, a.waits, gap=15)
        log(f"wait_video_done → {st}")
        if st != "done":
            return f"fail:{st}"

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
                log(f"点击播放器 @ {xy}")
                await asyncio.sleep(5)
        except Exception as e:
            log(f"播放器点击异常（继续试直链）: {e}")

        url = await _gen.wait_video_src(c)
        if not url:
            allsrc = await c.js("[...document.querySelectorAll('video')].map(x=>x.currentSrc||x.src||'')")
            log(f"全部 video src: {allsrc}")
            return "fail:no-url"
        size = await _gen.download(url, a.out)
        log(f"下载完成 {a.out} ({size/1024/1024:.2f} MB)")
        return "ok"


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", required=True)
    ap.add_argument("--waits", type=int, default=30)
    a = ap.parse_args()
    print("RESULT:", asyncio.run(run(a)))


if __name__ == "__main__":
    main()
