# -*- coding: utf-8 -*-
"""生成机甲 11 条动作的 jobs（Tools/pipeline/jobs.mecha.json）。

共同点：同一张唯一基准图、蓝幕、4 秒（Death 5 秒）。
帧数按动作复杂度给：Idle/Walk/Run/Jump/Slash/Hurt/MissileFire/MatrixFire = 12，
MissileCharge/MatrixCharge = 10（只有发射器开盖与光刃展开，不需要那么多帧），Death = 14。

用法：py -3 _build_mecha_jobs.py
"""
import json
import os

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
INBOX = os.path.join(ROOT, "Enemy", "_inbox")
REF = os.path.join(INBOX, "机甲原型", "mecha_side_idle_ref_pad.png").replace("\\", "/")
OUT = os.path.join(ROOT, "Tools", "pipeline", "jobs.mecha.json")

SPEC = [
    ("Idle", 4, 12, 4),
    ("Walk", 4, 12, 4),
    ("Run", 4, 12, 4),
    ("Jump", 4, 12, 4),
    ("Slash", 4, 12, 4),
    ("MissileCharge", 4, 10, 5),
    ("MissileFire", 4, 12, 4),
    ("MatrixCharge", 4, 10, 5),
    ("MatrixFire", 4, 12, 4),
    ("Hurt", 4, 12, 4),
    ("Death", 5, 14, 7),
]

# prompt 文件名用全小写（builder 的输出约定）
jobs = []
for act, sec, frames, cols in SPEC:
    key = act.lower()
    jobs.append({
        "char": "机甲",
        "action": act,
        "ref": REF,
        "prompt": os.path.join(INBOX, "prompts", "mecha_%s.txt" % key).replace("\\", "/"),
        "sec": sec,
        "cols": cols,
        "frames": frames,
        "chroma": "blue",
        "note": "BOSS 2.1u / 光刃 2 片" + ("／过载熄火式跪亡" if act == "Death" else ""),
    })

for j in jobs:
    assert os.path.exists(j["prompt"]), j["prompt"]
assert os.path.exists(REF), REF

with open(OUT, "w", encoding="utf-8") as f:
    json.dump(jobs, f, ensure_ascii=False, indent=1)
print("写出 %s（%d 条）" % (OUT, len(jobs)))
for j in jobs:
    print("  %-14s %ds  %2d 帧  cols=%d" % (j["action"], j["sec"], j["frames"], j["cols"]))
