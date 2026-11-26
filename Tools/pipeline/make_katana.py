#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""浣熊浪人 · 武士刀（刀鞘态）独立美术件生成器。

为什么手绘而不是 AI 出图：
  1) 零额度 —— 平台额度已撞顶，工件不能依赖出片；
  2) 像素密度与调色板可精确对齐角色帧（AI 出图必然换一套画风，
     小尺寸武装件画风不一致比"少一把刀"更丑）；
  3) 尺寸/角度/挂点全是参数，可反复试摆、不烧任何额度。

关键约定（决定了 Unity 侧零对位）：
  输出画布固定 512x512、**与角色精灵表同格坐标系**（脚底 382、格心 256）。
  角色 sheet 的 spritePivot = (0.5, 0.5)、PPU = 128，所以只要本图同尺寸同轴心，
  UnityEngine 里子节点 localPosition=(0,0,0) 就能精确压在角色身上，
  且 body.flipX 与 weapon.flipX 绕同一根竖轴镜像 —— 不需要任何手工偏移。

画法要点（2026-11-17 踩过的坑）：
  · 鞘身/柄必须用**多边形一次性填充**，逐条横带叠画会让高光、轮廓变成虚线；
  · 鐔是垂直于刀身的圆盘，侧视是**竖椭圆**，画成正圆会读成"单片眼镜/孔洞"；
  · 直线鞘读起来像铁棍，必须给「反り」弧度；鞘尾要收口 + 金属包边。

用法：
  python Tools/pipeline/make_katana.py --out /tmp/k.png --anchor 308,282 --angle 18 \
      --scab 96 --hilt 34 --sori 5 --preview <角色帧>
