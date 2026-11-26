# 每日动作生产流水线 · 执行记录

## 2026-10-18（首跑）

- **收盘**：跳过。`_inbox` 角色目录为空；根目录的 `NN_角色_定位.png` 是设定图，非动作素材。
- **入库**：无。**失败**：无。**产出**：`Docs/日报/2026-10-18.md`。

## 2026-10-19（夜间一条龙，首次完整跑通）

- 哥布林 Walk + Attack 生成/切片/装配/自检全部成功；2 条免费额度全部有效，付费未动。
- 修 8 个环境坑（popover 盖输入框、滑轨几何、CDP 崩链、画布绿底、排序层、碰撞箱、体型、幕色）。
- **阻塞**：掠夺者参考图选型待用户确认。

## 2026-10-20（生产班，5 条额度跑满且未撞闸门）

- **收盘**：哥布林 Hurt 重做（16f）+ 掠夺者 Idle / Attack1 / Attack2 / Attack3（20/20/20/17f）全部入库。
  掠夺者 5/8；两个敌人都已进 `SampleScene/NPCs`，`Gameplay/1`、box 贴脚底、体型 0.80x / 1.15x。
- **额度**：5 条免费额度全有效，**付费闸门 0 次**（dailyCap 仍 5，规则要连续 3 天未撞才 +1）。
  5 次技术性失败全在发送前或抽帧阶段，零额度损失。
- **新代码**：`Assets/Scripts/RaiderNPC.cs`、`Assets/Editor/RaiderSetup.cs`（菜单 Tools/掠夺者/1、2），
  `Raider.controller`（10 状态）+ `Raider.prefab`（HP240），`EnemyMount.Entries` 加一行。
- **产出**：`Docs/日报/2026-10-20.md`；看板 / 任务清单 / BOOTSTRAP §3+§5 已更新。
- **待拍板**：哥布林 Hurt 残留 3 处细刀光线；掠夺者 Attack3 只有 17f；掠夺者 Walk 是否双手剑。
- **下次注意**：
  - 跑场景装配菜单前先确认活跃场景是 `SampleScene`（这次误写进 `Town_Prefab_Test`，已修正）。
  - 重跑 extract 前先把 `_raw` 改名，否则 98 张批量删除会被宿主 safe-delete 拦下判 fail。
- **派单（10-21）**：掠夺者 Hurt / Stagger / Death（蓝幕）→ 8 动作齐；余 2 条待拍板。

## 2026-10-21（夜间生产班：掠夺者 8/8 收官）

- **入库 3 条**：掠夺者 Hurt（16f，⚠️破洞 8.74% 已回填待目检）/ Stagger（20f）/ Death（23f），
  全部 integrated；controller 升 16 状态；场景自检全绿（Gameplay/1、0.91×1.80、1.15x、零漂移）。
- **额度**：实际下载 3 条 / cap 5，付费闸门 0 次；余 2 条留给拍板项未投。
- **新能力**：0 点 Unity 没开时自动化会命令行拉起编辑器（~2 分钟）等 MCP 桥接，再跑装配链。
- 产出：`Docs/日报/2026-10-21.md`；任务清单 / 看板 / BOOTSTRAP §3+§5 已更新；3 条均有快照可回滚。
- 待人工：验收 3 条新素材（重点 Hurt）+ 遗留拍板 4 项。

## 2026-10-22（夜间生产班：弓手 4/5 入库，Attack 画箭判 fail）

- **额度**：实际下载 5 / 5，付费闸门 0 次；Hurt 首轮 `fail:prompt-not-in-bubble`（发送前零损失），重试成功。
- **入库 4 条 + 首次接入**：弓手 Idle 20f / Walk 20f / Hurt 16f / Death 15f（蓝幕，透明 87.3~89.2%、破洞 0%），
  新增 ArcherNPC.cs + ArcherSetup.cs，controller 8 状态，入场景 x=10，全绿（Gameplay/1、box(0.78,1.80)、头 0.80x / scale 0.563）；快照 tag auto-2026-10-22。
- **Attack 内容 fail**：模型无视禁令画箭（弦上搭箭+飞行箭）→ 未接 Unity，status=failed，
  build.json 暂存 `build.json.REWORK-弦上有箭`；prompt 加「最高优先级禁令——关于箭」段，排 10-23 第 1 条重拍。
