# -*- coding: utf-8 -*-
"""
幕布（chroma key）唯一真源 —— green / blue 两套参数，全链路都从这里取。

为什么分颜色（2026-10-19 用户提出，实测证实）：
  哥布林、兽人是**绿色皮肤**。绿幕抠像的判据是「绿通道显著高于红蓝」，
  而绿皮角色的高光、浅绿、边缘抗锯齿区同样满足这个判据 → 会被当成背景一起抠掉，
  表现为身上破洞、轮廓发虚、耳朵/手指缺角。蓝幕与绿皮互补，所以绿色系角色一律走蓝幕。
  反过来：蓝袍法师、冰霜巨龙这类**蓝色主体**就该用绿幕。没有万能幕，只有"跟主体主色互补"的幕。

三条铁律：
  1. 已有素材的幕色**写死在各自的 build.json 里**，rekey 只认记录值 —— 加了蓝幕机制
     绝不能把哥布林（绿幕拍的）重切成蓝幕，那是拿旧素材自杀。
  2. 新角色定幕色的依据是"主体主色"，不是"哪个更常用"。
  3. 不确定就跑 audit()，让数字说话，别拍脑袋。

用法：
  python chroma.py --audit "E:/.../哥布林/Idle.mp4" --chroma green      # 量化误伤
  python chroma.py --recommend 掠夺者                                     # 推荐幕色
"""
import os
import sys
import json
import argparse
import subprocess
import tempfile

import numpy as np

GREEN, BLUE = "green", "blue"

SPEC = {
    GREEN: {
        "label": "绿幕", "colorWord": "绿色",
        "rgb": (0, 255, 0), "ch": 1, "others": (0, 2),
        "riskFor": "绿皮/青绿系主体（哥布林、兽人、蜥蜴人、哥布林蜥、森林守卫、绿史莱姆）",
    },
    BLUE: {
        "label": "蓝幕", "colorWord": "蓝色",
        "rgb": (0, 0, 255), "ch": 2, "others": (0, 1),
        "riskFor": "蓝衣/蓝皮/冰系主体（骷髅法师蓝袍、冰霜巨龙、蓝史莱姆、魔女蓝裙）",
    },
}

# 角色 → 推荐幕色。只登记"主体主色"明确的；没登记的走 DEFAULT。
# 判据：主体主色偏绿/青 → 用蓝幕；主体主色偏蓝 → 用绿幕；其余用绿幕（历史默认，兼容性最好）。
ROLE_CHROMA = {
    "哥布林": BLUE, "哥布林弓手": BLUE, "掠夺者": BLUE, "兽人": BLUE, "兽人弓手": BLUE,
    "蜥蜴人": BLUE, "哥布林蜥": BLUE, "森林守卫": BLUE,
    # 「小型史莱姆」参考图集里有 4 只变体，我们选用的 p1 是**淡蓝色**那只
    # (160,192,224 / 96,128,160)，蓝主体 → 绿幕（用户偏好：蓝史莱姆用绿幕）。
    # 原来记成 BLUE 是按"绿史莱姆"定的，与实际选图不符，2026-10-23 改正。
    "小型史莱姆": GREEN, "史莱姆": GREEN,
    "骷髅兵": GREEN, "骷髅弓手": GREEN, "骷髅法师": GREEN, "冰霜巨龙": GREEN,
    "魔女": GREEN, "蝙蝠": GREEN, "狼人": GREEN,
    # 2026-12-01 换幕：这三个是浅色/无蓝主体，蓝幕实测破洞归零、风险大幅下降
    # （熊 2.43%→0.05%、岩石巨人 5.10%→0%、亡灵骑士 7.37%→1.24%），
    # 参考图已用 swap_chroma.py 只换背景生成 *_blue.png，整套 7 条锁蓝幕。
    "亡灵骑士": BLUE, "熊": BLUE, "岩石巨人": BLUE,
    "石像魔": GREEN, "飞龙": GREEN,
    # 2026-11-09 新增两角色，整套锁蓝幕（用户定：绿/绿系角色一律蓝幕，中途不换幕）。
    # 投弹手是绿皮哥布林 → 蓝幕互补；奶蛙是金黄色主体，蓝幕同样安全且不与他色冲突。
    "奶蛙": BLUE, "哥布林热气球投弹手": BLUE,
    # 2026-11-09 武士：全套 Idle + 5 动作参考图已归一到纯蓝幕 #0000FF，
    # 角色零蓝色部件（朱红札甲 / 金 / 米白刀身），蓝幕安全。提前登记，防止排产时误走默认绿幕。
    "武士": BLUE,
}

