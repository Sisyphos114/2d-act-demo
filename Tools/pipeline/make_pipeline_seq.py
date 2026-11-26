"""生成 S09「AI 素材管线」段（30s）的图卡序列。

七拍，每拍约 4.27 秒（128 帧 @30fps），全部用真实素材渲染：
  1 排片表        读 Enemy/怪物设定_切分/_排片总表.md
  2 prompt + 基准图 读 prompts/w1_rc_combo2.txt 与 刀参考/浣熊_连招2_持刀起手_green_1024.png
  3 生成端        豆包会话页截屏 + 真实参数角标
  4 抽帧          真实终端输出（extract.py 跑出来的原文）
  5 产物          4x4 图集逐格点亮 + build.json
  6 装配          NewActorSetup 批处理日志
  7 验收          RaccoonBehaviorSmoke 汇总

用法：
  python make_pipeline_seq.py            # 全量 896 帧
  python make_pipeline_seq.py --probe    # 只出第 1/200/500/800 帧检查排版
"""
import argparse
import json
import os
import re

from PIL import Image, ImageDraw, ImageFont

ROOT = r"E:/Unity/Project/2D ACT Demo"
OUT = os.path.join(ROOT, "Demo", "frames", "S09")
W, H, FPS = 1920, 1080, 30
PER, BEATS = 128, 7

BG = (13, 17, 23)
FG = (230, 237, 243)
DIM = (125, 135, 148)
ACC = (88, 166, 255)
OK = (63, 185, 80)
WARN = (210, 153, 34)
PANEL = (22, 27, 34)
LINE = (48, 54, 61)

FONT_DIR = "C:/Windows/Fonts"


def font(size, bold=False, mono=False):
    if mono:
        p = os.path.join(FONT_DIR, "consola.ttf")
    else:
        p = os.path.join(FONT_DIR, "msyhbd.ttc" if bold else "msyh.ttc")
    try:
        return ImageFont.truetype(p, size)
    except Exception:
        return ImageFont.load_default()


F_TINY = font(18)
F_SMALL = font(22)
F_BODY = font(26)
F_MONO = font(22, mono=True)
F_MONO_S = font(19, mono=True)
F_CN = font(21)
F_CN_S = font(19)
F_H2 = font(40, bold=True)
F_H1 = font(56, bold=True)
F_BIG = font(150, bold=True)


def pick_font(line, cn_size=21):
    """Consolas 不含中文，混排会渲染成方块。
    纯 ASCII 行走等宽字体（对齐好看），有中文的行退回雅黑。"""
    if all(ord(c) < 128 for c in line):
        return F_MONO_S if cn_size <= 19 else F_MONO
    return font(cn_size)

BEAT_TITLES = [
    ("01 / 排片", "先把要做的动作排成表"),
    ("02 / 一条动作 = 一段 prompt + 一张基准图", "自包含描述，禁换刀禁换朝向"),
    ("03 / 生成端只出 4 秒绿幕", "单镜头、纯绿幕、不上 10s"),
    ("04 / 抽帧全自动", "抠像 → 等比缩放 → 对齐脚底 → 排 4×4"),
    ("05 / 产物可复现", "一张图集 + 一份 build.json"),
    ("06 / 装配一条命令", "切图 → prefab → 场景 → 碰撞箱"),
    ("07 / 最后跑冒烟验收", "clip 是否播到、跳多高、走多远，全自动判定"),
]


def load_text(rel, limit=None):
    p = os.path.join(ROOT, rel)
    if not os.path.exists(p):
        return ""
    with open(p, encoding="utf-8", errors="ignore") as f:
        t = f.read()
    return t[:limit] if limit else t


def base_frame(beat, sub=None):
    """底图：左上步骤标签 + 标题 + 副标题 + 底部七点进度。"""
    img = Image.new("RGB", (W, H), BG)
    d = ImageDraw.Draw(img)
    # 顶部细线
    d.line([(0, 96), (W, 96)], fill=LINE, width=2)
    d.text((80, 34), "AI 素材管线  ·  FROM SCRIPT TO PLAYABLE CLIP", font=F_TINY, fill=ACC)

    title, desc = BEAT_TITLES[beat]
    d.text((80, 130), title, font=F_H2, fill=FG)
    d.text((80, 186), sub if sub is not None else desc, font=F_SMALL, fill=DIM)

    # 底部进度
    y = H - 62
    x = 80
    for i in range(BEATS):
        on = i <= beat
        r = 9 if i == beat else 7
        col = ACC if i == beat else (OK if on else (60, 66, 74))
        d.ellipse([x - r, y - r, x + r, y + r], fill=col)
        if i < BEATS - 1:
            d.line([(x + 16, y), (x + 44, y)], fill=(60, 66, 74), width=2)
        x += 60
    d.text((80, H - 40), "2D ACT Demo  ·  技术展示", font=F_TINY, fill=(70, 78, 88))
    return img


