# -*- coding: utf-8 -*-
"""
rekey.py —— 对**已出库**的动作做"重新抠像"（不重新生成视频，零额度消耗）

用途：当抠像/合成环节修了 bug（典型：画布用了绿底导致出库 PNG 全不透明），
      需要把已经生成过的 mp4 重新切一遍，把素材修好。
      视频是真金白银烧出来的，**永远不要为了修管线 bug 去重新生成**。

做法：
  1. 读 <outdir>/build.json 里记录的参数（frames/cols/cell/feet/src mp4/**chroma 幕色**）
  2. 用同样的参数、同样的幕色重跑 extract.py（去重与取样是确定性的，帧集合不会变）
  3. 校验 alpha（透明率/四角/幕色残留），不合格直接失败
  4. 按 spec.json 的 unity.artDir，把 sheet_L/R 覆盖回 Assets/Art/.../<Action><Dir>.png
     （覆盖同名文件 → GUID 不变 → Unity 的 Clip/Sprite 引用不断，只需重新导入）

⚠️ 幕色只认 build.json 记录的 chroma。哥布林是绿幕拍的，就永远按绿幕重切；
   后来新增的蓝幕机制不改变任何已有素材的幕色（除非视频本身是蓝幕拍的，可用 --chroma 覆盖）。

用法：
  python rekey.py --role 哥布林                # 全部动作
  python rekey.py --role 哥布林 --only Idle    # 单个
  python rekey.py --role 掠夺者 --chroma blue  # 强制覆盖幕色（只在确定视频是蓝幕拍的时用）
  python rekey.py --role 哥布林 --dry          # 只跑不拷
"""
import os
import sys
import json
import glob
import shutil
import argparse
import subprocess

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
EXTRACT = os.path.join(ROOT, "Tools", "pipeline", "extract.py")
DEFAULTS = json.load(open(os.path.join(ROOT, "Tools", "pipeline", "spec_defaults.json"),
                          encoding="utf-8"))


def load_json(p, default=None):
    try:
        return json.load(open(p, encoding="utf-8"))
    except Exception:
        return default


def read_ref_h(outdir):
    meta = load_json(os.path.join(outdir, "build.json")) or {}
    return meta.get("ref_h_px")

