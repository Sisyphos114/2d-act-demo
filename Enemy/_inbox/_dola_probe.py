# -*- coding: utf-8 -*-
"""Dola 参数面板探查：切模型 / 比例 / 时长 / 分辨率 / 输入模式，回读费用与状态。

用法：
  python _dola_probe.py [模型关键字] [比例] [时长] [分辨率] [输入模式]
默认：Seedance 2.0 Fast / 1:1 / 5s / 720p / Frames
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

SHOT_DIR = os.path.join(os.path.dirname(os.path.abspath(__file__)), "_shots")

PORT = 9222
PROFILE = Path(r"C:/Users/16225/.workbuddy/browser-profile-doubao")
HOME = "https://dolaai.video/"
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
    """端口不通就拉起（必须在同一条命令里紧跟着用，否则进程组回收）。"""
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


def js_click_text(text, scope_selector=None, contains=False):
    """在 scope 内按文本点最内层可见元素，返回坐标"""
    return r"""
    (() => {
      const scope = %s;
      const want = %s;
      const contains = %s;
      const root = scope || document;
      const els = [...root.querySelectorAll('button,[role=button],label,li,span,div,a,option')];
      const hit = els.filter(e => {
          if (!(e.offsetParent || e.getClientRects().length)) return false;
          const t = (e.innerText || e.textContent || '').trim().replace(/\s+/g, ' ');
          return contains ? t.includes(want) : t === want;
      }).sort((a, b) => (a.innerText||a.textContent||'').length - (b.innerText||b.textContent||'').length);
      const el = hit[0];
      if (!el) return null;
      const tgt = el.closest('button,[role=button],label,li,a') || el;
      const r = tgt.getBoundingClientRect();
      if (!r.width || !r.height) return null;
      return [Math.round(r.x + r.width / 2), Math.round(r.y + r.height / 2)];
    })()
    """ % (json.dumps(scope_selector), json.dumps(text), "true" if contains else "false")


STATE = r"""
(() => {
  const vis = el => !!(el.offsetParent || el.getClientRects().length);
  const txt = el => (el.innerText || el.textContent || '').trim().replace(/\s+/g, ' ');
  // 所有可见文本里抓费用/秒价
  const all = txt(document.body);
  const cost = (all.match(/[\d,]+\s*credits?[^.\n]{0,40}/gi) || []).slice(0, 12);
  const seg = [...document.querySelectorAll('button,[role=tab],[role=option],span,label')]
      .filter(vis).map(e => ({t: txt(e).slice(0, 40),
                              on: e.getAttribute('aria-selected') === 'true'
                                  || e.getAttribute('aria-pressed') === 'true'
                                  || /bg-primary|selected|active/i.test((e.className||'').toString())}))
      .filter(o => o.t && o.t.length < 40);
  const selects = [...document.querySelectorAll('select')].filter(vis)
      .map(s => ({value: s.value, opts: [...s.options].map(o => o.value)}));
  const files = [...document.querySelectorAll('input[type=file]')]
      .map(i => ({accept: i.accept, multiple: i.multiple}));
  return {url: location.href, cost, seg: seg.slice(0, 40), selects, files,
          body: txt(document.body).slice(0, 900)};
})()
"""


async def main():
    model = sys.argv[1] if len(sys.argv) > 1 else "Seedance 2.0 Fast"
    ratio = sys.argv[2] if len(sys.argv) > 2 else "1:1"
    dur = sys.argv[3] if len(sys.argv) > 3 else "5s"
    res = sys.argv[4] if len(sys.argv) > 4 else "720p"
    mode = sys.argv[5] if len(sys.argv) > 5 else "Frames"
    os.makedirs(SHOT_DIR, exist_ok=True)
    print("chrome:", ensure_chrome())

    async with CDP() as c:
        print("cur:", c.cur)
        # 1) 模型卡（点含「Faster generation」的卡，或按名字）
        hint = {"Seedance 2.0 Fast": "Faster generation", "Seedance 2.0 Mini": "Great for drafts",
                "Seedance 2.0": "Great quality", "Seedance 2.5": "Best quality"}.get(model, "")
        xy = None
        if hint:
            xy = await c.js(js_click_text(hint, contains=True))
        if not xy:
            xy = await c.js(js_click_text(model))
        print("model click:", xy)
        if xy:
            await c.click_at(*xy)
            await asyncio.sleep(1.5)

        # 2) 输入模式
        xy = await c.js(js_click_text(mode))
        print("mode click:", mode, xy)
        if xy:
            await c.click_at(*xy)
            await asyncio.sleep(1.5)

        # 3) 比例 / 时长（原生 select）
        r = await c.js(r"""
        (() => {
          const out = {};
          const ss = [...document.querySelectorAll('select')];
          ss.forEach((s, i) => {
            const vals = [...s.options].map(o => o.value);
            out['sel' + i] = {vals, cur: s.value};
          });
          return out;
        })()""")
        print("selects:", json.dumps(r, ensure_ascii=False))

        setres = await c.js(r"""
        (() => {
          const want = [%s, %s];
          const ss = [...document.querySelectorAll('select')];
          const log = [];
          ss.forEach((s, i) => {
            const opts = [...s.options];
            const o = opts.find(o => want.includes(o.value) || want.includes(o.textContent.trim()));
            if (o) { s.value = o.value; s.dispatchEvent(new Event('change', {bubbles: true})); log.push([i, o.value]); }
          });
          return log;
        })()""" % (json.dumps(ratio), json.dumps(dur)))
        print("set ratio/duration:", json.dumps(setres, ensure_ascii=False))
        await asyncio.sleep(1)

        # 4) 分辨率
        xy = await c.js(js_click_text(res))
        print("res click:", res, xy)
        if xy:
            await c.click_at(*xy)
            await asyncio.sleep(1.5)

        p = os.path.join(SHOT_DIR, "dola_probe_params.png")
        await c.shot(p)
        print("shot:", p)
        print(json.dumps(await c.js(STATE), ensure_ascii=False, indent=1))


asyncio.run(main())
