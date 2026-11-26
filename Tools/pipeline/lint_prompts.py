# -*- coding: utf-8 -*-
"""
prompt 强制约束校验器（改 prompt 前/生成前都要过这一关）。

规则真源：Tools/pipeline/prompt_rules.json
  commonTail  -> 所有动作都要有（画面里只准有参考图中的这一个角色）
  byAction    -> 按动作类型追加（受击/破防/死亡：绝对禁止任何攻击特效）

为什么要有这个东西：
  豆包最容易在「受击」上自发加打击光效、冲击波、血滴、碎片。一旦加了，
  绿幕上全是脏像素，去绿幕阶段救不回来，整条 5 秒视频白烧一条额度。

用法：
    python Tools/pipeline/lint_prompts.py --check          # 只检查，缺段就退出码 1
    python Tools/pipeline/lint_prompts.py --fix            # 自动把缺失段补到末尾（幂等）
    python Tools/pipeline/lint_prompts.py --check --action Hurt
"""
import argparse
import glob
import json
import os
import re
import sys

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
PROMPT_DIR = os.path.join(ROOT, "Enemy", "_inbox", "prompts")
RULES_PATH = os.path.join(os.path.dirname(__file__), "prompt_rules.json")


def load_rules():
    with open(RULES_PATH, encoding="utf-8") as f:
        return json.load(f)


def action_of(path):
    """goblin_hurt.txt -> hurt ；raider_attack1.txt -> attack1 ；raider_stagger.txt -> stagger"""
    stem = os.path.splitext(os.path.basename(path))[0]
    stem = re.sub(r"^(goblin|raider|slime|penguin|archer|skeleton|orc)_", "", stem, flags=re.I)
    return re.sub(r"\d+$", "", stem).lower()


def required_for(action, rules):
    """返回该动作需要的所有约束段 [(id, text, checks)]"""
    out = []
    ct = rules.get("commonTail")
    if ct and ("*" in ct.get("appliesTo", []) or action in ct.get("appliesTo", [])):
        out.append((ct["id"], ct["text"], ct.get("check", [])))
    for blk in rules.get("byAction", []):
        for m in blk.get("match", []):
            if m.lower() in action:
                out.append((blk["id"], blk["text"], blk.get("check", [])))
                break
    return out


def missing(text, reqs):
    return [rid for rid, txt, checks in reqs
            if not all(c in text for c in checks)]


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--check", action="store_true")
    ap.add_argument("--fix", action="store_true")
    ap.add_argument("--action", default="", help="只处理这些动作，逗号分隔")
    a = ap.parse_args()

    rules = load_rules()
    files = sorted(glob.glob(os.path.join(PROMPT_DIR, "*.txt")))
    files = [f for f in files if not os.path.basename(f).startswith("_")]
    if a.action:
        want = {w.strip().lower() for w in a.action.split(",") if w.strip()}
        files = [f for f in files if action_of(f) in want]

    bad, fixed = [], []
    for f in files:
        act = action_of(f)
        reqs = required_for(act, rules)
        if not reqs:
            continue
        txt = open(f, encoding="utf-8").read().strip()
        miss = missing(txt, reqs)
        if not miss:
            print(f"  ✅ {os.path.basename(f):24s} [{act}]")
            continue
        if a.fix:
            add = [t for rid, t, c in reqs if rid in miss]
            new = txt if txt.endswith("。") else txt + "。"
            new += "".join(add)
            open(f, "w", encoding="utf-8").write(new)
            fixed.append((os.path.basename(f), miss, len(new)))
            print(f"  🔧 {os.path.basename(f):24s} [{act}] 补 {','.join(miss)} -> {len(new)} 字")
        else:
            bad.append((os.path.basename(f), act, miss))
            print(f"  ❌ {os.path.basename(f):24s} [{act}] 缺 {','.join(miss)}")

    print()
    if a.fix:
        print(f"修补 {len(fixed)} 个 prompt")
        return 0
    if bad:
        print(f"❌ {len(bad)} 个 prompt 缺强制段。修法：")
        print("   python Tools/pipeline/lint_prompts.py --fix")
        return 1
    print(f"✅ 全部 {len(files)} 个 prompt 合规")
    return 0


if __name__ == "__main__":
    sys.exit(main())
