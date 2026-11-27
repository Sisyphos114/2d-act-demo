#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
史莱姆动作贴图「统一到 Idle 基准」调色。

问题（2026-11-27 用户报）：Idle 用的是手绘素材，深蓝紫、只有 201 种颜色、
大片硬色块；补拍的 Walk / Attack / AttackHop / Hurt / Death 是 AI 视频抽帧，
缩小 + 视频压缩后变成 4 万种颜色的渐变，整体发灰发白、表面还有斜纹噪点。
两套贴图在游戏里切换时颜色和清晰度一眼就能看出不是一套素材。

做法（三步，全部以 Idle 为基准）：
  1. 色彩统计匹配：把每个动作的 RGB 均值/标准差对齐 Idle
     （等价于去掉 AI 出片自带的灰雾，把色偏拉回蓝紫）。
  2. 3x3 中值滤波：去掉视频压缩留下的孤立脏点，硬边保持不变。
  3. 色阶收敛：先每通道量化到 8 级，再把每个颜色最近邻映射到 **Idle 的 201 色调色板**
     → 输出色阶与 Idle 完全同源（实测 199 色），渐变色块化，清晰度和 Idle 一致。
     距离超过 --dist 的颜色保留原样，避免把绿芽之类 Idle 没有的部件强行拉成蓝色。

用法：
  python Tools/pipeline/slime_regrade.py              # 处理全部 5 个动作
  python Tools/pipeline/slime_regrade.py --dry-run    # 只出预览图，不覆盖
  python Tools/pipeline/slime_regrade.py --dist 40    # 调色板映射上限（默认 50）

