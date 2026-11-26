# -*- coding: utf-8 -*-
"""擦箭后的收尾：去绿色淤色 + 拼 4x3 精灵表 + 出预览视频。

用法：
  py -3 _finish_attack.py --frames <clean帧目录> --out <输出目录> --mp4 <预览mp4路径>
"""
import argparse
import glob
import os
import subprocess

import numpy as np
from PIL import Image

CELL = 512
COLS, ROWS = 4, 3


def despill(arr):
    """绿色淤色：抠像残留被补色带进掌心和弓弦，把 G 超出的部分压掉"""
    f = arr.astype(np.int16)
    r, g, b, a = f[..., 0], f[..., 1], f[..., 2], f[..., 3]
    over = g - np.maximum(r, b)
    m = (over > 4) & (a > 0)
    f[..., 1] = np.where(m, g - (over * 0.9).astype(np.int16), g)
    f[..., 1] = np.clip(f[..., 1], 0, 255)
    return np.dstack([f[..., :3].astype(np.uint8), arr[..., 3]])


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--frames', required=True)
    ap.add_argument('--out', required=True)
    ap.add_argument('--mp4', default=None)
    args = ap.parse_args()

    files = sorted(glob.glob(os.path.join(args.frames, '*.png')))
    assert len(files) == COLS * ROWS, '帧数不是 12：%d' % len(files)
    os.makedirs(args.out, exist_ok=True)

    sheet = Image.new('RGBA', (CELL * COLS, CELL * ROWS), (0, 0, 0, 0))
    fixed = []
    for i, f in enumerate(files):
        arr = despill(np.array(Image.open(f).convert('RGBA')))
        im = Image.fromarray(arr, 'RGBA')
        fixed.append(im)
        sheet.paste(im, ((i % COLS) * CELL, (i // COLS) * CELL))
    sheet.save(os.path.join(args.out, 'sheet_R.png'))
    sheet.transpose(Image.FLIP_LEFT_RIGHT).save(os.path.join(args.out, 'sheet_L.png'))

    os.makedirs(os.path.join(args.out, 'frames'), exist_ok=True)
    for i, im in enumerate(fixed):
        im.save(os.path.join(args.out, 'frames', '%03d.png' % i))

    if args.mp4:
        tmp = os.path.join(args.out, '_prev')
        os.makedirs(tmp, exist_ok=True)
        for i, im in enumerate(fixed):
            bg = Image.new('RGBA', im.size, (30, 30, 34, 255))
            bg.alpha_composite(im)
            bg.convert('RGB').save(os.path.join(tmp, '%03d.png' % i))
        cmd = ['ffmpeg', '-y', '-framerate', '10', '-i', os.path.join(tmp, '%03d.png'),
               '-vf', 'scale=720:720:flags=neighbor', '-c:v', 'libx264', '-pix_fmt', 'yuv420p',
               '-crf', '18', args.mp4]
        r = subprocess.run(cmd, capture_output=True)
        print('ffmpeg rc', r.returncode, r.stderr.decode('utf-8', 'ignore')[-300:] if r.returncode else '')
    print('sheet', sheet.size)


if __name__ == '__main__':
    main()
