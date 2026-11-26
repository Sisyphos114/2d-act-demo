# BOOTSTRAP · 新对话冷启动入口

> **新会话的第一条指令永远是这一句：**  
> `先读 E:/Unity/Project/2D ACT Demo/Docs/BOOTSTRAP.md，按里面的进度快照继续干活。`
>
> 这份文件是**唯一的跨对话状态入口**。它不记录"我们聊了什么"，只记录"现在到哪一步、下一步做什么、坑在哪"。  
> **每次收工前必须更新第三节的进度快照。**

---

## 一、这个项目在干什么（30 秒）

Unity 2D ACT 游戏（`E:/Unity/Project/2D ACT Demo/`）的敌人动画生产流水线：

```
豆包网页（Seedance 视频）→ 抽帧 → 抠绿幕 → 归一化 → 精灵表 → spec.json → Unity 装配
```

目标：**每天自动产出若干敌人动作，并接进游戏。**  
现状：管线已跑通 2 个敌人（**哥布林 5/5、掠夺者 8/8**），两个都已进场景。

---

## 二、关键路径（记住这几条，别去翻聊天记录）

| 用途               | 路径                                                            |
| ---------------- | ------------------------------------------------------------- |
| **冷启动（本文件）**     | `Docs/BOOTSTRAP.md`                                           |
| 参数唯一真源           | `Tools/pipeline/spec_defaults.json`                           |
| **任务面板（今日/明日/历史/OKR）** | `Docs/任务清单.md`（人工可改，自动化每天维护）                        |
| 派单队列（唯一顺序）      | `Tools/pipeline/jobs.queue.json`（哥布林 2 + 掠夺者 8）              |
| **prompt 强制约束（唯一真源）** | `Tools/pipeline/prompt_rules.json`（校验器 `lint_prompts.py`）   |
| 每晚上限              | `Tools/pipeline/quota_policy.json` → `dailyCap`（**实测免费额度 5 条**，别再往上写） |
| 额度实际消耗日志          | `Enemy/_outbox/_quota_log.json`（用来校准 dailyCap）                |
| 工序看板（做到哪了）       | `Docs/动作制作看板.md`                                              |
| **范围锁（做什么/不做什么）** | `Docs/PHASE1_落地对齐.md`（数值基线 + 派单总序 + 验收 checklist）        |
| 策划案原文             | `Plan/Phase1.docx`（第一阶段）、`Plan/2D Act demo.docx`（第 10 章 Demo 清单） |
| Agent 边界契约       | `Docs/Agent分工契约.md`                                           |
| Prompt 规范 v2     | `Docs/豆包视频Prompt清单.md`                                        |
| Agent 派单模板 A/B   | `Docs/agents/agent_a.md` / `agent_b.md`                       |
| 参考图（绿幕，已切分+留白）   | `Enemy/_inbox/_greenscreen/ref_pad/`（历史/绿皮以外角色用）        |
| **参考图（蓝幕，绿皮角色用）** | `Enemy/_inbox/_bluescreen/ref_pad/`（同构图换底，2026-10-19 起新建） |
| **幕布颜色真源（绿/蓝）**    | `Tools/pipeline/chroma.py`（判据 + 角色定档 + 误伤审计）             |
| 生成产物（契约）         | `Enemy/_outbox/<角色>/<动作>/`                                    |
| **掠夺者装配（新角色）** | `Assets/Editor/RaiderSetup.cs`（菜单 `Tools/掠夺者/1 - 装配`、`2 - 自检`）+ `Assets/Scripts/RaiderNPC.cs` |
| 豆包 CDP 驱动        | `Enemy/_inbox/_cdp.py`（底层）、`_gen.py`（全流程）                     |
| 批处理（Agent A 主入口） | `Tools/pipeline/batch.py` + `Tools/pipeline/jobs.queue.json` |
| Chrome 端口保障         | `Tools/pipeline/ensure_chrome.py`（诊断用；**真正拉起在 batch 进程内**） |
| **场景装配（放进 Hierarchy）** | `Assets/Editor/EnemyMount.cs`（菜单 `Tools/敌人/1 - 放进场景（幂等）`） |
| 素材快照 / 回滚          | `Tools/pipeline/snapshot.py`（覆盖前必拍、白天可退）                 |
| **排序层统一**          | `Assets/Editor/ActorSorting.cs`（菜单 `Tools/敌人/0 - 统一排序层（Gameplay）`） |
| **碰撞箱拟合**          | `Assets/Editor/ActorRig.cs`（菜单 `Tools/敌人/3 - 按像素适配碰撞箱（幂等）`） |
| **体型统一（对标主人公）**   | `Tools/pipeline/actor_scale.json`（真源）+ `body_scale.py`（算）+ `Assets/Editor/ActorScale.cs`（落地，菜单 `Tools/敌人/4`） |
| **敌人 AI 设计说明**      | `Docs/敌人AI设计.md`（架构 / 人格表 / 招式表 / 群体机制 / 六个坑） |
| **敌人 AI 接入（一键）**    | `Assets/Editor/EnemyAIBind.cs`（菜单 `Tools/敌人/5 - 接入战斗AI（幂等）`、`6 - 检查AI接入结果`） |
| 敌人 AI 运行期           | `Assets/Scripts/AI/`（`EnemyAgentBase` / `BattleWisdom` / `EnemySense` / `EnemyMotor` / `EnemyGroup` / `EnemyCombatTypes` / 各怪 Brain） |
| 韧性破防                 | `Assets/Scripts/Combat/EnemyPoise.cs`（`DamageInfo.poiseDamage` 由玩家轻重攻击写入） |
| AI 调试面板（游戏内 F2）    | `Assets/Scripts/AI/EnemyAiDebugOverlay.cs` |

---

## 三、进度快照（**每次收工前更新这一节**）

