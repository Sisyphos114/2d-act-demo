# -*- coding: utf-8 -*-
"""零额度修复：史莱姆 AttackHop 的 f06 撞击帧被视频右边界裁掉。

2026-11-14 实测：豆包把史莱姆推到了画面右边界，原片第 46~63 帧整段 x1=719（贴边裁切）。
12 帧均匀取样里只有 **f06** 中招：右边缘平直度 0.93（其余 0.04~0.28），
放大目检是笔直的垂直切边、头顶叶片被切断。原片里没有「完整 + 压扁贴地」的替代帧
（raw45 仍在空中、raw65 已回弹成竖长形），按省额度铁律不重拍。

修法：取同一条片里**完整的 f01 压扁蓄力帧**（脚底 326、alpha 二值），
纯像素平移到 f06 的撞击中心（cx 218→321，Δx=103，Δy=0）。
不调色、不缩放、不重排亮度、不动 alpha —— 只有整数位移，避免「一块一块很脏」。
然后由 12 张 frames 重建 sheet_R，sheet_L 仍按既有口径逐格水平镜像。

用法（先 dry-run 看预览，再 --apply）：
    python Tools/pipeline/repair_hop_impact.py --out-dir "Enemy/_outbox/史莱姆/AttackHop"
    python Tools/pipeline/repair_hop_impact.py --out-dir "Enemy/_outbox/史莱姆/AttackHop" --apply \
        --assets-dir "Assets/Art/Enemy/史莱姆/AttackHop"
"""
import argparse
import json
import os
import shutil

import numpy as np
from PIL import Image, ImageDraw

CELL = 512
COLS = 4
ROWS = 3
SRC_FRAME = 1       # 完整的压扁蓄力帧
DST_FRAME = 6       # 被裁掉的撞击帧


def bbox(a):
    ys, xs = np.where(a[:, :, 3] > 0)
    return (int(xs.min()), int(xs.max()), int(ys.min()), int(ys.max()))


def flatness(a, side="right"):
    x0, x1, y0, y1 = bbox(a)
    h = y1 - y0 + 1
    if side == "right":
        col = a[y0:y1 + 1, max(0, x1 - 1):x1 + 1, 3]
    else:
        col = a[y0:y1 + 1, x0:x0 + 2, 3]
    return int((col > 0).sum()) / float(2 * h)


def translate(a, dx, dy):
    """整数平移，越界部分直接丢弃（本例 Δx=103，最右 403 < 512，不会丢）"""
    out = np.zeros_like(a)
    h, w = a.shape[:2]
    sx0, sx1 = max(0, -dx), min(w, w - dx)
    sy0, sy1 = max(0, -dy), min(h, h - dy)
    out[sy0 + dy:sy1 + dy, sx0 + dx:sx1 + dx] = a[sy0:sy1, sx0:sx1]
    return out


def build_sheets(frames_dir):
    cells = []
    for i in range(COLS * ROWS):
        p = os.path.join(frames_dir, "%03d.png" % i)
        cells.append(np.array(Image.open(p).convert("RGBA")))
    r = np.zeros((ROWS * CELL, COLS * CELL, 4), dtype=np.uint8)
    l = np.zeros_like(r)
    for i, c in enumerate(cells):
        row, col = divmod(i, COLS)
        y, x = row * CELL, col * CELL
        r[y:y + CELL, x:x + CELL] = c
        l[y:y + CELL, x:x + CELL] = c[:, ::-1]
    return r, l


