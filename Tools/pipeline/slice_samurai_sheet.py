# -*- coding: utf-8 -*-
"""把用户制作的绿幕武士精灵图表切成独立帧 → 纯蓝幕基准图 → pad40 投喂版。

设计要点（对齐项目既有规范）：
  * 幕色：武士已在 chroma.py 的 LOCKED_CHROMA 锁死 BLUE，本批全部绿→蓝换底。
    只换背景，不重新构图、不缩放角色（用户偏好：复用率优先）。
  * 逐帧裁切用实测连通域 bbox，不带标签/说明文字/横线。
  * 含攻击光效的帧照样切出留档，但文件名标 _禁止投喂：视频参考图里带刀光
    会让每一帧都自带特效，和运行时特效层叠加穿帮。
  * 光效帧不参与「投喂基准图」挑选；出片统一用各动作干净首帧。

用法：E:/anaconda3/python.exe Tools/pipeline/slice_samurai_sheet.py
"""
import os, sys, json, shutil
import numpy as np
from PIL import Image, ImageDraw, ImageFont
from scipy import ndimage

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import chroma
import pad_ref

SRC = r"C:/Users/16225/.workbuddy/clipboard-images/clipboard-2026-11-09T13-44-20-506Z-21b609d8.jpg"
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
OUT = os.path.join(ROOT, "Enemy", "武士", "精灵图_用户制作")
FRAMES_DIR = os.path.join(OUT, "帧_蓝幕")
PAD_DIR = os.path.join(OUT, "投喂用_pad40")
for d in (OUT, FRAMES_DIR, PAD_DIR):
    os.makedirs(d, exist_ok=True)

BLUE = np.array(chroma.SPEC[chroma.BLUE]["rgb"], np.uint8)
GREEN_RGB = np.array(chroma.SPEC[chroma.GREEN]["rgb"], np.uint8)
DARK = (26, 26, 34)

# stem, bbox(x0,y0,x1,y1 含端点), 是否含攻击光效, 中文动作说明
FRAMES = [
    ("Idle_01",        (41, 76, 181, 263),   False, "Idle 待机"),
    ("Walk_01",        (302, 85, 410, 262),  False, "Walk 1"),
    ("Walk_02",        (434, 85, 542, 262),  False, "Walk 2"),
    ("Walk_03",        (567, 86, 673, 262),  False, "Walk 3"),
    ("Walk_04",        (698, 86, 802, 262),  False, "Walk 4"),
    ("Run_01",         (893, 89, 1040, 259), False, "Run 1"),
    ("Run_02",         (1050, 90, 1188, 261), False, "Run 2"),
    ("Run_03",         (1200, 85, 1342, 259), False, "Run 3"),
    ("Run_04",         (1351, 85, 1490, 261), False, "Run 4"),
    ("Jump_01",        (38, 437, 154, 583),  False, "Jump 1 下蹲"),
    ("Jump_02",        (166, 390, 296, 561), False, "Jump 2 起跳"),
    ("Jump_03",        (307, 348, 445, 508), False, "Jump 3 最高点"),
    ("Jump_04",        (449, 394, 575, 560), False, "Jump 4 下落"),
    ("Fall_01",        (640, 420, 764, 582), False, "Fall 1"),
    ("Fall_02",        (778, 425, 900, 582), False, "Fall 2"),
    ("Fall_03",        (915, 428, 1037, 582), False, "Fall 3"),
    ("Landing_01",     (1084, 431, 1207, 580), True,  "Landing 1 触地（带落地烟）"),
    ("Landing_02",     (1220, 447, 1353, 580), True,  "Landing 2 缓冲（带落地烟）"),
    ("Landing_03",     (1368, 433, 1485, 580), True,  "Landing 3 起身（带落地烟）"),
    ("LightA_01",      (26, 732, 139, 893),  False, "一段·横斩 起手"),
    ("LightA_02",      (150, 733, 339, 893), True,  "一段·横斩 命中（带月牙刀光）"),
    ("LightB_01",      (347, 715, 462, 893), False, "二段·上挑 起手"),
    ("LightB_02",      (485, 677, 639, 893), True,  "二段·上挑 命中（带上挑光）"),
    ("LightC_01",      (651, 733, 937, 895), True,  "三段·下劈 命中（带大幅斩击光）"),
    ("Heavy_01",       (991, 768, 1119, 911), False, "蓄力斩 蓄力1"),
    ("Heavy_02",       (1132, 739, 1252, 911), False, "蓄力斩 蓄力2"),
    ("Heavy_03",       (1271, 740, 1513, 911), True, "蓄力斩 斩出（带大幅光效）"),
]

