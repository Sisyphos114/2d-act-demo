# -*- coding: utf-8 -*-
"""
视频 → 精灵表 通用管线

输入：豆包生成的纯色幕布 mp4（绿幕 or 蓝幕，由 --chroma 指定，默认绿幕）
输出：<outdir>/sheet_R.png（朝右单表）、sheet_L.png（镜像）、contact.png（总览）、frames/*.png（归一化后单帧）

设计要点（踩过的坑都在这）：
1. **全局统一缩放，不逐帧独立缩放** —— 逐帧缩会让角色每帧大小跳动，进游戏像在呼吸膨胀。
2. **脚底对齐到统一基线，不是 bbox 底部对齐** —— 抬脚的那一帧 bbox 变高，若按 bbox 对齐人会往下沉。
   正确做法：取所有帧 bbox 底边的**众数**作为地面基线，每帧按自己脚底贴基线。
3. **水平用整体中位中心，不逐帧中心** —— 原地动作的重心不该跳。
4. **抽帧先按 fps 全抽，再去重**，去重阈值按相邻帧前景的 IoU 判断，比 MSE 稳。
5. 视频压缩会让幕布不纯，抠像用「幕色通道占优」判据而不是精确色值。
   幕色只有 green / blue 两种，判据在 chroma.py（唯一真源），别在这里另写一套。
   **绿皮角色（哥布林/兽人）必须走蓝幕**：绿幕判据会把绿皮高光一起抠掉，身上破洞。
6. **单元格/精灵表底色必须是全透明 (0,0,0,0)，绝对不能用幕布色做画布！**
   幕布只是"源素材的背景"，是拿来被抠掉的；一旦把它当画布底色，抠好的 alpha 会被整片盖死，
   出库的 PNG 全不透明，进 Unity 就是一整块色方块（2026-10-19 哥布林踩过这个坑）。
   幕布色只允许出现在 contact.png 这种"给人看的预览图"里，且要合成到深色底上。
7. **出库前强制校验 alpha**（verify_keyed）：透明率 < 5% 直接失败退出，不让带幕布底的图进 Unity。
8. **幕色记录在 build.json**：rekey 只认记录值，绝不因为后来加了蓝幕就把绿幕拍的老素材重切成蓝幕。
"""
import os
import re
import sys
import glob
import json
import shutil
import hashlib
import subprocess
import argparse

import numpy as np
from PIL import Image
from scipy import ndimage

import chroma


# ---------- 基础工具 ----------

def run(cmd):
    p = subprocess.run(cmd, capture_output=True, text=True, errors="ignore")
    if p.returncode != 0:
        raise RuntimeError(f"cmd failed: {' '.join(cmd)}\n{p.stderr[-800:]}")
    return p.stdout


def ffprobe_fps(path):
    out = run(["ffprobe", "-v", "error", "-select_streams", "v:0",
               "-show_entries", "stream=r_frame_rate", "-of", "json", path])
    num, den = json.loads(out)["streams"][0]["r_frame_rate"].split("/")
    return float(num) / float(den)


def src_key(path):
    """mp4 内容指纹：_raw 缓存必须按它校验，否则重出同路径视频会拿到旧片子的帧。"""
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()[:16]


def cv2_extract(path, tmpdir, scale=1):
    """用 OpenCV 解码抽帧（HEVC 兜底）。

    2026-11-15 踩过：Dola 出的片是 **hvc1(H.265/HEVC)**，本机 ffmpeg 是 2013 年的
    N-55702（无 HEVC 解码器），直接报 `Unable to parse option value "-1" as pixel
    format` / `Error opening filters!`。Opencv 4.10 自带 ffmpeg 4.x，能正常解，
    所以 ffmpeg 失败时自动切这里，不用重拍、不烧额度。
    """
    import cv2
    cap = cv2.VideoCapture(path)
    if not cap.isOpened():
        raise RuntimeError(f"OpenCV 打不开视频：{path}")
    n = 0
    while True:
        ok, fr = cap.read()
        if not ok:
            break
        if scale != 1:
            fr = cv2.resize(fr, None, fx=scale, fy=scale, interpolation=cv2.INTER_NEAREST)
        n += 1
        # ⚠️ 不能用 cv2.imwrite：Windows 下它对**中文路径**会静默失败
        # （报 can't open file for writing: permission denied），帧全丢。
        # imencode 拿到字节再走 Python 的 open(...,'wb') 才吃得了中文路径。
        ok2, buf = cv2.imencode(".png", fr)
        if not ok2:
            n -= 1
            continue
        with open(os.path.join(tmpdir, f"{n:05d}.png"), "wb") as fp:
            fp.write(buf.tobytes())
    cap.release()
    if n == 0:
        raise RuntimeError("OpenCV 解出 0 帧")
    return n


