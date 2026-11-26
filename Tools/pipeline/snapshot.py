# -*- coding: utf-8 -*-
"""
素材快照与回滚（供夜间自动流水线 + 白天人工验收使用）

为什么需要：
  夜间自动跑「生成 → 抽帧切片 → 进 Unity」全链路，白天人工试玩。
  人工判定不合格时，要能一键把素材退回上一版，而不是重新生成（额度很贵）。

两个动作：
  snapshot  在【覆盖之前】给当前素材拍快照
  rollback  把素材退回某个快照（默认上一个）

快照内容 = 两处，成对存，回滚时才不会「半成品」：
  1) Enemy/_outbox/<角色>/<动作>/        （帧、精灵表、spec.json、status.json）
  2) Assets/Art/Enemy/<角色>/ 下属于该动作的文件（<动作>Right.png / <动作>Left.png / <动作>/*.png + .meta）

用法：
  python snapshot.py snapshot --role 哥布林 --action Walk [--tag auto-2026-10-19]
  python snapshot.py list     --role 哥布林 --action Walk
  python snapshot.py rollback --role 哥布林 --action Walk [--to 20261019-001530]
  python snapshot.py rollback --role 哥布林 --action Walk --dry-run

约定：
  - 快照目录 _history/ 永不自动清理；要手动删。
  - rollback 会先把「当前状态」另存为 pre-rollback-<ts>，所以回滚本身也可被回滚。
"""
import argparse
import json
import shutil
import sys
from datetime import datetime
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]          # E:/Unity/Project/2D ACT Demo
OUTBOX = ROOT / "Enemy" / "_outbox"
ART = ROOT / "Assets" / "Art" / "Enemy"

# 快照时排除：素材本体太大、且可从视频重算
EXCLUDE_DIRS = {"_raw", "_history", "frames_preview"}
EXCLUDE_SUFFIX = {".mp4", ".webm"}


def _ts() -> str:
    return datetime.now().strftime("%Y%m%d-%H%M%S")


def action_dir(role: str, action: str) -> Path:
    return OUTBOX / role / action


def unity_files(role: str, action: str):
    """找出 Unity 侧属于该动作的文件（含 .meta），两种布局都支持。"""
    base = ART / role
    if not base.exists():
        return []
    hits = []
    # 布局 A：Assets/Art/Enemy/<角色>/<动作>Right.png / <动作>Left.png
    for p in base.iterdir():
        if p.is_file() and p.name.startswith(action) and p.suffix.lower() in {".png", ".jpg", ".meta"}:
            hits.append(p)
    # 布局 B：Assets/Art/Enemy/<角色>/<动作>/*.png (+ .meta)
    sub = base / action
    if sub.is_dir():
        for p in sub.rglob("*"):
            if p.is_file():
                hits.append(p)
    return hits


def _copy_tree_filtered(src: Path, dst: Path):
    dst.mkdir(parents=True, exist_ok=True)
    n = 0
    for p in sorted(src.rglob("*")):
        rel = p.relative_to(src)
        if any(part in EXCLUDE_DIRS for part in rel.parts):
            continue
        if p.is_dir():
            continue
        if p.suffix.lower() in EXCLUDE_SUFFIX:
            continue
        out = dst / rel
        out.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(p, out)
        n += 1
    return n


# ---------------- snapshot ----------------

def do_snapshot(role: str, action: str, tag: str = "") -> Path:
    adir = action_dir(role, action)
    hist = adir / "_history"
    stamp = _ts()
    dest = hist / stamp

    if not adir.exists():
        print(f"[snapshot] 目录不存在，只记录 Unity 侧：{adir}")
    n_out = _copy_tree_filtered(adir, dest / "outbox") if adir.exists() else 0

    dest_u = dest / "unity"
    n_u = 0
    for p in unity_files(role, action):
        rel = p.relative_to(ROOT)
        out = dest_u / rel
        out.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(p, out)
        n_u += 1

    idx_path = hist / "INDEX.json"
    idx = json.loads(idx_path.read_text(encoding="utf-8")) if idx_path.exists() else []
    idx.append({
        "ts": stamp,
        "iso": datetime.now().isoformat(timespec="seconds"),
        "tag": tag,
        "outbox_files": n_out,
        "unity_files": n_u,
    })
    idx_path.write_text(json.dumps(idx, ensure_ascii=False, indent=2), encoding="utf-8")

    print(f"[snapshot] {role}/{action} -> _history/{stamp}  (outbox {n_out} 个, unity {n_u} 个) tag={tag or '-'}")
    if n_out == 0 and n_u == 0:
        print("[snapshot] ⚠️ 什么都没拍到，检查角色/动作名是否写对")
    return dest


