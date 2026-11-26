# -*- coding: utf-8 -*-
"""已就绪状态下提交：JS 点击发送按钮 + 回车兜底，逐步验证"""
import asyncio, sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp, _gen, _gen_ai as G

JS_STATE = """(() => {
  const ed = document.querySelector('textarea, [contenteditable="true"]');
  const len = ed ? (ed.value !== undefined ? ed.value : ed.innerText || '').length : -1;
  return {url: location.href, len};
})()"""

JS_CLICK_SEND = """(() => {
  const btns = [...document.querySelectorAll('button')].filter(b => (b.getAttribute('aria-label')||'') === '发送');
  if (!btns.length) return 'no-send-btn';
  const b = btns[btns.length-1];
  b.scrollIntoView({block:'center'});
  b.click();
  return 'clicked';
})()"""


async def main():
    async with _cdp.CDP() as c:
        print("before", await c.js(JS_STATE), flush=True)
        print("js click:", await c.js(JS_CLICK_SEND), flush=True)
        await asyncio.sleep(4)
        st = await c.js(JS_STATE)
        print("after4s", st, flush=True)
        if st["len"] > 200:
            print("-> 回车兜底", flush=True)
            await c.js("""(() => {const ed=document.querySelector('textarea, [contenteditable="true"]'); if(ed) ed.focus(); return !!ed;})()""")
            await asyncio.sleep(0.5)
            await c.key("Enter")
            await asyncio.sleep(4)
            print("afterEnter", await c.js(JS_STATE), flush=True)
        await c.shot(os.path.join(G.SHOTS, "rc_combo2_sendtry.png"))
        print("shot ok", flush=True)


asyncio.run(main())
