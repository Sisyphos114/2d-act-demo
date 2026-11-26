# -*- coding: utf-8 -*-
"""机甲（BOSS）：串行跑 11 条动作（生成 → 抽帧 → 清蓝幕残留）。

与 `_run_11.py` 的差异：
  * **蓝幕**（深军绿主体 + 青蓝光刃，绿幕会啃装甲亮部）；幕色从 jobs 的 `chroma` 读
  * `clean_green.py` 传 `--chroma blue`（2026-11-27 给它加了蓝幕判据）
  * 默认 `--target-h 300`：体高 2.1u，300px 进 Unity 后 scale≈0.90（1:1 附近最锐利），
    不像 11 号那样吃 1.03 的放大
  * Death 是 5 秒 14 帧（跪地→过载→熄火四拍），其余 4 秒

用法：
    py -3 _run_mecha.py                    # 跑还没出片的
    py -3 _run_mecha.py Slash MissileFire   # 只跑指定几条
    py -3 _run_mecha.py --redo Death        # 强制重跑
    py -3 _run_mecha.py --target-h 320      # 改统一高度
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
# 入口：_gen.py 是对话入口（11 号那批换号后 AI 创作入口只回文本，已改回对话入口）
GEN = os.path.join(INBOX, "_gen.py")
EXTRACT = os.path.join(ROOT, "Tools", "pipeline", "extract.py")
CLEAN = os.path.join(ROOT, "Tools", "pipeline", "clean_green.py")
JOBS = os.path.join(ROOT, "Tools", "pipeline", "jobs.mecha.json")
OUTBOX = os.path.join(ROOT, "Enemy", "_outbox", "机甲")
QUOTA_STOP = os.path.join(ROOT, "Enemy", "_outbox", "_QUOTA_STOP.json")


def run_gen(cmd):
    """跑一条生成，实时转发日志并抓闸门关键字（撞额度必须整条停机）。"""
    env = dict(os.environ, PYTHONIOENCODING="utf-8")
    gate = ""
    result = ""
    p = subprocess.Popen(cmd, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                         text=True, encoding="utf-8", errors="replace",
                         bufsize=1, env=env)
    for line in p.stdout:
        sys.stdout.write(line)
        sys.stdout.flush()
        if "闸门命中：plan" in line or "blocked:plan-required" in line or "套餐权限硬阻塞" in line:
            gate = "plan"
        elif "闸门命中：quota" in line or "blocked:paid-quota" in line:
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
        "stuck_at": "机甲/%s" % act,
        "note": "免费体验套餐额度用尽。未点任何升级/订阅。换号前先归档本文件。",
    }
    with open(QUOTA_STOP, "w", encoding="utf-8") as f:
        json.dump(payload, f, ensure_ascii=False, indent=1)
    print("!! 已写停机标记 %s" % QUOTA_STOP)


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
                    help="抽帧统一高度；2.1u 体高配 300px → Unity scale≈0.90")
    a = ap.parse_args()

    want = {x.strip().lower() for x in a.acts if x.strip()}
    redo = {x.strip().lower() for x in a.redo if x.strip()}
    jobs = json.load(open(JOBS, encoding="utf-8"))
    rh = idle_ref_height()
    print("ref_h_px = %s  target_h = %s" % (rh, a.target_h), flush=True)

    results = []
    for j in jobs:
        act = j["action"]
        if want and act.lower() not in want:
            continue
        chroma = j.get("chroma", "blue")
        mp4 = os.path.join(INBOX, j["char"], "%s.mp4" % act)
        outdir = os.path.join(OUTBOX, act)
        done = os.path.exists(os.path.join(outdir, "build.json")) and \
            os.path.exists(os.path.join(outdir, "sheet_L.png"))
        if done and act.lower() not in redo:
            print("\n===== %s 已有成片，跳过（--redo %s 强制重跑）" % (act, act), flush=True)
            results.append((act, "skip"))
            continue

        print("\n===== %s =====" % act, flush=True)
        cmd = [PY, "-u", GEN, "--ref", j["ref"], "--prompt", j["prompt"],
               "--out", mp4, "--sec", str(j.get("sec", 4)), "--waits", "120",
               "--tag", "mecha_%s" % act, "--chroma", chroma]
        rc, gate, result = run_gen(cmd)
        if gate:
            write_stop(gate, act)
            results.append((act, "gate-%s" % gate))
            print("\n!! 撞额度闸门，整条流水线停机（未点升级）")
            break
        if rc != 0 or not os.path.exists(mp4) or os.path.getsize(mp4) < 20000:
            print("!! %s 生成失败 rc=%s %s" % (act, rc, result), flush=True)
            results.append((act, "gen-fail %s" % result))
            continue

        cmd = [PY, EXTRACT, "--src", mp4, "--outdir", outdir,
               "--cols", str(j.get("cols", 4)),
               "--target-frames", str(j.get("frames", 12)),
               "--target-height", str(a.target_h),
               "--chroma", chroma]
        rh_now = rh or idle_ref_height()
        if rh_now and act != "Idle":
            cmd += ["--ref-height", str(rh_now)]
        r = subprocess.run(cmd, capture_output=True, text=True)
        tail = (r.stdout or "").strip().split("\n")[-3:]
        print("%s extract rc=%s | %s" % (act, r.returncode, " / ".join(tail)), flush=True)
        results.append((act, "ok" if r.returncode == 0 else "extract-fail"))

        # 蓝幕残留（腋下/腿间/刀身与身体之间夹出的蓝斑）：零额度 inpaint 两轮
        if r.returncode == 0:
            for thr in (15, 8):
                cr = subprocess.run([PY, CLEAN, "--dir", outdir,
                                     "--cols", str(j.get("cols", 4)),
                                     "--thr", str(thr), "--chroma", chroma],
                                    capture_output=True, text=True)
                print("  clean(%s) thr=%s: %s" % (chroma, thr,
                      ((cr.stdout or "").strip().split("\n")[0] or cr.stderr.strip()[:80])),
                      flush=True)
        if act == "Idle":
            rh = idle_ref_height()
            print("  → Idle 已出，ref_h_px 锁成 %s" % rh, flush=True)

    print("\n===== 汇总 =====")
    for act, st in results:
        print("%-14s %s" % (act, st))


if __name__ == "__main__":
    main()
