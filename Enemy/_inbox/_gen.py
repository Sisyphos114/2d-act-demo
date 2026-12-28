# -*- coding: utf-8 -*-
"""
豆包「视频生成」全流程单次驱动：
    新建对话 → 进入视频生成 → 上传参考图 → 设参数(Fast/1:1/Ns)
    → 填 prompt → 确认生成 → 等出片 → 取 CDN 直链 → 下载

用法：
    python _gen.py --ref <基准图> --prompt <prompt.txt> --out <dest.mp4> [--sec 5] [--waits 20]

所有等待用轮询而非固定 sleep，网络慢也不会中途断。
"""
import argparse
import asyncio
import json
import os
import re
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp  # noqa: E402

SHOTS = os.path.join(os.path.dirname(os.path.abspath(__file__)), "_shots")
os.makedirs(SHOTS, exist_ok=True)
LOG = []


def log(msg):
    line = f"[{time.strftime('%H:%M:%S')}] {msg}"
    print(line, flush=True)
    LOG.append(line)


# ---------- DOM 定位表达式（以文本为准，抗 class 变化） ----------
E_INPUT = "[contenteditable=true][data-wb-input='1']"


async def _probe_once(probe=6.0):
    """独立短连接探活：上传参考图后页面主线程会被占住（Runtime.evaluate 120s 无响应）。

    ⚠️ 绝不能用主连接的 c.js 探 —— asyncio.wait_for 取消 recv 会让 websockets 连接
    进入不一致状态，后续所有调用全废。这里每次新建一条 ws，超时就丢。
    """
    import websockets as _ws
    try:
        url, _, _ = _cdp.page_ws()
    except Exception:
        return False
    try:
        ws = await asyncio.wait_for(_ws.connect(url, max_size=None, ping_interval=None), timeout=probe)
    except Exception:
        return False
    try:
        await ws.send(json.dumps({"id": 1, "method": "Runtime.evaluate",
                                  "params": {"expression": "1+1", "returnByValue": True}}))
        while True:
            m = json.loads(await asyncio.wait_for(ws.recv(), timeout=probe))
            if m.get("id") == 1:
                return m.get("result", {}).get("result", {}).get("value") == 2
    except Exception:
        return False
    finally:
        try:
            await ws.close()
        except Exception:
            pass


async def wait_page_idle(limit=300, probe=6.0, gap=4.0):
    """等页面主线程忙完（上传大图后豆包会阻塞一段时间）。2026-11-17 实测最长约 2 分钟。"""
    t0 = time.time()
    while time.time() - t0 < limit:
        if await _probe_once(probe):
            el = int(time.time() - t0)
            if el >= 4:
                log(f"  页面已空闲（等待 {el}s）")
            return True
        log(f"  页面忙，继续等（{int(time.time() - t0)}s）")
        await asyncio.sleep(gap)
    log("!! 页面长时间无响应")
    return False



async def mark_input(c):
    """
    页面上可能有多个 [contenteditable=true]（上传区、隐藏编辑器、真正的 prompt 框）。
    `querySelector` 只取第一个，取错了就表现为「insertText 全被吞、回读 0 字」——
    2026-10-19 掠夺者/Idle 连废 6 轮就是这个：抓到了不可见的那个。
    这里挑「可见且面积最大」的，打上 data-wb-input 标记，后续统一用它。
    """
    return await c.js("""(() => {
        const els = [...document.querySelectorAll('[contenteditable=true]')].filter(e => {
            const r = e.getBoundingClientRect();
            return r.width > 100 && r.height > 10;
        }).sort((a, b) => {
            const ra = a.getBoundingClientRect(), rb = b.getBoundingClientRect();
            return rb.width * rb.height - ra.width * ra.height;
        });
        document.querySelectorAll('[data-wb-input]').forEach(e => e.removeAttribute('data-wb-input'));
        if (!els.length) return false;
        els[0].setAttribute('data-wb-input', '1');
        return true;
    })()""")
# 2026-11-11：对话入口用 send-msg-btn，AI 创作页用 send-btn，两种都要能命中；
# 最后再按几何兜底（右下角 28~56px 的方按钮）。
E_SEND = ("""(function () {
    var b = document.querySelector('[class*="send-msg-btn"] button')
         || document.querySelector('button[class*="send-msg-btn"]')
         || document.querySelector('[class*="send-msg-btn"]')
         || document.querySelector('[class*="send-btn"] button')
         || document.querySelector('button[class*="send-btn"]')
         || document.querySelector('[class*="send-btn"]');
    if (b) return b;
    return [...document.querySelectorAll('button')].filter(function (x) {
        var r = x.getBoundingClientRect();
        return r.width >= 28 && r.width <= 56 && r.height >= 28 && r.height <= 56
            && (r.x + r.width / 2) > innerWidth * 0.72;
    }).sort(function (a, b) { return b.getBoundingClientRect().y - a.getBoundingClientRect().y; })[0];
})()""")
# 2026-11-12 新版 UI：参数 chip 变成「自动 · 10s」这种 button（没有 overflow-visible-item 那种
# 稳定 class 可依赖），而且上传参考图后 chip 的 y 会上移（564→555），写死坐标会点空。
# ⚠️ 必须用 textContent 而不是 innerText：上传参考图后 composer 会整块重建，
#    新节点在布局完成前 `innerText` 恒为空串（body.innerText 却已包含「自动 · 10s」），
#    用 innerText 过滤会一个都找不到 → 脚本报「未找到元素: 时长面板」并中止。
E_CHIP = ("[...document.querySelectorAll('button,[role=button],div,span')]"
          ".filter(e => { const t = (e.textContent || '').trim();"
          "  return /^(自动|\\d+:\\d+) · \\d+s$/.test(t); })"
          ".sort((a, b) => a.textContent.length - b.textContent.length)[0]")
E_MODEL_CHIP = ("[...document.querySelectorAll('*')]"
                ".find(e => /Seedance/.test(e.textContent || '')"
                " && (e.textContent || '').trim().length < 40 && e.children.length <= 1)")
