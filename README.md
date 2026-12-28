# 2D ACT Demo ｜ Unity 2D 横版动作 · 战斗手感原型

个人项目（2026.09 – 至今）：从「砍上去要有重量」倒推的一套 2D 横版动作系统。给每一招定义**前摇 / 受击硬直 / 取消窗口**，用**输入缓冲、Hitstop（卡肉）、受击位移与屏幕震动**叠反馈层次，再自己写 FSM 与 Hitbox / Hurtbox 判定把帧参数跑起来验证。

**▶ 实机演示（2 分 25 秒）**：<https://www.bilibili.com/video/BV1DUy3z5EMn/>

![2D ACT Demo 封面](docs/images/act_cover.jpg)

![2D ACT Demo 实机：无敌帧区间演示](docs/images/act_gameplay.jpg)

## 做了什么

| 模块 | 内容 |
|---|---|
| 手感与反馈 | 攻击三段连击、闪避无敌帧、输入缓冲、攻击取消、击退、Hitstop（卡肉）、屏幕震动、受击闪白 |
| 战斗判定 | Hitbox / Hurtbox 多段判定、帧数据驱动、攻击范围与伤害数值、玩家与敌人生命 / 耐力 / 韧性（Poise） |
| 敌人 AI | 巡逻 / 追击 / 攻击状态机；弓手弹道、哥布林、史莱姆、掠夺者、武士、机甲 BOSS 等多单位；箭矢弹反、冰冻、灼烧、地震等状态与法术交互 |
| 场景与美术 | RuleTile / RealTile 快速铺图；水面反射、水下染色等自定义 Shader；轻像素风场景 |
| 素材管线 | AI 像素素材流水线：参考图定为造型真源 → AI 出片 → 逐帧提取 / 抠像 / 切片 → 接入 Unity 动画（`Tools/pipeline/`） |

## 工程结构

| 路径 | 说明 |
|---|---|
| `Assets/Scripts/AI/` | 敌人感知、移动、决策与各兵种 Brain（`EnemyAgentBase` + XxxBrain） |
| `Assets/Scripts/Combat/` | 判定与反馈：`HitStop`、`CameraShake`、`CombatFeedback`、`EnemyHealth`、`EnemyPoise`、各类弹道 / 状态效果 |
| `Assets/Scripts/Level/` | 关卡流程、区域、波次、招募与召唤单位（LevelRush 原型阶段沉淀，见下） |
| `Assets/Scripts/Play/` | 可操作角色、角色切换、机甲骑乘 |
| `Assets/Editor/` | 编辑器工具：Actor 装配、敌人挂载、波次探针等 |
| `Tools/pipeline/` | 精灵图流水线：抽帧、抠像、切片、重建 meta、体型表、prompt 校验 |
| `Docs/` | 策划与设计文档：打击感与卡肉、敌人 AI 设计、生命 / 耐力 / 韧性策划案等 |
| `Enemy/` | 敌人设定、动作设计与出片 prompt（媒体中间产物不入库） |

## 打开方式

1. 安装 **Unity 2022.3.62f3c1**（2022.3 LTS）。
2. 用 Unity Hub 打开仓库根目录，等待 Library 重建。
3. 主场景：`Assets/Scenes/World_Demo.unity`。

> 仓库不含 `Library/`、`Temp/`、视频原片与抽帧中间产物（合计约 11 GB，留在本地）；角色与敌人精灵保留在 `Assets/Art/` 中，可直接运行。

## 说明

- 项目从 2026.12 起在同一个 Unity 工程里衍生出了新项目 **LevelRush（2D 动作 × 卡牌会战玩法原型）**，因此 `Assets/Scripts/Level/`、`Assets/Scripts/Play/` 与 `Assets/Resources/` 中保留有该阶段的脚本与资源；LevelRush 独立仓库：<https://github.com/Sisyphos114/levelrush>
- 美术：角色 / 敌人精灵主要由 AI 视频流水线产出后逐帧对齐接入，基础场景与特效素材来自免费像素资源包。

---

作者：戴润民（Sisyphos） · 游戏策划（战斗 / 系统） · 作品集：<https://sisyphos114.github.io/portfolio/>
