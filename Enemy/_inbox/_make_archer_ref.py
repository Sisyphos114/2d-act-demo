# -*- coding: utf-8 -*-
"""把豆包文生图的 04 骷髅弓手大图，做成投喂用参考图（1024 绿底，角色高占 39.8%）。

与既有 03 骷髅兵 p1_pad 的规格严格对齐：
  高占比 0.398 / 底留白 0.119 / 水平居中 / 1024x1024 RGB 绿幕

额外处理：
  * 擦掉豆包平台烧在右下角的「豆包 AI 生成」水印（否则会被抠进前景）
  * 水平翻转：让弓落在画面右侧，与设定图 p2/p3 及 03 系列同向
  * 先缩到 62px 高再 NEAREST 放大，强制粗像素块，贴合 03 的观感
"""
import os
import numpy as np
from PIL import Image

SRC = os.path.join(os.path.dirname(os.path.abspath(__file__)), "img_04_archer_v5.png")
OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)),
                   "_greenscreen", "ref_pad", "04_骷髅弓手_远程_bow_pad.png")
SIZE = 1024
TARGET_H = 409          # 0.398 * 1024，对齐 03
BOTTOM_PAD = int(0.119 * SIZE)   # 122
SPRITE_H = 62           # 与 03 原始 split 图角色像素高度一致


def green_bg_mask(a):
    r, g, b = a[:, :, 0], a[:, :, 1], a[:, :, 2]
    return (g > 140) & (g - np.maximum(r, b) > 45)


def main():
    im = Image.open(SRC).convert("RGB")
    a = np.array(im).astype(np.int16)
    h, w, _ = a.shape

    # 1) 擦水印：右下角一块（先确认那里没有角色像素）
    a[int(h * 0.933):, int(w * 0.78):] = (37, 245, 11)

    # 2) 背景掩码 → 前景
    m = green_bg_mask(a.astype(np.int16))
    fg = ~m
    ys, xs = np.nonzero(fg)
    x0, x1, y0, y1 = xs.min(), xs.max() + 1, ys.min(), ys.max() + 1
    print("角色 bbox", (x0, y0, x1, y1), "尺寸", (x1 - x0, y1 - y0))

    # 3) 抠像：despill + alpha（边缘 1px 软过渡，避免硬锯齿）
    rgb = a.astype(np.float32)
    alpha = (~m).astype(np.float32)
    # 前景像素去绿污染
    over = np.clip(rgb[:, :, 1] - np.maximum(rgb[:, :, 0], rgb[:, :, 2]), 0, None)
    rgb[:, :, 1] -= over * 0.9
    rgba = np.dstack([np.clip(rgb, 0, 255), alpha * 255]).astype(np.uint8)
    sprite = Image.fromarray(rgba, "RGBA").crop((x0, y0, x1, y1))
    print("sprite", sprite.size)

    # 4) 水平翻转到「面朝画面右」：豆包出图习惯画成朝左，
    #    不翻的话 7 条动作全是反的（既有规范：spriteFacesLeft=false = 素材朝右）
    sprite = sprite.transpose(Image.FLIP_LEFT_RIGHT)

    # 5) 色偏归一：豆包这版皮甲偏深棕、骨头偏黄，往 03 骷髅兵的亮白骨 + 浅褐皮甲靠
    #    （纯线性 HSV 偏移，不做直方图匹配，避免把骨头的阴影层次抹平）
    rgb_im = sprite.convert("RGB")
    sp_a = np.array(sprite)[:, :, 3]
    hsv = np.array(rgb_im.convert("HSV")).astype(np.float32)
    hsv[:, :, 1] = np.clip(hsv[:, :, 1] * 0.97, 0, 255)
    hsv[:, :, 2] = np.clip(hsv[:, :, 2] * 1.04, 0, 255)
    rgb_im = Image.fromarray(hsv.astype(np.uint8), "HSV").convert("RGB")
    sprite = Image.merge("RGBA", (*rgb_im.split(), Image.fromarray(sp_a, "L")))

    # 6) 缩到 SPRITE_H 高 → NEAREST 放大到 TARGET_H，制造粗像素块
    sw = max(1, round(sprite.width * SPRITE_H / sprite.height))
    small = sprite.resize((sw, SPRITE_H), Image.BOX)   # BOX 保细线（弓弦只有 1px）
    # 二值化 alpha，去掉缩放产生的半透明毛边
    sa = np.array(small)
    sa[:, :, 3] = (sa[:, :, 3] > 60).astype(np.uint8) * 255
    small = Image.fromarray(sa, "RGBA")
    big = small.resize((round(sw * TARGET_H / SPRITE_H), TARGET_H), Image.NEAREST)

    # 6) 合成到 1024 绿底
    canvas = Image.new("RGB", (SIZE, SIZE), (0, 255, 0))
    px = (SIZE - big.width) // 2
    py = SIZE - BOTTOM_PAD - big.height
    canvas.paste(big, (px, py), big)

    # 7) 校验
    arr = np.array(canvas).astype(np.int16)
    m2 = green_bg_mask(arr)
    ys2, xs2 = np.nonzero(~m2)
    print("成品 bbox", xs2.min(), ys2.min(), xs2.max(), ys2.max(),
          "| 高占比", round((ys2.max() - ys2.min()) / SIZE, 3),
          "| 底留白", round((SIZE - 1 - ys2.max()) / SIZE, 3),
          "| 中心x", round((xs2.min() + xs2.max()) / 2 / SIZE, 3))
    # 绿色残留：前景像素里仍偏绿的
    fgpx = arr[~m2]
    resid = ((fgpx[:, 1] > 150) & (fgpx[:, 1] - np.maximum(fgpx[:, 0], fgpx[:, 2]) > 40)).mean()
    print("前景偏绿残留", round(resid * 100, 2), "%")

    canvas.save(OUT)
    print("saved", OUT)


if __name__ == "__main__":
    main()
