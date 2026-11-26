# -*- coding: utf-8 -*-
"""诊断连招2 发送失败：看 composer 内容、发送按钮状态、页面是否已跳会话页"""
import asyncio, sys, os, json
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp, _gen, _gen_ai as G


async def main():
    async with _cdp.CDP() as c:
        print("URL:", await c.js("location.href"), flush=True)
        vw, vh = await c.js("[innerWidth, innerHeight]")
        print("viewport", vw, vh, flush=True)
        info = await c.js("""(() => {
          const ed = document.querySelector('textarea, [contenteditable="true"]');
          const out = {hasEditor: !!ed};
          if (ed) {
            out.text = (ed.value !== undefined ? ed.value : ed.innerText || '').slice(0, 120);
            out.len = (ed.value !== undefined ? ed.value : ed.innerText || '').length;
          }
          // 所有可点按钮做记录
          const btns = [];
          document.querySelectorAll('button, [role="button"], [class*="send"]').forEach(b => {
            const r = b.getBoundingClientRect();
            if (r.width < 6 || r.height < 6) return;
            const aria = b.getAttribute('aria-label') || '';
            const dis = b.disabled || b.getAttribute('aria-disabled') === 'true' || b.getAttribute('data-disabled')==='true';
            const cls = (b.className || '').toString().slice(0, 60);
            btns.push({x: Math.round(r.x + r.width/2), y: Math.round(r.y + r.height/2), w: Math.round(r.width), h: Math.round(r.height), aria: aria.slice(0,24), dis, cls});
          });
          out.btns = btns.slice(0, 40);
          out.bodyTail = document.body.innerText.slice(-600);
          return out;
        })()""")
        print("editor:", info.get("hasEditor"), "len:", info.get("len"), flush=True)
        print("text:", repr(info.get("text")), flush=True)
        for b in info.get("btns", []):
            print("  btn", b, flush=True)
        print("--- body tail ---", flush=True)
        print(info.get("bodyTail"), flush=True)
        await c.shot(os.path.join(G.SHOTS, "rc_combo2_sendfail.png"))
        print("shot ok", flush=True)


asyncio.run(main())
