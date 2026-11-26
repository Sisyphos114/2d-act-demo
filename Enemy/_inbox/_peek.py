"""只读窥屏：截图 + 读页面提示，不改任何状态。"""
import asyncio, os, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp, _gen  # noqa

TXT = r"""(() => {
  const out = {url: location.href, err: [], nodes: 0};
  out.nodes = document.querySelectorAll('[data-message-id]').length;
  const pat = /失败|错误|重试|网络|上传|生成中|排队|等待|%|额度|套餐/;
  for (const el of document.querySelectorAll('div,span,p,button')) {
    const r = el.getBoundingClientRect();
    if (r.width < 10 || r.height < 8) continue;
    const t = (el.innerText || '').trim();
    if (!t || t.length > 60 || t.includes('\n')) continue;
    if (pat.test(t)) out.err.push(t);
  }
  out.err = [...new Set(out.err)].slice(0, 14);
  return out;
})()"""

async def main():
    async with _cdp.CDP() as c:
        d = await c.js(TXT)
        print("URL:", d.get("url"))
        print("消息节点:", d.get("nodes"))
        print("命中提示:", d.get("err"))
        await c.shot(os.path.join(_gen.SHOTS, "peek_now.png"))

asyncio.run(main())
