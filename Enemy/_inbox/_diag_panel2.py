"""只读诊断 2：参数浮层里的「比例」与「时长滑轨」到底怎么点才生效。不发送、不耗额度。"""
import asyncio
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp  # noqa: E402

TAP = """((b) => {
  const g = b.getBoundingClientRect();
  const o = { bubbles: true, cancelable: true, view: window,
              clientX: g.x + g.width / 2, clientY: g.y + g.height / 2,
              button: 0, buttons: 1, pointerId: 1, pointerType: 'mouse', isPrimary: true };
  for (const t of ['pointerdown', 'mousedown', 'pointerup', 'mouseup', 'click']) {
    const C = t.startsWith('pointer') ? PointerEvent : MouseEvent;
    b.dispatchEvent(new C(t, o));
  }
})"""


async def main():
    async with _cdp.CDP() as c:
        dom = await c.js("""JSON.stringify({
          slider: !!document.querySelector('[role=slider]'),
          radios: [...document.querySelectorAll('[role=radio]')]
            .map(e => [e.textContent.trim(), e.getAttribute('aria-checked'), e.getAttribute('data-state')]),
          ratio_btns: [...document.querySelectorAll('button,[role=button],div')]
            .filter(e => /^(自动|3:4|4:3|9:16|16:9|1:1|21:9)$/.test((e.textContent||'').trim()))
            .map(e => [e.textContent.trim(), e.getAttribute('aria-checked'),
                       e.getAttribute('data-state'),
                       Math.round(e.getBoundingClientRect().x),
                       Math.round(e.getBoundingClientRect().y)]),
        })""")
        print("DOM =", dom)

        # 1) 比例 1:1 用指针序列
        r = await c.js(f"""(() => {{
          const tap = {TAP};
          const b = [...document.querySelectorAll('button,[role=button],div')]
            .filter(e => (e.textContent||'').trim() === '1:1')
            .sort((a, b) => a.getBoundingClientRect().width - b.getBoundingClientRect().width)[0];
          if (!b) return 'no-btn';
          tap(b);
          return 'tapped';
        }})()""")
        print("ratio tap =", r)
        await asyncio.sleep(1.2)
        print("after =", await c.js("""JSON.stringify([...document.querySelectorAll('[role=radio]')]
            .map(e => [e.textContent.trim(), e.getAttribute('aria-checked'), e.getAttribute('data-state')]))"""))

        # 2) 滑轨：先 focus，再键盘 Home
        print("focus =", await c.js("""(() => {
          const s = document.querySelector('[role=slider]');
          if (!s) return 'no-slider';
          s.focus();
          const tag = document.activeElement === s ? 'focused' : 'not-focus:' + document.activeElement.tagName;
          return tag + ' aria=' + s.getAttribute('aria-valuenow');
        })()"""))
        await asyncio.sleep(0.3)
        print("Home =", await c.js("""(() => {
          const s = document.querySelector('[role=slider]');
          s.dispatchEvent(new KeyboardEvent('keydown', {key:'Home', code:'Home',
            keyCode:36, which:36, bubbles:true, cancelable:true}));
          return s.getAttribute('aria-valuenow');
        })()"""))
        await asyncio.sleep(0.6)
        print("aria after Home =", await c.js(
            "document.querySelector('[role=slider]').getAttribute('aria-valuenow')"))
        await c.shot(os.path.join(os.path.dirname(os.path.abspath(__file__)), "_shots", "_diag_panel2.png"))


asyncio.run(main())
