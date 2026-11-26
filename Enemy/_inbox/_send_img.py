# -*- coding: utf-8 -*-
"""参考图已在 composer 里的情况下：写 prompt → 发 → 等图 → 下载。

出图判定阈值故意放低到 100px：豆包会把 512 见方的图缩到 140px 左右显示，
按 `>300` 判会一直等不到（2026-11-16 白等 6 分钟）。
"""
import argparse
import asyncio
import base64
import json
import os
import subprocess
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp


def log(*a):
    print(time.strftime("[%H:%M:%S]"), *a, flush=True)


GATE_JS = r"""(() => {
    const t = document.body.innerText;
    if (/当前免费体验套餐不可用于创作使用|需升级正式订阅|体验套餐不可用于创作/.test(t)) return 'plan';
    if (/消耗付费额度|免费额度已用完|余额不足|额度用完了|额度已用完|升级你的订阅套餐|积分不足/.test(t)) return 'quota';
    return '';
})()"""

# 成品图：宽 100~600、在聊天区（y < 830，排除 composer 里的缩略图）
RESULT_IMG_JS = r"""(() => {
    const out = [];
    for (const im of document.querySelectorAll('img')) {
        const r = im.getBoundingClientRect();
        const src = im.currentSrc || im.src || '';
        if (r.width >= 100 && r.width <= 700 && r.y < 830 && src && !src.startsWith('data:'))
            out.push({src, w: Math.round(r.width), h: Math.round(r.height),
                      top: Math.round(r.y)});
    }
    return out;
})()"""

INPUT_LEN_JS = """(() => {
    const e = document.querySelector("[contenteditable=true][data-wb-input='1']")
           || document.querySelector('[contenteditable=true]');
    return e ? (e.innerText || '').length : -1;
})()"""


def http_get(url, out):
    import urllib.request
    hdr = {"Referer": "https://www.doubao.com/",
           "User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 "
                         "(KHTML, like Gecko) Chrome/157.0.0.0 Safari/537.36"}
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
    for t in range(3):
        try:
            req = urllib.request.Request(url, headers=hdr)
            with opener.open(req, timeout=60) as r, open(out, "wb") as f:
                f.write(r.read())
            if os.path.getsize(out) > 5000:
                return True
        except Exception as e:
            log(f"  urllib 失败 {type(e).__name__}: {str(e)[:50]}")
            time.sleep(2)
    try:
        rc = subprocess.call(["curl", "-sL", "--max-time", "60", "-o", out, url])
        if rc == 0 and os.path.exists(out) and os.path.getsize(out) > 5000:
            return True
        log(f"  curl 失败 rc={rc}")
    except Exception as e:
        log(f"  curl 异常 {e}")
    return False


async def browser_get(c, url, out):
    expr = """(async () => {
        try {
            const r = await fetch(%s, {credentials:'include'});
            if (!r.ok) return 'HTTP ' + r.status;
            const b = await r.arrayBuffer(); const u8 = new Uint8Array(b);
            let s = ''; const CH = 0x8000;
            for (let i = 0; i < u8.length; i += CH)
                s += String.fromCharCode.apply(null, u8.subarray(i, i + CH));
            return btoa(s);
        } catch (e) { return 'ERR ' + e; }
    })()""" % json.dumps(url)
    v = await c.js(expr, await_=True)
    if not isinstance(v, str) or v.startswith("HTTP ") or v.startswith("ERR "):
        log(f"  浏览器 fetch 失败: {str(v)[:80]}")
        return False
    data = base64.b64decode(v)
    if len(data) < 5000:
        return False
    with open(out, "wb") as f:
        f.write(data)
    log(f"  ✓ 浏览器内 fetch {len(data)/1024:.0f} KB")
    return True


async def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--prompt", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--waits", type=int, default=48)
    ap.add_argument("--tag", default="img")
    a = ap.parse_args()
    text = open(a.prompt, encoding="utf-8").read().strip()
    os.makedirs(os.path.dirname(os.path.abspath(a.out)), exist_ok=True)

    async with _cdp.CDP() as c:
        st = await c.js("""(() => {
            const imgs = [...document.querySelectorAll('img')]
                .filter(i => { const r = i.getBoundingClientRect();
                               return r.width > 30 && r.width < 220 && r.y > 830; });
            return {thumb: imgs.length, seedream: /Seedream/.test(document.body.innerText)};
        })()""")
        log(f"composer 状态 {st}")
        if not st.get("seedream"):
            log("!! 不在图像生成模式，先跑 _upload_ref.py")
            return 2

        log("① 写 prompt")
        await c.js("""(() => {
            const e = document.querySelector("[contenteditable=true][data-wb-input='1']")
                   || document.querySelector('[contenteditable=true]');
            if (e) { e.focus(); e.scrollIntoView({block:'center'}); }
            return !!e;
        })()""")
        await c.send("Input.insertText", text=text)
        await asyncio.sleep(2)
        n = await c.js(INPUT_LEN_JS)
        log(f"   已写入 {n} 字（期望 {len(text)}）")

        before = await c.js(RESULT_IMG_JS) or []
        log(f"② 发送（此前聊天区已有图 {len(before)} 张）")
        await c.key("Enter", "Enter", 13)
        await asyncio.sleep(4)
        cur = await c.js(INPUT_LEN_JS) or 0
        if cur and cur > 20:
            log("   Enter 未发出，点发送按钮")
            pos = await c.js("""(() => {
                const bs=[...document.querySelectorAll('button')]
                  .map(b=>({b,r:b.getBoundingClientRect()}))
                  .filter(o=>o.r.width>20&&o.r.height>20&&o.r.y>960&&o.r.y<1040&&o.r.x>1450)
                  .sort((a,b)=>b.r.x-a.r.x);
                if(!bs.length) return null;
                return [Math.round(bs[0].r.x+bs[0].r.width/2), Math.round(bs[0].r.y+bs[0].r.height/2)];
            })()""")
            log(f"   发送按钮 {pos}")
            if pos:
                await c.click_at(pos[0], pos[1])

        log("③ 等出图")
        src = ""
        for i in range(a.waits):
            await asyncio.sleep(10)
            g = await c.js(GATE_JS)
            if g:
                log(f"  ✗ 闸门命中：{g}")
                return 3
            now = await c.js(RESULT_IMG_JS) or []
            if len(now) > len(before):
                src = now[-1]["src"]
                log(f"  ✓ 出图（第 {i+1} 次轮询）{now[-1]['w']}x{now[-1]['h']}")
                break
            if (i + 1) % 3 == 0:
                log(f"  … 等待 {int((i+1)*10)}s  （聊天区图数 {len(now)}）")
        if not src:
            log("  !! 超时未出图")
            await c.shot(os.path.join(os.path.dirname(os.path.abspath(a.out)), f"{a.tag}_timeout.png"))
            return 4

        log("④ 下载")
        if not http_get(src, a.out):
            if not await browser_get(c, src, a.out):
                log("!! 三种方式都下不来")
                return 5
        log(f"✓ {os.path.getsize(a.out)/1024:.0f} KB -> {a.out}")
        return 0


if __name__ == "__main__":
    sys.exit(asyncio.run(main()))