# 已开拍角色 → 幕色锁定。整套动作必须同幕，中途换幕会让同一角色的边缘质感割裂
# （抠像判据不同 → 边缘反混合结果不同），宁可忍受绿幕的小损伤也要保持一致。
LOCKED_CHROMA = {
    "哥布林": GREEN,   # Idle/Walk/Attack 已绿幕产完，整套锁绿幕（含待重做的 Hurt/Death）
    "奶蛙": BLUE,                 # 2026-11-09 开拍即蓝幕，整套 3 个 clip 不换幕
    "哥布林热气球投弹手": BLUE,   # 2026-11-09 开拍即蓝幕，整套 5 个 clip 不换幕
    "武士": BLUE,                 # 2026-11-09 参考图全套已蓝幕归一，虽未开拍也提前锁死整套
}

DEFAULT = GREEN   # 历史素材全是绿幕拍的，默认必须保持 green，否则 rekey 会误伤老素材


# ---------- 基础 ----------

def resolve(kind):
    """归一化幕色名，未知值直接抛错（宁可炸掉也别静默抠错色）。"""
    k = (kind or DEFAULT).strip().lower()
    if k not in SPEC:
        raise SystemExit(f"[chroma] 未知幕色 {kind!r}，只能是 {list(SPEC)}")
    return k


def bg_mask(rgb, kind=GREEN, margin=45, floor=90):
    """
    幕色占优 → 判为背景。比精确色值稳，能吃掉压缩噪声。
    rgb: float/int array (..., 3)
    """
    s = SPEC[resolve(kind)]
    c = rgb[..., s["ch"]].astype(np.int16)
    o1 = rgb[..., s["others"][0]].astype(np.int16)
    o2 = rgb[..., s["others"][1]].astype(np.int16)
    return (c > floor) & (c - o1 > margin) & (c - o2 > margin)


def bg_vec(kind=GREEN):
    """反混合用的幕色向量（边缘回推原始色时用）。"""
    return np.array(SPEC[resolve(kind)]["rgb"], np.float32)


def spill_mask(rgba, kind=GREEN, margin=45, floor=90):
    """出库自检用：不透明像素里还残留幕色的那些。"""
    rgb = rgba[..., :3].astype(np.int16)
    al = rgba[..., 3]
    return bg_mask(rgb, kind, margin, floor) & (al > 200)


def near_bg_mask(rgb, kind=GREEN, lo=20, hi=45):
    """
    「高危区」：还没被判成背景，但已经很接近幕色的前景像素。
    压缩/光照再抖一点就会被吃掉 —— audit 用它做预警，不等破洞了才发现。
    """
    s = SPEC[resolve(kind)]
    c = rgb[..., s["ch"]].astype(np.int16)
    o1 = rgb[..., s["others"][0]].astype(np.int16)
    o2 = rgb[..., s["others"][1]].astype(np.int16)
    d = c - np.maximum(o1, o2)
    return (d > lo) & (d <= hi)


# ---------- prompt ----------

def render_prompt(text, kind=GREEN):
    """
    渲染 prompt 里的幕色占位符。
      {screen} → 绿幕 / 蓝幕      （"侧面视角，绿幕背景。"）
      {color}  → 绿色  / 蓝色     （"四周均留出大面积绿色空余"）
    ⚠️ 只替换这两个占位符，绝不做全文"绿"字替换 —— "绿皮""深绿皮肤"是角色外观锚点，换了就换人种了。
    """
    s = SPEC[resolve(kind)]
    return text.replace("{screen}", s["label"]).replace("{color}", s["colorWord"])


def prompt_is_rendered(text):
    """还有没渲染的占位符吗？渲染完才能送去生成。"""
    return "{screen}" not in text and "{color}" not in text


def recommend(role):
    """按角色主体主色推荐幕色；不认识的角色返回默认绿幕（不含锁定逻辑）。"""
    return ROLE_CHROMA.get((role or "").strip(), DEFAULT)


def is_locked(role):
    """该角色的幕色是否被"已开拍锁幕"钉死（调用方据此决定要不要再提示换幕）。"""
    return (role or "").strip() in LOCKED_CHROMA


