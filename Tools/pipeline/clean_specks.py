# -*- coding: utf-8 -*-
"""擦除帧里的「游离小块」——模型自己加进画面的受击符号、汗滴、星星、碎屑。

2026-11-16 例：蝙蝠 Hurt 第 2 帧头顶冒出 3 条白色短线（124/58/32 px），
是卡通「被打到」符号。受击类动作按铁律不容许角色本体之外的任何像素，
但它太小、只出现在 1 帧，重出整条纯浪费额度 —— 直接按连通域删掉。

判据：alpha 连通域面积 < 最大块面积的 `--ratio`（默认 8%）且面积 < `--max-area`
就判为游离块，alpha 全清 0。角色身上的小部件（爪、耳、牙）都与主体相连，
不会被误删；被翅膀裁断的部件面积也远大于阈值。

用法：
    py -3 clean_specks.py --dir <产物目录>            # 只报告，不改
    py -3 clean_specks.py --dir <产物目录> --apply    # 擦除并重拼 sheet / contact
"""
import argparse
import glob
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

import cv2
import numpy as np
from PIL import Image

import extract as EX


def load(p):
    return cv2.imdecode(np.fromfile(p, dtype=np.uint8), cv2.IMREAD_UNCHANGED)


def save(p, arr):
    # cv2.imwrite 对中文路径静默失败，必须走 imencode + 二进制写
    ok, buf = cv2.imencode(".png", arr)
    if not ok:
        raise RuntimeError(f"encode fail {p}")
    with open(p, "wb") as f:
        f.write(buf.tobytes())


def clean_one(path, ratio, max_area):
    arr = load(path)
    if arr is None:
        return None
    if arr.ndim == 2:
        return []
    a = arr[:, :, 3]
    n, lab, st, _ = cv2.connectedComponentsWithStats((a > 40).astype(np.uint8), 8)
    if n <= 1:
        return []
    areas = [(st[i, cv2.CC_STAT_AREA], i) for i in range(1, n)]
    biggest = max(x for x, _ in areas)
    dropped = []
    mask = None
    for area, idx in areas:
        if area < biggest * ratio and area < max_area:
            m = (lab == idx)
            mask = m if mask is None else (mask | m)
            x, y = st[idx, cv2.CC_STAT_LEFT], st[idx, cv2.CC_STAT_TOP]
            dropped.append((int(area), int(x), int(y)))
    if mask is not None:
        arr[:, :, 3][mask] = 0
        save(path, arr)
    return dropped


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--dir", required=True, help="产物目录（含 frames/ build.json）")
    ap.add_argument("--apply", action="store_true")
    ap.add_argument("--ratio", type=float, default=0.08)
    ap.add_argument("--max-area", type=int, default=2000)
    a = ap.parse_args()

    frames = sorted(glob.glob(os.path.join(a.dir, "frames", "*.png")))
    if not frames:
        print("!! 没找到 frames/*.png")
        return 2
    total = 0
    for f in frames:
        d = clean_one(f, a.ratio, a.max_area) if a.apply else _report(f, a.ratio, a.max_area)
        if d:
            total += len(d)
            print(f"  {os.path.basename(f)}: 擦 {len(d)} 块 {d}")
    print(f"共 {total} 块")
    if not a.apply:
        print("（只报告。加 --apply 才真改）")
        return 0
    if not total:
        print("无需重拼")
        return 0

    # 重拼 sheet：先复原成 PIL cells
    cells = []
    for f in frames:
        im = Image.open(f).convert("RGBA")
        cells.append(im)
    sheet, cols, rows = EX.build_sheet(cells, 4)
    sheet.save(os.path.join(a.dir, "sheet_L.png"))
    msheet, _, _ = EX.build_sheet(EX.mirror_cells(cells), 4)
    msheet.save(os.path.join(a.dir, "sheet_R.png"))
    EX.build_contact(cells, os.path.join(a.dir, "contact.png"), cols=4)
    print(f"已重拼 sheet_L/sheet_R ({cols}x{rows}) 与 contact.png")
    return 0


def _report(path, ratio, max_area):
    arr = load(path)
    if arr is None or arr.ndim == 2:
        return []
    a = arr[:, :, 3]
    n, lab, st, _ = cv2.connectedComponentsWithStats((a > 40).astype(np.uint8), 8)
    if n <= 1:
        return []
    areas = [(st[i, cv2.CC_STAT_AREA], i) for i in range(1, n)]
    biggest = max(x for x, _ in areas)
    return [(int(ar), int(st[i, cv2.CC_STAT_LEFT]), int(st[i, cv2.CC_STAT_TOP]))
            for ar, i in areas if ar < biggest * ratio and ar < max_area]


if __name__ == "__main__":
    sys.exit(main())