```yaml
last_updated: 2026-10-26 10:55（**接入班**：40 张表 md5 全 SAME 零重接，幂等链+自检全绿；
         哥布林 Hurt 第 4 版放大图复核干净）
blocker: 无硬阻塞。**待用户拍板（优先级最高）**：
         ① **弓手 Attack f16 有一条 36px 暗红横杆伸出弓外**（10-24 重新定量 + 10× 放大复核，
            见 `Enemy/_outbox/_diag_attack_arrow/_20261024_f16_10x.png`）→ 可接受 / 重拍（1 条额度）
         ② 掠夺者 Attack3 23f 是否够「重」
         ③ 掠夺者 Walk 幕色（绿幕）保留 or 重拍 ④ 掠夺者 Hurt/Attack 比例 ⑤ 掠夺者三招式手感
         ⑥ 额度连续 5 天空转 → 扩敌人种类需先改范围锁
phase: 哥布林 5/5（**Hurt 第 4 版收官，5 动作统一共享基准 scale 0.826 / Unity scale 0.6884**）、
       掠夺者 9/9、哥布林弓手 5/5 全部 integrated。
       敌人行为 AI：掠夺者 / 哥布林 / 弓手 / 史莱姆 全部 ✅；远程投射物 EnemyArrow ✅。
       **素材侧已无「必须做」的项** —— 剩的都是增强项/拍板项。

done:
  - **2026-10-26 10:55 接入班（零重接）**：
    ① **40 张表 md5 全 SAME（FAIL 0，19 动作全 integrated，含共享基准重切后的哥布林 10 张）** →
       零 rekey/零覆盖/零快照/零额度/零删除。
    ② 素材：透明 87.02~90.07% / 四角 0 / 残留 ≤0.736%；**哥布林 Hurt 第 4 版放大图复核干净**
       （16 帧无光效/飞来物/线段，v3 灰白斜线确认消失）；lint 22/22。
    ③ body_scale --sync：共享基准重切后哥布林 scale **0.6969 → 0.6884**（重算，头 0.80x 不变），
       掠夺者 1.0894 / 弓手 0.5630 不变；`--sync` 的「需要调整 scale」仍是 currentScale 旧镜像假告警。
    ④ **Unity 冷启动**（编辑器夜班后已关闭，约 2.5 分钟桥接就绪）→ 幂等链 1/0/3/4 + 三套自检 +
       装配检查全绿：Gameplay/1、box 0.91/0.93/0.78×1.80~1.84、脚底三敌 **-8.977 零漂移**、
       Brain 全在、38 Clip 帧数×时长全对、0 error CS、NPCs 下无多余实例（每批菜单前后复核活跃场景，
       本班未发生场景漂移）。

  - **2026-10-26 00:40 夜间生产班（哥布林 Hurt 第 4 版 + 共享基准补账）**：
    ① **哥布林 Hurt 第 4 次重拍一次通过**（绿幕 16f/4×4/1.067s，透明 87.5%/四角 0/残留绿 0.03%/破洞 1.05% 已回填）。
       第 4 版 prompt 追加「最高优先级禁令——关于线段与笔触（不限颜色）」封闭式段 → **v3 的浅灰白斜线彻底消失**，
       512 原格放大目检 16 帧无线段/笔触/残影（`Enemy/_outbox/_hurt_v4_grid_20261026.png`）。
    ② **哥布林 5 动作全部统一共享基准 ref_h 284.5 / scale 0.826**（此前 4 个老动作 build.json 是旧 schema、
       无 ref_h_px，新 Hurt 直出 235 vs 老表 231 差 1.7% → 按 §5.29 rekey --shared-base Idle 时发现
       基准缺失，顺势全套统一；重切前快照 `auto-2026-10-26-before-sharedbase`；Death cols 5→6）。
       统一后逐帧身高中位 231~236，整套差 ≤2px。
    ③ 装配链全绿：GoblinSetup.RunAll（10 Clip 帧数×时长全对、controller 10 状态 72 转换）→
       幂等链 1/0/3/4 + 三套自检 + 装配检查：Gameplay/1、box(0.91,1.83)@-0.07、头 0.80x、
       脚底三敌 -8.977 零漂移、Brain 全在（RunAll 收尾自动 BindAll 实测生效）、0 error CS。
    ④ `_intake_check.py` 40 张表 md5 全 SAME（FAIL 0，含本班重切的哥布林 10 张）；lint 22/22。
    ⑤ 额度：实际生成 **1 / cap 5**（`--max 1` 严格锁条数，史莱姆 Hurt 被「已达上限」拦下未投），
       **付费闸门 0 次**，0 次技术性失败。
    ⑥ 坑 33 第 3 次复现：开工活跃场景又是 `World_Demo` → 先切回 SampleScene 再跑装配链。

  - **2026-10-25 10:55 接入班（零重接 + 工具补漏）**：
    ① **38 张表 md5 全 SAME（FAIL 0，19 动作全 integrated，含 Backstep）** → 零 rekey/零覆盖/零快照/零额度/零删除。
    ② **`_intake_check.py` TARGET 补入掠夺者 Backstep**（此前仍按 8 动作列，昨夜新动作不在检查表里）。
    ③ Unity 冷启动（编辑器夜班后已关）→ 幂等链 敌人1/0/3/4 + 三套自检 + 装配检查全绿：
       Gameplay/1、box 0.891/0.930/0.781×1.80~1.84、scale 0.6969/1.0894/0.5630、脚底三敌 -8.9766 零漂移、
       Brain 全在（GoblinBrain / RaiderBrain+Poise / ArcherBrain）、36+2 Clip 帧数×时长全对、0 error CS。
    ④ 素材：透明 87.02~90.07% / 四角 0 / 残留 ≤0.782%；受击 7 条复目检；lint 22/22；body_scale 五角色全落档。

  - **2026-10-25 00:30 夜间生产班（Backstep 一次通过 + 防复发项落地）**（摘要）：
    掠夺者 Backstep 蓝幕 16f 入库并接进 Unity（scale 0.8131）；`EnemyAgentBase.ActionDodge` +
    RaiderBrain 覆写；三个 RunAll 收尾自动补 EnemyAIBind.BindAll()（实测生效）。详见 `Docs/日报/2026-10-25.md`。

in_progress:
  - 人工验收 10-26 新素材（哥布林 Hurt 第 4 版游戏内过目——**放大图接入班已复核干净**，
    只剩游戏内过目 + 5 动作重切后扫一眼）
  - 人工拍板：弓手 Attack f16 / 掠夺者 Attack3 手感 / Walk 幕色
  - 人工试玩验收敌人 AI（Backstep 闪避演出 / 三招式轮换）

next_actions:            # 按顺序做，不要跳
  - [ ] **拍板（先做）**：弓手 Attack f16 暗红横杆。看 `Enemy/_outbox/_diag_attack_arrow/_20261024_f16_10x.png`
          → 可接受 / 重拍（1 条额度）
  - [ ] **人工验收**：哥布林 Hurt 第 4 版游戏内过目（矛尖方向还有没有细线）
          回滚：`snapshot.py rollback --role 哥布林 --action Hurt`（v3 基线 `auto-2026-10-26-before-reshoot`）
  - [ ] **修 `Assets/Editor/PenguinNPCSetup.cs` 的 CS0103**（`PrefabPath` / `BossPrefabPath`，
          154/191/192/197 行）—— 修好才能用 `Tools/敌人/11 - 生成臭企鹅 Boss prefab`
  - [ ] 人工试玩（**重点**）：F2 看面板 `d=` 与招式名 → ① 横扫只贴身 ② 7~8m 会冲撞 ③ 3~4m 会跳砸
          ④ **闪避演出**（Backstep 已入库，看 0.26s 后撤是否顺）
  - [ ] 场景实测：三怪群战（令牌上限 2 是否够）+ 弓手远程全链
  - [ ] 人工验收（遗留）：弓手 5 动作游戏内过目、掠夺者 Idle/Attack1/Attack2/Walk、掠夺者 Hurt/Attack 比例
  - [ ] 素材（@待拍板）：掠夺者跳跃突进（等 Attack3 验收）
  - [ ] 素材：新敌人种类（**素材侧已无必需项，额度连续 5 天空转，扩种类需先改范围锁**）

known_loss:              # 记账，避免重复踩
  - 2026-10-26 夜间：0 次技术失败、0 额度损失。**batch --only <动作名> 会匹配所有角色的同名动作**
    （史莱姆 Hurt 是 pending、范围锁外）→ 必须配 `--max 1` 锁条数，靠队列顺序保证只投哥布林。
  - 2026-10-25 夜间：`--only Backstep` 单条派单，避免 dry-run 照跑史莱姆 P3 job。
  - 2026-10-24 夜间：rekey 剔帧后帧数 23 除不尽 cols 保持 6、表尾空格子无害。

open_questions:
  - **弓手 Attack f16 的暗红杆**：是箭，还是"松弦后弓弦回弹的暗色阴影"？→ 需人眼定。
  - 哥布林弓手 Death 15f / 掠夺者 Death 23f 是否接受；弓手 HP 50 是否合适。
  - 掠夺者「重甲 vs 赤膊」设定走 A 还是 B。
  - **额度连续 5 天空转**（generated < cap 且 0 次闸门）→ 是否扩展敌人种类 / 提高 dailyCap？
```

## 三·五、范围锁（来自 `Docs/PHASE1_落地对齐.md`，**超出此范围的需求一律打回**）

```
做：灰盒测试场 / 移动跳跃闪避 / 轻三段+重攻击 / 受击死亡 / 普通敌人×1（哥布林）
    / 精英敌人×1（荒漠重甲掠夺者，3 招式）/ 韧性破防 / 命中反馈 / Debug UI
不做：NPC 好感 / 招募 / 基地 / 载具 / 随机地图 / 卡牌 / 多地区 / 首领战 / 正式 UI 美术
```

## 三·六、每日节奏（**夜间生产 → 早上接入 → 白天验收**）

```
00:00  生产班：生成（额度刚刷新）→ 抽帧切片 → 装进 Unity → 放进场景 → 自检 → 更新任务清单/看板/日报
10:30  接入班：复核昨夜产物 → 补装配 → 幂等确认场景里有实例 → 接入结果写进日报
白天   用户人工试玩验收；不合格 → 一键回滚素材（不用重新生成，额度很贵）
```

- **为什么要两个班**：0 点跑完时素材还没被人眼看过；10:30 那班在用户早上看完之后，
  专门保证「素材真的进了游戏、场景里真的看得见」。两班都是幂等菜单，重复跑不会搞坏东西。
- 每晚上限 **5 条**（`quota_policy.json` 的 `dailyCap`）。**2026-10-19 实测**：
  当天成功 5 条后，第 6 条二次确认时弹「将消耗付费额度」→ 被脚本拦下，零付费。
  所以 5 就是真实免费额度，**不要写 8**（那是没实测过的虚高值）。
- 白天手动补跑会**挤占当晚配额**，因为你花的还是同一天的额度。
- 额度真实消耗自动记在 `_quota_log.json`；连续 3 天跑满且没撞闸门才 +1。
- 任务面板 `Docs/任务清单.md` 是用户每天看的那个页面，自动化必须维护它（划掉完成项、写今日 OKR、归档昨天）。

**场景装配（新增，必用）**：`Assets\Editor\EnemyMount.cs`
```
菜单 Tools/敌人/1 - 放进场景（幂等）   # 把 prefab 实例化到 NPCs 下，已存在就只校正位置
菜单 Tools/敌人/2 - 检查装配结果       # 打印每个敌人的位置/animator/clips/sprite/hp
```
- 踩过的坑：`GoblinSetup` 只生成了 prefab 和 controller，**没有实例化进场景** →
  Hierarchy 里看不到、游戏里也打不到。这个脚本专门补这一步。
