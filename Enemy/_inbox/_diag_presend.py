# -*- coding: utf-8 -*-
"""
发送前全链路预演：导航 → 切视频 → 上传参考图 → 设参数 → 写 prompt → 截图退出。
**不点发送、不消耗任何额度。** 用来在真跑之前把「prompt 写不进去」这类问题挡住。

用法：
    E:/anaconda3/python.exe _diag_presend.py --ref <图> --prompt <txt> --sec 5 --tag x
"""
import argparse
import asyncio
import os
import sys
import time

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp
import _gen
import _gen_ai as G

SHOTS = os.path.join(os.path.dirname(os.path.abspath(__file__)), "_shots")
G.SHOTS = SHOTS
LOG = []


def log(m):
    line = f"[{time.strftime('%H:%M:%S')}] {m}"
    print(line, flush=True)
    LOG.append(line)


async def run(a):
    async with _cdp.CDP() as c:
        if not await G.gotoCratePage(c):
            return "fail:no-ai-page"
        await c.shot(os.path.join(SHOTS, f"{a.tag}_diag_page.png"))

        log("② 切到视频")
        if not await c.js(G.E_VIDEO_ACTIVE):
            if not await G.click_el(c, G.E_TAB_VIDEO, "视频标签", wait=2.5):
                return "fail:no-video-tab"
            await asyncio.sleep(1)
        if not await c.js(G.E_VIDEO_ACTIVE):
            return "fail:no-video-mode"
        log("  ✓ 已进入视频模式")

        log("③ 上传参考图")
        r = await c.upload("input[type=file]", [a.ref])
        log(f"  upload -> {r}")
        await asyncio.sleep(4)

        ok, why = await G.set_params(c, a.sec)
        log(f"  参数: {ok} / {why}")
        if not ok:
            await c.shot(os.path.join(SHOTS, f"{a.tag}_diag_paramfail.png"))
            return f"fail:param({why})"

        log("⑤ 填写 prompt（不发送）")
        await G.focus_composer(c)
        typed = await _gen.ensure_typed(c, a.prompt_text, "prompt")
        cur = await _gen.get_input_text(c)
        log(f"  回读 {len(''.join(cur.split()))} / 期望 {len(''.join(a.prompt_text.split()))} 字")
        await c.shot(os.path.join(SHOTS, f"{a.tag}_diag_filled.png"))
        if not typed:
            return "fail:prompt-not-typed"

        # 收尾：把预演写进去的 prompt 清掉，别留垃圾状态
        await c.clear_input("[contenteditable=true]")
        await asyncio.sleep(0.5)
        log("  已清空输入框（预演不发送）")
        return "ok:presend"


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--ref", required=True)
    ap.add_argument("--prompt", required=True)
    ap.add_argument("--sec", type=int, default=5)
    ap.add_argument("--tag", default="diag")
    a = ap.parse_args()
    a.prompt_text = open(a.prompt, encoding="utf-8").read().strip()
    res = asyncio.run(run(a))
    print("RESULT:", res)
    os.makedirs(SHOTS, exist_ok=True)
    open(os.path.join(SHOTS, f"{a.tag}_DIAGLOG.txt"), "w", encoding="utf-8").write("\n".join(LOG))
    sys.exit(0 if res.startswith("ok") else 1)


if __name__ == "__main__":
    main()