def rekey_one(outdir, dry=False, force_chroma=None, ref_height=None,
              drop_frames=None, frame_scale=None, cols=None, pick_frames=None):
    build_p = os.path.join(outdir, "build.json")
    meta = load_json(build_p)
    if not meta:
        return "skip: 没有 build.json"

    src = meta.get("src", "")
    if not os.path.exists(src):
        return f"skip: 源视频不存在 {src}"

    # 幕色：优先 build.json 记录值 → job/命令行覆盖 → spec_defaults 默认 → green
    kind = force_chroma or meta.get("chroma") \
        or DEFAULTS.get("extract", {}).get("chroma") or "green"
    print(f"  幕色 = {kind}（来源：{'命令行' if force_chroma else 'build.json' if meta.get('chroma') else '默认'}）")

    # 剔帧/补偿是「已定稿的人工修正」，必须从 build.json 继承下来，
    # 否则每次重切都会把剔除的坏帧、压回去的比例又还原回去
    dropped = meta.get("dropped_frames") or []
    fscale = meta.get("frame_scale") or {}
    if drop_frames is not None:
        dropped = drop_frames
    if frame_scale is not None:
        fscale = frame_scale

    # target-frames 必须是「剔帧前」的取样数，而且每次重切都要一模一样：
    # 取样集一变，剔帧索引就整体漂移（踩过：剔掉 #3 结果黄斑挪到 #3 上）
    pick_n = meta.get("pick_frames")
    if not pick_n:
        pick_n = int(meta.get("frames", DEFAULTS["extract"]["targetFrames"])) + len(dropped)
    if pick_frames is not None:
        pick_n = pick_frames

    args = [sys.executable, EXTRACT, "--src", src, "--outdir", outdir,
            "--cols", str(cols or meta.get("cols", DEFAULTS["extract"]["cols"])),
            "--target-frames", str(pick_n),
            "--target-height", str(DEFAULTS["sprite"]["targetHeight"]),
            "--cell-w", str(meta.get("cell_w", DEFAULTS["sprite"]["cellW"])),
            "--cell-h", str(meta.get("cell_h", DEFAULTS["sprite"]["cellH"])),
            "--feet-px", str(meta.get("feet_px", DEFAULTS["sprite"]["feetPx"])),
            "--chroma", kind]
    if dropped:
        args += ["--drop-frames", ",".join(str(i) for i in dropped)]
        print(f"  剔帧 {dropped}（来自 {'命令行' if drop_frames is not None else 'build.json'}）")
    if fscale:
        args += ["--frame-scale", ",".join("%s:%s" % (k, v) for k, v in sorted(fscale.items()))]
        print(f"  逐帧比例补偿 {fscale}（来自 {'命令行' if frame_scale is not None else 'build.json'}）")
    if ref_height:
        args += ["--ref-height", str(ref_height)]
        print(f"  共享缩放基准 ref_h_px={ref_height}（来自基准动作，保证全动作同一 scale）")
    print("  $ " + " ".join(args[1:]))
    r = subprocess.run(args, capture_output=True, text=True, encoding="utf-8", errors="replace")
    tail = "\n".join((r.stdout or "").strip().split("\n")[-6:])
    print("  " + tail.replace("\n", "\n  "))
    if r.returncode != 0:
        print((r.stderr or "").strip()[-800:])
        return "fail: extract 退出码 %s（抠像自检未过，素材没修复）" % r.returncode

    new_meta = load_json(build_p) or {}
    if new_meta.get("frames") != meta.get("frames"):
        print(f"  [info] 帧数变了：{meta.get('frames')} → {new_meta.get('frames')}，"
              f"Unity 那边 Anim 帧数需要重新装配（先跑 XxxSetup.RunAll）")

    if dry:
        return "ok(dry)"

    spec = load_json(os.path.join(outdir, "spec.json"), {}) or {}
    art_dir = (spec.get("unity") or {}).get("artDir")
    action = spec.get("action") or os.path.basename(outdir)
    if not art_dir:
        return "ok: 已重切，但 spec.json 没写 unity.artDir，跳过拷贝"

    dst_dir = os.path.join(ROOT, *art_dir.split("/"))
    os.makedirs(dst_dir, exist_ok=True)
    copied = []
    for d, f in (("Right", "sheet_R.png"), ("Left", "sheet_L.png")):
        s = os.path.join(outdir, f)
        if not os.path.exists(s):
            return f"fail: 缺 {s}"
        t = os.path.join(dst_dir, f"{action}{d}.png")
        shutil.copyfile(s, t)
        copied.append(os.path.relpath(t, ROOT).replace("\\", "/"))
    return "ok: " + ", ".join(copied)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--role", required=True)
    ap.add_argument("--only", default="")
    ap.add_argument("--dry", action="store_true")
    ap.add_argument("--ref-height", default=None, type=float,
                    help="直接钉住整体缩放基准 ref_h_px（通常传 build.json 里的历史值）："
                         "只修素材内部的逐帧比例漂移，不改整体大小")
    ap.add_argument("--shared-base", default="Idle",
                    help="角色级缩放基准动作名（默认 Idle）：先拿它的 ref_h_px，所有动作共用同一个 scale。传空字符串退回老行为（各动作各自定标 → 大小不一）")
    ap.add_argument("--pick-frames", default=None, type=int,
                    help="覆盖取样数（剔帧前）。只在需要重建取样集时手动指定")
    ap.add_argument("--cols", default=None, type=int,
                    help="覆盖精灵表列数。剔帧后帧数变了要一起改，否则会多出空格子（Unity 多一帧空白）")
    ap.add_argument("--drop-frames", default=None,
                    help="剔掉取样后指定索引的帧（逗号分隔，0 基），如 3 或 3,9。"
                         "写入 build.json 后每次重切都会继承")
    ap.add_argument("--frame-scale", default=None,
                    help="逐帧等比补偿 4:0.908,5:0.908（<1 缩小）。用于模型把某个动作里的某几帧整体画大")
    ap.add_argument("--chroma", default=None,
                    help="强制覆盖幕色 green/blue。只在确定视频就是那个幕色拍的时候用，"
                         "否则会把角色本体抠烂（默认永远听 build.json 的）")
    a = ap.parse_args()

    drop = None
    if a.drop_frames is not None:
        drop = sorted({int(x) for x in a.drop_frames.replace(",", " ").split()}) if a.drop_frames.strip() else []
    fs = None
    if a.frame_scale is not None:
        fs = {}
        for tok in a.frame_scale.replace(",", " ").split():
            k, v = tok.split(":")
            fs[int(k)] = float(v)

    role_dir = os.path.join(ROOT, "Enemy", "_outbox", a.role)
    if not os.path.isdir(role_dir):
        raise SystemExit("找不到 " + role_dir)

    dirs = sorted(d for d in glob.glob(os.path.join(role_dir, "*")) if os.path.isdir(d))
    if a.only:
        dirs = [d for d in dirs if os.path.basename(d) == a.only]

    ref = None
    if a.ref_height:
        # 显式钉住整体缩放基准：只修「素材内部的逐帧漂移」时用，
        # 避免 extract 用翻身/倒地帧重算 median 把整片放大或缩小。
        ref = float(a.ref_height)
        print(f"\n[基准] 命令行钉住 ref_h_px = {ref}（不改整体大小，只叠加逐帧补偿）")
    elif a.shared_base:
        base_dir = os.path.join(role_dir, a.shared_base)
        ref = read_ref_h(base_dir)
        if not ref:
            print(f"\n[基准] {a.shared_base} 还没有 ref_h_px，先重切它拿到基准")
            r = rekey_one(base_dir, a.dry, a.chroma)
            print("  → " + r)
            ref = read_ref_h(base_dir)
        if not ref:
            raise SystemExit("拿不到基准 ref_h_px，中止（避免又切出一套大小不一的素材）")
        print(f"\n[基准] 全角色共用 ref_h_px = {ref}（来自 {a.shared_base}）")

    bad = []
    for d in dirs:
        print(f"\n=== {a.role}/{os.path.basename(d)}")
        use_ref = None if (a.shared_base and os.path.basename(d) == a.shared_base) else ref
        r = rekey_one(d, a.dry, a.chroma, use_ref, drop, fs, a.cols, a.pick_frames)
        print("  → " + r)
        if r.startswith(("fail", "skip")):
            bad.append((os.path.basename(d), r))

    print("\n==== 汇总  ok=%d  bad=%d" % (len(dirs) - len(bad), len(bad)))
    for n, r in bad:
        print(f"  ! {n}: {r}")
    return 0 if not bad else 1


if __name__ == "__main__":
    sys.exit(main())
