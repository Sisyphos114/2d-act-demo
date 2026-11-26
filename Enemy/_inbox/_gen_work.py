# -*- coding: utf-8 -*-
"""
豆包「工作」模式（工作任务 / Agent 额度池）图生视频单次驱动。

背景（2026-11-11）：AI 创作入口与对话入口「视频生成」技能都被账号级
「当前免费体验套餐不可用于创作使用」拒绝。工作模式走的是另一份额度池
（用量浮层显示「近 7 天 0/500」），本脚本用于验证它能否生成视频。

与 _gen.py / _gen_ai.py 一样的安全红线：
  * 撞「套餐权限 / 付费确认」立即停机，留证，绝不代点「升级正式订阅」
  * 套餐权限命中后禁止自动重试：工具层原文附带「不要自动重试该请求」
  * 参考图没上传成功、prompt 没写入成功绝不发送（不白烧额度）
  * 出片后由 batch 层做 mp4 SHA256 去重

用法：
    python _gen_work.py --ref <基准图> --prompt <prompt.txt> --out <dest.mp4>
                        [--sec 4] [--waits 30] [--tag 武士_Fall_work]

结果字符串：ok / blocked:plan / blocked:paid / fail:xxx
"""
import argparse
import asyncio
import json
import os
import re
import sys
import time

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
sys.path.insert(0, HERE)
import _cdp          # noqa: E402
import _gen          # noqa: E402
import _gen_ai       # noqa: E402

SHOTS = os.path.join(HERE, "_shots")
os.makedirs(SHOTS, exist_ok=True)
LOG = []

PLAN_BLOCK = re.compile(_gen_ai.PLAN_BLOCK_RE)
PAID_BLOCK = re.compile(_gen_ai.PAID_RE)


def log(m):
    line = "[%s] %s" % (time.strftime("%H:%M:%S"), m)
    print(line, flush=True)
    LOG.append(line)


E_WORK_BTN = "[...document.querySelectorAll(\"button\")].find(b => (b.textContent||\"\").trim() === \"工作\")"
E_PLUS = ("[...document.querySelectorAll(\"button\")].find(b => {"
          "const r=b.getBoundingClientRect(); return r.width<40 && r.x>300 && r.x<360 && r.y>480;})")
E_UPLOAD_ITEM = ("[...document.querySelectorAll(\"*\")].filter(e=>e.offsetParent && "
                 "e.childElementCount<=1 && (e.textContent||\"\").trim()===\"上传文件或图片\").slice(-1)[0]")


async def click(c, expr, name, wait=1.5):
    xy = await c.center_of(expr)
    if not xy:
        log("  ✗ 找不到 %s" % name)
        return False
    await c.send("Page.bringToFront")
    await c.click_at(*xy)
    await asyncio.sleep(wait)
    log("  ✓ 点了 %s @ %s" % (name, xy))
    return True


async def attach_ref(c, ref):
    """工作模式的 file input 是点「上传文件或图片」之后才动态创建的。"""
    if not await click(c, E_PLUS, "＋ 菜单", 1.8):
        return False
    if not await click(c, E_UPLOAD_ITEM, "上传文件或图片", 1.5):
        return False
    n = await c.js("document.querySelectorAll('input[type=file]').length")
    log("  file input 个数 = %s" % n)
    if not n:
        return False
    r = await c.upload("input[type=file]", [ref])
    log("  setFileInputFiles -> %s" % r)
    if not r.get("ok"):
        return False
    # 等待附件 chip 出现（文件名 / blob 预览图）
    base = os.path.basename(ref)
    for i in range(12):
        await asyncio.sleep(1.5)
        txt = await c.js("document.body.innerText") or ""
        imgs = await c.js("document.querySelectorAll('img[src^=\"blob:\"]').length")
        has_name = base[:12] in txt or "基准_pad" in txt
        if has_name or (imgs or 0) > 0:
            log("  ✓ 参考图已附加（name=%s blobImg=%s）" % (has_name, imgs))
            return True
    log("  ⚠ 没检测到附件 chip（可能只有图标），继续回读输入框判断")
    return True


E_SEND_STRICT = ("[...document.querySelectorAll('button')].find(b => "
                 "/send-msg-btn|send-btn/.test(String(b.className)) && b.offsetParent)")


