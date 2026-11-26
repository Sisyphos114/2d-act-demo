"""专测：视频模式下点 + → 拦截 file chooser → 塞文件，然后看缩略图到底出不出来。"""
import asyncio, os, sys, json

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp  # noqa
import _gen  # noqa

REF = r"E:/Unity/Project/2D ACT Demo/Enemy/_inbox/_greenscreen/ref_pad/浣熊浪人_近战_p1_pad.png"
SHOTS = _gen.SHOTS

THUMB = r"""(() => {
  const vh = innerHeight;
  const imgs = [...document.querySelectorAll('img')].map(i => {
    const r = i.getBoundingClientRect();
    return {src: (i.currentSrc || i.src || '').slice(0, 40),
            x: Math.round(r.x), y: Math.round(r.y),
            w: Math.round(r.width), h: Math.round(r.height),
            inComposer: r.top > vh * 0.55};
  }).filter(o => o.w > 10);
  return {total: imgs.length, composer: imgs.filter(o => o.inComposer)};
})()"""


async def main():
    async with _cdp.CDP() as c:
        await c.nav("https://www.doubao.com/chat/")
        await asyncio.sleep(7)
        await _gen.wait_ready(c)
        await _gen.wait_text(c, "有什么我能帮你的吗", 8, gap=1, name="首页就绪")
        await asyncio.sleep(2)
        for _ in range(2):
            await c.key("Escape", "Escape", 27)
            await asyncio.sleep(0.8)
        for _ in range(3):
            if await _gen.is_video_mode(c):
                break
            await _gen.click_video_btn(c)
            for _ in range(12):
                if await _gen.is_video_mode(c):
                    break
                await asyncio.sleep(1)
        await _gen.wait_ready(c, tries=15)
        for _ in range(8):
            plus = await c.js(_gen.E_PLUS)
            if plus:
                break
            await asyncio.sleep(1.5)
        print("plus =", plus, "chip before =", await _gen.composer_chip(c))
        r = await c.upload_via_chooser(plus, [REF])
        print("upload =", r)
        for t in (3, 6, 10, 16):
            await asyncio.sleep(t if t == 3 else t - (3 if t == 6 else 6 if t == 10 else 10))
            st = await c.js(THUMB)
            print(f"  t={t}s chip={await _gen.composer_chip(c)} composerImgs={json.dumps(st, ensure_ascii=False)}")
            await c.shot(os.path.join(SHOTS, f"upl_test_{t}s.png"))


asyncio.run(main())
