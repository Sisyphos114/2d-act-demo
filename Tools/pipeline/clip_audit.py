#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
clip_audit.py —— 精灵动作片「甲体完整性」复核（纯 Python，无 PIL / numpy）

用途：机甲这类「本体部件清单必须逐帧不变」的角色，出片后用本脚本判 fail，
     把「突然多出来的东西」用可复现的指标抓出来，而不是一帧帧肉眼看。

检查项
  1) 缩放漂移  per-frame 可见高度 / 基准高度 —— 模型中途推近/拉远、角色变大变小
  2) 脚底漂移  每帧最低可见 y —— 机体上下浮
  3) 越界侵占  超出「基准帧 bbox 右缘 + margin」的不透明像素 —— 飞出物 / 前方漂浮物
  4) 越界侵占  超出「基准帧 bbox 上缘 - margin」的像素 —— 头顶多出的部件
  5) 异物色相  高饱和高亮像素按色相分桶，落在 --allow-hue 之外的面积占比
  6) 新增连通块  与基准帧轮廓做差分，报告中段新增的孤立块（碎片 / 弹体）

用法
  python Tools/pipeline/clip_audit.py --clip Enemy/_outbox/机甲/MissileFire
  python Tools/pipeline/clip_audit.py --clip ... --allow-hue 170-200,345-15
  python Tools/pipeline/clip_audit.py --clip ... --mask Enemy/_outbox/机甲/MissileFire/_audit.png
