"""下载 Dola 成片到指定路径，并用 cv2 验时长/画幅。"""
import asyncio, os, sys, json, urllib.request, time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _cdp import CDP

OUT = sys.argv[1]

async def main():
    async with CDP() as c:
        url = await c.js("(() => {const v=document.querySelector('video'); return v ? (v.currentSrc||v.src) : null;})()")
        if not url:
            xy = await c.js("""(() => {const el=document.querySelector('[class*="video-player-wrapper"]');
                if(!el) return null; const r=el.getBoundingClientRect();
                return [Math.round(r.x+r.width/2), Math.round(r.y+r.height/2)];})()""")
            if xy:
                await c.click_at(*xy); await asyncio.sleep(6)
            url = await c.js("(() => {const v=document.querySelector('video'); return v ? (v.currentSrc||v.src) : null;})()")
        print("url:", (url or "")[:90])
        if not url:
            raise SystemExit("无直链")
        req = urllib.request.Request(url, headers={
            "User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 "
                          "(KHTML, like Gecko) Chrome/157.0.0.0 Safari/537.36",
            "Referer": "https://www.dola.com/", "Accept": "*/*"})
        opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
        os.makedirs(os.path.dirname(OUT), exist_ok=True)
        t0 = time.time()
        with opener.open(req, timeout=180) as r, open(OUT, "wb") as f:
            while True:
                b = r.read(1 << 16)
                if not b: break
                f.write(b)
        print("saved %s  %.2f MB  %.1fs" % (OUT, os.path.getsize(OUT)/1048576, time.time()-t0))

asyncio.run(main())

import cv2
cap = cv2.VideoCapture(OUT)
n = int(cap.get(cv2.CAP_PROP_FRAME_COUNT))
fps = cap.get(cv2.CAP_PROP_FPS) or 0
w = int(cap.get(cv2.CAP_PROP_FRAME_WIDTH)); h = int(cap.get(cv2.CAP_PROP_FRAME_HEIGHT))
print("帧数 %d  fps %.2f  时长 %.2fs  画幅 %dx%d" % (n, fps, (n/fps if fps else 0), w, h))