"""
import argparse
import math
import os

import cv2
import numpy as np

CELL = 512

# ---- 调色板：取自角色 Idle 首帧实测 ----
SCAB = (26, 24, 34)        # 鞘身 漆黒（与腰带同族）
SCAB_HI = (88, 82, 100)    # 鞘身上缘高光（漆面反光）
SCAB_LO = (9, 8, 13)       # 鞘身下缘阴影
MOUTH = (120, 112, 128)    # 鞘口金属环
MOUTH_LO = (52, 48, 60)
TSUBA = (64, 58, 52)       # 鐔 暗铁
TSUBA_HI = (104, 96, 82)
TSUBA_LO = (28, 25, 24)
WRAP = (238, 232, 228)     # 柄卷 白（与道服同族）
WRAP_SH = (168, 152, 168)
DIA = (46, 42, 52)         # 柄卷菱格
KAPI = (34, 32, 44)        # 柄头


def _line(img, p, q, color, th=1):
    cv2.line(img, (int(round(p[0])), int(round(p[1]))),
             (int(round(q[0])), int(round(q[1]))), color, th, cv2.LINE_8)


def _imread(path):
    """中文路径安全读图：cv2.imread 在非 ASCII 路径下直接返回 None。"""
    with open(path, "rb") as f:
        buf = np.frombuffer(f.read(), np.uint8)
    return cv2.imdecode(buf, cv2.IMREAD_UNCHANGED)


def _imwrite(path, img):
    """中文路径安全写图：cv2.imwrite 同理会静默失败。"""
    ext = os.path.splitext(path)[1] or ".png"
    ok, buf = cv2.imencode(ext, img)
    if not ok:
        raise IOError("encode 失败：" + path)
    with open(path, "wb") as f:
        f.write(buf.tobytes())


def build(anchor, angle_deg, scab_len, hilt_len, sori=5.0, tsuba_r=8.5, tsuba_w=2.6):
    """在 512 格坐标里生成刀鞘。anchor = 鐔 中心（图像坐标，y 向下）。"""
    img = np.zeros((CELL, CELL, 4), np.uint8)

    a = math.radians(angle_deg)
    u = np.array([math.cos(a), -math.sin(a)])     # 轴：正 = 柄那侧（前上方）
    v = np.array([-u[1], u[0]])                   # 垂线：指向画面下方
    A = np.array(anchor, float)

    def center(t):
        """带反り的轴向取点：鞘段沿 -v（画面上方）微鼓。"""
        bow = -sori * math.sin(math.pi * min(1.0, -t / scab_len)) if t < 0 else 0.0
        return A + u * t + v * bow

    def half_scab(t):
        s = -t / scab_len                        # 0=鞘口 1=鞘尾
        h = 6.0 - 1.9 * s
        if s < 0.05:
            h = 6.3
        if s > 0.90:                             # 鞘尾收口
            h *= 1.0 - (s - 0.90) / 0.10 * 0.45
        return h

    def half_hilt(t):
        s = (t - 1.5) / max(1.0, hilt_len - 1.5)
        return 5.4 - 1.2 * s

    def solid(t0, t1, halffn, color, step=0.25):
        """多边形一次性填充：上缘点 + 下缘点倒序，硬边无断线。"""
        ts = np.arange(t0, t1 + 1e-6, step)
        if len(ts) < 2:
            return
        up = [center(t) - v * halffn(t) for t in ts]
        dn = [center(t) + v * halffn(t) for t in ts]
        poly = np.array([[int(round(p[0])), int(round(p[1]))] for p in up + dn[::-1]], np.int32)
        cv2.fillPoly(img, [poly], color + (255,), cv2.LINE_8)

    def streak(t0, t1, halffn, off, color, step=0.5):
        """沿轴向画一条连续细线（高光/阴影），off 从中心线算起。"""
        ts = np.arange(t0, t1 + 1e-6, step)
        pts = np.array([[int(round(p[0])), int(round(p[1]))]
                        for p in (center(t) - v * off(halffn(t)) for t in ts)], np.int32)
        if len(pts) >= 2:
            cv2.polylines(img, [pts], False, color + (255,), 1, cv2.LINE_8)

    # 1) 鞘身（含鞘尾收口）
    solid(-scab_len, -1.5, half_scab, SCAB)
    # 2) 柄
    solid(1.5, hilt_len, half_hilt, WRAP)

    # 3) 鞘口金属环
    solid(-9.0, -1.5, lambda t: half_scab(t) + 0.7, MOUTH_LO)
    solid(-8.0, -2.0, lambda t: half_scab(t) + 0.2, MOUTH)
    # 4) 鞘尾金属包边
    solid(-scab_len, -scab_len + 7, lambda t: half_scab(t) + 0.4, MOUTH_LO)

    # 5) 高光 / 阴影（连续细线，不会断成虚线）
    streak(-scab_len + 6, -9, half_scab, lambda h: h - 1.6, SCAB_HI)
    streak(-scab_len + 3, -10, half_scab, lambda h: h - 0.6, SCAB_LO)
    streak(2, hilt_len - 4, half_hilt, lambda h: h - 1.4, (252, 248, 246))
    streak(2, hilt_len - 4, half_hilt, lambda h: h - 0.5, WRAP_SH)

    # 6) 鐔：垂直于刀身的圆盘 → 侧视是竖椭圆
    th = np.linspace(0, 2 * math.pi, 96)
    ell = [A + u * (tsuba_w * math.cos(s)) + v * (tsuba_r * math.sin(s)) for s in th]
    poly = np.array([[int(round(p[0])), int(round(p[1]))] for p in ell], np.int32)
    cv2.fillPoly(img, [poly], TSUBA + (255,), cv2.LINE_8)
    cv2.polylines(img, [poly], True, TSUBA_HI + (255,), 1, cv2.LINE_8)
    inner = [A + u * (tsuba_w * 0.45 * math.cos(s)) + v * (tsuba_r * 0.42 * math.sin(s)) for s in th]
    cv2.polylines(img, [np.array([[int(round(p[0])), int(round(p[1]))] for p in inner], np.int32)],
                  True, TSUBA_LO + (255,), 1, cv2.LINE_8)

    # 7) 柄卷菱格（只画在柄上，斜纹跨过刀身）
    t = 6.0
    while t < hilt_len - 3.5:
        h = half_hilt(t)
        p0 = center(t) - v * (h - 0.6)
        p1 = center(t + 4.0) + v * (h - 0.6)
        _line(img, p0, p1, DIA + (255,))
        t += 8.0

    # 8) 柄头
    solid(hilt_len - 3.0, hilt_len, half_hilt, KAPI)

    return img


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out", default="")
    ap.add_argument("--anchor", default="308,282", help="鐔中心 x,y（512 格图像坐标）")
    ap.add_argument("--angle", type=float, default=18.0, help="柄方向相对水平的上扬角")
    ap.add_argument("--scab", type=float, default=96.0, help="鞘长 px")
    ap.add_argument("--hilt", type=float, default=34.0, help="柄长 px")
    ap.add_argument("--sori", type=float, default=5.0, help="鞘的反り弧度 px（0=直棍）")
    ap.add_argument("--preview", default="", help="合成预览用的角色帧（可多张，逗号分隔）")
    ap.add_argument("--bg", default="255,0,255", help="预览底色")
    ap.add_argument("--zoom", type=float, default=0.0, help=">1 时整体放大预览")
    args = ap.parse_args()

    ax, ay = [float(v) for v in args.anchor.split(",")]
    kat = build((ax, ay), args.angle, args.scab, args.hilt, args.sori)

    if args.out:
        d = os.path.dirname(os.path.abspath(args.out))
        if d:
            os.makedirs(d, exist_ok=True)
        _imwrite(args.out, kat)
        ys, xs = np.where(kat[:, :, 3] > 0)
        print("写出 %s  非透明 bbox x %d~%d y %d~%d (%dx%d)"
              % (args.out, xs.min(), xs.max(), ys.min(), ys.max(),
                 xs.max() - xs.min() + 1, ys.max() - ys.min() + 1))

    if args.preview:
        bgc = tuple(int(v) for v in args.bg.split(","))[::-1]
        tiles = []
        for p in args.preview.split(","):
            ch = _imread(p)
            if ch is None:
                print("跳过（读不到）", p)
                continue
            if ch.shape[0] != CELL:
                ch = cv2.resize(ch, (CELL, CELL), interpolation=cv2.INTER_NEAREST)
            canvas = np.zeros((CELL, CELL, 3), np.uint8)
            canvas[:] = bgc
            a1 = ch[:, :, 3:4] / 255.0
            canvas = (ch[:, :, :3] * a1 + canvas * (1 - a1)).astype(np.uint8)
            a2 = kat[:, :, 3:4] / 255.0
            canvas = (kat[:, :, :3] * a2 + canvas * (1 - a2)).astype(np.uint8)
            cv2.line(canvas, (0, int(ay)), (CELL, int(ay)), (0, 255, 255), 1)
            tiles.append(canvas[:, 140:400])
        if tiles:
            strip = np.hstack(tiles)
            if args.zoom > 1:
                strip = cv2.resize(strip, None, fx=args.zoom, fy=args.zoom,
                                   interpolation=cv2.INTER_NEAREST)
            out = (os.path.splitext(args.out)[0] + "_preview.png") if args.out else "/tmp/katana_preview.png"
            _imwrite(out, strip)
            print("预览", out, strip.shape)


if __name__ == "__main__":
    main()
