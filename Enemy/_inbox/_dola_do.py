# -*- coding: utf-8 -*-
"""Dola 通用操作器（一次调用做多步，避免反复重连）。

用法：
  python _dola_do.py click:"视频生成" wait:3 shot:_shots/x.png text
  python _dola_do.py click:"对话" --fuzzy js:"document.title"
支持的步骤：
  click:<文本>      按可见文本真实点击（精确）
  fclick:<文本>     按可见文本模糊点击
  clickxy:<x>,<y>   坐标点击
  type:<文本>       往最近聚焦的输入框原生输入
  nav:<url>
  wait:<秒>
  shot:<路径>
  text[:<n>]        打印页面正文
  btns              打印可见按钮文本
  js:<表达式>       执行 JS 并打印
  upload:<selector>#<路径>  给文件输入框塞文件
  key:<Enter|Tab|Esc>
"""
import asyncio
import json
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from _cdp import CDP

BASE = os.path.dirname(os.path.abspath(__file__))


def txt_click_expr(text, fuzzy):
    return r"""
    (() => {
      const want = %s, fuzzy = %s;
      const els = [...document.querySelectorAll('button,[role=button],a,li,div,span,label')];
      const hit = els.filter(e => {
        if (!(e.offsetParent || e.getClientRects().length)) return false;
        const t = (e.innerText || e.textContent || '').trim().replace(/\s+/g, ' ');
        if (!t) return false;
        return fuzzy ? t.includes(want) : t === want;
      }).sort((a, b) => (a.innerText||a.textContent||'').length - (b.innerText||b.textContent||'').length);
      const el = hit[0];
      if (!el) return null;
      const tgt = el.closest('button,[role=button],a,li') || el;
      const r = tgt.getBoundingClientRect();
      if (!r.width || !r.height) return null;
      return [Math.round(r.x + r.width/2), Math.round(r.y + r.height/2)];
    })()
    """ % (json.dumps(text), "true" if fuzzy else "false")


BODY = r"""
(() => {
  const vis = el => !!(el.offsetParent || el.getClientRects().length);
  const t = el => (el.innerText || el.textContent || '').trim().replace(/\s+/g, ' ');
  return {
    url: location.href,
    body: t(document.body),
    btns: [...new Set([...document.querySelectorAll('button,[role=button],[role=tab],a')]
            .filter(vis).map(t).filter(x => x && x.length < 60))],
    inputs: [...document.querySelectorAll('textarea,[contenteditable="true"],input[type=text]')]
            .filter(vis).map(e => ({tag: e.tagName, ph: e.placeholder || '',
                                    cls: (e.className||'').toString().slice(0,60)})),
    files: [...document.querySelectorAll('input[type=file]')].map(i => ({accept: i.accept, multiple: i.multiple})),
    selects: [...document.querySelectorAll('select')].filter(vis).map(s => ({v: s.value, o: [...s.options].map(o => o.value)})),
  };
})()
"""


async def main():
    steps = sys.argv[1:]
    async with CDP() as c:
        for st in steps:
            try:
                if ":" in st and not st.startswith("js:") and not st.startswith("shot:"):
                    op, _, arg = st.partition(":")
                elif st.startswith("js:"):
                    op, arg = "js", st[3:]
                elif st.startswith("shot:"):
                    op, arg = "shot", st[5:]
                else:
                    op, arg = st, ""

                if op == "click" or op == "fclick":
                    xy = await c.js(txt_click_expr(arg, op == "fclick"))
                    print(f"click[{arg}] ->", xy, flush=True)
                    if xy:
                        await c.click_at(*xy)
                        await asyncio.sleep(1.2)
                elif op == "clickxy":
                    x, y = [int(v) for v in arg.split(",")]
                    await c.click_at(x, y)
                    print("clickxy", x, y, flush=True)
                    await asyncio.sleep(1.2)
                elif op == "type":
                    await c.send("Input.insertText", text=arg)
                    print(f"typed {len(arg)} chars", flush=True)
                    await asyncio.sleep(0.6)
                elif op == "focus":
                    await c.js("(() => {const el = document.querySelector(%s); if(!el) return false;"
                               "el.focus(); el.scrollIntoView({block:'center'}); return true;})()"
                               % json.dumps(arg))
                    print("focus", arg, flush=True)
                    await asyncio.sleep(0.5)
                elif op == "typefile":
                    p = arg if os.path.isabs(arg) else os.path.join(BASE, arg)
                    data = open(p, encoding="utf-8").read()
                    await c.send("Input.insertText", text=data)
                    print(f"typed {len(data)} chars from {os.path.basename(p)}", flush=True)
                    await asyncio.sleep(1.0)
                elif op == "editorlen":
                    n = await c.js("(document.querySelector('.ProseMirror')||{}).innerText?.length || 0")
                    print("editor length:", n, flush=True)
                elif op == "nav":
                    await c.nav(arg)
                    print("nav", arg, flush=True)
                    await asyncio.sleep(4)
                elif op == "wait":
                    await asyncio.sleep(float(arg))
                elif op == "dl":
                    p = arg if os.path.isabs(arg) else os.path.join(BASE, arg)
                    print("download dir:", await c.set_download_dir(p), flush=True)
                elif op == "sleep":
                    await asyncio.sleep(float(arg))
                elif op == "shot":
                    p = arg if os.path.isabs(arg) else os.path.join(BASE, arg)
                    os.makedirs(os.path.dirname(p) or ".", exist_ok=True)
                    await c.shot(p)
                    print("shot", p, flush=True)
                elif op == "text":
                    b = await c.js("document.body.innerText.replace(/\\n{2,}/g,'\\n').slice(0,%d)" % (int(arg) if arg else 3000))
                    print("---- TEXT ----\n" + (b or ""), flush=True)
                elif op == "btns":
                    await c.js(BODY)
                    d = await c.js(BODY)
                    print(json.dumps(d["btns"], ensure_ascii=False, indent=0), flush=True)
                elif op == "state":
                    print(json.dumps(await c.js(BODY), ensure_ascii=False, indent=1), flush=True)
                elif op == "js":
                    print(json.dumps(await c.js(arg), ensure_ascii=False, indent=1), flush=True)
                elif op == "upload":
                    sel, _, path = arg.partition("#")
                    print(json.dumps(await c.upload(sel, [path]), ensure_ascii=False), flush=True)
                    await asyncio.sleep(3)
                elif op == "key":
                    await c.key(arg)
                    print("key", arg, flush=True)
                    await asyncio.sleep(1)
                else:
                    print("skip", st, flush=True)
            except Exception as e:
                print(f"ERR {st}: {e}", flush=True)


asyncio.run(main())
