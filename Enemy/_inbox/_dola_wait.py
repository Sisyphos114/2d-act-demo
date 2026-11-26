"""等 dola 真正渲染出来（白屏时反复 reload），最多 120s。"""
import asyncio, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _cdp import CDP

BASE = os.path.dirname(os.path.abspath(__file__))

async def main():
    async with CDP() as c:
        for i in range(6):
            try:
                await c.send("Page.reload", ignoreCache=True)
            except Exception as e:
                print("reload 异常", e)
            await asyncio.sleep(12)
            d = await c.js(r"""(() => ({
              url: location.href,
              len: (document.body && document.body.innerText || '').length,
              txt: (document.body && document.body.innerText || '').slice(0, 200).replace(/\n+/g, ' | '),
              ed: document.querySelectorAll('[contenteditable=true], textarea').length,
            }))()""")
            print(f"[{i+1}] len={d.get('len')} editor={d.get('ed')} txt={d.get('txt')[:120]}")
            if (d.get("len") or 0) > 80 or (d.get("ed") or 0) > 0:
                await c.shot(os.path.join(BASE, "_shots", "dola_ok.png"))
                print("页面已渲染")
                return
        await c.shot(os.path.join(BASE, "_shots", "dola_blank.png"))
        print("仍白屏")

asyncio.run(main())
