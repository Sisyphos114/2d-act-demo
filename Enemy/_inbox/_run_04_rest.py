# -*- coding: utf-8 -*-
"""04 骷髅弓手：串行跑剩余 6 条动作（生成 → 抽帧），一条做完再做下一条。

为什么不用 batch.py：batch 固化了 `_gen_ai.py`（AI 创作页），而 2026-11-15 实测那条通道已失效
（发送后跳会话页、长 prompt 被当聊天）。对话入口 `_gen.py` 才是当前唯一可用通道。
本脚本复用同一套 jobs 定义与抽帧参数（ref_h_px 取 Idle 的定标，保证 7 条角色一样大）。
"""
import json
import os
import subprocess
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
INBOX = os.path.join(ROOT, "Enemy", "_inbox")
PY = sys.executable
GEN = os.path.join(INBOX, "_gen.py")
EXTRACT = os.path.join(ROOT, "Tools", "pipeline", "extract.py")
JOBS = os.path.join(ROOT, "Tools", "pipeline", "jobs.w1_04.json")
OUTBOX = os.path.join(ROOT, "Enemy", "_outbox", "骷髅兵弓手")

SKIP = {"Idle"}          # 已出片并验收
TARGET_H = 235


def ref_height():
    p = os.path.join(OUTBOX, "Idle", "build.json")
    with open(p, encoding="utf-8") as f:
        return json.load(f)["ref_h_px"]


def main():
    jobs = json.load(open(JOBS, encoding="utf-8"))
    rh = ref_height()
    print("ref_h_px =", rh, flush=True)
    results = []
    for j in jobs:
        act = j["action"]
        if act in SKIP:
            continue
        mp4 = os.path.join(INBOX, j["char"], f"{act}.mp4")
        outdir = os.path.join(OUTBOX, act)
        print(f"\n===== {act} =====", flush=True)
        rc = subprocess.run([PY, GEN, "--ref", j["ref"], "--prompt", j["prompt"],
                             "--out", mp4, "--sec", "4", "--waits", "120",
                             "--tag", f"{j['char']}_{act}", "--chroma", "green"]).returncode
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
