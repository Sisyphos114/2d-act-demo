# -*- coding: utf-8 -*-
"""Dola（豆包海外版）单条出片驱动：参考图 + prompt + Seedance 2.0 Fast → 等出片 → 下载 mp4。

前提：Chrome 调试端口 9222 活着（由 _dola_hold.py 常驻挂住），页面停在 www.dola.com/chat 且已登录。

用法：
  python _gen_dola.py --action Fall --prompt prompts/samurai_fall.txt \
      --ref "E:/.../武士_00_Idle_持刀_唯一基准_pad.png" --sec 4 --chroma blue \
      --outdir _outbox_dola/武士/Fall
"""
import argparse
import asyncio
import json
import os
import sys
import time
import urllib.request

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _cdp import CDP

BASE = os.path.dirname(os.path.abspath(__file__))
SHOTS = os.path.join(BASE, "_shots")

# 幕色词表（与 Tools/pipeline/chroma.py 一致）
CHROMA_WORD = {
    "green": ("绿幕", "绿色"),
    "blue": ("蓝幕", "蓝色"),
}

# 失败/闸门关键字：命中即停机，绝不自动重试
GATE_WORDS = [
    "额度已用完", "今日视频生成免费数量", "今日免费额度", "额度不足", "升级会员", "升级正式", "订阅",
    "不可用于创作", "生成失败", "内容不合规", "审核未通过", "敏感",
    # 2026-11-17：Jump 那次页面回「无法生成视频。你的输入可能包含违规内容。请修改后重试。」
    # 不在词表里 → 脚本空等 18 分钟。这句既可能是真审核，也可能是服务端兜底（网络差时同款），
    # 一律当「本条失败」立即退出，交给批处理判 soft-fail 继续下一条。
    "无法生成视频", "可能包含违规", "请修改后重试",
]
DONE_WORDS = ["你的视频生成好了", "视频生成好了", "已为你生成", "生成完成"]


def render_prompt(path, chroma_kind):
    label, word = CHROMA_WORD[chroma_kind]
    txt = open(path, encoding="utf-8").read()
    return txt.replace("{screen}", label).replace("{color}", word)


FIND_CARD = r"""
(() => {
  // 2026-11-17 新版：成片卡片是 `video-player-wrapper-xxx` 的 div，**里面没有 <video>**，
  // 必须点开它才挂播放器。旧逻辑按 `img[flow-image-sign]` 找 rect，会取到侧栏 16~20px 的
  // 会话缩略图 → rect 是 [0,0]，点空 → 判「没拿到 video」而白废一条额度。
  const vs = [...document.querySelectorAll('video')];
  let rect = null;
  const w = document.querySelector('[class*="video-player-wrapper"]');
  if (w) {
    const r = w.getBoundingClientRect();
    if (r.width > 40 && r.height > 40) {
      rect = [Math.round(r.x + r.width / 2), Math.round(r.y + r.height / 2)];
    }
  }
  const imgs = [...document.querySelectorAll('img')].filter(i => (i.src||'').includes('flow-image-sign'));
  if (!rect) {
    for (let k = imgs.length - 1; k >= 0; k--) {
      const r = imgs[k].getBoundingClientRect();
      if (r.width > 80 && r.height > 80) {
        rect = [Math.round(r.x + r.width / 2), Math.round(r.y + r.height / 2)];
        break;
      }
    }
  }
  const last = vs.length ? vs[vs.length - 1] : null;
  const src = last ? (last.currentSrc || last.src) : null;
  return {hasVideo: !!src, src: src, imgCount: imgs.length, rect: rect};
})()
"""


async def click_expr(c, expr, label=""):
    """按 JS 表达式取元素中心并真实点击。"""
    xy = await c.center_of(expr)
    if not xy:
        print(f"  [miss] {label or expr[:40]}", flush=True)
        return None
    await c.click_at(*xy)
    await asyncio.sleep(1.2)
    return xy


async def wait_for(c, expr, timeout=20, label=""):
    """轮询等元素出现，返回中心坐标（找不到返回 None）。"""
    t0 = time.time()
    while time.time() - t0 < timeout:
        xy = await c.center_of(expr)
        if xy:
            return xy
        await asyncio.sleep(1)
    print(f"  [timeout] {label or expr[:40]} 等了 {timeout}s", flush=True)
    return None


