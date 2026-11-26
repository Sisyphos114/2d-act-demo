# -*- coding: utf-8 -*-
"""把抽帧后的某一帧（512 RGBA）做成「下一段连招」的图生图参考图（1024 纯绿底）。

为什么要这么绕：
  连招必须接着上一段的**未收刀帧**起手，否则模型会从持刀待机重新拔一次刀。
  抽出来的帧是透明 PNG，豆包图生图要的是**纯绿底整张图**，所以这里按
  上一张参考图（浣熊_拔刀斩起手_green_1024.png，角色高 602 / 脚底 y=766 / 身体中线 x=502）
  的同款构图摆位，保证两段之间的角色大小与站位一致。

判据（摆位用）：
  * 高度用 alpha bbox 高度（帽子尖到脚底）；
  * 水平用**下半身（腿/袴）像素的 x 均值**当身体中线 —— 拿整幅 bbox 中心会被
    平伸出去的刀带偏几十像素。
"""
import argparse
import os
import sys

import cv2
import numpy as np

GREEN = np.array([0, 255, 0], np.uint8)


def imread_u(path):
    return cv2.imdecode(np.fromfile(path, dtype=np.uint8), cv2.IMREAD_UNCHANGED)


def imwrite_u(path, im):
    ok, buf = cv2.imencode(os.path.splitext(path)[1] or ".png", im)
    if not ok:
        raise RuntimeError("encode failed")
    open(path, "wb").write(buf.tobytes())


def body_center_x(alpha):
    ys, xs = np.nonzero(alpha > 32)
    y0, y1 = ys.min(), ys.max()
    low = ys > y1 - int((y1 - y0 + 1) * 0.28)     # 下方 28% = 腿/脚
    return float(xs[low].mean()), (y0, y1)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--frame", required=True, help="抽帧后的 RGBA png（512 格）")
    ap.add_argument("--out", required=True)
    ap.add_argument("--scale", type=float, default=2.0)
    ap.add_argument("--size", type=int, default=1024)
    ap.add_argument("--feet-y", type=int, default=766)
    ap.add_argument("--center-x", type=int, default=502)
    a = ap.parse_args()

    fr = imread_u(a.frame)
    if fr.shape[2] == 3:
        raise SystemExit("需要带 alpha 的抽帧 png")
    alpha = fr[:, :, 3]
    cx_low, (y0, y1) = body_center_x(alpha)
    h = y1 - y0 + 1
    print(f"帧内：bbox 高 {h}，身体中线 x={cx_low:.1f}，脚底 y={y1}")

    s = a.scale
    new = cv2.resize(fr, None, fx=s, fy=s, interpolation=cv2.INTER_NEAREST)
    H, W = new.shape[:2]

    # 缩放后重新量（nearest 缩放量级一致，但别假设）
    a2 = new[:, :, 3]
    cx2, (ny0, ny1) = body_center_x(a2)

    canvas = np.full((a.size, a.size, 3), 255, np.uint8)
    canvas[:, :] = GREEN
    ox = int(round(a.center_x - cx2))
    oy = int(round(a.feet_y - ny1))
    print(f"缩放 ×{s}：{W}×{H}，落位 offset=({ox},{oy})")

    x0, y0c = max(0, ox), max(0, oy)
    x1, y1c = min(a.size, ox + W), min(a.size, oy + H)
    sx0, sy0 = x0 - ox, y0c - oy
    sx1, sy1 = sx0 + (x1 - x0), sy0 + (y1c - y0c)
    sub = new[sy0:sy1, sx0:sx1]
    al = (sub[:, :, 3:4].astype(np.float32) / 255.0)
    dst = canvas[y0c:y1c, x0:x1].astype(np.float32)
    canvas[y0c:y1c, x0:x1] = (sub[:, :, :3].astype(np.float32) * al + dst * (1 - al)).astype(np.uint8)

    os.makedirs(os.path.dirname(os.path.abspath(a.out)), exist_ok=True)
    imwrite_u(a.out, canvas)

    # 自检：前景 bbox 与残留绿
    d = np.linalg.norm(canvas.astype(int) - np.array([0, 255, 0]), axis=2)
    m = (d > 90).astype(np.uint8)
    m[:3] = m[-3:] = 0
    m[:, :3] = m[:, -3:] = 0
    n, lab, stats, _ = cv2.connectedComponentsWithStats(m, 8)
    i = 1 + int(np.argmax(stats[1:, 4]))
    x, y, w, hh, area = stats[i]
    print(f"输出 {a.out}  角色 bbox=({x},{y},{w},{hh}) 面积{area} 高{hh}")
    g = canvas[:, :, 1].astype(int) - np.maximum(canvas[:, :, 0], canvas[:, :, 2]).astype(int)
    print(f"  残留绿像素（G-max(R,B)>40 且非纯底）: {int(((g > 40) & (d > 90)).sum())}")


if __name__ == "__main__":
    main()
