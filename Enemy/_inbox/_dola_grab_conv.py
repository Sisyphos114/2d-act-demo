"""补抓：打开指定 Dola 会话 → 点开成片卡片 → 下载 mp4。
用法: py -3 _dola_grab_conv.py <conv_id> <out.mp4>
"""
import asyncio, os, sys, time, urllib.request
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _cdp import CDP

CONV, OUT = sys.argv[1], sys.argv[2]

GET_SRC = "(() => {const v=document.querySelector('video'); return v ? (v.currentSrc||v.src) : null;})()"

async def main():
    async with CDP() as c:
        await c.nav(f"https://www.dola.com/chat/{CONV}")
        await asyncio.sleep(7)
        url = await c.js(GET_SRC)
        if not url:
            xy = await c.js("""(() => {
                const w = document.querySelector('[class*="video-player-wrapper"]');
                if (!w) return null;
                const r = w.getBoundingClientRect();
                if (r.width < 40) return null;
                return [Math.round(r.x + r.width/2), Math.round(r.y + r.height/2)];
            })()""")
            print("卡片 @", xy)
            if xy:
                await c.click_at(*xy)
                for _ in range(8):
                    await asyncio.sleep(3)
                    url = await c.js(GET_SRC)
                    if url:
                        break
        print("src:", (url or "")[:80])
        if not url:
            raise SystemExit("拿不到直链")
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
        print("saved %.2f MB in %.1fs" % (os.path.getsize(OUT)/1048576, time.time()-t0))

asyncio.run(main())

import cv2
cap = cv2.VideoCapture(OUT)
n = int(cap.get(cv2.CAP_PROP_FRAME_COUNT)); fps = cap.get(cv2.CAP_PROP_FPS) or 0
print("帧数 %d fps %.2f 时长 %.2fs 画幅 %dx%d" % (n, fps, n/fps if fps else 0,
      int(cap.get(cv2.CAP_PROP_FRAME_WIDTH)), int(cap.get(cv2.CAP_PROP_FRAME_HEIGHT))))
