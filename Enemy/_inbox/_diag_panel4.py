"""只读诊断 4：① [role=slider] 在浮层关着时是否也在 DOM；② insertText 到底能不能写进 composer。"""
import asyncio
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp  # noqa: E402

SLIDER = """(() => {
  const s = document.querySelector('[role=slider]');
  if (!s) return 'none';
  const r = s.getBoundingClientRect();
  const p = s.parentElement ? s.parentElement.getBoundingClientRect() : null;
  return JSON.stringify({self: [Math.round(r.x), Math.round(r.y), Math.round(r.width), Math.round(r.height)],
                         parent: p ? [Math.round(p.x), Math.round(p.y), Math.round(p.width), Math.round(p.height)] : null,
                         aria: s.getAttribute('aria-valuenow'),
                         visible: !!(r.width && r.height)});
})()"""

EDIT = """(() => {
  const e = document.querySelector('[contenteditable=true]');
  return JSON.stringify({found: !!e,
    text: e ? (e.innerText || '') : null,
    rect: e ? (() => { const r = e.getBoundingClientRect();
        return [Math.round(r.x), Math.round(r.y), Math.round(r.width), Math.round(r.height)]; })() : null});
})()"""


async def main():
    async with _cdp.CDP() as c:
        print("slider =", await c.js(SLIDER))
        await c.send("Page.bringToFront")
        await asyncio.sleep(0.5)
        print("editor before =", await c.js(EDIT))
        await c.js("""(() => { const e = document.querySelector('[contenteditable=true]');
            e.focus(); return document.activeElement === e; })()""")
        await asyncio.sleep(0.3)
        await c.send("Input.insertText", text="测试ABC")
        await asyncio.sleep(1.2)
        print("editor after insertText =", await c.js(EDIT))
        # 清空
        await c.js("""(() => { const e = document.querySelector('[contenteditable=true]');
            e.focus(); document.execCommand('selectAll'); document.execCommand('delete');
            return (e.innerText||'').length; })()""")
        await asyncio.sleep(0.5)
        print("editor cleared =", await c.js(EDIT))
        await c.shot(os.path.join(os.path.dirname(os.path.abspath(__file__)), "_shots", "_diag_panel4.png"))


asyncio.run(main())
