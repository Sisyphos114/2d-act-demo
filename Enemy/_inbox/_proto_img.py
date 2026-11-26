# -*- coding: utf-8 -*-
"""在豆包对话里请求画图，并把新出现的图片下载到本地。

区别于 _gen.py（视频生成模式）：这里走普通对话 + 豆包绘图，
发送前记录页面上的 img 集合，发送后只取新增的图片 URL。

用法：
    py -3 _proto_img.py <prompt.txt> --out "E:/.../Enemy/_inbox/机甲原型" --tag mecha
"""
import argparse
import asyncio
import json
import os
import re
import sys
import time
import urllib.request

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp  # noqa: E402
import _gen  # noqa: E402
from _cdp import CDP  # noqa: E402

UA = ("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 "
      "(KHTML, like Gecko) Chrome/158.0.0.0 Safari/537.36")

JS_IMGS = """(() => {
  const out = [];
  document.querySelectorAll('img').forEach(i => {
    const s = i.currentSrc || i.src || '';
    const w = i.naturalWidth || 0, h = i.naturalHeight || 0;
    if (s && s.startsWith('http') && w >= 200 && h >= 200) out.push(s);
  });
  return [...new Set(out)];
})()"""


def log(msg):
    print("[%s] %s" % (time.strftime("%H:%M:%S"), msg), flush=True)


def download(url, dest):
    req = urllib.request.Request(url, headers={"User-Agent": UA, "Referer": "https://www.doubao.com/"})
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
    with opener.open(req, timeout=60) as r:
        data = r.read()
    with open(dest, "wb") as f:
        f.write(data)
    return len(data)


async def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("prompt")
    ap.add_argument("--out", required=True)
    ap.add_argument("--tag", default="proto")
    ap.add_argument("--wait", type=int, default=300)
    a = ap.parse_args()

    text = open(a.prompt, encoding="utf-8").read().strip()
    # 只取前 8 字做“是否发出”的校验锚点（send_msg 内部会截取）
    tabs = [t for t in _cdp.http_json("/json/list")
            if t.get("type") == "page" and "doubao.com" in t.get("url", "")]
    if not tabs:
        raise SystemExit("没有豆包标签页")
    tab = tabs[0]
    _cdp.page_ws = lambda: (tab["webSocketDebuggerUrl"], tab.get("url", ""), tab.get("title", ""))

    os.makedirs(a.out, exist_ok=True)

    async with CDP() as c:
        log("URL %s" % tab.get("url", ""))
        await _gen.mark_input(c)
        await _gen.wait_composer_ready(c, "绘图输入框")
        before = set(await c.js(JS_IMGS) or [])
        log("发送前已有图片 %d 张" % len(before))

        await c.js("""(() => {const e = document.querySelector('.ProseMirror')
                     || document.querySelector('[contenteditable=true]');
                     if (e) { e.focus(); return true; } return false;})()""")
        await asyncio.sleep(0.3)
        await c.send("Input.insertText", text=text)
        await asyncio.sleep(0.5)
        back = await _gen.get_input_text(c)
        log("回读字数 %d / 目标 %d" % (len(back or ""), len(text)))
        ok = await _gen.send_msg(c, text, a.tag, wait=6.0)
        log("已发出 = %s" % ok)
        if not ok:
            raise SystemExit("发送失败")

        # 轮询新增图片
        found = []
        t0 = time.time()
        while time.time() - t0 < a.wait:
            await asyncio.sleep(6)
            cur = set(await c.js(JS_IMGS) or [])
            new = [u for u in cur - before]
            if new:
                found = new
                log("发现新图 %d 张，继续等 12s 收齐" % len(new))
                await asyncio.sleep(12)
                cur = set(await c.js(JS_IMGS) or [])
                found = [u for u in cur - before]
                break
            log("...等待出图 %ds" % int(time.time() - t0))

        if not found:
            await c.shot(os.path.join(a.out, "_%s_timeout.png" % a.tag))
            raise SystemExit("超时未出图（已截图）")

        paths = []
        for i, u in enumerate(found, 1):
            ext = ".png"
            m = re.search(r"\.(png|jpg|jpeg|webp)", u.split("?")[0], re.I)
            if m:
                ext = "." + m.group(1).lower()
            p = os.path.join(a.out, "%s_%02d%s" % (a.tag, i, ext))
            try:
                n = download(u, p)
                paths.append(p)
                log("下载 %s (%d KB)" % (os.path.basename(p), n // 1024))
            except Exception as e:
                log("下载失败 %s: %s" % (u[:80], e))
        print("FILES:", json.dumps(paths, ensure_ascii=False))


if __name__ == "__main__":
    asyncio.run(main())