CHIP_JS = ("(() => {const els=[...document.querySelectorAll('button,[role=button],span,div')]"
           ".filter(e=>{const t=(e.innerText||'').trim();"
           "return e.offsetParent && t.length<16 && /[·・]\\s*\\d+s$/.test(t);});"
           "if(!els.length) return null;"
           "els.sort((a,b)=>(a.innerText||'').length-(b.innerText||'').length);"
           "return els[0].innerText.trim();})()")


async def read_chip(c):
    """回读输入区那颗「比例 · 时长」chip 的真实文本（如 1:1 · 4s）。"""
    return await c.js(CHIP_JS)


VIDEO_BTN = ("[...document.querySelectorAll('button,[role=button],span')]"
             ".filter(e=>e.offsetParent && (e.innerText||'').replace(/\\s+/g,'').startsWith('视频生成'))"
             ".sort((a,b)=>b.getBoundingClientRect().y-a.getBoundingClientRect().y)[0]")


async def click_mode(c):
    """点「视频生成」进视频模式；如果它被折叠进「更多」菜单就先进菜单再点。"""
    r = await click_expr(c, VIDEO_BTN, "视频生成")
    if r:
        return True
    await click_expr(c, "[...document.querySelectorAll('button,[role=button]')]"
                        ".filter(e=>e.offsetParent && (e.innerText||'').trim()==='更多')[0]", "更多")
    await asyncio.sleep(1.2)
    r = await click_expr(c, VIDEO_BTN, "视频生成(更多菜单)")
    return bool(r)


async def close_panels(c):
    """关掉右侧视频播放器面板。

    2026-11-12 踩坑：抓完片后面板一直开着，输入区会被挤成「＋ 对话 更多」——
    「视频生成」被折叠进「更多」菜单里，chip 查找必然 [miss]，setup 直接失败。
    先按 Esc（面板是弹层，Esc 能关），再兜底点带「关闭」aria-label 的按钮。
    """
    for _ in range(2):
        for t in ("keyDown", "keyUp"):
            await c.send("Input.dispatchKeyEvent", type=t, key="Escape", code="Escape",
                         windowsVirtualKeyCode=27, nativeVirtualKeyCode=27)
        await asyncio.sleep(0.7)
    await click_expr(c, "[...document.querySelectorAll('button')]"
                        ".filter(e=>e.offsetParent && /关闭|close/i.test(e.getAttribute('aria-label')||''))"
                        ".pop()", "关闭面板(兜底)")