# composer 左侧的 `+`：没有文字、没有 aria-label，只能以「模型 Seedance」那颗 chip 为
# 同基准行、取该行最靠左的无文字方按钮（右侧还有一个同尺寸的麦克风，靠 x 最小区分）。
E_PLUS = r"""(() => {
    const vh = innerHeight;
    const bases = [];
    for (const el of document.querySelectorAll('div,span,button')) {
        const t = (el.innerText || '').trim();
        if (t.length > 40) continue;
        if (/Seedance/.test(t) || /^自动\s*·\s*\d+\s*s$/.test(t) || /^\d+\s*s$/.test(t)) {
            const r = el.getBoundingClientRect();
            if (r.height > 10 && r.top > vh * 0.6) bases.push(r.y + r.height / 2);
        }
    }
    const pick = (baseY) => {
        const cand = [];
        for (const el of document.querySelectorAll('button,[role=button]')) {
            const r = el.getBoundingClientRect();
            if (r.width < 20 || r.width > 60 || r.height < 20 || r.height > 60) continue;
            if (baseY !== null && Math.abs(r.y + r.height / 2 - baseY) > 26) continue;
            if (baseY === null && r.top < vh * 0.86) continue;
            if (r.x < 320 || r.right > innerWidth || r.bottom > vh) continue;
            if ((el.innerText || '').trim()) continue;
            cand.push([Math.round(r.x + r.width / 2), Math.round(r.y + r.height / 2)]);
        }
        if (!cand.length) return null;
        cand.sort((a, b) => a[0] - b[0]);
        return cand[0];
    };
    for (const b of bases) { const r = pick(b); if (r) return r; }
    return pick(null);
})()"""
# 比例选项在浮层里，`offsetParent` 为 null（fixed 定位），只能按可见尺寸判断；
# 同时取**外接矩形最小**的那个（可选中最内层的方块，避免点到整行容器）
E_RATIO = ("[...document.querySelectorAll('button,[role=button],div,span')]"
           ".filter(e => (e.textContent || '').trim() === '1:1')"
           ".filter(e => { const r = e.getBoundingClientRect();"
           "  return r.width > 0 && r.height > 0; })"
           ".sort((a, b) => a.getBoundingClientRect().width - b.getBoundingClientRect().width)[0]")
# 2026-11-17：比例项是 7 个 80×56 的 BUTTON 方块（自动/3:4/4:3/9:16 一行，16:9/1:1/21:9 一行），
# 文字 `1:1` 是里面那层 78×18 的 SPAN。对 SPAN 派发合成指针事件时点击**不生效**
# （底栏一直是浮层保存的 21:9 · 15s）→ 必须取 BUTTON 本体、用真实鼠标点它的中心。
E_RATIO_TILE = r"""(() => {
  const cs = [];
  for (const e of document.querySelectorAll('button,[role=button]')) {
    if ((e.innerText || '').trim() !== '1:1') continue;
    const r = e.getBoundingClientRect();
    if (r.width < 40 || r.height < 40) continue;
    if (r.top < 0 || r.bottom > innerHeight) continue;
    cs.push([Math.round(r.x + r.width / 2), Math.round(r.y + r.height / 2),
             Math.round(r.width), Math.round(r.height)]);
  }
  if (!cs.length) return null;
  cs.sort((a, b) => b[2] * b[3] - a[2] * a[3]);
  return cs[0];
})()"""
E_PLAYER = ("document.querySelector('[class*=\"play-icon-wrapper\"]')"
            " || document.querySelector('[class*=\"video-player-wrapper\"]')")


# 2026-11-12 新版参数浮层：`Input.dispatchMouseEvent`（c.click_at）**点不动**浮层里的
# 比例方块与时长滑轨 —— 点完 aria 与高亮都不变，但脚本以为点了，最后按默认 10s/自动出片。
# 实测唯一有效手法是对目标元素派发完整指针事件序列（与打开参数面板同一套）。
TAP_JS = """const __tap = (b) => {
  const g = b.getBoundingClientRect();
  const o = { bubbles: true, cancelable: true, view: window, button: 0, buttons: 1,
              pointerId: 1, pointerType: 'mouse', isPrimary: true,
              clientX: g.x + g.width / 2, clientY: g.y + g.height / 2 };
  for (const t of ['pointerdown', 'mousedown', 'pointerup', 'mouseup', 'click']) {
    const C = t.startsWith('pointer') ? PointerEvent : MouseEvent;
    b.dispatchEvent(new C(t, o));
  }
  return [Math.round(g.x + g.width / 2), Math.round(g.y + g.height / 2)];
};"""


async def tap_el(c, expr, name, wait=1.5):
    """用指针事件序列点元素（真鼠标 click_at 对参数浮层无效）。"""
    xy = await c.js(f"(() => {{ {TAP_JS} const b = {expr}; if (!b) return null; return __tap(b); }})()")
    if not xy:
        log(f"  !! 未找到元素: {name}")
        return False
    await asyncio.sleep(wait)
    log(f"  指针点击 {name} @ {xy}")
    return True


async def composer_chip(c):
    """回读输入框底栏的参数 chip，返回 (ratio, sec) 或 (None, None)。

    这是**唯一可信的参数验收**：浮层里的按钮没有 aria-checked / data-state，
    点没点上只能靠底栏 chip 的文字反映出来。

    2026-11-17：新版把「1:1 · 4s」拆成了两颗独立 chip（`1:1` 和 `4s`），
    旧版是合并的一颗（`1:1 · 4s` / `自动 · 10s`）。两种都要能读。
    """
    items = await c.js("""(() => {
        const out = [];
        for (const e of document.querySelectorAll('button,[role=button],div,span')) {
            const t = (e.textContent || '').trim();
            if (!t || t.length > 16) continue;
            const r = e.getBoundingClientRect();
            if (r.width < 14 || r.height < 10) continue;
            // 2026-11-17：参数浮层罩在 composer 上方（实测浮层比例项 y≈807~863、
            // 时长气泡 y≈922，而底栏 chip 在 y≈984）。旧的 0.78 阈值会把浮层里的
            // 「21:9」「15s」当成底栏 chip 读回来 → 误报「参数未生效」。收到 0.93。
            if (r.top < innerHeight * 0.93) continue;
            if (/^\\d+:\\d+$/.test(t) || /^\\d+\\s*s$/.test(t)
                || /^(自动|\\d+:\\d+)\\s*·\\s*\\d+\\s*s$/.test(t)) out.push(t);
        }
        return out;
    })()""") or []
    ratio = sec = None
    for t in items:
        m = re.match(r"^(\d+):(\d+)$", t)
        if m:
            ratio = f"{m.group(1)}:{m.group(2)}"
            continue
        m = re.match(r"^(\d+)\s*s$", t)
        if m:
            sec = int(m.group(1))
            continue
        m = re.match(r"^(自动|(\d+):(\d+))\s*·\s*(\d+)\s*s$", t)
        if m:
            ratio = "自动" if m.group(1) == "自动" else f"{m.group(2)}:{m.group(3)}"
            sec = int(m.group(4))
    return ratio, sec


async def click_el(c, expr, name, wait=1.5):
    xy = await c.center_of(expr)
    if not xy:
        log(f"  !! 未找到元素: {name}")
        return False
    await c.click_at(*xy)
    await asyncio.sleep(wait)
    log(f"  点击 {name} @ {xy}")
    return True


