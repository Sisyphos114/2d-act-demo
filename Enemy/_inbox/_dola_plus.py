"""找 Dola 视频模式下的 `+` 按钮与 file input。只读。"""
import asyncio, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _cdp import CDP

async def main():
    async with CDP() as c:
        d = await c.js(r"""(() => {
          const out = {files: document.querySelectorAll('input[type=file]').length,
                       filesInfo: [], plus: []};
          for (const f of document.querySelectorAll('input[type=file]')) {
            const r = f.getBoundingClientRect();
            out.filesInfo.push({accept: f.accept, multiple: f.multiple,
                                x: Math.round(r.x), y: Math.round(r.y),
                                w: Math.round(r.width), h: Math.round(r.height)});
          }
          for (const e of document.querySelectorAll('button,[role=button],div,span')) {
            if (!e.offsetParent) continue;
            if ((e.innerText || '').trim()) continue;
            const r = e.getBoundingClientRect();
            if (r.width < 16 || r.width > 48 || r.height < 16 || r.height > 48) continue;
            if (r.y < innerHeight * 0.6) continue;
            out.plus.push({x: Math.round(r.x), y: Math.round(r.y),
                           w: Math.round(r.width), h: Math.round(r.height), tag: e.tagName,
                           cls: String(e.className || '').slice(0, 30)});
          }
          out.plus.sort((a, b) => a.x - b.x || a.y - b.y);
          return out;
        })()""")
        print("file inputs:", d["files"], d["filesInfo"])
        print("--- 无字小按钮（按 x 排序）---")
        for o in d["plus"][:12]:
            print("  ", o)
        await c.shot(os.path.join(os.path.dirname(os.path.abspath(__file__)), "_shots", "dola_plus.png"))

asyncio.run(main())
