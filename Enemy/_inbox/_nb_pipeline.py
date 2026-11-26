# -*- coding: utf-8 -*-
"""奶蛙 / 哥布林投弹手 剩余 clip 的 Dola 出片流水线（生成 → 查重下载 → 解码 → 抠像拼表）。

与 _dola_batch.sh 的区别：那个脚本把武士的基准图写死了，这里按「每个动作自己的基准图」走，
并且带 --skip-existing / --only，一条失败即停（额度优先，绝不盲目重试）。

用法：
  python _nb_pipeline.py --only Throw Rest Crash
  python _nb_pipeline.py --list
"""
import argparse
import os
import subprocess
import sys

BASE = os.path.dirname(os.path.abspath(__file__))
ROOT = r"E:/Unity/Project/2D ACT Demo"
PIPE = os.path.join(ROOT, "Tools/pipeline/extract.py")
PY = r"E:/anaconda3/python"
REF40 = r"E:/Unity/Project/2D ACT Demo/Enemy/豆包Seedance参考图/投喂用_pad40"
REF18 = r"E:/Unity/Project/2D ACT Demo/Enemy/豆包Seedance参考图/投喂用_pad18"

# action, 角色, 基准图, prompt, sec, cols, frames
# 2026-11-12 订正：投弹手的基准图改用 pad40 —— Dola 会**照抄参考图的构图占比**，
# pad18 那条出来主体只占画面 16%，放大 1.37 倍才能拼表，边缘发糊还可能夹带模型抽帧错误；
# 奶蛙一直用的 pad40 出来占比正常。已出的 4 条是豆包出的（豆包不吃 pad18 的小构图），不影响。
JOBS = [
    ("Stance", "奶蛙", f"{REF40}/奶蛙_02_Stance_S_pad.png", "naiwa_stance", 4, 4, 12),
    ("Throw", "哥布林热气球投弹手", f"{REF40}/投弹手_03_Throw_S_pad.png", "bomber_throw", 4, 4, 12),
    ("Rest", "哥布林热气球投弹手", f"{REF40}/投弹手_04_Rest_S_pad.png", "bomber_rest", 4, 4, 12),
    # Crash 原排产 6s/20 帧，违反「4–5s」；2026-11-12 改 5s/16 帧（4×4）
    ("Crash", "哥布林热气球投弹手", f"{REF40}/投弹手_05_Crash_D_pad.png", "bomber_crash", 5, 4, 16),
    # 2026-11-13 补：奶蛙移动逻辑三件套之 Jump。豆包 sisyphos 当日免费额度已打满
    # （Jump 第 6 条撞 fail:plan），按用户「一个账号用完了可以换一个」改走 Dola（lia yae）。
    # 与 Walk/Run 一样锁同一张 Idle 基准（唯一造型真源）、4s / 1:1 / 蓝幕 / 12f 4×3。
    ("Jump", "奶蛙", f"{REF40}/奶蛙_01_Idle_S_pad.png", "naiwa_jump", 4, 4, 12),
    ("Hurt", "奶蛙", f"{REF40}/奶蛙_01_Idle_S_pad.png", "naiwa_hurt", 4, 4, 12),
    ("Death", "奶蛙", f"{REF40}/奶蛙_01_Idle_S_pad.png", "naiwa_death", 4, 4, 12),
    ("Hurt", "哥布林热气球投弹手", f"{REF40}/投弹手_01_IdleHover_S_pad.png", "bomber_hurt", 4, 4, 12),
]


def run(cmd, log):
    print(">>", " ".join(cmd), flush=True)
    with open(log, "a", encoding="utf-8") as f:
        f.write("\n>> " + " ".join(cmd) + "\n")
        f.flush()
        p = subprocess.run(cmd, cwd=BASE, stdout=f, stderr=subprocess.STDOUT)
    print("   rc =", p.returncode, flush=True)
    return p.returncode


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--only", nargs="*", default=None)
    ap.add_argument("--list", action="store_true")
    a = ap.parse_args()

    if a.list:
        for act, ch, ref, prompt, sec, cols, frames in JOBS:
            print(f"{ch:12s} {act:8s} {sec}s -> {cols}x? / {frames}帧  ref={os.path.basename(ref)}")
        return

    sel = [j for j in JOBS if not a.only or j[0] in a.only]
    for act, ch, ref, prompt, sec, cols, frames in sel:
        outd = os.path.join(BASE, "_outbox_dola", ch, act)
        os.makedirs(outd, exist_ok=True)
        sheet = os.path.join(outd, "build", "sheet_R.png")
        log = os.path.join(BASE, "_logs", f"{ch}_{act}.log")
        print(f"\n================ {ch}/{act}  sec={sec} cols={cols} frames={frames} ================",
              flush=True)

        if os.path.exists(sheet):
            print("[skip] 已有拼表", sheet, flush=True)
            continue
        if os.path.exists(os.path.join(outd, "dola_raw.mp4")) and not os.path.exists(
                os.path.join(outd, "build")):
            print("[resume] 已有 mp4，跳过生成与下载", flush=True)
        else:
            rc = run([PY, "-u", "_gen_dola.py", "--action", act,
                      "--prompt", f"prompts/{prompt}.txt", "--ref", ref,
                      "--sec", str(sec), "--ratio", "1:1", "--chroma", "blue",
                      "--outdir", outd, "--no-download",
                      # 免费队列实测 7~22 分钟，旧默认 900s 会在出片前 kill（重发＝白烧一条）
                      "--timeout", "1800"], log)
            if rc != 0:
                print(f"[STOP] {ch}/{act} 生成失败 rc={rc}，不再继续", flush=True)
                return rc
            # 出片文案出现后，成品封面还要再挂一会儿才渲染出来（2026-11-12 实测 1~2 分钟），
            # 直接 grab 会报「没下到」→ 等一会儿再抓，最多重试 3 次。
            import time as _t
            ok = False
            for attempt in range(3):
                _t.sleep(20 if attempt else 15)
                rc = run([PY, "-u", "_dola_grab.py", "--action", act, "--outdir", outd], log)
                if rc == 0:
                    ok = True
                    break
                print(f"  [retry] {ch}/{act} 抓取第 {attempt + 1} 次失败，再等 30s", flush=True)
            if not ok:
                print(f"[STOP] {ch}/{act} 下载/查重失败", flush=True)
                return 1

        rc = run([PY, "_dola_raw.py", os.path.join(outd, "dola_raw.mp4"),
                  os.path.join(outd, "build")], log)
        if rc != 0:
            print(f"[STOP] {ch}/{act} 解码失败", flush=True)
            return rc

        rc = run([PY, PIPE, "--src", os.path.join(outd, "dola_raw.mp4"),
                  "--outdir", os.path.join(outd, "build"), "--chroma", "blue",
                  "--cols", str(cols), "--target-frames", str(frames)], log)
        if rc != 0:
            print(f"[STOP] {ch}/{act} 抽帧失败", flush=True)
            return rc
        print(f"[ok] {ch}/{act} -> {sheet}", flush=True)

    print("\nALL DONE", flush=True)
    return 0


if __name__ == "__main__":
    sys.exit(main())
