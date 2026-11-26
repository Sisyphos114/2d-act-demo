"""只读诊断 3：参数浮层怎么才能关掉（关不掉时 composer 焦点被抢，prompt 写入必 0 字）。"""
import asyncio
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp  # noqa: E402

STATE = """JSON.stringify({
  slider: !!document.querySelector('[role=slider]'),
  editors: [...document.querySelectorAll('[contenteditable=true]')].map(e => {
      const r = e.getBoundingClientRect();
      return [e.getAttribute('data-wb-input'), Math.round(r.x), Math.round(r.y),
              Math.round(r.width), Math.round(r.height),
              document.activeElement === e,
              (e.innerText || '').length];
  }),
  active: document.activeElement ? (document.activeElement.tagName + '.' +
          String(document.activeElement.className).slice(0, 40)) : 'none',
})"""

TAP_CHIP = """(() => {
  const b = [...document.querySelectorAll('button,[role=button],div,span')]
    .filter(e => /^(自动|\\d+:\\d+) · \\d+s$/.test((e.textContent || '').trim()))
    .sort((a, b) => a.getBoundingClientRect().width - b.getBoundingClientRect().width)[0];
  if (!b) return 'no-chip';
  const g = b.getBoundingClientRect();
  const o = { bubbles: true, cancelable: true, view: window, button: 0, buttons: 1,
              pointerId: 1, pointerType: 'mouse', isPrimary: true,
              clientX: g.x + g.width / 2, clientY: g.y + g.height / 2 };
  for (const t of ['pointerdown', 'mousedown', 'pointerup', 'mouseup', 'click']) {
    const C = t.startsWith('pointer') ? PointerEvent : MouseEvent;
    b.dispatchEvent(new C(t, o));
  }
  return [Math.round(g.x + g.width / 2), Math.round(g.y + g.height / 2)];
})()"""


async def main():
    async with _cdp.CDP() as c:
        print("0 初始 =", await c.js(STATE))
        print("tap chip =", await c.js(TAP_CHIP))
        await asyncio.sleep(1.5)
        print("1 tap-chip 后 =", await c.js(STATE))
        if await c.js("!!document.querySelector('[role=slider]')"):
            await c.key("Escape", "Escape", 27)
            await asyncio.sleep(1.0)
            print("2 Esc 后 =", await c.js(STATE))
        if await c.js("!!document.querySelector('[role=slider]')"):
            await c.click_at(1000, 150)
            await asyncio.sleep(1.0)
            print("3 点空白后 =", await c.js(STATE))
        await c.shot(os.path.join(os.path.dirname(os.path.abspath(__file__)), "_shots", "_diag_panel3.png"))


asyncio.run(main())
