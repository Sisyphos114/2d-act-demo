# 双 Agent 分工契约（精灵图生产 ↔ Unity 集成）

> 回答一个问题：全流程自动化该拆成两个 agent，还是一个 agent 包干？
> **结论：拆。但真正的分界线不是「美术 vs 工程」，而是「慢工序 vs 快工序」。**

---

## 一、先给结论

**拆成两个，中间用一份契约文件解耦。**

- **Agent A · 精灵图工厂**：prompt → 投喂豆包 → 等生成 → 下载 → 抽帧/抠像/归一化/镜像/切片 → 产出精灵表 + `spec.json`
- **Agent B · Unity 集成**：只读 `spec.json` + 精灵表 → 建 Clip → 接 Animator 状态机 → 补 AI 逻辑 → Play 模式实测 → 回写结果

我（编排者）负责闸门审核、派单、冲突仲裁。

---

## 二、为什么拆：四条真实理由

### 2.1 上下文预算才是瓶颈，不是能力

一个 agent 包干全流程，每轮都要同时装两坨东西：

| 管线 | 上下文占用来源 |
|---|---|
| 美术 | 68 个角色的外观锚点、prompt 迭代历史、抽帧日志、归一化测量数值 |
| Unity | `PenguinNPCAI.cs` 状态机、`LightAttackCombo.cs` 连招表、Animator 接线规则、meta/序列化细节 |

合在一起的结果是：还没开始干活，一半上下文已经花在"重新认识项目"上，而且每轮都在重复付这笔钱。拆开后，B 只需要 spec.json 里 20 行结构化数据就能开工，A 完全不需要知道 Animator 长什么样。

### 2.2 时间尺度差一个数量级

| | 单条耗时 | 特性 |
|---|---|---|
| 视频生成（A） | 1~3 分钟/条，且要排队等额度 | **可等待、可中断、可跨天** |
| Unity 装配（B） | 10~30 秒/条 | 即时完成 |

塞进一个 agent 里，A 阶段就是纯干等；拆开后，A 在等第 3 条视频时，B 可以并行装配第 1、2 条。**这是拆分最大的实际收益。**

### 2.3 失败模式完全不同且高频

- A 的日常失败：额度耗尽、内容审核拦截、动作崩坏、首尾帧对不齐 —— **每天都发生**
- B 的失败：编译错误、状态机接线漏 —— **偶发**

不隔离的话，A 卡在额度上会把 B 一起拖住；而 A 的重试日志会把 B 的上下文污染干净。

### 2.4 边界由互斥资源决定，不是由职能决定

**Unity 编辑器是单进程**。两个 agent 同时写 `Assets/Scripts`，会撞出这些坑：
- 反复触发 domain reload，编译互相打断；
- `.meta` 文件竞争写入，GUID 错乱；
- 一个在装配、一个在跑 Play 模式，直接把编辑态打断。

所以约定：**B 独占 Unity MCP；A 只跑 Python / CDP / ffmpeg，永远不碰 Unity。** 这样两者不是"分时复用"，而是真并行。

---

## 三、真正的分界线：慢工序 vs 快工序

把「美术 vs 工程」换成这个视角，很多决策会变清楚：

```
慢工序（A）                          快工序（B）
──────────────────────────────────────────────
受外部额度限制                       本地、无限次
可跨天、可中断、可重试               一次跑完
产出物必须持久化落盘（否则白等）     产出物可重跑重建
──────────────────────────────────────────────
⇒ 必须有「断点续跑」和「状态文件」   ⇒ 必须幂等，允许反复重跑
```

**A 的关键要求**：每完成一条就立刻写状态，中断后能从断点继续。因为额度是跨天的，不能指望一次跑完 340 条。
**B 的关键要求**：装配脚本必须幂等（重复跑不产生副作用），这样契约一旦有漂移，重跑即可对齐。

---

## 四、边界划分（硬约束）

| | Agent A · 精灵图工厂 | Agent B · Unity 集成 |
|---|---|---|
| **可写** | `Enemy/_inbox/**`、`Enemy/_outbox/**`、`Assets/Art/Enemy/**`、`Tools/pipeline/**` | `Assets/Scripts/**`、`Assets/Editor/**`、`Assets/Animators/**`、`Assets/Animations/**` |
| **禁止写** | `Assets/Scripts`、`Assets/Editor`、`Assets/Animators` | `Enemy/**`、`Assets/Art/**` |
| **工具** | Python（ffmpeg / rembg / cv2）、CDP 驱动（`_cdp.py`） | Unity MCP（execute_code / manage_editor / read_console / screenshot） |
| **禁止工具** | Unity MCP | CDP / 浏览器 |
| **判定标准** | 产物是否落盘 | 编译 0 错误 + Play 模式实测通过 |

