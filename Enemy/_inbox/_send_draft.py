# -*- coding: utf-8 -*-
"""把「已经上传参考图 + 已经打好 prompt」的草稿真的发出去，并等到出片。

为什么单独写：2026-11-12 实测 _gen_dola.setup_composer 在这台机器的 1100x608 视口下
有两个坑 —— ① 发送按钮写死 r.y>600 → 永远找不到；② 点「1:1」却变成「21:9」
（按 innerText 找会命中隐藏面板里的同名按钮）。本脚本只做「收尾」这件事：
校验参数 chip → 发送 → 轮询出片，任何一步不对就停下，绝不硬发。

用法：python _send_draft.py --action Stance --want "1:1 · 4s" [--timeout 900]
"""
import argparse
import asyncio
import json
import os
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _cdp import CDP

SHOTS = os.path.join(os.path.dirname(os.path.abspath(__file__)), "_shots")

CHIP_BOX_JS = ("(() => {const t=(e)=>(e.innerText||'').trim();"
               "const els=[...document.querySelectorAll('button,[role=button],span,div')]"
               ".filter(e=>e.offsetParent && t(e).length<16 && /[·・]\\s*\\d+s$/.test(t(e)));"
               "return els;})()")

CHIP_JS = ("(() => {const t=(e)=>(e.innerText||'').trim();"
           "const els=[...document.querySelectorAll('button,[role=button],span,div')]"
           ".filter(e=>e.offsetParent && t(e).length<16 && /[·・]\\s*\\d+s$/.test(t(e)));"
           "if(!els.length) return null;"
           "els.sort((a,b)=>t(a).length-t(b).length);"
           "return t(els[0]);})()")

CHIP_XY_JS = ("(() => {const t=(e)=>(e.innerText||'').trim();"
              "const els=[...document.querySelectorAll('button,[role=button],span,div')]"
              ".filter(e=>e.offsetParent && t(e).length<16 && /[·・]\\s*\\d+s$/.test(t(e)));"
              "if(!els.length) return null;"
              "els.sort((a,b)=>t(a).length-t(b).length);"
              "const r=els[0].getBoundingClientRect();"
              "return [Math.round(r.x+r.width/2), Math.round(r.y+r.height/2)];})()")

RATIO_BTN = ("(() => {const t=%s;"
             "const els=[...document.querySelectorAll('button')].filter(e=>"
             "(e.innerText||'').trim()===t && e.getBoundingClientRect().width>=40"
             " && (e.checkVisibility?e.checkVisibility({checkOpacity:true,checkVisibilityCSS:true})"
             ":e.offsetParent!==null));"
             "if(!els.length) return null;"
             "els.sort((a,b)=>a.getBoundingClientRect().width-b.getBoundingClientRect().width);"
             "const r=els[0].getBoundingClientRect();"
             "return [Math.round(r.x+r.width/2),Math.round(r.y+r.height/2)];})()")

TRACK_JS = r"""(() => {
    const cand = [...document.querySelectorAll('span,div')].filter(e => {
      if (!e.offsetParent) return false;
      const r = e.getBoundingClientRect();
      const cs = getComputedStyle(e);
      return r.height > 4 && r.height < 14 && r.width > 150 && cs.cursor === 'pointer';
    });
    const el = cand.sort((a, b) => b.getBoundingClientRect().width - a.getBoundingClientRect().width)[0];
    if (!el) return null;
    const r = el.getBoundingClientRect();
    return [Math.round(r.x), Math.round(r.y + r.height / 2), Math.round(r.width)];
})()"""

DONE_WORDS = ["你的视频生成好了", "视频生成好了", "已为你生成", "生成完成"]
GATE_WORDS = ["额度已用完", "今日视频生成免费数量", "今日免费额度", "额度不足", "升级会员",
              "升级正式", "订阅", "不可用于创作", "生成失败", "内容不合规", "审核未通过", "敏感"]


async def chip(c):
    return await c.js(CHIP_JS)


async def open_chip(c):
    xy = await c.js(CHIP_XY_JS)
    if not xy:
        return None
    await c.click_at(*xy)
    await asyncio.sleep(1.3)
    return xy


async def set_ratio(c, ratio):
    cur = await chip(c)
    if cur and cur.startswith(ratio + " "):
        return cur
    await open_chip(c)
    xy = await c.js(RATIO_BTN % json.dumps(ratio))
    if xy:
        await c.click_at(*xy)
        await asyncio.sleep(1.2)
    return await chip(c)


async def set_min_duration(c):
    """把时长滑到最小值（4s）。"""
    tr = await c.js(TRACK_JS)
    print("  track:", tr, flush=True)
    if not tr:
        return False
    await c.click_at(tr[0] + 3, tr[1])
    await asyncio.sleep(1.0)
    return True


