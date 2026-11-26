# -*- coding: utf-8 -*-
"""拉起带调试端口的 Chrome 并停在豆包对话页（复用 _dola_open.py 的 profile 与参数）。

用法：py -3 _boot_doubao.py [url]
"""
import json
import os
import subprocess
import sys
import time
import urllib.request
from pathlib import Path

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


def ensure(url):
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
                     creationflags=0x00000008)  # DETACHED_PROCESS
    for _ in range(40):
        time.sleep(1)
        if port_up():
            return "launched"
    raise SystemExit("端口未就绪")


if __name__ == "__main__":
    url = sys.argv[1] if len(sys.argv) > 1 else "https://www.doubao.com/chat/"
    print("chrome:", ensure(url))
    print("version:", json.dumps(port_up(), ensure_ascii=False))