def chroma_for(role):
    """
    决定一个角色该用什么幕：已开拍的先服从锁定，否则按主色推荐，再不行默认绿幕。
    返回 (kind, 原因)，原因会打进日志，方便事后追为什么是这个幕。
    """
    r = (role or "").strip()
    if r in LOCKED_CHROMA:
        return LOCKED_CHROMA[r], (
            f"已开拍角色锁 {SPEC[LOCKED_CHROMA[r]]['label']}（**整套必须同幕**，含待重做的动作）。"
            f"用户 2026-10-19 决定：一致性优先于质量，即使该幕色会吃角色也不中途换——"
            f"换幕会让同一角色各动作的边缘质感割裂，比小破洞更难看。**别改成更优幕色。**")
    if r in ROLE_CHROMA:
        k = ROLE_CHROMA[r]
        if k == BLUE:
            return k, "绿皮/绿系主体若用绿幕会把皮肤高光一起抠掉，故取蓝幕"
        return k, "蓝衣/蓝皮/冰系主体若用蓝幕会把衣料鳞甲一起抠掉，故取绿幕"
    return DEFAULT, "未登记，走历史默认"


# ---------- 误伤审计 ----------

def audit(rgb, kind=GREEN):
    """
    量化"幕色正在吃角色本体"的程度。在一张**源视频帧**（未抠像）上跑。

    返回：
      hole  身上被判成背景、且被前景包围的像素数（= 已经抠穿的洞）
      risk  前景里落在高危区的像素数（= 再抖一点就要被吃）
      fg    前景像素总数
      hole_ratio / risk_ratio 同上除以 fg
    """
    from scipy import ndimage
    rgb = np.asarray(rgb).astype(np.int16)
    bg = bg_mask(rgb, kind)
    fg = ~bg

    hole = 0
    if bg.any() and fg.any():
        lbl, n = ndimage.label(bg, structure=np.ones((3, 3), bool))
        if n:
            border = set(lbl[0, :].tolist()) | set(lbl[-1, :].tolist()) \
                | set(lbl[:, 0].tolist()) | set(lbl[:, -1].tolist())
            border.discard(0)
            outside = np.isin(lbl, list(border)) if border else np.zeros_like(bg)
            hole = int((bg & ~outside).sum())

    risk = int((near_bg_mask(rgb, kind) & fg).sum())
    fg_n = int(fg.sum())
    return dict(kind=resolve(kind), hole=hole, risk=risk, fg=fg_n,
                hole_ratio=(hole / fg_n) if fg_n else 0.0,
                risk_ratio=(risk / fg_n) if fg_n else 0.0)


def simulate_other(rgb, src_kind=GREEN, dst_kind=BLUE):
    """
    对照实验：把这一帧的**外部背景**换成另一种幕色，再按新幕色审计。
    回答的是"这条素材如果当初用另一种幕拍，会少烂多少"，用来给换幕决策提供数字。

    注意：只换背景不换角色边缘的 spill（真实蓝幕拍出来边缘沾的是蓝不是绿），
    所以这个对照对"新幕色"略微保守 —— 实际换幕只会更好。
    """
    from scipy import ndimage
    src_kind, dst_kind = resolve(src_kind), resolve(dst_kind)
    arr = np.asarray(rgb).astype(np.float32).copy()
    bg = bg_mask(arr, src_kind)
    lbl, n = ndimage.label(bg, structure=np.ones((3, 3), bool))
    if n:
        border = set(lbl[0, :].tolist()) | set(lbl[-1, :].tolist()) \
            | set(lbl[:, 0].tolist()) | set(lbl[:, -1].tolist())
        border.discard(0)
        outside = np.isin(lbl, list(border)) if border else np.zeros_like(bg)
        arr[outside] = np.array(SPEC[dst_kind]["rgb"], np.float32)
    return audit(arr, dst_kind)


def audit_frame(path, kind=GREEN):
    from PIL import Image
    return audit(np.asarray(Image.open(path).convert("RGB")), kind)


def audit_video(mp4, kind=GREEN, samples=5):
    """抽几帧跑 audit，取最坏情况（受击/挥砍中途最容易露馅）。"""
    tmp = tempfile.mkdtemp(prefix="chroma_audit_")
    subprocess.run(["ffmpeg", "-y", "-v", "error", "-i", mp4,
                    "-vf", f"fps=1/{max(1, int(_dur(mp4)) // samples or 1)}",
                    os.path.join(tmp, "%03d.png")],
                   capture_output=True, text=True, errors="ignore")
    files = sorted(f for f in os.listdir(tmp) if f.endswith(".png"))
    files = files[:samples] or []
    res = [audit_frame(os.path.join(tmp, f), kind) for f in files]
    if not res:
        return None
    worst = max(res, key=lambda r: r["hole_ratio"] + r["risk_ratio"])
    worst["frames"] = len(res)
    worst["hole_max"] = max(r["hole"] for r in res)
    return worst


