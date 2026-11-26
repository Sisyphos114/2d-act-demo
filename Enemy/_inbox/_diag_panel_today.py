"""诊断参数面板（2026-11-17 版）：打开后 dump 比例项与滑轨真实属性，并截图。零额度。"""
import asyncio, os, sys, json

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp  # noqa
import _gen  # noqa

DUMP = r"""(() => {
  const out = {ratio: [], slider: []};
  const seen = new Set();
  for (const el of document.querySelectorAll('button,[role=button],div,span,li')) {
    const t = (el.innerText || '').trim();
    if (!t || t.length > 10) continue;
    const r = el.getBoundingClientRect();
    if (r.width < 8 || r.height < 8) continue;
    if (r.top > innerHeight * 0.88) continue;
    if (/^\d+:\d+$/.test(t) || /^(自动|比例|时长)$/.test(t) || /^\d+\s*s$/.test(t)) {
      const key = t + '@' + Math.round(r.x) + ',' + Math.round(r.y);
      if (seen.has(key)) continue;
      seen.add(key);
      out.ratio.push({t: t, x: Math.round(r.x), y: Math.round(r.y),
                      w: Math.round(r.width), h: Math.round(r.height),
                      tag: el.tagName,
                      cls: String(el.className || '').slice(0, 36)});
    }
  }
  for (const el of document.querySelectorAll('[role=slider],[aria-valuenow]')) {
    const r = el.getBoundingClientRect();
    out.slider.push({tag: el.tagName,
                     min: el.getAttribute('aria-valuemin'),
                     max: el.getAttribute('aria-valuemax'),
                     now: el.getAttribute('aria-valuenow'),
                     x: Math.round(r.x), y: Math.round(r.y),
                     w: Math.round(r.width), h: Math.round(r.height)});
  }
  return out;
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
        await asyncio.sleep(2)
        ok = await _gen.open_param_panel(c)
        print("panel =", ok)
        await asyncio.sleep(1.5)
        await c.shot(os.path.join(_gen.SHOTS, "panel_open.png"))
        d = await c.js(DUMP)
        open(os.path.join(_gen.SHOTS, "panel_dump.json"), "w", encoding="utf-8").write(
            json.dumps(d, ensure_ascii=False, indent=1))
        for o in d.get("ratio", []):
            print("R", o["t"], o["x"], o["y"], o["w"], o["h"], o["tag"], o["cls"][:28])
        for o in d.get("slider", []):
            print("S", o)


asyncio.run(main())