def extract_all(path, tmpdir, scale=1, reuse=True, decoder="auto"):
    """抽帧到 _raw。

    ⚠️ 不要 rmtree(tmpdir)：一个动作有 100+ 张帧，整目录删除会触发宿主机的
    「批量删除保护」把整条命令掐掉（表现为 extract 退出码 1，看着像抠像自检没过）。
    _raw 只是**同一个 mp4** 的缓存，有就直接复用；要强制重抽传 reuse=False，
    那时 ffmpeg -y 会原地覆盖同名文件，也不需要先删。

    ⚠️ 2026-11-15 踩过：判定只写了「目录里有 png 就复用」，没校验 mp4 是谁。
    重出同一个动作（`Enemy/_inbox/<角色>/<动作>.mp4` 路径不变）时，
    extract 直接吃了上一版的帧 → 新片白生成、额度白烧。现在写 `.src` 指纹，
    对不上就把旧目录**改名**让路（rename 是单次原子操作，不会触发批量删除保护），
    再从新 mp4 重抽。
    """
    os.makedirs(tmpdir, exist_ok=True)
    existing = sorted(glob.glob(os.path.join(tmpdir, "*.png")))
    key = src_key(path)
    key_file = os.path.join(tmpdir, ".src")

    if reuse and existing:
        old = ""
        if os.path.exists(key_file):
            try:
                old = open(key_file, encoding="utf-8").read().strip()
            except Exception:
                old = ""
        if old == key:
            print(f"  复用 _raw 已有抽帧 {len(existing)} 张（mp4 指纹 {key} 一致）")
            return existing
        stale = tmpdir.rstrip("\\/") + f"_stale_{old or 'unknown'}"
        n = 1
        while os.path.exists(stale):
            n += 1
            stale = tmpdir.rstrip("\\/") + f"_stale_{old or 'unknown'}_{n}"
        try:
            os.rename(tmpdir, stale)
            print(f"  [fix] mp4 换了（{old or '无指纹'} → {key}），旧 _raw 改名让路："
                  f"{os.path.basename(stale)}")
        except Exception as e:
            # 改不了名（被占用）就退回强制覆盖：ffmpeg -y 原地覆盖同名文件
            print(f"  [warn] 旧 _raw 改名失败（{e}），改为原地覆盖重抽")
        os.makedirs(tmpdir, exist_ok=True)

    vf = f"scale=iw*{scale}:ih*{scale}:flags=neighbor" if scale != 1 else "null"
    if decoder == "cv2":
        n = cv2_extract(path, tmpdir, scale)
        print(f"  OpenCV 解码 {n} 帧（--decoder cv2）")
    else:
        try:
            run(["ffmpeg", "-y", "-i", path, "-vsync", "0", "-vf", vf,
                 os.path.join(tmpdir, "%05d.png")])
        except RuntimeError as e:
            if decoder == "ffmpeg":
                raise
            print(f"  [warn] ffmpeg 抽帧失败，改用 OpenCV 解码：{str(e)[:110]}")
            n = cv2_extract(path, tmpdir, scale)
            print(f"  OpenCV 解码 {n} 帧（兜底成功）")
    try:
        with open(key_file, "w", encoding="utf-8") as f:
            f.write(key)
    except Exception:
        pass
    return sorted(glob.glob(os.path.join(tmpdir, "*.png")))


# ---------- 抠幕布 ----------

def green_mask(rgb):
    """向后兼容的别名：绿幕判据。新代码请用 chroma.bg_mask(rgb, kind)。"""
    return chroma.bg_mask(rgb, chroma.GREEN)


