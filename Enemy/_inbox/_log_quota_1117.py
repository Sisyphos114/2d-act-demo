# -*- coding: utf-8 -*-
"""把 11-17 这一轮（sisyphos 号）的额度使用记进账本。一次性的小脚本。"""
import json
import os

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
P = os.path.join(ROOT, "_outbox", "_quota_log.json")

d = json.load(open(P, encoding="utf-8"))
d.setdefault("days", [])
d["days"].append({
    "date": "2026-11-17",
    "account": "sisyphos",
    "generated": 9,
    "blockedByPaidGate": True,
    "ok": [
        "兽人弩手/Idle（23:52，通过，ref_h 287）",
        "兽人弩手/Walk 首批（23:57，出片但判废·双腿几乎不交替）",
        "兽人弩手/Run 首批（00:02，落 v11 节点，下载失败未取回）",
        "兽人弩手/Jump 首批（00:10，落 v11 节点，下载失败未取回）",
        "兽人弩手/Attack（00:17，通过）",
        "兽人弩手/Hurt（00:20，通过）",
        "兽人弩手/Death（00:24，通过，弩未落地·小瑕疵）",
        "兽人弩手/Run 重跑（00:28，通过）",
        "兽人弩手/Jump 重跑（00:34，出片但判废·弩被举过头顶）",
    ],
    "fail": [
        "Walk 重跑 00:36 撞 plan 闸门，视频未开始生成、未扣额度",
    ],
    "note": ("日额度不是按天清零而是积分池：sisyphos 号从 11-16 晚连跑到 11-17 00:36 才撞 plan。"
             "停机标记已归档 _backup/_QUOTA_STOP_20261117_sisyphos.json。"
             "待重跑：08/Walk（prompt 已强化迈步）、08/Jump（prompt 已锁死手臂不举高）。"),
})
json.dump(d, open(P, "w", encoding="utf-8"), ensure_ascii=False, indent=1)
print("账本天数", len(d["days"]), "最后一天", d["days"][-1]["date"])
