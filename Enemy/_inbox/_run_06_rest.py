# -*- coding: utf-8 -*-
"""06 蝙蝠：串行跑剩余动作（生成 → 抽帧），一条做完再做下一条。

与 `_run_04_rest.py` 同一套路，差别只在：
  * 飞行单位，7 条共用同一个 ref_h（取 Idle 的 build.json），保证 7 条角色大小一致
  * target_height 235 是**按最宽帧算出来的**：max 宽高比 2.11 × 235 = 496 < 512。
    `Tools/pipeline/probe_bbox.py` 量出来的数，别凭感觉调大 —— 一调大 extract 就会
    逐帧缩小超宽的帧，播起来「展翼帧小、收翼帧大」。

用法：
    py -3 Enemy/_inbox/_run_06_rest.py             # 跑 SKIP 之外的全部
    py -3 Enemy/_inbox/_run_06_rest.py Walk Run    # 只跑指定几条
"""
import json
import os
import subprocess
import sys
import time

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
INBOX = os.path.join(ROOT, "Enemy", "_inbox")
PY = sys.executable
GEN = os.path.join(INBOX, "_gen.py")
EXTRACT = os.path.join(ROOT, "Tools", "pipeline", "extract.py")
JOBS = os.path.join(ROOT, "Tools", "pipeline", "jobs.w1_06.json")
OUTBOX = os.path.join(ROOT, "Enemy", "_outbox", "蝙蝠")
QUOTA_STOP = os.path.join(ROOT, "Enemy", "_outbox", "_QUOTA_STOP.json")

SKIP = {"Idle"}          # 已出片并验收
TARGET_H = 235


def run_gen(cmd):
    """跑一条生成，实时转发日志并抓闸门关键字。

    `_gen.py` 撞额度/套餐闸门时只是 `return None`，退出码仍是 0，
    所以只能从日志里认「闸门命中：quota / plan」。撞到必须**整条流水线停机** ——
    额度是账号级共享的，继续跑下一条只会每条白等 30 分钟再失败。
    """
    env = dict(os.environ, PYTHONIOENCODING="utf-8")
    gate = ""
    p = subprocess.Popen(cmd, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                         text=True, encoding="utf-8", errors="replace",
                         bufsize=1, env=env)
    for line in p.stdout:
        sys.stdout.write(line)
        sys.stdout.flush()
        if "闸门命中：plan" in line:
            gate = "plan"
        elif "闸门命中：quota" in line:
            gate = "quota"
    p.wait()
    return p.returncode, gate


def write_stop(gate, act):
    """落停机标记。注意：此文件只按日期判定、不看账号，
    换号继续跑前必须手工归档（见 MEMORY 里的 _backup/_QUOTA_STOP_* 惯例）。"""
    payload = {
        "date": time.strftime("%Y-%m-%d"),
        "at": time.strftime("%Y-%m-%d %H:%M:%S"),
        "gate": gate,
        "stuck_at": f"蝙蝠/{act}",
        "note": "免费体验套餐额度用尽。未点任何升级/订阅。换号前先归档本文件。",
    }
    with open(QUOTA_STOP, "w", encoding="utf-8") as f:
        json.dump(payload, f, ensure_ascii=False, indent=1)
    print(f"!! 已写停机标记 {QUOTA_STOP}")


def ref_height():
    p = os.path.join(OUTBOX, "Idle", "build.json")
    with open(p, encoding="utf-8") as f:
        return json.load(f)["ref_h_px"]


def main():
    want = [a.strip().lower() for a in sys.argv[1:] if a.strip()]
    jobs = json.load(open(JOBS, encoding="utf-8"))
    rh = ref_height()
    print("ref_h_px =", rh, flush=True)
    results = []
    for j in jobs:
        act = j["action"]
        if act in SKIP:
            continue
        if want and act.lower() not in want:
            continue
        mp4 = os.path.join(INBOX, j["char"], f"{act}.mp4")
        outdir = os.path.join(OUTBOX, act)
        print(f"\n===== {act} =====", flush=True)
        cmd = [PY, "-u", GEN, "--ref", j["ref"], "--prompt", j["prompt"],
               "--out", mp4, "--sec", "4", "--waits", "120",
               "--tag", f"{j['char']}_{act}", "--chroma", "green"]
        rc, gate = run_gen(cmd)
        if gate:
            write_stop(gate, act)
            results.append((act, f"gate-{gate}"))
            print("\n!! 撞额度闸门，整条流水线停机（未点升级）")
            break
        if rc != 0 or not os.path.exists(mp4) or os.path.getsize(mp4) < 20000:
            print(f"!! {act} 生成失败 rc={rc}", flush=True)
            results.append((act, "gen-fail"))
            continue
        cmd = [PY, EXTRACT, "--src", mp4, "--outdir", outdir, "--cols", "4",
               "--target-frames", "12", "--target-height", str(TARGET_H),
               "--chroma", "green", "--ref-height", str(rh)]
        r = subprocess.run(cmd, capture_output=True, text=True)
        tail = (r.stdout or "").strip().split("\n")[-3:]
        print(f"{act} extract rc={r.returncode} | " + " / ".join(tail), flush=True)
        results.append((act, "ok" if r.returncode == 0 else "extract-fail"))
    print("\n===== 汇总 =====")
    for a, s in results:
        print(f"{a:8s} {s}")


if __name__ == "__main__":
    main()