**为什么这条边界是硬的**：`Assets/Art/` 只放图片，Unity 导入资源不会改到脚本；`Assets/Scripts` 改动会触发编译。两边互不触碰，就不会互相打断。

---

## 四·补、模型档位分配

> 澄清：Unity 侧的通信通道是 **Unity MCP**（已配好，见下），它是**工具层**，跟用哪个模型无关。
> Agent A / B 是编排者在当前会话里派发的子 agent，模型在派发时指定，**不需要额外搭服务或申请 API Key**。

### 档位

| Agent | 模型档 | 理由 |
|---|---|---|
| **B · Unity 集成** | `reasoning`（强推理档） | 跨文件一致性推理；一处写错整条线卡住 |
| **A · 精灵图工厂** | `lite`（快省档） | 大量 token 消耗在"等待生成 + 状态检查"，推理深度要求低 |
| 编排者（主会话） | 默认 | 派单、审核、仲裁 |

### Agent B 选型的三条硬指标（按重要性排序）

1. **长上下文且不退化** —— 一次装配要同时读 `PenguinNPCAI.cs` 状态机、`LightAttackCombo.cs` 连招表、AnimatorController 的层/参数/状态结构。上下文短或长文本退化，就会漏接线。
2. **工具调用循环稳定** —— 一次装配要连续调十几次 Unity MCP（读脚本 → 改 → 刷新 → 读控制台 → 修）。循环中途掉链子的模型直接出局。
3. **指令遵循保守** —— 要的是"按既有风格改这一处"，不是"顺手重构一下"。爱发挥的模型在这里是负资产。

### 模型推荐

| 梯队 | 模型 | 说明 |
|---|---|---|
| 首选 | Claude Sonnet 4.5 / Opus 4.x | 指令遵循 + agent 化代码编辑最稳，长上下文不退化 |
| 次选 | GPT-5 系列 | 代码能力强，工具循环稳定 |
| 国内可用 | GLM-4.6 / Kimi K2 / DeepSeek-V3.2 / Qwen3-Max | 若客户端支持，优先 GLM-4.6 或 Kimi K2（长上下文 + agent 能力较好） |

**不推荐**：Agent B 用 lite / 小模型。它需要在 AI 状态机、连招表、Animator 之间做一致性推理，小模型漏掉一处的概率很高，而漏一处的代价是编译不过或动作不切换，排查成本远高于省下的额度。

### Unity MCP 现状（已配好，无需改动）

`~/.workbuddy/mcp.json`：

```json
{
  "mcpServers": {
    "unityMCP": {
      "command": "C:/Users/16225/.local/bin/uv.exe",
      "args": ["tool","run","--from","mcpforunityserver","mcp-for-unity","--transport","stdio"]
    }
  }
}
```

Agent B 会用到的工具：`execute_code` / `manage_asset` / `manage_animation` / `manage_editor` / `refresh_unity` / `read_console` / `run_tests` / `manage_prefabs`。

---

## 五、契约：outbox 目录 + spec.json

拆分能成立，全靠这一份文件。**契约先行，代码后写。**

### 5.1 目录结构

```
Enemy/_outbox/<角色>/<动作>/
├─ spec.json        ← 契约核心，B 只读这个文件
├─ sheet_R.png      ← 朝右精灵表（唯一生成方向）
├─ sheet_L.png      ← 朝左（逐格镜像产物）
├─ contact.png      ← 抽帧后的接触印样（首尾帧比对用）
└─ status.json      ← pending / generating / ready / rejected / integrated
```

> 注意：`_outbox` 是 A 的产出区，`_inbox` 是人工投放区，两者分开，避免 A 扫到自己刚写的文件。

### 5.2 spec.json Schema

```json
{
  "version": 1,
  "role": "哥布林",
  "action": "Attack",
  "actionId": 3,
  "loop": false,
  "fps": 15,
  "frames": 22,
  "cell":  { "w": 512, "h": 512 },
  "grid":  { "cols": 5, "rows": 5 },
  "pivot": { "x": 0.5, "y": 0.248 },
  "ppu": 128,
  "unity": {
    "artDir":     "Assets/Art/Enemy/哥布林",
    "controller": "Assets/Animators/Goblin.controller",
    "animPrefix": "Goblin_",
    "clipSuffix": "_Right/_Left",
    "stateName":  "Attack_Right / Attack_Left"
  },
  "metrics": {
    "headRadiusPx": 53.6,
    "heightPx": 235,
    "feetPx": 127,
    "normalizedAgainst": "Idle1"
  },
  "gameplay": {
    "durationSec": 1.47,
    "hitFrame": 3,
    "rootMotionPx": 0,
    "cancelable": false
  },
  "source": {
    "refImage": "_greenscreen/split/01_哥布林_近战_p1_x8.png",
    "prompt": "保持镜头机位不变……",
    "video": "_inbox/哥布林/Attack.mp4",
    "generatedAt": "2026-10-18"
  },
  "notes": "首帧与 Idle 对齐良好；第 12 帧有轻微手部重影，已剔除"
}
```

