# -*- coding: utf-8 -*-
"""
死亡动作源片逐帧体检（只读，不写素材）。
输出每帧：前景 bbox（高/宽/底边 y/质心）、与前一帧的灰度差。
用来精确定位「站立 → 翻刀 → 下蹲 → 单膝跪地 → 定格」的真实帧区间，
避免均匀抽帧把跪地段抽丢（2026-11-12 用户反馈 Death 播不完整）。

用法：
    py Tools/pipeline/_diag_death.py "Enemy/_inbox/_outbox/武士/Death/build/_raw"
"""
import os
import sys
import glob

import numpy as np
import cv2

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from chroma import bg_mask, BLUE   # noqa: E402


def load_bgr(path):
    # Windows 中文路径必须走 imdecode
    data = np.fromfile(path, dtype=np.uint8)
    return cv2.imdecode(data, cv2.IMREAD_COLOR)


def analyse(raw_dir, kind=BLUE):
    files = sorted(glob.glob(os.path.join(raw_dir, "*.png")))
    if not files:
        raise SystemExit("no frames in " + raw_dir)

    prev_gray = None
    rows = []
    for i, f in enumerate(files):
        bgr = load_bgr(f)
        if bgr is None:
            continue
        rgb = cv2.cvtColor(bgr, cv2.COLOR_BGR2RGB)
        m = ~bg_mask(rgb, kind, margin=45, floor=90)
        m = (m.astype(np.uint8)) * 255
        # 去掉零散噪点
        m = cv2.morphologyEx(m, cv2.MORPH_OPEN, np.ones((3, 3), np.uint8))
        ys, xs = np.where(m > 0)
        if len(ys) == 0:
            rows.append((i + 1, 0, 0, 0, 0, 0.0))
            prev_gray = None
            continue
        y0, y1 = int(ys.min()), int(ys.max())
        x0, x1 = int(xs.min()), int(xs.max())
        h = y1 - y0 + 1
        w = x1 - x0 + 1
        cx = float(xs.mean())
        cy = float(ys.mean())
        gray = cv2.cvtColor(bgr, cv2.COLOR_BGR2GRAY).astype(np.int16)
        if prev_gray is not None and prev_gray.shape == gray.shape:
            diff = float(np.abs(gray - prev_gray)[m > 0].mean())
        else:
            diff = 0.0
        prev_gray = gray
        rows.append((i + 1, y0, y1, h, w, cx, cy, diff))
    return rows


def main():
    raw_dir = sys.argv[1] if len(sys.argv) > 1 else \
        "Enemy/_inbox/_outbox/武士/Death/build/_raw"
    rows = analyse(raw_dir)
    print("idx  y0    y1    h    w     cx      cy      diff")
    maxh = max(r[3] for r in rows)
    for r in rows:
        if len(r) < 7:
            print("%3d  empty" % r[0])
            continue
        idx, y0, y1, h, w, cx, cy = r[:7]
        diff = r[7] if len(r) > 7 else 0.0
        bar = "#" * int(round(h / max(1, maxh) * 40))
        print("%3d %5d %5d %4d %4d %7.1f %7.1f %6.2f %s"
              % (idx, y0, y1, h, w, cx, cy, diff, bar))


if __name__ == "__main__":
    main()
