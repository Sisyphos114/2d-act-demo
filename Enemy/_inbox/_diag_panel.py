"""只读诊断：当前页面状态 + 参数面板指针事件方案单独验证（不发送、不消耗额度）。"""
import asyncio
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp  # noqa: E402
import _gen  # noqa: E402


async def main():
    async with _cdp.CDP() as c:
        url = await c.js("location.href")
        print("URL =", url)
        info = await c.js("""JSON.stringify({
            slider: !!document.querySelector('[role=slider]'),
            video: [...document.querySelectorAll('button,[role=button],div')]
                .some(e => (e.textContent||'').trim() === '视频生成'),
            chips: [...document.querySelectorAll('button,[role=button],div,span')]
                .filter(e => /^(自动|\\d+:\\d+) · \\d+s$/.test((e.textContent||'').trim()))
                .map(e => { const g = e.getBoundingClientRect();
                            return [e.textContent.trim(), Math.round(g.x), Math.round(g.y),
                                    Math.round(g.width), Math.round(g.height)]; }),
            imgs: document.querySelectorAll('img').length,
            bodyLen: document.body.innerText.length,
        })""")
        print("STATE =", info)
        print("video_mode =", await _gen.is_video_mode(c))
        ok = await _gen.open_param_panel(c)
        print("open_param_panel =", ok)
        if not ok:
            await c.shot(os.path.join(_gen.SHOTS, "_diag_panel_fail.png"))


asyncio.run(main())