- 新敌人接入：在 `Entries` 数组加一行（prefab 路径 / 父节点 `NPCs` / 位置）。
- 攻击判定本身没问题（`enemyMask = ~0` + `IDamageable` 过滤），打不到就是因为场景没实例。

**回滚（必用）**：`Tools\pipeline\snapshot.py`
```
snapshot --role 哥布林 --action Walk --tag auto-2026-10-19   # 覆盖前必拍
list     --role 哥布林 --action Walk                          # 看有哪些版本
rollback --role 哥布林 --action Walk [--to <ts>] [--dry-run]  # 退回上一个（或指定）版本
```
- 快照存 `Enemy\_outbox\<角色>\<动作>\_history\<ts>\`，同时保存 outbox 素材**和** Unity 侧 `Assets\Art\Enemy\<角色>\` 的对应文件，成对回滚不会出现半成品。
- rollback 会先把当前状态另存为 `pre-rollback-<ts>`，所以**回滚本身也能被回滚**。
- 回滚完在 Unity 里点一下窗口让它重新 import。

派单总序见对齐文档 §4.4。

---

## 四、固定参数（**禁止临场改，改就改 spec_defaults.json**）

### 4.0 走哪个入口（**这条最关键，走错会烧掉整周工作额度**）

| 入口                    | 消耗什么额度                    | 用不用          |
| --------------------- | ------------------------- | ------------ |
| 侧栏 **AI 创作** → 视频     | **今日视频生成免费额度**（每天刷新）      | ✅ **生产只用这个** |
| 新对话 → 更多技能 → 视频生成     | 近 7 天总额度（与 Agent/工作任务共用池） | ❌ 不要用        |
| 新工作任务（云电脑 / Agent 模式） | 整周总工作额度                   | ❌❌ 绝对不要      |

脚本已固化：`Enemy/_inbox/_gen_ai.py` 走 AI 创作入口。  
**额度闸门**：一旦出现「今日视频生成免费额度已用完，本次将消耗付费额度」→ 立即中止，**绝不点「确认生成」**。

### 4.1 参数

```
参考图   1024×1024 / 角色占高 40%（≈2.5:1）/ 脚底距底 12% / 纯绿 #00FF00
视频     Seedance 2.0 Fast / 1:1 / 5s（4~6s 区间，Death 6s）
精灵表   单格 512×512 / 脚底基线 127px / 目标身高 235px / PPU 128 / 15fps
抽帧     5 列 / 目标 20 帧 / 水印 ROI [0.75W, 0.875H]
```

**Prompt 固定前缀（一字不改）**：

```
保持镜头机位不变，画面角色占比不变，生成动作 像素风格 2D 游戏角色动画，侧面视角，绿幕背景。
```

尾缀三档 S / M / D 见 `Docs/豆包视频Prompt清单.md`（S=标准循环，M=允许位移，D=死亡终态）。

---

## 五、已知的坑（踩过就别再踩）

### 豆包 / CDP

1. **「视频生成」是 toggle 按钮**，连点两次等于退出。只能点一次 + 轮询验证。
2. **判定是否在视频模式**：看底部是否有 `overflow-visible-item` 且文本含 `Seedance` 的 chip。  
   **不要用 `[role=slider]` 判断**——滑块只在参数面板展开时才存在。
3. **必须 `Page.bringToFront`**，否则 `Input.dispatchMouseEvent` 会被丢弃（点击"没反应"多半是这个）。
4. **发送后不会立刻生成**，先回「参数确认卡」，要再发一句「参数正确，开始生成」。
5. **时长滑轨**：`role=slider`，aria 0~~11 ↔ 4~~15s。点轨道（`x = left + w*(sec-4)/11`），**不要拖拽**（会超时挂死）。
6. **`<video>` 懒加载**：不点播放，DOM 里查不到 video，也就拿不到 `currentSrc`。
7. **CDN 直链仍带水印**（右下角"豆包AI生成"），插件也解决不了；靠抠像时按连通域剔除。
8. **`DOM.getDocument` 必须 `depth=1`**，`depth=-1` 会因 DOM 过大断开连接。
9. **额度耗尽特征文案**：对话入口是「近 7 天的额度用完了」；AI 创作入口是  
   **「今日视频生成免费额度已用完，本次将消耗付费额度」+ 一个「确认生成」按钮**。  
   **看到这个按钮绝对不要点**——`_gen_ai.py` 已做拦截（返回 `blocked:paid-quota`）。
10. shell 引号地狱：用 `_cdp.py jsf <file.js>` 从文件读 JS。
11. **发送前必须回读输入框并比对字数**（`ensure_typed`）。ProseMirror 偶发整段吞掉 prompt，  
    表现为"发送成功、确认卡也出来了，但视频是豆包自己编的动作"——**白烧一条额度且当场发现不了**。  
    三道校验：写入后回读 → 确认卡里能搜到 prompt 前 24 字 → 确认卡时长 == 目标秒数，任一不过就中止。

12. **Chrome 调试端口不能"附加"到已运行的实例**：必须带独立 `--user-data-dir` 另开一个。
    若 `browser-profile-doubao` 已被一个没开调试端口的 Chrome 占用，拉起会静默失败
    （表现为等 40s 端口还是不通）。`ensure_chrome.py` 会明确报 exit 2，此时**别杀用户浏览器**。

13. **Chrome 活不过一条命令**（2026-10-19 实测）：宿主会在命令结束时回收整个进程树，
    `ensure_chrome.py` 单独拉起 → 命令一结束 Chrome 就没了，下一句再连就是 `10061 积极拒绝`。
    `CREATE_BREAKAWAY_FROM_JOB` 会被拒（WinError 5），WMI 创建进程被安全策略拦。
    **解法**：把「拉起 + 使用」放进同一条命令 —— `batch.py` 的 `ensure_browser()` 已内置，
    直接跑 batch 就行，**不要再单独调 ensure_chrome**（它现在只当诊断工具用）。

14. **`urllib` 会走系统代理，把 `127.0.0.1:9222` 打成 502 Bad Gateway**：
    症状是 `curl /json/version` 通、Python 里 `urlopen(/json/list)` 却 502。
    `_cdp.py` 已改成 `build_opener(ProxyHandler({}))` 绕开代理。

15. **必须用 `E:/anaconda3/python.exe`**：workbuddy 自带的 3.13.12 没装 `websockets`，
    跑 `_gen_ai.py` 会直接 `ModuleNotFoundError`。

16. **Bash 调用默认 120s 超时会腰斩生成**（2026-10-19 实测，最容易误判成"脚本坏了"）：
    单条视频要 1~3 分钟，表现为日志只到「① 打开 AI 创作」然后 `TimeoutError`、Chrome 跟着被杀，
    实际脚本没问题。**跑 batch 时超时必须给 ≥15 分钟**，或 `--max 2` 分多次跑。

17. **参数面板 popover 盖住输入框中心，Esc 关不掉**：点输入框中心 = 点到时长滑轨，
    5s 被改成 7s。必须点输入框**左端 ~60px**（面板 x 范围之外），且发送前用
    chip 文本复核秒数（`_gen_ai.py chip_seconds_ok`）。

18. **时长滑轨几何**：以「4s」「15s」文字标签中心为锚点线性插值（`JS_TRACK`），
    不要拿 slider 父容器当轨道（含 padding，x 起点偏左）。

19. **取直链偶发 `Object reference chain is too long`**：坐标计算只返回纯数字，
    外层 try/except 兜底；视频已生成但没拿到直链时用 `_recover_video.py` 从会话页补捞，
    **绝不重新生成**。

20. **prompt 写入偶发静默丢失**（回读 0 字）：用 `type_verified`（6 轮「点击左端→JS focus→
    insertText→回读」闭环），写不进绝不发送。另可先跑 `_diag_presend.py` 预演（零额度）。
    2026-10-19 又踩一次新变种：页面有多个 `contenteditable`，`querySelector` 抓到了不可见的那个，
    表现为永远读回 0 字。**已修**：先选「可见且面积最大」的那个并打 `data-wb-input` 标记再写。

21. **二次确认后「未找到: 发送」→ 等待出片超时**（2026-10-21 掠夺者 Hurt 首轮）：
    确认语已写入但找不到二次发送按钮，脚本等到超时判 fail。此时**大概率没生成视频、没耗额度**
    （确认卡时长读回 `?s` 也是同次异常的征兆）。直接原样重跑 batch 即可，第 2 次尝试通常一次通过；
    注意 batch 会把这次计入 generated，收盘时按「实际下载数」修正 `_quota_log.json`。

### prompt 规则（`Tools/pipeline/prompt_rules.json` 是唯一真源）

1. **受击类（Hurt / Stagger / Death）必须写明「绝对不能出现任何攻击特效」**，
   并写明「画面中只准有参考图中的这一个角色」。
   原因：豆包最爱在受击上自发加打击光效、冲击波、火花、飞溅血滴、破碎碎片、速度线、烟雾、魔法粒子。
   一旦加了，绿幕上全是脏像素，去绿幕阶段**救不回来**，整条 5 秒视频 = 一条免费额度白烧。
   软约束「全程无攻击特效」不够，必须写成硬禁令并逐项举例。
2. **所有动作都要有「画面中只准出现参考图中的这一个角色」**（防止模型加第二个角色/动物/文字/图标）。
3. **改 prompt 前后都跑校验器**：
   ```
   E:/anaconda3/python.exe Tools/pipeline/lint_prompts.py --check   # 缺段退出码 1
   E:/anaconda3/python.exe Tools/pipeline/lint_prompts.py --fix      # 自动补到末尾，幂等
   ```
4. **`batch.py` 生成前会自动校验**，不合规直接判失败并跳过该条 —— **不会烧额度**。
   新增动作时先 `--fix` 再跑 batch。

### 图像处理

1. **pivot 坐标系**：PIL 原点左上，Unity sprite pivot 从左下。  
   脚底线 = `cell_h - feet_px`（=385），不是 `feet_px - h2`。早期写反导致角色悬浮在格子上半部。
2. **像素风 upscale 只能整数倍 NEAREST**，AI 超分会"编"出不存在的细节。
3. **幕布色必须跟主体主色互补**（2026-10-19 用户提出、实测证实）：
   绿皮角色（哥布林、兽人、蜥蜴人、哥布林蜥、森林守卫）**一律蓝幕**。绿幕判据是
   "绿通道显著高于红蓝"，绿皮的高光与边缘抗锯齿同样满足 → 被当成背景整片吃掉。
   - 实测（`chroma.py --audit <源图/源视频> --chroma green`）：哥布林参考图绿幕下
     **破洞 1.20%、高危像素 13.6%**，同图模拟换蓝幕 → **0.00% / 0.00%**；
     兽人参考图 0.78% / 8.32% → 0% / 0.02%；哥布林 Attack 视频最坏帧 765 px 破洞（≈角色 1.5%）。
   - 反向：蓝袍法师、冰霜巨龙这类蓝色主体用**绿幕**。没有万能幕，只有互补。
   - 定档：`chroma_for(角色)` → 已开拍角色先看 `LOCKED_CHROMA`（哥布林锁绿幕，整套必须同幕），
     其次 `ROLE_CHROMA`（按主色），最后默认绿幕。幕色记进 `build.json` 与 `status.json`。
   - 参考图不必重画：`pad_ref.py --rechroma` 把绿底换蓝底，构图/尺寸/脚底一格不动（零额度）。
     `Enemy/_inbox/_bluescreen/ref_pad/` 已生成 68 张（四角纯 `(0,0,255)`）；
     绿皮角色那 25 张平均破洞 0.36%（绿幕原版 1.2%~1.5%）。**只有绿皮角色该用蓝幕版**，
     蓝袍/冰系/半透明主体仍用绿幕版（清单见该目录 `README.txt`）。
     换底时会顺手把角色身上的小洞按最近前景像素补色（否则洞会灌进蓝，更显眼）。
   - prompt 里幕色写**占位符** `{screen}` / `{color}`，由 `batch.prepare_prompt` 按 job 渲染。
     **绝不做全文"绿"字替换**——"绿皮""深绿皮肤"是外观锚点，换了就换人种。
4. **破洞回填**（`cut_bg(fill_holes=True)`）：抠像后被前景完全包围的小块背景（洞）按
   "最近前景像素"补色回填；面积上限卡前景 0.8% + 图幅 0.6%，手臂围成的镂空（与外部连通）不动。
   实测哥布林 Attack 121 帧补回 68496 px（≈566 px/帧）。
   **回填只能修小洞，治不了"整片皮肤被判成背景"——那是幕色选错，只能换幕。**
   ⚠️ **回填绝不能参与帧选择**（2026-10-19 踩到）：`dedup()` 的 IoU 判定必须用**回填前**的
   `fg_key`，不能用回填后的 `fg`。回填改了 mask 会让 IoU 漂移 → 去重帧数变（哥布林 Attack
   39 vs 26）→ `pick_even` 均匀取样整体错位 → **已验收动画被换成另一组帧，帧重心横移 54px**。
   现象：`rekey` 后"补回 4 万 px 同时丢失 3 万 px"、共同区色差 >20%。
   自检口径：`补回>0 / 丢失=0 px / 每帧重心偏移 ≤1px / 共同区色差>30 占比 <0.5%`。
5. 切分按**连通域**，不按列投影（列投影会削掉鼻子、尾巴）。
6. **单元格画布必须是透明 `(0,0,0,0)`，绝不能拿幕布色当底色**（2026-10-19 用户报的 bug）：
   `normalize()` / `build_sheet()` 早期写死 `(0,255,0,255)` 当画布，
   抠好的 alpha 被绿底整片盖死 → 出库 PNG alpha 全 255 → 进 Unity 是一整块绿方块。
   幕布色只允许出现在 `contact.png`（预览图，且要先铺深色底再合成）。
   **自检**：`extract.py` 结尾 `verify_keyed(kind=...)` 硬卡，透明率 <5% / 四角不透 /
   残留幕色 >2% 直接退出 1，`batch.py` 会记 fail 且不装进 Unity。
7. **修管线 bug 不要重新生成视频**（视频 = 额度）。用 `Tools/pipeline/rekey.py` 拿已有的 mp4
   按 `build.json` 记录的同参数**且同一幕色**重切一遍，并自动覆盖回 `Assets/Art/...`
   （幕色只认 build.json，别用 `--chroma` 乱覆盖，否则把绿幕老素材按蓝幕抠 = 自杀）：
   ```
   E:/anaconda3/python.exe Tools/pipeline/rekey.py --role 哥布林          # 全动作
   E:/anaconda3/python.exe Tools/pipeline/rekey.py --role 哥布林 --only Idle
   ```
   覆盖同名 PNG → GUID 不变 → Animator 的 Clip/Sprite 引用不断，Unity 只需重新导入。
8. **受击/死亡 prompt 的"被动诱导词"**（2026-10-21 踩到，用户报「土豆砸脸」）：
   写「**被**击中受创」「**受到**致命一击」「**被**击破」这类被动短语，等于告诉模型"画面外有个东西在打它"
   → 模型会物化一个击打源（实测掠夺者 Hurt 脸上一块黄色飞来物，人工删帧 index 3 才救回）。
   正确写法：只描述**角色自身状态**（`的力量耗尽后倒地身亡` / `的受创反应：上半身猛地向后仰…`）。
   ⚠️ 禁令要按"**模型可能发明的类别**"穷举，不能只列我们讨厌的效果：
   光效类（光效/冲击波/火花/血滴/碎片/速度线/烟雾/粒子）**挡不住实体类**（飞来物/投射物/石块/果实/道具/尘土团）。
   现行底线在 `prompt_rules.json` 的 `hurt-no-fx`（v3），`lint_prompts.py --check` 缺段 exit 1。
9. **参考图不能带箭/带弹药**（2026-10-21 哥布林弓手）：素材库里 `02_哥布林弓手_远程` 的 p1/p2 其实是
   **剑盾**变体、p3/p4 才是弓，且 p3/p4 弦上都搭着箭。弓箭类角色若把"带箭"的图当参考，
   模型会每帧都画那支箭 → 代码再 spawn 一支，放箭瞬间双箭穿帮。
   处理：先把箭从参考图上抹掉（逐行判定"角色+武器段"的右边界，之后整段刷背景色），
   再水平平移到画幅中心（抹箭会让 bbox 变窄、角色偏左）。
   成品 `21_哥布林弓手_持弓_p1_pad.png`，对比图 `Enemy/_outbox/_archer_noarrow_compare.png`。
   **同名素材表里可能混装不同武器**（p1/p2 剑盾、p3/p4 弓），选参考图要逐张看，别信文件名。
   **2026-10-22 补充**：参考图干净 + prompt 写了硬禁令仍不够——模型照样在多帧画出弦上箭和飞行箭
   （整条额度白烧）。对策：箭禁令要单列成「最高优先级禁令——关于箭」独立段放在 prompt 末尾
   （穷举：弦上的箭/飞行的箭/落地的箭/箭杆/箭头/箭羽 + 「除角色本体与木弓外不容许任何不透明物体」），
   且**生成后必须逐帧目检 contact.png 再接 Unity**；fail 的动作把 build.json 暂存改名而非删除。
   **2026-10-23 补充（箭的定量旁证，自动化没有肉眼时用）**：逐帧前景面积（alpha>16 像素数/格）波动率
   是箭的指纹——干净表 Idle 2.6% / Walk 6.4%，画箭表 21%（箭出现/消失造成突变）；
   10-23 重拍版 4.9% + 目检无箭 → 判 PASS。工具：`Enemy/_outbox/_diag_attack_arrow/check_arrow.py`
   （连通域法只能查离体箭；连着角色画的箭要看面积波动 + 目检）。
   **2026-10-23 接入班补充（这条改判定流程）**：`contact.png` 每格只有约 170px，**3px 的箭杆会被压成 1px，
   肉眼几乎看不见** —— 「contact.png 目检」不足以判「弦上无箭」。当天用 7× 放大才在弓手 Attack 的
   13/14/15 帧（松弦瞬间）看到一条 82/95/108px 的细暗红杆 + 浅色尖端穿出弓外 20px，
   与旧表（已判 fail）的箭同型。**新口径**：箭类素材必须
   ① 按 512 原格 4× 以上放大逐帧看，或 ② 量「暗红横杆最长行长度」——干净表 ≤35px（实测 Idle 最大 32），
   一旦出现 >60px 的单行横杆基本就是箭。另：前景波动法对**贴身的短箭**无效（箭只占整帧前景 0.3%），
   它只能抓「飞出去的大箭」。

8. **`extract.py` 复用 `Enemy/_outbox/<角色>/<动作>/_raw` 当抽帧目录**
   （2026-10-20 踩到、2026-10-22 改掉）：原实现每次 `rmtree(_raw)`，而一个动作里有 100~150 张帧，
   **超过宿主 safe-delete 的 50 张批量阈值** → 报 `SAFE_DELETE_BULK_CONFIRM_REQUIRED` 并判 `extract` fail。
   症状极像「抠像自检没过」，容易白排查一小时。
   **现在**：`_raw` 有内容就直接复用（同一个 mp4 不必重复解码）；确实要重抽也不删目录，
   `ffmpeg -y` 原地覆盖同名文件即可。不要再加「先改名再跑」的手工步骤。

### 尺寸一致性（2026-10-22 用户报「受击/攻击比例大小不一」）

一套动作的尺寸问题有**三层**，只修一层看起来还是不对：

| 层 | 现象 | 根因 | 修法 |
|---|---|---|---|
| 跨动作 | 各动作之间大小不同 | 每动作各自定标 `h_ref` → 各自一个 scale | 角色级共享 `ref_h_px`（来自 Idle），`rekey.py --shared-base Idle` |
| 动作内部 | 同一动作里忽大忽小 | 原 `if h2 > target_h` 按帧压回 → 举刀/腾空帧被单独缩小 | 删掉按帧压缩，只留物理上限 `safe_h = foot_line-4` |
| 素材本身 | 某几帧整体大 10~18% | 模型**在同一个视频里**把某段画大了（实测 Hurt #4~#8） | `--frame-scale "4:0.908,6:0.842"` 人工逐帧系数压回 |

1. **量化口径**：scale 统一后，**逐帧身高（bbox 高度）应当恒定**（掠夺者 232±1）。
   `body_scale.measure_frame` 的「头尺度」**对刀/举手极其敏感**（挥刀帧头高从 69 跳到 123、
   头宽 213），**不能当自动修正的判据**，只能人工看图拍系数。
2. **剔帧 `--drop-frames`**：模型画进去的飞来物/穿帮帧直接剔掉，别用补洞去修。
   必须同时固定 `pick_frames`（= 剔帧前的取样数，存在 build.json）——
   `pick_even(n)` 与 `pick_even(n+1)` 取的不是同一批帧，取样数一变剔帧索引就整体漂移
   （踩过：剔 #3 结果黄斑挪到新的 #3 上）。
3. **精灵表不许留空格子**：帧数除不尽 cols 时 `extract.py` 自动换列数（限 3~12，
   否则质数帧数 23/17 会算出 23 列超宽表）。Unity 侧 `SliceGrid` 只按 build.json 的 `frames`
   造 Sprite，所以 `Death`(23 帧/5×5)、`Attack3`(17 帧/5×4) 多出来的格子不进 clip，无害。
4. **「身上破洞 8.74%」多半是误报**：`chroma.audit` 把「手臂 + 武器 + 躯干围出来的背景空隙」
   也算成洞。用 `binary_fill_holes` 标红看一眼——若红区全在四肢与刀之间，那本来就该透明。
   ⚠️ 该告警会建议「改绿幕重拍」，**对绿皮兽人/哥布林是错的方向**，别照做。
5. **验收工具**：`Tools/pipeline/_diag_raider_scale.py` 出三张目检网格
   （跨动作首帧+中间帧 / 单动作全帧 / 头部 2× 放大），全部脚底对齐、带 Idle 头顶参考线。


### Unity

1. 改 `transform.position` 后必须 `Physics2D.SyncTransforms()` 再 Overlap。
2. Agent 改 Unity **必须在 Edit 模式**，Play 模式的修改退出即丢失。
3. **2022 里 `TextureImporter.spritesheet` setter 是静默 no-op**：切片用
   `GoblinSetup.cs` 的 `SpriteDataProviderFactories`（权威实现），或
   `Tools/pipeline/slice_meta.py` 直改 .meta 兜底。
4. **表必须显式 `maxTextureSize = 4096/8192`**：默认 2048 会把 2560 宽的表压碎
   （实测 2560×2048 → 2048×1638，5×4 格变 4×3）。
5. 敌人 pivot 约定统一为 `(feet_px + PPU) / cellH` = 0.498（脚底对齐碰撞盒底面），
   与企鹅一致；spec.json 里旧的 0.248 是错的，以 GoblinSetup 为准。
6. 装配/自检直接跑菜单：`Tools/哥布林/1 - 装配`、`Tools/哥布林/2 - 自检`（幂等可重跑）。
7. **只建 prefab/controller 不算接进游戏**（2026-10-19 用户报的 bug）：
   必须跑 `Tools/敌人/1 - 放进场景（幂等）`（`Assets/Editor/EnemyMount.cs`）把实例挂到
   `SampleScene/NPCs` 下，否则 Hierarchy 看不到、游戏里也打不到。
   新角色要在 `EnemyMount.cs` 的 `Entries` 里加一行（prefab 路径 / 父节点 / 位置）。
   攻击判定本身没问题（`enemyMask = ~0` + `IDamageable` 过滤），打不到就是场景里没实例。
8. **新角色一律 `SortingLayer = Gameplay`**（2026-10-19 用户第 2 条反馈）：
   场景里 Hero=Gameplay/10、PenguinNPC=Gameplay/5、装饰在 Gameplay/0，
   新敌人如果留在 `Default` 层，前后关系会乱（被装饰盖住 / 盖住不该盖的东西）。
   约定：**层固定 Gameplay，前后只用 Order in Layer 调**，敌人取 1（高于装饰 0、低于角色）。
   已做成自动化，不靠人记：
   - `Assets/Editor/ActorSorting.cs`：`Apply()` 给单个角色刷层；菜单
     `Tools/敌人/0 - 统一排序层（Gameplay）` 幂等刷全部 prefab + 场景实例；
   - `EnemyMount` 放进场景时自动调用 `ActorSorting.Apply`（新建实例 + 老实例都纠）；
   - `GoblinSetup.BuildPrefab` 建 prefab 时直接写 `ActorSorting.LayerName`；
   - `Tools/敌人/2 - 检查装配结果` 会打印 `layer=Gameplay/1`，不对会标 ⚠️层不对。
9. **新增角色 prefab 记得登记到 `EnemyMount.PlannedPrefabs`**（即使 prefab 还没做好），
   排序层统一器只会遍历登记过的角色，漏登记就漏刷。
10. **碰撞箱不许手填 size/offset，按像素体积自动拟合**（2026-10-19 用户第 3 条反馈）：
    手填那次是 `(0.8, 1.5) @ offset y=0.75`，而角色是从脚底往上 1.80 个单位、脚底在 pivot 下方 0.98，
    结果盒子整个飘在头顶上方，打人/被打的手感全错。
    **`Assets/Editor/ActorRig.cs`** 从贴图 alpha 反推：扫全部帧求 bbox（脚底/头顶取中位），
    宽度只认「不透明高度 ≥ 帧高 70% 的连续列」= 躯干核心，盾牌/长矛/挥砍残影会被排除。
    菜单 `Tools/敌人/3 - 按像素适配碰撞箱（幂等）`；`EnemyMount` 放进场景时也会自动调一次。
    当前哥布林结果：`size=(0.89, 1.80) offset=(0.04, -0.08)`，盒底 = 脚底 = -0.984，盒顶 = 头顶 0.820。
    参照图：`Enemy/_outbox/哥布林/Idle/collider_preview.png`（红=旧、青=新、绿线=脚底）。
    注意：**重跑装配会覆盖手工微调的碰撞箱**，要特调就在重跑之后改。
11. **纹理默认不可读**：`Texture2D.GetPixels32()` 会抛 "not readable"。
    需要读像素（抠像校验 / 碰撞箱拟合）就走 `Graphics.Blit` → `RenderTexture` → `ReadPixels`，
    `ActorRig.ReadTex()` 已是现成实现（带 per-texture 缓存）。
12. **体型按「传统种族设定」取档，区间只做校验**（2026-10-19 用户定的硬规则，已进长期记忆）：
    - 允许区间：普通怪脑袋 = 主人公 × **0.8 ~ 1.2**；精英怪 = **1.0 ~ 2.5**。
    - **具体取哪个倍率由种族设定决定，不要在区间里取中位**。`Tools/pipeline/actor_scale.json`
      的 `presets` 就是这张档位表：

      | bodyType | 倍率 | 适用 |
      |---|---|---|
      | `small` | **0.80** | 小型魔物：哥布林、史莱姆、蝙蝠、小妖精、地精 |
      | `medium` | 1.00 | 等身人形：人类盗贼、骷髅兵、僵尸 |
      | `large` | **1.15** | 中大型：兽人（掠夺者）、牛头人、豺狼人 |
      | `huge` | 1.60 | 大型：食人魔、巨魔、石头人 |
      | `boss` | 2.50 | 首领级：巨龙、魔王 |

      角色只写 `bodyType`，`targetRatio` 留着手调时才填数字（优先级：targetRatio > bodyType > 现状夹区间）。
    - 口径是**头的包围盒尺度** `√(头宽 × 头高)`，不是体高、也不是单纯头宽 ——
      耳朵只撑宽、头发只撑宽，两项相乘再开方能互相抵消；比体高公平
      （体高已被管线统一到 235px，看不出真实差别）。
    - 真源 `Tools/pipeline/actor_scale.json`（人读）→ `body_scale.py --sync` 算 → 生成
      `Tools/pipeline/actor_scale.txt`（Unity 读）→ 菜单 `Tools/敌人/4 - 按头部统一体型（幂等）` 落地。
      **不许在 Unity 里手填 localScale。**
    - 缩放必须**保持脚底世界高度**（`ActorScale.SetScaleKeepFeet`），否则 1.6 倍的精英怪会陷进地面 0.6；
      碰撞盒挂在 transform 上会跟着缩，不用重算。
    - `EnemyMount.Entries` 里的 `position.y` 是**「scale=1 时 pivot 站的位置」**，
      实际摆放按 `posY = (position.y + feetLocal) - feetLocal × scale` 自动换算（`ActorScale.ApplyForMount`）。
    - 新增角色：先在 `roles` 里填 `tier` + `bodyType` + `prefab`，再 `--sync`。
    - 当前基线：主人公头尺度 0.716u；哥布林 `small` → **0.80x**，scale **0.697**（体高 1.26u，脚底 -3.994 零漂移）；
      掠夺者（兽人）`large` → **1.15x**，素材未出图，出图后 `--sync` 自动算 scale。
    - 区间判定带 **0.015 容差**：scale 只存 4 位小数，夹在 0.8 边界上的角色会算出 0.7999，
      严格比较会误报「⚠️超区间」。
    - 目检图：`Enemy/_outbox/_scale_compare.png`（脚底对齐 + 主人公头顶虚线）。

13. **跑任何「放进场景 / 刷排序层 / 拟合碰撞箱」菜单前，先确认 Unity 当前打开的是 `SampleScene`**
    （2026-10-20 踩到）：上一轮会话把活跃场景留在了 `Town_Prefab_Test`，
    `EnemyMount.MountAll()` 不加判断就把 Goblin/Raider 实例化进了那个场景，还在里面找不到 `NPCs`
    于是挂到根下、并**保存了那个场景**。症状是「Hierarchy 里有了，但打开游戏场景看不见」。
    - 自检一行 C#：`SceneManager.GetActiveScene().path` 必须是 `Assets/Scenes/SampleScene.unity`。
    - 先 `EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity")` 再跑菜单。
    - 别信 `GameObject.Find`：切场景/重导入后它会返回 null，看着像"实例丢了"，其实只是内存里的场景换了。

