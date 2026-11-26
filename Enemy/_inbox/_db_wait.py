# -*- coding: utf-8 -*-
"""豆包国内线：等出片 → 抓直链 → 下载。用法：
   python _db_wait.py --out <mp4路径> [--tries 40] [--gap 10]
"""
import argparse, asyncio, os, sys, time
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _cdp import CDP

PLAN = "当前免费体验套餐不可用于创作使用"
QUOTA = "额度用完了|免费额度已用完|额度不足|积分不足|使用积分生成|消耗付费额度|余额不足"


def log(*a):
    print(time.strftime("[%H:%M:%S]"), *a, flush=True)


async def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", required=True)
    ap.add_argument("--tries", type=int, default=40)
    ap.add_argument("--gap", type=int, default=10)
    ap.add_argument("--reload-every", type=int, default=0,
                    help="每 N 轮刷新一次页面；豆包在页面失焦时会掉 WebSocket 推送，"
                         "结果已落库但前端不显示，刷新才能看到（2026-11-13 实测）")
    a = ap.parse_args()
    async with CDP() as c:
        for i in range(a.tries):
            hit = await c.js("document.body.innerText.includes('生成好了')")
            if hit:
                log(f"✓ 出片文案（第 {i+1} 轮）")
                break
            st = await c.js(r"""(() => {
                const t = document.body.innerText;
                if (/%s/.test(t)) return 'plan';
                if (/%s/.test(t)) return 'quota';
                if (/生成失败|无法生成|换个话题/.test(t)) return 'fail';
                return '';
            })()""" % (PLAN, QUOTA))
            if st:
                log(f"✗ 闸门命中：{st}")
                return 2
            await asyncio.sleep(a.gap)
            if a.reload_every and (i + 1) % a.reload_every == 0:
                log(f"  ↻ 刷新页面（第 {i+1} 轮后，防推送丢失）")
                try:
                    await c.send("Page.reload", ignoreCache=False)
                except Exception as e:
                    log(f"  reload 异常 {e}")
                for _ in range(15):
                    await asyncio.sleep(2)
                    if await c.js("!!document.querySelector('[contenteditable=true]')"):
                        break
                await c.keep_alive()
                if await c.js("document.body.innerText.includes('生成好了')"):
                    log("  ✓ 刷新后出片文案出现")
                    break
        else:
            log("!! 等待超时")
            return 3

        # 封面渲染还要 15~60s，抓链交给 _db_grab.py（Network 监听 + 点封面 + 绕代理下载）
        log("  交给 _db_grab.py 抓 mp4")
        import subprocess
        return subprocess.call([sys.executable,
                               os.path.join(os.path.dirname(os.path.abspath(__file__)), "_db_grab.py"),
                               "--out", a.out])


if __name__ == "__main__":
    sys.exit(asyncio.run(main()))
