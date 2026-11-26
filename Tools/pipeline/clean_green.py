# -*- coding: utf-8 -*-
"""擦掉角色身上的绿幕残留（零额度修片）。

场景：AI 出的参考图上，角色肢体之间夹着的小块背景绿，抠图时因为被角色包住
（不连通画面边界）没被 flood-fill 干掉，成片里就是腰侧、腋下几块亮绿斑。
判据：`G - max(R,B) > thr` 且 alpha 不透明。角色本身（白道服/青蓝 hakama/棕尾）
不含这种色，所以可以放心按色相判。

做法：把判出的像素稍微膨胀，再用周围像素 inpaint 填掉（TELEA，半径 3），
alpha 原样保留；随后重建 sheet_R / sheet_L / contact。

用法：
    py -3 clean_green.py --dir "E:/.../_outbox/浣熊浪人/Idle" --cols 4
    py -3 clean_green.py --dir ... --dry       # 只报数，不落盘
"""
import argparse
import glob
import os
import sys

import cv2
import numpy as np
from PIL import Image

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import extract  # noqa


def clean_one(path, thr=40, radius=3, kind="green"):
    im = cv2.imdecode(np.fromfile(path, dtype=np.uint8), cv2.IMREAD_UNCHANGED)
    if im is None or im.shape[2] < 4:
        return None, 0
    b, g, r = (im[:, :, i].astype(np.int16) for i in range(3))
    a = im[:, :, 3]
    fg = a > 16
    # 2026-11-27：蓝幕角色（骷髅法师/机甲）同样会在腋下、腿间夹出蓝斑，
    # 判据对称即可：主色通道减掉另外两个通道的最大值。
    if kind == "blue":
        bad = (b - np.maximum(r, g) > thr) & fg
    else:
        bad = (g - np.maximum(r, b) > thr) & fg
    n_bad = int(bad.sum())
    if n_bad == 0:
        return im, 0
    mask = cv2.dilate((bad.astype(np.uint8) * 255), np.ones((3, 3), np.uint8), iterations=1)
    bgr = im[:, :, :3]
    filled = cv2.inpaint(bgr, mask, radius, cv2.INPAINT_TELEA)
    out = im.copy()
    out[:, :, :3] = filled
    return out, n_bad


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--dir", required=True, help="动作目录（内含 frames/）")
    ap.add_argument("--cols", type=int, default=4)
    ap.add_argument("--thr", type=int, default=40, help="主色 - max(另外两色) 阈值，默认 40")
    ap.add_argument("--chroma", default="green", choices=["green", "blue"],
                    help="幕色：绿幕按 G-max(R,B) 判，蓝幕按 B-max(R,G) 判")
    ap.add_argument("--dry", action="store_true")
    a = ap.parse_args()

    fdir = os.path.join(a.dir, "frames")
    files = sorted(glob.glob(os.path.join(fdir, "*.png")))
    if not files:
        print("!! 没有 frames/*.png")
        return 2

    total = 0
    cells = []
    before = []
    for p in files:
        im, n = clean_one(p, thr=a.thr, kind=a.chroma)
        if im is None:
            continue
        before.append(n)
        total += n
        cells.append(Image.fromarray(cv2.cvtColor(im, cv2.COLOR_BGRA2RGBA)))
        if not a.dry and n:
            cv2.imencode(".png", im)[1].tofile(p)
    print(f"帧数 {len(cells)}｜擦除绿像素合计 {total}｜单帧最多 {max(before) if before else 0}")
    if a.dry:
        print("--dry：未落盘")
        return 0

    name = os.path.basename(os.path.normpath(a.dir))
    sheet, cols, rows = extract.build_sheet(cells, a.cols)
    sheet.save(os.path.join(a.dir, "sheet_R.png"))
    sheetL, _, _ = extract.build_sheet(extract.mirror_cells(cells), a.cols)
    sheetL.save(os.path.join(a.dir, "sheet_L.png"))
    extract.build_contact(cells, os.path.join(a.dir, "contact.png"), cols=a.cols)
    print(f"重建 {name}: sheet_R/L {sheet.size}  {cols}x{rows}  contact ok")


if __name__ == "__main__":
    sys.exit(main())
