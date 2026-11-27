"""测量新角色攻击 clip 的「接触帧」候选：逐帧比 alpha 轮廓在朝向侧的前缘延伸。

用法：python Tools/pipeline/attack_contact_probe.py
输出每帧相对 Idle 中位前缘的像素偏移（正值 = 向前伸得比待机远）。
素材口径：角色面朝画面右（spriteFacesLeft=false），前缘 = bbox 最右列。
"""
import os, glob, sys
sys.path.insert(0, "Screenshots")
from pnglib import load_png

BASE = "Assets/Art/Enemy"
CHARS = {
    "浣熊浪人": ["Idle", "Attack1", "Attack2", "Attack3", "IaiSlash", "Combo2", "Combo3"],
    "骷髅兵": ["Idle", "Attack"],
    "骷髅法师": ["Idle", "Attack"],
    "狼人": ["Idle", "Attack"],
    "兽人弩手": ["Idle", "Attack"],
    "石像魔": ["Idle", "Attack"],
}

TBL = bytes(1 if i > 128 else 0 for i in range(256))


def mask_of(path):
    w, h, ch, px = load_png(path)
    alpha = px[3::ch] if ch == 4 else bytes([255]) * (w * h)
    return w, h, alpha.translate(TBL)


def bbox(mask, w, h):
    minx, maxx, miny, maxy = 10 ** 9, -1, 10 ** 9, -1
    for y in range(h):
        row = mask[y * w:(y + 1) * w]
        l = row.find(b"\x01")
        if l < 0:
            continue
        r = row.rfind(b"\x01")
        if l < minx: minx = l
        if r > maxx: maxx = r
        if y < miny: miny = y
        if y > maxy: maxy = y
    return minx, maxx, miny, maxy


for ch, clips in CHARS.items():
    print("=" * 72)
    print(ch)
    idle_files = sorted(glob.glob(os.path.join(BASE, ch, "Idle", "frames", "*.png")))
    if not idle_files:
        print("  !! Idle/frames 为空")
        continue
    maxxs, heights = [], []
    for f in idle_files:
        w, h, m = mask_of(f)
        bb = bbox(m, w, h)
        if bb[1] >= 0:
            maxxs.append(bb[1]); heights.append(bb[3] - bb[2] + 1)
    base = sorted(maxxs)[len(maxxs) // 2]
    print("  Idle n=%d  前缘中位=%d  身高中位=%dpx" % (len(idle_files), base, sorted(heights)[len(heights) // 2]))

    for clip in clips:
        if clip == "Idle":
            continue
        fs = sorted(glob.glob(os.path.join(BASE, ch, clip, "frames", "*.png")))
        if not fs:
            print("  %s: 无帧" % clip)
            continue
        cells = []
        for i, f in enumerate(fs):
            w, h, m = mask_of(f)
            bb = bbox(m, w, h)
            cells.append("--" if bb[1] < 0 else "%+d" % (bb[1] - base))
        print("  %-9s n=%2d  " % (clip, len(fs)) + " ".join("%02d:%s" % (i, c) for i, c in enumerate(cells)))
