# -*- coding: utf-8 -*-
"""浣熊浪人：走 Dola 通道跑剩余动作（生成 → 抽帧 → 清绿斑）。

为什么另写一份而不是改 `_run_raccoon.py`：
  * Dola 出片是 hvc1(HEVC)，本机 ffmpeg 解不了 → extract 必须 `--decoder auto`
  * **Dola 照抄参考图的构图占比**，角色在原片里比豆包大 25%（377 vs 301），
    所以 extract **不能传 `--ref-height`**（那是豆包侧的 Idle 基准），
    要让本片自己定标、成品高度统一到 `--target-height`
  * Dola 成片名字固定 `dola_raw.mp4`，且成功后要顺手清绿斑（参考图肢体缝隙带绿）

用法：
    py -3 _run_raccoon_dola.py                # 跑所有未完成的
    py -3 _run_raccoon_dola.py Jump Hurt      # 只跑指定动作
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
GEN = os.path.join(INBOX, "_gen_dola.py")
EXTRACT = os.path.join(ROOT, "Tools", "pipeline", "extract.py")
CLEANG = os.path.join(ROOT, "Tools", "pipeline", "clean_green.py")
JOBS = os.path.join(ROOT, "Tools", "pipeline", "jobs.raccoon.json")
OUTBOX = os.path.join(ROOT, "Enemy", "_outbox", "浣熊浪人")
DOLA_OUT = os.path.join(INBOX, "_outbox_dola", "浣熊浪人")
QUOTA_STOP = os.path.join(ROOT, "Enemy", "_outbox", "_QUOTA_STOP.json")

# Dola 侧的闸门文案（_gen_dola.py 的 GATE_WORDS 命中后会直接打印出来）
# 2026-11-17 补：Jump 那次页面回的是「无法生成视频。你的输入可能包含违规内容。请修改后重试。」
# —— 既不在原词表里，也不是真违规（网络差/服务异常也会回这句兜底），
# 结果是脚本空等 18 分钟。单列一组「软失败」词：命中即停这条、不写全局停机标记。
GATE_MARK = ["额度已用完", "今日视频生成免费数量", "今日免费额度", "额度不足",
             "升级会员", "升级正式", "不可用于创作", "内容不合规",
             "审核未通过", "敏感"]
SOFT_FAIL = ["无法生成视频", "可能包含违规内容", "请修改后重试"]


def run_stream(cmd, gate_words):
    """逐行转发输出并抓闸门关键字。返回 (rc, gate_hit)。"""
    env = dict(os.environ, PYTHONIOENCODING="utf-8")
    p = subprocess.Popen(cmd, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                         text=True, encoding="utf-8", errors="replace",
                         bufsize=1, env=env)
    gate = ""
    for line in p.stdout:
        sys.stdout.write(line)
        sys.stdout.flush()
        if not gate:
            for w in gate_words:
                if w in line:
                    gate = w
                    break
    p.wait()
    return p.returncode, gate


def write_stop(gate, act):
    payload = {
        "date": time.strftime("%Y-%m-%d"),
        "at": time.strftime("%Y-%m-%d %H:%M:%S"),
        "gate": f"dola:{gate}",
        "stuck_at": f"浣熊浪人/{act}",
        "note": "Dola 撞额度/审核闸门。未点任何升级/订阅。换号前先归档本文件。",
    }
    with open(QUOTA_STOP, "w", encoding="utf-8") as f:
        json.dump(payload, f, ensure_ascii=False, indent=1)
    print(f"!! 已写停机标记 {QUOTA_STOP}", flush=True)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("acts", nargs="*", help="只跑这些动作（留空 = 全部）")
    ap.add_argument("--redo", nargs="*", default=[])
    ap.add_argument("--target-h", type=int, default=300)
    ap.add_argument("--timeout", type=int, default=1200, help="单条等出片上限（秒）")
    a = ap.parse_args()

    want = {x.strip().lower() for x in a.acts if x.strip()}
    redo = {x.strip().lower() for x in a.redo if x.strip()}
    jobs = json.load(open(JOBS, encoding="utf-8"))

    results = []
    for j in jobs:
        act = j["action"]
        if want and act.lower() not in want:
            continue
        outdir = os.path.join(OUTBOX, act)
        done = os.path.exists(os.path.join(outdir, "build.json")) and \
            os.path.exists(os.path.join(outdir, "sheet_L.png"))
        if done and act.lower() not in redo:
            print(f"\n===== {act} 已有成片，跳过（--redo {act} 强制重跑）", flush=True)
            results.append((act, "skip"))
            continue

        print(f"\n===== {act} =====", flush=True)
        ddir = os.path.join(DOLA_OUT, act)
        os.makedirs(ddir, exist_ok=True)
        mp4 = os.path.join(ddir, "dola_raw.mp4")
        if os.path.exists(mp4) and act.lower() not in redo:
            print(f"  复用已下载的 {mp4}", flush=True)
        else:
            cmd = [PY, "-u", GEN, "--action", act, "--prompt", j["prompt"],
                   "--ref", j["ref"], "--sec", str(j.get("sec", 4)),
                   "--chroma", j.get("chroma", "green"), "--outdir", ddir,
                   "--timeout", str(a.timeout)]
            rc, gate = run_stream(cmd, GATE_MARK)
            if gate:
                write_stop(gate, act)
                results.append((act, f"gate:{gate}"))
                print("\n!! 撞闸门，整条流水线停机（未点升级）", flush=True)
                break
            if rc != 0 or not os.path.exists(mp4) or os.path.getsize(mp4) < 20000:
                print(f"!! {act} 生成失败 rc={rc}", flush=True)
                results.append((act, "gen-fail"))
                continue

        # 抽帧：**不传 --ref-height**（Dola 构图占比不同，用本片自己定标）
        cmd = [PY, EXTRACT, "--src", mp4, "--outdir", outdir,
               "--cols", str(j.get("cols", 4)),
               "--target-frames", str(j.get("frames", 12)),
               "--target-height", str(a.target_h),
               "--chroma", j.get("chroma", "green"),
               "--decoder", "auto"]
        r = subprocess.run(cmd, capture_output=True, text=True)
        tail = (r.stdout or "").strip().split("\n")[-3:]
        print(f"{act} extract rc={r.returncode} | " + " / ".join(tail), flush=True)
        if r.returncode != 0:
            results.append((act, "extract-fail"))
            continue

        # 清绿斑（参考图肢体缝隙带来的绿，量级 3~4%）
        r2 = subprocess.run([PY, CLEANG, "--dir", outdir, "--cols", str(j.get("cols", 4))],
                            capture_output=True, text=True)
        print(f"{act} clean_green rc={r2.returncode} | "
              + (r2.stdout or "").strip().replace("\n", " ")[:120], flush=True)
        results.append((act, "ok"))

    print("\n===== 汇总 =====")
    for act, st in results:
        print(f"{act:12s} {st}")


if __name__ == "__main__":
    main()