async def setup_composer(c, ratio="1:1", sec=4):
    """新对话 → 切「视频生成」→ 设比例/时长。选择器全部按「结构特征」找，不写死坐标。"""
    # 1) 关掉可能开着的右侧面板（视频播放器），否则输入区被挤窄、chip 位置全变
    await close_panels(c)

    # 2) 新对话（按钮 innerText 带快捷键提示，不能用等号匹配）
    NEWCHAT = ("[...document.querySelectorAll('button,[role=button]')]"
               ".filter(e=>e.offsetParent && (e.innerText||'').trim().startsWith('新对话'))"
               ".sort((a,b)=>a.getBoundingClientRect().width-b.getBoundingClientRect().width)[0]")
    for attempt in range(3):
        await click_expr(c, NEWCHAT, f"新对话#{attempt + 1}")
        await asyncio.sleep(2.5)
        # 校验真的进了新会话：2026-11-12 新对话没建成 → 新视频和旧视频挤在同一条会话，
        # 抓片抓到上一条 mp4，白烧一条额度（Throw 就是这么废的）。
        n = await c.js("document.querySelectorAll('[data-message-id]').length")
        print(f"  new-chat check#{attempt + 1}: msgs={n}", flush=True)
        if not n:
            break
    if n:
        # 兜底：直接回聊天根路由
        await c.nav("https://www.dola.com/chat/")
        await asyncio.sleep(6)
        print("  [warn] 新对话没建成，已回根路由，msgs=",
              await c.js("document.querySelectorAll('[data-message-id]').length"), flush=True)

    # 3) 进视频模式（2026-11-17 新版底栏：`+` | 视频生成 | 模型 … | 自动 · 10s）
    #    「视频生成」现在是功能芯片；底栏已出现「N:N · Ns」/「自动 · Ns」就说明已在视频模式，
    #    别重复点（旧版重复点会把模式关掉，新版同样会退出）。
    HAS_CHIP = ("(() => [...document.querySelectorAll('button,[role=button],span,div')]"
                ".some(e => e.offsetParent && (e.innerText||'').trim().length < 16"
                " && /[·・]\\s*\\d+s$/.test((e.innerText||'').trim())))()")
    if not await c.js(HAS_CHIP):
        await click_mode(c)
        await asyncio.sleep(3.5)

    # 4) 打开参数面板：点「自动 · Ns」/「N:N · Ns」那颗 chip（新版这颗 = 开面板，不是模式开关）
    chip_expr = ("[...document.querySelectorAll('button,[role=button],span,div')]"
                 ".filter(e=>{const t=(e.innerText||'').trim();"
                 "return e.offsetParent && t.length<16 && /[·・]\\s*\\d+s$/.test(t);})"
                 ".sort((a,b)=>(a.innerText||'').length-(b.innerText||'').length)[0]")
    xy = await wait_for(c, chip_expr, timeout=20, label="参数chip")
    if not xy:
        st = await c.js("document.body.innerText.slice(-200)")
        print("  [dbg] tail:", st, flush=True)
        return None
    await c.click_at(*xy)
    await asyncio.sleep(2.5)

    # 5) 比例（弹层里那颗可见的 BUTTON 卡片）+ 回读校验
    #    旧写法只按 innerText 找，会命中隐藏面板里的同名按钮 → 点了 1:1 结果还是 21:9。
    #    现在用 checkVisibility 过滤可见性，并且点完回读 chip，不对就重开弹层再来（最多 3 次）。
    ratio_expr = (f"[...document.querySelectorAll('button')]"
                  f".filter(e=>{{const t=(e.innerText||'').trim();"
                  f"return t==={json.dumps(ratio)} && e.getBoundingClientRect().width>=40"
                  f" && (e.checkVisibility"
                  f"     ? e.checkVisibility({{checkOpacity:true,checkVisibilityCSS:true}})"
                  f"     : e.offsetParent!==null);}})"
                  f".sort((a,b)=>a.getBoundingClientRect().width-b.getBoundingClientRect().width)[0]")
    for attempt in range(3):
        xy = await wait_for(c, ratio_expr, timeout=8, label="比例选项")
        if xy:
            await c.click_at(*xy)
            await asyncio.sleep(1.2)
        cur = await read_chip(c)
        print(f"  ratio attempt#{attempt+1}: chip={cur}", flush=True)
        if cur and cur.startswith(f"{ratio} "):
            break
        # 没生效：重新点开 chip 弹层再试
        xy2 = await c.center_of(chip_expr)
        if xy2:
            await c.click_at(*xy2)
            await asyncio.sleep(1.5)
    else:
        print("  [warn] 比例没能设成目标值", flush=True)

    # 6) 时长：新版轨道没有 role=slider，也不再是 cursor:pointer 的细条。
    #    改读两端「4s / 10s(15s)」刻度标签，按线性插值算目标 x；轨道 y 取标签上方那条细条。
    TRACK = r"""(() => {
      const labs = [];
      for (const e of document.querySelectorAll('span,div')) {
        if (!e.offsetParent || e.childElementCount > 0) continue;
        const t = (e.innerText || '').trim();
        if (!/^\d+s$/.test(t)) continue;
        const r = e.getBoundingClientRect();
        if (r.width < 5 || r.width > 70 || r.height < 8 || r.height > 32) continue;
        labs.push({n: parseInt(t, 10), x: r.x, rx: r.x + r.width, y: r.y + r.height / 2});
      }
      if (labs.length < 2) return null;
      labs.sort((a, b) => a.x - b.x);
      const lo = labs[0], hi = labs[labs.length - 1];
      if (hi.n <= lo.n) return null;
      let ty = null;
      for (const e of document.querySelectorAll('span,div')) {
        if (!e.offsetParent) continue;
        const r = e.getBoundingClientRect();
        if (r.height < 4 || r.height > 20 || r.width < 150) continue;
        if (r.y + r.height > lo.y || lo.y - (r.y + r.height) > 45) continue;
        if (ty === null || r.width > ty.w) ty = {y: r.y + r.height / 2, w: r.width};
      }
      return {lo: lo, hi: hi, trackY: ty ? ty.y : lo.y - 20};
    })()"""
    tr = await c.js(TRACK)
    print("duration track:", tr, flush=True)
    if tr:
        lo, hi = tr["lo"], tr["hi"]
        frac = max(0.0, min(1.0, (sec - lo["n"]) / (hi["n"] - lo["n"])))
        tx = lo["x"] + (hi["rx"] - lo["x"]) * frac
        await c.click_at(int(tx) + 2, int(tr["trackY"]))
        await asyncio.sleep(1.2)
    else:
        print("  [warn] 没找到时长刻度标签，时长按当前值走", flush=True)

    # 7) 收起面板：点输入框。**别按 Escape** —— 新版 Esc 会把视频模式一起退掉，
    #    退掉之后 CHIP 就没了，回读到 None（11-17 就是这么误报「没设成 1:1 · 4s」的）。
    await click_expr(c, "document.querySelector('.ProseMirror')"
                        " || document.querySelector('[contenteditable=true]')", "close popover")
    await asyncio.sleep(0.8)
    st = await c.js(r"""(() => {
        const t = document.body.innerText;
        const m = t.match(/(\d+:\d+|自动)\s*·\s*(\d+)s/);
        return m ? m[0] : null;
    })()""")
    print("composer state:", st, flush=True)
    return st