def cut_bg(img, kind=chroma.GREEN, wm_roi=(0.75, 0.875), fill_holes=True, keep_thin=False):
    """
    返回 RGBA。边缘做反混合，去掉幕色毛刺。kind: green / blue（见 chroma.py）。

    wm_roi：水印屏蔽区（相对坐标起点 x,y，覆盖到右下角）。
    豆包直链视频右下角烧了「豆包AI生成」水印，它不与角色连通，
    所以在该区域内只保留"与主体连通"的像素，水印会被整片刷回幕布色。
    这比装去水印插件更稳，也不会误伤伸进该区域的武器（武器连着主体）。

    keep_thin：浮空类素材（热气球 + 细绳 + 吊篮、漂浮怪 + 下挂饰物）专用。
    2026-11-12 投弹手 Rest 实测：绳子只有 1~2px，`binary_opening(2x2)` 会把它整根腐蚀掉，
    气球与吊篮于是变成两个互不相连的连通块，吊篮被下面的「只留主体+邻近块」当成噪点丢掉 ——
    成品只剩一个光气球，吊篮和哥布林全没了（contact.png 上 12 帧里 10 帧没有吊篮）。
    这类素材跳过 opening（去噪交给连通域面积过滤），并允许保留「垂直串联」在主体下方/上方的块。
    """
    kind = chroma.resolve(kind)
    rgb = np.asarray(img.convert("RGB")).astype(np.float32)
    bg = chroma.bg_mask(rgb, kind)
    fg = ~bg

    # 去掉零星噪点，保留主体
    if keep_thin:
        fg = ndimage.binary_closing(fg, structure=np.ones((3, 3), bool))
    else:
        fg = ndimage.binary_opening(fg, structure=np.ones((2, 2), bool))
        fg = ndimage.binary_closing(fg, structure=np.ones((3, 3), bool))

    # 只留最大连通块 + 与它挨得近的部件
    lbl, n = ndimage.label(fg, structure=np.ones((3, 3), bool))
    if n > 1:
        areas = ndimage.sum(fg, lbl, range(1, n + 1))
        main = int(np.argmax(areas)) + 1
        keep = (lbl == main)
        objs = ndimage.find_objects(lbl)
        o = objs[main - 1]
        pad = max(6, int(0.08 * max(o[0].stop - o[0].start, o[1].stop - o[1].start)))
        for i in range(1, n + 1):
            if i == main or areas[i - 1] < 30:
                continue
            oo = objs[i - 1]
            if (oo[0].start >= o[0].start - pad and oo[0].stop <= o[0].stop + pad
                    and oo[1].start >= o[1].start - pad and oo[1].stop <= o[1].stop + pad):
                keep |= (lbl == i)
                continue
            # 垂直串联：主体下方/上方还挂着一块（气球下方的吊篮、漂浮怪下方的挂饰）。
            # 绳子太细被断开时它就是独立块，bbox 必然超出主体 ±pad → 原来会被丢掉。
            # 判据：水平投影有实质重叠，且垂直间隙不超过主体高度的 60%。
            if not keep_thin:
                continue
            h_ov = min(oo[1].stop, o[1].stop) - max(oo[1].start, o[1].start)
            h_min = min(oo[1].stop - oo[1].start, o[1].stop - o[1].start)
            if oo[0].start > o[0].stop:
                gap = oo[0].start - o[0].stop
            elif oo[0].stop < o[0].start:
                gap = o[0].start - oo[0].stop
            else:
                gap = 0
            if h_ov > 0.5 * h_min and gap <= 0.6 * (o[0].stop - o[0].start):
                keep |= (lbl == i)

        fg = keep

        # ---- 水印屏蔽（右下角 ROI 内只认主体）----
        h, w = fg.shape
        y0, x0 = int(h * wm_roi[1]), int(w * wm_roi[0])
        if y0 < h and x0 < w:
            roi_main = (lbl == main)
            fg[y0:, x0:] = fg[y0:, x0:] & roi_main[y0:, x0:]

    # ---- 破洞回填（2026-10-19：绿皮角色实测会在身上抠出 1%~2% 的洞）----
    # 判据与"镂空"的区别：洞是**完全被前景包围**的小块背景；手臂围成的镂空一般与外部连通，
    # 不受影响。面积上限同时卡"前景占比"和"图幅占比"，避免把真正的镂空填实。
    # 回填前的 mask 要留一份：帧去重/取样只能用**原始抠像结果**判定。
    # 否则补洞会让 IoU 变化 → 去重帧数变 → pick_even 取样整体偏移，
    # 已验收的动画会被换成另一组帧（2026-10-19 哥布林 Attack 实测帧重心横移 54px）。
    fg_key = fg.copy()
    filled = 0
    if fill_holes:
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
                # 洞里的像素已被染成幕色，直接放回 alpha 会是"绿色斑点"→ 用最近前景像素补色
                idx = ndimage.distance_transform_edt(hole, return_distances=False,
                                                     return_indices=True)
                rgb[hole] = rgb[idx[0][hole], idx[1][hole]]
                fg = fg | hole
                filled = int(hole.sum())

    alpha = fg.astype(np.float32)

    # 边缘 2px 反混合：按"离幕色的距离"回推原始色
    edge = ndimage.binary_dilation(fg, np.ones((3, 3), bool)) & ~ndimage.binary_erosion(fg, np.ones((3, 3), bool))
    if edge.any():
        G = chroma.bg_vec(kind)
        d = np.linalg.norm(rgb[edge] - G, axis=1, keepdims=True) / 441.67
        a = np.clip(d * 2.2, 0.15, 1.0)
        rgb[edge] = np.clip((rgb[edge] - G * (1 - a)) / np.maximum(a, 1e-3), 0, 255)

    out = np.dstack([rgb, alpha * 255.0]).astype(np.uint8)
    im = Image.fromarray(out, "RGBA")
    im.info["filled_holes"] = filled     # 让调用方汇总"这一条补回来多少像素"
    im.info["fg_key"] = fg_key           # 未回填的 mask，专供 dedup/取样用
    return im, fg