async def send_msg(c, text, tag, wait=8.0):
    """发消息并**校验真的发出去了**。

    两个坑（都实测踩过）：
    ① 输入框为空时，右下角那个 36×36 的方按钮是**语音**按钮，`E_SEND` 的几何兜底会选中它 ——
       点击后编辑器被清空（看着像发了），但页面里没有这条消息，二次确认语就这样静默丢失。
    ② 验收不能只看 `document.body.innerText` —— **输入框里的草稿也算 body.innerText**，
       会把「还躺在输入框里没发出去」误判成已发出。必须同时要求编辑器里已经没有这段文字。
    """
    head = (text or "").strip()[:8]

    async def _sent():
        return await c.js("""(() => {
            const ed = document.querySelector('.ProseMirror')
                    || document.querySelector('[contenteditable=true]');
            const left = ed ? (ed.innerText || '').trim() : '';
            if (left.indexOf(%s) >= 0) return false;
            return document.body.innerText.indexOf(%s) >= 0;
        })()""" % (json.dumps(head), json.dumps(head))) if head else True

    async def _resume_queue():
        xy = await c.center_of("[...document.querySelectorAll('button,[role=button]')]"
                               ".filter(e => (e.innerText||'').trim() === '继续')[0]")
        if xy:
            await c.click_at(*xy)
            log("  检测到「队列已暂停」→ 已点「继续」")
            await asyncio.sleep(3)
            return True
        return False

    await asyncio.sleep(1.0)
    await click_el(c, E_SEND, "发送", wait=2.5)
    ok = await _sent()
    if not ok and await _resume_queue():
        ok = await _sent()
    if not ok:
        log("  !! 点击后未发出（疑似点到语音按钮）→ Enter 兜底")
        await c.js("(() => {const e=document.querySelector('.ProseMirror')||"
                   "document.querySelector('[contenteditable=true]'); if(e) e.focus(); return !!e;})()")
        await asyncio.sleep(0.4)
        await c.key("Enter", "Enter", 13)
        await asyncio.sleep(2.5)
        ok = await _sent()
        if not ok and await _resume_queue():
            ok = await _sent()
        log(f"  Enter 兜底后已发出 = {ok}")
    await asyncio.sleep(wait)
    return ok


async def close_param_panel(c):
    """收起参数浮层。

    2026-11-12 关键坑：**浮层开着时 composer 拿不到焦点，`Input.insertText` 写进去是 0 字**
    （实测：浮层开着 → 连续 3 次写入都是 0/1357；浮层一关 → 同样的 insertText 立刻写进「测试ABC」）。
    所以填 prompt 之前必须真的把它关掉，并且用 `[role=slider]` 消失来验收（它是浮层内的枢轴元素，
    浮层关着时该元素整个不在 DOM 里）。
    Esc 与点 (700,180) 都关不掉；实测**点面板右上方的空白区 (1000,150)** 有效。
    """
    pts = [(1000, 150), (1080, 620), (150, 300), (600, 110)]
    for i in range(7):
        if not await c.js("!!document.querySelector('[role=slider]')"):
            return True
        if i % 3 == 0:
            await c.key("Escape", "Escape", 27)
        else:
            await c.click_at(*pts[i % len(pts)])
        await asyncio.sleep(0.9)
    return not await c.js("!!document.querySelector('[role=slider]')")


async def set_seconds(c, sec, name="_tmp"):
    """把时长滑轨设到指定秒数。滑轨 4~15s，aria 0..11（0=4s，11=15s）。

    2026-11-12 新版浮层实测：像素坐标点击（c.click_at）**完全不生效**，
    aria 一直停在默认 6（=10s），于是每一条都按 10s 出片、白烧一倍时长。
    可靠手法是「focus 滑轨 + 键盘」：
      ① `slider.focus()`；
      ② 派发 keydown `Home` → 直接跳到最小 4s（这一步实测 6 → 0）；
      ③ 再按 `ArrowRight` × (sec-4) 逐格加。
    键盘事件要异步生效（同步读回还是旧值），每步之间留 0.35s 再回读 aria。
    """
    target = int(round(sec - 4.0))
    target = max(0, min(11, target))
    focused = await c.js("""(() => {
        const s = document.querySelector('[role=slider]');
        if (!s) return 'no-slider';
        s.focus();
        return document.activeElement === s ? 'focused' : 'not-focused';
    })()""")
    if focused != "focused":
        log(f"  !! 滑轨聚焦失败（{focused}）")
        return None
    await asyncio.sleep(0.3)
    await c.js("""(() => {
        const s = document.querySelector('[role=slider]');
        s.dispatchEvent(new KeyboardEvent('keydown', {key:'Home', code:'Home',
            keyCode:36, which:36, bubbles:true, cancelable:true}));
        return s.getAttribute('aria-valuenow');
    })()""")
    await asyncio.sleep(0.6)
    now = await c.js("document.querySelector('[role=slider]').getAttribute('aria-valuenow')")
    log(f"  滑轨 Home -> aria={now}（应 0 = 4s）")
    for _ in range(target):
        await c.js("""(() => {
            const s = document.querySelector('[role=slider]');
            s.dispatchEvent(new KeyboardEvent('keydown', {key:'ArrowRight', code:'ArrowRight',
                keyCode:39, which:39, bubbles:true, cancelable:true}));
            return 1;
        })()""")
        await asyncio.sleep(0.35)
    now = await c.js("document.querySelector('[role=slider]').getAttribute('aria-valuenow')")
    log(f"  时长 -> aria={now}（目标 {target} / {sec}s）")
    return now


async def wait_ready(c, tries=90, gap=1.0):
    """等页面真正可用（输入框挂上 DOM）。顺带把窗口提到最前，否则鼠标事件会被丢弃。"""
    try:
        await c.keep_alive()
    except Exception:
        try:
            await c.send("Page.bringToFront")
        except Exception:
            pass
    for i in range(tries):
        ok = await c.js("""(() => {
            const el = document.querySelector('[contenteditable=true]');
            if (!el) return false;
            const r = el.getBoundingClientRect();
            return r.width > 100 && r.height > 10;
        })()""")
        if ok:
            log(f"  页面就绪（{i+1}s）")
            return True
        await asyncio.sleep(gap)
    log("  !! 页面未就绪")
    return False


async def is_video_mode(c):
    """视频模式 = 底部出现「模型 Seedance …」chip（滑块只在面板展开时才有，不能用它判断）。

    2026-11-12 UI 改版坑：旧版 chip 的 class 里带 `overflow-visible-item`，新版没有
    （变成 `min-w-0 truncate whitespace-nowrap`）。按 class 判定会永远返回 False，
    而「视频生成」是 toggle —— 脚本以为没开，就再点两次把它关回去，最后判「无法进入视频生成模式」中止。
    改成只按可见文本判定，不依赖 class。
    """
    return await c.js("""(() => {
        return [...document.querySelectorAll('*')].some(e => {
            const t = (e.textContent || '').trim();
            if (!t.includes('Seedance') || t.length >= 40) return false;
            // 2026-11-30 新版 chip 变成「图标 + 文本」两层，children>1 才导致误判 False；
            // 放宽到 4，同时用宽度上限排除整条底栏大容器（>400px）
            if (e.children.length > 4) return false;
            const r = e.getBoundingClientRect();
            return r.width > 0 && r.height > 0 && r.width < 400;
        });
    })()""")


