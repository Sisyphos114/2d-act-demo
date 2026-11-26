# -*- coding: utf-8 -*-
"""
擦掉豆包出图的右下角水印「豆包 AI 生成」，再交给 pad_ref 归一。

为什么单独做：水印是浅蓝白半透明字，落在蓝幕上时**不会被 bg_mask 判成背景**，
会污染 pad_ref 的前景 bbox（实测把 bbox 从角色宽度撑到几乎整幅），
导致角色被缩小、脚位算错。必须在 pad 之前擦掉。

做法（零额度、不碰角色）：
  1. 只在指定矩形里找「非幕色」像素 —— 矩形默认取右下角，水印位置固定；
  2. 这些像素用**最近的幕色像素**填充（distance transform 最近邻，同 rechroma 补洞手法），
     而不是填纯色，避免在渐变背景上留一块死板色块；
  3. 矩形外一个像素不动。

用法：
  python clean_wm.py --src in.png --out out.png                      # 默认右下角 420x120
  python clean_wm.py --src in.png --out out.png --box 380,100        # 自定义矩形宽高
  python clean_wm.py --src in.png --out out.png --probe              # 只报告找到多少水印像素
"""
import argparse
import os
import sys

import numpy as np
from PIL import Image
from scipy import ndimage

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import chroma


def clean(src, out, kind="blue", box=(420, 130), margin=6, probe_only=False):
    im = Image.open(src).convert("RGB")
    a = np.asarray(im).astype(np.int16)
    h, w, _ = a.shape
    bw, bh = box

    # ⚠️ 不能用 chroma.bg_mask 找水印：白字叠在蓝底上后 **B 通道依然最高**
    # （实测水印像素 (138,142,241) vs 背景 (9,16,223)），幕色判据会把它判成背景。
    # 改用「偏离局部背景中位数」：水印只在 R/G 上离群，B 几乎不变。
    cand = np.zeros((h, w), bool)
    y0, x0 = max(0, h - bh), max(0, w - bw)
    cand[y0:h, x0:w] = True
    med = np.median(a[cand], axis=0)                      # 该矩形的背景基线
    dev = np.abs(a - med[None, None, :]).max(axis=2)       # 每像素最大通道偏差
    wm = cand & (dev > 35)

    # 去掉零星噪点（幕色渐变的压缩噪点），只留成形的文字笔画
    wm = ndimage.binary_opening(wm, np.ones((2, 2), bool))
    n = int(wm.sum())
    if n:
        ys, xs = np.nonzero(wm)
        bbox = (int(xs.min()), int(ys.min()), int(xs.max()) + 1, int(ys.max()) + 1)
    else:
        bbox = None

    if probe_only or n == 0:
        return dict(file=os.path.basename(out), wm_px=n, bbox=bbox,
                    size=im.size, wrote=False)

    # 外扩 margin，把半透明边缘一起吃掉
    if margin:
        wm = ndimage.binary_dilation(wm, np.ones((margin * 2 + 1, margin * 2 + 1), bool))

    idx = ndimage.distance_transform_edt(wm, return_distances=False, return_indices=True)
    fixed = a.copy()
    fixed[wm] = a[idx[0][wm], idx[1][wm]]

    Image.fromarray(np.clip(fixed, 0, 255).astype(np.uint8), "RGB").save(out)
    return dict(file=os.path.basename(out), wm_px=n, bbox=bbox, size=im.size, wrote=True)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--src", required=True)
    ap.add_argument("--out")
    ap.add_argument("--chroma", default="blue")
    ap.add_argument("--box", default="420,130", help="右下角搜索矩形 宽,高")
    ap.add_argument("--margin", type=int, default=6, help="水印外扩像素（吃半透明边）")
    ap.add_argument("--probe", action="store_true")
    args = ap.parse_args()

    bw, bh = (int(v) for v in args.box.split(","))
    out = args.out or args.src.replace(".png", "_nowm.png")
    info = clean(args.src, out, args.chroma, (bw, bh), args.margin, args.probe)
    print(info)
    return 0


if __name__ == "__main__":
    sys.exit(main())