# ---------------- list ----------------

def do_list(role: str, action: str):
    idx_path = action_dir(role, action) / "_history" / "INDEX.json"
    if not idx_path.exists():
        print(f"[list] {role}/{action} 没有历史快照")
        return
    idx = json.loads(idx_path.read_text(encoding="utf-8"))
    if not idx:
        print("[list] 空")
        return
    print(f"{'序号':<4}{'时间戳':<18}{'outbox':<8}{'unity':<8}tag")
    for i, e in enumerate(idx, 1):
        print(f"{i:<4}{e['ts']:<18}{e.get('outbox_files', 0):<8}{e.get('unity_files', 0):<8}{e.get('tag', '')}")


# ---------------- rollback ----------------

def do_rollback(role: str, action: str, to: str = None, dry_run: bool = False):
    hist = action_dir(role, action) / "_history"
    idx_path = hist / "INDEX.json"
    if not idx_path.exists():
        print(f"[rollback] 没有快照可回滚：{hist}")
        return 1
    idx = json.loads(idx_path.read_text(encoding="utf-8"))
    if not idx:
        print("[rollback] 快照列表为空")
        return 1

    if to:
        entry = next((e for e in idx if e["ts"] == to), None)
        if not entry:
            print(f"[rollback] 找不到快照 {to}，可用：{', '.join(e['ts'] for e in idx)}")
            return 1
    else:
        entry = idx[-1]
    stamp = entry["ts"]
    src = hist / stamp
    if not src.exists():
        print(f"[rollback] 快照目录缺失：{src}")
        return 1

    print(f"[rollback] 目标快照 {stamp} (tag={entry.get('tag','-')}, {entry.get('iso','')})")
    if dry_run:
        for p in sorted(src.rglob("*")):
            if p.is_file():
                print("   ·", p.relative_to(src))
        return 0

    # 1) 先给当前状态留后路
    do_snapshot(role, action, tag=f"pre-rollback-{_ts()}")

    # 2) outbox 回滚
    adir = action_dir(role, action)
    n = 0
    s_out = src / "outbox"
    if s_out.exists():
        for p in sorted(s_out.rglob("*")):
            if not p.is_file():
                continue
            dst = adir / p.relative_to(s_out)
            dst.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(p, dst)
            n += 1
    print(f"[rollback] outbox 还原 {n} 个文件 -> {adir}")

    # 3) Unity 侧回滚
    n = 0
    s_u = src / "unity"
    if s_u.exists():
        for p in sorted(s_u.rglob("*")):
            if not p.is_file():
                continue
            rel = p.relative_to(s_u)
            dst = ROOT / rel
            dst.parent.mkdir(parents=True, exist_ok=True)
            shutil.copy2(p, dst)
            n += 1
    print(f"[rollback] Unity 还原 {n} 个文件 -> Assets/Art/Enemy/{role}/")

    # 4) 状态文件标记
    if (adir / "status.json").exists():
        try:
            st = json.loads((adir / "status.json").read_text(encoding="utf-8"))
        except Exception:
            st = {}
        st["rolled_back_to"] = stamp
        st["rolled_back_at"] = datetime.now().isoformat(timespec="seconds")
        (adir / "status.json").write_text(json.dumps(st, ensure_ascii=False, indent=2), encoding="utf-8")

    print("[rollback] 完成。请在 Unity 里点一下窗口让它重新 import（或 Assets/Refresh）。")
    print(f"[rollback] 如果回滚错了：python Tools/pipeline/snapshot.py rollback --role {role} --action {action} --to pre-rollback 的 ts")
    return 0


def main():
    ap = argparse.ArgumentParser(description="素材快照与回滚")
    sub = ap.add_subparsers(dest="cmd", required=True)

    for name in ("snapshot", "list"):
        s = sub.add_parser(name)
        s.add_argument("--role", required=True)
        s.add_argument("--action", required=True)
        s.add_argument("--tag", default="")

    r = sub.add_parser("rollback")
    r.add_argument("--role", required=True)
    r.add_argument("--action", required=True)
    r.add_argument("--to", default=None, help="快照时间戳，默认上一个")
    r.add_argument("--dry-run", action="store_true")

    a = ap.parse_args()
    if a.cmd == "snapshot":
        do_snapshot(a.role, a.action, a.tag)
    elif a.cmd == "list":
        do_list(a.role, a.action)
    else:
        sys.exit(do_rollback(a.role, a.action, a.to, a.dry_run))


if __name__ == "__main__":
    main()
