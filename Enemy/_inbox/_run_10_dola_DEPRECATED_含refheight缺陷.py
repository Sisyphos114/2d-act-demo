# -*- coding: utf-8 -*-
"""10 骷髅法师（Dola 通道）：串行跑剩余动作（生成 → 抽帧 → 去绿斑）。

为什么单独一份：豆包号今日额度已打满（`_QUOTA_STOP.json` gate=quota），
Dola（豆包海外版）是独立的账号与额度池，走 `_gen_dola.py`。两边的参数名不同：

| | 豆包 `_gen.py` | Dola `_gen_dola.py` |
|---|---|---|
| 产物 | `--out <mp4 文件>` | `--outdir <目录>`，固定写 `dola_raw.mp4` |
| 幕色 | `--chroma` + 自己渲染 | `--chroma`，脚本内部 `render_prompt()` |

抽帧与去绿斑完全复用 `_run_10.py` 的那一套（extract → clean_green thr 15/8），
保证两个通道出来的帧在 Unity 里是同一口径。

用法：
    py -3 _run_10_dola.py                      # 跑还没出片的
    py -3 _run_10_dola.py Run Jump             # 只跑指定几条
    py -3 _run_10_dola.py --redo Attack        # 强制重跑
    py -3 _run_10_dola.py --target-h 190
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
CLEAN = os.path.join(ROOT, "Tools", "pipeline", "clean_green.py")
JOBS = os.path.join(ROOT, "Tools", "pipeline", "jobs.w1_10.json")
OUTBOX = os.path.join(ROOT, "Enemy", "_outbox", "骷髅法师")
QUOTA_STOP = os.path.join(ROOT, "Enemy", "_outbox", "_QUOTA_STOP.json")

# 命中即整条停机（与豆包侧同一红线：绝不代点升级/订阅）
QUOTA_WORDS = ["额度", "升级", "订阅", "不可用于创作", "免费数量", "付费"]


def run_gen(cmd, dola_dir):
    """跑一条 Dola 生成，实时转发日志。

    `_gen_dola.py` 失败时抛 SystemExit（退出码 1），闸门词存在 `_gen_log.json`
    的 `gateWords` 里。要区分「额度用尽」和「内容审核」——前者停机，后者只算本条失败。
    """
    env = dict(os.environ, PYTHONIOENCODING="utf-8")
    p = subprocess.Popen(cmd, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                         text=True, encoding="utf-8", errors="replace",
                         bufsize=1, env=env)
    tail = []
    for line in p.stdout:
        sys.stdout.write(line)
        sys.stdout.flush()
        tail.append(line.rstrip())
        if len(tail) > 400:
            tail.pop(0)
    p.wait()

    gate = ""
    words = []
    lp = os.path.join(dola_dir, "_gen_log.json")
    if os.path.exists(lp):
        try:
            words = json.load(open(lp, encoding="utf-8")).get("gateWords") or []
        except Exception:
            words = []
    if not words:
        # 日志兜底解析：`[n] done=[...] gate=['额度已用完']`
        for ln in tail:
            if "gate=[" in ln and "gate=[]" not in ln:
                seg = ln.split("gate=[", 1)[1].rstrip("] ")
                words = [w.strip(" '\"") for w in seg.split(",") if w.strip(" '\"")]
    if words:
        gate = "quota" if any(any(q in w for q in QUOTA_WORDS) for w in words) else "content"
    return p.returncode, gate, " / ".join(tail[-2:])


def write_stop(gate, act):
    payload = {
        "date": time.strftime("%Y-%m-%d"),
        "at": time.strftime("%Y-%m-%d %H:%M:%S"),
        "gate": gate,
        "channel": "dola",
        "stuck_at": f"{os.path.basename(OUTBOX)}/{act}",
        "note": "Dola 通道额度/权限闸门。未点任何升级/订阅。换号后先归档本文件。",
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
    ap.add_argument("--target-h", type=int, default=190,
                    help="抽帧统一高度；骷髅法师矮小，取 190")
    a = ap.parse_args()

    want = {x.strip().lower() for x in a.acts if x.strip()}
    redo = {x.strip().lower() for x in a.redo if x.strip()}
    jobs = json.load(open(JOBS, encoding="utf-8"))
    rh = idle_ref_height()
    print(f"通道 = DOLA | ref_h_px = {rh}  target_h = {a.target_h}", flush=True)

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

        print(f"\n===== {act} ===== (Dola)", flush=True)
        dola_dir = os.path.join(OUTBOX, f"{act}_dola")
        os.makedirs(dola_dir, exist_ok=True)
        cmd = [PY, "-u", GEN,
               "--action", f"{j['char']}_{act}",
               "--prompt", j["prompt"],
               "--ref", j["ref"],
               "--sec", str(j.get("sec", 4)),
               "--ratio", "1:1",
               "--chroma", j.get("chroma", "green"),
               "--outdir", dola_dir]
        rc, gate, result = run_gen(cmd, dola_dir)
        if gate == "quota":
            write_stop(gate, act)
            results.append((act, "gate-quota"))
            print("\n!! 撞额度/权限闸门，整条流水线停机（未点升级）")
            break
        raw = os.path.join(dola_dir, "dola_raw.mp4")
        if rc != 0 or not os.path.exists(raw) or os.path.getsize(raw) < 20000:
            print(f"!! {act} 生成失败 rc={rc} gate={gate or '-'} {result}", flush=True)
            results.append((act, f"gen-fail {gate or ''}".strip()))
            continue

        # 统一落到 inbox，与豆包通道同名，方便换通道续跑时共用 done 判定
        char_dir = os.path.join(INBOX, j["char"])
        os.makedirs(char_dir, exist_ok=True)
        mp4 = os.path.join(char_dir, f"{act}.mp4")
        if os.path.abspath(raw) != os.path.abspath(mp4):
            import shutil
            shutil.copyfile(raw, mp4)
        print(f"  mp4 → {mp4} ({os.path.getsize(mp4)} bytes)", flush=True)

        cmd = [PY, EXTRACT, "--src", mp4, "--outdir", outdir,
               "--cols", str(j.get("cols", 4)),
               "--target-frames", str(j.get("frames", 12)),
               "--target-height", str(a.target_h),
               "--chroma", j.get("chroma", "green")]
        rh_now = rh or idle_ref_height()
        if rh_now and act != "Idle":
            cmd += ["--ref-height", str(rh_now)]
        r = subprocess.run(cmd, capture_output=True, text=True)
        tail = (r.stdout or "").strip().split("\n")[-3:]
        print(f"{act} extract rc={r.returncode} | " + " / ".join(tail), flush=True)
        results.append((act, "ok" if r.returncode == 0 else "extract-fail"))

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