async def get_input_text(c):
    """回读输入框内容（用来校验 prompt 是否真的写进去了）"""
    return await c.js("""(() => {
        const el = document.querySelector("[contenteditable=true][data-wb-input='1']")
                || document.querySelector('[contenteditable=true]');
        return el ? (el.innerText || el.textContent || '') : '';
    })()""")


def _norm(s):
    return "".join((s or "").split())


PROBE_STATE = """(() => {
    const e = document.querySelector("[contenteditable=true][data-wb-input='1']")
           || document.querySelector('[contenteditable=true]');
    if (!e) return null;
    const r = e.getBoundingClientRect();
    if (r.width < 100 || r.height < 10) return null;
    e.focus();
    if (document.activeElement !== e) return null;
    return (e.innerText || '');
})()"""


PROBE_READ = """(() => {
    const e = document.querySelector("[contenteditable=true][data-wb-input='1']")
           || document.querySelector('[contenteditable=true]');
    return e ? (e.innerText || '') : '';
})()"""


async def wait_composer_ready(c, name="输入框", timeout=45):
    """等输入框**真的能吃字**再写。

    2026-11-12 实测（连废两轮额度的坑）：上传参考图后十几秒内 composer 还在处理图片，
    此时 `Input.insertText` 被静默吞掉 —— 回读恒为 0 字，连重试 3 次都一样，
    等一会儿再写就正常。所以发送前先做一次「写一个 x → 回读 → 清掉」的探针，
    探针过了才认为输入框可用。
    """
    t0 = time.time()
    n = 0
    while time.time() - t0 < timeout:
        n += 1
        state = await c.js(PROBE_STATE)
        if state is not None:
            await c.send("Input.insertText", text="x")
            await asyncio.sleep(0.7)
            after = await c.js(PROBE_READ)
            if after is not None and "x" in after:
                await c.js("""(() => {
                    const e = document.querySelector("[contenteditable=true][data-wb-input='1']")
                           || document.querySelector('[contenteditable=true]');
                    if (!e) return 0;
                    e.focus(); document.execCommand('selectAll'); document.execCommand('delete');
                    return 1;
                })()""")
                await asyncio.sleep(0.5)
                log(f"  {name} 就绪（{int(time.time() - t0)}s，探针写入成功）")
                return True
            if n <= 6:
                log(f"  探针第 {n} 次：写入前={state!r} 写入后={after!r}")
        elif n <= 6:
            log(f"  探针第 {n} 次：编辑器不可聚焦/不存在")
        await asyncio.sleep(1.5)
    log(f"  !! {name} 未就绪（{timeout}s 内一个字符都写不进去）")
    return False


async def confirm_safety(c, tag="confirm"):
    """「安全确认」版权承诺弹窗 → 点「确认」。

    2026-11-11 实测：豆包在发送后先弹这个弹窗（不是二次确认输入框）。
    旧流程只会往输入框打字，结果字打不进去、请求被当普通对话发出，
    模型回「当前没有可用的视频生成能力」——看起来像功能不可用，其实是没点确认。
    """
    xy = await c.js(r"""(() => {
        const t = document.body.innerText;
        if (!t.includes('安全确认')) return null;
        const bs = [...document.querySelectorAll('button,[role=button],div,span')]
            .filter(e => e.offsetParent && (e.innerText || '').trim() === '确认');
        if (!bs.length) return null;
        const b = bs.sort((a, b) => a.getBoundingClientRect().width - b.getBoundingClientRect().width)[0];
        const r = b.getBoundingClientRect();
        return [Math.round(r.x + r.width / 2), Math.round(r.y + r.height / 2)];
    })()""")
    if not xy:
        return False
    await c.click_at(*xy)
    await asyncio.sleep(2.5)
    log("  安全确认弹窗 → 已点「确认」")
    return True


async def clear_input(c):
    """把 prompt 框清空（确认语必须替换掉原 prompt，不是追加）。"""
    n = await c.js(r"""(() => {
        const e = document.querySelector("[contenteditable=true][data-wb-input='1']");
        if (!e) return -1;
        e.focus();
        document.execCommand('selectAll');
        document.execCommand('delete');
        return (e.innerText || '').trim().length;
    })()""")
    await asyncio.sleep(0.4)
    return n


async def ensure_typed(c, text, name, tries=3):
    """
    写入文本并**回读比对**。
    背景：豆包输入框是 ProseMirror，insertText 偶发吞掉整段（表现为页面照常发请求、
    但没有 prompt → 豆包自己编一个动作，白烧一条额度）。发送前必须校验。
    """
    want = _norm(text)
    for i in range(tries):
        await mark_input(c)
        cur = _norm(await get_input_text(c))
        if cur == want:
            log(f"  ✓ {name} 已写入（{len(cur)} 字）")
            return True
        log(f"  {name} 第 {i+1} 次写入（当前 {len(cur)}/{len(want)} 字）")
        await c.clear_input(E_INPUT)
        await asyncio.sleep(0.6)
        await c.focus_type(E_INPUT, text)
        await asyncio.sleep(2.0)
    cur = _norm(await get_input_text(c))
    if cur == want:          # 2026-10-19 修：tries=1 时末轮写入成功也会被误判失败
        log(f"  ✓ {name} 已写入（{len(cur)} 字，末轮生效）")
        return True
    log(f"  ✗ {name} 写入失败：期望 {len(want)} 字，实际 {len(cur)} 字")
    return False


async def card_seconds(c):
    """读「视频生成参数确认」卡片里写的秒数，用于确认时长设置真的生效了"""
    v = await c.js("""(() => {
        const t = document.body.innerText;
        const m = [...t.matchAll(/时长\\s*[:：]?\\s*(\\d+)\\s*秒/g)].map(x => x[1]);
        return m.length ? m[m.length - 1] : '';
    })()""")
    return v


# 2026-11-11 新发现的「静默耗尽」变体：豆包不弹额度窗，直接在对话里回一句
# 「当前免费体验套餐不可用于创作使用，可升级正式订阅」。视频根本不会开始生成，
# 旧版漏判会一路干等到超时。这是**套餐权限**，不是积分余额，脚本不代点升级按钮。
PLAN_BLOCK_RE = r"当前免费体验套餐不可用于创作使用|免费体验套餐不可用于创作|需升级正式订阅|可升级正式订阅，畅享创作|体验套餐不可用于创作"


async def quota_exhausted(c):
    """返回 '' / 'quota' / 'plan'：额度耗尽、积分配额、套餐权限三类闸门分开报。"""
    return await c.js(r"""(() => {
        const t = document.body.innerText;
        const plan = /%s/.test(t);
        const paid = /消耗付费额度|免费额度已用完|余额不足|额度用完了|额度已用完|升级你的订阅套餐|额度不足|积分不足|使用积分生成/.test(t);
        return plan ? 'plan' : (paid ? 'quota' : '');
    })()""" % PLAN_BLOCK_RE)


