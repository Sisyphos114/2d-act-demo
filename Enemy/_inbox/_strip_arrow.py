# -*- coding: utf-8 -*-
"""把模型自己补画的箭从精灵帧里抹掉（仅用于 04 骷髅弓手 Attack v1）。

为什么不用 cv2.inpaint：整条带一起补，会把箭外圈的暗绿描边当成邻域，
结果在箭原来的位置留下一条黑槽。改成「只补箭自己的像素」：

  1. band = 箭轴折线，垂直宽度 24（Hough 抓到的是箭的上边缘，要以它为中心覆盖整根箭）
  2. mask = band 内的「暗色」像素 —— 骨头白 max(RGB) >= 195，箭杆是木质棕、带深色描边
     弓虽然也是棕色，但它在 band 内是竖直的，垂直插值会自然接上，不会断
  3. 箭头是骨白色，靠「暗像素最右端之后整段抹掉」来处理
  4. 逐列垂直插值：取该列上下最近的「未涂掩膜且实心」的像素，按距离线性混合
     上下都没有 → 判为背景，alpha 归 0（顺带清掉暗绿描边）

用法：
  py -3 _strip_arrow.py --src <含frames的目录> --out <输出目录> [--dry]
"""
import argparse
import glob
import os

import cv2
import numpy as np
from PIL import Image

Y_MIN, Y_MAX = 185, 275
SLOPE_MAX = 0.85
LEN_MIN = 80
BAND_W = 24
DARK_MAX = 195

OVERRIDE = {
    # f01 的箭是 45° 斜的，自动筛不到，坐标由 PCA 拟合得出
    '001.png': (258, 306, 362, 370, 18),
}


def find_lines(arr, verbose=False):
    a = arr[..., 3]
    solid = (a > 0).astype(np.uint8)
    op = cv2.morphologyEx(solid, cv2.MORPH_OPEN,
                          cv2.getStructuringElement(cv2.MORPH_RECT, (1, 6)))
    thin = (solid & (1 - op)).astype(np.uint8)
    e = cv2.Canny(thin * 255, 40, 120)
    ls = cv2.HoughLinesP(e, 1, np.pi / 180, threshold=15,
                         minLineLength=55, maxLineGap=30)
    out = []
    if ls is not None:
        for l in np.asarray(ls).reshape(-1, 4):
            x1, y1, x2, y2 = [int(v) for v in l]
            if x1 > x2:
                x1, y1, x2, y2 = x2, y2, x1, y1
            L = float(np.hypot(x2 - x1, y2 - y1))
            slope = (y2 - y1) / max(x2 - x1, 1)
            ym = (y1 + y2) / 2.0
            if L < LEN_MIN or abs(slope) > SLOPE_MAX:
                continue
            if ym < Y_MIN or ym > Y_MAX:
                continue
            out.append((L, slope, x1, y1, x2, y2))
    out.sort(key=lambda t: -t[0])
    if verbose:
        for t in out[:3]:
            print('        L%.0f s%.2f (%d,%d)-(%d,%d)' % t)
    return out


def axis_segment(arr, name, verbose=False):
    """返回擦除轴 (xs,ys,xe,ye)"""
    if name in OVERRIDE:
        seg = OVERRIDE[name]
        if verbose:
            print('        人工补漏段 %s' % (seg,))
        return seg[:4]
    lines = find_lines(arr, verbose)
    if not lines:
        return None
    L, s, x1, y1, x2, y2 = lines[0]
    xs = max(250, x1 - 12)
    ys = int(round(y1 + (xs - x1) * s))
    xe = min(arr.shape[1] - 1, x2 + 14)
    ye = int(round(y1 + (xe - x1) * s))
    return (xs, ys, xe, ye)


def build_mask(arr, seg, width=None, verbose=False):
    a = arr[..., 3]
    h, w = a.shape
    band = np.zeros((h, w), np.uint8)
    cv2.line(band, (seg[0], seg[1]), (seg[2], seg[3]), 255, width or BAND_W, cv2.LINE_8)
    band = band > 0

    rgb = arr[..., :3].astype(np.int16)
    vmax = rgb.max(2)
    dark = band & (a > 0) & (vmax < DARK_MAX)

    ys, xs = np.nonzero(dark)
    if len(xs) > 0:
        x_right = xs.max()
        sweep = band & (a > 0)
        sweep[:, :max(0, x_right - 9)] = False
        mask = dark | sweep
    else:
        mask = dark
    if verbose:
        print('        band=%d dark=%d mask=%d' % (int(band.sum()), int(dark.sum()), int(mask.sum())))
    return mask


def vertical_fill(arr, mask):
    """逐列垂直插值：取上下最近的未掩膜实心像素，按距离混合"""
    out = arr.copy()
    a = arr[..., 3]
    solid = (a > 0) & (~mask)
    H, W = mask.shape
    ys, xs = np.nonzero(mask)
    for y, x in zip(ys, xs):
        up = None
        for k in range(1, 30):
            yy = y - k
            if yy < 0:
                break
            if solid[yy, x]:
                up = yy
                break
        dn = None
        for k in range(1, 30):
            yy = y + k
            if yy >= H:
                break
            if solid[yy, x]:
                dn = yy
                break
        if up is None and dn is None:
            out[y, x] = 0
            continue
        if up is None:
            out[y, x, :3] = arr[dn, x, :3]
        elif dn is None:
            out[y, x, :3] = arr[up, x, :3]
        else:
            t = (y - up) / float(dn - up)
            out[y, x, :3] = (arr[up, x, :3] * (1 - t) + arr[dn, x, :3] * t).astype(np.uint8)
        out[y, x, 3] = 255
    return out


def drop_small_blobs(arr, min_area=600):
    """删掉与主体不相连的小碎块：箭杆被擦掉后，骨白色的箭头会孤零零飘着"""
    a = arr[..., 3]
    solid = (a > 0).astype(np.uint8)
    n, lab, stats, _ = cv2.connectedComponentsWithStats(solid, connectivity=8)
    if n <= 1:
        return arr
    out = arr.copy()
    for i in range(1, n):
        if stats[i][4] < min_area:
            out[lab == i] = 0
    return out


def run(src, out, dry=False):
    files = sorted(glob.glob(os.path.join(src, 'frames', '*.png')))
    os.makedirs(out, exist_ok=True)
    for f in files:
        name = os.path.basename(f)
        im = Image.open(f).convert('RGBA')
        arr = np.array(im)
        print(name)
        seg = axis_segment(arr, name, verbose=True)
        if seg is None:
            print('  -> 无箭')
            im.save(os.path.join(out, name))
            continue
        w = OVERRIDE[name][4] if (name in OVERRIDE and len(OVERRIDE[name]) > 4) else None
        m = build_mask(arr, seg, width=w, verbose=True)
        if dry:
            vis = arr.copy()
            vis[m] = [255, 40, 40, 255]
            Image.fromarray(vis, 'RGBA').save(os.path.join(out, name))
            continue
        res = vertical_fill(arr, m)
        res = drop_small_blobs(res)
        Image.fromarray(res, 'RGBA').save(os.path.join(out, name))


if __name__ == '__main__':
    ap = argparse.ArgumentParser()
    ap.add_argument('--src', required=True)
    ap.add_argument('--out', required=True)
    ap.add_argument('--dry', action='store_true')
    args = ap.parse_args()
    run(args.src, args.out, args.dry)
