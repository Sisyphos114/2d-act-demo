"""截图：进视频模式后拍一张，看 composer 到底长什么样。"""
import asyncio, os, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp  # noqa
import _gen  # noqa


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
        p = await c.shot(os.path.join(_gen.SHOTS, "vmode_composer.png"))
        print("saved", p)


asyncio.run(main())