async def wait_video_done(c, tries, gap=15):
    """等出片；期间检测额度/套餐中断，立即返回而不是干等。

    2026-11-12：豆包新界面固定提示「预计等待 10 分钟」，实测一条 4s 片子用了 **5~6 分钟**，
    旧的 20 轮 × 15s = 300s 卡在临界点上，出现过「页面已经写『你的视频生成好了』、
    脚本却刚判 timeout」的假失败（视频真出了，只是没等到）。
    默认轮数已提到 40（=10 分钟），并且每 4 轮打一次点，方便判断是慢还是卡死。

    2026-11-13：免费体验套餐队列明显变慢，实测 **22 分钟**才出片；而且页面失焦会掉
    WebSocket 推送 —— 结果已落库但前端不显示，**刷新页面才看得到**。
    故默认轮数再提到 120（=30 分钟），并每 8 轮（2 分钟）强制刷新一次后立刻复查。
    """
    for i in range(tries):
        if await c.js("document.body.innerText.includes('生成好了')"):
            log(f"  ✓ 出片（第 {i+1} 次轮询）")
            return "done"
        q = await quota_exhausted(c)
        if q:
            log(f"  ✗ 闸门命中：{q}（视频不会开始生成）")
            return q
        if (i + 1) % 4 == 0:
            log(f"  … 等待中 {int((i+1)*gap)}s / {int(tries*gap)}s")
        await asyncio.sleep(gap)
        if (i + 1) % 8 == 0:
            try:
                await c.send("Page.reload", ignoreCache=False)
                for _ in range(12):
                    await asyncio.sleep(2)
                    if await c.js("!!document.querySelector('[contenteditable=true]')"):
                        break
                await c.keep_alive()
            except Exception as e:
                log(f"  刷新页面异常（忽略）: {str(e)[:60]}")
            if await c.js("document.body.innerText.includes('生成好了')"):
                log(f"  ✓ 刷新后出片文案出现（第 {i+1} 次轮询）")
                return "done"
    log("  !! 等待超时")
    return "timeout"


async def wait_text(c, needle, tries, gap=10, name=""):
    for i in range(tries):
        v = await c.js(f"document.body.innerText.includes({json.dumps(needle)})")
        if v:
            log(f"  ✓ {name or needle} 出现（第 {i+1} 次轮询）")
            return True
        await asyncio.sleep(gap)
    log(f"  !! 超时未出现: {name or needle}")
    return False


async def wait_video_src(c, tries=20, gap=3):
    """轮询 CDN 直链（http(s) 开头的 mp4）"""
    for i in range(tries):
        v = await c.js("""(() => {
            const s = [...document.querySelectorAll('video')]
                .map(x => x.currentSrc || x.src)
                .filter(u => u && /^https?:/.test(u));
            return s[0] || '';
        })()""")
        if v:
            log(f"  ✓ 拿到直链（{len(v)} 字符）")
            return v
        await asyncio.sleep(gap)
    log("  !! 未取到直链")
    return ""


def _curl_download(url, out, timeout=180):
    """curl 兜底下载。

    2026-11-15 实测：本机 python urllib 直连 `*-vdl.doubao.com` 一律
    `WinError 10060 连接超时`（6 次全废），但同一台机器的 curl 秒下成功 ——
    大概率是 urllib 不走系统代理。片子已经生成好了，绝不能因为下载器的问题判废。
    """
    import subprocess
    try:
        r = subprocess.run(
            ["curl", "-sL", "--max-time", str(timeout), "--retry", "3", "--retry-all-errors",
             "-o", out, url],
            capture_output=True, timeout=timeout + 30)
        if r.returncode == 0 and os.path.exists(out) and os.path.getsize(out) > 20000:
            log(f"  curl 兜底下载成功 {os.path.getsize(out) / 1048576:.2f} MB")
            return os.path.getsize(out)
        log(f"  curl 兜底失败 rc={r.returncode}, size="
            f"{os.path.getsize(out) if os.path.exists(out) else 0}")
    except Exception as e:
        log(f"  curl 兜底异常 {type(e).__name__}: {e}")
    return 0


async def download(url, out, retries=6, gap=6.0):
    """
    下载生成的 mp4。

    2026-10-23 加退避重试：`GET` 直链会返回 **HTTP 424 Failed Dependency** ——
    豆包侧视频还在转码、CDN 尚未就绪。此时直链已经能拿到（518 字符），
    但立刻下载必失败；等几秒再拉就正常了。
    原来没有重试，一次 424 就把整条 job 判 fail（视频其实已经生成，白烧一条额度）。
    """
    os.makedirs(os.path.dirname(os.path.abspath(out)), exist_ok=True)
    import http.client
    import urllib.request
    import urllib.error
    import time as _t

    headers = {
        "Referer": "https://www.doubao.com/",
        "User-Agent": "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 "
                      "(KHTML, like Gecko) Chrome/155.0.0.0 Safari/537.36",
    }
    last = None
    for i in range(max(1, retries)):
        try:
            req = urllib.request.Request(url, headers=headers)
            with urllib.request.urlopen(req, timeout=180) as r, open(out, "wb") as f:
                f.write(r.read())
            return os.path.getsize(out)
        except urllib.error.HTTPError as e:
            last = e
            # 424/403/404：转码未就绪或直链刚签发 → 等一等重试；其余直接抛
            if e.code in (424, 403, 404) and i < retries - 1:
                log(f"  下载 {e.code}（转码未就绪？）第 {i+1}/{retries} 次，等 {gap:.0f}s 重试")
                _t.sleep(gap)
                gap = min(gap * 1.5, 20.0)
                continue
            raise
        except (http.client.IncompleteRead, ConnectionError, TimeoutError, OSError) as e:
            # 2026-11-15：CDN 传到一半断连（IncompleteRead: 81920 bytes read, 307071 more
            # expected），原来只捕获 HTTPError → 整条 job 判 fail，片子其实已经生成好了。
            last = e
            if i < retries - 1:
                log(f"  下载中断（{type(e).__name__}）第 {i+1}/{retries} 次，等 {gap:.0f}s 重试")
                _t.sleep(gap)
                gap = min(gap * 1.5, 20.0)
                continue
            # urllib 彻底不行时切 curl（本机 urllib 直连 CDN 会 10060，curl 正常）
            sz = _curl_download(url, out)
            if sz:
                return sz
            raise
    if last:
        raise last
    return 0


