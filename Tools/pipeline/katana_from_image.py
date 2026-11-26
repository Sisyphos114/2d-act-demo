# -*- coding: utf-8 -*-
"""把豆包出的「品红底武士刀照片级图」转成 512 格精灵件，并与角色帧合成预览。

关键点（与 make_katana.py 的「同格画布」约定一致）：
  * 输出 512×512、pivot(0.5,0.5)、PPU 128 —— 和角色帧切片完全相同，
    Unity 里子节点 localPosition=(0,0,0) 即精确贴合，flipX 绕同一竖轴镜像；
  * 只做「抠底 → 摆正 → 缩放到目标长度 → 把鐔对齐到锚点」四件事，
    角度与长度都是参数，方便对着角色试。

用法：
  python katana_from_image.py --src 刀参考/out_v1.png --out /tmp/k.png \
      --angle 19 --length 160 --anchor 302,280 --preview 帧.png [--mirror]
"""
import argparse
import math
import os

import cv2
import numpy as np

CELL = 512


def imread(p):
    with open(p, "rb") as f:
        return cv2.imdecode(np.frombuffer(f.read(), np.uint8), cv2.IMREAD_UNCHANGED)


def imwrite(p, im):
    d = os.path.dirname(os.path.abspath(p))
    if d:
        os.makedirs(d, exist_ok=True)
    open(p, "wb").write(cv2.imencode(".png", im)[1].tobytes())


def key_magenta(img):
    """背景抠像：豆包出的「品红底」实际不是纯 #FF00FF，先从四角采样真实底色再按色距抠。"""
    h, w = img.shape[:2]
    corners = np.concatenate([
        img[0:24, 0:24].reshape(-1, 3), img[0:24, w - 24:w].reshape(-1, 3),
        img[h - 24:h, 0:24].reshape(-1, 3), img[h - 24:h, w - 24:w].reshape(-1, 3)])
    bg = np.median(corners, axis=0)
    diff = img[:, :, :3].astype(int) - bg[None, None, :]
    dist = np.sqrt((diff ** 2).sum(2))
    alpha = np.clip((dist - 22) / 40.0, 0, 1)
    fg = dist > 45
    out = np.dstack([img[:, :, :3], (alpha * 255).astype(np.uint8)])
    return out, fg, bg


def drop_watermark(fg):
    """擦掉右下角的「豆包 AI 生成」：那里是孤立的亮块，不与刀连通。"""
    n, lab, st, _ = cv2.connectedComponentsWithStats(fg.astype(np.uint8), 8)
    if n <= 1:
        return fg
    area = st[1:, cv2.CC_STAT_AREA]
    keep = 1 + int(np.argmax(area))
    return lab == keep


def drop_sageo(bgra, fg):
    """抠掉绿色下げ緒（挂绳）。

    源图里绳是饱和绿，刀本身没有绿色，所以按色相就能摘净。麻烦的是绳跨在鞘身上：
    落在鞘内的部分必须补成鞘色（否则鞘上出现透明洞），垂在鞘外的部分直接删。
    判据用「刀主体的形态学闭运算」——闭完之后鞘身连成一整条，绳的内段落在里面、外段落在外面。
    """
    b, g, r = bgra[:, :, 0].astype(int), bgra[:, :, 1].astype(int), bgra[:, :, 2].astype(int)
    # 下げ緒是黄绿色，深色阴影 BGR 会掉到 (33,45,19)，RGB 阈值 g>45 恰好把它漏掉。
    # 改用 HSV 色相判定：H∈[35,90] & S>40 & V>25 能一网打尽亮部和暗部。
    # 品红底(H≈150)、白柄(S≈0)、金鐔(H≈15)、黑鞘(S<40) 都不会命中。
    hsv = cv2.cvtColor(bgra[:, :, :3], cv2.COLOR_BGR2HSV)
    green = fg & (hsv[:, :, 0] >= 35) & (hsv[:, :, 0] <= 90) & (hsv[:, :, 1] > 40) & (hsv[:, :, 2] > 25)
    if green.sum() < 300:
        return bgra, fg
    body = (fg & ~green).astype(np.uint8)
    n, lab, st, _ = cv2.connectedComponentsWithStats(body, 8)
    if n <= 1:
        return bgra, fg
    main = lab == (1 + int(np.argmax(st[1:, cv2.CC_STAT_AREA])))
    k = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (95, 95))
    closed = cv2.morphologyEx(main.astype(np.uint8), cv2.MORPH_CLOSE, k) > 0
    # 绳在鞘上的缠绕段离主体近 → 归 inside 补成鞘色；垂下来的尾段离主体远 → 归 outside 直接删
    inside = green & (cv2.dilate(main.astype(np.uint8), cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (13, 13))) > 0)
    outside = green & ~inside

    rgb = bgra[:, :, :3].copy()
    if inside.sum() > 0:
        filled = cv2.inpaint(rgb, (inside.astype(np.uint8) * 255), 7, cv2.INPAINT_TELEA)
        rgb[inside] = filled[inside]
    a = bgra[:, :, 3].copy()
    a[inside] = 255
    a[outside] = 0
    fg2 = main | inside
    out = np.dstack([rgb, a])
    out[~fg2] = 0
    print("  抠下げ緒：鞘内补 %d px，外侧删 %d px" % (int(inside.sum()), int(outside.sum())))
    return out, fg2


