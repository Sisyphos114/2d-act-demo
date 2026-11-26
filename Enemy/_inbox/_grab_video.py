# -*- coding: utf-8 -*-
"""在页面内把已生成的视频 fetch 成 blob → base64 → 落盘（绕过本机代理/坏 CDN 节点）"""
import asyncio, sys, os, base64
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp

OUT = sys.argv[1] if len(sys.argv) > 1 else r"E:\Unity\Project\2D ACT Demo\Enemy\_outbox\浣熊浪人\_draft\rc_combo2_v1.mp4"

JS = """(async () => {
  const v=[...document.querySelectorAll('video')].find(v=>v.currentSrc);
  if(!v) return 'NO_VIDEO';
  const res = await fetch(v.currentSrc);
  if(!res.ok) return 'FETCH_FAIL_'+res.status;
  const blob = await res.blob();
  const buf = await blob.arrayBuffer();
  let bin=''; const bytes=new Uint8Array(buf); const CH=0x8000;
  for(let i=0;i<bytes.length;i+=CH){ bin += String.fromCharCode.apply(null, bytes.subarray(i,i+CH)); }
  return 'B64:'+btoa(bin);
})()"""


async def main():
    async with _cdp.CDP() as c:
        print("fetching in page...", flush=True)
        r = await c.js(JS, await_=True, timeout=180)
        if not r or not str(r).startswith("B64:"):
            print("FAIL:", str(r)[:200], flush=True)
            return
        data = base64.b64decode(r[4:])
        with open(OUT, "wb") as f:
            f.write(data)
        print("saved", OUT, len(data), "bytes", flush=True)


asyncio.run(main())
