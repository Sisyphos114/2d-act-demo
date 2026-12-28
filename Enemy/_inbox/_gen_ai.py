# -*- coding: utf-8 -*-
"""
豆包「AI 创作」入口的视频生成全流程（**默认只用每日免费视频额度**）。

与 _gen.py（对话 → 更多技能 → 视频生成）的区别：
  * 对话入口走「近 7 天总额度」，含 Agent/工作任务调用的额度池
  * AI 创作入口走「今日视频生成免费额度」，独立、每天刷新 ← 生产用这个

硬规则（默认）：一旦出现「免费额度已用完 / 将消耗付费额度 / 消耗积分」，
**立即中止，绝不点确认**。这是 2026-11-09 定的防擅自扣费红线。

显式解禁：只有调用方明确传 `--paid-credits` 才允许点确认继续（消耗用户积分）。
2026-11-11 12:40 用户主动授权「可以消耗我的豆包积分额度进行生成」，
batch.py 仅在该批次显式传此开关。CLI 不加开关时行为与以前完全一致。

用法：
    E:/anaconda3/python.exe _gen_ai.py --ref <图> --prompt <txt> --out <mp4> [--sec 5] [--tag x]
    # 用户授权消耗积分时追加：--paid-credits
"""
import argparse
import asyncio
import json
import os
import re
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp
import _gen  # 复用 ensure_typed / card_seconds / 下载等

SHOTS = os.path.join(os.path.dirname(os.path.abspath(__file__)), "_shots")
LOG = []


def log(m):
    line = f"[{time.strftime('%H:%M:%S')}] {m}"
    print(line, flush=True)
    LOG.append(line)


# 视频/图像 是"标签对"，选中态在 data-state=active 上。
# 2026-10-19 修：原来用 body.innerText 找占位文案「描述你想要的视频」判断模式——
# 豆包已把输入框换成 ProseMirror，占位文本不进 innerText，判断永远为假（会误报 no-video-mode）。
E_TAB_VIDEO = ("[...document.querySelectorAll('button')]"
               ".filter(b => (b.textContent || '').trim() === '视频')[0]")
E_VIDEO_ACTIVE = ("[...document.querySelectorAll('button')]"
                  ".some(b => (b.textContent || '').trim() === '视频'"
                  " && b.getAttribute('data-state') === 'active')")
E_RATIO = ("[...document.querySelectorAll('*')]"
           ".find(e => e.offsetParent && e.textContent.trim() === '1:1' && e.childElementCount <= 1)")
E_CHIP = ("[...document.querySelectorAll('div')]"
          ".find(e => String(e.className).includes('overflow-visible-item')"
          " && /自动|\\d+s/.test(e.textContent) && e.textContent.trim().length < 20)")
# 发送键。
# 2026-10-23 修：原来只按几何找（宽 28~52 + 中心 > innerWidth*0.82）。
# 豆包改版后视口变宽到 1694，发送按钮在 x=1365（中心 1383），
# 而 0.82 阈值算出来是 1389 —— **差 6px 没命中**，于是整晚卡在「未找到: 发送」。
# 现在优先用豆包自己的类名 `send-btn`（稳定得多），几何只做兜底，且阈值放宽到 0.72。
E_SEND = ("""(function () {
    var byCls = document.querySelector('[class*="send-btn"] button')
             || document.querySelector('button[class*="send-btn"]')
             || document.querySelector('[class*="send-btn"]');
    if (byCls) return byCls;
    return [...document.querySelectorAll('button')].filter(function (b) {
        var r = b.getBoundingClientRect();
        return r.width >= 28 && r.width <= 56 && r.height >= 28 && r.height <= 56
            && (r.x + r.width / 2) > innerWidth * 0.72
            && (r.y + r.height / 2) > innerHeight * 0.15;
    }).sort(function (a, b) { return b.getBoundingClientRect().y - a.getBoundingClientRect().y; })[0];
})()""")


# 付费 / 积分配额提示。2026-11-11 扩展：豆包「体验套餐」文案改成「积分」后，
# 原来的三条正则会漏判，漏判的后果是脚本以为没闸门、继续二次确认然后干等出片超时
# （即 2026-11-09 的「静默耗尽」假失败）。返回命中的文本片段而不是 bool，
# 方便日志里直接看到豆包到底说了什么；空字符串 = 没提示，兼容 `if await ...`。
PAID_RE = r"消耗付费额度|免费额度已用完|余额不足|将消耗[^\n]{0,24}积分|使用积分[^\n]{0,16}生成|积分[^\n]{0,10}不足|今日[^\n]{0,12}额度[^\n]{0,10}(用完|已用完|不足)|额度不足"

# 2026-11-11 新发现的「静默耗尽」变体：豆包不再弹额度窗，而是直接在对话里
# 回一句「当前免费体验套餐不可用于创作使用，可升级正式订阅，畅享创作。」+ 升级按钮。
# 这不是积分不足，是**套餐权限**硬阻塞；视频根本没开始生成，旧脚本会一路干等到超时。
# 「升级正式订阅」属于购买行为，脚本永远不代点 —— 与 --paid-credits 是否开启无关。
PLAN_BLOCK_RE = r"当前免费体验套餐不可用于创作使用|免费体验套餐不可用于创作|需升级正式订阅|可升级正式订阅，畅享创作"


