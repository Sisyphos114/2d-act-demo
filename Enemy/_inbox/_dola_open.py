"""点开视频卡片，读 video 直链。只读（不改状态）。"""
import asyncio, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _cdp import CDP

BASE = os.path.dirname(os.path.abspath(__file__))

async def main():
    async with CDP() as c:
        xy = await c.js(r"""(() => {
          const el = document.querySelector('[class*="video-player-wrapper"]');
          if (!el) return null;
          const r = el.getBoundingClientRect();
          if (r.width < 40) return null;
          return [Math.round(r.x + r.width/2), Math.round(r.y + r.height/2)];
        })()""")
        print("卡片 @", xy)
        if xy:
            await c.click_at(*xy)
            await asyncio.sleep(6)
        d = await c.js(r"""(() => {
          const vs = [...document.querySelectorAll('video')].map(v => ({
            src: v.currentSrc || v.src, dur: v.duration,
            w: v.videoWidth, h: v.videoHeight,
            pw: Math.round(v.getBoundingClientRect().width)}));
          return {n: vs.length, vs: vs};
        })()""")
        print("video 数:", d["n"])
        for v in d["vs"]:
            print("  ", v)
        await c.shot(os.path.join(BASE, "_shots", "dola_open.png"))

asyncio.run(main())
