"""核对豆包当前登录账号（零额度）。刷新一次再读，排除缓存显示。"""
import asyncio, os, sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp  # noqa
import _gen  # noqa

READ = r"""(() => {
  let best = '';
  for (const el of document.querySelectorAll('div,span,a,p')) {
    const r = el.getBoundingClientRect();
    if (r.y < innerHeight - 90 || r.x > 300) continue;
    if (r.width < 30 || r.height < 8) continue;
    const t = (el.innerText || '').trim();
    if (!t || t.length > 30 || t.includes('\n')) continue;
    if (/^(设置|更多|云盘|新对话|工作台|定时任务|模板|技能|伙伴|创作|豆包)$/.test(t)) continue;
    best = t;
  }
  return best;
})()"""


async def main():
    async with _cdp.CDP() as c:
        print("刷新前账号 =", await c.js(READ))
        await c.send("Page.reload", ignoreCache=True)
        await asyncio.sleep(9)
        await _gen.wait_ready(c, tries=20)
        print("刷新后账号 =", await c.js(READ))
        await c.shot(os.path.join(_gen.SHOTS, "acct_check.png"))


asyncio.run(main())
