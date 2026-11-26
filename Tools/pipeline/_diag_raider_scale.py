# -*- coding: utf-8 -*-
"""掠夺者比例一致性目检图（网格版）：跨动作 + 动作内部。

输出：
  _raider_grid_cross.png  8 动作 × (首帧/中间帧) 4x4 网格，脚底对齐 + Idle 头顶参考线
  _raider_grid_action.png 单个动作全帧网格（默认 Attack2 / Hurt，可传参）
"""
import io, json, os, sys
from PIL import Image, ImageDraw

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(os.path.dirname(HERE))
OUT = os.path.join(ROOT, "Enemy", "_outbox")
RAIDER = os.path.join(OUT, "\u63a0\u593a\u8005")
ACTS = ["Idle", "Walk", "Hurt", "Stagger", "Death", "Attack1", "Attack2", "Attack3"]
BG = (40, 42, 46)


def cells_of(act):
    d = os.path.join(RAIDER, act)
    bj = json.load(io.open(os.path.join(d, "build.json"), encoding="utf-8"))
    im = Image.open(os.path.join(d, "sheet_R.png")).convert("RGBA")
    cw, ch = bj.get("cell_w", 512), bj.get("cell_h", 512)
    cols = bj.get("cols", 5)
    out = []
    for r in range(im.height // ch):
        for c in range(cols):
            if len(out) >= bj.get("frames", 999):
                break
            out.append(im.crop((c * cw, r * ch, (c + 1) * cw, (r + 1) * ch)))
    return out, bj


def grid(cells, labels, cols, scale=0.5, refline_from=0, title=""):
    """cells 按 cols 列排成网格，每个 cell 内脚底对齐（脚底=cell 内最大 bbox 下沿）。"""
    cw, ch = cells[0].size
    tw, th = int(cw * scale), int(ch * scale)
    rows = (len(cells) + cols - 1) // cols
    pad_top = 24 if title else 0
    img = Image.new("RGBA", (cols * tw, rows * th + pad_top), BG + (255,))
    d = ImageDraw.Draw(img)
    if title:
        d.text((6, 6), title, fill=(255, 255, 255, 255))
    # 参考头顶高度（来源 cell 的 bbox 上沿），画成虚线
    ref_top = None
    if refline_from is not None and 0 <= refline_from < len(cells):
        bb = cells[refline_from].split()[3].getbbox()
        if bb:
            ref_top = int(bb[1] * scale)
    for i, c in enumerate(cells):
        r, k = i // cols, i % cols
        small = c.resize((tw, th), Image.LANCZOS)
        img.alpha_composite(small, (k * tw, pad_top + r * th))
        d.text((k * tw + 4, pad_top + r * th + 2), labels[i], fill=(255, 225, 110, 255))
        d.rectangle([k * tw, pad_top + r * th, k * tw + tw - 1, pad_top + r * th + th - 1],
                    outline=(90, 94, 100, 255))
    if ref_top is not None:
        for i in range(len(cells)):
            r, k = i // cols, i % cols
            y = pad_top + r * th + ref_top
            x0, x1 = k * tw, k * tw + tw
            for xx in range(x0, x1, 8):
                d.line([(xx, y), (min(xx + 3, x1), y)], fill=(110, 200, 255, 220), width=1)
    return img


def main():
    which = sys.argv[1] if len(sys.argv) > 1 else ""

    # 跨动作：每个动作首帧 + 中间帧
    cells, labels = [], []
    for a in ACTS:
        cs, _ = cells_of(a)
        cells.append(cs[0]); labels.append(a + " #0")
        cells.append(cs[len(cs) // 2]); labels.append(a + " #mid")
    g = grid(cells, labels, 4, 0.5, refline_from=0,
             title="cross-action  |  blue dashed = Idle#0 head-top  |  feet aligned per cell")
    p = os.path.join(OUT, "_raider_grid_cross.png")
    g.convert("RGB").save(p)
    print("saved", p, g.size)

    # 单动作全帧
    for act in (["Attack2", "Hurt"] if not which else [which]):
        cs, _ = cells_of(act)
        g2 = grid(cs, ["%s #%d" % (act, i) for i in range(len(cs))], 5, 0.5, refline_from=0,
                  title=act + " all frames  |  blue dashed = frame#0 head-top")
        p2 = os.path.join(OUT, "_raider_grid_%s.png" % act.lower())
        g2.convert("RGB").save(p2)
        print("saved", p2, g2.size)


if __name__ == "__main__":
    main()