### 5.3 字段职责说明

| 字段组 | 谁写 | 谁读 | 用途 |
|---|---|---|---|
| `role/action/actionId` | 编排者派单 | A 写入、B 读取 | B 靠 actionId 接状态机，不需要知道美术细节 |
| `cell/grid/pivot/ppu` | A 产出后写入 | B 读取 | 切片参数，避免 B 猜 |
| `metrics` | A 归一化后写入 | B 只读 | 体型是否已对齐 Idle1，B 可据此判断是否拒收 |
| `gameplay.durationSec` | A 从帧数算出 | B 读取 | 直接喂给 AI 状态机的硬直时长 |
| `gameplay.hitFrame` | 编排者/A 标注 | B 读取 | 判定帧，攻击判定时机 |
| `source` | A 写入 | 人审核 | 出问题时可回溯到具体 prompt |

---

## 五·补、状态流转

```
                    ┌──────────────┐
   派单 ───────────▶│   pending    │
                    └──────┬───────┘
                           │ A 投喂
                    ┌──────▼───────┐
                    │  generating  │◀──── 额度耗尽 / 中断后回到这里续跑
                    └──────┬───────┘
                           │ 视频到手
                    ┌──────▼───────┐
              ┌────▶│  processing  │ 抽帧/抠像/归一化
              │     └──────┬───────┘
              │            │
        质量不达标     质量达标
              │            │
      ┌───────┴──┐   ┌─────▼────────┐
      │ rejected │   │    ready     │  ← 写入 spec.json
      └──────────┘   └─────┬────────┘
                           │ B 消费
                     ┌─────▼─────────┐
                     │  integrated   │  ← B 回写 result.md
                     └───────────────┘
```

`status.json` 是关键：它让 A 崩溃、中断、跨天后都能知道"哪条做完了、哪条还要重跑"，**不需要重新生成已经做好的**。

---

## 六、什么时候不该拆

诚实地说，有三种情况单 agent 更好：

1. **总量小**：如果只有 1~2 个角色、10 个动作以内，拆分的契约成本 > 收益。
2. **契约还没稳定**：前 3 天是探索期，spec.json 的字段会频繁改。这时候拆开，等于两边同时改契约，更乱。**建议先用单 agent 跑通首批 5 条，定稿 spec 后再拆。**
3. **动作逻辑与美术强耦合**：比如「第 3 帧出判定」这种需要逐帧看视频才能定的参数，拆开后 A 不知道 B 要什么。解决办法是在 spec 里加 `hitFrame` 字段让 A 标，而不是让 B 猜。

---

## 七、建议的落地顺序（别一次性搭完）

```
第 1 步（现在）  单 agent 跑哥布林 5 条，定稿 prompt 模板 + spec 字段
    ↓
第 2 步           把 spec.json 写进产物目录，A 的产出必须带 spec
    ↓
第 3 步           拆出 Agent B（Unity 集成），B 只读 spec，禁止读图猜参数
    ↓
第 4 步           拆出 Agent A（批量投喂），支持断点续跑
    ↓
第 5 步           接自动化任务，每天 20:00 收盘 + 派单
```

**风险提示**：直接从第 1 步跳到第 5 步，几乎一定会返工。因为 spec 字段要在真实产出里磨合过才知道缺什么。

---

## 八、落地清单

| 状态 | 项 |
|---|---|
| ✅ 已完成 | 20 图 → 68 单角色切分（`_split_tool.py` + `manifest.json`） |
| ✅ 已完成 | 豆包网页自动化打通（CDP 驱动 `_cdp.py`：上传 / 输入 / 发送 / 截图） |
| ✅ 已完成 | Prompt 清单 v2（前缀 + 外观锚点 + 分拍 + S/M/D 尾缀） |
| ⬜ 待定稿 | `spec.json` schema（本文档第五节，需跑完首批验证） |
| ⬜ 待建 | `Enemy/_outbox/` 目录与 `status.json` 状态机 |
| ⬜ 待建 | Agent A 批量投喂脚本（断点续跑） |
| ⬜ 待建 | Agent B 通用导入器 `EnemyActionImporter.cs`（读 spec → 切片/Clip/接线） |
| ⬜ 待定 | 是否需要火山引擎 Seedance API（额度不够时） |
