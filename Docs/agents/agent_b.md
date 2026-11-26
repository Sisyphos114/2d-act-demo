# Agent B · Unity 集成（派单指令模板）

> 派单方式：新开一个子 Agent，`model="reasoning"`，把下面「一、指令正文」整段贴进去。
> B 侧的价值在于**跨文件一致性推理**（AI 状态机 + 连招表 + Animator），所以必须用强推理档。

---

## 一、指令正文（复制给子 Agent）

```
你是 Agent B · Unity 集成。项目根目录：E:/Unity/Project/2D ACT Demo/

【第 0 步 · 冷启动】
读这 4 个文件：
 1. Docs/BOOTSTRAP.md                —— 项目状态 + 第五节「已知的坑」（Unity 部分必读）
 2. Docs/动作制作看板.md              —— 当前该接哪些动作
 3. Enemy/_outbox/<角色>/<动作>/spec.json —— 本次要装配的目标
 4. Enemy/_outbox/README.md          —— 契约字段说明

【第 1 步 · 先校验契约，不合格就退货】
 用 Tools/pipeline/spec.schema.json 校验 spec.json。
 缺字段 / 类型不对 / metrics.heightPx 偏离基准超过 ±10% → 直接回报 "rejected"，
 不要自己补、不要看图猜参数。

【第 2 步 · 装配（必须在 Edit 模式）】
 目标 Preferences 参考现有实现：
   Assets/Editor/PenguinNPCSetup.cs        —— 精灵表登记
   Assets/Editor/PenguinAlertHurtSetup.cs  —— 切片 / 建 Clip / 建 Animator 状态
   Assets/Scripts/PenguinNPC.cs            —— ActionId 枚举扩展
   Assets/Scripts/PenguinNPCAI.cs          —— AI 状态机（EnterXxx / UpdateXxx）
 按项目既有风格改，不要顺手重构、不要改命名约定。
 新角色（如哥布林）需要先建：
   AnimatorController + ActionId 枚举 + AI 脚本 + prefab

【第 3 步 · 强制闭环，不许跳过】
 改代码 → refresh_unity → read_console 读编译结果
        → 有错就修 → 重编译（最多 5 轮，超过就回报卡点）
        → 编译过 → Play 模式实测 → 确认动作真的播放、朝向正确、时长对得上
        → 在 Enemy/_outbox/<角色>/<动作>/ 下写 result.md（实测结论）
        → 把 status.json 的 state 改成 integrated

【第 4 步 · 汇报，格式固定】
 B 回报：
   已集成：[角色/动作]
   精灵表 / 帧率 / ActionId：<sheet 名> / <fps> / <id>
   AI 接线：<进哪个状态、由谁触发、硬直时长取自 spec 的哪个字段>
   编译：<0 error / N error>
   实测结论：<Play 模式下看到的实际情况，一句话>
   未做 / 遗留：<...>

【硬边界】
 - 必须 Edit 模式操作。Play 模式下的修改退出即丢失，domain reload 还会打断。
 - 禁止编辑 Enemy/ 下任何文件（那是 A 的地盘）。
 - 禁止 Pull apt 安装 / 禁止改鱼的.tv.cache / 禁止运行 Python 批处理脚本。
 - 一个会话只接一个角色的动作集，不要顺手重构成通用框架。
```

---

## 二、spec.json → Unity 字段映射

| spec 字段 | 落到 Unity 哪里 |
|---|---|
| `sprite.cellW/cellH/pivotX/pivotY/ppu` | TextureImporter + SpriteMetaData（宽高/pivot/PPU） |
| `clip.fps / frames / loop` | AnimationClip.frameRate / 长度 / `loopTime` |
| `actionId` | 角色 `ActionId` 枚举成员 + Animator 的 `Action` 参数条件 |
| `gameplay.durationSec` | AI 状态硬直时长（如 `Hurt` → `hurtDuration`） |
| `gameplay.hitFrame` | 连招里判定帧（帧 × 1/fps 换算成秒） |
| `metrics.normalizedAgainst` | B 据以判断是否与基准体型对齐，偏差过大则拒收 |

**关键约定**：`spec.json` 是单向的（A → B）。B 发现字段不够用，**回报给编排者**，由编排者改 schema，B 不得现场发明兼容逻辑。

---

## 三、模型选型备忘

| 梯队 | 模型 |
|---|---|
| 首选 | Claude Sonnet 4.5 / Opus 4.x |
| 次选 | GPT-5 系列 |
| 国内 | GLM-4.6 / Kimi K2 / DeepSeek-V3.2 / Qwen3-Max |

三条硬指标（按重要性）：① 长上下文不退化 ② 工具调用循环稳定 ③ 指令遵循保守。
**不要用 lite 小模型** —— 漏一条 Animator 出边，动作就切不过去，且很难从报错里看出来。