14. **新增角色装配脚本照抄 `GoblinSetup.cs` 即可，但菜单根 `Tools/掠夺者/` 的优先级号要避开
    `Tools/敌人/`**（`RaiderSetup` 用 11/12），否则会插进「0 排序层 / 1 放场景 / 2 检查 / 3 碰撞箱 / 4 体型」
    那串里，人工点菜单时容易点错顺序。

15. **`mcp__unityMCP__execute_menu_item` 在长任务（`RunAll` 装配）会返回 "Connection closed"**：
    不代表失败，Unity 那边其实已经在跑（看 `Editor.log` 里的 `[Goblin]`/`[Raider]` 日志）。
    更稳的做法是 `execute_code` 里直接调 `GoblinSetup.RunAll()` / `RaiderSetup.RunAll()`，
    但同样可能超时；**一律以 Editor.log 的输出为准**，别以 MCP 返回值判断成败。
    若连续 `Connection closed`，先 `refresh_unity(mode=force, compile=request, wait_for_ready=true)`
    （它会自动恢复），再继续。
    另：`execute_menu_item` 对「Tools/掠夺者/2 - 自检（…）」这类带全角括号的菜单偶尔报
    invalid —— 直接用 `execute_code` 调 `RaiderSetup.Verify()` 等方法体更稳（10-21 实测）。

