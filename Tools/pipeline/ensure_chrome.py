# -*- coding: utf-8 -*-
"""
确保 Chrome 调试端口 9222 可用（夜间自动化第 0 步用）

为什么单独做成脚本：
  自动化在 0 点无人值守地跑，不能假设 Chrome 已经开着调试端口。
  这个脚本负责「探测 → 拉起 → 等端口就绪」，让上层不用关心这些细节。

要点：
  - 必须用独立的 --user-data-dir（默认 C:/Users/16225/.workbuddy/browser-profile-doubao，里面存着豆包登录态）。
    不能给已经在跑的默认 Chrome 附加调试端口，只能另开一个实例。
  - 如果该 profile 已经被一个「没开调试端口」的 Chrome 占用，拉起会失败 → 明确报错，让上层跳过生成。

用法：
  python ensure_chrome.py                # 探测，不通就拉起，等最多 40s
  python ensure_chrome.py --wait 60
  python ensure_chrome.py --minimized    # 最小化启动（不想被窗口打扰时）
  python ensure_chrome.py --dry-run      # 只打印将要执行的命令，不真拉起

退出码：0 端口可用 / 1 拉起失败 / 2 profile 被占用
"""
import argparse
import json
import os
import subprocess
import sys
import time
import urllib.request
from pathlib import Path

PORT = 9222
HOST = "127.0.0.1"
PROFILE = Path(r"C:/Users/16225/.workbuddy/browser-profile-doubao")
HOME_URL = "https://www.doubao.com/"

CHROME_CANDIDATES = [
    Path(r"C:/Program Files/Google/Chrome/Application/chrome.exe"),
    Path(r"C:/Program Files (x86)/Google/Chrome/Application/chrome.exe"),
    Path(os.path.expandvars(r"%LOCALAPPDATA%/Google/Chrome/Application/chrome.exe")),
]


def find_chrome():
    for p in CHROME_CANDIDATES:
        if p.exists():
            return p
    return None


def port_up(timeout: float = 2.0):
    try:
        with urllib.request.urlopen(f"http://{HOST}:{PORT}/json/version", timeout=timeout) as r:
            return json.loads(r.read().decode("utf-8"))
    except Exception:
        return None


def build_cmd(chrome: Path, minimized: bool):
    cmd = [
        str(chrome),
        f"--remote-debugging-port={PORT}",
        f"--user-data-dir={PROFILE}",
        "--no-first-run",
        "--no-default-browser-check",
        "--disable-popup-blocking",
    ]
    if minimized:
        cmd.append("--start-minimized")
    cmd.append(HOME_URL)
    return cmd


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--wait", type=int, default=40, help="拉起后最多等多少秒")
    ap.add_argument("--minimized", action="store_true")
    ap.add_argument("--dry-run", action="store_true")
    a = ap.parse_args()

    info = port_up()
    if info:
        print(f"[ensure-chrome] 端口 {PORT} 已在用：{info.get('Browser')}")
        print(f"[ensure-chrome] webSocketDebuggerUrl: {info.get('webSocketDebuggerUrl')}")
        return 0

    chrome = find_chrome()
    if not chrome:
        print("[ensure-chrome] ❌ 找不到 chrome.exe，检查过三个常见路径")
        return 1

    cmd = build_cmd(chrome, a.minimized)
    print("[ensure-chrome] 端口未开，准备拉起：\n  " + " ".join(cmd))
    if a.dry_run:
        print("[ensure-chrome] dry-run，不实际启动")
        return 0

    PROFILE.mkdir(parents=True, exist_ok=True)
    try:
        subprocess.Popen(cmd, stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    except Exception as e:
        print(f"[ensure-chrome] ❌ 拉起失败：{e}")
        return 1

    deadline = time.time() + a.wait
    while time.time() < deadline:
        time.sleep(1)
        info = port_up()
        if info:
            print(f"[ensure-chrome] ✅ 已就绪（{info.get('Browser')}）")
            print(f"[ensure-chrome] {info.get('webSocketDebuggerUrl')}")
            return 0

    # 超时：大概率是 profile 被另一个没开调试端口的 Chrome 占了
    print(f"[ensure-chrome] ❌ 等了 {a.wait}s 端口仍未就绪。")
    print(f"[ensure-chrome] 常见原因：profile 目录已被另一个 Chrome 实例占用（{PROFILE}），")
    print("[ensure-chrome] 或者 Chrome 在弹更新/崩溃恢复对话框。请手动关掉那个 Chrome 再跑。")
    return 2


if __name__ == "__main__":
    sys.exit(main())
