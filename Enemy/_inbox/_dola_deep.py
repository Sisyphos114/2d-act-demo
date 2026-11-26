# -*- coding: utf-8 -*-
"""Dola 聊天页深探：等渲染 → 抓 iframe/shadow/root 结构 → 截图。

用法：python _dola_deep.py [url] [shot.png] [wait秒]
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


def ensure_chrome(url):
    if port_up():
        return "already"
    chrome = next((p for p in CHROME_CANDIDATES if p.exists()), None)
    if not chrome:
        raise SystemExit("找不到 chrome.exe")
    PROFILE.mkdir(parents=True, exist_ok=True)
    cmd = [str(chrome), f"--remote-debugging-port={PORT}", f"--user-data-dir={PROFILE}",
           "--no-first-run", "--no-default-browser-check", "--disable-popup-blocking",
           "--window-size=1440,960", url]
    subprocess.Popen(cmd, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL,
                     creationflags=0x00000008)
    for _ in range(40):
        time.sleep(1)
        if port_up():
            return "launched"
    raise SystemExit("端口未就绪")


DEEP = r"""
(() => {
  const walk = (root, depth, out) => {
    if (depth > 2 || !root) return;
    [...root.querySelectorAll('*')].slice(0, 400).forEach(el => {
      if (el.shadowRoot) out.push({tag: el.tagName, id: el.id, cls: (el.className||'').toString().slice(0,60),
                                   shadowText: (el.shadowRoot.textContent||'').trim().slice(0,200)});
    });
  };
  const shadows = []; walk(document, 0, shadows);
  const frames = [...document.querySelectorAll('iframe')].map(f => ({src: f.src, id: f.id,
                 vis: !!(f.offsetParent||f.getClientRects().length)}));
  const root = document.getElementById('root') || document.body;
  const kids = [...root.children].map(e => ({tag: e.tagName, id: e.id,
                 cls: (e.className||'').toString().slice(0,60),
                 txt: (e.innerText||'').trim().slice(0,120), w: e.offsetWidth, h: e.offsetHeight}));
  return {
    url: location.href, title: document.title,
    htmlLen: document.documentElement.outerHTML.length,
    bodyText: (document.body.innerText||'').trim().slice(0, 500),
    rootKids: kids, frames, shadows: shadows.slice(0, 5),
    ls: Object.keys(localStorage).slice(0, 30),
    vis: document.visibilityState,
    ua: navigator.userAgent.slice(0, 120),
    canvas: [...document.querySelectorAll('canvas')].map(c => [c.width, c.height]),
  };
})()
"""


async def main():
    url = sys.argv[1] if len(sys.argv) > 1 else "https://www.dola.com/chat/"
    shot = sys.argv[2] if len(sys.argv) > 2 else "_shots/dola_deep.png"
    wait = int(sys.argv[3]) if len(sys.argv) > 3 else 12
    print("chrome:", ensure_chrome(url))
    os.makedirs(os.path.dirname(shot) or ".", exist_ok=True)
    async with CDP() as c:
        if url.rstrip("/") not in (c.cur or "").rstrip("/"):
            await c.nav(url)
        await asyncio.sleep(wait)
        await c.shot(shot)
        print("shot:", shot)
        print(json.dumps(await c.js(DEEP), ensure_ascii=False, indent=1))


asyncio.run(main())
