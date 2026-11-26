# -*- coding: utf-8 -*-
"""点「视频生成」外层胶囊容器，确认进入视频模式。"""
import asyncio, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _cdp import CDP

CLICK = r"""(() => {
  const arr = [...document.querySelectorAll('.overflow-visible-item-SVWIz6, div')]
    .filter(e => (e.textContent || '').trim() === '视频生成');
  if (!arr.length) return 'none';
  arr.sort((a,b) => a.getBoundingClientRect().width - b.getBoundingClientRect().width);
  const el = arr[0];
  const r = el.getBoundingClientRect();
  el.click();
  return [el.tagName, el.className.toString().slice(0,50),
          Math.round(r.x), Math.round(r.y), Math.round(r.width), Math.round(r.height)];
})()"""

STATE = r"""(() => {
  const t = document.body.innerText || '';
  const hasAuto = /自动\s*·\s*\d+\s*s/.test(t);
  const m = t.match(/自动\s*·\s*\d+\s*s/);
  const chips = [...document.querySelectorAll('button,[role=button],div,span')]
    .filter(e => { const s = (e.textContent||'').trim();
      return s && s.length < 20 && /自动|^\d+:\d+$|Seedance|Mini|Fast/.test(s); })
    .map(e => (e.textContent||'').trim());
  return {auto: m ? m[0] : null, hasAuto, chips: [...new Set(chips)].slice(0,10)};
})()"""

async def main():
    async with CDP() as c:
        print("before:", await c.js(STATE))
        print("click:", await c.js(CLICK))
        await asyncio.sleep(3.5)
        print("after:", await c.js(STATE))
        OUT = r"E:/Unity/Project/2D ACT Demo/Enemy/_inbox/_captures/video_mode3.png"
        await c.shot(OUT)
        print("shot ->", OUT)

asyncio.run(main())
