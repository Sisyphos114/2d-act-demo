# -*- coding: utf-8 -*-
"""合成「被催眠同化的主人公」：主人公的头 + 臭企鹅的身子。

为什么不用 AI 重出图：企鹅本身就是「人形角色套着企鹅服」，和主角同一套画风、
同一 PPU(128)、同一格尺寸(512)，纯像素搬运就能对齐，零额度、可迭代。

图层顺序（这是能做到干净的关键）：
  1. 企鹅原图，先用椭圆把它的头挖掉
  2. 主角的头（带一点脖子）缩放后贴到脖子位置
  3. 把企鹅原图「围巾及其以下」的部分再盖回来
     → 主角头溢出到脖子的黄衣服、脖子断面，全被围巾挡掉

输出到 Assets/Art/Hero/possessed/，Unity 侧用 SpriteRenderer 两段式挂载。
"""
import os
import numpy as np
from PIL import Image, ImageDraw, ImageFilter

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
CELL = 512

# ---- 主角 idle 首帧（面朝右）----
HERO_SHEET = os.path.join(ROOT, "Assets/Art/Hero/idle/IdleRight.png")
HERO_ROW = 8          # 表格 5 列 × 9 行，首帧在左下 → PIL 行号 = 行数-1
# ---- 企鹅 idle 首帧 ----
PENG_SHEET = os.path.join(ROOT, "Assets/Art/Enemy/臭企鹅/Idle1Right.png")
PENG_ROW = 9          # 5 列 × 10 行

# 主角头裁片（相对于 512 格）——含脖子，溢出的部分会被围巾盖住
HERO_HEAD_BOX = (174, 130, 310, 240)     # x0,y0,x1,y1  高 110

# 企鹅要挖掉的头部矩形（相对 512 格）。用矩形而不是椭圆：椭圆切不干净，
# 头发两侧会留半透明残影（第一版实测）。
# 标尺实测：企鹅头顶 y≈135、头发左缘 x≈172 右缘 x≈330、下巴 y≈235，
# **下巴和围巾顶都在 235** —— 所以挖到 236 刚好接上围巾，不会漏下半脸。
PENG_HEAD_BOX = (168, 124, 336, 236)

# 企鹅围巾顶线：这条线以下用原图【按 alpha】合成回来（不能用 paste，
# 否则会把主角的脖子一起打成透明）
PENG_SCARF_Y = 236

# 主角头缩放（企鹅是大头娃娃，主角头宽约 120 / 企鹅头宽约 165。
# 不撑到同宽，保留「小头大身」的喜感）
HERO_HEAD_SCALE = 1.16
# 主角头落位：下巴落在这条线（略进围巾，脖子自然藏住）
HERO_CHIN_Y = 241


def cell(path, row, col=0):
    im = Image.open(path).convert("RGBA")
    w, h = im.size
    return im.crop((col * CELL, h - (row + 1) * CELL, (col + 1) * CELL, h - row * CELL))


def feather(mask, r=1.6):
    """把二值遮罩羽化成 alpha（少量模糊，避免锯齿）"""
    im = Image.fromarray((mask * 255).astype(np.uint8), "L")
    im = im.filter(ImageFilter.GaussianBlur(r))
    return np.array(im).astype(np.float32) / 255.0