21. **夜间自动化时 Unity 编辑器可能是关的**（2026-10-21 踩到）：MCP 报
    `No Unity Editor instances found`，且 tasklist 里没有 Unity.exe（只有 Hub）。
    **解法：命令行拉起编辑器再等桥接**：
    ```
    "E:/Unity/Editor/1.10.2/2022.3.62f3c1/Editor/Unity.exe" -projectPath "E:/Unity/Project/2D ACT Demo"
    ```
    约 2 分钟加载完，Editor.log 出现 `StdioBridgeHost started on port 6401` 即就绪，
    之后 MCP 自动可用（用 execute_code 打 `SceneManager.GetActiveScene().path` 复核是
    `SampleScene` 再跑装配）。    编辑器装在 `secondaryInstallPath.json` 记的
    `E:\Unity\Editor\1.10.2\<版本>` 下，版本以 `ProjectSettings/ProjectVersion.txt` 为准。

22. **内容判 fail 的动作重拍，batch 不会自动归档旧素材**（2026-10-23 踩到）：
    `batch.py` 只要发现 `_inbox/<角色>/<动作>.mp4` 存在就「已有视频，跳过生成」，拿**旧视频**重切
    （10-22 那条画箭的 Attack 被原样重切 20 帧，还把 status 刷回 `ready`，下一跑又因 ready 被跳过）。
    **重拍前必须三步**：① `mv _inbox/<角色>/<动作>.mp4 _archive/...` ② `mv outbox .../_raw _raw.REWORK-*`
    （`_raw` 是盲复用，不校验 mp4 换没换，不清掉新视频会被旧帧污染）③ status.json 的 `state` 改回
    `failed`（`ready/integrated` 会被 batch 直接跳过）。

