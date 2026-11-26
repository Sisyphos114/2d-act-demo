# -*- coding: utf-8 -*-
"""诊断：豆包「视频生成」当前 UI 长什么样。
新对话 → 点视频生成 → dump 底部工具条按钮 + 截图。
"""
import asyncio, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _cdp import CDP

CLICK_VIDEO = r"""(() => {
  const c = [...document.querySelectorAll('button,[role=button],div')]
    .filter(e => {
      if ((e.textContent || '').trim() !== '视频生成') return false;
      const r = e.getBoundingClientRect();
      return r.width > 20 && r.height > 12
          && r.top >= 0 && r.bottom <= innerHeight
          && r.left >= 0 && r.right <= innerWidth;
    })
    .sort((a, b) => a.getBoundingClientRect().width - b.getBoundingClientRect().width)[0];
  if (!c) return null;
  const r = c.getBoundingClientRect();
  c.click();
  return ['click', Math.round(r.x + r.width / 2), Math.round(r.y + r.height / 2), Math.round(r.width)];
})()"""

DUMP = r"""(() => {
  const out = {modes: [], chips: [], files: 0, body_tail: ''};
  // 底部工具条上所有小按钮
  for (const el of document.querySelectorAll('button,[role=button]')) {
    const r = el.getBoundingClientRect();
    if (r.y < innerHeight - 120 && r.width > 10 && r.height > 10) {
      const t = (el.textContent || '').trim();
      if (t && t.length < 20) out.modes.push([t, Math.round(r.x), Math.round(r.y)]);
    }
  }
  // 可能的参数 chip（输入框上方一行）
  for (const el of document.querySelectorAll('button,[role=button],div,span')) {
    const t = (el.textContent || '').trim();
    if (/自动|秒|s$|:1|比例|倍|Mini|Fast|Seedance/i.test(t) && t.length < 24) {
      const r = el.getBoundingClientRect();
      if (r.width > 20 && r.height > 12) out.chips.push([t, Math.round(r.x), Math.round(r.y)]);
    }
  }
  out.files = document.querySelectorAll('input[type=file]').length;
  out.body_tail = document.body.innerText.slice(-400);
  return out;
})()"""

async def main():
    OUT = r"E:/Unity/Project/2D ACT Demo/Enemy/_inbox/_captures/video_mode.png"
    async with CDP() as c:
        # 新对话
        await c.nav("https://www.doubao.com/chat/")
        await asyncio.sleep(6)
        r = await c.js(CLICK_VIDEO)
        print("click video:", r)
        await asyncio.sleep(4)
        dump = await c.js(DUMP)
        print("files:", dump.get("files"))
        print("chips:", dump.get("chips"))
        print("modes:", dump.get("modes"))
        print("tail:", (dump.get("body_tail") or "").replace("\n", " ")[:300])
        os.makedirs(os.path.dirname(OUT), exist_ok=True)
        await c.shot(OUT)
        print("shot ->", OUT)

asyncio.run(main())
