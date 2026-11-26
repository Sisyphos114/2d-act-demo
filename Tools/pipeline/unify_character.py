#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""离线统一同一角色各动作精灵表的「颜色 + 体型锚」，零额度、可回滚、可复跑。

用途：Seedance/Dola 分批出片时，模型会把同一只角色画成不同黄 / 不同大小。
      本脚本不重拍，直接对已抠像的 sheet_R.png 做后期校正：

  1) 颜色 = **纯线性色相 / 饱和度偏移**（Photoshop「色相/饱和度」那种整体调整，
     不是填色、不是直方图匹配）：
        out = src + delta * w(src)
     每像素只加一个连续小增量，w 是 src 自身的连续函数；相邻像素的增量也相邻，
     **不重排亮度层次、不产生补丁/色带**。亮度 V 用
        V + dV * (1-V)/(1-Vsrc_mean) * w
     单调、高光处增量自动收敛到 0，不截断高光。
     绿眼 / 深褐暗部 / 近白高光由连续权重保护，不做硬阈值切换。

  2) 体型：以每表首格（起始站姿）的 alpha bbox 高为锚，整表统一缩放到
     --target-height，绕「脚底」缩放，脚底对齐 --foot-y；
     表内蹲 / 跳 / 倒地等姿态变化按同一 scale 等比保留，不被抹平。

  3) 脚位：--shift-down N 把整表每格再向下平移 N 像素，消除 Unity 里
     「脚悬空」的观感。所有帧一起移 => Jump 的脚底基线仍逐格恒定，
     画面内不自行位移，垂直位移依旧只由 realJump 的 velocity.y 负责。
     格高 512、原脚底 382，安全上限 129px；超出会把脚裁掉，脚本会硬停。

只改像素，不改表尺寸 / 格子数 / 帧序，Unity 的 .meta 切片矩形无需改动。

用法：
  # 从「原始备份」重新处理并预览（输出对照图 + 指标，不写回）
  python Tools/pipeline/unify_character.py --root Assets/Art/Enemy/奶蛙 \
      --src-root Enemy/_inbox/_diag/backup_before_unify_20261114 \
      --ref-clip Laugh --target-height 235 --outdir Enemy/_inbox/_diag/unify_preview

  # 落盘
  python ... --apply
