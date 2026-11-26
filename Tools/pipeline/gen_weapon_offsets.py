# -*- coding: utf-8 -*-
"""量出某个 clip 的逐帧「腰带线」，生成 WeaponAttach 能直接用的偏移表。

原理：白道服是浣熊躯干独有的颜色，它的**下摆最低点**可作为腰带线的稳定代理
（比数青蓝 hakama 稳，hakama 在动作里会大幅变形）。逐帧量这条线，
相对 Idle 基准（y=277）取差，就是刀该跟随的 y 位移。

用法：
    py -3 Tools/pipeline/gen_weapon_offsets.py Attack1 Attack2        # 打印逐帧表
    py -3 Tools/pipeline/gen_weapon_offsets.py --base-only            # 只量 Idle 基准
    py -3 Tools/pipeline/gen_weapon_offsets.py Jump Attack3 --span     # 附跨度分析

判定：跨度 >30px 的 clip 必须用逐帧表（frameOffsets），否则单个 clip 偏移就够。
x 方向默认给 0 —— 实测前倾帧「下摆最低点」会跑到身后，x 跟随反而把刀带偏；
只有 body 整体水平位移（不是姿态变化）才需要 x 跟随。
"""
import argparse
import glob
import os

import cv2
import numpy as np

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
OUTBOX = os.path.join(ROOT, "Enemy", "_outbox", "浣熊浪人")


def imread(path):
    with open(path, "rb") as f:
        return cv2.imdecode(np.frombuffer(f.read(), np.uint8), cv2.IMREAD_UNCHANGED)


def hem_y(path):
    """白道服下摆最低点（图像 y，向下为正）。"""
    im = imread(path)
    if im is None or im.shape[2] < 4:
        return None
    b, g, r = im[:, :, 0].astype(int), im[:, :, 1].astype(int), im[:, :, 2].astype(int)
    a = im[:, :, 3] > 128
    white = a & (r > 170) & (g > 160) & (b > 160)
    if white.sum() < 120:
        return None
    ys, _ = np.where(white)
    return int(ys.max())


def frames(clip):
    return sorted(glob.glob(os.path.join(OUTBOX, clip, "frames", "*.png")))


def median_y(clip):
    vals = [hem_y(f) for f in frames(clip)]
    vals = [v for v in vals if v is not None]
    return int(np.median(vals)) if vals else None


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("clips", nargs="*", help="要量的动作名（留空 = 全部已出片的）")
    ap.add_argument("--base", default="Idle")
    ap.add_argument("--base-only", action="store_true")
    ap.add_argument("--span", action="store_true", help="附跨度分析，提示该用逐帧还是单偏移")
    a = ap.parse_args()

    base = median_y(a.base)
    print("基准 %s 腰线中位 y=%d" % (a.base, base))
    if a.base_only:
        return

    clips = a.clips or sorted(
        d for d in os.listdir(OUTBOX)
        if os.path.isdir(os.path.join(OUTBOX, d)) and not d.startswith("_")
    )
    for clip in clips:
        fs = frames(clip)
        if not fs:
            continue
        vals = [hem_y(f) for f in fs]
        offs = [0 if v is None else -(v - base) for v in vals]
        med = median_y(clip)
        span = max(offs) - min(offs)
        print("\n=== %s  frames=%d  中位腰线=%d  跨度=%d px ===" % (clip, len(fs), med, span))
        if a.span:
            verdict = "逐帧表 frameOffsets" if span > 30 else "单偏移 clipOffsets"
            print("  建议：%s" % verdict)
        for i, off in enumerate(offs):
            print('                    new FrameOffDef { clip = "%s", frame = %2d, px = new Vector2(0f, %4df) },'
                  % (clip, i, off))


if __name__ == "__main__":
    main()
