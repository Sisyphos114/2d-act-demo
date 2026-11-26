"""逐个打开浣熊相关会话，报告：是否有成片卡片、prompt 摘要。只读（只切换页面）。"""
import asyncio, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _cdp import CDP

TARGETS = [
    ("像素浣熊浪人尾扫动画", "38418578490681617"),
    ("像素浣熊浪人动画生成", "38418596744329489"),
    ("像素浣熊浪人起跳动画", "38418630066009873"),
    ("像素风格浣熊浪人奔跑动画", "38418542200665873"),
]

CHECK = r"""(() => {
  const w = document.querySelector('[class*="video-player-wrapper"]');
  let card = null;
  if (w) { const r = w.getBoundingClientRect(); card = {w: Math.round(r.width), h: Math.round(r.height)}; }
  const t = document.body.innerText;
  const i = t.indexOf('【动作');
  const j = t.indexOf('生成一段');
  const seg = i > 0 ? t.slice(i, i + 90) : (j > 0 ? t.slice(j, j + 90) : '');
  return {url: location.href, card: card, seg: seg.replace(/\s+/g, ' '),
          hasVideo: document.querySelectorAll('video').length};
})()"""

async def main():
    async with CDP() as c:
        for name, cid in TARGETS:
            await c.nav(f"https://www.dola.com/chat/{cid}")
            await asyncio.sleep(6)
            d = await c.js(CHECK)
            print(f"\n=== {name} ===")
            print("  卡片:", d.get("card"), "| video:", d.get("hasVideo"))
            print("  片段:", (d.get("seg") or "")[:88])

asyncio.run(main())
