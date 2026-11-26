# -*- coding: utf-8 -*-
"""清掉精灵表里"暗绿"的接地像素（模型偷偷画的草地 / 地面阴影）。

为什么需要：2026-11-15 04 骷髅弓手 Run 出片，脚下每帧都有一块**深绿**残留，
extract 的「残留绿色 0.01%」只统计高饱和绿，抓不到这种暗绿；实机里会看到绿块。
prompt 已加「不许画地面」禁令，但对已出的片子用这个脚本补救（零额度）。

判据：alpha>0 且 G 比 R、B 都高 30 以上 = 幕色残留，直接置全透明。
白骨是中性灰白（G−R 约 5）、皮甲是褐色（R>G），都不会误伤。
用法：py -3 Tools/pipeline/strip_ground_green.py <png...>
"""
import sys

import numpy as np
from PIL import Image


def strip(path):
    im = Image.open(path).convert("RGBA")
    a = np.array(im)
    r, g, b = a[..., 0].astype(int), a[..., 1].astype(int), a[..., 2].astype(int)
    al = a[..., 3]
    kill = (al > 0) & (g > r + 30) & (g > b + 30)
    n = int(kill.sum())
    if n:
        a[..., 3] = np.where(kill, 0, al)
        Image.fromarray(a).save(path)
    return n


def main():
    total = 0
    for p in sys.argv[1:]:
        n = strip(p)
        total += n
        print("%-60s 清除 %d px" % (p.split("/")[-1], n))
    print("合计 %d px" % total)


if __name__ == "__main__":
    main()