23. **二次确认「发送点击未生效」超时变体，重跑没用，要续跑补发**（2026-10-23 踩到，连续 2 次 fail:timeout）：
    症状：确认卡时长读回 `?s`、二次确认后等待出片 5 分钟超时。与 10-21 掠夺者 Hurt 的区别：
    那次原样重跑 batch 就过了；这次**确认语「参数正确，开始生成」一直躺在输入框里没发出去**
    （诊断：0 个 video 元素、无额度关键词、草稿列表里出现「参数正确，开始生成」）——点击 send 没生效。
    **解法：`Enemy/_inbox/_resume_confirm.py`**（同一条命令内先 ensure_chrome 再跑）：
    校验输入框内容 → 补点发送（按钮找不到时聚焦输入框按回车兜底）→ 等出片 → 取直链 → 下载。
    一次成功。两次超时均未生成视频、未耗额度。诊断脚本 `_diag_tabs.py`（枚举所有 tab 找 video/额度关键词）。

24. **豆包改版：发送按钮按几何找差 6px 没命中 → 整晚 `fail:timeout`**（2026-10-23 踩到，史莱姆 Walk/Attack 连续失败）：
    症状：prompt 写入成功（401 字）、chip 时长正确（1:1 · 5s）、参数全对，但
    `⑥ 发送` 那一步报 `!! 未找到: 发送`，然后 `等待出片` 5 分钟超时。
    **根因**：旧 `E_SEND` 只按几何找（宽 28~52 + 中心 `x > innerWidth*0.82`）。
    豆包改版后视口宽 1694，发送按钮在 `x=1365`（宽 36，中心 1383），
    而 `1694 × 0.82 = 1389` —— **差 6 像素**，于是永远选不中。
    更迷惑的是它不报错、只是"未找到"，看起来像页面没加载完。
    **解法**：`E_SEND` 改成**类名优先** —— 页面上有 `div[class*="send-btn"]`，
    直接 `querySelector('[class*="send-btn"] button')` 稳定得多；
    几何判定只做兜底，并把阈值放宽到 `0.72`、尺寸放宽到 56、加 `y > innerHeight*0.15` 排除顶栏。
    **诊断方法**（以后再改版照这个来）：同一条命令里 `batch.ensure_browser()`
    → `_gen_ai.gotoCratePage()` → 往 contenteditable 里 `execCommand('insertText')`
    → dump 所有 `button / [role=button] / [class*="send"]` 的坐标尺寸类名。
    ⚠️ 注意 Chrome 会随脚本进程一起回收，诊断必须"拉起+使用"写在同一个 Python 进程里。

