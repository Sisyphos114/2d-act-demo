"""只读诊断 8：上传参考图后 composer 到底被什么挡住了焦点，多久自愈。不发送、不耗额度。"""
import asyncio
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp  # noqa: E402
import _gen  # noqa: E402

REF = ("E:/Unity/Project/2D ACT Demo/Enemy/豆包Seedance参考图/"
       "投喂用_pad40/投弹手_01_IdleHover_S_pad.png")

PROBE = """(() => {
  const e = document.querySelector('[contenteditable=true]');
  if (!e) return JSON.stringify({why: 'no-editor'});
  const r = e.getBoundingClientRect();
  e.focus();
  const focused = document.activeElement === e;
  const inertAnc = e.closest('[inert]');
  const pe = getComputedStyle(e).pointerEvents;
  const dialogs = [...document.querySelectorAll('[role=dialog],[aria-modal=true],dialog')]
      .filter(d => { const b = d.getBoundingClientRect(); return b.width > 0; })
      .map(d => [d.getAttribute('role') || d.tagName, Math.round(d.getBoundingClientRect().width),
                 Math.round(d.getBoundingClientRect().height)]);
  return JSON.stringify({focused, rect: [Math.round(r.width), Math.round(r.height)],
      inert: inertAnc ? String(inertAnc.className).slice(0, 40) : null,
      pe, dialogs, active: document.activeElement ? document.activeElement.tagName : 'none',
      hasFocus: document.hasFocus(), vis: document.visibilityState});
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
        print("pre-upload =", await c.js(PROBE))
        print("upload =", await c.upload("input[type=file]", [REF]))
        for i in range(1, 31):
            await asyncio.sleep(3)
            print(f"  t={i*3:>3}s =", await c.js(PROBE))
            if await c.js("""(() => { const e=document.querySelector('[contenteditable=true]');
                if (!e) return false; const r=e.getBoundingClientRect();
                e.focus(); return document.activeElement===e && r.width>100; })()"""):
                print("  => 可以聚焦了")
                break
        await c.shot(os.path.join(_gen.SHOTS, "_diag_type8.png"))


asyncio.run(main())