# ---------- 归一化 ----------

def frame_stats(rgba, fg):
    ys, xs = np.nonzero(fg)
    if len(ys) == 0:
        return None
    return dict(x0=int(xs.min()), x1=int(xs.max()) + 1,
                y0=int(ys.min()), y1=int(ys.max()) + 1,
                cx=float((xs.min() + xs.max() + 1) / 2),
                area=int(fg.sum()))


def dedup(frames, iou_thr=0.985):
    """
    相邻帧前景 IoU 过高 → 视为同一姿势，丢弃后一帧。

    ⚠️ 必须用 fg_key（**未回填**的抠像 mask），不能用回填后的 fg：
    回填改的是像素，不该改"选哪些帧"。用回填后的 mask 会让 IoU 漂移、
    去重帧数变化，pick_even 的均匀取样就整体错位，动画会跳帧。
    """
    kept = [frames[0]]
    for f in frames[1:]:
        a, b = kept[-1]["fg_key"], f["fg_key"]
        inter = np.logical_and(a, b).sum()
        union = np.logical_or(a, b).sum()
        if union == 0 or inter / union < iou_thr:
            kept.append(f)
    return kept


def pick_even(items, n):
    if len(items) <= n:
        return items
    idx = np.linspace(0, len(items) - 1, n).round().astype(int)
    return [items[i] for i in sorted(set(idx))]


