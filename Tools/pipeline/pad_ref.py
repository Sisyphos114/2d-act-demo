# -*- coding: utf-8 -*-
"""
给参考图统一加留白（缩小角色在画面中的占比）

为什么需要：
豆包按参考图的构图生成视频。参考图里角色占满画幅 → 模型做动作时稍微一抬腿就出画，
生成结果会被裁掉脚、手、武器尖。留出 35%~40% 的幕布边，动作幅度再大也不会出画。

幕布颜色（2026-10-19 起支持绿/蓝两套，真源 chroma.py）：
  绿皮角色（哥布林、兽人、蜥蜴人）用绿幕会被抠掉皮肤高光 → 一律蓝幕。
  已有参考图不必重画，用 --rechroma 直接换底，复用率最高（用户：兽人 idle 只换背景即可）。

用法：
  单张： python pad_ref.py --src a_x8.png --out b.png --ratio 0.62
  批量： python pad_ref.py --batch <dir> --outdir <dir> --pattern "*_x8.png" --ratio 0.62
  蓝底： python pad_ref.py --src a.png --out b.png --chroma blue
  换底： python pad_ref.py --rechroma --batch <绿幕ref_pad> --outdir <蓝幕ref_pad> \
                            --from-chroma green --chroma blue
"""
import os
import glob
import argparse

import numpy as np
from PIL import Image
from scipy import ndimage

import chroma


def fg_bbox(rgb, kind=chroma.GREEN):
    fg = ~chroma.bg_mask(np.asarray(rgb).astype(np.int16), kind)
    ys, xs = np.nonzero(fg)
    if len(ys) == 0:
        return None
    # 忽略贴边 1px 的杂讯
    return int(xs.min()), int(ys.min()), int(xs.max()) + 1, int(ys.max()) + 1


def pad_one(src, out, size=1024, ratio=0.40, bottom=0.12, kind=chroma.GREEN, flatten=False):
    """
    ratio   : 角色高度占画面高度的比例
    bottom  : 脚底距画面底部的比例（留一点地面余量）
    kind    : 幕布颜色 green/blue
    flatten : 把「被判成背景的像素」刷成纯幕色。豆包出的图背景是 (10,18,225) 这种
              非标准蓝，只有 AI 图需要开；老素材（本就是纯 #00FF00 / #0000FF）不用开。
              不开会怎样：pad 时 crop 内背景原样贴到纯色画布上 → 角色周围留一个
              颜色略深的方块，模型会把它当"角色所在的容器"一起学。
    """
    kind = chroma.resolve(kind)
    im = Image.open(src).convert("RGB")
    if flatten:
        arr = np.asarray(im).astype(np.uint8).copy()
        arr[chroma.bg_mask(arr, kind)] = chroma.SPEC[kind]["rgb"]
        im = Image.fromarray(arr, "RGB")
    box = fg_bbox(im, kind)
    if box is None:
        raise SystemExit(f"没找到前景: {src}")
    x0, y0, x1, y1 = box
    crop = im.crop((x0, y0, x1, y1))

    target_h = int(size * ratio)
    k = target_h / crop.height
    w2 = max(1, int(round(crop.width * k)))
    h2 = target_h
    # 宽度也要能塞进画面（宽角色，比如飞龙）
    max_w = int(size * 0.94)
    if w2 > max_w:
        k2 = max_w / w2
        w2, h2 = max_w, max(1, int(round(h2 * k2)))

    crop = crop.resize((w2, h2), Image.NEAREST)

    canvas = Image.new("RGB", (size, size), chroma.SPEC[kind]["rgb"])
    px = (size - w2) // 2
    py = size - int(size * bottom) - h2
    canvas.paste(crop, (px, max(0, py)))
    canvas.save(out)
    return dict(file=os.path.basename(out), size=size,
                char_w=w2, char_h=h2,
                h_ratio=round(h2 / size, 3),
                foot_y=size - int(size * bottom),
                chroma=kind,
                from_src=(crop.width, crop.height))


