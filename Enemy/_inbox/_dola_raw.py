# -*- coding: utf-8 -*-
"""把 HEVC mp4 全帧解码成 <outdir>/_raw/%05d.png（命名对齐 ffmpeg 的 %05d，从 1 开始）。

这样 extract.py 的 extract_all(reuse=True) 会直接复用这批帧，
整条抠像/归一化/拼表链路不用改，也不用把 HEVC 转码（本机 ffmpeg 是 2013 版）。

用法：python _dola_raw.py <mp4> <outdir>
"""
import os
import sys

import cv2
from PIL import Image


def main():
    mp4, outdir = sys.argv[1], sys.argv[2]
    raw = os.path.join(outdir, "_raw")
    os.makedirs(raw, exist_ok=True)
    cap = cv2.VideoCapture(mp4)
    if not cap.isOpened():
        raise SystemExit(f"打不开：{mp4}")
    i = 0
    while True:
        ok, frame = cap.read()
        if not ok:
            break
        i += 1
        p = os.path.join(raw, f"{i:05d}.png")
        Image.fromarray(frame[:, :, ::-1]).save(p)
    cap.release()
    print(f"写出 {i} 帧 → {raw}")


main()
