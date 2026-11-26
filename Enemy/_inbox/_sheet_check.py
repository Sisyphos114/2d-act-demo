# -*- coding: utf-8 -*-
"""精灵表机械验收：逐格查「水印区是否清零」+ 角色身高是否跨表一致（只查硬指标，不替人看动作）。

用法：python _sheet_check.py <sheet_R.png> [<sheet_R.png> ...]
"""
import os
import sys

import numpy as np
from PIL import Image

CELL = 512
# Dola 水印实测落在 x816-933 / y908-935（960 画幅）→ 换到 512 格约 x435-498 / y484-499
WM_BOX = (int(0.80 * CELL), int(0.90 * CELL), CELL, CELL)   # 放宽一圈，宁可误报


def check(path):
    im = Image.open(path).convert("RGBA")
    a = np.array(im)
    h, w, _ = a.shape
    cols = w // CELL
    rows = h // CELL
    heights, wm_px, cells = [], 0, 0
    for r in range(rows):
        for c in range(cols):
            cell = a[r * CELL:(r + 1) * CELL, c * CELL:(c + 1) * CELL]
            al = cell[:, :, 3]
            if al.max() == 0:
                continue
            cells += 1
            ys, xs = np.nonzero(al > 8)
            heights.append(int(ys.max() - ys.min() + 1))
            x0, y0, x1, y1 = WM_BOX
            wm_px += int((al[y0:y1, x0:x1] > 8).sum())
    return {"file": os.path.basename(os.path.dirname(path)) + "/" + os.path.basename(path),
            "cells": cells, "height_min": min(heights) if heights else 0,
            "height_med": int(np.median(heights)) if heights else 0,
            "height_max": max(heights) if heights else 0,
            "wm_pixels": wm_px}


rows = [check(p) for p in sys.argv[1:]]
for r in rows:
    flag = "" if r["wm_pixels"] == 0 else "  <-- 水印区非空，需人工看"
    print(f"{r['file']}: 格数={r['cells']} 身高 min/med/max="
          f"{r['height_min']}/{r['height_med']}/{r['height_max']} "
          f"水印区像素={r['wm_pixels']}{flag}")
if rows:
    meds = [r["height_med"] for r in rows]
    print(f"跨表身高中位数：{meds} 极差={max(meds)-min(meds)}px "
          f"（>12px 说明各条素材缩放不一致）")
