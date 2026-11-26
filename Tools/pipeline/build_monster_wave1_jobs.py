#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""
怪物设定_切分 · Wave 1 排片生成器（纯排产，不点火、不消耗额度）

用户 2026-11-15 拍板：
  - 每个新怪物 7 条完整基础包 Idle/Walk/Run/Jump/Attack/Hurt/Death
  - 07 兽人战士算已做（形象已复用为「掠夺者」9 动作），跳过
  - 先排片，不点火

产出：
  Enemy/怪物设定_切分/_排片/jobs.monster_wave1.plan.json   112 条总清单
  Tools/pipeline/jobs.w1_dNN.json（--day N）                某一晚的 5 条，供点火用

用法：
  python Tools/pipeline/build_monster_wave1_jobs.py              # 只看统计，不写文件
  python Tools/pipeline/build_monster_wave1_jobs.py --apply      # 落盘总清单
  python Tools/pipeline/build_monster_wave1_jobs.py --day 1     # 导出第 1 晚 5 条

⚠️ 计划文件是 **plan**，prompt 文件尚未编写。点火前必须：
  1. 为当晚 5 条写好 prompt（见 _排片总表.md 的硬禁令清单）
  2. lint_prompts.py --check 通过
  3. 再用 batch.py --jobs Tools/pipeline/jobs.w1_dNN.json --max 5
  绝不要直接拿 plan 文件跑 batch.py。