def normalize(frames, cell_w, cell_h, feet_px, target_height=235, loop=True, ref_height=None,
              frame_scale=None, preserve_airborne=False, airborne_peak=None):
    """
    统一缩放 + 脚底对齐 + 水平居中。

    ⚠️ 坐标系坑：PIL 原点在左上角，Unity sprite pivot 从**左下角**算。
    feet_px 是"脚底距单元格底部的像素"，所以 PIL 里的脚底线是 cell_h - feet_px。
    早期版本写成 py = feet_px - h2，等于把角色放到格子顶部，务必不要再犯。
    """
    hs = np.array([f["st"]["y1"] - f["st"]["y0"] for f in frames], float)

    if ref_height is not None and ref_height > 0:
        h_ref = float(ref_height)          # 角色级共享基准：所有动作同一个 scale
    elif loop and len(frames) > 2:
        h_ref = (hs[0] + hs[-1]) / 2
    else:
        h_ref = np.median(hs)

    foot_line = cell_h - feet_px          # PIL 坐标下的脚底 y
    # 画面内腾空（跳扑 / 跳跃攻击）专用：下面默认会把每帧 bbox 底边都贴到 foot_line，
    # 模型画出来的「离地」会被整帧拉回地面 → 跳起来就白拍了。
    # 开启后用首尾贴地帧的平均底边当「地面基线」，把每帧相对它的上移量保留下来。
    # 默认关闭，其它动作行为完全不变（2026-11-14 史莱姆跳扑片新增）。
    y1s = np.array([f["st"]["y1"] for f in frames], float)
    y1_ground = float((y1s[0] + y1s[-1]) * 0.5) if preserve_airborne else 0.0
    target_h = min(target_height, foot_line - 4)
    scale = target_h / max(h_ref, 1.0)

    # 物理上限：脚底线以上还能放多少像素（举刀/腾空帧可超过 target_height，但不能溢出格子）
    safe_h = foot_line - 4

    cx_ref = float(np.median([f["st"]["cx"] for f in frames]))

    out = []
    clamped = 0
    frame_scale = frame_scale or {}
    corrected = 0

    # ── 预扫：先算每帧缩放后的尺寸与「原始抬升」，用来定腾空压缩系数 ──
    # 脚底线以上只有 foot_line-4 px 可用，而模型画的大跳常抬升 150~200px，
    # 按原样 alpha_composite 会被静默切掉头顶。这里统一按比例压到放得下为止：
    # 游戏里真正的位移由 SeedanceLocomotion.realJump 的冲量给，帧内只需「离地」观感。
    plan = []
    for fi, f in enumerate(frames):
        st = f["st"]
        # 逐帧补偿：模型偶发在单个动作里把某几帧整体放大/缩小（实测掠夺者 Hurt #4~#8 大 10~18%）。
        # 缩放基准是角色级的，救不了这种「素材内部的等比漂移」→ 只能人工给系数压回来。
        fs = float(frame_scale.get(fi, 1.0))
        if abs(fs - 1.0) > 1e-6:
            corrected += 1
        sc = scale * fs
        pad = 2
        box = (max(0, st["x0"] - pad), max(0, st["y0"] - pad),
               min(f["im"].width, st["x1"] + pad), min(f["im"].height, st["y1"] + pad))
        crop = f["im"].crop(box)
        w2 = max(1, int(round(crop.width * sc)))
        h2 = max(1, int(round(crop.height * sc)))
        # 只防物理溢出（脚底线到格顶），不再为了「统一到 target_h」按帧缩小 ——
        # 那会把举刀/腾空的那几帧单独压小，导致同一动作里忽大忽小
        if w2 > cell_w or h2 > safe_h:
            k = min(cell_w / w2, safe_h / h2)
            w2, h2 = max(1, int(w2 * k)), max(1, int(h2 * k))
            clamped += 1
        lift = max(0.0, (y1_ground - st["y1"]) * sc) if preserve_airborne else 0.0
        plan.append((st, crop, w2, h2, lift, sc))

    air_k = 1.0
    if preserve_airborne:
        max_lift = max(p[4] for p in plan)
        headroom = min(foot_line - 4 - p[3] for p in plan)
        if max_lift > 1e-6:
            if headroom < max_lift:
                air_k = max(0.0, headroom / max_lift)
            if airborne_peak is not None and airborne_peak > 0:
                air_k = min(air_k, float(airborne_peak) / max_lift)
            if air_k < 0.999:
                print("  [airborne] 抬升 %.0fpx / 格内可用 %.0fpx → 压到 %.2f（峰值 %.0fpx）"
                      % (max_lift, headroom, air_k, max_lift * air_k))

    for st, crop, w2, h2, lift, sc in plan:
        crop = crop.resize((w2, h2), Image.NEAREST)

        # ⚠️ 画布必须全透明：这里曾经写死 (0,255,0,255) 绿底，
        #    结果抠好的 alpha 被绿底整片盖死，出库 PNG 全不透明 → Unity 里一块绿方块。
        cell = Image.new("RGBA", (cell_w, cell_h), (0, 0, 0, 0))
        dx = (st["cx"] - cx_ref) * sc
        px = int(round(cell_w / 2 + dx - w2 / 2))
        py = int(round(foot_line - h2 - lift * air_k))     # ← 脚底贴 foot_line（腾空帧按压缩后的抬升上移）
        cell.alpha_composite(crop, (max(0, min(cell_w - w2, px)), max(0, py)))
        out.append(cell)
    if clamped:
        print(f"  [warn] {clamped} 帧超出格子上限被夹（举刀/腾空帧，属正常）")
    if corrected:
        print(f"  [fix] {corrected} 帧按人工系数做了等比补偿（素材内部比例漂移）")
    stat = {"ref_h_px": round(float(h_ref), 2), "scale": round(float(scale), 4),
            "target_h": int(target_h), "shared_ref": bool(ref_height)}
    return out, stat


# ---------- 拼表 ----------

