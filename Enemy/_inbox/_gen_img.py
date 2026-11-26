# -*- coding: utf-8 -*-
"""豆包「图像生成」模式：文生图 / 图生图，出图后下载。

关键结论（2026-11-16 踩坑）：
  * **不要走普通对话**。豆包 composer 上方有独立的「图像生成」按钮，模型是
    Seedream 5.0 Flash；在普通对话里直接发「画一张…」，上传参考图后渲染进程
    会卡死（`Runtime.evaluate` 120s 无响应），必须重启 Chrome 才能恢复。
  * 点开模式后底部会出现「图像生成 / 模型 Seedream 5.0 Flash / 比例 自动」三个 chip，
    左下角 `+` 就是上传参考图入口（也可以直接 `DOM.setFileInputFiles` 打 `input[type=file]`）。
  * 出图判定 = 会话里出现**新的**大尺寸 <img>（宽 > 300），不是文案。

用法：
    py -3 _gen_img.py --prompt p.txt --out out.png [--ref 参考图] [--ratio 1:1]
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
    if (/当前免费体验套餐不可用于创作使用|免费体验套餐不可用于创作|需升级正式订阅|体验套餐不可用于创作/.test(t))
        return 'plan';
    if (/消耗付费额度|免费额度已用完|余额不足|额度用完了|额度已用完|升级你的订阅套餐|额度不足|积分不足/.test(t))
        return 'quota';
    return '';
})()"""

BIG_IMG_JS = r"""(() => {
    const out = [];
    for (const im of document.querySelectorAll('img')) {
        const r = im.getBoundingClientRect();
        const src = im.currentSrc || im.src || '';
        // 图像生成的成图是 16:9 横幅，高度只有 ~270，旧判据 >300x300 会漏
        if (r.width > 200 && r.height > 100 && r.width * r.height > 40000
            && src && !src.startsWith('data:') && !src.startsWith('blob:'))
            out.push({src, w: Math.round(r.width), h: Math.round(r.height)});
    }
    return out;
})()"""

MODE_JS = r"""(() => {
    for (const el of document.querySelectorAll('button,[role=button],div,span')) {
        const t = (el.innerText || '').trim();
        if (t === '图像生成' || t === 'AI 绘画') {
            const r = el.getBoundingClientRect();
            if (r.width > 30 && r.height > 20) {
                const txt = document.body.innerText;
                // 已经在这个模式里时，底部会同时出现模型 chip
                if (/Seedream/.test(txt)) return ['already', 0, 0];
                return [t, Math.round(r.x + r.width/2), Math.round(r.y + r.height/2)];
            }
        }
    }
    return null;
})()"""


def http_get(url, out):
    import urllib.request
    hdr = {"Referer": "https://www.doubao.com/",
           "User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 "
                         "(KHTML, like Gecko) Chrome/157.0.0.0 Safari/537.36"}
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
    # 全尺寸 cgen 有 2.5MB 左右，60s 会超时；超时后 curl 兜底还可能只落半截（178KB），
    # 所以这里 timeout 放到 180，并且下完用 PIL 验真（宽 < 900 判为缩略图/残片，重试）
    for attempt in range(3):
        try:
            req = urllib.request.Request(url, headers=hdr)
            with opener.open(req, timeout=180) as r, open(out, "wb") as f:
                f.write(r.read())
            if ok_image(out):
                return True
            log(f"  urllib 得到 {os.path.getsize(out)/1024:.0f} KB 但图片不合格，重试 {attempt+1}/3")
        except Exception as e:
            log(f"  urllib 失败 {type(e).__name__}: {str(e)[:60]}（重试 {attempt+1}/3）")
        time.sleep(2)
    try:
        rc = subprocess.call(["curl", "-sL", "--max-time", "180", "-o", out, url])
        if rc == 0 and ok_image(out):
            return True
        log(f"  curl 失败 rc={rc}")
    except Exception as e:
        log(f"  curl 异常 {e}")
    return False


def ok_image(path):
    """校验下载结果是真图，不是缩略图/半截文件。"""
    try:
        from PIL import Image
        with Image.open(path) as im:
            im.load()
            return im.width >= 900 and im.height >= 900
    except Exception:
        return os.path.exists(path) and os.path.getsize(path) > 800000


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
        log(f"  浏览器 fetch 失败: {str(v)[:90]}")
        return False
    data = base64.b64decode(v)
    if len(data) < 5000:
        return False
    with open(out, "wb") as f:
        f.write(data)
    log(f"  ✓ 浏览器内 fetch {len(data)/1024:.0f} KB")
    return True