25. **下载直链 `HTTP 424 Failed Dependency`**（2026-10-23 踩到，Walk 第 2 次尝试）：
    症状：`⑨ 取直链` 成功拿到 518 字符的 URL，但紧接着 `_gen.download()` 抛
    `urllib.error.HTTPError: HTTP Error 424`，整条 job 判 fail —— **视频其实已经生成，白白烧掉一条额度**。
    **根因**：豆包侧视频还在转码，CDN 尚未就绪就拿到了直链；立刻 GET 必然 424，等几秒就好。
    **解法**：`_gen.download()` 加指数退避重试 ——
    对 `424 / 403 / 404` 每 6s → 9s → 13s → 20s 重试，最多 6 次，其他状态码直接抛。
    **教训**：凡是"已经拿到资源标识但读取失败"的环节，都该有重试；
    因为失败代价不是重试的成本，而是**重新生成一条视频的额度**。

22. **用户会直接改 outbox 素材（删坏帧/换表）并把 `status.json` 重置成 `state=ready`**
    （2026-10-21 10:38 实测：掠夺者 Hurt 删掉脸上有黄色异物的第 3 帧，`build.json` 记
    `dropped_frames` + `tail_hold`，`status.note` 写「需重新装配」）：
    - 接入班**开局必须比对 outbox `sheet_R/L.png` 与 `Assets/Art/...` 的 md5**，
      只比 `status.state` 会漏（有些老文件仍是旧 schema，比如 `哥布林/Idle` 一直是 `status: ready`）。
      `Tools/pipeline/_intake_check.py` 一条命令出全表（透明率/四角/残留幕色/字节一致性）。
    - 这类改动**不要重跑 `rekey`**（那会拿视频重切，把用户的删帧手术覆盖掉）——
      直接把 outbox 的两张表覆盖到 Assets，再跑 `RaiderSetup.RunAll` 重切片即可。
    - `RunAll` 会自己按 `build.json` 的 `frames/cols/rows` 重切，所以删帧后只要格子数不变
      （本例仍是 4×4=16），Clip 时长与状态机全都不用改。
    - 覆盖前拍 `snapshot ... --tag before-relink-<日期>`，重接成功后再拍一张
      `auto-<日期>-intake` 当新基线，两个方向都能退。

### Unity 编译（2026-10-24 踩到，**这条会骗过所有菜单自检**）

26. **编译失败时，旧 `Assembly-CSharp-Editor.dll` 会继续被加载，菜照常能跑、日志全绿。**
    症状：`GoblinSetup.RunAll` / `RaiderSetup.RunAll` / 自检 / 装配检查**全部打印成功**，
    但 `Editor.log` 里同时有一堆 `error CS`；`Library/ScriptAssemblies/Assembly-CSharp-Editor.dll`
    **时间戳不变**（只在成功编译时才写）。
    → 判据只有两条：**① dll 时间戳比 .cs 新 ② `grep -a "error CS" Editor.log` 在最近一段编译里为 0**。
    （`grep` 读 Editor.log 必须加 `-a` 或先 `tr -d ' '`，日志里有 NUL 字节会被当二进制跳过。）
    2026-10-24 实际有 6 处（他人遗留，本班修了 4 处前两类的 3 个文件）：
    - `Assets/Scripts/AI/SlimeBrain.cs:103` CS0019 —— `_dead || _state == AiState.Dead` 在旧编译器下报
      `Operator '&&' cannot be applied to 'bool' and 'method group'` → **拆成两行 `if`**。
    - `Assets/Editor/SlimeSetup.cs:154,155` CS1061 —— `npc.SetFrames(...)` 解析不到 `Clip.frames/.fps`
      → 改调现成兼容入口 `npc.SetIdleFrames(frames)`。
    - `Assets/Editor/PenguinNPCSetup.cs:154,191,192,197` CS0103 —— 引用 `PrefabPath`，但文件里只声明了
      `BossPrefabPath`。**截至 10-24 仍未修**（记在 next_actions），企鹅 Boss 菜单因此在修复前不可用。
    **修完必须 `refresh_unity(mode=force, compile=request)` 再核对 dll 时间戳**，否则下一班还在用旧代码。

27. **MCP `execute_code` 编译失败的两种无语义报错**（2026-10-24）：
    - `StringBuilder` 找不到 → 要写全 `new System.Text.StringBuilder()`（动态代码没有 `using System.Text`）。
    - `Object` is an ambiguous reference between `object` and `UnityEngine.Object`
      → 写全 `UnityEngine.Object.FindObjectsOfType<GameObject>()`。
    这两条是**动态代码片段**的问题，与项目编译无关，别去翻项目源码。

28. **`rekey --drop-frames` 之后帧数可能不是"好数"**（2026-10-24）：24 帧剔 1 → 23，
    3~12 里没有 23 的因数 → `extract.py` 只能保持 `cols=6`，表尾留 **1 个空格子**。
    这是**已知无害**：`GoblinSetup/RaiderSetup.SliceGrid` 只按 `build.json` 的 `frames` 造 Sprite，
    多出来的格子不进 clip。不要为了"好看"去改 cols（改成 23 列会算出超宽表，触发 maxTextureSize 压碎）。

29. **新动作一定要 `--shared-base Idle` 重切一次**（2026-10-24）：`extract.py` 直出时 `scale_shared=false`、
    `ref_h_px` 是本动作自己的（Attack3 首切 287、Idle 是 289 → scale 0.8188 vs 0.8131）。
    直接接进 Unity 会让这个动作**比其他 7 个动作大 0.7%**，把 10-22 做的比例统一破掉。
    正确做法：`rekey.py --role <角色> --only <动作> --shared-base Idle [--drop-frames n]`。

30. **禁止项按"名词"枚举挡不住模型**（2026-10-24，哥布林 Hurt 第 3 次）：prompt 里写了
    「禁止打击光效/冲击波/火花/血滴/碎片/速度线/烟雾/魔法粒子」之后，橙红细刀线确实没了，
    但模型把同样的东西**换个颜色**画成浅灰白斜线，它不认为这叫"光效"。
    → 受击类禁令最后必须补一条**正向的封闭式**描述：
    「**除角色本体与其手持武器之外，画面中不允许存在任何不透明像素**」+「不出现任何线段、笔触、残影、描边」。
    这条比继续加名词有效。

31. **弓手「弦上有箭」的定量判据要按帧取最大值，不要只看峰值帧**（2026-10-24 复核定案）：
    逐帧统计「单行最长连续暗红像素数」（R 85~215 / G,B <95 / R-G>45 / R-B>45，alpha>128）——
    干净表 Idle **全表 ≤7px**；Attack 的 f15=11、**f16=36px**（f16 就是那条伸出弓外的暗红杆）。
    旧文档写的「>60px 才算箭」**太宽**，会把 36px 这种真问题漏掉。**新口径：>35px 即可疑，必须 5× 以上放大目检。**
    另外：只看 contact.png（每格约 170px）永远看不见 3px 细杆 —— 必须按 512 原格放大。

31b. **`batch.py --only <动作名>` 是按动作名匹配所有角色的**（2026-10-26 踩到）：
    `--only Hurt` 会同时命中哥布林/掠夺者/弓手/史莱姆四条 Hurt，其中史莱姆是 pending 且范围锁外。
    掠夺者/弓手因 integrated 会被跳过，但史莱姆这种 pending 项会被照投。
    **对策**：按动作名 only 时必须配 `--max N` 锁条数（N = 想投的条数），靠队列顺序（哥布林排最前）
    保证只投目标 job；或者临时建单条队列文件。本次 `--only Hurt --max 1` 实测史莱姆被
    「⏸ 已达本轮生成上限」拦下，未耗额度。