async def click_video_btn(c):
    """点底部「视频生成」开关。

    2026-11-12 新版 chip 栏实测：**CDP 真实鼠标点击（Input.dispatchMouseEvent）完全无效** ——
    `document.elementFromPoint(565,564)` 命中的就是这个 BUTTON，点完页面毫无反应、连点三次等于没点，
    脚本于是判「无法进入视频生成模式」中止。同一位置改用 JS 原生 `.click()` 立刻生效（1.2s 后 chip 出现）。
    所以这一步必须走 JS 点击，不能复用 click_el。
    """
    ok = await c.js("""(() => {
        const arr = [...document.querySelectorAll('button,[role=button],div')]
            .filter(e => {
                if ((e.textContent || '').trim() !== '视频生成') return false;
                const r = e.getBoundingClientRect();
                // 2026-11-17：视口 1924x1044（DPI 缩放）时页面里有多处同名节点，
                // 侧边栏那个在 y≈820，底部工具条的才在 y≈989。
                // 旧逻辑「取宽度最小」会挑中侧边栏 → 点空、模式没进，但 is_video_mode 仍误报 True。
                return r.width > 20 && r.height > 12 && r.bottom <= innerHeight;
            })
            // 只看最底下那一排（底部工具栏），再取最窄的（避开发父容器）
            .sort((a, b) => b.getBoundingClientRect().top - a.getBoundingClientRect().top
                         || a.getBoundingClientRect().width - b.getBoundingClientRect().width)[0];
        if (!arr) return false;
        arr.click();
        return true;
    })()""")
    log(f"  JS 点击「视频生成」= {ok}")
    await asyncio.sleep(2)
    return ok


async def open_param_panel(c):
    """点「自动 · Ns」chip 打开参数面板。

    2026-11-12 新版 3.45.3 实测，坐标点击（无论点 rect 中心还是上半部 32% 处）都不可靠 ——
    chip 栏被右侧「创建画布」面板/透明覆盖层吃掉，CDP 真实鼠标落点经常不投递给 chip。
    **唯一稳定手法**：对 chip 元素派发完整指针事件序列
        pointerdown → mousedown → pointerup → mouseup → click（bubbles/cancelable/view:window）
    实测 `slider before False` → 派发 → `slider after True`。
    单独的 JS `.click()` 不够（React 侧监听的是 pointerdown）。
    过滤只能用 textContent（上传参考图后 composer 重建，innerText 还是空串）。
    """
    for attempt in range(4):
        await asyncio.sleep(2)
        xy = await c.js("""(() => {
            const b = [...document.querySelectorAll('button,[role=button],div,span')]
                .filter(e => {
                    const t = (e.textContent || '').trim();
                    // 2026-11-17：上传参考图后 chip 从「自动 · 10s」变成单纯的「4s」，
                    // 旧正则 ^(自动|\d+:\d+) · \d+s$ 一个都匹配不到 → 参数面板永远打不开。
                    return /^(自动\\s*·\\s*\\d+\\s*s|\\d+\\s*s)$/.test(t);
                })
                .sort((a, b) => a.getBoundingClientRect().width - b.getBoundingClientRect().width)[0];
            if (!b) return null;
            const g = b.getBoundingClientRect();
            if (g.width === 0) return null;
            const o = { bubbles: true, cancelable: true, view: window,
                        clientX: g.x + g.width * 0.5, clientY: g.y + g.height * 0.5 };
            for (const t of ['pointerdown', 'mousedown', 'pointerup', 'mouseup', 'click']) {
                const C = t.startsWith('pointer') ? PointerEvent : MouseEvent;
                b.dispatchEvent(new C(t, o));
            }
            return [Math.round(g.x + g.width * 0.5), Math.round(g.y + g.height * 0.32)];
        })()""")
        if not xy:
            log("  !! 未找到时长 chip")
            continue
        await asyncio.sleep(1.5)
        if await c.js("!!document.querySelector('[role=slider]')"):
            log(f"  参数面板已展开（指针事件序列，chip@{xy}）")
            return True
        # 兜底：坐标点击上半部（老手法，偶尔仍有效）
        await c.click_at(*xy)
        await asyncio.sleep(2.0)
        if await c.js("!!document.querySelector('[role=slider]')"):
            log(f"  参数面板已展开（坐标兜底，点 {xy}）")
            return True
        log(f"  面板未展开，第 {attempt+1} 次重试（chip@{xy}）")
    return False