def rechroma_one(src, out, src_kind=chroma.GREEN, dst_kind=chroma.BLUE):
    """
    已有参考图换幕布：抠掉原幕色 → 贴到新幕色，**构图/尺寸/脚底位置一格不动**。

    为什么值得做：参考图是模型构图的锚，重新 pad 会引入缩放抖动；
    换底只是把背景色换了，角色像素一个没动，复用率 100%，且零额度。
    """
    src_kind, dst_kind = chroma.resolve(src_kind), chroma.resolve(dst_kind)
    im = Image.open(src).convert("RGB")
    rgb = np.asarray(im).astype(np.float32)
    fg = ~chroma.bg_mask(rgb, src_kind)
    fg = ndimage.binary_opening(fg, np.ones((2, 2), bool))
    fg = ndimage.binary_closing(fg, np.ones((3, 3), bool))

    # 内部小洞先补色：原绿幕图身上本来就有被抠穿的洞（绿皮 0.7%~1.2%），
    # 若直接换底，洞里会灌进**新幕色**——洞不但没修好，还比原来更显眼。
    hole = None
    bg_lbl, nb = ndimage.label(~fg, structure=np.ones((3, 3), bool))
    if nb:
        border = set(bg_lbl[0, :].tolist()) | set(bg_lbl[-1, :].tolist()) \
            | set(bg_lbl[:, 0].tolist()) | set(bg_lbl[:, -1].tolist())
        border.discard(0)
        areas = ndimage.sum(~fg, bg_lbl, range(1, nb + 1))
        cap = min(0.008 * max(int(fg.sum()), 1), 0.006 * fg.size)
        hole = np.zeros_like(fg)
        for i in range(1, nb + 1):
            if i in border or areas[i - 1] > cap or areas[i - 1] < 8:
                continue
            hole |= (bg_lbl == i)
        if hole.any():
            idx = ndimage.distance_transform_edt(hole, return_distances=False,
                                                 return_indices=True)
            rgb[hole] = rgb[idx[0][hole], idx[1][hole]]
            fg = fg | hole

    # 边缘 2px 反混合：按"离原幕色的距离"回推原始色，避免带一圈原幕色毛边
    edge = ndimage.binary_dilation(fg, np.ones((3, 3), bool)) \
        & ~ndimage.binary_erosion(fg, np.ones((3, 3), bool))
    alpha = fg.astype(np.float32)
    if edge.any():
        G = chroma.bg_vec(src_kind)
        d = np.linalg.norm(rgb[edge] - G, axis=1, keepdims=True) / 441.67
        a = np.clip(d * 2.2, 0.15, 1.0)
        rgb[edge] = np.clip((rgb[edge] - G * (1 - a)) / np.maximum(a, 1e-3), 0, 255)
        alpha[edge] = a[:, 0]

    dst = np.tile(np.array(chroma.SPEC[dst_kind]["rgb"], np.float32),
                  (rgb.shape[0], rgb.shape[1], 1))
    a3 = alpha[..., None]
    out_rgb = np.clip(rgb * a3 + dst * (1 - a3), 0, 255).astype(np.uint8)
    Image.fromarray(out_rgb, "RGB").save(out)
    return dict(file=os.path.basename(out), size=im.size,
                chroma=f"{src_kind}→{dst_kind}", fg=int(fg.sum()),
                holes_filled=int(hole.sum()) if hole is not None else 0)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--src")
    ap.add_argument("--out")
    ap.add_argument("--batch")
    ap.add_argument("--outdir")
    ap.add_argument("--pattern", default="*_x8.png")
    ap.add_argument("--size", type=int, default=1024)
    ap.add_argument("--ratio", type=float, default=0.40, help="角色占画面高度比例；0.40 约等于 2.5:1，给跳跃/挥砍留身位")
    ap.add_argument("--bottom", type=float, default=0.12)
    ap.add_argument("--chroma", default=chroma.DEFAULT, help="目标幕布 green/blue")
    ap.add_argument("--from-chroma", default=chroma.GREEN, help="原幕布（--rechroma 时用）")
    ap.add_argument("--flatten", action="store_true",
                    help="把背景刷成纯幕色（AI 生成的非标准底色图必须开）")
    ap.add_argument("--rechroma", action="store_true",
                    help="换底模式：已有参考图换幕布，构图尺寸不变（零额度复用）")
    args = ap.parse_args()

    if args.batch:
        os.makedirs(args.outdir, exist_ok=True)
        files = sorted(glob.glob(os.path.join(args.batch, args.pattern)))
        for f in files:
            name = os.path.splitext(os.path.basename(f))[0].replace("_x8", "")
            # 换底模式输入已经是 *_pad.png，别再叠一层 _pad（会变成 _pad_pad）
            out = os.path.join(args.outdir,
                               f"{name}.png" if args.rechroma else f"{name}_pad.png")
            try:
                if args.rechroma:
                    info = rechroma_one(f, out, args.from_chroma, args.chroma)
                    print(f"{info['file']}  换底 {info['chroma']}  前景像素={info['fg']}")
                else:
                    info = pad_one(f, out, args.size, args.ratio, args.bottom, args.chroma, args.flatten)
                    print(f"{info['file']}  {info['char_w']}x{info['char_h']}  h={info['h_ratio']}")
            except SystemExit as e:
                print(f"skip {f}: {e}")
    else:
        if args.rechroma:
            info = rechroma_one(args.src, args.out, args.from_chroma, args.chroma)
        else:
            info = pad_one(args.src, args.out, args.size, args.ratio, args.bottom, args.chroma, args.flatten)
        print(info)


if __name__ == "__main__":
    main()