async def plan_block_shown(c):
    return await c.js("""(() => {
        const m = document.body.innerText.match(/%s/g);
        return m ? m.join(" | ").slice(0, 300) : "";
    })()""" % PLAN_BLOCK_RE)


async def paid_prompt_shown(c):
    return await c.js("""(() => {
        const t = document.body.innerText;
        const re = /%s/g;
        const m = t.match(re);
        return m ? m.join(" | ").slice(0, 500) : "";
    })()""" % PAID_RE)


async def dump_paid_ui(c, tag):
    """撞闸门时留证：把弹窗区域的按钮文案、容器 class 打出来并截图。
    不点任何东西，零扣费。用于确认「确认按钮」到底叫什么、在哪个容器里。"""
    btns = await c.js("""[...document.querySelectorAll('button,[role="button"]')]
        .filter(b => b.offsetParent)
        .map(b => (b.textContent || '').trim())
        .filter(Boolean).slice(0, 60)""")
    boxes = await c.js("""[...document.querySelectorAll('div,section')]
        .filter(e => e.offsetParent && /积分|付费额度|余额不足|额度已用完/.test(e.textContent || '')
                  && (e.textContent || '').length < 900)
        .slice(-8)
        .map(e => ({cls: String(e.className).slice(0, 120),
                    txt: (e.textContent || '').trim().slice(0, 260)}))""")
    log(f"  [paid-ui] 按钮: {btns}")
    log(f"  [paid-ui] 弹窗容器: {boxes}")
    shot = os.path.join(SHOTS, f"{tag}_PAID_UI.png")
    await c.shot(shot)
    log(f"  [paid-ui] 截图 {shot}")
    return btns, boxes


async def confirm_paid_prompt(c, tag):
    """
    用户显式授权 --paid-credits 时才调用：点掉「用积分继续生成」的确认按钮。

    安全约束（防止误点发送键造成重复生成 / 二次扣费）：
      * 只在「含付费提示文案」的容器附近找按钮，不在整页乱点；
      * 按钮文案必须命中确认类关键词，且排除取消 / 关闭 / 返回 / 发送键类名；
      * 点之前先 dump + 截图留证，点不到就明确返回 False 让上层判失败。
    """
    btns, _ = await dump_paid_ui(c, tag)
    e = """(function () {
        const re = /积分|付费额度|余额不足|额度已用完/;
        const bad = /取消|关闭|返回|以后再说|知道了/;
        const good = /确认|确定|继续|立即|使用|开始生成|去生成/;
        const hosts = [...document.querySelectorAll('div,section,aside')]
            .filter(e => e.offsetParent && re.test(e.textContent || '')
                      && (e.textContent || '').length < 900);
        // 从最小容器往外找，优先取最贴近提示文案的那个弹窗
        hosts.sort((a, b) => (a.textContent || '').length - (b.textContent || '').length);
        for (const h of hosts.slice(0, 6)) {
            const cand = [...h.querySelectorAll('button,[role="button"]')]
                .filter(b => b.offsetParent
                          && !String(b.className || '').includes('send-btn')
                          && !(b.getAttribute('class') || '').includes('send-btn'))
                .map(b => ({ el: b, t: (b.textContent || '').trim() }))
                .filter(x => x.t && x.t.length <= 20 && !bad.test(x.t) && good.test(x.t));
            if (cand.length) return cand[0].el;
        }
        return null;
    })()"""
    xy = await c.center_of(e)
    if not xy:
        log("  ⛔ 找到了付费提示，但没定位到确认按钮 —— 不盲目点击，判失败")
        return False
    await c.send("Page.bringToFront")
    await c.click_at(*xy)
    await asyncio.sleep(2.5)
    log(f"  ✅ 已按用户授权点确认（消耗积分）@ {xy}；按钮候选: {btns}")
    await c.shot(os.path.join(SHOTS, f"{tag}_PAID_CONFIRMED.png"))
    return True


async def paid_gate(c, a, stage, state):
    """统一处理付费 / 积分配额闸门。

    返回 None = 放行；返回字符串 = 上层应立刻 return 的错误码。
    state 用来记住「本轮已点过确认」，避免第二道闸门把常驻提示当成新弹窗重复点。

    套餐权限闸门优先于积分闸门：那是订阅购买，不是扣积分，脚本一律停机不代点。
    """
    plan = await plan_block_shown(c)
    if plan:
        log(f"  ⛔ [{stage}] 套餐权限硬阻塞：{plan}")
        await dump_paid_ui(c, f"{a.tag}_{stage}_PLANBLOCK")
        await c.shot(os.path.join(SHOTS, f"{a.tag}_PLAN_BLOCK.png"))
        log("  ⛔ 视频不会开始生成；「升级正式订阅」属购买行为，脚本绝不代点")
        return "blocked:plan-required"

    shown = await paid_prompt_shown(c)
    if not shown:
        return None
    log(f"  ⚠ [{stage}] 检测到付费/积分配额提示：{shown}")
    if not a.paid_credits:
        await dump_paid_ui(c, f"{a.tag}_{stage}")
        await c.shot(os.path.join(SHOTS, f"{a.tag}_PAID_BLOCK.png"))
        log("  ⛔ 未获积分授权 —— 已拦截，绝不点确认（默认硬规则）")
        return "blocked:paid-quota"
    if state.get("confirmed"):
        log("  ↷ 本轮已点过积分确认，该提示是常驻文案，直接继续")
        return None
    if not await confirm_paid_prompt(c, f"{a.tag}_{stage}"):
        return "fail:paid-confirm-not-found"
    state["confirmed"] = True
    return None


