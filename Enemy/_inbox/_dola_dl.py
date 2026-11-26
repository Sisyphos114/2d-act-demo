# -*- coding: utf-8 -*-
"""把 _shots/_last_video_url.txt 里的直链下载成 mp4。

用法：python _dola_dl.py <目标 mp4 路径> [url文件]
"""
import os
import sys
import urllib.request

BASE = os.path.dirname(os.path.abspath(__file__))
urlfile = sys.argv[2] if len(sys.argv) > 2 else os.path.join(BASE, "_shots", "_last_video_url.txt")
out = sys.argv[1]

url = open(urlfile, encoding="utf-8").read().strip()
req = urllib.request.Request(url, headers={
    "User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 "
                  "(KHTML, like Gecko) Chrome/157.0.0.0 Safari/537.36",
    "Referer": "https://www.dola.com/",
    "Accept": "*/*",
})
opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
os.makedirs(os.path.dirname(out) or ".", exist_ok=True)
with opener.open(req, timeout=120) as r, open(out, "wb") as f:
    while True:
        chunk = r.read(1 << 16)
        if not chunk:
            break
        f.write(chunk)
print("saved", out, os.path.getsize(out), "bytes")
