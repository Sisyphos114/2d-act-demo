#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""
body_scale.py —— 角色体型统一（按「脑袋大小」对标主人公）

用户口径（2026-10-19 定的长期规则）：
    普通怪脑袋大小 = 主人公的 0.8 ~ 1.2 倍
    精英怪脑袋大小 = 主人公的 1.0 ~ 2.5 倍
倍率超出区间会自动夹到边界，并在报告里标 ⚠️。

**不要手填 scale**：本脚本从贴图 alpha 反推脑袋像素宽度，算出应有的 localScale，
写进 actor_scale.json；Unity 侧 ActorScale.cs 读这个 json 刷 prefab + 场景实例。

口径（口径一致比绝对值准，比例才可信）：
    头尺度 = √(头宽 × 头高)   —— 头部包围盒的几何尺度，比自己拍一个「头宽」公平：
             耳朵会把宽度撑大、头发会把宽度撑大，但高度不受影响，两项相乘再开方能互相抵消
    头宽   = 头部区域每帧「最长连续横向跨度」，取全帧中位数
    头高   = 头顶到脖子；脖子 = 宽度剖面「先收窄后显著变宽」的哑铃形拐点
             （只在 0.25~0.55H 里找，太靠上会把耳根误判成脖子）
    头部区域 = 找不到脖子时退化为「顶部 30% 身高」

用法：
    python body_scale.py --measure 哥布林            # 只测量，不改文件
    python body_scale.py --sync                      # 测全部已登记角色并写回 json
    python body_scale.py --report                    # 打印当前 json 的体型对照表
