# -*- coding: utf-8 -*-
"""
把「起手 → 定格」的单程动作，用正序 + 倒序拼成一个可循环的完整动作
（举起 → 定格 → 放下 → 回到起手姿势）。

为什么单独做这一步、而不是在 extract.extract.py 里加开关：
extract 的 dedup 会把静止段压成 1~2 帧，正序里「定格」只有一两帧，
直接首尾相接会出现「举起后立刻掉回去」。倒放拼接能补出对称的放下过程，
且首尾帧完全相同 → Unity 里循环播放没有跳帧。

用法（输入必须是 extract 已经抠好、归一化过的 frames/*.png）：
  py -3 loop_pingpong.py --frames-dir A/frames --order 2,3,4,6,7,8,9,8,7,6,4,3 \
      --outdir B --cols 4

--order 里的数字是源 frames 目录的 0 基下标，顺序即播放顺序。
一般写法：正序 [k..n-1] + 倒序 [n-2..k+1]（末端帧作转折点不重复两次）。
"""
import argparse
import json
import os
import sys

sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))

from PIL import Image

import extract as EX


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--frames-dir", required=True, help="extract 输出的 frames 目录（512 归一化帧）")
    ap.add_argument("--order", required=True,
                    help="逗号分隔的源帧下标（0 基），顺序即播放顺序。例 2,3,4,6,7,8,9,8,7,6,4,3")
    ap.add_argument("--outdir", required=True)
    ap.add_argument("--cols", type=int, default=4)
    ap.add_argument("--fps-out", type=int, default=12, help="写进 build.json 的成片帧率")
    ap.add_argument("--src-build", default="", help="源 extract 的 build.json，用于继承 scale / ref_h")
    args = ap.parse_args()

    files = sorted(f for f in os.listdir(args.frames_dir) if f.lower().endswith(".png"))
    if not files:
        raise SystemExit(f"没有帧：{args.frames_dir}")
    cells = [Image.open(os.path.join(args.frames_dir, f)).convert("RGBA") for f in files]

    order = [int(x) for x in args.order.replace(" ", "").split(",") if x != ""]
    bad = [i for i in order if i < 0 or i >= len(cells)]
    if bad:
        raise SystemExit(f"--order 越界：{bad}（源帧 0~{len(cells) - 1}）")

    picked = [cells[i] for i in order]
    cols = args.cols
    if len(picked) % cols:
        # 不做自动换列：列数直接决定 Unity 切图，宁可报错让人选对齐的值
        raise SystemExit(f"帧数 {len(picked)} 不是 cols={cols} 的整数倍，换一个能整除的 cols "
                         f"（4 → 建议 12/16 帧；{len(picked)} 的因子："
                         f"{[d for d in range(2, len(picked) + 1) if len(picked) % d == 0]}）")

    os.makedirs(os.path.join(args.outdir, "frames"), exist_ok=True)
    for i, c in enumerate(picked):
        c.save(os.path.join(args.outdir, "frames", f"{i:03d}.png"))

    sheet, _, rows = EX.build_sheet(picked, cols)
    sheet.save(os.path.join(args.outdir, "sheet_R.png"))
    EX.build_sheet(EX.mirror_cells(picked), cols)[0].save(os.path.join(args.outdir, "sheet_L.png"))
    EX.build_contact(picked, os.path.join(args.outdir, "contact.png"), cols=cols, scale=0.45)

    meta = {
        "frames": len(picked),
        "cols": cols,
        "rows": rows,
        "order": order,
        "source_frames": len(cells),
        "fps_out": args.fps_out,
        "duration_s": round(len(picked) / float(args.fps_out), 3),
        "build": "loop_pingpong（正序举起 + 倒序放下，首尾帧相同可循环）",
    }
    if args.src_build and os.path.exists(args.src_build):
        base = json.load(open(args.src_build, encoding="utf-8"))
        for k in ("cell_w", "cell_h", "feet_px", "fps_in", "chroma",
                  "ref_h_px", "scale", "scale_shared", "src"):
            if k in base:
                meta[k] = base[k]
    json.dump(meta, open(os.path.join(args.outdir, "build.json"), "w", encoding="utf-8"),
              ensure_ascii=False, indent=1)

    EX.verify_keyed(os.path.join(args.outdir, "sheet_R.png"),
                    os.path.join(args.outdir, "sheet_L.png"), kind="blue")
    print(f"OK -> {len(picked)} 帧 {cols}x{rows} / {meta['duration_s']}s @ {args.fps_out}fps")
    print(f"     order = {order}")
    print(f"     out   = {os.path.abspath(args.outdir)}")


if __name__ == "__main__":
    main()