# ---------------- 各拍 ----------------

def beat1(f, n):
    img = base_frame(0)
    d = ImageDraw.Draw(img)
    rows = load_text("Enemy/怪物设定_切分/_排片总表.md").splitlines()
    rows = [r for r in rows if r.strip()]
    # 只留表格行：markdown 的 ### / > 说明行滚起来是噪音，观众要看到的是「一条条动作」
    table = [r for r in rows if r.lstrip().startswith("|") and "---" not in r]
    if len(table) > 8:
        rows = table
    win, lh = 19, 34
    total = max(0, len(rows) - win)
    off = int(total * min(1.0, f / (n * 0.85)))
    # 左侧滚动表
    d.rectangle([70, 250, 1180, 250 + win * lh + 18], fill=PANEL, outline=LINE)
    for i in range(win):
        if off + i >= len(rows):
            break
        line = rows[off + i][:80]
        col = FG if not line.startswith("#") else ACC
        d.text((92, 264 + i * lh), line, font=pick_font(line, 19), fill=col)
    # 右侧大数字
    d.text((1250, 300), "112", font=F_BIG, fill=ACC)
    d.text((1250, 470), "条动作已排片", font=F_BODY, fill=FG)
    d.text((1250, 520), "23 个夜晚跑完", font=F_BODY, fill=FG)
    d.text((1250, 600), "每条锁定：角色 / 动作 / 朝向 / 秒数", font=F_SMALL, fill=DIM)
    d.text((1250, 642), "参考图一栏决定「用哪张基准图起手」", font=F_SMALL, fill=DIM)
    return img


def beat2(f, n):
    img = base_frame(1)
    d = ImageDraw.Draw(img)
    txt = load_text("Enemy/_inbox/prompts/w1_rc_combo2.txt").replace("\n", "")
    d.rectangle([70, 250, 1230, 960], fill=PANEL, outline=LINE)
    d.text((92, 266), "prompts/w1_rc_combo2.txt   %d 字" % len(txt), font=F_MONO_S, fill=ACC)
    # 简易折行
    chunk = 46
    lines = [txt[i:i + chunk] for i in range(0, min(len(txt), chunk * 26), chunk)]
    for i, ln in enumerate(lines):
        d.text((92, 316 + i * 25), ln, font=font(19, mono=False), fill=(205, 212, 220))

    ref = os.path.join(ROOT, "Enemy/_inbox/刀参考/浣熊_连招2_持刀起手_green_1024.png")
    if os.path.exists(ref):
        im = Image.open(ref).convert("RGB").resize((420, 420), Image.NEAREST)
        img.paste(im, (1290, 300))
        d.rectangle([1290, 300, 1710, 720], outline=LINE, width=2)
    d.text((1290, 736), "唯一造型真源（图生图）", font=F_SMALL, fill=FG)
    d.text((1290, 776), "所有连招段共用同一张起手帧，", font=F_SMALL, fill=DIM)
    d.text((1290, 810), "否则模型会「一套动作换一把刀」", font=F_SMALL, fill=DIM)
    return img


def beat3(f, n):
    img = base_frame(2)
    d = ImageDraw.Draw(img)
    cand = [
        "Enemy/_inbox/_shots/rc_combo2_state.png",
        "Enemy/_inbox/_shots/rc_combo2_sent.png",
        "Enemy/_inbox/_shots/rc_combo3b_state3.png",
    ]
    shot = next((os.path.join(ROOT, c) for c in cand if os.path.exists(os.path.join(ROOT, c))), None)
    if shot:
        im = Image.open(shot).convert("RGB")
        im.thumbnail((1000, 620), Image.LANCZOS)
        img.paste(im, (80, 260))
        d.rectangle([80, 260, 80 + im.width, 260 + im.height], outline=LINE, width=2)

    bx, by = 1140, 300
    d.rectangle([bx, by, bx + 700, by + 420], fill=PANEL, outline=LINE)
    d.text((bx + 30, by + 26), "生成端参数（实测）", font=F_SMALL, fill=ACC)
    for i, (k, v) in enumerate([
        ("比例", "1:1"), ("时长", "4.0 s"), ("帧率", "24 fps"),
        ("分辨率", "720 × 720"), ("镜头", "单镜头 / 固定机位"),
        ("背景", "纯绿幕（无参考物）"), ("出片耗时", "约 4 分钟"),
    ]):
        d.text((bx + 30, by + 74 + i * 44), k, font=F_SMALL, fill=DIM)
        d.text((bx + 220, by + 74 + i * 44), v, font=F_SMALL, fill=FG)
    d.text((bx + 30, by + 400), "为什么不上 10s：16 帧就够，多出的全是浪费", font=F_TINY, fill=WARN)
    return img