原图备份为 <原名>.png.bak（Unity 不会把它当贴图导入）。
处理完在 Unity 里 reimport 即可，meta 里的 spriteRect 不变，prefab 引用不用改。
"""
import argparse
import math
import os
import shutil
import struct
import sys
import zlib

ROOT = "Assets/Art/Enemy/史莱姆"
IDLE_PNG = ROOT + "/Idle/spritesheet_1.png"
ACTIONS = ["Walk", "Attack", "AttackHop", "Hurt", "Death"]
SHEET = "sheet_R.png"          # Unity 只切这张（SlimeActionSetup / SlimeHopSetup 都是它）


# ---------------------------------------------------------------- PNG 读写
def load_png(path):
    data = open(path, "rb").read()
    assert data[:8] == b"\x89PNG\r\n\x1a\n", path
    pos, idat = 8, b""
    w = h = bit = ctype = None
    while pos < len(data):
        ln = struct.unpack(">I", data[pos:pos + 4])[0]
        typ = data[pos + 4:pos + 8]
        chunk = data[pos + 8:pos + 8 + ln]
        if typ == b"IHDR":
            w, h, bit, ctype, comp, filt, inter = struct.unpack(">IIBBBBB", chunk)
        elif typ == b"IDAT":
            idat += chunk
        elif typ == b"IEND":
            break
        pos += 12 + ln
    raw = zlib.decompress(idat)
    ch = {0: 1, 2: 3, 4: 2, 6: 4}[ctype]
    bpp = ch * bit // 8
    stride = w * bpp
    out = bytearray(w * h * bpp)
    prev = bytearray(stride)
    p = 0
    for y in range(h):
        f = raw[p]; p += 1
        line = bytearray(raw[p:p + stride]); p += stride
        if f == 1:
            for i in range(bpp, stride):
                line[i] = (line[i] + line[i - bpp]) & 255
        elif f == 2:
            for i in range(stride):
                line[i] = (line[i] + prev[i]) & 255
        elif f == 3:
            for i in range(stride):
                a = line[i - bpp] if i >= bpp else 0
                line[i] = (line[i] + ((a + prev[i]) >> 1)) & 255
        elif f == 4:
            for i in range(stride):
                a = line[i - bpp] if i >= bpp else 0
                b = prev[i]
                c = prev[i - bpp] if i >= bpp else 0
                pa, pb, pc = abs(b - c), abs(a - c), abs(a + b - 2 * c)
                pr = a if (pa <= pb and pa <= pc) else (b if pb <= pc else c)
                line[i] = (line[i] + pr) & 255
        out[y * stride:(y + 1) * stride] = line
        prev = line
    return w, h, ch, out


def save_png(path, w, h, rgba):
    stride = w * 4
    raw = bytearray()
    for y in range(h):
        raw.append(0)
        raw += rgba[y * stride:(y + 1) * stride]

    def chunk(typ, data):
        c = struct.pack(">I", len(data)) + typ + data
        return c + struct.pack(">I", zlib.crc32(typ + data) & 0xFFFFFFFF)

    png = b"\x89PNG\r\n\x1a\n"
    png += chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, 6, 0, 0, 0))
    png += chunk(b"IDAT", zlib.compress(bytes(raw), 9))
    png += chunk(b"IEND", b"")
    open(path, "wb").write(png)


# ---------------------------------------------------------------- 图像处理
def stats(px, ch, alpha_min=200):
    n = 0
    s = [0.0, 0.0, 0.0]
    ss = [0.0, 0.0, 0.0]
    total = len(px) // ch
    for i in range(total):
        b = i * ch
        if px[b + 3] <= alpha_min:
            continue
        for k in range(3):
            v = px[b + k]
            s[k] += v
            ss[k] += v * v
        n += 1
    if n == 0:
        return [0.0, 0.0, 0.0], [1.0, 1.0, 1.0]
    mean = [s[k] / n for k in range(3)]
    std = [math.sqrt(max(0.0, ss[k] / n - mean[k] * mean[k])) for k in range(3)]
    return mean, std


def color_match(px, ch, tgt_mean, tgt_std, src_mean, src_std, strength=1.0):
    out = bytearray(px)
    gain, off = [], []
    for k in range(3):
        g = 1.0 + (tgt_std[k] / max(1e-6, src_std[k]) - 1.0) * strength
        gain.append(g)
        off.append(tgt_mean[k] - src_mean[k] * g)
    for i in range(len(px) // ch):
        b = i * ch
        if px[b + 3] == 0:
            continue
        for k in range(3):
            v = int(round(px[b + k] * gain[k] + off[k]))
            out[b + k] = 0 if v < 0 else (255 if v > 255 else v)
    return out


def median3(px, ch, w, h):
    """3x3 中值，只算 alpha>0 的像素，透明邻居跳过（不会把边缘往里啃）。"""
    out = bytearray(px)
    for y in range(h):
        row = y * w
        for x in range(w):
            b = (row + x) * ch
            if px[b + 3] == 0:
                continue
            y0, y1 = (y - 1 if y > 0 else 0), (y + 1 if y < h - 1 else h - 1)
            x0, x1 = (x - 1 if x > 0 else 0), (x + 1 if x < w - 1 else w - 1)
            for k in range(3):
                vals = []
                for yy in range(y0, y1 + 1):
                    base = yy * w
                    for xx in range(x0, x1 + 1):
                        bb = (base + xx) * ch
                        if px[bb + 3]:
                            vals.append(px[bb + k])
                if vals:
                    vals.sort()
                    out[b + k] = vals[len(vals) // 2]
    return out


def quantize(px, ch, step):
    lut = [min(255, int(round(v / float(step))) * step) for v in range(256)]
    out = bytearray(px)
    for i in range(len(px) // ch):
        b = i * ch
        if px[b + 3] == 0:
            continue
        out[b] = lut[px[b]]
        out[b + 1] = lut[px[b + 1]]
        out[b + 2] = lut[px[b + 2]]
    return out


def palette_of(px, ch, alpha_min=200):
    d = {}
    for i in range(len(px) // ch):
        b = i * ch
        if px[b + 3] <= alpha_min:
            continue
        k = (px[b], px[b + 1], px[b + 2])
        d[k] = d.get(k, 0) + 1
    return list(d.keys())


def palmap(px, ch, palette, max_dist):
    cache = {}
    out = bytearray(px)
    hit = miss = 0
    md2 = max_dist * max_dist
    for i in range(len(px) // ch):
        b = i * ch
        if px[b + 3] == 0:
            continue
        k = (px[b], px[b + 1], px[b + 2])
        r = cache.get(k)
        if r is None:
            best, bd = k, md2
            found = False
            for p in palette:
                d = (p[0] - k[0]) ** 2 + (p[1] - k[1]) ** 2 + (p[2] - k[2]) ** 2
                if d <= bd:
                    bd = d
                    best = p
                    found = True
            r = best if found else k
            cache[k] = r
            if found:
                hit += 1
            else:
                miss += 1
        out[b] = r[0]
        out[b + 1] = r[1]
        out[b + 2] = r[2]
    return out, hit, miss


def count_uniq(px, ch):
    s = set()
    for i in range(len(px) // ch):
        b = i * ch
        if px[b + 3] > 200:
            s.add((px[b], px[b + 1], px[b + 2]))
    return len(s)


# ---------------------------------------------------------------- 主流程
def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--dist", type=float, default=50.0, help="调色板映射最大距离，超过则保留原色")
    ap.add_argument("--quant", type=int, default=8, help="映射前的每通道量化步长")
    ap.add_argument("--dry-run", action="store_true")
    ap.add_argument("--no-backup", action="store_true")
    args = ap.parse_args()

    if not os.path.exists(IDLE_PNG):
        sys.exit("找不到 Idle 基准图：" + IDLE_PNG)

    iw, ih, ich, ipx = load_png(IDLE_PNG)
    tgt_mean, tgt_std = stats(ipx, ich)
    palette = palette_of(ipx, ich)
    print("Idle 基准 %dx%d  均值 %s  唯一色 %d" % (
        iw, ih, [round(v, 1) for v in tgt_mean], len(palette)))

    for act in ACTIONS:
        png = "%s/%s/%s" % (ROOT, act, SHEET)
        if not os.path.exists(png):
            print("跳过 %-10s 缺文件 %s" % (act, png))
            continue
        w, h, ch, px = load_png(png)
        src_mean, src_std = stats(px, ch)
        before = count_uniq(px, ch)

        matched = color_match(px, ch, tgt_mean, tgt_std, src_mean, src_std)
        den = median3(matched, ch, w, h)
        q = quantize(den, ch, args.quant)
        out, hit, miss = palmap(q, ch, palette, args.dist)
        after = count_uniq(out, ch)
        d0 = [round(src_mean[k] - tgt_mean[k], 1) for k in range(3)]

        print("%-10s %dx%d  原均值偏移 %s  唯一色 %d -> %d  (映射 %d / 保留 %d)" % (
            act, w, h, d0, before, after, hit, miss))

        if args.dry_run:
            dst = "Screenshots/_regrade_%s.png" % act
            if os.path.isdir("Screenshots"):
                save_png(dst, w, h, out)
                print("           预览 -> " + dst)
            continue

        if not args.no_backup and not os.path.exists(png + ".bak"):
            shutil.copy2(png, png + ".bak")
        save_png(png, w, h, out)
        print("           已写回 " + png)

    print("\n完成。回 Unity 执行 Assets > Refresh（或重跑菜单 9）即可看到效果。")


if __name__ == "__main__":
    main()
