# -*- coding: utf-8 -*-
"""诊断武士各 clip 的朝向与刀身挥向（只读，不改素材）。

用法: python Tools/pipeline/_diag_facing.py LightA Heavy Tsuki
输出: _captures/_diag_frames_<clip>.png  带蓝色身体锚线 + 洋红刀身跨度条
"""
import os
import sys

import numpy as np
from PIL import Image, ImageDraw

ROOT = r"E:\Unity\Project\2D ACT Demo"
ART = os.path.join(ROOT, "Assets", "Art", "Enemy", "武士")
OUT = os.path.join(ROOT, "_captures")


def load_cells(clip):
    im = Image.open(os.path.join(ART, clip, "sheet_R.png")).convert("RGBA")
    W, H = im.size
    cols, rows = W // 512, H // 512
    cells = []
    for i in range(cols * rows):
        r, c = divmod(i, cols)
        cells.append(im.crop((c * 512, r * 512, c * 512 + 512, r * 512 + 512)))
    return cells, cols


def analyse(cell):
    a = np.array(cell)
    al = a[:, :, 3] > 60
    R = a[:, :, 0].astype(int)
    G = a[:, :, 1].astype(int)
    B = a[:, :, 2].astype(int)
    mx = a[:, :, :3].max(axis=2).astype(int)
    mn = a[:, :, :3].min(axis=2).astype(int)
    red = (R > 105) & (R > G + 35) & (R > B + 30) & al
    sil = (mn > 120) & ((mx - mn) < 55) & al
    ys, xs = np.where(red)
    cx = float(np.median(xs)) if len(xs) > 80 else 256.0
    ys2, xs2 = np.where(sil)
    span = (int(xs2.min()), int(xs2.max())) if len(xs2) > 30 else None
    # 刀身质心相对身体锚点的偏移（负=刀身在身体左边）
    off = float(xs2.mean() - cx) if len(xs2) > 30 else None
    return cx, span, off


def build(clip):
    cells, cols = load_cells(clip)
    nf = len(cells)
    rows = (nf + cols - 1) // cols
    S = 1.25
    cw = int(512 * S)
    canvas = Image.new("RGB", (cw * cols, cw * rows), "white")
    d = ImageDraw.Draw(canvas)
    stats = []
    for i, c in enumerate(cells):
        cx, span, off = analyse(c)
        img = Image.new("RGBA", (512, 512), (255, 255, 255, 255))
        img.alpha_composite(c)
        img = img.convert("RGB").resize((cw, cw), Image.LANCZOS)
        rr, cc = divmod(i, cols)
        ox, oy = cc * cw, rr * cw
        canvas.paste(img, (ox, oy))
        d.line([(ox + cx * S, oy), (ox + cx * S, oy + 40)], fill=(0, 170, 255), width=3)
        d.line([(ox + cx * S, oy + cw - 34), (ox + cx * S, oy + cw)], fill=(0, 170, 255), width=3)
        if span:
            d.line([(ox + span[0] * S, oy + cw - 8), (ox + span[1] * S, oy + cw - 8)], fill=(230, 0, 200), width=3)
        d.text((ox + 8, oy + 8), "f%02d" % i, fill=(0, 0, 0))
        if off is not None:
            d.text((ox + 8, oy + 26), "%+.0f" % off, fill=(200, 0, 160))
        stats.append((i, cx, span, off))
    path = os.path.join(OUT, "_diag_frames_%s.png" % clip)
    canvas.save(path)
    print("==", clip, "->", path)
    for i, cx, span, off in stats:
        tip = "n/a"
        if span and off is not None:
            far = span[0] if abs(span[0] - cx) > abs(span[1] - cx) else span[1]
            tip = "%s(%+d)" % ("L" if far < cx else "R", int(far - cx))
        print("   f%02d anchor=%3.0f bladeSpan=%s offset=%s tip=%s"
              % (i, cx, span, "n/a" if off is None else "%+.0f" % off, tip))


if __name__ == "__main__":
    os.makedirs(OUT, exist_ok=True)
    args = sys.argv[1:] or ["LightA", "Heavy", "Tsuki"]
    for a in args:
        build(a)