# 上传入口：以「图像生成」chip 定行，取它左边最近的那个无字方按钮（= 左下 +）
PLUS_JS = r"""(() => {
    let chip = null;
    for (const el of document.querySelectorAll('button,[role=button],div,span')) {
        if ((el.innerText || '').trim() !== '图像生成') continue;
        const r = el.getBoundingClientRect();
        if (r.width > 30 && r.height > 20 && r.y > innerHeight * 0.6) { chip = r; break; }
    }
    if (!chip) return null;
    const cy = chip.y + chip.height / 2;
    const cands = [];
    for (const el of document.querySelectorAll('button,[role=button],div')) {
        const r = el.getBoundingClientRect();
        if ((el.innerText || '').trim()) continue;
        if (r.width < 24 || r.width > 46 || r.height < 24 || r.height > 46) continue;
        if (Math.abs((r.y + r.height / 2) - cy) > 16) continue;
        if (r.x + r.width > chip.x - 2) continue;
        cands.push([r.x, Math.round(r.x + r.width / 2), Math.round(cy)]);
    }
    if (!cands.length) return null;
    cands.sort((a, b) => b[0] - a[0]);
    return [cands[0][1], cands[0][2]];
})()"""

THUMB_JS = r"""(() => {
    const out = [];
    for (const im of document.querySelectorAll('img')) {
        const s = im.currentSrc || im.src || '';
        if (!s.startsWith('blob:')) continue;
        const r = im.getBoundingClientRect();
        if (r.width > 20 && r.height > 20)
            out.push({w: Math.round(r.width), h: Math.round(r.height), x: Math.round(r.x), y: Math.round(r.y)});
    }
    return out;
})()"""

INPUT_LEN_JS = """(() => {
    const e = document.querySelector("[contenteditable=true][data-wb-input='1']")
           || document.querySelector('[contenteditable=true]');
    return e ? (e.innerText || '').length : -1;
})()"""


