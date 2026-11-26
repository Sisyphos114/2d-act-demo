# -*- coding: utf-8 -*-
"""轮询出片：等「视频生成好了」，取 CDN 直链并下载"""
import asyncio, sys, os, time, subprocess
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp, _gen, _gen_ai as G

TAG = "rc_combo2"
OUT = r"E:\Unity\Project\2D ACT Demo\Enemy\_outbox\浣熊浪人\_draft\rc_combo2_v1.mp4"


async def main():
    async with _cdp.CDP() as c:
        t0 = time.time()
        for i in range(60):  # 最多 30 分钟
            txt = await c.js("document.body.innerText") or ""
            tail = txt[-400:].replace("\n", " ")
            done = ("视频生成好了" in txt)
            print(f"[{int(time.time()-t0):4d}s] done={done} tail={tail[-160:]}", flush=True)
            if done:
                url = await c.js("""(async () => {
                  const vs = [...document.querySelectorAll('video')];
                  for (const v of vs) { if (v.currentSrc) return v.currentSrc; }
                  return '';
                })()""")
                print("video src:", url, flush=True)
                if not url:
                    await c.js("""(() => {
                      const c = document.querySelector('[class*="video"] img, [class*="cover"]');
                      if (c) c.click();
                      return !!c;
                    })()""")
                    await asyncio.sleep(4)
                    url = await c.js("""(() => {
                      const vs=[...document.querySelectorAll('video')];
                      for (const v of vs) if (v.currentSrc) return v.currentSrc;
                      return '';
                    })()""")
                    print("video src(2):", url, flush=True)
                if url:
                    open(os.path.join(G.URLS, TAG + ".txt"), "w").write(url)
                    print("downloading...", flush=True)
                    subprocess.run(["curl", "-L", "-s", "-o", OUT, url], check=False)
                    print("saved", OUT, os.path.getsize(OUT) if os.path.exists(OUT) else "FAIL", flush=True)
                await c.shot(os.path.join(G.SHOTS, TAG + "_done.png"))
                return
            await asyncio.sleep(30)
        print("TIMEOUT", flush=True)
        await c.shot(os.path.join(G.SHOTS, TAG + "_timeout.png"))


asyncio.run(main())
