# -*- coding: utf-8 -*-
"""把当前豆包会话里的成图抓下来。

2026-11-27 修：`_gen_img.py` 的 full[-1] 偶发选到缩略图变体（landing 只有 152KB），
三种下载方式都判不合格。根因是同一个 key 有 cthumb / cgen 两个变体，谁在 DOM 里排后面不一定。

现在不猜：把页面上**所有** rc_gen_image 的 URL 都列出来（不看 rect，cgen 那个 <img> 是隐藏的、
rect 全 0，旧判据会把它过滤掉），按 naturalWidth 从大到小逐个试，拿到合格图就停。

用法：py -3 _grab_img.py --out "E:/.../mecha_side_idle_v2.png"
"""
import argparse
import asyncio
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import _cdp  # noqa: E402
import _gen_img as G  # noqa: E402

LIST_JS = r"""(() => {
    const o = [];
    document.querySelectorAll('img').forEach(i => {
        const s = i.currentSrc || i.src || '';
        if (!s || s.startsWith('data:') || s.startsWith('blob:')) return;
        if (s.indexOf('rc_gen_image') < 0) return;
        o.push({s: s, nw: i.naturalWidth, nh: i.naturalHeight});
    });
    return o;
})()"""


async def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", required=True)
    a = ap.parse_args()

    tabs = [t for t in _cdp.http_json("/json/list")
            if t.get("type") == "page" and "doubao.com" in t.get("url", "")]
    if not tabs:
        print("没有豆包标签页")
        return 1
    tab = tabs[0]
    _cdp.page_ws = lambda: (tab["webSocketDebuggerUrl"], tab.get("url", ""), tab.get("title", ""))

    os.makedirs(os.path.dirname(os.path.abspath(a.out)), exist_ok=True)
    async with _cdp.CDP() as c:
        items = await c.js(LIST_JS) or []
        keys, seen = [], set()
        for it in items:
            k = it["s"].split("?")[0]
            if k in seen:
                continue
            seen.add(k)
            keys.append(it)
        for it in keys:
            print("候选 nw=%s nh=%s %s" % (it["nw"], it["nh"], it["s"][:150]), flush=True)
        if not keys:
            print("!! 页面里没有 rc_gen_image 图片")
            return 1
        order = sorted(keys, key=lambda x: -(x["nw"] or 0))
        for i, it in enumerate(order):
            tmp = a.out + ".try%d" % i
            if G.http_get(it["s"], tmp):
                os.replace(tmp, a.out)
                print("✓ %d KB <- 候选#%d (nw=%s)" % (os.path.getsize(a.out) // 1024, i, it["nw"]), flush=True)
                return 0
            print("  #%d 不合格，换下一个" % i, flush=True)
            if os.path.exists(tmp):
                os.remove(tmp)
    print("!! 全部候选都下不到合格图")
    return 2


if __name__ == "__main__":
    sys.exit(asyncio.run(main()))
