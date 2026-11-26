"""只读诊断 6：完整复现「新建对话 → 视频模式 → 上传参考图」后，为什么 insertText 写不进去。
全程不发送 → 不消耗额度。"""
import asyncio
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp  # noqa: E402
import _gen  # noqa: E402

REF = ("E:/Unity/Project/2D ACT Demo/Enemy/豆包Seedance参考图/"
       "投喂用_pad40/投弹手_01_IdleHover_S_pad.png")

READ = """(() => {
  const e = document.querySelector('[contenteditable=true]');
  if (!e) return 'NO-EDITOR';
  const r = e.getBoundingClientRect();
  return JSON.stringify({text: (e.innerText || ''), rect: [Math.round(r.x), Math.round(r.y),
    Math.round(r.width), Math.round(r.height)], focused: document.activeElement === e,
    activeTag: document.activeElement ? document.activeElement.tagName : 'none'});
})()"""


async def main():
    async with _cdp.CDP() as c:
        await c.nav("https://www.doubao.com/chat/")
        await asyncio.sleep(6)
        await _gen.wait_ready(c)
        await _gen.wait_text(c, "有什么我能帮你的吗", 8, gap=1, name="首页就绪")
        await asyncio.sleep(1.5)
        for _ in range(2):
            await c.key("Escape", "Escape", 27)
            await asyncio.sleep(0.6)
        if not await _gen.is_video_mode(c):
            await _gen.click_video_btn(c)
            for _ in range(12):
                if await _gen.is_video_mode(c):
                    break
                await asyncio.sleep(1)
        print("video_mode =", await _gen.is_video_mode(c))

        print("before upload =", await c.js(READ))
        r = await c.upload("input[type=file]", [REF])
        print("upload =", r)
        for i in range(1, 13):
            await asyncio.sleep(2.5)
            st = await c.js(READ)
            # 试着写一个字符
            await c.js("""(() => { const e=document.querySelector('[contenteditable=true]');
                if (e) { e.focus(); } return 1; })()""")
            await c.send("Input.insertText", text="x")
            await asyncio.sleep(0.5)
            after = await c.js(READ)
            ok = "x" in (after if after != "NO-EDITOR" else "")
            print(f"  t={i*3:.0f}s ok={ok} before={st} after={after}")
            if ok:
                await c.js("""(() => { const e=document.querySelector('[contenteditable=true]');
                    e.focus(); document.execCommand('selectAll'); document.execCommand('delete'); return 1; })()""")
                break
        await c.shot(os.path.join(_gen.SHOTS, "_diag_type6.png"))


asyncio.run(main())
