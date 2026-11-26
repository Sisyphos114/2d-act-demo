# -*- coding: utf-8 -*-
"""10 骷髅法师：串行跑 7 条动作（生成 → 抽帧）。

与 `_run_08.py` 的区别：
  * **幕色是绿幕**（白骨+灰蓝斗篷，无绿皮，绿幕安全）；幕色从 jobs.json 的
    `chroma` 字段读，不硬编码
  * 出片入口用 `_gen_ai.py`（AI 创作 = 今日免费额度），不用对话入口
  * 已出过片的动作（有 build.json + mp4）默认跳过，用 `--redo Attack` 强制重跑
  * `--target-h` 是抽帧后的统一角色高度：参考图 h_ratio 0.399（409/1024），矮小法师取 190，
    与 08 一致；出片后按 contact.png 逐帧复核有没有裁切

用法：
    py -3 _run_10.py                     # 跑还没出片的
    py -3 _run_10.py Idle                # 只跑指定几条
    py -3 _run_10.py --redo Attack       # 强制重跑
    py -3 _run_10.py --target-h 190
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
# 2026-11-26 19:45 改回对话入口：换号后（用户519923）AI 创作入口在视频模式下
# 只回文本、根本不进队列（27 字短 prompt 也回文本），同一条 prompt 走对话入口
# 参数确认卡正常、能排队。GEN 两个脚本的参数完全兼容，只切常量即可。
GEN = os.path.join(INBOX, "_gen.py")
EXTRACT = os.path.join(ROOT, "Tools", "pipeline", "extract.py")
CLEAN = os.path.join(ROOT, "Tools", "pipeline", "clean_green.py")
JOBS = os.path.join(ROOT, "Tools", "pipeline", "jobs.w1_10.json")
OUTBOX = os.path.join(ROOT, "Enemy", "_outbox", "骷髅法师")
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
        "stuck_at": f"{os.path.basename(OUTBOX)}/{act}",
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
               "--tag", f"{j['char']}_{act}",
               "--chroma", j.get("chroma", "green")]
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
               "--chroma", j.get("chroma", "green")]
        # ref_h 只锁「已在场的 Idle」；跑 Idle 本身时不能传（还没量出来）
        rh_now = rh or idle_ref_height()
        if rh_now and act != "Idle":
            cmd += ["--ref-height", str(rh_now)]
        r = subprocess.run(cmd, capture_output=True, text=True)
        tail = (r.stdout or "").strip().split("\n")[-3:]
        print(f"{act} extract rc={r.returncode} | " + " / ".join(tail), flush=True)
        results.append((act, "ok" if r.returncode == 0 else "extract-fail"))

        # 绿幕 + 灰白毛：腋下/腿间/腰侧会夹出一圈渗绿（实测 2.17%，骷髅兵 4.36% 同量级）。
        # 零额度修：clean_green 按 G-max(R,B) 判据 inpaint 两轮（15 再 8），
        # 跑完重建 sheet_R/L + contact。必须在 extract 之后做，否则会被重抽覆盖。
        if r.returncode == 0:
            for thr in (15, 8):
                cr = subprocess.run([PY, CLEAN, "--dir", outdir,
                                     "--cols", str(j.get("cols", 4)),
                                     "--thr", str(thr)],
                                    capture_output=True, text=True)
                print(f"  clean_green thr={thr}: "
                      + ((cr.stdout or "").strip().split("\n")[0] or cr.stderr.strip()[:80]),
                      flush=True)
        if act == "Idle":
            rh = idle_ref_height()
            print(f"  → Idle 已出，ref_h_px 锁成 {rh}", flush=True)

    print("\n===== 汇总 =====")
    for act, st in results:
        print(f"{act:8s} {st}")


if __name__ == "__main__":
    main()
