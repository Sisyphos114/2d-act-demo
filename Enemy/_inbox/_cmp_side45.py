# -*- coding: utf-8 -*-
import cv2, numpy as np, os

BASE = r"E:/Unity/Project/2D ACT Demo/Enemy"
DRAFT = os.path.join(BASE, "_outbox", "奶蛙", "_draft")

def load(p):
    return cv2.imdecode(np.fromfile(p, dtype=np.uint8), cv2.IMREAD_COLOR)

def fg_bbox(im):
    b, g, r = im[:, :, 0].astype(int), im[:, :, 1].astype(int), im[:, :, 2].astype(int)
    m = ~((b > 120) & (b - g > 60) & (b - r > 60))
    m = m.astype(np.uint8)
    m = cv2.morphologyEx(m, cv2.MORPH_OPEN, np.ones((3, 3), np.uint8))
    ys, xs = np.where(m > 0)
    if len(ys) == 0:
        return None
    return xs.min(), ys.min(), xs.max(), ys.max()

H = 460
items = [
    ("A", os.path.join(BASE, "豆包Seedance参考图", "投喂用_pad40", "奶蛙_01_Idle_S_pad.png")),
    ("B", os.path.join(DRAFT, "s2_idle_side45.png")),
    ("C", os.path.join(DRAFT, "s3_idle_side45_tight.png")),
]
tiles = []
for tag, p in items:
    im = load(p)
    if im is None:
        raise SystemExit("load fail: " + p)
    bb = fg_bbox(im)
    x0, y0, x1, y1 = bb
    pad = int(max(x1 - x0, y1 - y0) * 0.06)
    x0 = max(0, x0 - pad); y0 = max(0, y0 - pad)
    x1 = min(im.shape[1], x1 + pad); y1 = min(im.shape[0], y1 + pad)
    crop = im[y0:y1, x0:x1]
    s = H / crop.shape[0]
    crop = cv2.resize(crop, (max(1, int(crop.shape[1] * s)), H), interpolation=cv2.INTER_NEAREST)
    canvas = np.zeros((H + 40, crop.shape[1] + 20, 3), np.uint8)
    canvas[:] = (40, 40, 40)
    canvas[40:40 + H, 10:10 + crop.shape[1]] = crop
    cv2.putText(canvas, tag, (10, 32), cv2.FONT_HERSHEY_SIMPLEX, 1.0, (255, 255, 255), 2)
    tiles.append(canvas)
    print(tag, "bbox", bb, "size", im.shape)

w = sum(t.shape[1] for t in tiles)
h = max(t.shape[0] for t in tiles)
out = np.zeros((h, w, 3), np.uint8)
out[:] = (40, 40, 40)
x = 0
for t in tiles:
    out[:t.shape[0], x:x + t.shape[1]] = t
    x += t.shape[1]
cv2.imencode(".png", out)[1].tofile(os.path.join(DRAFT, "_cmp_side45.png"))
print("saved", out.shape)
