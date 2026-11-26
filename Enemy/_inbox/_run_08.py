# -*- coding: utf-8 -*-
"""08 兽人弩手：串行跑 7 条动作（生成 → 抽帧）。

与 `_run_06_rest.py` 的区别（别照抄 06 那份）：
  * **幕色是蓝幕**（兽人绿皮肤，绿幕会把皮肤高光当背景吃掉）；幕色从 jobs.json 的
    `chroma` 字段读，不硬编码
  * 已出过片的动作（有 build.json + mp4）默认跳过，用 `--redo Attack` 强制重跑
  * `--target-h` 可传：矮壮型的宽高比和蝙蝠那种翼展型完全不同，先跑 Idle 用
    `Tools/pipeline/probe_bbox.py` 量出来再定，别沿用 06 的 235

用法：
    py -3 _run_08.py                     # 跑还没出片的
    py -3 _run_08.py Idle                # 只跑指定几条
    py -3 _run_08.py --redo Attack       # 强制重跑
    py -3 _run_08.py --target-h 300
"""
import argparse
import json
import os
import subprocess
import sys
import time

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
INBOX = os.path.join(ROOT, "Enemy", "_inbox")
PY = sys.executable
# 2026-11-26：改用 AI 创作入口（走「今日视频免费额度」）。
# _gen.py 是对话入口，吃的是近 7 天总额度池，11-17 就是在这个池上撞的 plan 闸门。
GEN = os.path.join(INBOX, "_gen_ai.py")
EXTRACT = os.path.join(ROOT, "Tools", "pipeline", "extract.py")
JOBS = os.path.join(ROOT, "Tools", "pipeline", "jobs.w1_08.json")
OUTBOX = os.path.join(ROOT, "Enemy", "_outbox", "兽人弩手")
QUOTA_STOP = os.path.join(ROOT, "Enemy", "_outbox", "_QUOTA_STOP.json")


def run_gen(cmd):
    """跑一条生成，实时转发日志并抓闸门关键字。

    `_gen.py` 撞额度/套餐闸门时只是 `return None`，退出码仍是 0 ——
    只能从日志里认「闸门命中：quota / plan」。撞到必须整条流水线停机。
    """
    env = dict(os.environ, PYTHONIOENCODING="utf-8")
    gate = ""
    result = ""
    p = subprocess.Popen(cmd, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                         text=True, encoding="utf-8", errors="replace",
                         bufsize=1, env=env)
    for line in p.stdout:
        sys.stdout.write(line)
        sys.stdout.flush()
        # 旧口令（_gen.py）
        if "闸门命中：plan" in line:
            gate = "plan"
        elif "闸门命中：quota" in line:
            gate = "quota"
        # 新口令（_gen_ai.py：套餐权限 / 付费积分）
        elif "blocked:plan-required" in line or "套餐权限硬阻塞" in line:
            gate = "plan"
        elif "blocked:paid-quota" in line:
            gate = "quota"
        if line.startswith("RESULT:"):
            result = line.strip()
    p.wait()
    return p.returncode, gate, result


def write_stop(gate, act):
    payload = {
        "date": time.strftime("%Y-%m-%d"),
        "at": time.strftime("%Y-%m-%d %H:%M:%S"),
        "gate": gate,
        "stuck_at": f"兽人弩手/{act}",
        "note": "免费体验套餐额度用尽。未点任何升级/订阅。换号前先归档本文件。",
    }
    with open(QUOTA_STOP, "w", encoding="utf-8") as f:
        json.dump(payload, f, ensure_ascii=False, indent=1)
    print(f"!! 已写停机标记 {QUOTA_STOP}")


def idle_ref_height():
    p = os.path.join(OUTBOX, "Idle", "build.json")
    if not os.path.exists(p):
        return None
    with open(p, encoding="utf-8") as f:
        return json.load(f)["ref_h_px"]


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("acts", nargs="*", help="只跑这些动作（留空 = 全部）")
    ap.add_argument("--redo", nargs="*", default=[], help="强制重跑的动作")
    ap.add_argument("--target-h", type=int, default=300,
                    help="抽帧统一高度；先用 probe_bbox 量宽高比再定，别沿用 06 的 235")
    a = ap.parse_args()

    want = {x.strip().lower() for x in a.acts if x.strip()}
    redo = {x.strip().lower() for x in a.redo if x.strip()}
    jobs = json.load(open(JOBS, encoding="utf-8"))
    rh = idle_ref_height()
    print(f"ref_h_px = {rh}  target_h = {a.target_h}", flush=True)

    results = []
    for j in jobs:
        act = j["action"]
        if want and act.lower() not in want:
            continue
        mp4 = os.path.join(INBOX, j["char"], f"{act}.mp4")
        outdir = os.path.join(OUTBOX, act)
        done = os.path.exists(os.path.join(outdir, "build.json")) and \
            os.path.exists(os.path.join(outdir, "sheet_L.png"))
        if done and act.lower() not in redo:
            print(f"\n===== {act} 已有成片，跳过（--redo {act} 强制重跑）", flush=True)
            results.append((act, "skip"))
            continue

        print(f"\n===== {act} =====", flush=True)
        # _gen_ai.py 不接 --chroma（幕色只在抽帧那步用）
        cmd = [PY, "-u", GEN, "--ref", j["ref"], "--prompt", j["prompt"],
               "--out", mp4, "--sec", str(j.get("sec", 4)), "--waits", "120",
               "--tag", f"{j['char']}_{act}"]
        rc, gate, result = run_gen(cmd)
        if gate:
            write_stop(gate, act)
            results.append((act, f"gate-{gate}"))
            print("\n!! 撞额度闸门，整条流水线停机（未点升级）")
            break
        if rc != 0 or not os.path.exists(mp4) or os.path.getsize(mp4) < 20000:
            print(f"!! {act} 生成失败 rc={rc} {result}", flush=True)
            results.append((act, f"gen-fail {result}".strip()))
            continue

        cmd = [PY, EXTRACT, "--src", mp4, "--outdir", outdir,
               "--cols", str(j.get("cols", 4)),
               "--target-frames", str(j.get("frames", 12)),
               "--target-height", str(a.target_h),
               "--chroma", j.get("chroma", "blue")]
        # ref_h 只锁「已在场的 Idle」；跑 Idle 本身时不能传（还没量出来）
        rh_now = rh or idle_ref_height()
        if rh_now and act != "Idle":
            cmd += ["--ref-height", str(rh_now)]
        r = subprocess.run(cmd, capture_output=True, text=True)
        tail = (r.stdout or "").strip().split("\n")[-3:]
        print(f"{act} extract rc={r.returncode} | " + " / ".join(tail), flush=True)
        results.append((act, "ok" if r.returncode == 0 else "extract-fail"))
        if act == "Idle":
            rh = idle_ref_height()
            print(f"  → Idle 已出，ref_h_px 锁成 {rh}", flush=True)

    print("\n===== 汇总 =====")
    for act, st in results:
        print(f"{act:8s} {st}")


if __name__ == "__main__":
    main()