def build_sheet(cells, cols):
    n = len(cells)
    rows = (n + cols - 1) // cols
    w, h = cells[0].size
    sheet = Image.new("RGBA", (cols * w, rows * h), (0, 0, 0, 0))   # 同上：透明画布，别用绿底
    for i, c in enumerate(cells):
        sheet.paste(c, ((i % cols) * w, (i // cols) * h))
    return sheet, cols, rows


def build_contact(cells, path, cols=6, scale=0.45):
    n = len(cells)
    rows = (n + cols - 1) // cols
    w, h = int(cells[0].width * scale), int(cells[0].height * scale)
    # 预览图是"给人看的"，需要深色底衬托轮廓；但必须先铺深色再 alpha 合成，
    # 不能把透明格子直接 convert("RGB")（那样透明区会变黑块，看不出边缘毛刺）
    sheet = Image.new("RGBA", (cols * w, rows * h), (26, 26, 30, 255))
    for i, c in enumerate(cells):
        cell = c.resize((w, h), Image.NEAREST)
        sheet.alpha_composite(cell, ((i % cols) * w, (i // cols) * h))
    sheet.convert("RGB").save(path)


def mirror_cells(cells):
    return [c.transpose(Image.FLIP_LEFT_RIGHT) for c in cells]


# ---------- 出库自检 ----------

def verify_keyed(*paths, kind=chroma.GREEN, min_transparent=0.05):
    """
    出库硬卡：确认幕布真的抠掉了。kind 是这条素材拍摄时用的幕色（green/blue）。
    判据（任一不满足就失败，让 batch 这条任务算 fail，别把带底色的图装进 Unity）：
      1. 透明像素占比 >= min_transparent（角色只占画幅一小块，正常 80%~92%）
      2. 四角必须全透明（角色不该顶到角落）
      3. 不透明像素里幕色残留不能高
    """
    kind = chroma.resolve(kind)
    word = chroma.SPEC[kind]["colorWord"]
    ok = True
    for p in paths:
        a = np.asarray(Image.open(p).convert("RGBA"))
        al = a[..., 3]
        transparent = float((al < 10).mean())
        h, w = al.shape
        corners = [al[2, 2], al[2, w - 3], al[h - 3, 2], al[h - 3, w - 3]]
        spill = float(chroma.spill_mask(a, kind).mean())

        msg = (f"{os.path.basename(p)} 幕={chroma.SPEC[kind]['label']} "
               f"透明={transparent:.1%} 角alpha={[int(c) for c in corners]} 残留{word}={spill:.2%}")
        if transparent < min_transparent:
            print(f"  [FATAL] {msg} → 不是透明底，幕布没抠掉")
            ok = False
        elif any(int(c) > 8 for c in corners):
            print(f"  [FATAL] {msg} → 四角不透，底图没透明")
            ok = False
        elif spill > 0.02:
            print(f"  [FATAL] {msg} → 残留{word}幕布过多")
            ok = False
        else:
            print(f"  [ok] {msg}")
    return ok


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--src", required=True)
    ap.add_argument("--outdir", required=True)
    ap.add_argument("--cell-w", type=int, default=512)
    ap.add_argument("--cell-h", type=int, default=512)
    ap.add_argument("--feet-px", type=int, default=127)
    ap.add_argument("--target-height", type=int, default=235, help="角色在单元格内的目标像素身高，与基准动作对齐")
    ap.add_argument("--ref-height", type=float, default=None,
                    help="角色级共享缩放基准（原图 bbox 高度 px）。来自同角色 Idle 动作的 build.json ref_h_px；不传则本动作自己定标 —— 那会导致不同动作之间角色大小不一致")
    ap.add_argument("--cols", type=int, default=5)
    ap.add_argument("--target-frames", type=int, default=12)
    ap.add_argument("--extract-scale", type=int, default=1)
    ap.add_argument("--drop-tail", type=float, default=0.0, help="丢弃末尾比例（AI 结尾常崩）")
    ap.add_argument("--drop-head", type=float, default=0.0)
    ap.add_argument("--frame-scale", default="",
                    help="按【取样后】索引给逐帧等比补偿，格式 4:0.908,5:0.908（缩放系数，<1=缩小）。\n"
                         "只在模型把某几帧整体画大/画小时用；正常姿势差异不要动")
    ap.add_argument("--drop-frames", default="",
                    help="剔掉【取样后】指定索引的帧，逗号分隔（0 基）。用于清掉模型画进去的飞来物、\n"
                         "换装/换体的坏帧。例：--drop-frames 3 或 3,7")
    ap.add_argument("--chroma", default=chroma.DEFAULT,
                    help="幕布颜色 green/blue。绿皮角色（哥布林/兽人/蜥蜴人）必须 blue，"
                         "否则绿幕判据会把绿皮高光一起抠掉、身上破洞")
    ap.add_argument("--keep-thin", action="store_true",
                    help="浮空类素材（热气球+细绳+吊篮等）用：跳过 2x2 opening，避免细绳被腐蚀断后"
                         "把下挂部件当噪点丢掉（投弹手 Rest 踩过，成品只剩光气球）")
    ap.add_argument("--preserve-airborne", action="store_true",
                    help="保留画面内的腾空位移（跳扑/跳跃攻击用）。默认会把每帧 bbox 底边贴到统一"
                         "脚底基线，模型画出来的离地会被拉回地面；开启后以首尾贴地帧为地面基线保留上移量")
    ap.add_argument("--airborne-peak", type=float, default=None,
                    help="配合 --preserve-airborne：把腾空抬升的峰值压到指定像素（等比压缩）。"
                         "不传则只在超出格子可用空间时自动压缩，绝不静默切头顶")
    ap.add_argument("--skip-raw", default="",
                    help="丢掉指定的**原始帧序号**（1 起，逗号分隔，支持 a-b 区间）。"
                         "用于单帧崩坏（挥砍画出刀光残影/多出一只手）——只剔那几帧再重抽，"
                         "不重拍、不烧额度。例：--skip-raw 61-64")
    ap.add_argument("--decoder", default="auto", choices=["auto", "ffmpeg", "cv2"],
                    help="抽帧解码器。auto=先 ffmpeg、失败自动切 OpenCV；cv2=直接用 OpenCV。"
                         "Dola 出的片是 HEVC(hvc1)，本机老 ffmpeg 解不了，auto 会自动兜底")
    args = ap.parse_args()

    kind = chroma.resolve(args.chroma)
    print(f"幕布：{chroma.SPEC[kind]['label']}（{chroma.SPEC[kind]['riskFor']}）")

    os.makedirs(args.outdir, exist_ok=True)
    tmp = os.path.join(args.outdir, "_raw")
    fps = ffprobe_fps(args.src)
    files = extract_all(args.src, tmp, args.extract_scale, decoder=args.decoder)
    print(f"抽帧 {len(files)} 张 @ {fps:.2f}fps")

    n0, n1 = int(len(files) * args.drop_head), int(len(files) * (1 - args.drop_tail))
    files = files[n0:max(n1, n0 + 1)]

    if args.skip_raw.strip():
        # 原始帧序号（1 起）→ 下标；用它剔掉「挥砍画出刀光」「多出一只手」这类单帧崩坏。
        # 注意剔的是**抽帧阶段**的序号，必须在 dedup/pick_even 之前动手，
        # 否则取样集整体错位、动作节奏会被改动。
        keep, drop_i = [], []
        for i, p in enumerate(files, start=1):
            keep.append((i, p))
        skip = set()
        for tok in re.split(r"[,\s]+", args.skip_raw.strip()):
            if not tok:
                continue
            if "-" in tok:
                a, b = tok.split("-", 1)
                skip.update(range(int(a), int(b) + 1))
            else:
                skip.add(int(tok))
        bad = [s for s in skip if s < 1 or s > len(files)]
        if bad:
            raise SystemExit(f"--skip-raw 越界：{bad}（本片原始帧 1~{len(files)}）")
        before = len(files)
        files = [p for i, p in keep if i not in skip]
        drop_i = sorted(skip)
        print(f"剔原始帧 {drop_i} → {before} → {len(files)} 帧（不重拍、零额度）")
        if not files:
            raise SystemExit("剔帧后一帧不剩，检查 --skip-raw")

    frames = []
    for p in files:
        im, fg = cut_bg(Image.open(p), kind, keep_thin=args.keep_thin)
        st = frame_stats(im, fg)
        if st and st["area"] > 200 * (args.extract_scale ** 2):
            frames.append(dict(path=p, im=im, fg=fg, st=st,
                               fg_key=im.info.get("fg_key", fg)))
    if not frames:
        raise SystemExit("没有可用帧（前景太小或抠像失败）")
    filled_total = sum(f["im"].info.get("filled_holes", 0) for f in frames)
    print(f"有效帧 {len(frames)}｜破洞回填 {filled_total} px"
          f"（幕色吃掉角色本体的部分已按邻近像素补回）")

    frames = dedup(frames)
    print(f"去重后 {len(frames)}")
    frames = pick_even(frames, args.target_frames)
    pick_frames = len(frames)          # 剔帧前的取样数：重切时必须原样复现这个取样集
    print(f"取样 {len(frames)}")
    dropped = []
    if args.drop_frames.strip():
        droplist = sorted({int(x) for x in re.split(r"[,\s]+", args.drop_frames.strip()) if x != ""})
        n = len(frames)
        bad = [i for i in droplist if i < 0 or i >= n]
        if bad:
            raise SystemExit(f"--drop-frames 越界：{bad}（当前取样 {n} 帧，合法索引 0~{n - 1}）")
        frames = [f for i, f in enumerate(frames) if i not in set(droplist)]
        dropped = droplist
        print(f"剔帧 {droplist} → 剩 {len(frames)} 帧")
        if not frames:
            raise SystemExit("剔帧后一帧不剩，检查 --drop-frames")

    fmap = {}
    if args.frame_scale.strip():
        for tok in re.split(r"[,\s]+", args.frame_scale.strip()):
            if not tok:
                continue
            k, v = tok.split(":")
            fmap[int(k)] = float(v)
        badk = [k for k in fmap if k < 0 or k >= len(frames)]
        if badk:
            raise SystemExit(f"--frame-scale 索引越界：{badk}（当前 {len(frames)} 帧）")
    cells, nstat = normalize(frames, args.cell_w, args.cell_h, args.feet_px, args.target_height,
                             ref_height=args.ref_height, frame_scale=fmap,
                             preserve_airborne=args.preserve_airborne,
                             airborne_peak=args.airborne_peak)
    n_cells = len(cells)
    use_cols = args.cols
    if n_cells % use_cols != 0:
        # 挑一个能整除、且离请求值最近的列数（4x4→5x3 这种）
        # 只考虑 3~12 列：质数帧数（如 Death 的 23）唯一因子是它自己，
        # 不限范围会切出 23 列的超宽表。找不到合适列数就保持原值，宁可留空也不炸表。
        cands = [c for c in range(3, 13) if n_cells % c == 0]
        if cands:
            best = min(cands, key=lambda c: (abs(c - use_cols), -c))
            print(f"  [fix] 帧数 {n_cells} 不能整除 cols={use_cols}，改用 cols={best}"
                  f"（避免精灵表留空格子 → Unity 多出空白帧）")
            use_cols = best
        else:
            print(f"  [warn] 帧数 {n_cells} 找不到 3~12 的整除列数，保持 cols={use_cols}，"
                  f"表尾会留 {use_cols * ((n_cells + use_cols - 1) // use_cols) - n_cells} 个空格子")
    sheet, cols, rows = build_sheet(cells, use_cols)
    sheet_path = os.path.join(args.outdir, "sheet_R.png")
    sheet_L_path = os.path.join(args.outdir, "sheet_L.png")
    sheet.save(sheet_path)
    build_sheet(mirror_cells(cells), use_cols)[0].save(sheet_L_path)
    build_contact(cells, os.path.join(args.outdir, "contact.png"), cols=min(use_cols, 6))

    # 出库硬卡：幕布没抠干净就别往下走（batch 会记 fail，不会装进 Unity）
    if not verify_keyed(sheet_path, sheet_L_path, kind=kind):
        raise SystemExit("[FATAL] 抠像自检未通过，产物已写出但不可用")

    # 误伤审计：幕色是不是正在吃角色本体（破洞/高危边缘）。只告警，不拦，交给人工看 contact。
    # 抽首/中/尾三帧取最坏 —— 只看第一帧会低估（动作刚起势时破洞最少）
    probe = [files[0], files[len(files) // 2], files[-1]]
    a = max((chroma.audit(np.asarray(Image.open(p).convert("RGB")), kind) for p in probe),
            key=lambda r: r["hole_ratio"] + r["risk_ratio"])
    if a["hole_ratio"] > 0.01 or a["risk_ratio"] > 0.10:
        print(f"  [warn] 幕布可能正在吃角色：身上破洞 {a['hole_ratio']:.2%}、"
              f"高危边缘 {a['risk_ratio']:.2%} → 建议改 {'蓝幕' if kind == 'green' else '绿幕'} 重拍")
    else:
        print(f"  [ok] 误伤审计 破洞={a['hole_ratio']:.2%} 高危={a['risk_ratio']:.2%}")

    fd = os.path.join(args.outdir, "frames")
    os.makedirs(fd, exist_ok=True)
    for i, c in enumerate(cells):
        c.save(os.path.join(fd, f"{i:03d}.png"))

    meta = dict(frames=len(cells), cols=cols, rows=rows,
                cell_w=args.cell_w, cell_h=args.cell_h,
                feet_px=args.feet_px, fps_in=fps,
                chroma=kind,   # ← 拍摄幕色，rekey 只认这个，别让老素材被重切成另一种幕
                ref_h_px=nstat["ref_h_px"],       # 本次定标用的原图身高，跨动作共享的依据
                scale=nstat["scale"],
                scale_shared=nstat["shared_ref"],
                pick_frames=pick_frames,
                dropped_frames=dropped,
                frame_scale={str(k): v for k, v in sorted(fmap.items())} if fmap else {},
                src=os.path.abspath(args.src).replace("\\", "/"))
    json.dump(meta, open(os.path.join(args.outdir, "build.json"), "w", encoding="utf-8"),
              ensure_ascii=False, indent=1)
    print(f"OK -> {sheet.size}  {cols}x{rows}  {len(cells)} 帧")


if __name__ == "__main__":
    main()