def _first_frame(mp4):
    """取中间偏后的一帧（动作展开时最容易露馅），返回 RGB array。"""
    tmp = tempfile.mkdtemp(prefix="chroma_frame_")
    out = os.path.join(tmp, "f.png")
    subprocess.run(["ffmpeg", "-y", "-v", "error", "-ss", str(_dur(mp4) * 0.4),
                    "-i", mp4, "-frames:v", "1", out],
                   capture_output=True, text=True, errors="ignore")
    if not os.path.exists(out):
        return None
    from PIL import Image
    return np.asarray(Image.open(out).convert("RGB"))


def _dur(mp4):
    try:
        out = subprocess.run(["ffprobe", "-v", "error", "-show_entries", "format=duration",
                              "-of", "csv=p=0", mp4],
                             capture_output=True, text=True, errors="ignore")
        return float((out.stdout or "5").strip())
    except Exception:
        return 5.0


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--audit", help="对源视频/单帧做误伤审计")
    ap.add_argument("--chroma", default=DEFAULT)
    ap.add_argument("--recommend", help="查角色推荐幕色")
    ap.add_argument("--render", help="渲染带占位符的 prompt 文件")
    a = ap.parse_args()

    if a.recommend:
        k, why = chroma_for(a.recommend)
        other = BLUE if k == GREEN else GREEN
        locked = a.recommend.strip() in LOCKED_CHROMA
        print(f"{a.recommend} → {k}（{SPEC[k]['label']}）  {why}")
        if locked:
            # 锁幕角色不再提示"换更优幕色"——那会让人误以为锁错了，实际上一致性是有意取舍。
            print(f"   🔒 锁定生效：即便 {SPEC[k]['label']}对{SPEC[k]['riskFor']}有损伤也保持不动。")
            print(f"   已开的洞靠 `cut_bg(fill_holes=True)` 补（`rekey.py --role {a.recommend}`），不靠换幕。")
        else:
            print(f"   ⚠️ {SPEC[k]['label']}不可用于：{SPEC[k]['riskFor']}")
            print(f"   若实测吃角色，改 {SPEC[other]['label']}：python chroma.py --audit <源视频> --chroma {other}")
        return 0

    if a.render:
        txt = open(a.render, encoding="utf-8").read()
        out = render_prompt(txt, a.chroma)
        print(out)
        if not prompt_is_rendered(out):
            print("\n[warn] 仍有未渲染的占位符", file=sys.stderr)
            return 1
        return 0

    if a.audit:
        p = a.audit
        is_vid = p.lower().endswith((".mp4", ".mov", ".webm"))
        r = audit_video(p, a.chroma) if is_vid else audit_frame(p, a.chroma)
        if not r:
            print("审计失败：抽不出帧")
            return 1
        print(json.dumps(r, ensure_ascii=False, indent=1))
        verdict = "✅ 安全" if r["hole_ratio"] < 0.005 and r["risk_ratio"] < 0.06 else \
            ("⚠️ 有风险" if r["hole_ratio"] < 0.02 else "❌ 幕色正在吃角色，必须换幕")
        print(f"判定（{SPEC[r['kind']]['label']}）：{verdict}")

        # 对照：换另一种幕色会怎样（只换背景，角色 spill 不动 → 对新幕色偏保守）
        other = BLUE if r["kind"] == GREEN else GREEN
        from PIL import Image
        frame = _first_frame(p) if is_vid else np.asarray(Image.open(p).convert("RGB"))
        if frame is not None:
            s = simulate_other(frame, r["kind"], other)
            print(f"对照（同帧改 {SPEC[other]['label']}）：破洞={s['hole_ratio']:.2%} "
                  f"高危={s['risk_ratio']:.2%} → 换幕可减 "
                  f"{max(0.0, r['risk_ratio'] - s['risk_ratio']):.2%} 的高危像素")
        return 0

    ap.print_help()
    return 0


if __name__ == "__main__":
    sys.exit(main())
