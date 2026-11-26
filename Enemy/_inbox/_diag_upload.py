# -*- coding: utf-8 -*-
"""诊断：走到上传参考图就停，截图看页面状态（不进 set_params）。"""
import asyncio, os, sys, time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp
from _gen_ai import MODE_JS, PLUS_JS, log

async def main():
    async with _cdp.CDP() as c:
        await c.nav("https://www.doubao.com/chat/create-image")
        await asyncio.sleep(4)
        # 进图像模式? 视频 tab
        from _gen_ai import VIDEO_TAB_JS
        try:
            xy = await c.center_of(VIDEO_TAB_JS)
            if xy:
                await c.click_at(*xy); await asyncio.sleep(2)
                print("视频tab已点", xy)
        except Exception as e: print("视频tab失败", e)
        # 上传参考图
        ref = os.path.abspath("刀参考/浣熊_拔刀斩起手_green_1024.png")
        plus = await c.js(PLUS_JS)
        print("plus", plus)
        r = await c.upload_via_chooser((plus[0], plus[1]), [ref])
        print("upload", r)
        await asyncio.sleep(5)
        await c.shot("_shots/after_upload.png")
        print("截图 after_upload.png")
        st = await c.js(r"""(() => {const t=(document.body.innerText||'').replace(/\s+/g,' ').trim();
            return {url:location.href, hasParam:/1:1|自动|10s|比例|4s|5s/.test(t),
                    hasQuota:/额度|免费|升级|会员|不足/.test(t), head:t.slice(0,500)};})()""")
        print("状态", st)

asyncio.run(main())