# 投喂基准图：每个动作只取一张无光效的干净首帧。
# LightC 三段下劈整段只有带光效的帧 → 不单独出参考图，复用 Idle 基准 + prompt 描述。
# 档位按 Docs/豆包视频Prompt清单.md 第二节：S=原地可循环，M=允许画幅内位移，D=Death 专用。
# 本批没有 Death，一律不用 D 档。攻击动作幅度大 → M 档。
REFS = [
    ("01_Idle",     "Idle_01",    "Idle",      "S", 4, 12),
    ("02_Walk",     "Walk_01",    "Walk",      "S", 4, 12),
    ("03_Run",      "Run_01",     "Run",       "S", 4, 12),
    ("04_Jump",     "Jump_01",    "Jump",      "M", 4, 12),
    ("05_Fall",     "Fall_01",    "Fall",      "M", 4, 12),
    # Landing 三帧全带落地烟，无干净帧 → 复用 Idle 基准 + prompt 描述落地
    ("06_Landing",  "Idle_01",    "Landing",   "S", 4, 12),
    ("07_LightA",   "LightA_01",  "LightA",    "M", 4, 12),
    ("08_LightB",   "LightB_01",  "LightB",    "M", 4, 12),
    ("09_LightC",   "Idle_01",    "LightC",    "M", 5, 16),
    ("10_Heavy",    "Heavy_01",   "Heavy",     "M", 5, 16),
]


def key_green(tile):
    """绿幕 → 纯蓝幕。只换背景，角色像素一位不动（边缘去绿溢除外）。

    ⚠️ 2026-11-09 实测坑：放宽判据「亮且 g 压过 r/b」会把角色内部的米白刀身、
    金色高光、甲片亮部误判成背景，抠出一身蓝色破洞（pad 图目检发现）。
    修法：只用严格幕色判据 + **只保留与画面边缘连通的背景块**，
    角色内部任何封闭区域一律保留原色；绿边只从背景往外扩 2 圈补。
    """
    a = np.asarray(tile).astype(np.int16)
    r, g, b = a[..., 0], a[..., 1], a[..., 2]
    hard = chroma.bg_mask(a, chroma.GREEN, margin=45, floor=90)
    # 只保留与画面四边连通的背景连通块（角色内部封闭区绝不判背景）
    lab, n = ndimage.label(hard, structure=np.ones((3, 3), bool))
    border = set(lab[0, :].tolist()) | set(lab[-1, :].tolist()) | \
             set(lab[:, 0].tolist()) | set(lab[:, -1].tolist())
    border.discard(0)
    bg = np.isin(lab, list(border)) if border else np.zeros_like(hard)
    # 从背景向外扩 2 圈，只吃掉「近绿」的抗锯齿边缘，不碰角色亮部
    near_green = (g > 110) & (g - np.maximum(r, b) > 15)
    for _ in range(2):
        ring = ndimage.binary_dilation(bg, np.ones((3, 3), bool)) & ~bg
        add = ring & near_green
        if not add.any():
            break
        bg |= add

    out = a.astype(np.uint8).copy()
    out[bg] = BLUE
    # 前景边缘残留的绿溢：把 g 压回 max(r,b)，不留绿毛边
    fg = ~bg
    spill = fg & (g > np.maximum(r, b) + 6)
    out[..., 1][spill] = np.maximum(r, b)[spill].astype(np.uint8)
    return Image.fromarray(out, "RGB"), bg