"""
import argparse
import glob
import json
import os

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
PLAN = os.path.join(ROOT, "Enemy", "怪物设定_切分", "_排片", "jobs.monster_wave1.plan.json")
GREEN_PAD = os.path.join(ROOT, "Enemy", "_inbox", "_greenscreen", "ref_pad")
BLUE_PAD = os.path.join(ROOT, "Enemy", "_inbox", "_bluescreen", "ref_pad")
PROMPT_DIR = os.path.join(ROOT, "Enemy", "_inbox", "prompts")

DAILY_CAP = 5  # Tools/pipeline/quota_policy.json

# (action, sec, cols, frames, 说明)
ACTIONS = [
    ("Idle",   4, 4, 12, "循环待机；本角色唯一造型基准，其余 6 条全部图生图复用同一张参考图"),
    ("Walk",   4, 4, 12, "循环常速移动"),
    ("Run",    4, 4, 12, "循环加速移动"),
    ("Jump",   4, 4, 12, "起跳→滞空→落地，单程不循环"),
    ("Attack", 4, 4, 12, "本职业主攻击，单程不循环"),
    ("Hurt",   4, 4, 12, "受击；受击类 v3 硬禁令（光效类 + 实体类 + 无被动触发语）"),
    ("Death",  4, 4, 16, "倒地终态，4x4=16 帧；受击类 v3 硬禁令"),
]

# (编号, 工程角色名[必须与 chroma.py ROLE_CHROMA 一致], 档, 幕色, p1 基准图文件名, 标签)
# 幕色真源：Tools/pipeline/chroma.py 的 ROLE_CHROMA，已为这 20 个怪物全部预登记。
MONSTERS = [
    ("03", "骷髅兵",   "小型", "green", "03_骷髅兵_近战_p1_pad.png",                 []),
    ("04", "骷髅弓手", "小型", "green", "04_骷髅弓手_远程_p1_pad.png",               ["ranged_bow"]),
    ("06", "蝙蝠",     "小型", "green", "06_蝙蝠_远程_p1_pad.png",                   ["flying", "ranged"]),
    ("08", "兽人弓手", "中型", "blue",  "08_兽人弓手_远程_p1_pad.png",               ["ranged_bow", "green_skin"]),
    ("09", "狼人",     "中型", "green", "09_狼人_近战_p1_pad.png",                   []),
    ("10", "骷髅法师", "中型", "green", "10_骷髅法师_远程_p1_pad.png",               ["ranged_magic"]),
    ("11", "石像魔",   "中型", "green", "11_石像魔_近战_p1_pad.png",                 []),
    ("12", "蜥蜴人",   "中型", "blue",  "12_蜥蜴人_近战远程_p1_pad.png",             ["green_skin", "ranged"]),
    ("13", "哥布林蜥", "大型", "blue",  "13_哥布林蜥_近战_p1_pad.png",               ["green_skin"]),
    ("14", "熊",       "大型", "green", "14_熊_近战_p1_pad.png",                     []),
    ("15", "岩石巨人", "大型", "green", "15_岩石巨人_近战_p1_pad.png",               []),
    ("16", "飞龙",     "大型", "green", "16_飞龙_远程_p1_pad.png",                   ["flying", "ranged"]),
    ("17", "森林守卫", "BOSS", "blue",  "17_森林守卫_近战范围_p1_pad.png",           ["green_skin", "aoe"]),
    ("18", "亡灵骑士", "BOSS", "green", "18_亡灵骑士_近战召唤_p1_pad.png",           ["summon"]),
    ("19", "冰霜巨龙", "BOSS", "green", "19_冰霜巨龙_远程_p1_pad.png",               ["flying", "ranged", "blue_body"]),
    ("20", "魔女",     "BOSS", "green", "20_魔女_双生克鲁鲁参考远程召唤_p1_pad.png", ["ranged_magic", "summon"]),
]

ACTION_NOTE = {
    "ranged_bow": "远程弓手：箭做独立实体由代码 spawn；弓留在角色身上；参考图与每一帧的弦上绝不能带箭。",
    "ranged_magic": "远程法术：弹体/光弹做独立实体由代码 spawn，帧里不画飞行物；只画施法姿态。",
    "ranged": "远程：投射物做独立实体由代码 spawn，帧里不画飞行物。",
    "flying": "飞行单位：Walk/Run/Jump 用「悬停振翅 / 加速前飞 / 振翅上升」语义实现，动作名仍保持 7 条统一；脚底基线按悬停高度统一。",
    "green_skin": "绿皮角色锁蓝幕（用户硬规则，整套 7 条同一幕色，不中途换幕）。",
    "blue_body": "蓝色主体用绿幕（蓝幕会吃掉蓝色皮肤亮部）。",
    "aoe": "范围攻击：AoE 特效由代码生成，帧里只画角色自身蓄力/挥击姿态，不加冲击波。",
    "summon": "召唤物由代码 spawn，帧里不画第二个角色/召唤物（通用单角色禁令同样生效）。",
}


def build():
    jobs = []
    seq = 0
    for num, char, tier, chroma, pad_name, tags in MONSTERS:
        pad_root = BLUE_PAD if chroma == "blue" else GREEN_PAD
        ref = os.path.join(pad_root, pad_name).replace("\\", "/")
        if not os.path.isfile(ref):
            raise SystemExit("缺基准图: " + ref)

        tag_note = " ".join(ACTION_NOTE[t] for t in tags)
        for action, sec, cols, frames, act_note in ACTIONS:
            seq += 1
            batch_no = (seq - 1) // DAILY_CAP + 1
            prompt_name = "w1_%s_%s.txt" % (num, action.lower())
            note = act_note
            if tag_note:
                note += " ｜ " + tag_note
            if action in ("Hurt", "Death"):
                note += " ｜ 受击硬禁令见 _排片总表.md，写 prompt 前先读 prompt_rules.json v3"
            jobs.append({
                "char": char,
                "action": action,
                "ref": ref,
                "prompt": (os.path.join(PROMPT_DIR, prompt_name)).replace("\\", "/"),
                "sec": sec,
                "cols": cols,
                "frames": frames,
                "chroma": chroma,
                "_num": num,
                "_tier": tier,
                "_seq": seq,
                "_day": batch_no,
                "_promptStatus": "planned",
                "_planOnly": True,
                "_note": note,
            })
    return jobs


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--apply", action="store_true", help="落盘 112 条总清单")
    ap.add_argument("--day", type=int, default=0, help="导出第 N 晚的 5 条到 Tools/pipeline/jobs.w1_dNN.json")
    a = ap.parse_args()

    jobs = build()
    days = max(j["_day"] for j in jobs)
    print("怪物 %d 个 × 动作 %d 条 = %d 条 job；按 dailyCap=%d 分 %d 晚"
          % (len(MONSTERS), len(ACTIONS), len(jobs), DAILY_CAP, days))
    print("幕色: 绿幕 %d 条 / 蓝幕 %d 条"
          % (sum(1 for j in jobs if j["chroma"] == "green"),
             sum(1 for j in jobs if j["chroma"] == "blue")))
    print("第 1 晚: " + ", ".join("%s/%s" % (j["_num"], j["action"]) for j in jobs if j["_day"] == 1))

    if a.apply:
        os.makedirs(os.path.dirname(PLAN), exist_ok=True)
        with open(PLAN, "w", encoding="utf-8") as f:
            json.dump(jobs, f, ensure_ascii=False, indent=1)
        print("已写 " + PLAN)

    if a.day:
        day_jobs = [j for j in jobs if j["_day"] == a.day]
        if not day_jobs:
            raise SystemExit("第 %d 晚没有任务（共 %d 晚）" % (a.day, days))
        out = os.path.join(HERE, "jobs.w1_d%02d.json" % a.day)
        # 去掉排产元数据再交给 batch.py，避免把计划字段带进生成流程
        clean = [{k: v for k, v in j.items() if not k.startswith("_")} for j in day_jobs]
        with open(out, "w", encoding="utf-8") as f:
            json.dump(clean, f, ensure_ascii=False, indent=1)
        print("已导出第 %d 晚 %d 条 -> %s" % (a.day, len(clean), out))
        print("⚠️ 点火前先写好这 %d 条 prompt 并跑 lint_prompts.py --check" % len(clean))


if __name__ == "__main__":
    main()
