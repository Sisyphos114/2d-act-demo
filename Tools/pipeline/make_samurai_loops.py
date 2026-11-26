# -*- coding: utf-8 -*-
"""
武士可用 clip → 首尾可衔接的循环精灵表。

背景：SeedanceActor 用 4 列 × 512 网格逐帧播放，Clip.loop 决定循环。
网格必须是 512 整数倍且帧数为 4 的倍数，否则末行空格会切出全透明帧 →
角色在循环里闪没一帧。所以候选区间只允许 8 / 12 帧。

两类目标不同：
  loop 类（Idle/Walk/Run）：优化「末帧 → 自身首帧」的接缝，做严格周期循环。
  once 类（Jump/ParryGuard/ParryCounter）：
    这类动作只播一次，但必须能从末帧平顺接回 Idle 起手姿态，
    所以优化「末帧 → Idle 首帧」；不追求自身首尾闭合。

不重绘、不插值（像素画插值会糊），只做「选连续区间 + 裁掉破坏接缝的收势帧」。

用法：
  E:/anaconda3/python.exe Tools/pipeline/make_samurai_loops.py
"""
import json
import os
import shutil
from PIL import Image, ImageDraw

import numpy as np

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
OUTBOX = os.path.join(ROOT, "Enemy", "_outbox", "武士")
ART = os.path.join(ROOT, "Assets", "Art", "Enemy", "武士")
REPORT_DIR = os.path.join(ROOT, "Enemy", "武士", "精灵图_用户制作", "循环剪辑")
CELL = 512
COLS = 4

# clip -> 类型。ParryCounter 动作编排有偏差，照样剪好但不接进 prefab（由装配脚本决定）。
CLIPS = [
    ("Idle", "loop"),
    ("Walk", "loop"),
    ("Run", "loop"),
    ("Jump", "once"),
    ("ParryGuard", "once"),
    ("ParryCounter", "once"),
]


def load_frames(path):
    im = Image.open(path).convert("RGBA")
    w, h = im.size
    assert w % CELL == 0 and h % CELL == 0, (path, im.size)
    cols, rows = w // CELL, h // CELL
    out = []
    for r in range(rows):
        for c in range(cols):
            out.append(im.crop((c * CELL, r * CELL, (c + 1) * CELL, (r + 1) * CELL)))
    return out


def feature(frame):
    """64×64 的 alpha + 前景亮度，作为帧姿态指纹。"""
    s = frame.resize((64, 64), Image.Resampling.BOX)
    a = np.asarray(s).astype(np.float32) / 255.0
    alpha = a[..., 3]
    lum = a[..., :3].mean(axis=2) * alpha
    return np.dstack([alpha, lum])


def distance(f1, f2, cache, k1, k2):
    key = (k1, k2) if k1 <= k2 else (k2, k1)
    if key not in cache:
        cache[key] = float(np.abs(feature(f1) - feature(f2)).mean())
    return cache[key]


def build_sheet(frames):
    n = len(frames)
    assert n % COLS == 0, n
    rows = n // COLS
    sheet = Image.new("RGBA", (COLS * CELL, rows * CELL), (0, 0, 0, 0))
    for i, f in enumerate(frames):
        r, c = divmod(i, COLS)
        sheet.paste(f, (c * CELL, r * CELL))
    return sheet


