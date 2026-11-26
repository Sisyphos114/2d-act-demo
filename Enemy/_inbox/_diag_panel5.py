"""只读诊断 5：参数浮层到底哪种方式能收起（当前面板是开着的，逐个试）。"""
import asyncio
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp  # noqa: E402

OPEN = "!!document.querySelector('[role=slider]')"

TAP_BY_TEXT = """((txt) => {
  const b = [...document.querySelectorAll('button,[role=button],div,span')]
    .filter(e => (e.textContent || '').trim() === txt)
    .filter(e => { const r = e.getBoundingClientRect(); return r.width > 0; })
    .sort((a, b) => a.getBoundingClientRect().width - b.getBoundingClientRect().width)[0];
  if (!b) return 'no-el';
  const g = b.getBoundingClientRect();
  const o = { bubbles: true, cancelable: true, view: window, button: 0, buttons: 1,
              pointerId: 1, pointerType: 'mouse', isPrimary: true,
              clientX: g.x + g.width / 2, clientY: g.y + g.height / 2 };
  for (const t of ['pointerdown', 'mousedown', 'pointerup', 'mouseup', 'click']) {
    const C = t.startsWith('pointer') ? PointerEvent : MouseEvent;
    b.dispatchEvent(new C(t, o));
  }
  return [Math.round(g.x + g.width / 2), Math.round(g.y + g.height / 2)];
})"""


async def main():
    async with _cdp.CDP() as c:
        print("initial open =", await c.js(OPEN))

        async def step(name, coro):
            await coro
            await asyncio.sleep(1.2)
            still = await c.js(OPEN)
            print(f"  {name:<28} -> open={still}")
            return still

        if await c.js(OPEN):
            await step("A click (1050,200)", c.click_at(1050, 200))
        if await c.js(OPEN):
            await step("B click (700,640)", c.click_at(700, 640))
        if await c.js(OPEN):
            await step("C Escape x2", c.key("Escape", "Escape", 27))
            await step("C2 Escape again", c.key("Escape", "Escape", 27))
        if await c.js(OPEN):
            await step("D tap 模型 chip", c.js(f"{TAP_BY_TEXT}('模型 Seedance 2.0 Fast')"))
        if await c.js(OPEN):
            await step("E tap 视频生成 chip", c.js(f"{TAP_BY_TEXT}('视频生成')"))
        if await c.js(OPEN):
            await step("F blur + Escape", c.js(
                "(() => { document.activeElement && document.activeElement.blur(); return 1; })()"))
            await step("F2 Escape", c.key("Escape", "Escape", 27))
        await c.shot(os.path.join(os.path.dirname(os.path.abspath(__file__)), "_shots", "_diag_panel5.png"))


asyncio.run(main())
