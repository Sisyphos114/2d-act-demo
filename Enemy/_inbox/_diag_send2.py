# -*- coding: utf-8 -*-
"""定位 composer 发送按钮真实元素并尝试 JS 点击 / 回车提交"""
import asyncio, sys, os, json
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp, _gen, _gen_ai as G


JS_PROBE = """(() => {
  const vw = innerWidth, vh = innerHeight;
  const ed = document.querySelector('textarea, [contenteditable="true"]');
  let rect = null;
  if (ed) { const r = ed.getBoundingClientRect(); rect = {x:Math.round(r.x),y:Math.round(r.y),w:Math.round(r.width),h:Math.round(r.height)}; }
  // 从编辑器矩形向右扫，找方形按钮
  const cands = [];
  const push = (el) => {
    const r = el.getBoundingClientRect();
    if (r.width < 16 || r.width > 80 || r.height < 16 || r.height > 80) return;
    const aria = el.getAttribute('aria-label') || '';
    const dis = el.disabled === true || el.getAttribute('aria-disabled') === 'true';
    cands.push({tag: el.tagName, aria: aria.slice(0,20), dis,
                x: Math.round(r.x + r.width/2), y: Math.round(r.y + r.height/2),
                w: Math.round(r.width), h: Math.round(r.height),
                cls: (el.className||'').toString().slice(0,50)});
  };
  document.querySelectorAll('button, [role="button"], div[class*="send"], div[class*="Submit"]').forEach(push);
  return {vw, vh, rect, cands: cands.filter(c => c.y > vh*0.05 && c.y < vh*0.45)};
})()"""


async def main():
    async with _cdp.CDP() as c:
        print("URL:", await c.js("location.href"), flush=True)
        info = await c.js(JS_PROBE)
        print("viewport", info["vw"], info["vh"], "editor", info["rect"], flush=True)
        for b in info["cands"]:
            print("  ", b, flush=True)
        await c.shot(os.path.join(G.SHOTS, "rc_combo2_sendprobe.png"))
        print("shot ok", flush=True)


asyncio.run(main())