async def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--prompt", required=True, help="prompt 文本文件")
    ap.add_argument("--out", required=True)
    ap.add_argument("--ref", default="", help="图生图参考图（可选）")
    ap.add_argument("--ratio", default="", help="如 1:1；留空 = 自动")
    ap.add_argument("--waits", type=int, default=36, help="轮询次数 × 10s")
    ap.add_argument("--no-chooser", action="store_true", help="跳过文件选择器拦截，直接打 input")
    ap.add_argument("--tag", default="img")
    a = ap.parse_args()

    text = open(a.prompt, encoding="utf-8").read().strip()
    os.makedirs(os.path.dirname(os.path.abspath(a.out)), exist_ok=True)

    async with _cdp.CDP() as c:
        log("① 新建对话")
        await c.nav("https://www.doubao.com/chat/")
        await asyncio.sleep(7)
        for _ in range(12):
            if await c.js("!!document.querySelector('[contenteditable=true]')"):
                break
            await asyncio.sleep(2)

        log("② 进入图像生成模式")
        for _ in range(3):
            m = await c.js(MODE_JS)
            log(f"   mode = {m}")
            if not m:
                await asyncio.sleep(2)
                continue
            if m[0] == "already":
                break
            await c.click_at(m[1], m[2])
            await asyncio.sleep(4)
            if await c.js("/Seedream/.test(document.body.innerText)"):
                log("   ✓ 已进入图像生成")
                break

        if a.ref:
            log(f"③ 上传参考图 {os.path.basename(a.ref)}")
            ok = False
            plus = None
            for k in range(6):
                plus = await c.js(PLUS_JS)
                log(f"   + 按钮 = {plus}（第 {k+1} 次）")
                if plus:
                    break
                await asyncio.sleep(2)
            if plus and not a.no_chooser:
                r = await c.upload_via_chooser((plus[0], plus[1]), [a.ref])
                log(f"   选择器上传 {r}")
                ok = bool(r.get("ok"))
            if not ok and a.no_chooser:
                r = await c.upload("input[type=file]", [a.ref])
                log(f"   直塞 input {r}")
                ok = bool(r.get("ok"))
            await asyncio.sleep(6)
            thumbs = await c.js(THUMB_JS)
            log(f"   附件缩略图 {thumbs}")
            # 渲染进程崩过的话页面会重载，图像生成模式会丢，必须重新进一次
            if not await c.js("/Seedream/.test(document.body.innerText)"):
                log("   !! 模式下丢了（疑似重载），重新进入图像生成")
                for _ in range(3):
                    m = await c.js(MODE_JS)
                    if m and m[0] != "already":
                        await c.click_at(m[1], m[2])
                        await asyncio.sleep(4)
                    if await c.js("/Seedream/.test(document.body.innerText)"):
                        break
                if plus:
                    r = await c.upload_via_chooser((plus[0], plus[1]), [a.ref])
                    log(f"   重传参考图 {r}")
                    await asyncio.sleep(6)
                    log(f"   附件缩略图 {await c.js(THUMB_JS)}")
            await asyncio.sleep(8)

        if a.ratio:
            log(f"④ 比例 -> {a.ratio}")
            pos = await c.js("""(() => {
                for (const el of document.querySelectorAll('div,button,span')) {
                    const t=(el.innerText||'').trim();
                    if (/^比例/.test(t)) {
                        const r=el.getBoundingClientRect();
                        if(r.width>20&&r.height>15) return [Math.round(r.x+r.width/2), Math.round(r.y+r.height/2)];
                    }
                }
                return null;
            })()""")
            log(f"   比例 chip = {pos}")
            if pos:
                await c.click_at(pos[0], pos[1])
                await asyncio.sleep(2)
                ok = await c.js("""(() => {
                    for (const el of document.querySelectorAll('div,button,span,li')) {
                        if ((el.innerText||'').trim() === %s) {
                            const r=el.getBoundingClientRect();
                            if(r.width>15&&r.height>15) {
                                el.click();
                                return [Math.round(r.x+r.width/2), Math.round(r.y+r.height/2)];
                            }
                        }
                    }
                    return null;
                })()""" % json.dumps(a.ratio))
                log(f"   选 {a.ratio} -> {ok}")
                await asyncio.sleep(2)
                await c.key("Escape", "Escape", 27)
                await asyncio.sleep(1)

        log("⑤ 写 prompt")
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

        before = await c.js(BIG_IMG_JS) or []
        log(f"⑥ 发送（此前已有大图 {len(before)} 张）")
        await c.key("Enter", "Enter", 13)
        await asyncio.sleep(4)
        if n and n > 20 and (await c.js(INPUT_LEN_JS) or 0) > 20:
            log("   Enter 未发出，改点发送按钮")
            pos = await c.js("""(() => {
                const bs=[...document.querySelectorAll('button')]
                  .map(b=>({b,r:b.getBoundingClientRect()}))
                  .filter(o=>o.r.width>20&&o.r.height>20&&o.r.y>680&&o.r.y<760)
                  .sort((a,b)=>b.r.x-a.r.x);
                if(!bs.length) return null;
                return [Math.round(bs[0].r.x+bs[0].r.width/2), Math.round(bs[0].r.y+bs[0].r.height/2)];
            })()""")
            log(f"   发送按钮 {pos}")
            if pos:
                await c.click_at(pos[0], pos[1])

        log("⑦ 等出图")
        src = ""
        for i in range(a.waits):
            await asyncio.sleep(10)
            g = await c.js(GATE_JS)
            if g:
                log(f"  ✗ 闸门命中：{g}")
                await c.shot(os.path.join(os.path.dirname(os.path.abspath(a.out)), f"{a.tag}_gate.png"))
                return 3
            now = await c.js(BIG_IMG_JS) or []
            if len(now) > len(before):
                src = now[-1]["src"]
                log(f"  ✓ 出图（第 {i+1} 次轮询）{now[-1]['w']}x{now[-1]['h']}")
                break
            if (i + 1) % 3 == 0:
                log(f"  … 等待 {int((i+1)*10)}s")
        if not src:
            log("  !! 超时未出图")
            await c.shot(os.path.join(os.path.dirname(os.path.abspath(a.out)), f"{a.tag}_timeout.png"))
            return 4

        log("⑧ 下载")
        # 同图有两个变体：cthumb（缩略图 288~384 宽）+ cgen（全尺寸）。
        # 坑：**cgen 那个 <img> 是隐藏的（getBoundingClientRect 为 0）**，
        # 用 BIG_IMG_JS（要求宽>200）永远选不到它 → 只能按 URL 找，不看尺寸。
        full = await c.js(r"""(() => {
            const o = [];
            document.querySelectorAll('img').forEach(i => {
                const s = i.currentSrc || i.src || '';
                if (s.indexOf('rc_gen_image') >= 0 && s.indexOf('cgen') >= 0) o.push(s);
            });
            return [...new Set(o)];
        })()""") or []
        if full:
            src = full[-1]
            log("   用全尺寸变体 cgen")
        if not http_get(src, a.out):
            if not await browser_get(c, src, a.out):
                log("!! 三种方式都下不来")
                return 5
        log(f"✓ {os.path.getsize(a.out)/1024:.0f} KB -> {a.out}")
        return 0


if __name__ == "__main__":
    sys.exit(asyncio.run(main()))
