"""只读探测：打开 dola 聊天页，截图 + 读登录状态/额度提示。"""
import asyncio, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _cdp import CDP

async def main():
    async with CDP() as c:
        await c.nav("https://www.dola.com/chat/")
        await asyncio.sleep(9)
        info = await c.js(r"""(() => {
          const out = {url: location.href, title: document.title, hits: []};
          const pat = /登录|Sign in|Log in|额度|限额|升级|订阅|会员|用完|剩余|次数/;
          for (const el of document.querySelectorAll('div,span,a,button,p')) {
            const r = el.getBoundingClientRect();
            if (r.width < 8 || r.height < 8) continue;
            const t = (el.innerText || '').trim();
            if (!t || t.length > 40 || t.includes('\n')) continue;
            if (pat.test(t)) out.hits.push(t);
          }
          out.hits = [...new Set(out.hits)].slice(0, 12);
          out.editor = !!document.querySelector('[contenteditable=true], textarea');
          return out;
        })()""")
        print("URL:", info.get("url"))
        print("标题:", info.get("title"))
        print("有输入框:", info.get("editor"))
        print("命中:", info.get("hits"))
        await c.shot(os.path.join(os.path.dirname(os.path.abspath(__file__)), "_shots", "dola_peek.png"))

asyncio.run(main())