- 文档：日报 2026-10-22.md / 任务清单（10-21 归档）/ 看板 / BOOTSTRAP §3+§5 已更新。
- 新坑：MCP execute_code 里 `Type.GetType` 查不到业务类型，要遍历 AppDomain。

## 2026-10-23（夜间生产班：弓手 Attack 重拍入库，弓手 5/5 齐）

- **入库 1 条**：弓手 Attack（蓝幕 19f / 1.267s）重拍成功并接进 Unity，弦上无箭双检通过
  （目检 + 前景波动定量 4.9% vs 旧画箭表 21%）；controller 10 状态、Gameplay/1、头 0.80x，全绿；快照 auto-2026-10-23。
- **额度**：实际下载 1/5，闸门 0 次；余 4 条未投（拍板项未批）。
- **两次故障**：①batch 复用带箭旧 mp4（重拍前必须归档 mp4 + `_raw` + status 改回 failed，见 §5.22）
  ②连续 2 次 fail:timeout＝二次确认发送点击未生效，用新脚本 `_resume_confirm.py` 续跑补发成功（§5.23），零额度损失。
- 文档：日报 2026-10-23 / 任务清单（10-22 归档）/ 看板 / BOOTSTRAP §3+§5 已更新。
- 待人工：弓手 5 动作游戏内验收；今日代码班做箭实体 + ArcherBrain。

## 2026-10-25（夜间生产班：掠夺者 Backstep 一次通过全链）

- **入库 1 条**：掠夺者 Backstep 后撤步闪避（蓝幕 16f/1.067s，透明 87.0%/破洞 0%）；
  `rekey --shared-base Idle` 后 scale 0.8131 与 8 动作一致；controller 升 18 状态/272 转换；
  场景全绿（Gameplay/1、box(0.93,1.84)@-0.07、头 1.15x、脚底三敌全 -8.9766 零漂移、0 error CS）。
  快照 auto-2026-10-25；status=integrated。
- **代码**：ActionId.Backstep=8 + `EnemyAgentBase.ActionDodge`（TryDodge 专用动作兜底 Walk）+ RaiderBrain 覆写；
  **三个 RunAll 收尾补挂 EnemyAIBind.BindAll()（防 Brain 被抹，根治落地并实测生效）**。
- **额度**：1/5（`--only Backstep`；史莱姆 P3 范围锁外不投），闸门 0 次，0 技术失败。
- **新坑**：batch 不带 --only 会把 pending 的范围锁外 job 也投出去，范围锁外必须 --only 或改队列。
- 文档：日报 2026-10-25 / 任务清单（10-24 归档）/ 看板 / BOOTSTRAP §3 已更新。
- 待人工：Backstep 游戏内验收；遗留拍板 4 项（弓手 f16 / 哥布林 Hurt 斜线 / Attack3 手感 / Walk 幕色）。

## 2026-10-26（夜间生产班：哥布林 Hurt 第 4 版收官 + 共享基准补账）

- **入库 1 条**：哥布林 Hurt 第 4 次（绿幕 16f/1.067s，透明 87.5%）——第 4 版 prompt 加「线段与笔触（不限颜色）」
  封闭式禁令，v3 灰白斜线消失，512 原格放大目检 16 帧 PASS。已接 Unity 全绿（Gameplay/1、
  box(0.91,1.83)@-0.07、头 0.80x、脚底 -8.977 零漂移、Brain 全在）。
- **附带**：哥布林 5 动作统一共享基准 ref_h 284.5 / scale 0.826（老 4 动作是旧 schema 无基准，
  rekey 自动先重切 Idle 建基准；Death cols 5→6）。快照 before-reshoot / before-sharedbase / intake 三连。
- **额度**：1/5（`--only Hurt --max 1` 锁死；发现 --only 按动作名匹配所有角色，史莱姆 Hurt 被上限拦下），闸门 0 次。
- 坑：活跃场景开工又是 World_Demo（坑 33 第 3 次）。两个新坑入 BOOTSTRAP §5（31b/31c）。
- 文档：日报 2026-10-26 / 任务清单 / 看板 / BOOTSTRAP §3+§5 已更新。
- 待人工：哥布林 Hurt 第 4 版游戏内验收；弓手 f16 拍板；遗留拍板不变。
