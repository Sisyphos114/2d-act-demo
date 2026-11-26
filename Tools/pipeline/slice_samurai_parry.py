# -*- coding: utf-8 -*-
"""用户自制「反技·格挡后反击」绿幕图 → 逐帧蓝幕资源 → pad40 投喂版。

六阶段（用户 2026-11-09 定稿）：
  1 待机准备 / 2 举刀格挡 / 3 成功格挡(火花) / 4 借力转身 / 5 腹部反斩 / 6 收招
上排 4 帧是概览，下排 6 帧是动作细节分解；两排都切出留档。

对齐项目既有规范：
  * 武士 LOCKED_CHROMA=BLUE，只换背景不重新构图、不缩放角色。
  * 复用 slice_samurai_sheet.key_green（已修 JPEG 绿幕破洞问题）。
  * 含火花/刀光/尘土的帧照样切出留档，但标 _含光效_禁止投喂，且不出 pad：
    特效画进精灵帧会每帧自带光效，与运行时特效层叠加穿帮；格挡火花还暗示
    「画面外有攻击物/敌人」，直接撞「不得出现第二角色与任何实体类」硬禁令。
  * 火花 / 白金刀光 / 2~3 帧 hitstop 全部走 Unity 运行时特效层，见
    Enemy/武士/武士_动作设计.md 第八节。

用法：E:/anaconda3/python.exe Tools/pipeline/slice_samurai_parry.py
"""
import os, sys, json, shutil
import numpy as np
from PIL import Image, ImageDraw, ImageFont
from scipy import ndimage

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)
import chroma
import pad_ref
from slice_samurai_sheet import key_green

SRC = r"C:/Users/16225/.workbuddy/clipboard-images/clipboard-2026-11-09T14-06-35-385Z-3d62eaa0.jpg"
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
OUT = os.path.join(ROOT, "Enemy", "武士", "精灵图_用户制作", "反技")
FRAMES_DIR = os.path.join(OUT, "帧_蓝幕")
PAD_DIR = os.path.join(ROOT, "Enemy", "武士", "精灵图_用户制作", "投喂用_pad40")
for d in (OUT, FRAMES_DIR, PAD_DIR):
    os.makedirs(d, exist_ok=True)

BLUE = np.array(chroma.SPEC[chroma.BLUE]["rgb"], np.uint8)
DARK = (26, 26, 34)

# stem, bbox(x0,y0,x1,y1 含端点), 状态, 六阶段序号, 说明
# 状态：clean=可投喂 / fx=含火花/刀光/尘土，禁止投喂 / offcolor=刀身偏色，只留档
FRAMES = [
    ("Parry_T1_Prepare",  (20, 232, 270, 518),   "clean", 1, "阶段1 待机准备：刀近鞘、身体略沉"),
    ("Parry_T2_Guard",    (365, 180, 665, 520),  "fx",    2, "阶段2 举刀格挡：斜举前上方（原图含绿色速度线）"),
    ("Parry_T3_Spark",    (700, 180, 1062, 520), "fx",    3, "阶段3 格挡成功：黄色火花 + 轻微冲击"),
    ("Parry_T4_Counter",  (1075, 225, 1515, 520), "fx",   4, "阶段4 顺势反击：白金大弧光 + 地面尘土"),
    ("Parry_D1_Prepare",  (18, 720, 215, 942),   "clean", 1, "细节1 下沉待机"),
    ("Parry_D2_Raise",    (238, 693, 442, 942),  "clean", 2, "细节2 双手举刀"),
    ("Parry_D3_Guard",    (458, 670, 655, 942),  "offcolor", 2, "细节3 斜举格挡；刀身为青蓝偏色，与其余帧米白刀身不一致，只留档"),
    ("Parry_D4_Spark",    (695, 705, 910, 942),  "fx",    3, "细节4 格挡火花"),
    ("Parry_D5_Turn",     (922, 732, 1152, 942), "clean", 4, "细节5 借力转身、刀水平送出（干净）"),
    ("Parry_D6_Counter",  (1185, 670, 1515, 942), "fx",   5, "细节6 腹部横斩、白金弧光 + 尘土"),
]