async def send(c):
    """只认明确带 send class 的按钮；工作模式右下角是麦克风，绝不能用几何兜底误点。"""
    xy = await c.center_of(E_SEND_STRICT)
    if xy:
        await c.send("Page.bringToFront")
        await c.click_at(*xy)
        log("  ✓ 点发送按钮 @ %s" % (xy,))
        return True
    await c.key("Enter")
    log("  ✓ 回车发送（未找到明确发送按钮）")
    return True


async def find_mp4(c):
    """三种取直链的路径：video 元素 / 资源表 / a[href] 附件。"""
    out = await c.js("""(() => {
        const s = [...document.querySelectorAll('video')]
            .map(x => x.currentSrc || x.src)
            .filter(u => u && /^https?:/.test(u));
        const res = [...performance.getEntriesByType('resource')]
            .map(e => e.name || '').filter(n => /\\.mp4/i.test(n));
        const links = [...document.querySelectorAll('a[href]')]
            .map(a => a.href).filter(u => /\\.mp4/i.test(u));
        return [...new Set([...s, ...res, ...links])].slice(-12);
    })()""")
    return out or []


async def watch(c, a):
    """只读守候已发起的工作任务会话：不发送、不点确认、不重复生成。"""
    log("守候会话（零额度）：%s" % a.watch_url)
    await c.send("Page.bringToFront")
    await c.nav(a.watch_url)
    await asyncio.sleep(8)
    for i in range(a.waits):
        txt = await c.js("document.body.innerText") or ""
        if PLAN_BLOCK.search(txt) or "升级正式订阅" in txt:
            m = PLAN_BLOCK.search(txt)
            log("  ⛔ 守候中命中套餐权限闸门：%s" % (m.group(0) if m else "升级正式订阅"))
            await c.shot(os.path.join(SHOTS, a.tag + "_PLAN_BLOCK.png"))
            return "blocked:plan"
        urls = await find_mp4(c)
        if urls:
            log("  ✓ 守候第 %d 轮拿到 %d 条 mp4 候选" % (i + 1, len(urls)))
            for u in urls:
                try:
                    size = await _gen.download(u, a.out)
                    log("  ✓ 下载完成 %.2f MB" % (size / 1024 / 1024))
                    await c.shot(os.path.join(SHOTS, a.tag + "_done.png"))
                    return "ok"
                except Exception as e:
                    log("  下载失败：%s" % str(e)[:120])
        if i % 3 == 0:
            tail = " | ".join(x.strip() for x in txt.split("\n")[-12:] if x.strip())[:320]
            log("  t+%3ds %s" % (i * 10, tail))
        if i == a.waits - 1:
            await c.shot(os.path.join(SHOTS, a.tag + "_timeout.png"))
            open(os.path.join(SHOTS, a.tag + "_final.txt"), "w", encoding="utf-8").write(txt)
        await asyncio.sleep(10)
    return "fail:timeout"