def main():
    sheet = Image.open(SRC).convert("RGB")
    assert sheet.size == (1536, 1024), sheet.size
    shutil.copy2(SRC, os.path.join(OUT, "00_用户原表.jpg"))

    manifest = []
    for stem, (x0, y0, x1, y1), fx, note in FRAMES:
        tile = sheet.crop((x0 - 2, y0 - 2, x1 + 3, y1 + 3))
        clean, bg = key_green(tile)
        suffix = "_含光效_禁止投喂" if fx else ""
        fn = "武士_%s%s.png" % (stem, suffix)
        clean.save(os.path.join(FRAMES_DIR, fn))
        arr = np.asarray(clean)
        pure = np.all(arr == BLUE, axis=2)
        ys, xs = np.where(~pure)
        manifest.append(dict(stem=stem, file=fn, fx=fx, note=note,
                             bbox=(x0, y0, x1, y1),
                             fg_h=int(ys.max() - ys.min() + 1),
                             fg_w=int(xs.max() - xs.min() + 1),
                             pure_ratio=round(float(pure.mean()), 4)))
        print("%-14s %-34s 前景 %3dx%3d 纯蓝 %.3f" %
              (stem, "含光效/禁投喂" if fx else "干净", xs.max()-xs.min()+1,
               ys.max()-ys.min()+1, pure.mean()))

    # pad40 投喂版（复用项目官方工具，构图与既有角色完全一致）
    ref_info = []
    for name, stem, action, tier, sec, frames in REFS:
        fx = next(f for f in manifest if f["stem"] == stem)
        assert not fx["fx"], (name, stem)
        src = os.path.join(FRAMES_DIR, fx["file"])
        dst = os.path.join(PAD_DIR, "武士_%s_%s_pad.png" % (name, tier))
        info = pad_ref.pad_one(src, dst, size=1024, ratio=0.40,
                               bottom=0.12, kind=chroma.BLUE)
        ref_info.append(dict(name=name, stem=stem, action=action, tier=tier,
                             sec=sec, frames=frames, pad=dst, **info))
        print("pad40 %-12s %s" % (name, info))

    # 资源总览板：按动作分组，含光效帧用红框标注
    try:
        ft = ImageFont.truetype(r"C:/Windows/Fonts/msyh.ttc", 20)
        fs = ImageFont.truetype(r"C:/Windows/Fonts/msyh.ttc", 15)
        fl = ImageFont.truetype(r"C:/Windows/Fonts/msyh.ttc", 32)
    except Exception:
        ft = fs = fl = ImageFont.load_default()

    CW, CH, GAP, TOP = 190, 220, 12, 96
    cols = 5
    rows = (len(manifest) + cols - 1) // cols
    board = Image.new("RGB", (cols * (CW + GAP) + GAP,
                              TOP + rows * (CH + 46) + 30), (18, 18, 24))
    d = ImageDraw.Draw(board)
    d.text((GAP + 4, 14), "武士 · 用户制作绿幕精灵表 → 蓝幕逐帧资源", fill=(250, 225, 155), font=fl)
    d.text((GAP + 4, 58), "纯 #0000FF 蓝幕（此处深色底仅为展示）· 只换背景未重新构图 · 红框 = 含攻击光效，禁止投喂豆包",
           fill=(160, 170, 190), font=fs)
    for i, f in enumerate(manifest):
        row, col = divmod(i, cols)
        x = GAP + col * (CW + GAP)
        y = TOP + row * (CH + 46)
        im = Image.open(os.path.join(FRAMES_DIR, f["file"])).convert("RGB")
        arr = np.asarray(im)
        pure = np.all(arr == BLUE, axis=2)
        show = arr.copy()
        show[pure] = DARK
        im = Image.fromarray(show)
        yy, xx = np.where(~pure)
        crop = im.crop((xx.min(), yy.min(), xx.max() + 1, yy.max() + 1))
        k = min((CW - 10) / crop.width, (CH - 10) / crop.height)
        crop = crop.resize((max(1, int(crop.width * k)), max(1, int(crop.height * k))),
                           Image.Resampling.NEAREST)
        cell = Image.new("RGB", (CW, CH), DARK)
        cell.paste(crop, ((CW - crop.width) // 2, (CH - crop.height) // 2))
        board.paste(cell, (x, y))
        d.rectangle((x, y, x + CW - 1, y + CH - 1),
                    outline=(220, 80, 80) if f["fx"] else (70, 70, 84), width=2)
        d.text((x + 3, y + CH + 4), f["stem"], fill=(250, 225, 155), font=ft)
        d.text((x + 3, y + CH + 26), "禁投喂" if f["fx"] else "可投喂",
               fill=(235, 110, 110) if f["fx"] else (130, 210, 150), font=fs)
    bp = os.path.join(OUT, "_资源总览.png")
    board.save(bp)
    print("总览板", bp, board.size)

    with open(os.path.join(OUT, "_资源清单.json"), "w", encoding="utf-8") as fp:
        json.dump(dict(chroma=chroma.BLUE, source=os.path.basename(SRC),
                       frames=manifest, refs=ref_info),
                  fp, ensure_ascii=False, indent=1)


if __name__ == "__main__":
    main()