async def run(args):
    async with _cdp.CDP() as c:
        # 1. 新对话（侧栏「新对话」→ 兜底直接 nav）
        log("① 新建对话")
        if args.skip_nav:
            log("  --skip-nav：沿用当前页面")
            await wait_ready(c)
        else:
            await c.nav("https://www.doubao.com/chat/")
            await asyncio.sleep(6)
            await wait_ready(c)
            # 等「为你推荐」这类异步块渲染完，避免点击时布局仍在重排
            await wait_text(c, "有什么我能帮你的吗", 8, gap=1, name="首页就绪")
            await asyncio.sleep(2)

        # 2. 视频生成模式（「视频生成」是 toggle，只能点一次，靠轮询判断是否生效）
        log("② 进入视频生成")
        # 2026-11-12：SPA 路由会保留右侧「创建画布」面板；它从 x≈640 起盖住整条底部 chip 栏，
        # 于是「自动 · 10s」的 rect 还在 (762,560)，但点击实际落在画布面板上 → 参数面板永远打不开。
        # 先按两次 Esc 收掉所有浮层。
        for _ in range(2):
            await c.key("Escape", "Escape", 27)
            await asyncio.sleep(0.8)
        for attempt in range(3):
            if await is_video_mode(c):
                break
            log(f"  第 {attempt+1} 次点击「视频生成」")
            await click_video_btn(c)
            for _ in range(12):
                if await is_video_mode(c):
                    break
                await asyncio.sleep(1)
        await wait_ready(c, tries=15)
        log(f"  视频模式 = {await is_video_mode(c)}")
        if not await is_video_mode(c):
            await c.shot(os.path.join(SHOTS, f"{args.tag}_nomode.png"))
            log("!! 无法进入视频生成模式，中止")
            return None

        # 3. 上传参考图 —— 必须走「点 + → 拦截文件选择器」，不能直塞 input[type=file]
        log("③ 上传参考图")
        # --ref none / - / text = 纯文字出片（不给参考图）。尘烟这类无定形特效必须走这条路：
        # 一旦喂了参考图，模型会照着参考图的形状画，把「尘」画成实心土块堆（2026-12-08 实测）。
        TEXT_ONLY = (not args.ref) or str(args.ref[0]).strip().lower() in ("none", "-", "text")
        if TEXT_ONLY:
            args.ref = []
            log("  纯文字出片：跳过参考图上传与挂图校验")
        else:
            plus = None
            for _ in range(8):            # 视频模式刚切过来时 chip 行还没渲染完
                plus = await c.js(E_PLUS)
                if plus:
                    break
                await asyncio.sleep(1.5)
            log(f"  composer 的 + 按钮 @ {plus}")
            if not plus:
                await c.shot(os.path.join(SHOTS, f"{args.tag}_noplus.png"))
                log("!! 定位不到 + 按钮，中止（未发送）")
                return None
            r = await c.upload_via_chooser(plus, list(args.ref))
            log(f"  upload -> {r} ({len(args.ref)} 张: {[os.path.basename(x) for x in args.ref]})")
            if not r.get("ok"):
                await c.shot(os.path.join(SHOTS, f"{args.tag}_nofile.png"))
                log("!! 文件选择器拦截失败，中止（未发送）")
                return None
            await asyncio.sleep(6)
            # 上传后页面主线程会被占住（豆包在读图），此时发 Runtime.evaluate 会干等 120s
            if not await wait_page_idle():
                log("!! 页面无响应，中止（未发送）")
                return None
            # 挂上参考图后底栏会从「自动 · 10s」变成「1:1 · Ns」；没变就是没挂上
            chk_ratio, chk_sec = await composer_chip(c)
            if chk_ratio is None:
                await c.shot(os.path.join(SHOTS, f"{args.tag}_noref.png"))
                log("!! 参考图未挂上（底栏仍是「自动 · 10s」），中止（未发送）")
                return None
            log(f"  参考图已挂上（底栏 {chk_ratio} · {chk_sec}s）")

        # 4. 填 prompt —— 必须排在「设置参数」**之前**。
        # 2026-11-12 实测：参数浮层一打开就把编辑器的真实输入焦点截走，
        # 浮层开着时 `Input.insertText` 写进去恒为 0 字（浮层一关同样的调用立刻写进「测试ABC」）；
        # 而且浮层怎么点都收不起来（Esc / 点空白 / 点别处 chip 全无效，只在 CDP 断开时自灭）。
        # 所以先写字、后调参数，绕开这道死结。
        log("④ 填写 prompt")
        await mark_input(c)
        if not await wait_composer_ready(c):
            await c.shot(os.path.join(SHOTS, f"{args.tag}_composer_dead.png"))
            log("!! 输入框一直吃不了字，中止（不发送）")
            return None
        await asyncio.sleep(0.5)
        if not await ensure_typed(c, args.prompt_text, "prompt"):
            await c.shot(os.path.join(SHOTS, f"{args.tag}_promptfail.png"))
            log("!! prompt 未写入，中止（不发送）")
            return None
        await asyncio.sleep(1)

        # 5. 参数：比例 + 时长（点开 chip 浮层）
        log("⑤ 设置参数")
        ratio, sec_now = await composer_chip(c)
        log(f"  底栏 chip 读数 = {ratio} · {sec_now}s（目标 1:1 · {args.sec}s）")
        # 2026-11-17 二轮：新版面板的比例项改成网格、滑轨 aria 映射也变了 —— 实测点「1:1」
        # 会落成 21:9 · 15s（`滑轨 Home -> aria=0` 却显示 15s）。既然 4~5s 都在合规区间，
        # 只要底栏已经是 1:1 且秒数落在 4~5s，就**绝不打开面板**（碰面板还会重建 composer、
        # 把已上传的参考图与 prompt 一起清掉）。
        if ratio == "1:1" and sec_now in (4, 5):
            log(f"  底栏参数 {ratio} · {sec_now}s 已合规（4~5s），跳过参数面板")
        else:
            panel_ok = await open_param_panel(c)
            if not panel_ok:
                await c.shot(os.path.join(SHOTS, f"{args.tag}_nopanel.png"))
                log("!! 参数面板打不开（可能额度已耗尽 / UI 变更），中止以免按默认 10s 浪费额度")
                return None

            # 比例：点 80×56 的按钮本体（真实鼠标），合成事件对 SPAN 无效
            tile = await c.js(E_RATIO_TILE)
            log(f"  比例 1:1 方块 @ {tile}")
            if not tile:
                await c.shot(os.path.join(SHOTS, f"{args.tag}_noratio.png"))
                log("!! 找不到 1:1 方块，中止")
                return None
            await c.click_at(tile[0], tile[1])
            await asyncio.sleep(1.5)
            # 选完比例浮层常自己收起 → 设时长前确认滑轨还在，没了就重开
            if not await c.js("!!document.querySelector('[role=slider]')"):
                log("  比例选完后浮层已自行收起 → 重开以设时长")
                if not await open_param_panel(c):
                    await c.shot(os.path.join(SHOTS, f"{args.tag}_nopanel.png"))
                    log("!! 参数面板重开失败，中止")
                    return None
            now = await set_seconds(c, args.sec)
            if now is None:
                await c.shot(os.path.join(SHOTS, f"{args.tag}_noslider.png"))
                log("!! 时长设置失败，中止")
                return None
            # 收起浮层再回读底栏（浮层里的文字会污染 chip 读数）
            for _ in range(2):
                await c.key("Escape", "Escape", 27)
                await asyncio.sleep(0.6)

        # 4.5 参数硬校验：浮层按钮没有 aria-checked，点了有没有生效**只能**看底栏 chip 文字。
        # 2026-11-12 之前就是漏了这一步，两份片子都按「自动 · 10s」出，白烧一倍时长。
        # chip 文字更新有 3~8s 延迟（2026-11-30 实测：滑轨 aria=0、页面 3s 后已显示
        # 1:1 · 4s，但脚本 3s 时读到 15s 就误判失败并中止，白等一轮）→ 改成轮询
        ratio, sec_now, tries = "", 0, 0
        for tries in range(1, 13):
            ratio, sec_now = await composer_chip(c)
            if ratio == "1:1" and sec_now in (4, 5):
                break
            await asyncio.sleep(1)
        log(f"  底栏 chip = {ratio} · {sec_now}s（目标 1:1 · {args.sec}s，轮询 {tries} 次）")
        # 4s 与 5s 同属合规区间（抽帧按去重挑帧，时长差 1s 不影响），只卡「不是 1:1」或「跑到 10s/15s」
        if ratio != "1:1" or sec_now not in (4, 5):
            await c.shot(os.path.join(SHOTS, f"{args.tag}_param_mismatch.png"))
            log(f"!! 参数未生效（{ratio} · {sec_now}s），中止以免出错误规格")
            return None

        # 5.6 浮层尽力收起（收不起来也不中止：prompt 已经写好了，只影响后面「点发送」，
        #     而 send_msg 自带 Enter 兜底，Enter 直接派发给编辑器，不受浮层遮挡影响）
        if await close_param_panel(c):
            log("  参数浮层已收起")
        else:
            log("  浮层仍开着 → 走 Enter 发送兜底")
            await c.shot(os.path.join(SHOTS, f"{args.tag}_panel_stuck.png"))

        # 模型校验（Fast 会被浏览器记住，不强制切换）
        chips = await c.js("""JSON.stringify([...document.querySelectorAll('div')]
            .filter(e => String(e.className).includes('overflow-visible-item')
                      && e.textContent.trim().length < 30)
            .map(e => e.textContent.trim()))""")
        log(f"  当前参数 chips = {chips}")

        # 5.7 发送前最后一道：参考图还在不在。
        # 2026-11-17 实测：点过参数面板 / composer 重建过之后，已上传的参考图会静默消失，
        # 照常发出去就变成纯文生视频（完全废片、额度照扣）。
        ref_n = await c.js("""(() => [...document.querySelectorAll('img')].filter(e => {
            const r = e.getBoundingClientRect();
            return r.width > 40 && r.height > 40 && r.top > innerHeight * 0.30;
        }).length)()""")
        log(f"  输入区参考图 {ref_n} 张（期望 {len(args.ref)}）")
        if (ref_n or 0) < len(args.ref):
            await c.shot(os.path.join(SHOTS, f"{args.tag}_noref.png"))
            log("!! 参考图已丢失，中止（否则会变成纯文生视频）")
            return None

        # 5.8 仅准备模式（--prepare-only）：参考图 / 参数 / prompt 全部就位后**停手**，
        #     不发消息、不点生成，等人自己按「发送」。用户 2026-12-01 明确要求。
        if getattr(args, "prepare_only", False):
            await c.shot(os.path.join(SHOTS, f"{args.tag}_prepared.png"))
            log("【仅准备·停手】参考图 + 参数 + prompt 已就位，**未发送**，等人手点")
            log(f"  参考图 = {[os.path.basename(x) for x in args.ref]}")
            log(f"  参数   = {ratio} · {sec_now}s（目标 1:1 · {args.sec}s）")
            log(f"  prompt = {os.path.basename(args.prompt)} / {len(args.prompt_text)} 字")
            open(os.path.join(SHOTS, f"{args.tag}_PREPARED.txt"), "w", encoding="utf-8").write(
                "\n".join(LOG))
            return "prepared"

        # 6. 发送
        log("⑥ 发送（第一遍：参数确认卡）")
        await send_msg(c, args.prompt_text, args.tag, wait=8)
        await c.shot(os.path.join(SHOTS, f"{args.tag}_sent1.png"))

        # 6.5 校验确认卡：prompt 是否留在气泡里 + 时长是否为目标值
        sec_in_card = await card_seconds(c)
        log(f"  确认卡时长 = {sec_in_card or '?'}s（目标 {args.sec}s）")
        if sec_in_card and int(sec_in_card) != args.sec:
            log(f"!! 时长设置未生效（{sec_in_card}s ≠ {args.sec}s），中止以免生成错误规格")
            return None
        bubble_ok = await c.js(
            f"document.body.innerText.includes({json.dumps(args.prompt_text[:24])})")
        log(f"  确认卡含 prompt 片段 = {bubble_ok}")
        if not bubble_ok:
            await c.shot(os.path.join(SHOTS, f"{args.tag}_nolprompt.png"))
            log("!! 气泡里看不到 prompt，疑似未带上，中止（不二次确认）")
            return None

        # 7. 二次确认：先处理「安全确认」弹窗，再走确认语
        log("⑦ 二次确认：开始生成")
        if await confirm_safety(c):
            await c.shot(os.path.join(SHOTS, f"{args.tag}_safety_ok.png"))
            left = await clear_input(c)
            log(f"  清空输入框 → 剩余 {left} 字")
        await mark_input(c)
        await wait_composer_ready(c, "输入框(二次确认)", timeout=20)
        if not await ensure_typed(c, "参数正确，开始生成", "确认语"):
            await c.shot(os.path.join(SHOTS, f"{args.tag}_confirmfail.png"))
            log("!! 确认语未写入，中止")
            return None
        await send_msg(c, "参数正确，开始生成", args.tag, wait=10)
        await c.shot(os.path.join(SHOTS, f"{args.tag}_sent2.png"))

        # 8. 等出片
        log("⑧ 等待出片")
        st = await wait_video_done(c, args.waits, gap=15)
        await c.shot(os.path.join(SHOTS, f"{args.tag}_done.png"))
        if st != "done":
            log(f"!! 出片失败: {st}")
            open(os.path.join(SHOTS, f"{args.tag}_{st}.txt"), "w", encoding="utf-8").write(
                "\n".join(LOG))
            return None

        # 9. 抓直链并下载
        #
        # 2026-11-12：豆包国内成品页**既没有 <video> 也没有 <canvas>**（performance 里也查不到 mp4），
        # 消息里只有一张 183×183 的封面 <img>，点开是「大图查看器」，下载按钮给的是封面 PNG。
        # 原来这段 `E_PLAYER.scrollIntoView()` 还会直接抛
        # `Runtime.evaluate: Object reference chain is too long`（表达式把 DOM 元素当返回值序列化）。
        # 现在统一交给 `_db_grab.py`：开 Network 监听 → 点封面 → 捕获 v26-vdl.doubao.com 的 mp4 直链 → 下载。
        log("⑨ 抓取直链并下载（_db_grab：Network 监听 + 点封面）")
        import subprocess
        here = os.path.dirname(os.path.abspath(__file__))
        rc = subprocess.call([sys.executable, "-u", os.path.join(here, "_db_grab.py"),
                              "--out", args.out])
        if rc != 0:
            log(f"!! 抓片失败 rc={rc}")
            await c.shot(os.path.join(SHOTS, f"{args.tag}_grabfail.png"))
            return None
        log(f"⑩ 下载完成: {args.out}")
        return args.out


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--ref", required=True, action="append",
                    help="参考图；可重复传多次，上传顺序 = 参数顺序")
    ap.add_argument("--prompt", required=True, help="prompt 文本文件路径")
    ap.add_argument("--out", required=True)
    ap.add_argument("--sec", type=int, default=5)
    ap.add_argument("--waits", type=int, default=120, help="出片轮询次数，120 次 × 15s ≈ 30 分钟（11-13 实测免费体验队列要 22 分钟）")
    ap.add_argument("--tag", default="gen")
    ap.add_argument("--chroma", default="blue", choices=["blue", "green"],
                    help="prompt 幕色占位符渲染口径，新角色一律 blue")
    ap.add_argument("--url-out", default="")
    ap.add_argument("--skip-nav", action="store_true", help="不新建对话，沿用当前页面")
    ap.add_argument("--prepare-only", action="store_true",
                    help="只上传参考图/设参数/填 prompt，停在发送前不动手（等人自己点）")
    a = ap.parse_args()

    # 2026-11-13：_gen.py 直连豆包此前**不渲染**幕色占位符，{screen}/{color} 是原样发给模型的，
    # 昨天 6 条能出蓝幕全靠参考图本身是蓝幕（侥幸）。统一走 chroma.render_prompt 唯一真源。
    _root = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
    sys.path.insert(0, os.path.join(_root, "Tools", "pipeline"))
    try:
        from chroma import render_prompt, prompt_is_rendered
        a.prompt_text = render_prompt(open(a.prompt, encoding="utf-8").read().strip(), a.chroma)
        if not prompt_is_rendered(a.prompt_text):
            raise RuntimeError("仍有未渲染的幕色占位符")
    except Exception as e:
        print("!! prompt 幕色渲染失败，中止（不发送）：", e)
        sys.exit(2)
    res = asyncio.run(run(a))
    if res and res != "prepared":
        open(os.path.join(SHOTS, f"{a.tag}_OK.txt"), "w", encoding="utf-8").write(
            "\n".join(LOG))
    print("RESULT:", res)


if __name__ == "__main__":
    main()