async def wait_ready(c):
    """确认输入区处于「视频生成 + 1:1 + Ns」状态。"""
    st = await c.js(r"""
    (() => {
      const t = document.body.innerText;
      const m = t.match(/最新?|视频生成[\s\S]{0,60}/);
      const chip = [...document.querySelectorAll('button,[role=button],span,div')]
        .filter(e => e.offsetParent && (e.innerText||'').trim() === '视频生成').length;
      const ratio = (t.match(/\b\d+:\d+ · \d+s\b/) || [null])[0];
      return {chip, ratio};
    })()""")
    return st


async def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--action", required=True)
    ap.add_argument("--prompt", required=True)
    ap.add_argument("--ref", required=True)
    ap.add_argument("--sec", type=int, default=4)
    ap.add_argument("--ratio", default="1:1")
    ap.add_argument("--chroma", default="blue")
    ap.add_argument("--outdir", required=True)
    ap.add_argument("--timeout", type=int, default=900)
    ap.add_argument("--no-download", action="store_true", help="生成完不下载（交给 _dola_grab.py）")
    ap.add_argument("--setup-only", action="store_true", help="只摆参数不发送（调试用）")
    ap.add_argument("--no-setup", action="store_true", help="跳过新对话/参数设置（已手工摆好时用）")
    a = ap.parse_args()

    os.makedirs(SHOTS, exist_ok=True)
    outdir = a.outdir if os.path.isabs(a.outdir) else os.path.join(BASE, a.outdir)
    os.makedirs(outdir, exist_ok=True)
    log = {"action": a.action, "started": time.strftime("%Y-%m-%d %H:%M:%S"),
           "ratio": a.ratio, "sec": a.sec, "chroma": a.chroma}

    text = render_prompt(a.prompt, a.chroma)
    log["promptChars"] = len(text)
    if "{" in text:
        raise SystemExit("prompt 还有没渲染的占位符")

    async with CDP() as c:
        # 2026-11-29：原来只判 URL 有没有 dola.com/chat。上一轮跑完页面停在
        # `https://www.dola.com/chat`（无尾斜杠）的**旧会话**，URL 判定通过、页面却没回到
        # 新建输入态 → 点 + 不弹文件选择器（upload: no fileChooserOpened），连续两条白跑。
        # 现在非 --no-setup 时一律重载回干净的 /chat/ 落地页（6 秒，比废一条额度便宜）。
        if not a.no_setup:
            await c.nav("https://www.dola.com/chat/")
            await asyncio.sleep(6)
        if not a.no_setup:
            st = await setup_composer(c, a.ratio, a.sec)
            log["composerState"] = st
            if not st or f"{a.ratio} · {a.sec}s" not in st:
                await c.shot(os.path.join(SHOTS, f"dola_{a.action}_setupfail.png"))
                raise SystemExit(f"输入区没设成 {a.ratio} · {a.sec}s，实得 {st}（不硬发，避免烧错参数）")
        if a.setup_only:
            await c.shot(os.path.join(SHOTS, "dola_setup_only.png"))
            return
        rd = await wait_ready(c)
        print("composer:", rd, flush=True)
        log["composer"] = rd

        # 1) 附件：参考图（唯一造型真源）
        #    **绝不直塞 input[type=file]**：2026-11-17 实测 Dola 新版直塞会把渲染进程搞崩
        #    （`Runtime.evaluate: Target crashed`），豆包 11-17 也是同样的病（有 blob 预览、
        #    服务端没收到）。唯一正解 = 点 composer 的 `+` → 拦截文件选择器。
        THUMB = ("(() => [...document.querySelectorAll('img')]"
                 ".filter(i => (i.src||'').startsWith('blob:')"
                 " && i.getBoundingClientRect().width > 20).length)()")
        PLUS = r"""(() => {
          // 以底栏「模型」/「自动 · Ns」chip 定行，取同一行最左的无字方按钮 = 加号
          let rowY = null;
          for (const e of document.querySelectorAll('span,div,button')) {
            if (!e.offsetParent) continue;
            const t = (e.innerText || '').trim();
            if (!/^模型$/.test(t) && !/^自动\s*·\s*\d+s$/.test(t)
                && !/^\d+:\d+\s*·\s*\d+s$/.test(t)) continue;
            const r = e.getBoundingClientRect();
            if (r.width < 10 || r.height < 10) continue;
            rowY = r.y + r.height / 2;
            break;
          }
          if (rowY === null) return null;
          const cand = [];
          for (const e of document.querySelectorAll('button,[role=button],div,span')) {
            if (!e.offsetParent || (e.innerText || '').trim()) continue;
            const r = e.getBoundingClientRect();
            if (r.width < 18 || r.width > 46 || r.height < 18 || r.height > 46) continue;
            if (r.x < innerWidth * 0.2) continue;          // 排除左侧栏图标
            // 2026-11-29：阈值原为 0.3，新版 Dola 把 composer 加号挪到 x≈381（视口 1280 时
            // 0.3 宽 = 384），加号被当成侧栏图标滤掉 → 取到最右的麦克风，upload 必然
            // 「no fileChooserOpened」。侧栏图标实际都在 x<260，0.2 足够安全。
            if (Math.abs(r.y + r.height / 2 - rowY) > 20) continue;
            cand.push([Math.round(r.x + r.width / 2), Math.round(r.y + r.height / 2)]);
          }
          if (!cand.length) return null;
          cand.sort((a, b) => a[0] - b[0]);
          return cand[0];
        })()"""
        plus = await c.js(PLUS)
        print("加号按钮 @", plus, flush=True)
        if not plus:
            await c.shot(os.path.join(SHOTS, f"dola_{a.action}_noplus.png"))
            raise SystemExit("找不到 composer 的加号按钮，无法上传参考图")
        r = await c.upload_via_chooser(tuple(plus), [a.ref])
        print("upload:", r, flush=True)
        if not r.get("ok"):
            raise SystemExit(f"文件选择器拦截失败：{r}")
        await asyncio.sleep(4)
        thumb = await c.js(THUMB)
        print("参考图缩略图:", thumb, flush=True)
        if not thumb:
            await c.shot(os.path.join(SHOTS, f"dola_{a.action}_nothumb.png"))
            raise SystemExit("参考图没挂上（无缩略图），不发送以免出无参考的废片")
        await asyncio.sleep(2)

        # 2) prompt
        await c.js("(() => {const e=document.querySelector('.ProseMirror');"
                   "if(e){e.focus();e.scrollIntoView({block:'center'});} return !!e;})()")
        await asyncio.sleep(0.5)
        await c.send("Input.insertText", text=text)
        await asyncio.sleep(1.5)
        n = await c.js("document.querySelector('.ProseMirror').innerText.length")
        print("editor chars:", n, flush=True)
        log["editorChars"] = n
        if not n or n < len(text) * 0.9:
            await c.shot(os.path.join(SHOTS, f"dola_{a.action}_typefail.png"))
            raise SystemExit(f"输入框内容不完整（{n}/{len(text)}）")

        await c.shot(os.path.join(SHOTS, f"dola_{a.action}_presend.png"))

        # 3) 发送：输入区里最靠右的小圆按钮（不要用「最后一个 button」，右侧播放器里也有按钮）
        xy = await c.js("""(() => {
            const bs = [...document.querySelectorAll('button')].filter(b => {
                if (!b.offsetParent) return false;
                const r = b.getBoundingClientRect();
                // 2026-11-12：原来写死 r.y > 600，换成 1100x608 视口后发送按钮在 y≈546
                // 就永远找不到（视口随窗口大小变，不能再写死绝对值）→ 改成按视口高度取比例。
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
        # 发送前先记录页面里已有多少条「生成好了」——旧消息会一直留在页面上，
        # 直接搜关键字会把上一条的完成文案当成这一次的（LightB 实测被骗：额度已用完却判 done）
        base_done = await c.js("(() => {const t=document.body.innerText;"
                              "return %s.map(w=>t.split(w).length-1).reduce((a,b)=>a+b,0);})()"
                              % json.dumps(DONE_WORDS))
        base_msg = await c.js("document.querySelectorAll('[data-message-id]').length")
        print("baseline done marks:", base_done, "msgs:", base_msg, flush=True)
        log["baselineDone"] = base_done

        await c.click_at(*xy)
        await asyncio.sleep(6)
        left = await c.js("(document.querySelector('.ProseMirror')||{innerText:''}).innerText.trim().length")
        print("editor after send:", left, flush=True)
        if left and left > 40:
            # 没发出去：再点一次（位置已由上面重新算过）
            print("  [warn] 编辑器没清空，重发一次点击", flush=True)
            await c.click_at(*xy)
            await asyncio.sleep(6)
            left = await c.js("(document.querySelector('.ProseMirror')||{innerText:''}).innerText.trim().length")
            print("editor after retry:", left, flush=True)
            if left and left > 40:
                await c.shot(os.path.join(SHOTS, f"dola_{a.action}_sendfail.png"))
                raise SystemExit("发送没生效（输入框没清空），不继续等")

        # 4) 等出片
        deadline = time.time() + a.timeout
        state = "waiting"
        beat = 0
        while time.time() < deadline:
            beat += 1
            body = await c.js("document.body.innerText")
            tail = (body or "")[-900:]
            hit_gate = [w for w in GATE_WORDS if w in tail]
            now_done = await c.js("(() => {const t=document.body.innerText;"
                                  "return %s.map(w=>t.split(w).length-1).reduce((a,b)=>a+b,0);})()"
                                  % json.dumps(DONE_WORDS))
            hit_done = [w for w in DONE_WORDS if w in tail] if now_done > base_done else []
            print(f"[{beat}] done={hit_done} gate={hit_gate}", flush=True)
            if hit_gate and not hit_done:
                state = "gated"
                log["gateWords"] = hit_gate
                await c.shot(os.path.join(SHOTS, f"dola_{a.action}_gate.png"))
                break
            if hit_done:
                state = "done"
                break
            await asyncio.sleep(15)

        if state != "done":
            log["state"] = state
            json.dump(log, open(os.path.join(outdir, "_gen_log.json"), "w", encoding="utf-8"),
                      ensure_ascii=False, indent=1)
            raise SystemExit(f"未完成：state={state}（命中闸门/超时，不自动重试）")

        if a.no_download:
            log["state"] = "generated"
            json.dump(log, open(os.path.join(outdir, "_gen_log.json"), "w", encoding="utf-8"),
                      ensure_ascii=False, indent=1)
            print("GENERATED (skip download)", a.action, flush=True)
            return
        # 5) 取视频直链
        await asyncio.sleep(2)
        info = await c.js(FIND_CARD)
        print("card:", info, flush=True)
        if not info.get("hasVideo") and info.get("rect"):
            await c.click_at(*info["rect"])
            # 点开后播放器要挂载 + 首个分片加载，currentSrc 才会出现，轮询等而不是干等 4s
            for k in range(6):
                await asyncio.sleep(3)
                info = await c.js(FIND_CARD)
                if info.get("hasVideo"):
                    break
            print("card(after click):", info, flush=True)
        if not info.get("hasVideo") or not info.get("src"):
            await c.shot(os.path.join(SHOTS, f"dola_{a.action}_novideo.png"))
            raise SystemExit("没拿到 video 元素/直链")

        url = info["src"]
        log["videoUrl"] = url
        mp4 = os.path.join(outdir, "dola_raw.mp4")
        req = urllib.request.Request(url, headers={
            "User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 "
                          "(KHTML, like Gecko) Chrome/157.0.0.0 Safari/537.36",
            "Referer": "https://www.dola.com/", "Accept": "*/*"})
        opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))
        with opener.open(req, timeout=180) as r, open(mp4, "wb") as f:
            while True:
                chunk = r.read(1 << 16)
                if not chunk:
                    break
                f.write(chunk)
        log["mp4Bytes"] = os.path.getsize(mp4)
        log["state"] = "downloaded"
        log["finished"] = time.strftime("%Y-%m-%d %H:%M:%S")
        json.dump(log, open(os.path.join(outdir, "_gen_log.json"), "w", encoding="utf-8"),
                  ensure_ascii=False, indent=1)
        print("saved", mp4, log["mp4Bytes"], "bytes", flush=True)


asyncio.run(main())