def main():
    os.makedirs(REPORT_DIR, exist_ok=True)
    os.makedirs(ART, exist_ok=True)

    # Idle 首帧作为「接回起手姿态」的锚点
    idle_frames = load_frames(os.path.join(OUTBOX, "Idle", "sheet_R.png"))
    idle0_feature = feature(idle_frames[0])
    idle0 = idle_frames[0]

    report = {"cell": CELL, "cols": COLS, "clips": []}
    board_rows = []

    for name, kind in CLIPS:
        src = os.path.join(OUTBOX, name, "sheet_R.png")
        assert os.path.exists(src), src
        frames = load_frames(src)
        n = len(frames)
        feats = [feature(f) for f in frames]

        def d(i, j):
            return float(np.abs(feats[i] - feats[j]).mean())

        def d_to_idle(i):
            return float(np.abs(feats[i] - idle0_feature).mean())

        steps = [d(i, i + 1) for i in range(n - 1)]
        mean_step = float(np.mean(steps)) or 1e-4
        total_motion = sum(steps) or 1e-4

        seam_self = d(n - 1, 0)
        seam_idle = d_to_idle(n - 1)
        base_seam = seam_self if kind == "loop" else seam_idle

        # 候选：完整 12 帧 + 所有连续 8 帧窗口；帧数必须能被 4 整除
        candidates = [(0, n)]
        for s in range(0, n - 8 + 1):
            candidates.append((s, s + 8))
        candidates = sorted(set((s, e) for s, e in candidates if (e - s) % COLS == 0))

        scored = []
        for s, e in candidates:
            inner = [d(i, i + 1) for i in range(s, e - 1)]
            inner_mean = float(np.mean(inner)) or 1e-4
            seam = d(e - 1, s) if kind == "loop" else d_to_idle(e - 1)
            coverage = sum(inner) / total_motion
            # 接缝相对跳变 + 丢失动作惩罚 + 非 0 起点惩罚（循环最好从标准起手开始）
            score = seam / inner_mean + 0.55 * (1.0 - coverage) + 0.15 * (s / n)
            scored.append(dict(start=s, end=e, frames=e - s, seam=seam,
                               inner_mean=inner_mean, coverage=coverage, score=score))
        scored.sort(key=lambda x: x["score"])
        best = scored[0]

        # 完整 12 帧的接缝只要不明显劣于「相邻帧跳变」的 1.5 倍，就不裁 —— 保住动作完整性
        full = next(x for x in scored if x["start"] == 0 and x["end"] == n)
        if full["seam"] <= mean_step * 1.5 or full["score"] <= best["score"] + 0.05:
            chosen = full
            reason = "原 12 帧首尾已平顺，保留完整动作"
        else:
            chosen = best
            reason = "原首尾接缝偏大，裁掉破坏接缝的收势帧"

        s, e = chosen["start"], chosen["end"]
        loop_frames = frames[s:e]
        sheet = build_sheet(loop_frames)

        # Unity 资产 + 留档各一份
        udir = os.path.join(ART, name)
        os.makedirs(udir, exist_ok=True)
        upng = os.path.join(udir, "sheet_R.png")
        sheet.save(upng)
        sheet.save(os.path.join(REPORT_DIR, "%s_loop_sheet.png" % name))

        item = dict(
            clip=name, kind=kind, source=os.path.relpath(src, ROOT).replace("\\", "/"),
            source_frames=n, chosen_start=s, chosen_end=e, output_frames=len(loop_frames),
            output_size=list(sheet.size), unity_png=os.path.relpath(upng, ROOT).replace("\\", "/"),
            mean_step=round(mean_step, 6),
            seam_self_full=round(seam_self, 6),
            seam_to_idle_full=round(seam_idle, 6),
            chosen_seam=round(chosen["seam"], 6),
            chosen_seam_ratio=round(chosen["seam"] / mean_step, 3),
            coverage=round(chosen["coverage"], 3),
            reason=reason,
            loop_in_unity=(kind == "loop"),
            candidates=scored[:4],
        )
        report["clips"].append(item)
        board_rows.append((name, frames, loop_frames, item))
        print("%-14s %-4s %2d→%2d 帧  接缝 %.4f (%.2f×步长)  %s" %
              (name, kind, n, len(loop_frames), chosen["seam"],
               chosen["seam"] / mean_step, reason))

    # 对照板：每个 clip 一行，上排原帧、下排循环帧，右侧写接缝指标
    TH = 92
    PAD = 10
    label_w = 150
    width = label_w + 12 * (TH + 4) + 20
    row_h = TH * 2 + 46
    board = Image.new("RGB", (width, row_h * len(board_rows) + 36), (24, 24, 30))
    dr = ImageDraw.Draw(board)
    dr.text((10, 8), "武士循环剪辑对照：上=原始 12 帧 / 下=Unity 循环帧（红框=接缝两端）",
            fill=(245, 235, 200))
    for ri, (name, frames, loop_frames, item) in enumerate(board_rows):
        y0 = 30 + ri * row_h
        dr.text((8, y0 + 8), "%s  [%s]" % (name, item["kind"]), fill=(240, 240, 240))
        dr.text((8, y0 + 26), "%d→%d 帧" % (item["source_frames"], item["output_frames"]),
                fill=(150, 200, 240))
        dr.text((8, y0 + 44), "接缝 %.3f" % item["chosen_seam"], fill=(160, 220, 170))
        dr.text((8, y0 + 62), "%.2f×步长" % item["chosen_seam_ratio"], fill=(160, 220, 170))
        x0 = label_w
        for i, f in enumerate(frames):
            t = f.convert("RGBA").resize((TH, TH), Image.Resampling.LANCZOS)
            bg = Image.new("RGBA", (TH, TH), (40, 40, 48, 255))
            bg.alpha_composite(t)
            board.paste(bg.convert("RGB"), (x0 + i * (TH + 4), y0))
        for i, f in enumerate(loop_frames):
            t = f.convert("RGBA").resize((TH, TH), Image.Resampling.LANCZOS)
            bg = Image.new("RGBA", (TH, TH), (40, 40, 48, 255))
            bg.alpha_composite(t)
            x = x0 + i * (TH + 4)
            y = y0 + TH + 6
            board.paste(bg.convert("RGB"), (x, y))
            if i == 0 or i == len(loop_frames) - 1:
                dr.rectangle((x, y, x + TH - 1, y + TH - 1), outline=(225, 90, 90), width=2)
        dr.line((x0, y0 + TH * 2 + 14, width - 10, y0 + TH * 2 + 14), fill=(60, 60, 70))
    board.save(os.path.join(REPORT_DIR, "_循环剪辑总览.png"))

    # 接缝特写：每条 clip 的「末帧 | 首帧」放大并排
    SW = 180
    seam_board = Image.new("RGB", (len(board_rows) * (SW * 2 + 30), SW + 56), (24, 24, 30))
    sd = ImageDraw.Draw(seam_board)
    for i, (name, frames, loop_frames, item) in enumerate(board_rows):
        x = i * (SW * 2 + 30)
        sd.text((x + 6, 6), "%s" % name, fill=(240, 240, 240))
        sd.text((x + 6, 24), "末帧", fill=(225, 120, 120))
        sd.text((x + SW + 8, 24), "首帧 / Idle 起手", fill=(150, 220, 170))
        for j, (f, xx) in enumerate([(loop_frames[-1], x), (loop_frames[0], x + SW + 6)]):
            t = f.convert("RGBA").resize((SW, SW), Image.Resampling.NEAREST)
            bg = Image.new("RGBA", (SW, SW), (40, 40, 48, 255))
            bg.alpha_composite(t)
            seam_board.paste(bg.convert("RGB"), (xx, 46))
        sd.text((x + 6, SW + 30), "接缝 %.3f (%.2f×)" % (item["chosen_seam"], item["chosen_seam_ratio"]),
                fill=(200, 200, 200))
    seam_board.save(os.path.join(REPORT_DIR, "_接缝特写.png"))

    with open(os.path.join(REPORT_DIR, "loop_report.json"), "w", encoding="utf-8") as f:
        json.dump(report, f, ensure_ascii=False, indent=1)
    print("\n报告：", os.path.join(REPORT_DIR, "loop_report.json"))
    print("对照板：", os.path.join(REPORT_DIR, "_循环剪辑总览.png"))
    print("Unity 素材：", ART)


if __name__ == "__main__":
    main()
