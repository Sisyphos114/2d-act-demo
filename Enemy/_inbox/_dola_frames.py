# -*- coding: utf-8 -*-
"""用 OpenCV 解码（这台机器 PATH 上的 ffmpeg 是 2013 版，不认 HEVC/hvc1）→ 抽帧 + 联系图。

用法：
  python _dola_frames.py <mp4> <输出目录> [--n 12] [--all]
输出：
  <输出目录>/frames/f0000.png ...     逐帧 PNG（--all 时全抽，否则抽 n 帧等间隔）
  <输出目录>/contact.png              4 列联系图
  <输出目录>/_frames.json             抽帧信息（尺寸/帧数/fps/取样索引）
"""
import json
import os
import sys

import cv2
import numpy as np
from PIL import Image


def imwrite_u(path, bgr):
    """cv2.imwrite 在 Windows 上不支持中文路径，走 PIL（RGB）写盘。"""
    Image.fromarray(bgr[:, :, ::-1]).save(path)


def imread_u(path):
    return np.array(Image.open(path).convert("RGB"))[:, :, ::-1].copy()


def main():
    mp4, outdir = sys.argv[1], sys.argv[2]
    n = 12
    if "--n" in sys.argv:
        n = int(sys.argv[sys.argv.index("--n") + 1])
    all_frames = "--all" in sys.argv

    os.makedirs(os.path.join(outdir, "frames"), exist_ok=True)
    cap = cv2.VideoCapture(mp4)
    if not cap.isOpened():
        raise SystemExit(f"打不开视频：{mp4}")
    total = int(cap.get(cv2.CAP_PROP_FRAME_COUNT))
    fps = cap.get(cv2.CAP_PROP_FPS)
    w = int(cap.get(cv2.CAP_PROP_FRAME_WIDTH))
    h = int(cap.get(cv2.CAP_PROP_FRAME_HEIGHT))

    idxs = list(range(total)) if all_frames else [
        min(total - 1, round(i * (total - 1) / max(1, n - 1))) for i in range(n)]

    saved, thumbs = [], []
    want = set(idxs)
    i = 0
    while True:
        ok, frame = cap.read()
        if not ok:
            break
        if i in want:
            p = os.path.join(outdir, "frames", f"f{i:04d}.png")
            imwrite_u(p, frame)
            saved.append(p)
            thumb = cv2.resize(frame, (240, 240), interpolation=cv2.INTER_NEAREST)
            thumbs.append(thumb)
        i += 1
    cap.release()

    # 4 列联系图
    if thumbs:
        cols = 4
        rows = (len(thumbs) + cols - 1) // cols
        sheet = np.zeros((rows * 240, cols * 240, 3), np.uint8)
        for k, t in enumerate(thumbs):
            r, c = divmod(k, cols)
            sheet[r * 240:(r + 1) * 240, c * 240:(c + 1) * 240] = t
        imwrite_u(os.path.join(outdir, "contact.png"), sheet)

    # 背景色抽样（取四角 10x10 均值）判断幕色纯度
    corners = []
    if saved:
        f0 = imread_u(saved[0])
        for (y, x) in [(5, 5), (5, w - 15), (h - 15, 5), (h - 15, w - 15)]:
            corners.append([int(v) for v in f0[y:y + 10, x:x + 10].reshape(-1, 3).mean(axis=0)])

    meta = {"src": mp4, "width": w, "height": h, "fps": fps, "total_frames": total,
            "sampled": saved, "cornerBGR": corners}
    json.dump(meta, open(os.path.join(outdir, "_frames.json"), "w", encoding="utf-8"),
              ensure_ascii=False, indent=1)
    print(json.dumps({k: v for k, v in meta.items() if k != "sampled"}, ensure_ascii=False))
    print("frames:", len(saved))


main()