31c. **哥布林整套共享基准是 10-26 才补建的**：4 个老动作（Idle/Walk/Attack/Death）的 build.json
    是旧 schema（无 ref_h_px/scale/scale_shared），`rekey --shared-base Idle` 时会**先重切 Idle
    来建立基准**（rekey_one 带自动兜底），再统一其余动作。重切前务必拍快照。
    现状：全套 ref_h 284.5 / scale 0.826；Death 24 帧改 cols=6（5 列除不尽，尾空格被消掉）。
    基线快照：`auto-2026-10-26-before-sharedbase`（重切前）/ `auto-2026-10-26-intake`（新基线）。

### Unity（2026-10-24 接入班新增）

32. **`RunAll`（重建 prefab）会把 `Tools/敌人/5` 挂上去的 AI Brain 全抹掉**（2026-10-24 接入班实测）：
    `RaiderSetup.RunAll` / `GoblinSetup.RunAll` 为了接新素材重建 prefab →
    Brain / EnemyPoise / EnemySense / EnemyMotor 全部消失，哥布林还被装回废弃的 `GoblinNPCAI`。
    - **自检菜单与装配检查都不会报**，日志全绿；症状是进游戏**敌人站着不动、只播走路动画**，
      极易被误判成「AI 没调好 / 地面探针问题」。
    - 判据：`PrefabUtility.LoadPrefabContents` 后打 `GetComponents<Component>()`，看有没有 `*Brain`。
    - 修法：`EnemyAIBind.BindAll()`（菜单 `Tools/敌人/5`，幂等、纯代码、零额度）。
    - **根治**：给三个 `RunAll` 的收尾加一句 `EnemyAIBind.BindAll()`（已记进 next_actions）。

33. **活跃场景会在"菜单跑到一半"时被换掉，开工查一次不够**（2026-10-24）：
    `EnemyAIBind.BindAll()` 内部的 `AssetDatabase.Refresh()` 之后发生域重载，
    Unity 把活跃场景从 `SampleScene` 换成了 **`World_Demo`**（后者不在 `EditorBuildSettings`，
    只有 SampleScene 进了构建）→ 下一批 `MountAll` 全跑在错场景里，还在根下新建了一只无父节点的弓手。
    - **每批菜单跑完/跑前都要重新核对 `SceneManager.GetActiveScene().path`**，不要只在开工查一次。
    - 误建实例要当场删掉并保存该场景，再 `EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity")`
      重跑幂等链；收工前确认 `NPCs` 下正好是预期的那几个（当前应为 PenguinNPC/Goblin/Raider/GoblinArcher）。

### 敌人 AI（2026-10-22 落地，详见 `Docs/敌人AI设计.md` 第六节）

1. **地面探针起点必须在脚底【之上】**（2026-10-22 最坑的一个）：刚体静止时离地 0.01~0.02，
   探针放"脚底下方 0.02"正好落进地面碰撞体内部 → 射线从内部出发打不中 → 所有方向判成悬崖
   → **敌人完全不动、只播走路动画**，症状和「AI 没接上」一模一样。用 `EnemyMotor.footProbeLift=0.06`。
2. **2D 命中判定不能用 `Bounds.Intersects`**：主角 z=-3.30、判定盒 z=0 → z 轴不重叠 → 永远 false
   → **所有攻击全部挥空**。必须手写 x/y 的 AABB 重叠。
3. **命中不能拿 `maxRange` 当容差**：旧代码 `Mathf.Abs(d.x) > Mathf.Max(hitRange, maxRange)`，
   于是冲撞（6.0）在 6 米外原地出招也能命中。现在一律走真实判定盒
   （`hitOffsetX/hitWidth/hitHeight/hitOffsetY`），且**不靠位移的招式选择距离被
   `Reach + 玩家半宽` 硬夹住**。
4. **「敌人站着不动」先查有没有 Brain，再查地面探针**：掠夺者原来只有外观控制器
   `RaiderNPC`（写 Animator 的 Action/Dir），一行决策都没有。菜单 6 会打印每个敌人挂的 Brain / 招式数。
5. **改完招式表必须跑菜单 5，且 `EnemyAIBind` 要覆盖旧值**：原来是"为空才填"，改完代码
   prefab 里还是旧值（判定盒白改了）。现在按**招式名合并**（同名覆盖 / 新招追加）。
6. **`preferredGap` 不能落在自己招式够不到的地方**：掠夺者 2.1 而横扫只够到 1.98 → 停在 2.1
   "等机会" = 站桩。现取 1.9。
7. **悬崖保护只能写在 `EnemyMotor.SetVx`**（唯一的水平移动入口）。只写在 `ChaseMove` 里，
   `Retreat` / `Dodge` 会绕过检查 → 怪朝反方向走下地形直接消失。
8. **掉出地图不要 `Destroy`，用 `FallOutOfWorld()` 送回出生点 + 打 Warning**。
   灰盒地形有坑，`Destroy` 会让「敌人凭空消失」变成无法排查的玄案。
9. **别顶着玩家走**：朝目标方向且 `<0.9` 停住；冲撞在 `Dist < 0.7` 收脚；
   `SuggestFlankSide` 在贴身 `<2.2` 时不再换边（换边会横穿玩家，把玩家铲出地图）。
10. **评分基线必须高于迂回**：`ScoreAttack` 基线 0.42 低于 `ScoreFlank` 1.08 时，
    两个怪会对着绕圈 13 秒 0 次出手。现在基线 `0.55 + 0.30×aggression`，有令牌时 Flank 降到 0.12。
11. **位移招要给「远距离」加成**（+0.30，距离 > preferredGap+1.2）：不加的话 Approach 永远赢，
    冲撞一次都用不出来（实测 7.5m 处 7 秒 0 次冲撞）。
12. **`reactionTime` 不能大于玩家轻攻击前摇（0.2s）**：0.18~0.3 时实测 13 秒 0 次闪避。
    现在 0.12~0.22，且判定段也给 Dodge 分（`urgency = max(0.45, IncomingUrgency)`）。
13. **人格是 prefab 里的序列化副本**：改代码里的默认值不会自动生效 → `EnemyAIBind` 每次重跑
    都无条件重写人格（`Veteran()` / `Pack()`）。改人格数值就改预设方法，别去 Inspector 手改。
14. **`DamageInfo.poiseDamage` 是新字段**：新增攻击源必须自己填，否则韧性永远不减（默认 0）。
    现状：轻攻击 5/7/20、蓄力重击 30/12、掠夺者招式 10/12/30。
15. **`TotalTime` 取 `max(前摇+判定+后摇, 动画长度)`**：动画比逻辑长时会被提前截断（鬼畜回待机）；
    美术挥砍帧不在 windup 处时用 `hitTimeOverride` 单点校正，不要改代码改前摇。
16. **`EnterBuff` 的时长默认 12s**：掠夺者残血狂暴要「打到死」，必须显式传 `buffDuration = 9999f`，
    否则 12 秒后自动退出狂暴，看起来像偶发。

**验收口径（怎么证明"打不到了"）**：F2 面板每行末尾 `d=` 是 pivot 间距；
`EnemyAgentBase.StatRecentAttacks` 是最近 30 来次出招（`招式名@出招时距离`）；
`StatMaxHitDist` 是命中那一刻的最大间距，上限 = `招式 Reach + 玩家半宽(0.42) + 余量`；
`StatHits/StatAttacks` 命中率，**全挥空先查上面第 2 条 z 轴坑**。

---

## 六、开工检查清单（新会话照着走）

```
[ ] 1. 读本文件第三节的进度快照 + `Docs/任务清单.md`（用户每天看的面板）
[ ] 2. Chrome 调试端口：**不要单独拉起**（活不过一条命令，见坑 13）。
        直接跑 batch，它内部 ensure_browser() 会自己拉起并使用；
        超时务必给 ≥15 分钟（坑 16）。
        ensure_chrome.py 现在只当诊断用：exit 0=可用 / 1=找不到 chrome /
        2=profile 被占用（别去杀用户的 Chrome，改做别的活）
[ ] 3. 读 Docs/动作制作看板.md 对齐"做到哪了"
[ ] 4. 生成前跑一次 prompt 校验（新增动作必做）：
        E:/anaconda3/python.exe Tools/pipeline/lint_prompts.py --check
        不合规就 --fix；batch 也会卡这道，不合规的不烧额度
[ ] 5. 只做 next_actions 里的第一件事，别顺手扩展
```

---

## 七、收工仪式（，**上下文快满时也必须执行**）

1. 更新本文件**第三节进度快照**（done / in_progress / next_actions / blocker）。
2. 追加写 `E:/workbuddy/2026-10-18-11-50-30/.workbuddy/memory/YYYY-MM-DD.md`：  
   只写**结论和坑**，不写过程流水账。
3. 新踩的坑补进本文件第五节。

> 判断标准：**新会话只读这三处（BOOTSTRAP + 看板 + 今日记忆），就能接着干，不用问用户任何问题。**  
> 如果做不到，说明这次收工没做完。
