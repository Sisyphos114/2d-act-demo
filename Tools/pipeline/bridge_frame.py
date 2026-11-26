# -*- coding: utf-8 -*-
"""把某条 clip 的指定帧做成「衔接首帧」——可直接喂给豆包/Dola 做图生视频的续拍起点。

为什么需要它：图生视频的模型只认「首帧那张图」，不认「上一段视频」。想让两条 clip
在 Unity 里接得上（例如 Jump 的最高点 → Fall），就得把上一段的最后一帧（或指定帧）
重新排成和唯一基准图一样的构图（同画幅、同幕色、同角色身高、同脚底线），再喂进去。

用法：
  python bridge_frame.py --sheet ".../Jump/sheet_R.png" --frame 7 \
      --out ".../投喂用_pad40/衔接帧/武士_Jump最高点.png"

  # 默认取末帧（接续用）
  python bridge_frame.py --sheet ".../LightA/sheet_R.png" --out ".../衔接帧/武士_LightA末帧.png"
"""
import argparse
import os

from PIL import Image

# 构图常量来自「唯一基准图」实测：1024x1024、纯蓝 (0,0,255)、
# 角色本体高 408px、脚底 y=901、水平中心 x=511。
REF_SIZE = 1024
REF_BG = (0, 0, 255)
REF_BODY_H = 408
REF_FEET_Y = 901
REF_CX = 511

# 精灵表里」角色本体」的归一化身高（extract.py 的 --target-height 默认值）
SHEET_BODY_H = 235


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--sheet", required=True, help="sheet_R.png（4x3 或 5x2 均可，自动按 --cols 切格）")
    ap.add_argument("--frame", type=int, default=-1, help="取第几帧（0 基，-1=末帧）")
    ap.add_argument("--cols", type=int, default=0, help="0=从表宽自动推断（4x3→4，5x2→5）")
    ap.add_argument("--out", required=True)
    ap.add_argument("--scale", type=float, default=1.0, help="在基准构图基础上再整体缩放（调试用）")
    ap.add_argument("--blue", default="0,0,255", help="幕色 RGB，默认与基准图一致")
    a = ap.parse_args()

    im = Image.open(a.sheet).convert("RGBA")
    cols = a.cols
    if cols <= 0:
        # 单元格是正方形：cell = height / rows，rows = round(height/cell)；先用宽高比猜
        # 4x3（2048x1536）和 5x2（2560x1024）的宽高比分别是 1.333 / 2.5
        ratio = im.width / im.height
        cols = 4 if abs(ratio - 4 / 3) < abs(ratio - 2.5) else 5
        if abs(ratio - 2.0) < 0.05:      # 3x2 / 4x2 之类
            cols = round(im.width / (im.height / 2))
    cell = im.width // cols
    rows = im.height // cell
    total = cols * rows
    idx = a.frame if a.frame >= 0 else total - 1
    if idx >= total:
        raise SystemExit(f"--frame {idx} 越界（表里有 {total} 帧）")

    r, c = divmod(idx, cols)
    fr = im.crop((c * cell, r * cell, (c + 1) * cell, (r + 1) * cell))

    bg = tuple(int(x) for x in a.blue.split(","))
    canvas = Image.new("RGBA", (REF_SIZE, REF_SIZE), bg + (255,))

    # 角色本体身高按归一化常量换算，避免被「披风扬起/举刀」把包围盒撑大而缩错
    scale = REF_BODY_H / SHEET_BODY_H * a.scale
    # 精灵表里脚底线：cell 高 - feet_px(127)
    sheet_feet = cell - 127
    new_w = int(round(fr.width * scale))
    new_h = int(round(fr.height * scale))
    fr2 = fr.resize((new_w, new_h), Image.LANCZOS)
    x = REF_CX - new_w // 2
    y = REF_FEET_Y - int(round(sheet_feet * scale))
    canvas.alpha_composite(fr2, (x, y))

    os.makedirs(os.path.dirname(os.path.abspath(a.out)), exist_ok=True)
    canvas.convert("RGB").save(a.out)
    print(f"bridge frame <- {os.path.basename(a.sheet)} #{idx} ({cols}x{rows}, cell {cell})")
    print(f"  scale={scale:.3f} paste=({x},{y}) -> {a.out}")


if __name__ == "__main__":
    main()
