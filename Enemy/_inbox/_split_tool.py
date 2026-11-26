# -*- coding: utf-8 -*-
"""
把绿幕版角色参考图切成单个角色。
按【连通域】切分（比列投影更准，不会把鼻子/尾巴切掉）：
  1. 绿幕 -> 前景 mask -> 8 连通标记
  2. 丢弃贴边细条（原图边框残留）
  3. 合并"上下分裂的同一角色"（蝙蝠身体+翅膀这类）
  4. 小碎片（特效/星星/飘羽）并入最近主体，不单独出图
  5. 每块单独出图：把别人的像素刷回纯绿，再按包围盒裁切
输出：原尺寸 + 4x NEAREST
"""
import os
import glob
import numpy as np
from PIL import Image
from scipy import ndimage

SRC = r"E:\Unity\Project\2D ACT Demo\Enemy\_inbox\_greenscreen"
DST = os.path.join(SRC, "split")
GREEN = np.array([0, 255, 0])
SCALE = 4
PAD = 6
MIN_AREA = 600          # x4 尺度下主体最小面积


def merge_boxes(boxes, members, i, j):
    """合并两块：key 保留面积大的一方，成员列表一起并过去（否则大块会丢身份）"""
    a, b = boxes[i], boxes[j]
    keep, drop = (i, j) if a["area"] >= b["area"] else (j, i)
    A, B = boxes[keep], boxes[drop]
    boxes[keep] = dict(x0=min(A["x0"], B["x0"]), x1=max(A["x1"], B["x1"]),
                       y0=min(A["y0"], B["y0"]), y1=max(A["y1"], B["y1"]),
                       area=A["area"] + B["area"])
    members[keep] = members[keep] + members[drop]
    boxes.pop(drop)
    members.pop(drop, None)


def overlap_ratio(a, b, axis="x"):
    if axis == "x":
        lo, hi = max(a["x0"], b["x0"]), min(a["x1"], b["x1"])
        la, lb = a["x1"] - a["x0"], b["x1"] - b["x0"]
    else:
        lo, hi = max(a["y0"], b["y0"]), min(a["y1"], b["y1"])
        la, lb = a["y1"] - a["y0"], b["y1"] - b["y0"]
    return max(0, hi - lo) / max(1, min(la, lb))


def main():
    os.makedirs(DST, exist_ok=True)
    for f in glob.glob(os.path.join(DST, "*.png")):
        os.remove(f)

    files = sorted(glob.glob(os.path.join(SRC, "*_green_clean_x4.png")))
    total = 0
    for f in files:
        base = os.path.basename(f).replace("_green_clean_x4.png", "")
        img = Image.open(f).convert("RGB")
        a = np.asarray(img)
        h, w = a.shape[:2]
        fg = ~ (np.linalg.norm(a.astype(np.float32) - GREEN, axis=2) < 40)

        lbl, n = ndimage.label(fg, structure=np.ones((3, 3), bool))
        objs = ndimage.find_objects(lbl)
        areas = ndimage.sum(fg, lbl, range(1, n + 1))

        boxes = {}
        for i in range(1, n + 1):
            o = objs[i - 1]
            bw = o[1].stop - o[1].start
            bh = o[0].stop - o[0].start
            # 贴边细条（原图边框残留）
            if bw <= 6 and (o[1].start <= 2 or o[1].stop >= w - 2):
                continue
            if bh <= 6 and (o[0].start <= 2 or o[0].stop >= h - 2):
                continue
            if areas[i - 1] < 40:
                continue
            boxes[i] = dict(x0=o[1].start, x1=o[1].stop,
                            y0=o[0].start, y1=o[0].stop, area=float(areas[i - 1]))
        members = {i: [i] for i in boxes}
        members = {i: [i] for i in boxes}

        # 合并上下/左右分裂的同一角色
        changed = True
        while changed:
            changed = False
            ids = list(boxes)
            for ii in range(len(ids)):
                for jj in range(ii + 1, len(ids)):
                    i, j = ids[ii], ids[jj]
                    if i not in boxes or j not in boxes:
                        continue
                    A, B = boxes[i], boxes[j]
                    # 垂直分裂：横向大面积重叠、纵向间隙很小（蝙蝠身体+翅膀）
                    if overlap_ratio(A, B, "x") > 0.55:
                        gap = max(A["y0"] - B["y1"], B["y0"] - A["y1"], 0)
                        if gap < 0.14 * h:
                            merge_boxes(boxes, members, i, j)
                            changed = True
                            break
                if changed:
                    break

        # 主体 / 碎片
        big = [i for i, d in boxes.items() if d["area"] >= MIN_AREA]
        if not big:
            big = [max(boxes, key=lambda i: boxes[i]["area"])]
        small = [i for i in boxes if i not in big]

        for s in small:
            A = boxes[s]
            cx, cy = (A["x0"] + A["x1"]) / 2, (A["y0"] + A["y1"]) / 2
            best, bd = None, 1e9
            for i in big:
                d = boxes[i]
                dx = max(d["x0"] - cx, 0, cx - d["x1"])
                dy = max(d["y0"] - cy, 0, cy - d["y1"])
                dist = (dx * dx + dy * dy) ** 0.5
                if dist < bd:
                    bd, best = dist, i
            d = boxes[best]
            if bd <= 0.8 * max(d["x1"] - d["x0"], d["y1"] - d["y0"]):
                d["x0"] = min(d["x0"], A["x0"]); d["x1"] = max(d["x1"], A["x1"])
                d["y0"] = min(d["y0"], A["y0"]); d["y1"] = max(d["y1"], A["y1"])
                members[best].append(s)

        order = sorted(big, key=lambda i: boxes[i]["x0"])
        p = 0
        for i in order:
            own = np.isin(lbl, members[i])
            if own.sum() < 300:          # 误检的空块/极细块
                continue
            d = boxes[i]
            bwd = max(1, int(d["x1"]) - int(d["x0"]))
            bhd = max(1, int(d["y1"]) - int(d["y0"]))
            px = max(PAD, int(0.05 * bwd)); py = max(PAD, int(0.07 * bhd))
            x0 = max(0, int(d["x0"]) - px); x1 = min(w, int(d["x1"]) + px)
            y0 = max(0, int(d["y0"]) - py); y1 = min(h, int(d["y1"]) + py)

            sub = a[y0:y1, x0:x1].copy()
            ownsub = own[y0:y1, x0:x1]
            fgsub = fg[y0:y1, x0:x1]
            keep = ndimage.binary_dilation(ownsub, iterations=2) & fgsub
            sub[~keep & fgsub] = GREEN.astype(np.uint8)

            p += 1
            out = Image.fromarray(sub)          # 源已是 4x，直接就是 4x 版
            name = f"{base}_p{p}"
            out.save(os.path.join(DST, f"{name}_x{SCALE}.png"))
            out.resize((max(1, out.width // SCALE), max(1, out.height // SCALE)),
                       Image.NEAREST).save(os.path.join(DST, f"{name}.png"))
            out.resize((out.width * 2, out.height * 2), Image.NEAREST)                 .save(os.path.join(DST, f"{name}_x{SCALE*2}.png"))
            out.resize((out.width * 2, out.height * 2), Image.NEAREST) \
                .save(os.path.join(DST, f"{name}_x{SCALE*2}.png"))
        total += p
        print(f"{base} -> {p} 块")
    print("TOTAL", total)


if __name__ == "__main__":
    main()