async def click_el(c, expr, name, wait=1.5):
    xy = await c.center_of(expr)
    if not xy:
        log(f"  !! 未找到: {name}")
        return False
    # 窗口最小化时渲染被节流、Input 事件会被丢（坑 #3），每次点之前先提到前台
    await c.send("Page.bringToFront")
    await c.click_at(*xy)
    await asyncio.sleep(wait)
    log(f"  点击 {name} @ {xy}")
    return True


E_AI_LINK = ("[...document.querySelectorAll('a,div')].filter(e => e.offsetParent"
             " && e.textContent.trim() === 'AI 创作' && e.childElementCount <= 2)"
             ".sort((a,b) => a.textContent.length - b.textContent.length)[0]")
E_MORE = ("[...document.querySelectorAll('*')].filter(e => e.offsetParent"
          " && e.textContent.trim() === '更多' && e.childElementCount <= 2)[0]")
E_COLLAPSE = ("[...document.querySelectorAll('*')].filter(e => e.offsetParent"
              " && e.textContent.trim() === '收起' && e.childElementCount <= 2)[0]")


async def wait_el(c, expr, timeout=8.0):
    """轮询等元素出现（侧栏是懒渲染 + 有展开动画，固定 sleep 会踩空）"""
    t0 = time.time()
    while time.time() - t0 < timeout:
        if await c.js(f"!!({expr})"):
            return True
        await asyncio.sleep(0.5)
    return False


async def gotoCratePage(c):
    """
    直达 https://www.doubao.com/chat/create-image（= 侧栏「AI 创作」）。
    2026-10-19 改：原来走「点更多 → 点 AI 创作」，窗口最小化时展开动画被节流、
    侧栏展开状态又是持久化的，踩了就找不到入口。侧栏 <a> 的 href 就是 create-image，
    直达即可，不用点。
      ⚠ 不要用 /chat/create-video：那是「自由运镜/模板成片」另一个产品面，
        模型是 Seedance 2.0 Mini，走的不是同一份额度。
    """
    log("① 打开 AI 创作")
    await c.send("Page.bringToFront")
    await c.nav("https://www.doubao.com/chat/create-image")
    await asyncio.sleep(6)
    await _gen.wait_ready(c)

    ok = await wait_el(c, ("[...document.querySelectorAll('button')]"
                           ".some(b => (b.textContent || '').trim() === '视频')"), 30)
    if not ok:
        log("  !! 未落到 AI 创作页")
        await c.shot(os.path.join(SHOTS, "no_ai_page.png"))
    await asyncio.sleep(1)
    # 2026-11-15 血案：起点若在对话页，nav 之后 wait_ready 会超时、页面可能被重定向回
    # /chat/local_xxx；那时按钮文本 "视频" 会命中**对话页工具条的「视频生成」**，
    # E_VIDEO_ACTIVE 也判成已激活 → 整条 prompt 被当聊天需求处理，豆包只回文字不出片，
    # 白烧一轮（当晚连踩两次）。所以这里必须按 URL 复核，不在 /chat/create-image 就重试直达。
    href = (await c.js("location.href") or "")
    if "/chat/create-image" not in href:
        log(f"  !! 被重定向到 {href}，重试直达 AI 创作")
        await c.nav("https://www.doubao.com/chat/create-image")
        await asyncio.sleep(6)
        await _gen.wait_ready(c)
        await asyncio.sleep(1)
        href = (await c.js("location.href") or "")
        if "/chat/create-image" not in href:
            log(f"  !! 两次都没进 AI 创作页：{href}")
            await c.shot(os.path.join(SHOTS, "no_ai_page2.png"))
            return False
    return True


async def focus_composer(c):
    """
    用真实鼠标点一下输入框，把 ProseMirror 真正激活。
    2026-10-19 修：点过参数面板之后 DOM 焦点是虚的，此时 Input.insertText 会被静默丢弃
    （ensure_typed 回读 0 字、三次重试全废，且不会报错）。
    2026-10-19 二修：参数面板是个 popover，点完它焦点被 popover 抢走，
    再点输入框中心会被 popover 挡住（点了个寂寞）——所以**先 Esc 关 popover**，
    然后校验 document.activeElement 真的落在 contenteditable 上，不行再降级 JS focus。
    """
    await c.send("Page.bringToFront")
    for i in range(5):
        await esc(c)
        xy = await c.center_of("document.querySelector('[contenteditable=true]')")
        if xy:
            await c.click_at(*xy)
            await asyncio.sleep(0.8)
        ok = await c.js("!!(document.activeElement && document.activeElement.getAttribute('contenteditable') === 'true')")
        if not ok:
            await c.js("document.querySelector('[contenteditable=true]') && document.querySelector('[contenteditable=true]').focus()")
            await asyncio.sleep(0.5)
            ok = await c.js("!!(document.activeElement && document.activeElement.getAttribute('contenteditable') === 'true')")
        if ok and xy:
            return xy
        log(f"  聚焦失败，重试 {i + 1}")
        await asyncio.sleep(1.0)
    return None


