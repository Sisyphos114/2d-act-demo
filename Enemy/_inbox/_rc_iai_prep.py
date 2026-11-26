# -*- coding: utf-8 -*-
"""浣熊拔刀斩 —— 准备阶段（只准备，不发送）。

流程：AI 创作页 → 视频模式 → 设参数 1:1/4s → 点 + 拦截文件选择器上传参考图
     → 等页面空闲 → 回读底栏 chip 确认参考图真挂上 → 写 prompt → 截图。
发送由 _rc_iai_send.py 单独执行，避免任何一步没成色就白烧一条额度。
"""
import asyncio
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp
import _gen
import _gen_ai as G

ROOT = r"E:\Unity\Project\2D ACT Demo"
REF = os.path.join(ROOT, r"Enemy\_inbox\刀参考\浣熊_拔刀斩起手_green_1024.png")
PROMPT = os.path.join(ROOT, r"Enemy\_inbox\prompts\w1_rc_ibaraslash_v2.txt")
TAG = "rc_iai"
SEC = 4

# AI 创作落地页里 composer 在页面上方（不是底部），_gen.E_PLUS 的 `top > vh*0.86`
# 过滤会一个都命中不了（2026-11-18 实测 + 按钮在 (1026,278)、视口 2564×1444）。
# 这里改成「以 Seedance 模型 chip 定行 → 同一行最左的空文本方形 button」。
E_PLUS_ANY = r"""(() => {
    const bases = [];
    for (const el of document.querySelectorAll('div,span,button')) {
        const t = (el.innerText || '').trim();
        if (t.length > 40) continue;
        if (/Seedance/.test(t)) {
            const r = el.getBoundingClientRect();
            if (r.height > 10 && r.width > 10) bases.push(r.y + r.height / 2);
        }
    }
    if (!bases.length) return null;
    bases.sort((a, b) => a - b);
    const rowY = bases[Math.floor(bases.length / 2)];
    const cands = [];
    for (const el of document.querySelectorAll('button')) {
        const r = el.getBoundingClientRect();
        if (r.width < 28 || r.width > 46 || r.height < 28 || r.height > 46) continue;
        if (Math.abs(r.y + r.height / 2 - rowY) > 30) continue;
        if ((el.innerText || '').trim()) continue;
        cands.push([Math.round(r.x + r.width / 2), Math.round(r.y + r.height / 2)]);
    }
    if (!cands.length) return null;
    cands.sort((a, b) => a[0] - b[0]);
    return cands[0];
})()"""


async def main():
    text = open(PROMPT, encoding="utf-8").read().strip()
    G.log(f"prompt 字数 = {len(text)}  参考图 = {os.path.basename(REF)}")
    async with _cdp.CDP() as c:
        if not await G.gotoCratePage(c):
            return "fail:no-ai-page"
        await c.shot(os.path.join(G.SHOTS, f"{TAG}_0page.png"))

        G.log("② 切到视频")
        if not await c.js(G.E_VIDEO_ACTIVE):
            if not await G.click_el(c, G.E_TAB_VIDEO, "视频标签", wait=2.5):
                return "fail:no-video-tab"
            await asyncio.sleep(1.2)
        if not await c.js(G.E_VIDEO_ACTIVE):
            await c.shot(os.path.join(G.SHOTS, f"{TAG}_nomode.png"))
            return "fail:no-video-mode"
        G.log("  视频模式 ✓")

        ok, why = await G.set_params(c, SEC)
        G.log(f"  参数：{ok} {why}")
        if not ok:
            await c.shot(os.path.join(G.SHOTS, f"{TAG}_paramfail.png"))
            return f"fail:param({why})"

        G.log("③ 上传参考图（拦截文件选择器）")
        plus = None
        for _ in range(8):
            plus = await c.js(E_PLUS_ANY)
            if not plus:
                plus = await c.js(_gen.E_PLUS)
            if plus:
                break
            await asyncio.sleep(1.5)
        G.log(f"  + 按钮 @ {plus}")
        if not plus:
            await c.shot(os.path.join(G.SHOTS, f"{TAG}_noplus.png"))
            return "fail:no-plus"
        r = await c.upload_via_chooser(plus, [REF])
        G.log(f"  upload -> {r}")
        if not r.get("ok"):
            await c.shot(os.path.join(G.SHOTS, f"{TAG}_nofile.png"))
            return "fail:chooser"
        await asyncio.sleep(4)

        if not await _gen.wait_page_idle(limit=240):
            G.log("  !! 上传后页面长时间无响应")
            return "fail:page-hung"
        await c.shot(os.path.join(G.SHOTS, f"{TAG}_1uploaded.png"))

        ratio, sec = await _gen.composer_chip(c)
        blob = await c.js("document.querySelectorAll('[contenteditable=true] img[src^=\"blob:\"]').length")
        G.log(f"  底栏 chip = {ratio} · {sec}s ；composer blob 缩略图 = {blob}")
        if ratio is None:
            return "fail:ref-not-attached"

        G.log("⑤ 写 prompt")
        if not await G.type_verified(c, text, "prompt"):
            await c.shot(os.path.join(G.SHOTS, f"{TAG}_promptfail.png"))
            return "fail:prompt-not-typed"
        n = await G.visible_composer_len(c)
        G.log(f"  输入框字数 = {n} / {len(text)}")
        if n < len(text) * 0.95:
            await c.shot(os.path.join(G.SHOTS, f"{TAG}_short.png"))
            return "fail:prompt-short"

        ratio2, sec2 = await _gen.composer_chip(c)
        G.log(f"  写完后 chip = {ratio2} · {sec2}s")
        await c.shot(os.path.join(G.SHOTS, f"{TAG}_2ready.png"))
        if not await G.chip_seconds_ok(c, SEC):
            return "fail:chip-seconds"
        G.log("准备完成，等你确认再发送")
        return "ready"


if __name__ == "__main__":
    print(asyncio.run(main()))
