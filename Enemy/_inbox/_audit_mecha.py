# -*- coding: utf-8 -*-
"""机甲批处理验收审计（只读，不碰素材）。

逐帧给出四个硬指标，供第 4 步判 fail：
  1) 角色像素高度（bbox）           —— 报告用，同时看跨动作是否一致
  2) 左右上下边距                    —— 边距 0 = 被裁切出画
  3) 离体连通域（面积>=25 且与主体间隙>gap）—— 飞出的导弹/弹体/弹幕/碎屑
  4) 每帧暗/亮前景占比                —— 辅助判断刀光弧光（仅提示，最终看 contact.png）

用法：
    py -3 _audit_mecha.py            # 全部已有 build.json 的动作
    py -3 _audit_mecha.py Idle Slash
"""
import json
import os
import sys

import numpy as np
from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
OUTBOX = os.path.join(ROOT, "Enemy", "_outbox", "机甲")


def label(mask):
    """4 邻域连通域（不依赖 scipy）。返回 [(area, x0,y0,x1,y1), ...]。"""
    h, w = mask.shape
    seen = np.zeros((h, w), bool)
    comps = []
    ys, xs = np.nonzero(mask)
    for sy, sx in zip(ys, xs):
        if seen[sy, sx]:
            continue
        stack = [(sy, sx)]
        seen[sy, sx] = True
        area = 0
        x0, y0, x1, y1 = sx, sy, sx, sy
        while stack:
            y, x = stack.pop()
            area += 1
            if x < x0: x0 = x
            if x > x1: x1 = x
            if y < y0: y0 = y
            if y > y1: y1 = y
            if y + 1 < h and mask[y + 1, x] and not seen[y + 1, x]:
                seen[y + 1, x] = True; stack.append((y + 1, x))
            if y - 1 >= 0 and mask[y - 1, x] and not seen[y - 1, x]:
                seen[y - 1, x] = True; stack.append((y - 1, x))
            if x + 1 < w and mask[y, x + 1] and not seen[y, x + 1]:
                seen[y, x + 1] = True; stack.append((y, x + 1))
            if x - 1 >= 0 and mask[y, x - 1] and not seen[y, x - 1]:
                seen[y, x - 1] = True; stack.append((y, x - 1))
        comps.append((area, x0, y0, x1, y1))
    return comps


def gap_between(a, b):
    """两个 bbox 的切比雪夫间隙（重叠为负）。"""
    ax0, ay0, ax1, ay1 = a
    bx0, by0, bx1, by1 = b
    dx = max(bx0 - ax1, ax0 - bx1, 0)
    dy = max(by0 - ay1, ay0 - by1, 0)
    if dx == 0 and dy == 0:
        # 重叠
        return -min(ax1, bx1) - min(ay1, by1)
    return max(dx, dy)


def audit(act):
    d = os.path.join(OUTBOX, act)
    bj = os.path.join(d, "build.json")
    if not os.path.exists(bj):
        return None
    meta = json.load(open(bj, encoding="utf-8"))
    fd = os.path.join(d, "frames")
    files = sorted(f for f in os.listdir(fd) if f.endswith(".png"))
    rows = []
    for f in files:
        im = Image.open(os.path.join(fd, f)).convert("RGBA")
        arr = np.array(im)
        a = arr[..., 3]
        fg = a > 16
        if not fg.any():
            rows.append(dict(name=f, h=0, clip="EMPTY", sats=0, maxgap=0, fill=0.0))
            continue
        ys, xs = np.nonzero(fg)
        x0, x1, y0, y1 = xs.min(), xs.max(), ys.min(), ys.max()
        W, H = im.size
        h = int(y1 - y0 + 1)
        m = dict(l=int(x0), r=int(W - 1 - x1), t=int(y0), b=int(H - 1 - y1))
        clip = ""
        if m["l"] <= 0 or m["r"] <= 0:
            clip = "X"
        if m["t"] <= 0 or m["b"] <= 0:
            clip = (clip + "Y") if clip else "Y"
        comps = label(fg)
        comps.sort(reverse=True)
        main = comps[0][1:]
        sats = [c for c in comps[1:] if c[0] >= 25]
        maxgap = 0
        for c in sats:
            maxgap = max(maxgap, gap_between(main, c[1:]))
        fill = float(fg.sum()) / float(W * H)
        rows.append(dict(name=f, h=h, clip=clip, sats=len(sats), maxgap=int(maxgap),
                         fill=round(fill, 4),
                         margin="%d/%d/%d/%d" % (m["l"], m["r"], m["t"], m["b"])))
    return dict(act=act, meta=meta, rows=rows)


def main():
    want = [x.lower() for x in sys.argv[1:]]
    acts = sorted(os.listdir(OUTBOX)) if os.path.isdir(OUTBOX) else []
    print("%-14s %-6s %-7s %-9s %-10s %-9s %s" %
          ("action", "frames", "h(med)", "h(min~max)", "clip@frame", "sats", "note"))
    print("-" * 100)
    for act in acts:
        if want and act.lower() not in want:
            continue
        r = audit(act)
        if not r:
            continue
        rows = r["rows"]
        hs = [x["h"] for x in rows if x["h"]]
        clips = [x["name"][:3] for x in rows if x["clip"]]
        satmax = max((x["maxgap"] for x in rows), default=0)
        satfr = [x["name"][:3] for x in rows if x["maxgap"] >= 12]
        note = []
        if satfr:
            note.append("离体域 gap=%d @%s" % (satmax, ",".join(satfr)))
        if r["meta"].get("scale_shared") is False:
            note.append("scale未共享")
        print("%-14s %-6s %-7s %-9s %-10s %-9s %s" % (
            act, len(rows),
            int(np.median(hs)) if hs else 0,
            "%d~%d" % (min(hs), max(hs)) if hs else "-",
            ",".join(clips) or "none",
            satmax,
            " | ".join(note)))
        print("    ref_h_px=%s scale=%s cols=%s rows=%s scale_shared=%s" % (
            r["meta"].get("ref_h_px"), r["meta"].get("scale"),
            r["meta"].get("cols"), r["meta"].get("rows"),
            r["meta"].get("scale_shared")))


if __name__ == "__main__":
    main()