# 时长轨道几何：2026-10-19 修。原来拿 slider.parentElement.parentElement 当轨道——
# 那个容器含 padding/标题，x 起点偏左，点出来的秒数跟目标对不上（点 5s 实际停在 7s）。
# 正确做法：以轨道两端的「4s」「15s」文字标签中心为锚点线性插值。
JS_TRACK = """(() => {
    const s = document.querySelector('[role=slider]');
    if (!s) return null;
    const b = s.getBoundingClientRect();
    const labs = [...document.querySelectorAll('*')]
        .filter(e => e.offsetParent && e.childElementCount <= 1);
    const l = labs.find(e => e.textContent.trim() === '4s');
    const r = labs.find(e => e.textContent.trim() === '15s');
    if (!l || !r) return null;
    const lb = l.getBoundingClientRect(), rb = r.getBoundingClientRect();
    return { x0: lb.x + lb.width / 2, x1: rb.x + rb.width / 2,
             y: b.y + b.height / 2, now: s.getAttribute('aria-valuenow') };
})()"""

JS_CHIP = """(() => {
    const e = [...document.querySelectorAll('div')]
        .find(e => String(e.className).includes('overflow-visible-item')
                && /\\d+s/.test(e.textContent) && e.textContent.trim().length < 20);
    return e ? e.textContent.trim() : '';
})()"""


async def esc(c, times=2):
    for _ in range(times):
        for t in ("keyDown", "keyUp"):
            await c.send("Input.dispatchKeyEvent", type=t, key="Escape", code="Escape",
                         windowsVirtualKeyCode=27, nativeVirtualKeyCode=27)
        await asyncio.sleep(0.4)


async def set_seconds(c, sec):
    want = str(sec - 4)          # aria 0~11 ↔ 4~15s
    for i in range(4):
        info = await c.js(JS_TRACK)
        if not info:
            await click_el(c, E_CHIP, "参数面板", wait=2.5)
            await asyncio.sleep(1)
            continue
        if info.get("now") == want:
            log(f"  时长已是 {sec}s")
            return True, f"{sec}s"
        t = min(1.0, max(0.0, (sec - 4.0) / 11.0))
        x = int(round(info["x0"] + (info["x1"] - info["x0"]) * t))
        y = int(round(info["y"]))
        await c.send("Page.bringToFront")
        await c.click_at(x, y)
        await asyncio.sleep(1.2)
        now = await c.js("document.querySelector('[role=slider]') && document.querySelector('[role=slider]').getAttribute('aria-valuenow')")
        log(f"  时长点击 x={x} -> aria={now}（目标 {sec}s）")
        if now == want:
            return True, f"{sec}s"
    return False, f"时长设不到 {sec}s"


async def set_params(c, sec):
    """点 chip 展开 → 1:1 → 秒数 → 关面板后读 chip 复核"""
    log("④ 设置参数")
    # 2026-12-03 修：click_el 找不到元素是**立即返回**，原来 4 次重试全挤在同一秒
    # （10:33:29 岩石巨人 Jump 就这么白丢一条）。改成轮询等 chip 渲染，最多 ~20s。
    # 仍然遵守红线：面板打不开就中止，绝不按默认 10s 空跑。
    panel = False
    for i in range(8):
        if await c.js("!!document.querySelector('[role=slider]')"):
            panel = True
            break
        if not await click_el(c, E_CHIP, "参数面板", wait=2.5):
            log(f"  参数 chip 未渲染（第 {i+1}/8），等 2.5s 再试")
            await asyncio.sleep(2.5)
            continue
        if await c.js("!!document.querySelector('[role=slider]')"):
            panel = True
            break
        log(f"  面板未展开，重试 {i+1}")
        await asyncio.sleep(1.5)
    if not panel:
        return False, "参数面板打不开"

    await click_el(c, E_RATIO, "1:1", wait=1.5)

    ok, why = await set_seconds(c, sec)
    if not ok:
        return False, why

    await esc(c)
    chip = await c.js(JS_CHIP)
    log(f"  复核 chip = {chip}")
    if f"{sec}s" not in chip:
        return False, f"chip={chip}"
    return True, f"chip={chip}"


