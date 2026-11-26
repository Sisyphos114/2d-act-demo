# -*- coding: utf-8 -*-
"""AI 创作入口 + 参考图 → 出片全流程（2026-11-18 版，已适配落地页新布局）。

与 _gen_ai.py 的差别：
  * 上传走「拦截文件选择器」+ `E_PLUS_ANY`（落地页 composer 在页面上方，
    _gen.E_PLUS 的 `top>vh*0.86` 会一个都命中不到）；
  * 参数 chip 复核用 JS_CHIPS（不做纵向过滤），并在**会话页**再用 composer_chip 复核一次；
  * 参数排在传图之前；传图后只留「写 prompt + 发送」，赶在页面 hung 之前发出去。

用法：
  _gen_ref.py --ref <png> --prompt <txt> --out <mp4> [--sec 4] [--tag x] [--waits 24]
"""
import argparse
import asyncio
import json
import os
import sys
import types

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp
import _gen
import _gen_ai as G

E_PLUS_ANY = r"""(() => {
    const bases = [];
    for (const el of document.querySelectorAll('div,span,button')) {
        const t = (el.innerText || '').trim();
        if (t.length > 40) continue;
        if (/Seedance/.test(t)) {
            const r = el.getBoundingClientRect();
            if (r.height > 10 && r.width > 10) bases.push(r.y + r.height / 2);
        }
    }
    if (!bases.length) return null;
    bases.sort((a, b) => a - b);
    const rowY = bases[Math.floor(bases.length / 2)];
    const cands = [];
    for (const el of document.querySelectorAll('button')) {
        const r = el.getBoundingClientRect();
        if (r.width < 28 || r.width > 46 || r.height < 28 || r.height > 46) continue;
        if (Math.abs(r.y + r.height / 2 - rowY) > 30) continue;
        if ((el.innerText || '').trim()) continue;
        cands.push([Math.round(r.x + r.width / 2), Math.round(r.y + r.height / 2)]);
    }
    if (!cands.length) return null;
    cands.sort((a, b) => a[0] - b[0]);
    return cands[0];
})()"""

JS_CHIPS = r"""(() => {
    const out = [];
    for (const e of document.querySelectorAll('button,[role=button],div,span')) {
        const t = (e.textContent || '').trim();
        if (!t || t.length > 16) continue;
        const r = e.getBoundingClientRect();
        if (r.width < 10 || r.height < 8) continue;
        if (/^\d+:\d+$/.test(t) || /^\d+\s*s$/.test(t) || /^\d+:\d+\s*·\s*\d+\s*s$/.test(t)
            || /^自动\s*·\s*\d+\s*s$/.test(t)) out.push(t);
        if (out.length > 14) break;
    }
    return [...new Set(out)];
})()"""

JS_THUMB = r"""(() => {
    const imgs = [...document.querySelectorAll('img')].filter(i => {
        const s = i.getAttribute('src') || '';
        return s.startsWith('blob:') || s.startsWith('data:image');
    });
    return imgs.length;
})()"""