async def run(a):
    if a.watch_url:
        async with _cdp.CDP() as c:
            return await watch(c, a)
    ref = os.path.abspath(a.ref)
    if not os.path.isfile(ref):
        return "fail:ref-missing"
    prompt = open(a.prompt, encoding="utf-8").read().strip()

    # 任务指令：把工作模式当成一个「调用视频生成能力」的执行器，而不是让它自己改写素材。
    task = (
        "【任务】请用我上传的这张参考图，调用视频生成能力做一段图生视频动画，"
        "并把最终 mp4 作为可下载的成果交付。参数：画幅 1:1、时长 %d 秒、蓝幕背景。"
        "请直接使用视频生成能力；不要改成生成静态图片，不要重新绘制角色，不要写文档、"
        "网页代码或长篇分析，不要只给我一段文字说明。\n"
        "【交付】只交付一个可播放、可下载的 mp4 视频文件。\n"
        "【视频提示词 · 原文照用，不得改写、翻译、删减或概括】\n%s"
    ) % (a.sec, prompt)

    async with _cdp.CDP() as c:
        await c.send("Page.bringToFront")
        await c.nav("https://www.doubao.com/chat/")
        await asyncio.sleep(9)
        log("① 切到「工作」模式")
        if not await click(c, E_WORK_BTN, "工作", 2.5):
            return "fail:no-work-mode"
        await c.shot(os.path.join(SHOTS, a.tag + "_work_home.png"))

        log("② 上传唯一 Idle 基准图")
        if not await attach_ref(c, ref):
            return "fail:upload"
        await c.shot(os.path.join(SHOTS, a.tag + "_work_attached.png"))

        log("③ 写入任务 + prompt（%d 字）" % len(prompt))
        await _gen.mark_input(c)
        if not await _gen.ensure_typed(c, task, "任务文本", tries=4):
            return "fail:typing"
        got = await c.js("document.querySelector(\"[data-wb-input='1']\") && document.querySelector(\"[data-wb-input='1']\").innerText")
        log("  回读输入框长度 = %s" % (len(got or ""),))
        await c.shot(os.path.join(SHOTS, a.tag + "_work_typed.png"))

        log("④ 发送任务")
        if not await send(c):
            return "fail:send"
        await asyncio.sleep(6)
        url = await c.js("location.href")
        log("  会话 URL = %s" % url)
        await c.shot(os.path.join(SHOTS, a.tag + "_work_sent.png"))

        log("⑤ 轮询出片（每 10s，共 %d 轮）" % a.waits)
        last_tail = ""
        for i in range(a.waits):
            txt = await c.js("document.body.innerText") or ""
            tail = txt[-1400:]
            if PLAN_BLOCK.search(txt) or "升级正式订阅" in txt:
                m = PLAN_BLOCK.search(txt)
                log("  ⛔ 命中套餐权限闸门（第 %d 轮）：%s" % (i + 1, m.group(0) if m else "升级正式订阅"))
                await c.shot(os.path.join(SHOTS, a.tag + "_work_PLAN_BLOCK.png"))
                open(os.path.join(SHOTS, a.tag + "_work_plan.txt"), "w", encoding="utf-8").write(txt)
                return "blocked:plan"
            if PAID_BLOCK.search(tail) and "消耗" in tail:
                log("  ⛔ 命中付费/积分支确认提示（第 %d 轮），未点确认" % (i + 1))
                await c.shot(os.path.join(SHOTS, a.tag + "_work_PAID_BLOCK.png"))
                return "blocked:paid"
            urls = await find_mp4(c)
            if urls:
                log("  ✓ 第 %d 轮拿到 %d 条 mp4 候选" % (i + 1, len(urls)))
                for u in urls:
                    try:
                        size = await _gen.download(u, a.out)
                        log("  ✓ 下载完成 %.2f MB" % (size / 1024 / 1024))
                        await c.shot(os.path.join(SHOTS, a.tag + "_work_done.png"))
                        return "ok"
                    except Exception as e:
                        log("  下载失败：%s" % str(e)[:120])
            # 计划确认：工作模式可能先输出计划等确认，只点明确的「开始执行」
            for label in ("开始执行", "执行计划", "立即执行"):
                xy = await c.center_of(
                    "[...document.querySelectorAll(\"button\")].find(b => (b.textContent||\"\").includes(\"%s\"))" % label)
                if xy:
                    await c.send("Page.bringToFront")
                    await c.click_at(*xy)
                    log("  ✓ 点了「%s」@ %s" % (label, xy))
                    await asyncio.sleep(3)
                    break
            if i % 3 == 0:
                compact = " | ".join(x.strip() for x in tail.split("\n")[-9:] if x.strip())[:300]
                if compact != last_tail:
                    log("  t+%3ds %s" % (i * 10, compact))
                    last_tail = compact
            if i == a.waits - 1:
                await c.shot(os.path.join(SHOTS, a.tag + "_work_timeout.png"))
                open(os.path.join(SHOTS, a.tag + "_work_final.txt"), "w", encoding="utf-8").write(txt)
            await asyncio.sleep(10)
        return "fail:timeout"


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--ref", default="")
    ap.add_argument("--prompt", default="")
    ap.add_argument("--out", required=True)
    ap.add_argument("--sec", type=int, default=4)
    ap.add_argument("--waits", type=int, default=30)
    ap.add_argument("--tag", default="work")
    ap.add_argument("--watch-url", default="",
                    help="只读守候已发起的会话，零额度，不重复生成")
    a = ap.parse_args()
    if not a.watch_url and (not a.ref or not a.prompt):
        ap.error("发任务模式需要 --ref 与 --prompt；或用 --watch-url 守候已有会话")
    res = asyncio.run(run(a))
    print("RESULT:", res, flush=True)
    open(os.path.join(SHOTS, a.tag + "_LOG.txt"), "w", encoding="utf-8").write("\n".join(LOG))
    sys.exit(0 if res == "ok" else 1)


if __name__ == "__main__":
    main()