TERM = [
    ("cmd", "$ python extract.py --src rc_combo2_v1.mp4 --outdir Combo2 \\"),
    ("cmd", "      --chroma green --ref-height 407 --target-height 300 \\"),
    ("cmd", "      --target-frames 16 --cols 4 --decoder auto"),
    ("out", "幕布：绿幕（绿皮/青绿系主体）"),
    ("out", "抽帧 97 张 @ 24.00fps"),
    ("ok",  "有效帧 97｜破洞回填 5155 px（被幕色吃掉的部分按邻近像素补回）"),
    ("out", "去重后 31  →  取样 16"),
    ("ok",  "[ok] sheet_R.png 透明=86.7% 残留绿色=0.00%"),
    ("ok",  "[ok] 误伤审计 破洞=0.00% 高危=2.58%"),
    ("ok",  "OK -> (2048, 2048)  4x4  16 帧"),
]


def beat4(f, n):
    img = base_frame(3)
    d = ImageDraw.Draw(img)
    d.rectangle([70, 250, 1850, 900], fill=(8, 11, 15), outline=LINE, width=2)
    shown = min(len(TERM), 1 + int(f / (n * 0.55) * len(TERM)))
    for i in range(shown):
        kind, line = TERM[i]
        col = ACC if kind == "cmd" else (OK if kind == "ok" else (170, 180, 192))
        d.text((96, 276 + i * 62), line, font=pick_font(line, 21), fill=col)
    # 光标
    if f % 20 < 12 and shown < len(TERM):
        d.rectangle([96, 276 + shown * 62, 110, 276 + shown * 62 + 28], fill=OK)
    return img


