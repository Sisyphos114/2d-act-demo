# -*- coding: utf-8 -*-
"""B 站投稿辅助（CDP 直控带调试端口的 Chrome）。

用法：
  python Tools/pipeline/bili_upload.py put      # 把 mp4 塞进视频 input
  python Tools/pipeline/bili_upload.py state    # 打印当前页面状态摘要
  python Tools/pipeline/bili_upload.py shot <path>
"""
import asyncio
import importlib.util
import json
import os
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
spec = importlib.util.spec_from_file_location("cdpmod", os.path.join(ROOT, "Enemy/_inbox/_cdp.py"))
cdp = importlib.util.module_from_spec(spec)
spec.loader.exec_module(cdp)

VIDEO = os.path.join(ROOT, "Demo/out/2DACT_demo_Bilibili.mp4")
COVER = os.path.join(ROOT, "Demo/out/cover.png")


async def state(c):
    return await c.js("""(() => {
      const txt = document.body.innerText.replace(/\\n{2,}/g,'\\n').slice(0,1200);
      const inputs = [...document.querySelectorAll('input')].map(e => ({
        type: e.type, ph: e.placeholder||'', val: (e.value||'').slice(0,80),
        vis: !!e.offsetParent, cls: (e.className||'').toString().slice(0,40)}));
      const eds = [...document.querySelectorAll('[contenteditable=true],textarea')].map(e => ({
        tag: e.tagName, ph: e.getAttribute('data-placeholder')||e.placeholder||'',
        len: (e.innerText||e.value||'').length, vis: !!e.offsetParent}));
      return JSON.stringify({txt, inputs, eds});
    })()""")


async def put(c, files):
    await c.send("DOM.enable")
    doc = await c.send("DOM.getDocument", depth=-1)
    nodes = await c.send("DOM.querySelectorAll",
                         nodeId=doc["root"]["nodeId"], selector="input[type=file]")
    ids = nodes.get("nodeIds", [])
    if not ids:
        return {"ok": False, "err": "no file input"}
    # 选 accept 里带 .mp4 的那个
    for nid in ids:
        desc = await c.send("DOM.describeNode", nodeId=nid)
        attrs = desc["node"].get("attributes", [])
        acc = ""
        for i in range(0, len(attrs) - 1, 2):
            if attrs[i] == "accept":
                acc = attrs[i + 1]
        if ".mp4" in acc:
            paths = [os.path.abspath(f) for f in files]
            await c.send("DOM.setFileInputFiles", files=paths, nodeId=nid)
            return {"ok": True, "nodeId": nid, "files": [os.path.basename(p) for p in paths]}
    return {"ok": False, "err": "mp4 input not found", "count": len(ids)}


async def main():
    cmd = sys.argv[1] if len(sys.argv) > 1 else "state"
    async with cdp.CDP() as c:
        if cmd == "put":
            print(json.dumps(await put(c, [VIDEO]), ensure_ascii=False))
        elif cmd == "shot":
            print(await c.shot(sys.argv[2]))
        elif cmd == "js":
            print(json.dumps(await c.js(sys.argv[2]), ensure_ascii=False))
        elif cmd == "state":
            print(await state(c))


asyncio.run(main())