async def close_popup(c):
    for k in ("Escape",):
        await c.send("Input.dispatchKeyEvent", type="keyDown", key=k, code=k, windowsVirtualKeyCode=27,
                     nativeVirtualKeyCode=27)
        await c.send("Input.dispatchKeyEvent", type="keyUp", key=k, code=k, windowsVirtualKeyCode=27,
                     nativeVirtualKeyCode=27)
    await asyncio.sleep(0.8)


async def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--action", required=True)
    ap.add_argument("--want", default="1:1 · 4s")
    ap.add_argument("--timeout", type=int, default=900)
    ap.add_argument("--send-only", action="store_true", help="跳过参数校验，直接发")
    a = ap.parse_args()

    want = a.want.replace(" ", "")
    async with CDP() as c:
        if not a.send_only:
            # 先关掉可能已经开着的参数弹层：否则下面「点 chip」这一下反而是关闭
            await close_popup(c)
            cur = await chip(c)
            print("chip(before):", cur, flush=True)
            cur = await set_ratio(c, "1:1")
            print("chip(after ratio):", cur, flush=True)
            if cur and not cur.replace(" ", "").endswith("4s"):
                await open_chip(c)
                await set_min_duration(c)
                cur = await chip(c)
                print("chip(after duration):", cur, flush=True)
            await close_popup(c)
            cur = await chip(c)
            print("chip(final):", cur, flush=True)
            if not cur or cur.replace(" ", "") != want:
                await c.shot(os.path.join(SHOTS, f"draft_{a.action}_paramfail.png"))
                raise SystemExit(f"参数不是目标值 {a.want}，实得 {cur}（不硬发）")

        editor = await c.js("(document.querySelector('.ProseMirror')||{innerText:''}).innerText.length")
        print("editor chars:", editor, flush=True)
        if not editor or editor < 200:
            raise SystemExit(f"草稿内容不完整（{editor}），不发送")

        await c.shot(os.path.join(SHOTS, f"draft_{a.action}_presend.png"))

        # 发送按钮：输入区最右侧那颗小按钮（按视口高度取比例，不写死绝对 y）
        xy = await c.js("""(() => {
            const bs = [...document.querySelectorAll('button')].filter(b => {
                if (!b.offsetParent) return false;
                const r = b.getBoundingClientRect();
                return r.y > innerHeight * 0.55 && r.width <= 64 && r.height <= 64 && !b.disabled;
            });
            if (!bs.length) return null;
            bs.sort((a, b) => b.getBoundingClientRect().x - a.getBoundingClientRect().x);
            const r = bs[0].getBoundingClientRect();
            return [Math.round(r.x + r.width / 2), Math.round(r.y + r.height / 2)];
        })()""")
        print("send btn:", xy, flush=True)
        if not xy:
            raise SystemExit("找不到发送按钮")

        base_done = await c.js("(() => {const t=document.body.innerText;"
                               "return %s.map(w=>t.split(w).length-1).reduce((a,b)=>a+b,0);})()"
                               % json.dumps(DONE_WORDS))
        print("baseline done:", base_done, flush=True)
        await c.click_at(*xy)
        await asyncio.sleep(6)
        left = await c.js("(document.querySelector('.ProseMirror')||{innerText:''}).innerText.trim().length")
        print("editor after send:", left, flush=True)
        if left and left > 40:
            await c.shot(os.path.join(SHOTS, f"draft_{a.action}_sendfail.png"))
            raise SystemExit("发送没生效（输入框没清空）")

        deadline = time.time() + a.timeout
        beat = 0
        while time.time() < deadline:
            beat += 1
            body = await c.js("document.body.innerText") or ""
            tail = body[-900:]
            gate = [w for w in GATE_WORDS if w in tail]
            now = await c.js("(() => {const t=document.body.innerText;"
                             "return %s.map(w=>t.split(w).length-1).reduce((a,b)=>a+b,0);})()"
                             % json.dumps(DONE_WORDS))
            done = [w for w in DONE_WORDS if w in tail] if now > base_done else []
            print(f"[{beat}] +{(time.time()-(deadline-a.timeout)):.0f}s done={done} gate={gate}", flush=True)
            if done:
                print("DONE", a.action, flush=True)
                await c.shot(os.path.join(SHOTS, f"draft_{a.action}_done.png"))
                return
            if gate:
                await c.shot(os.path.join(SHOTS, f"draft_{a.action}_gate.png"))
                raise SystemExit(f"命中闸门：{gate}（不自动重试）")
            await asyncio.sleep(15)
        await c.shot(os.path.join(SHOTS, f"draft_{a.action}_timeout.png"))
        raise SystemExit("等待超时")


asyncio.run(main())
