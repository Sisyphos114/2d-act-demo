"""诊断：视频生成模式下 composer 的结构（不动上传，零额度）。

输出：
  - 所有 input[type=file] 的可见性 / 位置 / 所属容器
  - composer 行附近所有 button 的文字 / aria-label / 坐标
"""
import asyncio, os, sys, json

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp  # noqa
import _gen  # noqa

DUMP = r"""(() => {
  const files = [...document.querySelectorAll('input[type=file]')].map(e => {
    const r = e.getBoundingClientRect();
    return {accept: e.accept, multiple: e.multiple,
            w: Math.round(r.width), h: Math.round(r.height),
            x: Math.round(r.x), y: Math.round(r.y),
            hidden: getComputedStyle(e).display === 'none' || e.hidden,
            cls: String(e.className || '').slice(0, 50)};
  });
  const btns = [];
  for (const e of document.querySelectorAll('button,[role=button]')) {
    const r = e.getBoundingClientRect();
    if (r.width < 8 || r.height < 8) continue;
    if (r.top < innerHeight * 0.62) continue;      // 只看底部 composer 区
    btns.push({t: (e.innerText || '').trim().slice(0, 24),
               al: e.getAttribute('aria-label') || '',
               cls: String(e.className || '').slice(0, 34),
               x: Math.round(r.x + r.width / 2), y: Math.round(r.y + r.height / 2),
               w: Math.round(r.width), h: Math.round(r.height)});
  }
  btns.sort((a, b) => a.x - b.x);
  return {vh: innerHeight, vw: innerWidth, files: files, btns: btns,
          seedance: /Seedance/.test(document.body.innerText)};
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
        print("video_mode =", await _gen.is_video_mode(c))
        await _gen.wait_ready(c, tries=15)
        d = await c.js(DUMP)
        print(json.dumps(d, ensure_ascii=False, indent=1))
        await c.shot(os.path.join(_gen.SHOTS, "diag_vmode_ui.png"))


asyncio.run(main())