async def main(a):
    text = open(a.prompt, encoding="utf-8").read().strip()
    G.log(f"[{a.tag}] prompt {len(text)} 字；参考图 {os.path.basename(a.ref)}；目标 {a.sec}s")
    gate = {}
    args = types.SimpleNamespace(paid_credits=False, tag=a.tag, sec=a.sec, out=a.out,
                                 url_out="", prompt_text=text)
    async with _cdp.CDP() as c:
        if not await G.gotoCratePage(c):
            return "fail:no-ai-page"

        G.log("② 切到视频")
        if not await c.js(G.E_VIDEO_ACTIVE):
            if not await G.click_el(c, G.E_TAB_VIDEO, "视频标签", wait=2.5):
                return "fail:no-video-tab"
            await asyncio.sleep(1.2)
        if not await c.js(G.E_VIDEO_ACTIVE):
            await c.shot(os.path.join(G.SHOTS, f"{a.tag}_nomode.png"))
            return "fail:no-video-mode"

        ok, why = await G.set_params(c, a.sec)
        G.log(f"  参数 {ok} {why}")
        if not ok:
            await c.shot(os.path.join(G.SHOTS, f"{a.tag}_paramfail.png"))
            return f"fail:param({why})"

        G.log("③ 上传参考图")
        plus = None
        for _ in range(10):
            plus = await c.js(E_PLUS_ANY)
            if plus:
                break
            await asyncio.sleep(1.5)
        if not plus:
            return "fail:no-plus"
        r = await c.upload_via_chooser(plus, [a.ref])
        G.log(f"  upload -> {r.get('ok')} @ {plus}")
        if not r.get("ok"):
            return "fail:chooser"
        await asyncio.sleep(4)
        if not await _gen.wait_page_idle(limit=240):
            return "fail:page-hung"
        thumb = await c.js(JS_THUMB)
        G.log(f"  参考图缩略图 {thumb}")
        if not thumb:
            await c.shot(os.path.join(G.SHOTS, f"{a.tag}_noref.png"))
            return "fail:ref-not-attached"
        G.log(f"  参数 chip(落地页) {await c.js(JS_CHIPS)}")

        G.log("⑤ 写 prompt")
        if not await G.type_verified(c, text, "prompt"):
            await c.shot(os.path.join(G.SHOTS, f"{a.tag}_promptfail.png"))
            return "fail:prompt-not-typed"
        n = await G.visible_composer_len(c)
        G.log(f"  字数 {n}/{len(text)}")
        if n < len(text) * 0.95:
            return "fail:prompt-short"
        await c.shot(os.path.join(G.SHOTS, f"{a.tag}_ready.png"))

        G.log("⑥ 发送")
        if not await G.send_checked(c, "prompt 发送"):
            await c.shot(os.path.join(G.SHOTS, f"{a.tag}_sendfail.png"))
            return "fail:send-not-effective"
        await c.shot(os.path.join(G.SHOTS, f"{a.tag}_sent1.png"))
        g = await G.paid_gate(c, args, "sent1", gate)
        if g:
            return g

        need_confirm = False
        conv = ""
        for _ in range(40):
            await asyncio.sleep(15)
            href = await c.js("location.href") or ""
            if "/chat/" in href and not conv:
                conv = href.split("?")[0]
                G.log(f"  本会话 {conv}")
            t = await c.js("document.body.innerText") or ""
            if "确认后我再开始生成视频" in t:
                need_confirm = True
                break
            if "生成好了" in t or any(k in t for k in ("预计等待", "生成中", "排队中", "生成视频中")):
                G.log("  未出确认卡，已进队列")
                break
        else:
            G.log("  !! 10 分钟既没确认卡也没进队列")
        if not conv:
            href = await c.js("location.href") or ""
            if "/chat/" in href:
                conv = href.split("?")[0]

        if need_confirm:
            card = await _gen.card_seconds(c)
            G.log(f"  确认卡时长 {card}")
            if card and int(card) != a.sec:
                return f"fail:wrong-seconds({card})"
            for k in range(3):
                if not await G.type_verified(c, "参数正确，开始生成", "确认语"):
                    return "fail:confirm-not-typed"
                if not await G.send_checked(c, "确认语"):
                    return "fail:confirm-not-sent"
                await c.shot(os.path.join(G.SHOTS, f"{a.tag}_sent2_{k+1}.png"))
                g = await G.paid_gate(c, args, f"sent2_{k+1}", gate)
                if g:
                    return g
                stt = await G.settle_after_confirm(c)
                G.log(f"  确认后 {stt}")
                if stt != "new-card":
                    break

        G.log("⑧ 等待出片")
        st = await _gen.wait_video_done(c, a.waits, gap=15)
        await c.shot(os.path.join(G.SHOTS, f"{a.tag}_done.png"))
        G.log(f"  等待结果 {st}")
        if st != "done":
            open(os.path.join(G.SHOTS, f"{a.tag}_conv.txt"), "w", encoding="utf-8").write(conv)
            return f"fail:{st}"

        snippet = json.dumps(text[:24])
        if not await c.js(f"document.body.innerText.includes({snippet})"):
            G.log("  ⚠ 会话不含本条 prompt 片段，刷新复查")
            try:
                await c.send("Page.reload", ignoreCache=False)
                await asyncio.sleep(12)
                await c.keep_alive()
            except Exception:
                pass
            if not await c.js(f"document.body.innerText.includes({snippet})"):
                return "fail:wrong-conversation"

        G.log("⑨ 取直链")
        try:
            xy = await c.js("""(() => {
                const el = document.querySelector('[class*="play-icon-wrapper"]')
                    || document.querySelector('[class*="video-player-wrapper"]')
                    || document.querySelector('img[class*="cover"]');
                if (!el) return null;
                const b = el.getBoundingClientRect();
                if (b.width === 0 || b.height === 0) return null;
                return [Math.round(b.x + b.width / 2), Math.round(b.y + b.height / 2)];
            })()""")
            if xy:
                await c.js("window.scrollTo(0,0)")
                await asyncio.sleep(1)
                await c.send("Page.bringToFront")
                await c.click_at(*xy)
                G.log(f"  点播放器 @ {xy}")
                await asyncio.sleep(5)
        except Exception as e:
            G.log(f"  播放器点击异常 {e}")
        url = await _gen.wait_video_src(c)
        if not url:
            return "fail:no-url"
        size = await _gen.download(url, a.out)
        G.log(f"⑩ 下载完成 {a.out} ({size/1024/1024:.2f} MB)")
        os.makedirs(os.path.join(os.path.dirname(os.path.abspath(__file__)), "_urls"), exist_ok=True)
        open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "_urls", a.tag + ".txt"),
             "w", encoding="utf-8").write(url)
        return "ok"


if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    ap.add_argument("--ref", required=True)
    ap.add_argument("--prompt", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--sec", type=int, default=4)
    ap.add_argument("--tag", default="gen")
    ap.add_argument("--waits", type=int, default=24)
    print(asyncio.run(main(ap.parse_args())))
