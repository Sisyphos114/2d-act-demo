# -*- coding: utf-8 -*-
"""拔刀斩 —— 续跑阶段：参考图已挂上，接着写 prompt 并复核心参数（仍不发送）。"""
import asyncio
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp
import _gen
import _gen_ai as G

ROOT = r"E:\Unity\Project\2D ACT Demo"
PROMPT = os.path.join(ROOT, r"Enemy\_inbox\prompts\w1_rc_ibaraslash_v2.txt")
TAG = "rc_iai"
SEC = 4

# 落地页里 composer 在页面上半部，_gen.composer_chip 的 `top > vh*0.93` 会全滤掉，
# 这里不做纵向过滤，只按文本形状认参数 chip。
JS_CHIPS = r"""(() => {
    const out = [];
    for (const e of document.querySelectorAll('button,[role=button],div,span')) {
        const t = (e.textContent || '').trim();
        if (!t || t.length > 16) continue;
        const r = e.getBoundingClientRect();
        if (r.width < 10 || r.height < 8) continue;
        if (/^\d+:\d+$/.test(t) || /^\d+\s*s$/.test(t) || /^\d+:\d+\s*·\s*\d+\s*s$/.test(t)
            || /^自动\s*·\s*\d+\s*s$/.test(t)) out.push(t);
        if (out.length > 14) break;
    }
    return [...new Set(out)];
})()"""

JS_REF = r"""(() => {
    const imgs = [...document.querySelectorAll('img')].filter(i => {
        const s = i.getAttribute('src') || '';
        return s.startsWith('blob:') || s.startsWith('data:image');
    });
    return imgs.length;
})()"""


async def main():
    text = open(PROMPT, encoding="utf-8").read().strip()
    async with _cdp.CDP() as c:
        href = await c.js("location.href") or ""
        print("url =", href)
        if "/chat/create-image" not in href:
            print("!! 已不在 AI 创作页")
            return "fail:not-crate"

        print("参考图缩略图(blob/data) =", await c.js(JS_REF))
        print("参数 chip =", await c.js(JS_CHIPS))

        G.log("⑤ 写 prompt")
        if not await G.type_verified(c, text, "prompt"):
            await c.shot(os.path.join(G.SHOTS, f"{TAG}_promptfail.png"))
            return "fail:prompt-not-typed"
        n = await G.visible_composer_len(c)
        G.log(f"  输入框字数 = {n} / {len(text)}")
        print("参数 chip(写完) =", await c.js(JS_CHIPS))
        await c.shot(os.path.join(G.SHOTS, f"{TAG}_2ready.png"))
        return "ok" if n >= len(text) * 0.95 else "fail:prompt-short"


if __name__ == "__main__":
    print(asyncio.run(main()))