async def click_composer_left(c):
    """
    点输入框**左端**而不是中心。
    2026-10-19 三修（根因）：参数面板是个 popover，Esc 关不掉它；而面板恰好盖住
    输入框中心 —— 中心坐标落在时长滑轨上，一点就把 5s 改成 7s（确认卡已实锤）。
    输入框 x 范围比面板宽，左端 60px 在面板之外：点它 = 面板 outside-click 关闭 + 输入框聚焦。
    """
    info = await c.js("""(() => {
        // 先挑「可见且面积最大」的 contenteditable 并打标（页面上不止一个）
        const all = [...document.querySelectorAll('[contenteditable=true]')].filter(e => {
            const r = e.getBoundingClientRect();
            return r.width > 100 && r.height > 10;
        }).sort((a, b) => {
            const ra = a.getBoundingClientRect(), rb = b.getBoundingClientRect();
            return rb.width * rb.height - ra.width * ra.height;
        });
        document.querySelectorAll('[data-wb-input]').forEach(e => e.removeAttribute('data-wb-input'));
        if (!all.length) return null;
        const el = all[0];
        el.setAttribute('data-wb-input', '1');
        const b = el.getBoundingClientRect();
        return { x: b.x, y: b.y, w: b.width, h: b.height };
    })()""")
    if not info:
        return None
    x = int(info["x"] + min(60, info["w"] / 2))
    y = int(info["y"] + info["h"] / 2)
    await c.send("Page.bringToFront")
    await c.click_at(x, y)
    await asyncio.sleep(0.8)
    return [x, y]


async def type_verified(c, text, name, tries=6):
    """
    聚焦 + 写入 + 回读的闭环重试。
    2026-10-19：单独靠 focus_composer 一次聚焦不够稳（activeElement 时好时坏），
    改成每轮都「真鼠标点输入框左端 → JS focus → insertText → 回读」，最多 6 轮。
    写入不成功绝不发送——宁可失败也不能白烧一条额度。
    """
    for i in range(tries):
        await click_composer_left(c)
        await c.js("(() => { const e = document.querySelector(\"[contenteditable=true][data-wb-input='1']\") || document.querySelector('[contenteditable=true]'); if (e) e.focus(); })()")
        await asyncio.sleep(0.4)
        if await _gen.ensure_typed(c, text, name, tries=1):
            return True
        log(f"  {name} 第 {i + 1} 轮未写入，重试")
    return False


async def chip_seconds_ok(c, sec):
    """发送前最后一道闸：chip 上的秒数必须还等于目标（防止中途被误点改掉）"""
    chip = await c.js(JS_CHIP)
    ok = bool(chip) and f"{sec}s" in chip
    log(f"  发送前 chip = {chip} {'✓' if ok else '✗ 与目标 ' + str(sec) + 's 不符'}")
    return ok


# ---------------------------------------------------------------------------
# 2026-11-14 血案：长 prompt（>500 字）把 composer 撑高，发送按钮被顶出视口；
# center_of() 给出元素自身坐标，click_at 落在视口外 → Input.dispatchMouseEvent
# 静默无效，但 click_el 仍返回 True。结果「⑥ 发送」根本没发出去，脚本继续把
# 「参数正确，开始生成」当成唯一用户消息发了 → 豆包只看到参考图，自拟一张
# 「蓝色团子轻轻弹跳并眨眼」的参数卡，脚本干等 30 分钟 fail:timeout。
# 现在发送后必须校验 [data-message-id] 节点数真的增加；不生效就滚按钮入视口
# 重点、再回车兜底，仍失败判 fail:send-not-effective（不烧额度、绝不重发）。
# ---------------------------------------------------------------------------
async def msg_count(c):
    v = await c.js("document.querySelectorAll('[data-message-id]').length")
    return int(v or 0)


async def visible_composer_len(c):
    """可见输入框里的字数；-1 表示当前 DOM 没有输入框（刷新/切页中）"""
    v = await c.js("""(() => {
        const els=[...document.querySelectorAll('[contenteditable],textarea,[role="textbox"]')]
            .filter(e=>e.offsetParent!==null);
        if(!els.length) return -1;
        return els.map(e=>(e.innerText||e.value||'').trim()).join('').length;
    })()""")
    return int(v if v is not None else -1)


async def _sent_ok(c, n0, u0, secs=15):
    """消息节点数增加 / create-image 跳到新会话 = 真的发出去了"""
    for _ in range(secs):
        await asyncio.sleep(1)
        n1 = await msg_count(c)
        if n1 > n0:
            log(f"  ✓ 已发出（消息节点 {n0}→{n1}）")
            return True
        u1 = await c.js("location.href") or ""
        if u0 and u1 and u1 != u0 and "create-image" not in u1:
            log(f"  ✓ 已发出（跳转到会话页 {u1[:60]}）")
            return True
    return False


