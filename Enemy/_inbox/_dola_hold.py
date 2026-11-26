# -*- coding: utf-8 -*-
"""常驻守候 Chrome：拉起 → 打开 dola 聊天页 → 关 Cookie 提示 → 心跳截图 → 保持进程存活。

为什么需要：本机命令结束后进程组会被回收，Chrome 一关调试端口就没了，
用户来不及在里面登录。这个脚本用「长驻任务」把 Chrome 按住，账号登录态才能落进 profile。

用法：python _dola_hold.py [--budget 3600]
退出条件：达到时间预算，或出现 _shots/_HOLD_STOP 文件。
"""
import asyncio
import json
import os
import subprocess
import sys
import time
import urllib.request
from pathlib import Path

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _cdp import CDP

PORT = 9222
PROFILE = Path(r"C:/Users/16225/.workbuddy/browser-profile-doubao")
HOME = "https://www.dola.com/chat/"
BASE = Path(os.path.dirname(os.path.abspath(__file__)))
SHOTS = BASE / "_shots"
STOP = SHOTS / "_HOLD_STOP"
CHROME_CANDIDATES = [
    Path(r"C:/Program Files/Google/Chrome/Application/chrome.exe"),
    Path(r"C:/Program Files (x86)/Google/Chrome/Application/chrome.exe"),
    Path(os.path.expandvars(r"%LOCALAPPDATA%/Google/Chrome/Application/chrome.exe")),
]
_opener = urllib.request.build_opener(urllib.request.ProxyHandler({}))


def port_up():
    try:
        with _opener.open(f"http://127.0.0.1:{PORT}/json/version", timeout=2) as r:
            return json.loads(r.read().decode("utf-8"))
    except Exception:
        return None


def ensure_chrome():
    if port_up():
        return "already"
    chrome = next((p for p in CHROME_CANDIDATES if p.exists()), None)
    if not chrome:
        raise SystemExit("找不到 chrome.exe")
    PROFILE.mkdir(parents=True, exist_ok=True)
    cmd = [str(chrome), f"--remote-debugging-port={PORT}", f"--user-data-dir={PROFILE}",
           "--no-first-run", "--no-default-browser-check", "--disable-popup-blocking",
           "--window-size=1440,960", HOME]
    subprocess.Popen(cmd, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                     creationflags=0x00000008)
    for _ in range(40):
        time.sleep(1)
        if port_up():
            return "launched"
    raise SystemExit("端口未就绪")


STATE = r"""
(() => {
  const vis = el => !!(el.offsetParent || el.getClientRects().length);
  const t = el => (el.innerText || el.textContent || '').trim().replace(/\s+/g, ' ');
  const body = t(document.body);
  const has = s => body.includes(s);
  return {
    url: location.href,
    loggedIn: !/登录\s*$/.test(body) && !has('登录即代表你同意') ,
    hasLoginWord: has('登录'),
    cookieBanner: has('我知道了'),
    modes: [...document.querySelectorAll('button,[role=tab],div[class*=tab]')]
        .filter(vis).map(t).filter(x => ['对话','工作'].includes(x)),
    text: body.slice(0, 400),
  };
})()
"""


async def main():
    budget = 3600
    if "--budget" in sys.argv:
        budget = int(sys.argv[sys.argv.index("--budget") + 1])
    if "--url" in sys.argv:
        global HOME
        HOME = sys.argv[sys.argv.index("--url") + 1]
    SHOTS.mkdir(parents=True, exist_ok=True)
    if STOP.exists():
        STOP.unlink()
    print("chrome:", ensure_chrome(), flush=True)

    deadline = time.time() + budget
    async with CDP() as c:
        await asyncio.sleep(3)
        # 关 Cookie 提示（只点一次）
        xy = await c.center_of("[...document.querySelectorAll('button,div,span')]"
                               ".filter(e=>e.offsetParent && (e.innerText||'').trim()==='我知道了')[0]")
        if xy:
            await c.click_at(*xy)
            print("cookie banner dismissed", flush=True)
            await asyncio.sleep(1)
        await c.shot(str(SHOTS / "dola_hold_latest.png"))

        n = 0
        while time.time() < deadline:
            if STOP.exists():
                print("stop file found, exiting", flush=True)
                break
            await asyncio.sleep(10)
            n += 1
            try:
                st = await c.js(STATE)
                await c.shot(str(SHOTS / "dola_hold_latest.png"))
                print(f"[{n}] beat loggedIn={st.get('loggedIn')} "
                      f"loginWord={st.get('hasLoginWord')} modes={st.get('modes')} "
                      f"url={st.get('url')}", flush=True)
                if st.get("loggedIn") and not st.get("hasLoginWord"):
                    print(">>> LOGGED_IN detected", flush=True)
            except Exception as e:
                print(f"[{n}] probe error: {e}", flush=True)
    print("hold ended", flush=True)


asyncio.run(main())