退出码：0 = PASS / 1 = FAIL（便于批处理闸门）
"""
import argparse
import os
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', 'Screenshots'))
from pnglib import load_png, save_png, scale_nn  # noqa: E402

ALPHA_ON = 128
SAT_MIN = 0.32
VAL_MIN = 0.34
HUE_BINS = 12          # 每 30° 一桶


def load_rgba(path):
    w, h, ch, px = load_png(path)
    if ch == 4:
        return w, h, px
    out = bytearray(w * h * 4)
    for i in range(w * h):
        src = i * ch
        out[i * 4 + 0] = px[src]
        out[i * 4 + 1] = px[src + 1] if ch >= 3 else px[src]
        out[i * 4 + 2] = px[src + 2] if ch >= 3 else px[src]
        out[i * 4 + 3] = 255
    return w, h, bytes(out)


def bbox(w, h, px):
    x0, y0, x1, y1 = w, h, -1, -1
    for y in range(h):
        base = y * w * 4
        for x in range(w):
            if px[base + x * 4 + 3] >= ALPHA_ON:
                if x < x0: x0 = x
                if x > x1: x1 = x
                if y < y0: y0 = y
                if y > y1: y1 = y
    if x1 < 0:
        return None
    return x0, y0, x1, y1


def robust_height(w, h, px, lo=0.08, hi=0.92):
    """按行统计不透明像素，取 [lo, hi] 分位处的 y 作为「可靠高度」。
    细长的刀锋、天线举过头顶只占少量像素，会被分位裁掉；
    真正的「角色变大」（模型推近镜头）会让整片像素一起缩放，比值依然抓得住。"""
    rows = []
    for y in range(h):
        base = y * w * 4
        c = 0
        for x in range(w):
            if px[base + x * 4 + 3] >= ALPHA_ON:
                c += 1
        if c:
            rows.append((y, c))
    if not rows:
        return 0, 0, 0
    total = sum(c for _, c in rows)
    acc = 0
    y0 = rows[0][0]
    y1 = rows[-1][0]
    got0 = got1 = False
    for y, c in rows:
        acc += c
        if not got0 and acc >= total * lo:
            y0 = y
            got0 = True
        if not got1 and acc >= total * hi:
            y1 = y
            got1 = True
            break
    return y1 - y0 + 1, y0, y1


def components(w, h, px, min_area=110):
    """4 连通块（alpha>=ALPHA_ON），按面积降序返回 (area, x0, y0, x1, y1)。
    面积 < min_area 的碎点直接丢弃（像素噪点）。"""
    seen = bytearray(w * h)
    out = []
    for sy in range(h):
        for sx in range(w):
            si = sy * w + sx
            if seen[si] or px[si * 4 + 3] < ALPHA_ON:
                continue
            stack = [(sx, sy)]
            seen[si] = 1
            area = 0
            x0 = x1 = sx
            y0 = y1 = sy
            while stack:
                cx, cy = stack.pop()
                area += 1
                if cx < x0: x0 = cx
                if cx > x1: x1 = cx
                if cy < y0: y0 = cy
                if cy > y1: y1 = cy
                for nx, ny in ((cx - 1, cy), (cx + 1, cy), (cx, cy - 1), (cx, cy + 1)):
                    if nx < 0 or ny < 0 or nx >= w or ny >= h:
                        continue
                    ni = ny * w + nx
                    if seen[ni] or px[ni * 4 + 3] < ALPHA_ON:
                        continue
                    seen[ni] = 1
                    stack.append((nx, ny))
            if area >= min_area:
                out.append((area, x0, y0, x1, y1))
    out.sort(key=lambda c: -c[0])
    return out


def hsv_parts(r, g, b):
    """返回 (hue 0~360, sat 0~1, val 0~1)；低饱和/低亮度时 hue 返回 -1。"""
    mx = max(r, g, b); mn = min(r, g, b)
    v = mx / 255.0
    s = 0.0 if mx == 0 else (mx - mn) / mx
    if s < SAT_MIN or v < VAL_MIN:
        return -1.0, s, v
    d = mx - mn
    if d == 0:
        return -1.0, s, v
    if mx == r:
        hu = (60.0 * ((g - b) / d)) % 360.0
    elif mx == g:
        hu = 60.0 * ((b - r) / d) + 120.0
    else:
        hu = 60.0 * ((r - g) / d) + 240.0
    return hu, s, v


def hsv_bucket(r, g, b):
    hu, s, v = hsv_parts(r, g, b)
    if hu < 0:
        return -1
    return int(hu // (360 // HUE_BINS)) % HUE_BINS


def hue_in_allow(hue, allow):
    """hue 是精确色相（0~360）。区间可以跨 0°，如 335-25。

    之前按 30° 分桶的中心判，白名单给 140-250 时 240-270 这一桶的中心是 255，
    光刃深蓝段（约 245~255）会被误判成「蓝幕残留」——粒度太粗，改成按像素实际色相判。
    """
    if hue < 0:
        return True
    for lo, hi in allow:
        if lo <= hi:
            if lo <= hue <= hi:
                return True
        else:                      # 跨 0°
            if hue >= lo or hue <= hi:
                return True
    return False


def parse_allow(s):
    out = []
    if not s:
        return out
    for part in s.split(','):
        part = part.strip()
        if not part:
            continue
        lo, hi = part.split('-')
        out.append((int(lo), int(hi)))
    return out


def audit(clip_dir, allow, margin, mask_out=None, k=2, allow_components=3):
    fdir = os.path.join(clip_dir, 'frames')
    if not os.path.isdir(fdir):
        print('!! no frames/ in %s' % clip_dir)
        return 2
    names = sorted(n for n in os.listdir(fdir) if n.lower().endswith('.png'))
    if not names:
        print('!! frames/ empty')
        return 2

    frames = []
    for n in names:
        w, h, px = load_rgba(os.path.join(fdir, n))
        bb = bbox(w, h, px)
        frames.append((n, w, h, px, bb))

    base = frames[0]
    if base[4] is None:
        print('!! frame0 全透明')
        return 2
    bx0, by0, bx1, by1 = base[4]
    bw = bx1 - bx0 + 1
    bh = by1 - by0 + 1

    print('clip = %s   frames = %d   base bbox = (%d,%d)-(%d,%d)  %dx%d'
          % (os.path.basename(clip_dir.rstrip('\\/')), len(frames), bx0, by0, bx1, by1, bw, bh))
    rh_base, _, _ = robust_height(base[1], base[2], base[3])
    _bpx = base[3]
    base_area = sum(1 for i in range(0, base[1] * base[2] * 4, 4) if _bpx[i + 3] >= ALPHA_ON)
    print('  基准可靠高度 = %d px（去掉头尾 8%% 的细长突起）' % rh_base)
    print('%-10s %5s %5s %6s %6s %7s %7s  %-5s %6s %s'
          % ('frame', 'h', 'w', 'h/base', 'feetY', 'overR', 'overT', 'comp', 'badHue',
             'saturated-hue(area%)'))

    h_ratios, feet_drift = [], []
    bad = []
    panels = []

    for idx, (n, w, h, px, bb) in enumerate(frames):
        if bb is None:
            print('%-10s  <empty>' % n)
            bad.append('%s 空白帧' % n)
            continue
        x0, y0, x1, y1 = bb
        fh = y1 - y0 + 1
        fw = x1 - x0 + 1
        hr = fh / float(bh)
        rh, _, _ = robust_height(w, h, px)
        hr_robust = rh / float(rh_base) if rh_base else hr
        # 面积比开根号 = 线性尺度比。真正的「模型推近镜头」会让 k² 整体放大，
        # 而「举刀过头顶 / 下蹲」只改变轮廓形状，面积变化远小于 k²。
        _area = 0
        for _i in range(3, w * h * 4, 4):
            if px[_i] >= ALPHA_ON:
                _area += 1
        area_ratio = (_area / float(base_area)) if base_area else 1.0
        hr_area = area_ratio ** 0.5
        h_ratios.append(hr_area)
        feet_drift.append(y1 - by1)

        # 越界：基准右缘 + margin 之外 / 基准上缘 - margin 之上
        right_lim = bx1 + margin
        top_lim = by0 - margin
        overR = overT = 0
        hue_area = [0] * HUE_BINS
        bad_hue_hist = [0] * HUE_BINS
        bad_hue_px = 0
        total_on = 0
        total_on_pre = sum(1 for i in range(0, w * h * 4, 4) if px[i + 3] >= ALPHA_ON)
        flag = bytearray(w * h)      # 1 = 可疑，用于出 mask
        for y in range(h):
            base_i = y * w * 4
            for x in range(w):
                i = base_i + x * 4
                if px[i + 3] < ALPHA_ON:
                    continue
                total_on += 1
                if x > right_lim:
                    overR += 1
                    flag[y * w + x] = 1
                if y < top_lim:
                    overT += 1
                    flag[y * w + x] = 1
                hu, _sat, _val = hsv_parts(px[i], px[i + 1], px[i + 2])
                if hu >= 0:
                    hue_area[int(hu // (360 // HUE_BINS)) % HUE_BINS] += 1
                    if not hue_in_allow(hu, allow):
                        bad_hue_px += 1
                        bad_hue_hist[int(hu // (360 // HUE_BINS)) % HUE_BINS] += 1
                        flag[y * w + x] = 1

        overR_pct = 100.0 * overR / max(1, total_on)
        overT_pct = 100.0 * overT / max(1, total_on)
        hue_txt = ' '.join('%d:%02d' % (b * 30, 100 * hue_area[b] // max(1, total_on))
                           for b in range(HUE_BINS) if hue_area[b] > 0)
        bad_pct = 100.0 * bad_hue_px / max(1, total_on)

        # 连通块：本体 + 允许的浮空件（如背后两片光刃）；多出来的孤立块 = 碎片/弹体
        #   · 超量块  -> 直接判 fail
        #   · 紧凑块  -> 「长宽比 < 2.2 且面积小」的孤立块。光刃是细长形（长宽比大），
        #               碎片/弹体/多出的装甲块是紧凑形，用形状把两者分开，不必逐角色配数量
        comps = components(w, h, px)
        extra = comps[allow_components:]
        compact = []
        for c in comps[1:allow_components]:
            ca, cx0, cy0, cx1, cy1 = c
            cw = cx1 - cx0 + 1
            chh = cy1 - cy0 + 1
            aspect = max(cw, chh) / float(max(1, min(cw, chh)))
            if aspect < 2.2 and 110 <= ca < 0.08 * total_on:
                compact.append(c)
        for (ca, cx0, cy0, cx1, cy1) in extra + compact:
            for yy in range(cy0, cy1 + 1):
                for xx in range(cx0, cx1 + 1):
                    flag[yy * w + xx] = 1
        comp_txt = '%d块' % len(comps)
        print('%-10s %5d %5d %6.2f %6d %6.1f%% %6.1f%%  %-5s %5.2f%%  %s'
              % (n, fh, fw, hr, y1, overR_pct, overT_pct, comp_txt, bad_pct, hue_txt or '-'))

        # 缩放判据用「可靠高度」（剔掉举过头的刀锋/天线），阈值 0.18：
        # 下蹲、伸展肢体都会合法地改变 10%~15%，真正的「模型推近镜头」是整片像素一起放大。
        # 真缩放会让「包围盒」和「可靠高度」一起变；姿态（举刀过头顶 / 下蹲 / 抬膝）
        # 只会让其中一个变、另一个反向或不动。要求两个指标同时超限才判废。
        if abs(hr - 1.0) > 0.20 and abs(hr_robust - 1.0) > 0.20:
            bad.append('%s 疑似缩放 %.2fx/%.2fx（包围盒/可靠高度同时超限）'
                       % (n, hr, hr_robust))
        # 越界只做「提示」不进判废：踢腿 / 劈斩 / 跳跃都会让肢体合法地伸到基准包围盒之外，
        # 按像素占比判会把正常的攻击动作全判死（机甲 Knee 实测 9.9% 全是伸出去的膝盖）。
        # 真正抓「多出来的东西」靠下面的紧凑连通块 + 白名单外色相。
        if bad_pct >= 0.30:
            top = sorted(range(HUE_BINS), key=lambda b: -bad_hue_hist[b])[:2]
            where = ' '.join('%d°:%.2f%%' % (b * 30, 100.0 * bad_hue_hist[b] / max(1, total_on))
                             for b in top if bad_hue_hist[b] > 0)
            bad.append('%s 白名单外色相 %.2f%%（%s）' % (n, bad_pct, where))
        for (ca, cx0, cy0, cx1, cy1) in extra:
            bad.append('%s 多出孤立块 %dpx @(%d,%d)-(%d,%d)%s'
                       % (n, ca, cx0, cy0, cx1, cy1,
                          '（另一颗头/外来物）' if ca > 0.12 * total_on else ''))
        for (ca, cx0, cy0, cx1, cy1) in compact:
            bad.append('%s 紧凑漂浮块 %dpx @(%d,%d)-(%d,%d)（碎片/弹体/多出装甲）'
                       % (n, ca, cx0, cy0, cx1, cy1))

        if mask_out:
            panels.append((w, h, px, flag))

    if h_ratios:
        print('\n线性尺度  min %.2fx  max %.2fx  极差 %.2fx   |   脚底漂移  min %+d  max %+d px'
              % (min(h_ratios), max(h_ratios), max(h_ratios) - min(h_ratios),
                 min(feet_drift), max(feet_drift)))

    if mask_out and panels:
        paint_mask(panels, mask_out, k)

    if bad:
        print('\n判定：FAIL（%d 条）' % len(bad))
        for b in bad[:40]:
            print('  - ' + b)
        if len(bad) > 40:
            print('  ... 其余 %d 条省略' % (len(bad) - 40))
        return 1
    print('\n判定：PASS')
    return 0


def paint_mask(panels, out_path, k):
    """把可疑像素涂成品红，拼成横向条带"""
    gap = 6
    W = sum(p[0] for p in panels) * k + gap * (len(panels) + 1)
    H = max(p[1] for p in panels) * k + gap * 2
    canvas = bytearray(W * H * 4)
    for i in range(W * H):
        canvas[i * 4 + 0] = 32
        canvas[i * 4 + 1] = 32
        canvas[i * 4 + 2] = 38
        canvas[i * 4 + 3] = 255
    xoff = gap
    for (w, h, px, flag) in panels:
        for y in range(h * k):
            sy = y // k
            for x in range(w * k):
                sx = x // k
                si = sy * w * 4 + sx * 4
                a = px[si + 3]
                ti = (gap + y) * W + xoff + x
                if a < 24:
                    continue
                if flag[sy * w + sx]:
                    canvas[ti * 4 + 0] = 255
                    canvas[ti * 4 + 1] = 0
                    canvas[ti * 4 + 2] = 200
                else:
                    af = a / 255.0
                    canvas[ti * 4 + 0] = int(px[si] * af + 32 * (1 - af))
                    canvas[ti * 4 + 1] = int(px[si + 1] * af + 32 * (1 - af))
                    canvas[ti * 4 + 2] = int(px[si + 2] * af + 38 * (1 - af))
                canvas[ti * 4 + 3] = 255
        xoff += w * k + gap
    save_png(out_path, W, H, bytes(canvas))
    print('mask -> %s  (%dx%d)' % (out_path, W, H))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--clip', required=True, help='动作目录（内含 frames/）')
    ap.add_argument('--allow-hue', default='145-205,335-25',
                    help='允许的高饱和色相区间，逗号分隔；默认青蓝光刃（含抗锯齿边缘）+ 红色传感器')
    ap.add_argument('--margin', type=int, default=18, help='容差像素（默认 18）')
    ap.add_argument('--mask', default=None, help='输出可疑像素标记图')
    ap.add_argument('--allow-components', type=int, default=3,
                    help='允许的孤立块数量（机体 + 背后光刃等）；默认 3')
    ap.add_argument('--k', type=int, default=2, help='mask 放大倍数')
    a = ap.parse_args()
    sys.exit(audit(a.clip, parse_allow(a.allow_hue), a.margin, a.mask, a.k,
                   a.allow_components))


if __name__ == '__main__':
    main()