# 反技拆两条 clip（项目既有决策：判定窗要 hold 住 Guard 末帧等玩家出招，
# 成功才切 Counter，不能塞进一条视频）。各用一张干净首帧作投喂基准。
# 档位按 Docs/豆包视频Prompt清单.md：S=原地循环，M=允许画幅内位移，D=Death 专用。
# 反技有拧腰/前踏位移 → M 档；两条都不用 D。
REFS = [
    ("11_ParryGuard",   "Parry_T1_Prepare", "ParryGuard",   "M", 4, 12),
    ("12_ParryCounter", "Parry_D5_Turn",   "ParryCounter", "M", 4, 12),
]


def light_fx_audit(arr):
    """粗检帧内是否存在高亮白/米白弧光或黄色火花，用于交叉验证人工标注。"""
    r, g, b = arr[..., 0].astype(int), arr[..., 1].astype(int), arr[..., 2].astype(int)
    mx, mn = arr.max(2).astype(int), arr.min(2).astype(int)
    bright_neutral = (mx > 205) & ((mx - mn) < 55)          # 白金刀光
    yellow_spark = (r > 190) & (g > 155) & (b < 130)         # 黄火花
    return int(bright_neutral.sum()), int(yellow_spark.sum())


def main():
    sheet = Image.open(SRC).convert("RGB")
    assert sheet.size == (1536, 1024), sheet.size
    shutil.copy2(SRC, os.path.join(OUT, "00_反技原图.jpg"))

    SUFFIX = {"fx": "_含光效_禁止投喂", "offcolor": "_刀身偏色_只留档"}
    LABEL = {"clean": "干净", "fx": "禁投喂", "offcolor": "只留档"}
    # 这些帧会经过 pad40 投喂；其余一律不进投喂目录
    feed_stems = {r[1] for r in REFS}

    manifest = []
    for stem, (x0, y0, x1, y1), state, stage, note in FRAMES:
        tile = sheet.crop((x0 - 2, y0 - 2, x1 + 3, y1 + 3))
        clean, bg = key_green(tile)
        fn = "武士_%s%s.png" % (stem, SUFFIX.get(state, ""))
        clean.save(os.path.join(FRAMES_DIR, fn))
        arr = np.asarray(clean)
        pure = np.all(arr == BLUE, axis=2)
        ys, xs = np.where(~pure)
        bright, spark = light_fx_audit(np.where(pure[..., None], 0, arr))
        manifest.append(dict(stem=stem, file=fn, state=state,
                             fx=(state == "fx"), feed=(stem in feed_stems),
                             stage=stage, note=note, bbox=(x0, y0, x1, y1),
                             fg_h=int(ys.max() - ys.min() + 1),
                             fg_w=int(xs.max() - xs.min() + 1),
                             pure_ratio=round(float(pure.mean()), 4),
                             bright_px=bright, spark_px=spark))
        print("%-18s %-8s 前景 %3dx%3d 纯蓝 %.3f 亮白 %5d 黄火花 %4d" %
              (stem, LABEL[state], xs.max() - xs.min() + 1,
               ys.max() - ys.min() + 1, pure.mean(), bright, spark))

    # 内部蓝洞自检（绿幕 JPEG 压缩穿透）
    worst = []
    for f in manifest:
        a = np.asarray(Image.open(os.path.join(FRAMES_DIR, f["file"])).convert("RGB"))
        blue = np.all(a == BLUE, axis=2)
        lab, n = ndimage.label(blue, structure=np.ones((3, 3), bool))
        edge = set(lab[0, :].tolist()) | set(lab[-1, :].tolist()) | \
               set(lab[:, 0].tolist()) | set(lab[:, -1].tolist())
        sizes = np.bincount(lab.ravel())
        inner = sum(int(sizes[k]) for k in range(1, n + 1)
                    if k not in edge and sizes[k] < 3000)
        worst.append((inner, f["stem"]))
    print("内部蓝洞自检（应全 0）：", sorted(worst, reverse=True)[:4],
          "合计", sum(v for v, _ in worst))

    # pad40 投喂版：只取干净帧
    ref_info = []
    for name, stem, action, tier, sec, frames in REFS:
        fx = next(f for f in manifest if f["stem"] == stem)
        assert fx["state"] == "clean", (name, stem, fx["state"])
        src = os.path.join(FRAMES_DIR, fx["file"])
        dst = os.path.join(PAD_DIR, "武士_%s_%s_pad.png" % (name, tier))
        info = pad_ref.pad_one(src, dst, size=1024, ratio=0.40,
                               bottom=0.12, kind=chroma.BLUE)
        ref_info.append(dict(name=name, stem=stem, action=action, tier=tier,
                             sec=sec, frames=frames, pad=dst, **info))
        print("pad40 %-16s %s" % (name, info))

    # 总览板
    try:
        ft = ImageFont.truetype(r"C:/Windows/Fonts/msyh.ttc", 18)
        fs = ImageFont.truetype(r"C:/Windows/Fonts/msyh.ttc", 14)
        fl = ImageFont.truetype(r"C:/Windows/Fonts/msyh.ttc", 30)
    except Exception:
        ft = fs = fl = ImageFont.load_default()

    CW, CH, GAP, TOP = 230, 240, 12, 92
    cols = 5
    rows = (len(manifest) + cols - 1) // cols
    board = Image.new("RGB", (cols * (CW + GAP) + GAP,
                              TOP + rows * (CH + 44) + 26), (18, 18, 24))
    d = ImageDraw.Draw(board)
    d.text((GAP + 4, 12), "武士 · 反技·格挡后反击（用户自制绿幕 → 蓝幕逐帧）",
           fill=(250, 225, 155), font=fl)
    d.text((GAP + 4, 54), "纯 #0000FF 蓝幕（此处深色底仅为展示）· 只换背景未重新构图 · 红框 = 含火花/刀光/尘土，禁止投喂豆包",
           fill=(160, 170, 190), font=fs)
    for i, f in enumerate(manifest):
        row, col = divmod(i, cols)
        x = GAP + col * (CW + GAP)
        y = TOP + row * (CH + 44)
        arr = np.asarray(Image.open(os.path.join(FRAMES_DIR, f["file"])).convert("RGB"))
        pure = np.all(arr == BLUE, axis=2)
        show = arr.copy()
        show[pure] = DARK
        yy, xx = np.where(~pure)
        crop = Image.fromarray(show).crop((xx.min(), yy.min(), xx.max() + 1, yy.max() + 1))
        k = min((CW - 10) / crop.width, (CH - 10) / crop.height)
        crop = crop.resize((max(1, int(crop.width * k)), max(1, int(crop.height * k))),
                           Image.Resampling.NEAREST)
        cell = Image.new("RGB", (CW, CH), DARK)
        cell.paste(crop, ((CW - crop.width) // 2, (CH - crop.height) // 2))
        board.paste(cell, (x, y))
        outline = (220, 80, 80) if f["fx"] else (210, 165, 70) if f["state"] == "offcolor" else (70, 70, 84)
        d.rectangle((x, y, x + CW - 1, y + CH - 1), outline=outline, width=2)
        d.text((x + 3, y + CH + 3), "阶段%d · %s" % (f["stage"], f["stem"]),
               fill=(250, 225, 155), font=ft)
        tag = "禁投喂（含特效）" if f["fx"] else "只留档（刀身偏色）" if not f["feed"] else "可投喂"
        color = (235, 110, 110) if f["fx"] else (215, 175, 95) if not f["feed"] else (130, 210, 150)
        d.text((x + 3, y + CH + 24), tag, fill=color, font=fs)
    bp = os.path.join(OUT, "_反技资源总览.png")
    board.save(bp)
    print("总览板", bp, board.size)

    with open(os.path.join(OUT, "_反技资源清单.json"), "w", encoding="utf-8") as fp:
        json.dump(dict(chroma=chroma.BLUE, source=os.path.basename(SRC),
                       stages=6, split_clips=["ParryGuard", "ParryCounter"],
                       frames=manifest, refs=ref_info), fp, ensure_ascii=False, indent=1)


if __name__ == "__main__":
    main()