async def send_checked(c, name, tries=3):
    n0 = await msg_count(c)
    u0 = await c.js("location.href") or ""
    log(f"  {name}：发送前消息节点 {n0}")
    for i in range(tries):
        # 输入框已清空就别再点第二次 —— 重复发送会白烧一条生成额度
        if i and await visible_composer_len(c) == 0:
            log(f"  ⚠ {name} 输入框已清空，判定已发出，不再重复发送")
            return True
        # 长 prompt 场景先把按钮滚回视口中部，避免 click_at 落在视口外
        await c.js("""(() => {
            const el = document.querySelector('[class*="send-btn"] button')
                    || document.querySelector('button[class*="send-btn"]')
                    || document.querySelector('[class*="send-btn"]');
            if (el && el.scrollIntoView) el.scrollIntoView({block:'center'});
        })()""")
        await asyncio.sleep(0.6)
        # 2026-11-21：CDP 鼠标点击落在发送按钮上**不再生效**（按钮未 disabled、坐标正确，
        # 但 dispatchMouseEvent 就是不触发提交，连点 3 次输入框仍有 1042 字）。
        # 实测 DOM 级 el.click() 一次就通 → 优先用 JS 点击，鼠标点击退为第二选择。
        js_clicked = await c.js("""(() => {
            const bs=[...document.querySelectorAll('button')]
                .filter(b=>(b.getAttribute('aria-label')||'')==='发送');
            if(!bs.length) return 'no-btn';
            bs[bs.length-1].click();
            return 'clicked';
        })()""")
        log(f"  {name} JS 点击 = {js_clicked}")
        if js_clicked == "clicked" and await _sent_ok(c, n0, u0):
            return True
        await click_el(c, E_SEND, name, wait=2.5)
        if await _sent_ok(c, n0, u0):
            return True
        log(f"  {name} 第 {i+1} 次点击未生效，改用回车兜底")
        await c.js("(() => { const e=document.querySelector(\"[contenteditable=true][data-wb-input='1']\") || document.querySelector('[contenteditable=true]'); if (e) e.focus(); })()")
        await asyncio.sleep(0.5)
        await c.send("Page.bringToFront")
        await c.key("Enter")
        if await _sent_ok(c, n0, u0):
            return True
    return False


async def card_count(c):
    v = await c.js("(document.body.innerText.split('视频生成参数确认').length - 1)")
    return int(v or 0)


async def settle_after_confirm(c, timeout=75):
    """二次确认后分类：已出片/已排队 → 直接进等待；又回一张参数卡 → 再补一次确认。"""
    n0 = await card_count(c)
    t0 = time.time()
    while time.time() - t0 < timeout:
        t = await c.js("document.body.innerText") or ""
        if "生成好了" in t:
            return "done"
        if any(k in t for k in ("预计等待", "正在生成", "生成中", "排队中", "生成视频中")):
            return "queued"
        if await card_count(c) > n0:
            return "new-card"
        await asyncio.sleep(3)
    return "unknown"


def probe_video(path, sec):
    """下载后验片：时长与画幅必须对得上，防止抓到页面上别的视频。

    2026-11-15 血案：从别的会话页抓到「橘猫草地行走」10s / 16:9 的旧片，
    当成 4s / 1:1 的骷髅兵 Death 存进 _outbox，抽帧后去重只剩 1 帧才发现。
    """
    try:
        import cv2
    except Exception:
        return ""            # 没 cv2 就不拦，别因环境问题卡住出片
    cap = cv2.VideoCapture(path)
    if not cap.isOpened():
        return "打不开"
    fps = cap.get(cv2.CAP_PROP_FPS) or 0
    n = cap.get(cv2.CAP_PROP_FRAME_COUNT) or 0
    w = cap.get(cv2.CAP_PROP_FRAME_WIDTH) or 0
    h = cap.get(cv2.CAP_PROP_FRAME_HEIGHT) or 0
    cap.release()
    dur = (n / fps) if fps else 0
    ratio = (w / h) if h else 0
    tag = f"{dur:.1f}s {int(w)}x{int(h)} 比例{ratio:.2f}"
    if not (sec - 1.6 <= dur <= sec + 3.5):
        return f"时长不符（{tag}，目标 {sec}s）"
    if abs(ratio - 1) > 0.18:
        return f"画幅不符（{tag}，目标 1:1）"
    log(f"  ✓ 验片通过 {tag}")
    return ""