"""
import argparse
import json
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw

CELL = 512


def rgb2hsv(rgb):
    r, g, b = rgb[..., 0], rgb[..., 1], rgb[..., 2]
    mx, mn = rgb.max(-1), rgb.min(-1)
    df = mx - mn + 1e-6
    h = np.where(mx == r, (60 * ((g - b) / df)) % 360,
                 np.where(mx == g, 60 * ((b - r) / df) + 120,
                          60 * ((r - g) / df) + 240))
    return h, df / (mx + 1e-6), mx


def hsv2rgb(h, s, v):
    h = h % 360.0
    c = v * s
    x = c * (1.0 - np.abs((h / 60.0) % 2 - 1))
    m = v - c
    z = np.zeros_like(c)
    cond = [h < 60, h < 120, h < 180, h < 240, h < 300]
    r = np.select(cond, [c, x, z, z, x], default=c)
    g = np.select(cond, [x, c, c, x, z], default=z)
    b = np.select(cond, [z, z, x, c, c], default=x)
    return np.clip(np.stack([r + m, g + m, b + m], -1), 0.0, 1.0)


def yellow_weight(h, s, v, alpha):
    """连续权重（全是线性斜坡，无硬阈值）：黄/橙主体=1，绿眼/暗部/近白/透明=0。

    连续是关键 —— 旧版把「原值」和「重排值」按权重混合，权重一跳就是补丁；
    新版只在「增量」上乘权重，权重连续就不会出现块状分界。
    """
    lo = np.clip((h - 8.0) / 14.0, 0.0, 1.0)      # 8°→0, 22°→1
    hi = np.clip((72.0 - h) / 14.0, 0.0, 1.0)     # 58°→1, 72°→0（绿眼 H~100 完全不动）
    wh = lo * hi
    ws = np.clip((s - 0.05) / 0.20, 0.0, 1.0)     # 近白高光 / 灰描边保护
    wv = np.clip((v - 0.22) / 0.28, 0.0, 1.0)     # 深褐手脚 / 阴影保护
    wa = np.clip(alpha / 200.0, 0.0, 1.0)
    return wh * ws * wv * wa


def load_cells(path):
    im = Image.open(path).convert("RGBA")
    w, h = im.size
    assert w % CELL == 0 and h % CELL == 0, f"表尺寸不是 512 格: {path} {im.size}"
    a = np.array(im)
    cells = []
    for r in range(h // CELL):
        for c in range(w // CELL):
            cells.append(a[r * CELL:(r + 1) * CELL, c * CELL:(c + 1) * CELL].copy())
    return im.size, cells


def bbox_of(cell):
    ys, xs = np.nonzero(cell[..., 3] > 16)
    if not len(ys):
        return None
    return (int(xs.min()), int(ys.min()), int(xs.max()), int(ys.max()))


def collect_yellow(cells):
    hs, ss, vs = [], [], []
    for cell in cells:
        rgb = cell[..., :3].astype(np.float64) / 255.0
        alpha = cell[..., 3].astype(np.float64)
        h, s, v = rgb2hsv(rgb)
        m = yellow_weight(h, s, v, alpha) > 0.5
        if m.sum() < 100:
            continue
        hs.append(h[m]); ss.append(s[m]); vs.append(v[m])
    return np.concatenate(hs), np.concatenate(ss), np.concatenate(vs)


def recolor(cell, delta, v_src_mean):
    """线性色相 / 饱和度偏移；绝不重排 V 的分布，层次 100% 保留。"""
    rgb = cell[..., :3].astype(np.float64) / 255.0
    alpha = cell[..., 3].astype(np.float64)
    h, s, v = rgb2hsv(rgb)
    w = yellow_weight(h, s, v, alpha)

    h2 = h + delta["h"] * w
    s2 = np.clip(s + delta["s"] * w, 0.0, 0.98)
    v2 = np.clip(v + delta["v"] * (1.0 - v) / max(0.05, 1.0 - v_src_mean) * w,
                 0.0, 1.0)
    out = hsv2rgb(h2, s2, v2)

    new = cell.copy()
    new[..., :3] = np.round(out * 255.0).astype(np.uint8)
    return new


def rescale_cell(cell, scale, anchor_y, dy_in):
    """绕 (256, anchor_y) 等比缩放整格；脚底像素位置保持不变。

    抠像产物 alpha 是严格 0/255 硬边，透明区还留着蓝幕 RGB。
    必须用 NEAREST：BICUBIC 会把透明区的蓝色插值进半透明边缘，
    在 Unity 浅色背景上显出蓝边。缩放前再清一次透明区颜色兜底。
    """
    src = cell.copy()
    src[src[..., 3] <= 8, :3] = 0
    a = 1.0 / scale
    c = 256.0 * (1.0 - a)
    f = anchor_y * (1.0 - a) + dy_in * a
    im = Image.fromarray(src, "RGBA")
    out = im.transform((CELL, CELL), Image.AFFINE, (a, 0.0, c, 0.0, a, f),
                       resample=Image.NEAREST)
    arr = np.array(out)
    arr[arr[..., 3] <= 8, :3] = 0
    return arr


def shift_cell(cell, n):
    """整格向下平移 n 像素（脚底贴地用）；上方补严格透明的空行。

    抠像表透明区 RGB 已被清零，补零不会产生蓝边；alpha 保持 0/255 硬边。
    """
    if n <= 0:
        return cell
    out = np.zeros_like(cell)
    if n < CELL:
        out[n:, :] = cell[:CELL - n, :]
    return out


def save_sheet(cells, size, path):
    w, h = size
    out = np.zeros((h, w, 4), dtype=np.uint8)
    for i, cell in enumerate(cells):
        r, c = divmod(i, w // CELL)
        out[r * CELL:(r + 1) * CELL, c * CELL:(c + 1) * CELL] = cell
    Image.fromarray(out, "RGBA").save(path)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--root", required=True, help="输出目录（通常是 Unity 素材目录）")
    ap.add_argument("--src-root", default="", help="输入目录（默认 = --root；重做时指向原始备份）")
    ap.add_argument("--ref-clip", default="Laugh", help="颜色 / 风格基准 clip 名")
    ap.add_argument("--target-height", type=int, default=235, help="统一后的站姿首帧像素高")
    ap.add_argument("--foot-y", type=int, default=382, help="统一后的脚底 y")
    ap.add_argument("--shift-down", type=int, default=0,
                    help="统一后再把整表向下平移 N 像素（脚底贴地）；奶蛙当前口径 40（9.22 曾 48，9.23 回移 8）")
    ap.add_argument("--outdir", default="Enemy/_inbox/_diag/unify_preview")
    ap.add_argument("--apply", action="store_true", help="写回素材表（默认只出预览）")
    args = ap.parse_args()

    # 硬停：超出可平移空间会把脚裁掉，绝不静默产出废表。
    if args.shift_down < 0 or args.foot_y + args.shift_down >= CELL - 8:
        raise SystemExit(f"shift-down 越界：foot_y={args.foot_y} + shift={args.shift_down} "
                         f"必须 < {CELL - 8}（格高 {CELL} 且要给脚底留 8px）")
    if args.shift_down:
        print(f"SHIFT-DOWN={args.shift_down}px  最终脚底 y={args.foot_y + args.shift_down}")

    root = Path(args.root)
    src_root = Path(args.src_root) if args.src_root else root
    outdir = Path(args.outdir)
    outdir.mkdir(parents=True, exist_ok=True)
    clips = sorted([d.name for d in src_root.iterdir()
                    if d.is_dir() and (d / "sheet_R.png").exists()])
    assert args.ref_clip in clips, f"基准 clip 不存在: {args.ref_clip} / {clips}"

    _, ref_cells = load_cells(src_root / args.ref_clip / "sheet_R.png")
    rh, rs, rv = collect_yellow(ref_cells)
    ref_mean = (float(rh.mean()), float(rs.mean()), float(rv.mean()))
    print(f"REF={args.ref_clip} 黄色像素={len(rh)} "
          f"H/S/V均值=({ref_mean[0]:.1f}, {ref_mean[1]:.3f}, {ref_mean[2]:.3f})")
    print("MODE=linear_hsv（纯色相/饱和度线性偏移，不重排亮度层次）")

    report, previews = {}, []
    for clip in clips:
        size, cells = load_cells(src_root / clip / "sheet_R.png")
        first = bbox_of(cells[0])
        anchor_h = first[3] - first[1] + 1
        anchor_y = first[3]
        scale = args.target_height / float(anchor_h)
        dy_in = anchor_y - args.foot_y

        stat = {"frames": len(cells), "anchor_h": anchor_h, "anchor_y": anchor_y,
                "scale": round(scale, 4), "dy": dy_in,
                "shift_down": args.shift_down, "foot_target": args.foot_y}
        delta = None
        v_src_mean = ref_mean[2]
        if clip != args.ref_clip:
            sh, ss, sv = collect_yellow(cells)
            src_mean = (float(sh.mean()), float(ss.mean()), float(sv.mean()))
            delta = {"h": ref_mean[0] - src_mean[0],
                     "s": ref_mean[1] - src_mean[1],
                     "v": ref_mean[2] - src_mean[2]}
            v_src_mean = src_mean[2]
            stat["hsv_before"] = [round(x, 3) for x in src_mean]
            stat["delta_hsv"] = [round(delta["h"], 2), round(delta["s"], 3), round(delta["v"], 3)]

        new_cells = []
        for cell in cells:
            if delta is not None:
                cell = recolor(cell, delta, v_src_mean)
            cell = rescale_cell(cell, scale, anchor_y, dy_in)
            cell = shift_cell(cell, args.shift_down)
            new_cells.append(cell)
        if delta is not None:
            nh, ns, nv = collect_yellow(new_cells)
            stat["hsv_after"] = [round(float(nh.mean()), 3), round(float(ns.mean()), 3), round(float(nv.mean()), 3)]
        report[clip] = stat

        dst = root / clip / "sheet_R.png" if args.apply else outdir / f"{clip}_sheet_R.png"
        dst.parent.mkdir(parents=True, exist_ok=True)
        save_sheet(new_cells, size, dst)

        b2 = bbox_of(new_cells[0])
        stat["first_h_after"] = b2[3] - b2[1] + 1
        stat["foot_after"] = b2[3]
        print(f"{clip:8s} frames={len(cells):2d} anchor={anchor_h:3d}->{stat['first_h_after']:3d} "
              f"scale={scale:.4f} foot={anchor_y}->{stat['foot_after']} "
              f"HSV {stat.get('hsv_before','(基准)')} -> {stat.get('hsv_after','(基准)')} "
              f"delta={stat.get('delta_hsv','-')}")

        def bg(cell):
            layer = Image.new("RGBA", (CELL, CELL), (238, 238, 238, 255))
            layer.alpha_composite(Image.fromarray(cell, "RGBA"))
            return layer.convert("RGB")
        previews.append((clip, bg(cells[0]), bg(new_cells[0])))

    pw = CELL * 2 + 20
    ph = 34 + CELL
    canvas = Image.new("RGB", (pw, ph * len(previews)), (255, 255, 255))
    d = ImageDraw.Draw(canvas)
    for i, (clip, before, after) in enumerate(previews):
        y = i * ph
        d.text((6, y + 8), f"{clip}   BEFORE", fill=(0, 0, 0))
        d.text((CELL + 26, y + 8), "AFTER (linear HSV)", fill=(0, 0, 0))
        canvas.paste(before, (0, y + 34))
        canvas.paste(after, (CELL + 20, y + 34))
    canvas = canvas.resize((pw // 2, canvas.height // 2), Image.LANCZOS)
    canvas.save(outdir / "unify_before_after.png")

    (outdir / "unify_report.json").write_text(
        json.dumps({"mode": "linear_hsv", "ref_clip": args.ref_clip,
                    "ref_hsv_mean": [round(x, 3) for x in ref_mean],
                    "src_root": str(src_root), "target_height": args.target_height,
                    "foot_y": args.foot_y, "shift_down": args.shift_down,
                    "final_foot_y": args.foot_y + args.shift_down,
                    "applied": args.apply, "clips": report},
                   ensure_ascii=False, indent=2), encoding="utf-8")
    print(f"{'APPLIED' if args.apply else 'DRY-RUN'} 对照图 -> {outdir / 'unify_before_after.png'}")


if __name__ == "__main__":
    main()
