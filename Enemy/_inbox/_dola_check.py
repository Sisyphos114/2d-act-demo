# -*- coding: utf-8 -*-
"""Dola 出片体检：逐帧量角色包围盒（判定固定机位）+ 定位水印。

用法：python _dola_check.py <抽帧目录> [--bg 0,0,247]
输出：每帧 bbox/尺寸/位置、稳定度统计、水印候选框
"""
import glob
import json
import os
import sys

import numpy as np
from PIL import Image


def load(p):
    return np.array(Image.open(p).convert("RGB"))


def main():
    d = sys.argv[1]
    files = sorted(glob.glob(os.path.join(d, "frames", "*.png")))
    if not files:
        raise SystemExit("没有帧")
    f0 = load(files[0]).astype(np.int16)
    h, w, _ = f0.shape
    # 背景色取四角中位数
    corners = np.array([f0[5, 5], f0[5, w - 6], f0[h - 6, 5], f0[h - 6, w - 6]])
    bg = np.median(corners, axis=0)
    print("bg RGB:", bg.tolist())

    rows = []
    wm_hits = []
    for p in files:
        im = load(p).astype(np.int16)
        dist = np.abs(im - bg).sum(axis=2)
        fg = dist > 60
        # 右下角 30% 区域里的非背景像素 → 水印候选（与主体分离的连通块用简单切片近似）
        sub = fg[int(h * 0.72):, int(w * 0.72):]
        ys, xs = np.nonzero(sub)
        if len(ys):
            wm_hits.append((p, int(xs.min() + w * 0.72), int(ys.min() + h * 0.72),
                            int(xs.max() + w * 0.72), int(ys.max() + h * 0.72), len(ys)))
        # 主体 bbox 只统计左侧 72% 区域，避开右下角水印
        core = fg.copy()
        core[int(h * 0.72):, int(w * 0.72):] = False
        ys, xs = np.nonzero(core)
        if not len(ys):
            rows.append({"f": os.path.basename(p), "empty": True})
            continue
        rows.append({"f": os.path.basename(p),
                     "h": int(ys.max() - ys.min() + 1), "w": int(xs.max() - xs.min() + 1),
                     "top": int(ys.min()), "left": int(xs.min()),
                     "area": int(len(ys))})

    hs = [r["h"] for r in rows if "h" in r]
    ws = [r["w"] for r in rows if "w" in r]
    tops = [r["top"] for r in rows if "top" in r]
    print(json.dumps(rows, ensure_ascii=False))
    print(f"角色高 min/med/max = {min(hs)}/{int(np.median(hs))}/{max(hs)}  "
          f"波动 {(max(hs)-min(hs))/np.median(hs)*100:.1f}%")
    print(f"角色宽 min/med/max = {min(ws)}/{int(np.median(ws))}/{max(ws)}")
    print(f"顶边 min/max = {min(tops)}/{max(tops)}")
    if wm_hits:
        x1 = min(v[1] for v in wm_hits); y1 = min(v[2] for v in wm_hits)
        x2 = max(v[3] for v in wm_hits); y2 = max(v[4] for v in wm_hits)
        px = max(v[5] for v in wm_hits)
        print(f"水印候选框 x{x1}-{x2} y{y1}-{y2}，每帧最多 {px} 像素，"
              f"{len(wm_hits)}/{len(files)} 帧有")
    else:
        print("右下角未见非背景像素（无水印或已并入背景）")


main()