"""
import argparse, json, math, os, sys
from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
UNITY_ART = os.path.join(ROOT, "Assets", "Art")
OUTBOX = os.path.join(ROOT, "Enemy", "_outbox")
CFG = os.path.join(os.path.dirname(os.path.abspath(__file__)), "actor_scale.json")
UNITY_TABLE = os.path.join(os.path.dirname(os.path.abspath(__file__)), "actor_scale.txt")

ALPHA_MIN = 40


# ---------- 基础测量 ----------
def cells_of(path, cols):
    """按 cols 切格子，返回 generator(row, col, RGBA array)。"""
    im = Image.open(path).convert("RGBA")
    a = im.size
    arr = __import__("numpy").asarray(im)
    ch = 512 if arr.shape[0] % 512 == 0 else arr.shape[0]  # 我们的表都是 512 格
    rows = arr.shape[0] // ch
    for i in range(rows * cols):
        r, c = divmod(i, cols)
        yield arr[r * ch:(r + 1) * ch, c * ch:(c + 1) * ch]


def longest_run(row_bool):
    best = cur = 0
    for v in row_bool:
        cur = cur + 1 if v else 0
        if cur > best:
            best = cur
    return best


def width_profile(mask):
    """每一行的最长连续横向跨度（只在有像素的行上，返回 dict row->width）。"""
    import numpy as np
    prof = {}
    ys, _ = np.nonzero(mask)
    for y in range(int(ys.min()), int(ys.max()) + 1):
        prof[y] = longest_run(mask[y])
    return prof, int(ys.min()), int(ys.max())


def smooth(vals, k=3):
    if len(vals) < k:
        return vals
    out = []
    for i in range(len(vals)):
        lo, hi = max(0, i - k // 2), min(len(vals), i + k // 2 + 1)
        out.append(sum(vals[lo:hi]) / (hi - lo))
    return out


def find_neck(vals):
    """vals = 平滑后的宽剖面（从头顶往下）。返回脖子索引；找不到返回 None。

    只在 [0.25H, 0.55H] 里找：太靠上会把「耳尖收窄」误判成脖子
    （哥布林就踩过：头部占身高 40%，0.12H 处只是耳根，判出头高 27px）。
    并且要求「脖子以上确实宽很多」—— 变宽 <1.35 倍不算脖子，退化为经验带。
    """
    n = len(vals)
    lo, hi = int(n * 0.25), int(n * 0.55)
    if hi - lo < 4:
        return None
    idx = min(range(lo, hi), key=lambda i: vals[i])
    if vals[idx] <= 0:
        return None
    above = max(vals[:idx + 1])
    after = max(vals[idx:min(n, int(n * 0.7))])
    # 脖子必须是「上面宽 → 这里窄 → 下面又宽」的哑铃形
    if above >= vals[idx] * 1.35 and after >= vals[idx] * 1.25:
        return idx
    return None


def measure_frame(cell):
    """单帧 → (身高px, 头宽px, 头高px)。失败返回 None。"""
    mask = cell[..., 3] > ALPHA_MIN
    if mask.sum() < 50:
        return None
    prof, y0, y1 = width_profile(mask)
    if not prof:
        return None
    H = y1 - y0 + 1
    vals = [prof[y] for y in range(y0, y1 + 1)]
    sv = smooth(vals, 3)
    neck = find_neck(sv)
    if neck is None:
        neck = max(2, int(H * 0.30))
    head_rows = sv[:neck]
    head_w = max(head_rows) if head_rows else max(sv)
    return H, float(head_w), float(neck)


def measure_sheet(path, cols):
    """整张表 → 身高 / 头宽 / 头高 / 头尺度（全部取全帧中位数）。"""
    hs, hw, hh = [], [], []
    for cell in cells_of(path, cols):
        r = measure_frame(cell)
        if r is None:
            continue
        H, hw_, hh_ = r
        hs.append(H); hw.append(hw_); hh.append(hh_)
    if not hs:
        return None
    def med(xs):
        xs = sorted(xs)
        return xs[len(xs) // 2]
    mw, mh = med(hw), med(hh)
    return {"frames": len(hs), "heightPx": med(hs), "headWpx": mw, "headHpx": mh,
            "headSizePx": math.sqrt(max(1.0, mw * mh))}


# ---------- 配置 ----------
def load_cfg():
    if os.path.exists(CFG):
        with open(CFG, encoding="utf-8") as f:
            return json.load(f)
    return {}


#: 体型预设 —— 按「传统种族设定」定档，而不是在区间里取中位（用户 2026-10-19 定）。
#: 值是「该种族的脑袋 = 主人公脑袋的几倍」。tier 只负责区间校验，体型由这张表定。
BODY_PRESETS = {
    "_说明": "small/medium 归 normal 档，large/huge/boss 归 elite 档。"
             "新角色先在这儿挑一档写进 bodyType，别直接拍数字。",
    "small":  0.80,   # 小型魔物：哥布林、史莱姆、蝙蝠、小妖精、地精
    "medium": 1.00,   # 等身人形：人类盗贼、骷髅兵、僵尸
    "large":  1.15,   # 中大型：兽人、牛头人、豺狼人
    "huge":   1.60,   # 大型：食人魔、巨魔、石头人
    "boss":   2.50,   # 首领级：巨龙、魔王
}


def default_cfg():
    return {
        "_说明": "体型统一配置。reference=主人公（scale 是它在 Unity 场景里的 localScale，必须填对）。"
                 "体型由「传统种族设定」定档：roles.<名>.bodyType 取 presets 里的档位"
                 "（small/medium/large/huge/boss），targetRatio 只在想越过档位手调时才填数字；"
                 "两者都空 = 现状落在区间内就不动、越界拉回最近边界。"
                 "tier = normal|elite 只做区间校验。改完跑 --sync 重算 scale，"
                 "再用 Unity 菜单 `Tools/敌人/4 - 按头部统一体型（幂等）` 落地。",
        "rule": {"normal": [0.8, 1.2], "elite": [1.0, 2.5]},
        "presets": dict(BODY_PRESETS),
        "ppu": 128,
        "reference": {"name": "Hero", "sheet": "Assets/Art/Hero/idle/IdleRight.png", "cols": 5,
                      "headWpx": None, "heightPx": None, "scale": 1.19,
                      "_scaleNote": "主人公在场景中的 localScale（Hero 当前 1.19），改了就重跑 --sync"},
        "roles": {
            "哥布林":  {"tier": "normal", "bodyType": "small",
                       "sheet": "Assets/Art/Enemy/哥布林/IdleRight.png",  "cols": 5,
                       "targetRatio": None, "currentScale": 1.0,
                       "prefab": "Assets/Prefabs/Goblin.prefab", "enabled": True,
                       "_设定": "传统小型魔物 → 0.8x"},
            "掠夺者": {"tier": "elite",  "bodyType": "large",
                       "sheet": "Assets/Art/Enemy/掠夺者/IdleRight.png",  "cols": 5,
                       "targetRatio": None, "currentScale": 1.0,
                       "prefab": "Assets/Prefabs/Raider.prefab", "enabled": True,
                       "_设定": "兽人，中大型魔物 → 1.15x"},
            "臭企鹅": {"tier": "normal", "bodyType": "small",
                       "sheet": "Assets/Art/Enemy/臭企鹅/Idle1Right.png", "cols": 5,
                       "targetRatio": None, "currentScale": 0.7,
                       "prefab": "Assets/Prefabs/PenguinNPC.prefab", "enabled": False,
                       "_设定": "小型 NPC → 0.8x（老素材，未启用自动落地）"},
        },
    }


def clamp(v, lo, hi):
    return max(lo, min(hi, v))


def sync(verbose=True):
    cfg = load_cfg() or default_cfg()
    ref = cfg["reference"]
    r = measure_sheet(os.path.join(ROOT, ref["sheet"]), ref["cols"])
    if not r:
        print("✗ 主人公表测不出来：", ref["sheet"]); return cfg
    ref["headWpx"] = round(r["headWpx"], 1)
    ref["headHpx"] = round(r["headHpx"], 1)
    ref["headSizePx"] = round(r["headSizePx"], 1)
    ref["heightPx"] = round(r["heightPx"], 1)
    ref["frames"] = r["frames"]
    ref_game_head = ref["headSizePx"] * (ref.get("scale") or 1.0)   # 主人公在游戏里的头尺度
    if verbose:
        print(f"主人公 {ref['name']}: 帧{r['frames']} 身高{r['heightPx']:.0f}px 头 {ref['headWpx']:.0f}×{ref['headHpx']:.0f}px "
              f"→ 头尺度 {ref['headSizePx']:.1f}  scale={ref.get('scale')}  → 游戏内头尺度 {ref_game_head:.1f}")

    rule = cfg["rule"]
    for name, role in cfg.get("roles", {}).items():
        # 2026-12-01：蝙蝠这类按「体高 targetBodyUnits」登记的条目没有 sheet 字段，
        # 原来的 role["sheet"] 会直接 KeyError 把整张表同步打断（当时新加的哥布林蜥排在它后面，白白没算上）。
        sheet_rel = role.get("sheet")
        if not sheet_rel:
            role.setdefault("note", "无 sheet：按体高 targetBodyUnits 口径，跳过头部测量")
            if verbose: print(f"  - {name}: 无 sheet，跳过")
            continue
        sheet = os.path.join(ROOT, sheet_rel)
        if not os.path.exists(sheet):
            role["measured"] = None; role["scale"] = None
            role["note"] = "贴图不存在（素材还没做出来），跳过"
            if verbose: print(f"  - {name}: 素材缺失，跳过")
            continue
        m = measure_sheet(sheet, role["cols"])
        if not m:
            role["measured"] = None; role["scale"] = None
            role["note"] = "测不出前景（抠像失败？）"
            if verbose: print(f"  - {name}: 测量失败")
            continue
        # ratioAt1 = scale 打在 1 时，该角色脑袋是主人公的几倍
        ratio1 = m["headSizePx"] / ref_game_head if ref_game_head > 0 else 1.0
        cur = float(role.get("currentScale") or 1.0)      # 现在 Unity 里实际用的 localScale
        now = ratio1 * cur                                 # 现在实际是多少倍
        lo, hi = rule[role["tier"]]
        # 目标倍率来源优先级：手填 targetRatio > 种族设定档 bodyType > 现状（夹区间）
        explicit = role.get("targetRatio")
        body_type = role.get("bodyType")
        preset = cfg.get("presets", {}).get(body_type) if body_type else None
        if explicit:
            target = clamp(float(explicit), lo, hi)
            clamped = abs(float(explicit) - target) > 1e-6
            src = "手填"
        elif preset:
            target = clamp(float(preset), lo, hi)
            clamped = abs(float(preset) - target) > 1e-6
            src = f"设定:{body_type}"
        else:
            target = clamp(now, lo, hi)                    # 在区间内就不动，越界拉回最近边界
            clamped = False
            src = "保持现状"
        # 2026-11-26 新增第三档（优先级最高）：按「世界身高」直接定标。
        # 用户口径是「怪的身高 = 主人公身高 × 倍数」，与「按脑袋」不同：
        # 头尺度对标只管头，身体高矮由素材决定，会出现「头一样大但整体高出一截」。
        # 填了 targetBodyUnits（单位 u）就跳过上面三条，直接换算 scale。
        target_units = role.get("targetBodyUnits")
        if target_units:
            ppu = float(cfg.get("ppu", 128))
            scale = float(target_units) * ppu / m["heightPx"]
            target = ratio1 * scale                        # 头尺度倍率（仅用于区间提示）
            clamped = False
            src = "身高:%.2fu" % float(target_units)
        else:
            scale = target / ratio1 if ratio1 > 0 else 1.0
        role["measured"] = {"frames": m["frames"], "heightPx": round(m["heightPx"], 1),
                            "headWpx": round(m["headWpx"], 1), "headHpx": round(m["headHpx"], 1),
                            "headSizePx": round(m["headSizePx"], 1)}
        role["ratio"] = round(ratio1, 3)          # scale=1 时的倍率
        role["ratioNow"] = round(now, 3)          # 当前 localScale 下的倍率
        role["targetUsed"] = round(target, 3)   # 算出来的目标倍率（别覆盖 targetRatio，那是用户意图）
        role["targetSource"] = src
        role["scale"] = round(scale, 4)
        role["bodyUnits"] = round(m["heightPx"] * scale / 128.0, 2)
        role["headUnits"] = round(m["headSizePx"] * scale / 128.0, 2)
        role["warn"] = ("目标倍率越界，已夹到区间" if clamped else
                        ("" if abs(scale - cur) < 0.02 else "需要调整 scale"))
        if verbose:
            w = ("⚠️ " + role["warn"]) if role["warn"] else "✅ 无需调整"
            print(f"  - {name}[{role['tier']}/{body_type or '-'}]: 帧{m['frames']} "
                  f"身高{m['heightPx']:.0f}px 头 {m['headWpx']:.0f}×{m['headHpx']:.0f}px "
                  f"尺度{m['headSizePx']:.1f}"
                  f" → 当前 scale{cur:.2f} 下 {now:.2f}x → 目标 {target:.2f}x（{src}）"
                  f" → scale {scale:.3f} (体高{role['bodyUnits']}u 头{role['headUnits']:.2f}u) {w}")
    with open(CFG, "w", encoding="utf-8") as f:
        json.dump(cfg, f, ensure_ascii=False, indent=2)
    write_unity_table(cfg)
    if verbose:
        print("已写回", CFG)
    return cfg


def write_unity_table(cfg):
    """给 Unity 侧 ActorScale.cs 读的极简表（不解析 json）。
    首行 REF：主人公头尺度u \t 普通怪下限 \t 普通怪上限 \t 精英下限 \t 精英上限
    之后每行：角色名 \t tier \t scale \t 头尺度u \t 体高u \t prefab 路径"""
    ref = cfg["reference"]
    ppu = cfg.get("ppu", 128)
    hero_head_u = ref["headSizePx"] * (ref.get("scale") or 1.0) / ppu
    n_lo, n_hi = cfg["rule"]["normal"]
    e_lo, e_hi = cfg["rule"]["elite"]
    lines = ["# 由 body_scale.py --sync 生成，别手改；改完 actor_scale.json 再跑一次",
             "REF\t%.4f\t%s\t%s\t%s\t%s" % (hero_head_u, n_lo, n_hi, e_lo, e_hi)]
    for name, r in cfg.get("roles", {}).items():
        if not r.get("scale") or not r.get("enabled", True):
            continue
        lines.append("\t".join([name, r["tier"], "%.4f" % r["scale"], "%.4f" % (r.get("headUnits") or 0),
                                 "%.4f" % (r.get("bodyUnits") or 0), r.get("prefab") or ""]))
    with open(UNITY_TABLE, "w", encoding="utf-8") as f:
        f.write("\n".join(lines) + "\n")


def preview(out=None):
    """把主人公 + 各角色按「算出来的 scale」摆在一起，脚底对齐，用来目检比例是否合理。"""
    cfg = load_cfg()
    if not cfg:
        print("没有 actor_scale.json，先跑 --sync"); return
    from PIL import ImageDraw, ImageFont
    font = None
    for fp in ("C:/Windows/Fonts/msyh.ttc", "C:/Windows/Fonts/simhei.ttf"):
        if os.path.exists(fp):
            try:
                font = ImageFont.truetype(fp, 14); break
            except Exception:
                pass
    ref = cfg["reference"]
    items = [(ref["name"], os.path.join(ROOT, ref["sheet"]), ref["cols"], ref.get("scale") or 1.0, 1.0, "参考基准")]
    for name, r in cfg.get("roles", {}).items():
        if not r.get("enabled", True) or not r.get("scale"):
            continue
        p = os.path.join(ROOT, r["sheet"])
        if os.path.exists(p):
            tag = f"{r.get('tier') or ''}·{r.get('bodyType') or '-'}"
            items.append((name, p, r["cols"], r["scale"], r.get("targetUsed") or 0, tag))

    imgs = []
    for it in items:
        name, path, cols, sc = it[0], it[1], it[2], it[3]
        arr = __import__("numpy").asarray(Image.open(path).convert("RGBA"))
        cell = arr[0:512, 0:512]
        ys, xs = __import__("numpy").nonzero(cell[..., 3] > ALPHA_MIN)
        if len(ys) == 0:
            continue
        crop = Image.fromarray(cell[ys.min():ys.max() + 1, xs.min():xs.max() + 1])
        w = max(1, int(crop.width * sc))     # 1px(sprite) × scale = 1px(display)
        h = max(1, int(crop.height * sc))
        imgs.append((name, crop.resize((w, h), Image.NEAREST), sc, it[4], it[5]))

    pad = 44
    W = sum(i[1].width for i in imgs) + pad * (len(imgs) + 1)
    H = max(i[1].height for i in imgs) + 96
    canvas = Image.new("RGBA", (W, H), (28, 30, 34, 255))
    d = ImageDraw.Draw(canvas)
    x = pad
    base = H - 44
    hero_h = imgs[0][1].height if imgs else 0
    for name, im, sc, ratio, tag in imgs:
        canvas.alpha_composite(im, (x, base - im.height))
        d.line([x - 14, base, x + im.width + 14, base], fill=(120, 255, 120, 200), width=1)   # 脚底线
        d.text((x, base + 8), f"{name} x{sc:.2f}", fill=(235, 235, 235, 255), font=font)
        d.text((x, base + 24), f"head {ratio:.2f}x  {tag}", fill=(150, 200, 255, 255), font=font)
        x += im.width + pad
    # 主人公头顶虚线，方便一眼看出比谁高比谁矮
    if hero_h:
        ty = base - hero_h
        for xx in range(pad - 20, W - pad + 20, 14):
            d.line([xx, ty, xx + 7, ty], fill=(255, 210, 90, 150), width=1)
        d.text((pad - 20, ty - 18), "主人公头顶", fill=(255, 210, 90, 220), font=font)
    out = out or os.path.join(OUTBOX, "_scale_compare.png")
    canvas.save(out)
    print("对照图 →", out)


def report():
    cfg = load_cfg()
    if not cfg:
        print("没有 actor_scale.json，先跑 --sync"); return
    ref = cfg["reference"]
    print("体型表：普通怪脑袋 = 主人公 0.8~1.2x，精英怪 1.0~2.5x；具体倍率按「传统种族设定」取档")
    print(f"{'角色':<8}{'tier·设定档':<14}{'头尺度px':>9}{'现在':>9}{'目标':>7}{'scale':>8}  来源 / 备注")
    print(f"{ref['name']}(参考) " + f"{'—':<14}" + f"{ref.get('headSizePx') or 0:>9.1f}" + f"{'1.00x':>11}")
    for name, r in cfg.get("roles", {}).items():
        tag = f"{r.get('tier','')}·{r.get('bodyType') or '-'}"
        if not r.get("measured"):
            print(f"{name:<8}{tag:<14}{'-':>9}{'-':>11}{'-':>7}{'-':>8}  {r.get('note','')}")
            continue
        src = r.get("targetSource") or ""
        print(f"{name:<8}{tag:<14}{r['measured']['headSizePx']:>9.1f}{r.get('ratioNow') or 0:>8.2f}x"
              f"{r.get('targetUsed') or 0:>7.2f}{r['scale']:>8.3f}  {src} {r.get('warn') or ''}"
              f"{'' if r.get('enabled',True) else '（未启用）'}")


if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    ap.add_argument("--sync", action="store_true")
    ap.add_argument("--report", action="store_true")
    ap.add_argument("--measure", metavar="SHEET")
    ap.add_argument("--cols", type=int, default=5)
    a = ap.parse_args()
    if a.measure:
        m = measure_sheet(os.path.join(ROOT, a.measure), a.cols)
        print(json.dumps(m, ensure_ascii=False))
    elif a.report:
        report()
    else:
        sync()