def build(head_scale=HERO_HEAD_SCALE, chin_y=HERO_CHIN_Y,
          head_box=HERO_HEAD_BOX, scarf_y=PENG_SCARF_Y, head_box_peng=PENG_HEAD_BOX):
    hero = cell(HERO_SHEET, HERO_ROW).copy()
    peng = cell(PENG_SHEET, PENG_ROW).copy()

    # 主角头：裁片 + 缩放。
    # ⚠️ 不要用「颜色剔除黄衣」这条路（试过，不可行）：主角是**高领**结构，
    # 领子中间本身是黑色镂空，把亮黄剔掉后会留下一个黑洞，而且领口轮廓的
    # 碎黑边会浮在围巾上方。正确做法是裁片 + 脖子处收窄成梯形 + 下巴深埋。
    head = hero.crop(head_box)
    nw = int(round(head.width * head_scale))
    nh = int(round(head.height * head_scale))
    head = head.resize((nw, nh), Image.LANCZOS)

    # 脖子以下收成梯形：主角的左右**肩膀**（黄马甲）在 y≈225 就开始，
    # 光靠裁高度削不掉（裁到下巴线，两侧肩黄仍然横在那里）。
    # 只在裁片底部 22% 保留中间的脖颈区域，两侧直接透明。
    ha = np.array(head).astype(np.uint8)
    neck_y = int(nh * 0.78)
    cx = nw // 2
    half = int(nw * 0.20)
    ha[neck_y:, :max(0, cx - half), 3] = 0
    ha[neck_y:, cx + half:, 3] = 0
    head = Image.fromarray(ha, "RGBA")

    # ---------- 2. 企鹅抹掉头（矩形，硬边；下沿与围巾顶对齐）----------
    arr = np.array(peng).astype(np.uint8)
    x0, y0, x1, y1 = head_box_peng
    arr[y0:y1, x0:x1, 3] = 0
    body = Image.fromarray(arr, "RGBA")

    # ---------- 3. 贴主角头 ----------
    # 横向：对齐「脸」而不是整个裁片 —— 主角裁片左边多一条马尾，按裁片居中会偏右。
    pcx = (head_box_peng[0] + head_box_peng[2]) // 2 + 4
    px = pcx - nw // 2
    py = chin_y - nh
    body.alpha_composite(head, (px, py))

    # ---------- 3.5 围巾加高 ----------
    # 主角是**立领 + 黄马甲**，领子就在下巴正下方（y≈230~245），而企鹅围巾顶
    # 在 235 → 会露一截黄领。裁高度、剔颜色、收梯形都试过，削不干净（领子就在
    # 正中，和脖子重叠）。最省事且视觉上最自然的办法：把企鹅围巾的纹理向上
    # 复制一条，等于「围巾往上包了一点」。
    patch = peng.crop((204, 244, 352, 254))       # 一条干净的围巾纹理
    for py_off in (225, 234, 243):
        body.alpha_composite(patch, (204, py_off))

    # ---------- 4. 围巾及以下按 alpha 合成回来 ----------
    # 只覆盖企鹅真实存在的不透明像素，透明处保留主角头 → 脖子自然藏进围巾。
    keep = peng.crop((0, scarf_y, CELL, CELL))
    body.alpha_composite(keep, (0, scarf_y))

    return body, px, py, nw, nh


def main():
    out_dir = os.path.join(ROOT, "Assets/Art/Hero/possessed")
    os.makedirs(out_dir, exist_ok=True)

    img, px, py, nw, nh = build()
    img.save(os.path.join(out_dir, "PossessedRight.png"))

    # 左向：水平翻转
    img.transpose(Image.FLIP_LEFT_RIGHT).save(os.path.join(out_dir, "PossessedLeft.png"))

    # ---------- 目检图 ----------
    hero = cell(HERO_SHEET, HERO_ROW)
    peng = cell(PENG_SHEET, PENG_ROW)
    Z = 2
    tiles = [("HERO", hero), ("PENGUIN", peng), ("MERGED", img)]
    tiles = [(l, t.crop((110, 100, 410, 420)).resize(((410 - 110) * Z, (420 - 100) * Z), Image.LANCZOS))
             for l, t in tiles]
    gap = 12
    out = Image.new("RGB", (sum(t.width for _, t in tiles) + gap * 3, tiles[0][1].height + 26), (38, 40, 44))
    d = ImageDraw.Draw(out)
    x = gap
    for lab, t in tiles:
        out.paste(t, (x, 22), t)
        d.text((x + 2, 6), lab, fill=(255, 225, 110, 255))
        x += t.width + gap
    out.save(os.path.join(ROOT, "Enemy/_outbox/_possessed_merge.png"))
    print("OK  head=({},{}) {}x{}  -> {}x{}".format(px, py, nw, nh, CELL, CELL))
    print("saved:", out_dir)


if __name__ == "__main__":
    main()
