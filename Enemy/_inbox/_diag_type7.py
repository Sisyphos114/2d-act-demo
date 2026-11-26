"""只读诊断 7：上传参考图后，怎么才能让 composer 真正拿到焦点（JS focus 无效 → 试真实点击）。"""
import asyncio
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp  # noqa: E402
import _gen  # noqa: E402

TXT = """(() => { const e = document.querySelector('[contenteditable=true]');
    return e ? (e.innerText || '') : 'NO-EDITOR'; })()"""
FOCUS = """(() => {
  const e = document.querySelector('[contenteditable=true]');
  if (!e) return 'NO-EDITOR';
  const r = e.getBoundingClientRect();
  e.focus();
  return JSON.stringify({same: document.activeElement === e,
    active: document.activeElement ? document.activeElement.tagName + '.' +
      String(document.activeElement.className).slice(0, 30) : 'none',
    rect: [Math.round(r.x), Math.round(r.y), Math.round(r.width), Math.round(r.height)]});
})()"""


async def main():
    async with _cdp.CDP() as c:
        print("1 text =", await c.js(TXT))
        print("2 jsFocus =", await c.js(FOCUS))
        await c.send("Input.insertText", text="A")
        await asyncio.sleep(0.8)
        print("3 after jsFocus+insert =", await c.js(TXT))

        rect = await c.js("""(() => { const e = document.querySelector('[contenteditable=true]');
            const r = e.getBoundingClientRect();
            return [Math.round(r.x + r.width / 2), Math.round(r.y + r.height / 2)]; })()""")
        print("4 editor center =", rect)
        if rect:
            await c.click_at(*rect)
            await asyncio.sleep(0.6)
            print("5 jsFocus after click =", await c.js(FOCUS))
            await c.send("Input.insertText", text="B")
            await asyncio.sleep(0.8)
            print("6 after click+insert =", await c.js(TXT))

        # 清空
        await c.js("""(() => { const e=document.querySelector('[contenteditable=true]');
            e.focus(); document.execCommand('selectAll'); document.execCommand('delete'); return 1; })()""")
        await asyncio.sleep(0.4)
        print("7 cleared =", await c.js(TXT))
        await c.shot(os.path.join(_gen.SHOTS, "_diag_type7.png"))


asyncio.run(main())
