# -*- coding: utf-8 -*-
"""
把 _inbox 里的角色参考图改成纯绿幕 (#00FF00) 并按整数倍 NEAREST 放大。
像素风素材：放大必须用 NEAREST，否则细节被插值糊掉 / 被 AI 重绘改画风。
思路：
  1. 取四边像素中位数作为背景色 bg
  2. 容差 mask + 从边界泛洪，只吃"连到画布边缘的背景"，保护角色身上同色区域（哥布林是绿的）
  3. 边界 2px 带内做 alpha 反混合，去掉绿边毛刺
  4. 合成到纯绿 -> NEAREST 放大
"""
import os
import sys
import glob
import numpy as np
from PIL import Image
from scipy import ndimage

SRC = r"E:\Unity\Project\2D ACT Demo\Enemy\_inbox"
DST = r"E:\Unity\Project\2D ACT Demo\Enemy\_inbox\_greenscreen"
os.makedirs(DST, exist_ok=True)

GREEN = np.array([0, 255, 0], dtype=np.float32)
SCALE = 4

def flood_bg(mask):
    """从四条边泛洪，返回"与边缘连通的背景"掩码"""
    h, w = mask.shape
    seed = np.zeros((h, w), bool)
    seed[0, :] = seed[-1, :] = True
    seed[:, 0] = seed[:, -1] = True
    seed &= mask
    lbl, n = ndimage.label(mask)
    keep = np.unique(lbl[seed])
    keep = keep[keep > 0]
    return np.isin(lbl, keep)

def strip_label(rgb, greenmask, bg):
    """去掉左上角标题文字：只保留"延伸到画面下半部"的连通块（角色本体）"""
    h, w, _ = rgb.shape
    fg = ~greenmask
    lbl, n = ndimage.label(fg)
    if n == 0:
        return rgb
    objs = ndimage.find_objects(lbl)
    keep = np.zeros(n + 1, bool)
    for i, sl in enumerate(objs, start=1):
        if sl is None:
            continue
        top, bot = sl[0].start, sl[0].stop
        # 角色本体：bbox 向下延伸到画面 35% 以下，或者很宽
        if bot > 0.35 * h:
            keep[i] = True
    out = rgb.copy()
    kill = fg & ~keep[lbl]
    out[kill] = GREEN.astype(np.uint8)
    return out

def process(path):
    im = Image.open(path).convert("RGB")
    a = np.asarray(im).astype(np.float32)
    h, w, _ = a.shape

    border = np.concatenate([a[0], a[-1], a[:, 0], a[:, -1]], 0)
    bg = np.median(border, 0)

    dist = np.linalg.norm(a - bg, axis=2)
    hard = dist < 14           # 铁定是背景
    soft = dist < 70           # 可能是背景/边缘过渡

    bgmask = flood_bg(hard)
    # 把与背景相邻、颜色也偏背景的过渡像素纳进来（处理抗锯齿/轻微渐变）
    grow = ndimage.binary_dilation(bgmask, iterations=3)
    edgeband = grow & ~bgmask & soft

    alpha = np.ones((h, w), np.float32)
    alpha[bgmask] = 0.0
    # 过渡带按距离给 alpha，反混合掉背景色
    t = np.clip((dist - 14) / (70 - 14), 0, 1)
    alpha[edgeband] = t[edgeband]

    out = a * alpha[..., None] + GREEN * (1 - alpha[..., None])
    out = np.clip(out, 0, 255).astype(np.uint8)

    name = os.path.splitext(os.path.basename(path))[0]
    greenmask = (np.linalg.norm(out.astype(np.float32) - GREEN, axis=2) < 6)

    results = []
    for suffix, arr in (("", out), ("_clean", strip_label(out, greenmask, bg))):
        img = Image.fromarray(arr)
        if SCALE != 1:
            img = img.resize((w * SCALE, h * SCALE), Image.NEAREST)
        dst = os.path.join(DST, f"{name}_green{suffix}_x{SCALE}.png")
        img.save(dst)
        results.append(dst)
    return results, (w, h), (w * SCALE, h * SCALE), tuple(int(v) for v in bg)

if __name__ == "__main__":
    files = sorted(glob.glob(os.path.join(SRC, "*.png")))
    if len(sys.argv) > 1 and sys.argv[1] == "--one":
        files = files[:1]
    for f in files:
        d, s0, s1, bg = process(f)
        print(f"{os.path.basename(f)}  {s0} -> {s1}  bg={bg}")
    print("DONE", DST)