def pca_axis(fg):
    ys, xs = np.where(fg)
    pts = np.stack([xs, ys], 1).astype(np.float64)
    c = pts.mean(0)
    p = pts - c
    cov = np.cov(p.T)
    w, v = np.linalg.eigh(cov)
    ax = v[:, int(np.argmax(w))]
    if ax[0] < 0:
        ax = -ax
    return c, ax, pts


def hilt_is_at_neg(pts, c, ax, bgr, xs, ys):
    """柄那端白色菱形多 → 用亮度判断哪头是柄。"""
    t = (pts - c) @ ax
    lo, hi = t.min(), t.max()
    lum = bgr[ys, xs].astype(int).sum(1)
    bright = lum > 3 * 165
    span = hi - lo
    m_lo = bright[t < lo + span * 0.12]
    m_hi = bright[t > hi - span * 0.12]
    return m_lo.sum() > m_hi.sum()


def find_tsuba(bgra):
    """黄铜色护手：偏金、比鞘亮、偏红黄。"""
    b, g, r = bgra[:, :, 0].astype(int), bgra[:, :, 1].astype(int), bgra[:, :, 2].astype(int)
    a = bgra[:, :, 3] > 100
    gold = a & (r > 110) & (g > 75) & (r - b > 45) & (g - b > 15)
    if gold.sum() < 40:
        return None
    ys, xs = np.where(gold)
    return np.array([xs.mean(), ys.mean()])


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--src", required=True)
    ap.add_argument("--out", required=True)
    ap.add_argument("--angle", type=float, default=19.0, help="柄指向的上扬角（度），与 make_katana 同口径")
    ap.add_argument("--length", type=float, default=160.0, help="整把刀在 512 格里的总长 px")
    ap.add_argument("--thick", type=float, default=1.35, help="垂直方向加厚倍数（120px 尺度下几何厚度读不出来）")
    ap.add_argument("--anchor", default="302,280", help="鐔中心目标坐标")
    ap.add_argument("--mirror", action="store_true", help="水平镜像（柄换到另一侧）")
    ap.add_argument("--axis-flip", action="store_true",
                    help="沿刀轴镜像（把鞘的反り/刃口翻到另一侧；柄与鞘的左右关系不变）")
    ap.add_argument("--drop-sageo", action="store_true",
                    help="抠掉绿色下げ緒（翻面后会悬在鞘上方，碍眼）")
    ap.add_argument("--preview", default="", help="合成预览用的角色帧，逗号分隔")
    ap.add_argument("--zoom", type=float, default=0.0)
    a = ap.parse_args()

    src = imread(a.src)[:, :, :3]
    if a.mirror:
        src = src[:, ::-1]
    bgra, fg, bg = key_magenta(src)
    fg = drop_watermark(fg)
    if a.drop_sageo:
        bgra, fg = drop_sageo(bgra, fg)
    bgra[~fg] = 0
    print("底色采样", bg.round(0))

    c, ax, pts = pca_axis(fg)
    ys0, xs0 = np.where(fg)
    if hilt_is_at_neg(pts, c, ax, src, xs0, ys0):
        ax = -ax
    # 目标方向（图像坐标，y 向下）：柄朝右上 = (cos a, -sin a)
    ang = math.radians(a.angle)
    u = np.array([math.cos(ang), -math.sin(ang)])      # 轴
    v = np.array([-u[1], u[0]])                        # 垂线
    # 图像坐标 y 向下，getRotationMatrix2D 正角 = 逆时针（把 (1,0) 映到 (cos,-sin)），
    # 所以算「数学角」必须用 atan2(-y, x)，否则整把刀会朝下斜（踩过：出片 -28° 而非 +19°）
    theta = math.degrees(math.atan2(-u[1], u[0]) - math.atan2(-ax[1], ax[0]))

    h, w = bgra.shape[:2]
    R = cv2.getRotationMatrix2D((w / 2, h / 2), theta, 1.0)
    R3 = np.vstack([R, [0, 0, 1]]).astype(np.float64)

    # 在源图上量总长 / 鐔位置（不再做中间 warp，避免二次插值与长刀被裁）
    pts3 = np.hstack([pts, np.ones((len(pts), 1))])
    pr = (R3 @ pts3.T)[:2].T
    t = pr @ u
    L0 = t.max() - t.min()
    su = a.length / L0
    # sv 取负 = 垂直方向镜像 = 绕刀轴翻转（柄鞘左右关系不变，只把「刃口/反り」翻到另一侧）
    sv = su * a.thick * (-1.0 if a.axis_flip else 1.0)

    tsuba = find_tsuba(bgra)
    if tsuba is None:  # 兜底：柄占全长 0.24，从柄端往后推
        p0 = pts[np.argmin((pts - c) @ (-ax))]
        tsuba = p0 + ax * (0.24 * L0)
    tp = (R3 @ np.array([tsuba[0], tsuba[1], 1.0]))[:2]

    # 各向异性缩放：沿轴 su、垂直方向 sv（美术上把刀加厚，几何比例在 120px 尺度读不出来）
    A2 = su * np.outer(u, u) + sv * np.outer(v, v)
    ax_, ay_ = [float(q) for q in a.anchor.split(",")]
    tvec = np.array([ax_, ay_]) - A2 @ tp
    T3 = np.array([[1, 0, tvec[0]], [0, 1, tvec[1]], [0, 0, 1]], np.float64)
    A3 = np.array([[A2[0, 0], A2[0, 1], 0], [A2[1, 0], A2[1, 1], 0], [0, 0, 1]], np.float64)
    Mfinal = (T3 @ A3 @ R3)[:2]

    canvas = cv2.warpAffine(bgra, Mfinal, (CELL, CELL), flags=cv2.INTER_AREA,
                            borderMode=cv2.BORDER_CONSTANT, borderValue=(0, 0, 0, 0))
    canvas[canvas[:, :, 3] < 40] = 0
    imwrite(a.out, canvas)
    print("写入 %s  缩放 %.4f  总长 %.0f -> %.0f  厚 %.2f" % (a.out, su, L0, a.length, a.thick))

    if a.preview:
        for i, f in enumerate(a.preview.split(",")):
            f = f.strip()
            if not f:
                continue
            bg = imread(f)
            if bg.shape[2] == 3:
                bg = cv2.cvtColor(bg, cv2.COLOR_BGR2BGRA)
            comp = bg.copy()
            m = canvas[:, :, 3] > 20
            al = (canvas[:, :, 3:4].astype(np.float32) / 255.0)
            comp[:, :, :3] = np.where(m[:, :, None],
                                      (canvas[:, :, :3] * al + comp[:, :, :3] * (1 - al)).astype(np.uint8),
                                      comp[:, :, :3])
            comp[:, :, 3] = np.maximum(comp[:, :, 3], canvas[:, :, 3])
            out = os.path.splitext(a.out)[0] + ("_preview" if i == 0 else "_preview%d" % i) + ".png"
            if a.zoom > 1:
                comp = cv2.resize(comp, None, fx=a.zoom, fy=a.zoom, interpolation=cv2.INTER_NEAREST)
            imwrite(out, comp)
            print("  预览", out)


if __name__ == "__main__":
    main()