def build_contact(rgb_sheet, path):
    im = Image.fromarray(rgb_sheet)
    # 每格缩到 256 便于目检，底色深灰（透明区）
    bg = Image.new("RGBA", (COLS * 256, ROWS * 256), (32, 32, 40, 255))
    for i in range(COLS * ROWS):
        row, col = divmod(i, COLS)
        cell = im.crop((col * CELL, row * CELL, (col + 1) * CELL, (row + 1) * CELL))
        cell = cell.resize((256, 256), Image.LANCZOS)
        bg.paste(cell, (col * 256, row * 256), cell)
    d = ImageDraw.Draw(bg)
    for i in range(COLS * ROWS):
        row, col = divmod(i, COLS)
        d.text((col * 256 + 6, row * 256 + 6), "f%02d" % i, fill=(190, 190, 200, 255))
    bg.convert("RGB").save(path)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--out-dir", required=True)
    ap.add_argument("--assets-dir", default="")
    ap.add_argument("--apply", action="store_true")
    a = ap.parse_args()

    root = a.out_dir
    fdir = os.path.join(root, "frames")
    src = np.array(Image.open(os.path.join(fdir, "%03d.png" % SRC_FRAME)).convert("RGBA"))
    dst = np.array(Image.open(os.path.join(fdir, "%03d.png" % DST_FRAME)).convert("RGBA"))

    sx0, sx1, sy0, sy1 = bbox(src)
    dx0, dx1, dy0, dy1 = bbox(dst)
    dx = (dx0 + dx1) // 2 - (sx0 + sx1) // 2
    dy = dy1 - sy1
    print("源 f%02d bbox x[%d,%d] y[%d,%d] right-flat=%.2f"
          % (SRC_FRAME, sx0, sx1, sy0, sy1, flatness(src)))
    print("原 f%02d bbox x[%d,%d] y[%d,%d] right-flat=%.2f  <-- 裁切帧"
          % (DST_FRAME, dx0, dx1, dy0, dy1, flatness(dst)))
    print("平移 Δx=%d Δy=%d" % (dx, dy))

    fixed = translate(src, dx, dy)
    fx0, fx1, fy0, fy1 = bbox(fixed)
    al = fixed[:, :, 3]
    semi = int(((al > 0) & (al < 255)).sum())
    print("修复后 bbox x[%d,%d] y[%d,%d] right-flat=%.2f alpha=%s semi=%d"
          % (fx0, fx1, fy0, fy1, flatness(fixed),
             np.unique(al).tolist(), semi))
    assert semi == 0 and flatness(fixed) < 0.35, "修复帧仍不干净，中止"

    r, l = build_sheets(fdir)
    r[DST_FRAME // COLS * CELL:(DST_FRAME // COLS + 1) * CELL,
      DST_FRAME % COLS * CELL:(DST_FRAME % COLS + 1) * CELL] = fixed
    l[DST_FRAME // COLS * CELL:(DST_FRAME // COLS + 1) * CELL,
      DST_FRAME % COLS * CELL:(DST_FRAME % COLS + 1) * CELL] = fixed[:, ::-1]

    ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
    diag = os.path.join(ROOT, "Enemy", "_inbox", "_diag")
    os.makedirs(diag, exist_ok=True)
    preview = os.path.join(diag, "hop_impact_fix_preview.png")
    build_contact(r, preview)
    print("预览图：" + preview)

    if not a.apply:
        print("[dry-run] 未落盘。确认预览后加 --apply")
        return

    backup = os.path.join(diag, "backup_before_hop_impact_fix_20261114")
    os.makedirs(backup, exist_ok=True)
    for name in ("sheet_R.png", "sheet_L.png", "contact.png", "build.json"):
        s = os.path.join(root, name)
        if os.path.exists(s):
            shutil.copy2(s, os.path.join(backup, name))
    os.makedirs(os.path.join(backup, "frames"), exist_ok=True)
    shutil.copy2(os.path.join(fdir, "%03d.png" % DST_FRAME),
                 os.path.join(backup, "frames", "%03d.png" % DST_FRAME))

    Image.fromarray(fixed).save(os.path.join(fdir, "%03d.png" % DST_FRAME))
    Image.fromarray(r).save(os.path.join(root, "sheet_R.png"))
    Image.fromarray(l).save(os.path.join(root, "sheet_L.png"))
    build_contact(r, os.path.join(root, "contact.png"))

    meta_path = os.path.join(root, "build.json")
    meta = json.load(open(meta_path, encoding="utf-8"))
    meta["repaired_frames"] = [{
        "index": DST_FRAME, "from": SRC_FRAME, "shift_x": dx, "shift_y": dy,
        "reason": "原片 46~63 帧贴视频右边界被裁；用完整压扁帧纯像素平移重建撞击帧，零额度"
    }]
    json.dump(meta, open(meta_path, "w", encoding="utf-8"), ensure_ascii=False, indent=1)

    if a.assets_dir:
        for name in ("sheet_R.png", "sheet_L.png", "contact.png", "build.json"):
            shutil.copy2(os.path.join(root, name), os.path.join(a.assets_dir, name))
        shutil.copy2(os.path.join(fdir, "%03d.png" % DST_FRAME),
                     os.path.join(a.assets_dir, "frames", "%03d.png" % DST_FRAME))
        print("已同步到 Unity：" + a.assets_dir)

    print("[apply] 完成；备份：" + backup)


if __name__ == "__main__":
    main()
