# -*- coding: utf-8 -*-
"""手工修机甲侧视基准图：①填掉头部右侧垂下来的碎线 ②红色传感器切成前段亮/后段烧毁。

理由：豆包图生图连着两版把头部改坏（多出碎裂装甲 + 垂落的碎线），局部损伤这种精细编辑
它做不了。这里改成像素级手术：碎线都在纯蓝背景上，直接按多边形填背景色；传感器是
一条简单的红色发光斜带，按 x 分两段上色 + 竖直缺口即可读成"被砍断"。

用法：py -3 _mecha_side_fix.py --in mecha_side_idle_v3.png --out mecha_side_idle_v5.png
"""
import argparse
import os

import numpy as np
from PIL import Image, ImageDraw


def bg_color(a, box):
    x0, y0, x1, y1 = box
    patch = a[y0:y1, x0:x1].reshape(-1, 3)
    # 取最亮的蓝（背景无渐变但有轻微 vig），用中位数足够
    return np.median(patch, axis=0)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--in", dest="src", required=True)
    ap.add_argument("--out", dest="dst", required=True)
    a = ap.parse_args()

    im = Image.open(a.src).convert("RGB")
    arr = np.array(im).astype(np.uint8)
    W, H = im.size

    # ① 碎线：头部右侧、下缘以下、纯蓝背景区
    #    x>=803 才能保证不碰到下颌；y>=396 以下是只有碎线的空域
    blue = bg_color(arr, (950, 600, 1100, 700))
    print("bg =", blue)
    fills = [
        [(803, 396), (925, 396), (925, 482), (803, 482)],
        # 兜住 396 以上、贴着头壳外侧的一条窄缝（碎线从 393 开始垂）
        [(812, 386), (900, 386), (900, 400), (812, 400)],
    ]
    d = ImageDraw.Draw(im)
    for poly in fills:
        d.polygon(poly, fill=tuple(int(v) for v in blue))

    arr = np.array(im).astype(np.int16)
    R, G, B = arr[:, :, 0], arr[:, :, 1], arr[:, :, 2]
    # ② 传感器：红色发光区
    glow = (R > 105) & (R - G > 45) & (R - B > 25) & (R > G + 45)
    ys, xs = np.where(glow)
    keep = (xs > 690) & (xs < 810) & (ys > 335) & (ys < 405)
    ys, xs = ys[keep], xs[keep]
    print("eye px =", len(xs), "x[%d:%d] y[%d:%d]" % (xs.min(), xs.max(), ys.min(), ys.max()))
    x_mid, x_end = int(np.percentile(xs, 55)), xs.max()

    # 后段（x < x_mid）压成烧毁：整体乘暗、保留原形状与纹理，只有贴缺口的 6px 留一点暗红余温
    for y, x in zip(ys, xs):
        if x < x_mid:
            k = 0.42 if x >= x_mid - 6 else 0.16
            arr[y, x] = (arr[y, x] * k + np.array([4, 3, 3])).astype(np.int16)

    im = Image.fromarray(arr.clip(0, 255).astype(np.uint8))
    d = ImageDraw.Draw(im)
    # 缺口只压在传感器本身的高度范围内（不出头壳）：2px 近黑切缝 + 1px 灰白断面
    y0, y1 = int(np.percentile(ys, 2)), int(np.percentile(ys, 98))
    d.line([(x_mid - 2, y0), (x_mid, y1)], fill=(8, 8, 9), width=3)
    d.line([(x_mid + 1, y0 + 1), (x_mid + 3, y1)], fill=(96, 101, 107), width=1)

    os.makedirs(os.path.dirname(os.path.abspath(a.dst)), exist_ok=True)
    im.save(a.dst)
    print("saved", a.dst, im.size)


if __name__ == "__main__":
    main()
