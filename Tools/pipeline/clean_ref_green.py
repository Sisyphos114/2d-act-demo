# -*- coding: utf-8 -*-
"""把参考图里「被角色包住的绿背景」填掉（零额度）。

参考图是绿幕底，角色肢体之间（腋下、腰侧、手指缝）会夹着几块绿 —— 它们不与画面边界
连通，抠图阶段的 flood-fill 干不掉，成片里就是角色身上的绿斑。这里在**参考图**上
先填掉，后面所有动作喂的都是干净图。

判据：`G - max(R,B) > thr` 的连通域里，**不接触画面边界的**才算残留
（接触边界的那一大块就是幕布本身，原样保留）。

用法：
    py -3 clean_ref_green.py --src "..._greenscreen/ref_pad/浣熊浪人_近战_p1_pad.png"
    py -3 clean_ref_green.py --src ... --dry
"""
import argparse
import os
import shutil
import sys

import cv2
import numpy as np


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--src", required=True)
    ap.add_argument("--thr", type=int, default=40)
    ap.add_argument("--dry", action="store_true")
    a = ap.parse_args()

    im = cv2.imdecode(np.fromfile(a.src, dtype=np.uint8), cv2.IMREAD_COLOR)
    if im is None:
        print("!! 读不到", a.src)
        return 2
    b, g, r = (im[:, :, i].astype(np.int16) for i in range(3))
    green = ((g - np.maximum(r, b) > a.thr)).astype(np.uint8)
    n, lab, stats, _ = cv2.connectedComponentsWithStats(green, connectivity=4)
    h, w = green.shape
    holes = np.zeros_like(green)
    kept = 0
    for i in range(1, n):
        x, y, ww, hh, area = stats[i]
        touches = x <= 0 or y <= 0 or x + ww >= w or y + hh >= h
        if touches:
            kept += area
            continue
        if area < 12:
            continue
        holes[lab == i] = 255
    n_hole = int((holes > 0).sum())
    print(f"幕布(接触边界) {kept} px｜角色内残留绿 {n_hole} px")
    if n_hole == 0:
        print("无需处理")
        return 0
    if a.dry:
        print("--dry：未落盘")
        return 0

    bak = os.path.splitext(a.src)[0] + "_orig.png"
    if not os.path.exists(bak):
        shutil.copy2(a.src, bak)
        print("备份 ->", os.path.basename(bak))
    mask = cv2.dilate(holes, np.ones((3, 3), np.uint8), iterations=1)
    fixed = cv2.inpaint(im, mask, 3, cv2.INPAINT_TELEA)
    cv2.imencode(".png", fixed)[1].tofile(a.src)
    # 复核
    b2, g2, r2 = (fixed[:, :, i].astype(np.int16) for i in range(3))
    left = int((((g2 - np.maximum(r2, b2) > a.thr)) & (mask > 0)).sum())
    print(f"已写回｜蒙版内仍偏绿 {left} px")
    return 0


if __name__ == "__main__":
    sys.exit(main())
