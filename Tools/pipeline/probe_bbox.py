# -*- coding: utf-8 -*-
"""量生成视频里角色的逐帧 bbox，给 extract.py 定 --ref-height / --target-height。

为什么需要它：`extract.normalize` 在角色**宽度超过格子**时会按 k 逐帧等比缩小
（extract.py 378 行），于是「翼展宽的那几帧人物偏小、收翅的帧偏大」，播起来就是抖动。
翼展类角色（蝙蝠、飞龙、冰霜巨龙）必须先量出**最大宽高比**，再倒推 target_height，
保证最宽的那一帧也塞得进 512 格。

用法：
    py -3 Tools/pipeline/probe_bbox.py --src Enemy/_inbox/蝙蝠/Idle.mp4 --chroma green
    py -3 Tools/pipeline/probe_bbox.py --src ... --samples 24
"""
import argparse
import os
import sys

import numpy as np

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import extract as EX  # noqa: E402
import chroma as CH   # noqa: E402

CELL = 512
SAFE = 500          # 左右各留 6px 余量


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--src", required=True)
    ap.add_argument("--chroma", default="green")
    ap.add_argument("--samples", type=int, default=16)
    ap.add_argument("--target-height", type=int, default=0,
                    help="不传则自动给建议值")
    a = ap.parse_args()

    kind = CH.resolve(a.chroma)
    tmp = os.path.join(os.path.dirname(os.path.abspath(a.src)), "_probe_tmp")
    files = EX.extract_all(a.src, tmp, 1, decoder="auto")
    n = len(files)
    k = min(a.samples, n)
    print("总帧数 %d，均匀取 %d 帧" % (n, k))

    idxs = sorted({int(round(i * (n - 1) / max(1, k - 1))) for i in range(k)})

    from PIL import Image
    rows = []
    for i in idxs:
        p = files[i]
        im = Image.open(p)
        rgba, fg = EX.cut_bg(im, kind)
        st = EX.frame_stats(rgba, fg)
        if st is None:
            rows.append((i, 0, 0, 0.0, 0, 0))
            continue
        h = st["y1"] - st["y0"]
        w = st["x1"] - st["x0"]
        rows.append((i, h, w, w / max(h, 1), st["y0"], st["y1"]))

    hs = [r[1] for r in rows if r[1] > 0]
    asp = [r[3] for r in rows if r[1] > 0]
    if not hs:
        print("!! 没测到前景，检查幕色或视频")
        return

    print("\n idx   高   宽   宽高比   顶部   底部")
    for i, h, w, A, y0, y1 in rows:
        print("%4d %4d %4d   %5.2f   %4d   %4d" % (i, h, w, A, y0, y1))

    med_h = float(np.median(hs))
    max_asp = float(max(asp))
    print("\n高度 中位 %.1f  最小 %d  最大 %d  （帧间波动 %.1f%%）"
          % (med_h, min(hs), max(hs), 100.0 * (max(hs) - min(hs)) / med_h))
    print("最大宽高比 %.3f" % max_asp)

    fit_h = int(SAFE / max_asp)
    print("\n建议：--ref-height %.1f --target-height %d（按最宽帧算，上限 %d）"
          % (med_h, min(fit_h, 235), fit_h))
    if fit_h < 235:
        print("注意：翼展太宽，target-height 被压到 %d；若要 235 必须裁掉翼尖或接受逐帧缩放抖动"
              % fit_h)


if __name__ == "__main__":
    main()
