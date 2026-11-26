# -*- coding: utf-8 -*-
"""重组 Docs/任务清单.md：10-21 今日块归档，写新的 10-22 今日块与 10-23 预排。"""
import io, re, sys

P = "Docs/任务清单.md"
text = io.open(P, encoding="utf-8").read()

# ---- 1. 切出旧块 ----
m21 = re.search(r"## 二、今日 · 2026-10-21（周三）(.*?)\n---\n\n## 三、明日预排 · 2026-10-22（今夜 0 点自动化执行）(.*?)\n---\n\n## 四、Backlog", text, re.S)
if not m21:
    sys.exit("anchor not found")
old_today = "## 二、今日 · 2026-10-21（周三）" + m21.group(1)
old_plan = m21.group(2)

new_today = """## 二、今日 · 2026-10-22（周四）

### 今日 OKR

**O：新远程敌人「哥布林弓手」素材落地——5 条额度全部投出，能入库的全部接进场景，付费零消耗。**

| KR | 目标 | 结果 |
|---|---|---|
| KR1 | 弓手 5 动作生成（Attack/Idle/Walk/Hurt/Death） | ⚠️ 4/5 入库；**Attack 内容 fail（帧里画了箭）** |
| KR2 | 弓手接入 Unity：controller + prefab + 入场景 + 体型 | ✅ Gameplay/1、box(0.78,1.80)@-0.08、头 0.80x、脚底零漂移 |
| KR3 | 抠像自检全过（透明 ≥80%、四角 0、残留 <2%） | ✅ 87.3~89.2% / 0 / 0.00% |
| KR4 | 付费闸门次数 = 0 | ✅ 实际下载 5 条（Hurt 首轮技术失败未耗额度，重试成功） |

### 今日任务

- [x] 夜间生成：弓手 **Idle**（蓝幕 / 20f / 1.333s，目检无箭）
- [x] 夜间生成：弓手 **Walk**（蓝幕 / 20f / 1.333s，目检无箭）
- [x] 夜间生成：弓手 **Hurt**（蓝幕 / 16f / 1.067s，首轮 prompt 校验失败未耗额度，第 2 次成功；目检无特效无飞来物）
- [x] 夜间生成：弓手 **Death**（蓝幕 / **15f** / 1.000s，去重后不足 24f；目检干净）
- [x] ~~夜间生成：弓手 Attack~~ → ⚠️ **内容判 fail**：多帧画了箭（弦上搭箭 + 飞行箭），违反「弦上无箭」红线，**未接 Unity**；已追加最高优先级禁令段并过 lint，排明日重拍
- [x] 弓手首次接入：`ArcherNPC.cs` + `ArcherSetup.cs` + `GoblinArcher.controller`（8 状态 42 转换）+ `GoblinArcher.prefab`（HP 50）+ `EnemyMount` 登记 + 入场景
- [x] 场景装配链全绿：Gameplay/1、box=(0.78,1.80)@-0.08、体型 small → scale 0.563、头 0.80x、脚底零漂移
- [x] 4 条新动作拍基线快照（tag auto-2026-10-22）+ outbox 置 integrated
- [x] 额度日志修正（Hurt 首轮技术失败 6→5 实际下载）
- [ ] **人工验收：弓手 Idle / Walk / Hurt / Death 游戏内过目**（重点：Walk 步伐、Death 15f 够不够用）@人工
- [ ] **拍板：弓手 Attack 重拍**（明日额度第 1 条；连续 2 次内容 fail 才弃）@人工
- [ ] 人工验收：掠夺者 Hurt 新帧序（删帧 003 后）@人工
- [ ] 人工验收（遗留）：哥布林 Hurt 细刀光线、掠夺者 Idle/Attack1/Attack2/Attack3、Walk（双手剑）@人工
- [ ] 拍板：掠夺者 Walk 幕色保留 or 重拍 @人工
- [ ] 拍板后才投：哥布林 Hurt 第三次 + 掠夺者 Attack3 补帧 @人工
- [ ] 掠夺者三招式 AI（`RaiderNPCAI`：横扫 0.5s / 冲撞 0.8s / 重砸 1.0s 前摇）+ 韧性破防（纯代码不烧额度）
- [ ] 箭实体：`Arrow.prefab` + `EnemyArrow.cs` + 弓手攻击 clip 松弦时刻 spawn（纯代码）
- [ ] 场景实测：哥布林 AI 全链 + 掠夺者站桩可见性

> 回滚：`E:/anaconda3/python.exe Tools/pipeline/snapshot.py rollback --role 哥布林弓手 --action <Idle|Walk|Hurt|Death>`（4 条均有基线快照）
> 弓手 Attack 的 build.json 暂存为 `build.json.REWORK-弦上有箭`，重拍时 extract 会重写。
"""

new_plan = """## 三、明日预排 · 2026-10-23（今夜 0 点自动化执行）

> 弓手 4/5 已入库。今夜额度第 1 条**必须先重拍弓手 Attack**（加固 prompt 后验证弦上无箭）。

### 1. 重拍（额度优先级从高到低）

- [ ] **哥布林弓手 Attack 重拍**（蓝幕 / 5s / 20f）——prompt 已追加「最高优先级禁令——关于箭」段，lint 17/17 过；再画箭 = 连续 2 次 fail，标弃并上报
- [ ] 哥布林 Hurt 第三次（@待拍板，未拍板不投）
- [ ] 掠夺者 Attack3 补帧 17f→24f（@待拍板，未拍板不投）

### 2. 接入 / 代码（不烧额度）

- [ ] 弓手 Attack 重拍成功 → `ArcherSetup.RunAll` 重跑 + 菜单链 1/0/3/4 + 自检
- [ ] **箭实体**：`Arrow.prefab` + `EnemyArrow.cs`（直线飞行 / IDamageable 命中 / 超时销毁）+ 发射点（按朝向镜像）+ 松弦时刻触发
- [ ] `EnemyRangedAI`：保持距离 → 前摇 → 放箭 → 冷却
- [ ] 掠夺者三招式 AI（`RaiderNPCAI`：横扫 0.5s / 冲撞 0.8s / 重砸 1.0s 前摇）+ 韧性 100 / 破防 2s
- [ ] 场景实测：哥布林 AI 全链 + 掠夺者站桩可见性 + 弓手待机可见性

> 10-24 预排：视验收结果收尾素材，重心转 O3 手感（hitstop / 震屏 / 闪白调参）。
> 注意：额度每天 5 条，白天手动补跑会挤占当晚配额。
"""

# ---- 2. 新的今日 + 预排 替换旧块 ----
text = text[:m21.start()] + new_today + "\n---\n\n" + new_plan + "\n---\n\n## 四、Backlog" + text[m21.end():]

# ---- 3. 旧 10-21 今日块归档（插在「## 五、历史归档」标题后，保持倒序） ----
archived = "\n\n### 2026-10-21（周三）· 当日面板（原样归档）\n" + old_today[len("## 二、今日 · 2026-10-21（周三）"):] + "\n> 明日预排（10-22）已执行，见上方今日块与日报 `Docs/日报/2026-10-22.md`。\n"
anchor = "## 五、历史归档\n"
idx = text.index(anchor) + len(anchor)
text = text[:idx] + archived + text[idx:]

io.open(P, "w", encoding="utf-8").write(text)
print("done")