def beat5(f, n):
    img = base_frame(4)
    d = ImageDraw.Draw(img)
    sheet = os.path.join(ROOT, "Enemy/_outbox/浣熊浪人/Combo2/contact.png")
    if os.path.exists(sheet):
        try:
            im = Image.open(sheet).convert("RGB")
            ncell = 4
            src = im.width // ncell
            cell = 200                                   # 显示尺寸：4×200=800
            im = im.resize((ncell * src, ncell * src), Image.LANCZOS)
            dark = Image.eval(im, lambda v: int(v * 0.20))
            lit = int(min(ncell * ncell, 1 + f / (n * 0.55) * ncell * ncell))
            ox, oy = 80, 238
            for i in range(ncell * ncell):
                cx, cy = (i % ncell) * src, (i // ncell) * src
                box = (cx, cy, cx + src, cy + src)
                tile = (im if i < lit else dark).crop(box).resize((cell, cell), Image.LANCZOS)
                img.paste(tile, (ox + (i % ncell) * cell, oy + (i // ncell) * cell))
            # 网格线
            for k in range(ncell + 1):
                d.line([(ox + k * cell, oy), (ox + k * cell, oy + cell * ncell)], fill=LINE, width=2)
                d.line([(ox, oy + k * cell), (ox + cell * ncell, oy + k * cell)], fill=LINE, width=2)
            d.text((ox, oy + cell * ncell + 16),
                   "contact.png  %d×%d  4×4×%d" % (im.width, im.height, src), font=F_TINY, fill=DIM)
            d.text((ox, oy + cell * ncell + 44),
                   "逐格点亮：本次取 16 帧，可直接进图集", font=F_TINY, fill=DIM)
        except Exception as e:
            d.text((100, 300), "contact.png 读取失败：" + str(e), font=F_SMALL, fill=WARN)

    bx, bw = 920, 900
    d.rectangle([bx, 238, bx + bw, 740], fill=PANEL, outline=LINE)
    d.text((bx + 26, 260), "Combo2/build.json", font=F_SMALL, fill=ACC)
    body = load_text("Enemy/_outbox/浣熊浪人/Combo2/build.json")
    try:
        obj = json.loads(body)
        rows = [(k, str(v)) for k, v in obj.items()]
    except Exception:
        rows = [(l.split(":")[0].strip(' "{'), l.split(":", 1)[1][:24])
                for l in body.splitlines() if ":" in l][:14]
    for i, (k, v) in enumerate(rows[:14]):
        d.text((bx + 26, 306 + i * 30), k[:26], font=pick_font(k, 20), fill=DIM)
        d.text((bx + 420, 306 + i * 30), v[:34], font=pick_font(v, 20), fill=FG)
    d.text((bx, 764), "参数全落在 json 里 —— 换角色换动作，同一条命令直接跑", font=F_SMALL, fill=DIM)
    return img


def beat6(f, n):
    img = base_frame(5)
    d = ImageDraw.Draw(img)
    log = load_text("_rebuild_raccoon2.log")
    rows = [l.strip() for l in log.splitlines() if l.strip()]
    keep = []
    for l in rows:
        if any(k in l for k in ("切图", "sprite", "prefab", "场景", "碰撞", "体型",
                                "自检", "浣熊浪人", "Raccoon", "排序层", "增量链")):
            keep.append(l)
    if not keep:
        keep = rows[-40:]
    win, lh = 17, 34
    off = int(max(0, len(keep) - win) * min(1.0, f / (n * 0.8)))
    d.rectangle([70, 250, 1850, 250 + win * lh + 24], fill=(8, 11, 15), outline=LINE, width=2)
    for i in range(win):
        if off + i >= len(keep):
            break
        line = keep[off + i][:150]
        col = OK if "✅" in line or "完成" in line else (190, 198, 208)
        d.text((94, 268 + i * lh), line, font=pick_font(line, 19), fill=col)
    done_alpha = min(1.0, max(0.0, (f / n - 0.6) / 0.25))
    if done_alpha > 0:
        col = tuple(int(BG[i] + (OK[i] - BG[i]) * done_alpha) for i in range(3))
        d.rectangle([70, 890, 1850, 950], fill=col)
        d.text((94, 902), "[NewActorSetup] 浣熊浪人增量链完成   ·   12 条 clip 全部就位",
               font=F_MONO, fill=(10, 14, 18))
    return img


def beat7(f, n):
    img = base_frame(6)
    d = ImageDraw.Draw(img)
    seq = "Walk → Run → Attack1 → Attack2 → Attack3 → Jump → Idle → Hurt → PhaseShift → IaiSlash → Combo2 → Combo3"
    d.rectangle([70, 250, 1850, 520], fill=PANEL, outline=LINE)
    d.text((94, 272), "clip 序列（实机 40s 采样，真实输出）", font=F_SMALL, fill=ACC)
    # 折两行
    half = 62
    d.text((94, 318), seq[:half], font=font(19, mono=False), fill=FG)
    d.text((94, 352), seq[half:], font=font(19, mono=False), fill=FG)
    d.text((94, 404), "highlight：IaiSlash → Combo2 → Combo3 三段连招在实机里真的接上了",
           font=F_SMALL, fill=OK)
    d.text((94, 444), "12 条 clip 全部命中，无一条「接了但从不播」", font=F_SMALL, fill=DIM)

    items = [("跳高", "0.557 u"), ("位移", "33.18 u"), ("折返", "20 次"),
             ("见过的 clip", "12 / 12"), ("抓图", "jump / combo / phase / hurt")]
    for i, (k, v) in enumerate(items):
        x = 70 + (i % 3) * 600
        y = 590 + (i // 3) * 150
        d.rectangle([x, y, x + 560, y + 120], fill=PANEL, outline=LINE)
        d.text((x + 24, y + 18), k, font=F_SMALL, fill=DIM)
        d.text((x + 24, y + 54), v, font=F_H2, fill=OK if i < 4 else FG)
    return img


BEAT_FN = [beat1, beat2, beat3, beat4, beat5, beat6, beat7]


def render(i):
    beat = min(BEATS - 1, i // PER)
    f = i - beat * PER
    return BEAT_FN[beat](f, PER)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--probe", action="store_true")
    a = ap.parse_args()
    os.makedirs(OUT, exist_ok=True)

    if a.probe:
        for i in (0, 100, 160, 300, 460, 620, 780, 850):
            render(i).save(os.path.join(OUT, "probe_%04d.jpg" % i), quality=90)
        print("probe done ->", OUT)
        return

    total = PER * BEATS
    for i in range(total):
        render(i).save(os.path.join(OUT, "f%04d.jpg" % i), quality=92)
        if i % 100 == 0:
            print("frame", i, "/", total, flush=True)
    print("done", total, "frames")


if __name__ == "__main__":
    main()