async def run(a):
    gate_state = {}   # 记住本轮是否已经点过积分确认，避免两道闸门重复扣费
    async with _cdp.CDP() as c:
        if not await gotoCratePage(c):
            return "fail:no-ai-page"
        await c.shot(os.path.join(SHOTS, f"{a.tag}_ai_page.png"))

        log("② 切到视频")
        # 已经是视频模式就别再点（是个标签对，重复点会来回切）
        if not await c.js(E_VIDEO_ACTIVE):
            if not await click_el(c, E_TAB_VIDEO, "视频标签", wait=2.5):
                return "fail:no-video-tab"
            await asyncio.sleep(1)
        if not await c.js(E_VIDEO_ACTIVE):
            log("  !! 未进入视频模式")
            await c.shot(os.path.join(SHOTS, f"{a.tag}_nomode.png"))
            return "fail:no-video-mode"

        # 2026-11-18：参数面板挪到上传参考图**之前**。
        # 上传参考图后豆包前端偶尔会 hung（Runtime.evaluate 全超时），
        # 而设参数有多步 CDP 调用，正好撞上 hung → 还没填 prompt 就死了。
        # 参数面板不依赖参考图，先设好；上传后只剩「填 prompt + 发送」两步，赶在 hung 前发出去。
        ok, why = await set_params(c, a.sec)
        if not ok:
            await c.shot(os.path.join(SHOTS, f"{a.tag}_paramfail.png"))
            return f"fail:param({why})"

        if a.ref:
            log("③ 上传参考图")
            r = await c.upload("input[type=file]", [a.ref])
            log(f"  upload -> {r}")
            await asyncio.sleep(3)
        else:
            log("③ 无参考图（纯文字出片，避开上传后页面 hung 的问题）")

        log("⑤ 填写 prompt")
        if not await type_verified(c, a.prompt_text, "prompt"):
            await c.shot(os.path.join(SHOTS, f"{a.tag}_promptfail.png"))
            return "fail:prompt-not-typed"
        if not await chip_seconds_ok(c, a.sec):
            await c.shot(os.path.join(SHOTS, f"{a.tag}_chipfail.png"))
            return "fail:chip-seconds"

        # 最后一道保险：发送前必须仍在 AI 创作页。
        # 对话页里发同样的 prompt 会被当成「帮我写提示词」聊天，豆包只回文字、不出片。
        href_before_send = await c.js("location.href") or ""
        if "/chat/create-image" not in href_before_send:
            log(f"  !! 发送前已离开 AI 创作页：{href_before_send}")
            await c.shot(os.path.join(SHOTS, f"{a.tag}_leftcrate.png"))
            return "fail:left-crate-page"

        log("⑥ 发送")
        if not await send_checked(c, "prompt 发送"):
            await c.shot(os.path.join(SHOTS, f"{a.tag}_sendfail.png"))
            return "fail:send-not-effective"
        await c.shot(os.path.join(SHOTS, f"{a.tag}_sent1.png"))

        # 关键闸门：默认绝不消耗付费额度；仅 --paid-credits 显式授权才点确认
        g = await paid_gate(c, a, "sent1", gate_state)
        if g:
            return g

        # 确认卡是异步渲染的，等它出现；若豆包直接进队列就跳过二次确认。
        # 2026-11-15 实测：换账号后豆包**拖到 9 分钟才回卡**，原来只等 90s（30×3s）→
        # 判成「未出确认卡」直接进等待，永远等不到片子，最后从别的会话页抓到一只猫的视频
        # 当成本条成片。改为最长等 10 分钟（40×15s）。
        need_confirm = False
        conv_url = ""
        for _ in range(40):
            await asyncio.sleep(15)
            href = await c.js("location.href") or ""
            # 只认真正的会话 id（/chat/<数字>）。新建会话瞬间地址是 /chat/local_xxxx，
            # 那是**草稿占位**：2026-12-07 魔女 Death 就是把它当本会话记下来，
            # 之后「导航回去」导到了草稿、抓回上一条（Hurt）的视频，md5 完全相同。
            if not conv_url and re.search(r"/chat/\d{8,}", href):
                conv_url = href.split("?")[0]
                log(f"  本会话 {conv_url}")
            t = await c.js("document.body.innerText") or ""
            if "确认后我再开始生成视频" in t:
                need_confirm = True
                break
            if "生成好了" in t or any(k in t for k in ("预计等待", "生成中", "排队中", "生成视频中")):
                log("  未出确认卡，已进入生成队列 —— 跳过二次确认")
                break
        else:
            log("  !! 10 分钟内既没回确认卡也没进队列（继续按等待处理）")
        if not conv_url:
            for _ in range(30):
                href = await c.js("location.href") or ""
                if re.search(r"/chat/\d{8,}", href):
                    conv_url = href.split("?")[0]
                    log(f"  本会话 {conv_url}")
                    break
                await asyncio.sleep(2)
            if not conv_url:
                log("  !! 拿不到真实会话 id（仍是 local_ 草稿），本条不做「导航回去」")

        if need_confirm:
            sec_card = await _gen.card_seconds(c)
            log(f"  确认卡时长 = {sec_card or '?'}s（目标 {a.sec}s）")
            if sec_card and int(sec_card) != a.sec:
                return f"fail:wrong-seconds({sec_card})"
            direction = await c.js("""(() => {const t=document.body.innerText; const i=t.lastIndexOf('创作方向'); return i>=0 ? t.slice(i, i+120) : ''})()""")
            log(f"  确认卡创作方向：{(direction or '').replace(chr(10), ' ')[:110]}")
        # prompt 必须真进会话气泡，否则豆包会按参考图自拟动作（2026-11-14 血案）
        if not await c.js(f"document.body.innerText.includes({json.dumps(a.prompt_text[:24])})"):
            return "fail:prompt-not-in-bubble"

        if need_confirm:
            log("⑦ 二次确认")
            for k in range(3):
                if not await type_verified(c, "参数正确，开始生成", "确认语"):
                    return "fail:confirm-not-typed"
                if not await send_checked(c, "确认语发送"):
                    return "fail:confirm-not-sent"
                await c.shot(os.path.join(SHOTS, f"{a.tag}_sent2_{k+1}.png"))
                g = await paid_gate(c, a, f"sent2_{k+1}", gate_state)
                if g:
                    return g
                stt = await settle_after_confirm(c)
                log(f"  确认后状态：{stt}")
                if stt != "new-card":
                    break
                log("  ↻ 豆包又回了一张参数确认卡，补一次确认（不重发 prompt）")

        # 页面必须仍停在本条会话：用户可能在浏览器里点去别的历史会话，
        # 2026-11-15 就是这样把「生成橘猫草地行走视频」的旧片当成本条成片抓走的。
        if conv_url:
            href = await c.js("location.href") or ""
            if not href.startswith(conv_url):
                log(f"  ⚠ 当前页不是本会话（{href[:70]}），导航回去")
                await c.send("Page.navigate", url=conv_url)
                for _ in range(15):
                    await asyncio.sleep(2)
                    if await c.js("!!document.querySelector('[contenteditable=true]')"):
                        break
                await c.keep_alive()

        log("⑧ 等待出片")
        st = await _gen.wait_video_done(c, a.waits, gap=15)
        await c.shot(os.path.join(SHOTS, f"{a.tag}_done.png"))
        if st != "done":
            return f"fail:{st}"

        # 「生成好了」必须是本条 prompt 的回执（同页可能残留别的会话的旧文案）
        snippet = json.dumps(a.prompt_text[:24])
        if not await c.js(f"document.body.innerText.includes({snippet})"):
            log("  ⚠ 『生成好了』不在本条会话里，刷新后重判")
            try:
                await c.send("Page.reload", ignoreCache=False)
                await asyncio.sleep(12)
                await c.keep_alive()
            except Exception:
                pass
            if not await c.js(f"document.body.innerText.includes({snippet})"):
                await c.shot(os.path.join(SHOTS, f"{a.tag}_wrongconv.png"))
                return "fail:wrong-conversation"

        log("⑨ 取直链")
        # 2026-10-19 修：原来 center_of(E_PLAYER) 偶发抛「Object reference chain is too long」
        # 直接崩掉整条链路（视频明明已生成）。改成纯数字坐标 + try/except 兜底。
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
                log(f"  点击播放器 @ {xy}")
                await asyncio.sleep(5)
        except Exception as e:
            log(f"  播放器点击异常（继续试直链）: {e}")
        url = await _gen.wait_video_src(c)
        if not url:
            return "fail:no-url"

        size = await _gen.download(url, a.out)
        log(f"⑩ 下载完成 {a.out} ({size/1024/1024:.2f} MB)")
        bad = probe_video(a.out, a.sec)
        if bad:
            log(f"  ✗ 片子不合格：{bad}")
            try:
                os.replace(a.out, a.out.replace(".mp4", ".rejected.mp4"))
            except OSError:
                pass
            return f"fail:bad-video({bad})"
        if a.url_out:
            open(a.url_out, "w", encoding="utf-8").write(url)
        return "ok"


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--ref", default="", help="参考图；留空 = 纯文字出片")
    ap.add_argument("--prompt", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--sec", type=int, default=5)
    ap.add_argument("--waits", type=int, default=20)
    ap.add_argument("--tag", default="ai")
    ap.add_argument("--url-out", default="")
    ap.add_argument("--paid-credits", action="store_true",
                    help="显式解禁：允许点确认消耗用户积分（默认关闭，绝不点确认）")
    ap.add_argument("--chroma", default="", choices=["", "blue", "green"],
                    help="prompt 幕色占位符渲染口径；留空 = 按 --ref 路径里的 _bluescreen/_greenscreen 推断")
    a = ap.parse_args()
    a.prompt_text = open(a.prompt, encoding="utf-8").read().strip()
    # 2026-11-26：本入口此前**不渲染** {screen}/{color}，占位符原样发给模型；
    # 08/09 能出对幕色全靠参考图本身带幕，属侥幸。与 _gen.py 统一走 chroma 唯一真源。
    sys.path.insert(0, os.path.join(os.path.dirname(os.path.dirname(os.path.dirname(
        os.path.abspath(__file__)))), "Tools", "pipeline"))
    chroma_kind = a.chroma
    if not chroma_kind:
        r = (a.ref or "").replace("\\", "/").lower()
        chroma_kind = "blue" if "_bluescreen" in r else ("green" if "_greenscreen" in r else "blue")
    try:
        from chroma import render_prompt, prompt_is_rendered
        a.prompt_text = render_prompt(a.prompt_text, chroma_kind)
        if not prompt_is_rendered(a.prompt_text):
            raise RuntimeError("仍有未渲染的幕色占位符")
        LOG.append(f"prompt 幕色渲染：chroma={chroma_kind}（已替换 {{screen}}/{{color}}）")
    except Exception as e:
        print("!! prompt 幕色渲染失败，中止（不发送）：", e)
        sys.exit(2)
    res = asyncio.run(run(a))
    print("RESULT:", res)
    os.makedirs(SHOTS, exist_ok=True)
    open(os.path.join(SHOTS, f"{a.tag}_LOG.txt"), "w", encoding="utf-8").write("\n".join(LOG))
    sys.exit(0 if res == "ok" else 1)


if __name__ == "__main__":
    main()
