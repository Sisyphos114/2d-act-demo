# 敌人 AI 设计 · Enemy Brain v1

> 2026-10-22 落地。回答两个问题：**为什么兽人战士站着不动**，以及**「更聪明的敌人」是怎么实现出来的**。
> 代码入口：`Assets/Scripts/AI/`（运行期）+ `Assets/Editor/EnemyAIBind.cs`（接入菜单）。

---

## 一、为什么兽人战士没有行为

不是配置漏勾，是**根本没有行为脚本**。

`Raider.prefab` 上原来只有 6 个组件：Transform / SpriteRenderer / Animator / Rigidbody2D /
BoxCollider2D / EnemyHealth / RaiderNPC。

其中 `RaiderNPC` 只是**外观控制器**（把 `Action` / `Dir` 两个 Int 写进 Animator），
它不含任何决策。`RaiderSetup.cs` 里当时写得很清楚：

```csharp
go.AddComponent<RaiderNPC>();
// 三招式 AI 属 O2-KR2，素材齐了再写 RaiderNPCAI（现在先保证能看见、能被打）
```

所以它能被打、会掉血、会死，就是不会动。

### 顺带查出来的三个场景问题（都已修）

| 问题 | 表现 | 原因 | 修法 |
|---|---|---|---|
| 敌人悬空下坠 | 进 Play 后敌人往下掉 | 地形换成新 Tilemap 后地面在 `y≈-8.98`，而 `EnemyMount` 里还写着 `y≈-3.01` | `EnemyMount` 增加 `snapToGround`：按 x 射线找地面，再按**碰撞盒底边**对齐（不能只看 position.y，体型 scale 不同会让精英陷进地里 1 个单位） |
| 哥布林/弓手消失 | 玩一会敌人不见了 | 放在 `x=1.5` / `x=10`，而地面只覆盖 `x ∈ [-23, -3.5]`，出生就在虚空里 | 改到 `x=-7.8` / `-16`，同样走地面吸附 |
| 主人公出生在空中 | 一进 Play 先自由落体 4.7 单位 | Hero 摆在 `y=-4.30` | 对齐到地面 `y=-7.94` |

> 另外 `PenguinNPC` 原来在 `x=-1.42`（地面外），会一路掉到 y=-35000，已挪到 `x=-19.5`。

---

## 二、架构：四层 + 一个协调器

```
                 ┌─────────────────────────────────────────────┐
   只读快照       │ EnemySense   战场感知                        │
                 │  距离/高度差 · 玩家在起手还是后摇 · 是否被击倒 │
                 │  · 是否在闪避 · 威胁度 · 破绽度              │
                 └──────────────────┬──────────────────────────┘
                                    ↓
                 ┌─────────────────────────────────────────────┐
   打分决策       │ BattleWisdom   战斗智慧（人格权重）           │
                 │  Attack / Dodge / Approach / Flank / Hold    │
                 │  / Retreat / Buff  每个算一个 0~1.5 的分    │
                 └──────────────────┬──────────────────────────┘
                                    ↓  EnemyIntent（意图 + 理由 + 分数）
                 ┌─────────────────────────────────────────────┐
   执行           │ EnemyAgentBase 状态机 + EnemyMotor 运动层     │
                 │  前摇→判定→后摇 · 受击霸体 · 破防 · 死亡       │
                 │  悬崖保护 · 掉出地图兜底                      │
                 └──────────────────┬──────────────────────────┘
                                    ↓  ApplyPose(actionId, dir)
                 ┌─────────────────────────────────────────────┐
   表现           │ RaiderNPC / GoblinNPC / ArcherNPC            │
                 │  （只写 Animator 的 Action/Dir，不做决策）    │
                 └─────────────────────────────────────────────┘

   横向：EnemyGroup  群体协调（攻击令牌 / 包夹槽位 / 呼救）
```

**关键取舍：决策与执行分离。** 加一个新怪 = 写一个 `Decide()`（几十行）+ 配一张招式表，
受击、霸体、破防、令牌、悬崖保护全部继承，不用再抄一遍。

---

## 三、为什么这样写就"更聪明"了

不是加更多 if-else，而是把**战场信息折算成分数**，再用人格权重决定每项的分量。

### 3.1 意图与评分

| 意图 | 什么时候会赢 | 关键因子 |
|---|---|---|
| `Attack` | 距离对 + 冷却好 + 拿到令牌 | 破绽越大分越高；谨慎高会被"玩家正在起手"扣分；残血时反扑加成 |
| `Dodge` | 玩家出招且朝向我 | 谨慎 ×（前摇比判定段更急迫）；血量越低越惜命 |
| `Approach` | 离得远、拿不到出手机会 | 攻击性 × 距离差；被威胁时降分 |
| `Flank` | 同伴多、抢不到令牌 | 协同 × 机动；**按距离衰减**（远的时候老实推进，不然会在 4 米外绕圈） |
| `Hold` | 耐心高、或者冷却没好 | 耐心 × 谨慎 |
| `Retreat` | 残血或被打压 | 谨慎 ×（1−血量） |
| `Buff` | 满足条件（如残血狂暴） | 由具体怪直接插一条满分局 |

### 3.2 人格：同一套评分器，不同性格

`EnemyPersonality` 七个权重 + 两个行为量：

| 字段 | 含义 | 掠夺者（老练） | 哥布林（群狼） | 莽夫 | 施法者 |
|---|---|---|---|---|---|
| aggression | 压迫意愿 | 0.62 | 0.55 | 0.85 | 0.35 |
| patience | 愿意等破绽 | 0.62 | 0.45 | 0.25 | 0.80 |
| caution | 怕受伤（爱闪） | 0.55 | 0.58 | 0.22 | 0.75 |
| teamwork | 让位/包夹 | 0.70 | **0.92** | 0.40 | 0.65 |
| mobility | 爱走位 | 0.60 | 0.80 | 0.30 | 0.55 |
| dodgeChance | 闪避倾向 | 0.40 | 0.45 | 0.18 | 0.50 |
| reactionTime | 反应延迟（秒） | **0.12** | 0.14 | 0.22 | 0.20 |
| preferredGap | 理想贴身距离 | 2.1 | 1.5 | 2.0 | 6.5 |

> `reactionTime` 不能再大：玩家轻攻击前摇只有 0.2s，延迟 0.18 就等于"永远来不及闪"
> （实测 13 秒 0 次闪避）。这个坑写在代码注释里了。

### 3.3 招式是数据（`AttackSpec`）

```csharp
name / actionId / minRange~maxRange / windup / active / recover / cooldown
damage / poiseDamage / knockback / launch / hitRange / hitHeight
lungeSpeed / gapCloseFrom / needsToken / interruptibleByHeavy / weight
```

- `windup` 就是命中时刻；`TotalTime` 自动取 `max(前摇+判定+后摇, 动画长度)`，动画不会被逻辑提前截断；
- 若美术的挥砍帧不在 windup 处，用 `hitTimeOverride` 单点校正，不用改代码；
- `interruptibleByHeavy` = 霸体（只有重击能打断）。

---

## 四、每个怪的特有逻辑

### 4.1 荒漠重甲掠夺者（精英 / 老练）

| 招式 | 选择距离 | 判定盒（真实够到） | 前摇 | 伤害 | 削韧 | 备注 |
|---|---|---|---|---|---|---|
| 横扫 Attack1 | 0 ~ 2.0 | 身前 0.85 起，宽 1.35 → **≈1.5m** | 0.5s | 18 | 10 | 短兵器，贴脸主力 |
| 冲撞 Attack2 | 3.0 ~ 8.5 | 身前 0.8 起，宽 1.6 → ≈1.6m | 0.45s | 16 | 12 | **9 u/s 冲过去，途中逐帧判定**；撞墙自己懵 0.6s |
| 蓄力重砸 Attack3 | 0 ~ 4.6 | 身前 0.95 起，宽 1.8 → ≈1.85m | 1.0s | 28 | 30 | **霸体**；2.4m 外自动变**跳砸**（腾空 1.8，落点在玩家身前） |

> **距离口径（2026-10-22 重做）**：`maxRange` 是「选择这一招」的条件，
> **命中**则一律由判定盒（`hitOffsetX / hitWidth / hitHeight`）与玩家碰撞体做 x/y 相交决定。
> 不靠位移的招式，选择距离还会被 `Reach + 玩家半宽` 硬夹住 —— 站在 3 米外根本选不出横扫，
> 从源头杜绝"原地砸空气把人砸倒"。

专属逻辑：

1. **处决嗅觉**：玩家被击倒 / 在后摇时，最重的招额外 +0.35 分；
2. **残血狂暴**：HP ≤ 50% 触发一次，速度 ×1.25 / 伤害 ×1.2，**持续到死**（精英的第二阶段）；
3. **蛮力不可控**：冲撞撞墙后自己吃 0.6s 硬直（复用 Stagger 动作）；
4. **不挤人**：拿不到令牌就退到 3m 外绕圈，不会贴着同伴和玩家互相顶；
5. **远距离突进**：位移招在 `preferredGap + 1.2` 之外额外 +0.30 分，
   否则「走路推进」永远压过冲撞，怪只会一路小跑过来（实测 7.5m 处 7 秒 0 次冲撞）。

韧性：`EnemyPoise` 100，2.5s 不挨打开始回（18/s），归零 → 播 Stagger 停 2s，2.3s 后回满。

### 4.2 哥布林（普通 / 群狼）

- 只有一招突刺（0 ~ 1.9 / 0.5s 前摇 / 12 伤 / 削韧 8，判定盒身前 0.75 起、宽 1.2 → 够到 ≈1.35m）；
- **包夹**：抢不到攻击令牌就绕到玩家另一侧，不跟同伴挤一个点；
- **怯战**：5 秒内连挨 3 下 → 掉头跑 1.2s，一边跑一边**呼救**（10 米内同伴进入交战）；
- **群体激愤**：在场同伴数量减少时，aggression 临时 +0.25（一次）。

### 4.3 哥布林弓手（远程 / 施法者）

`Shooter`/`Caster` 人格与风筝逻辑已就位，但**Attack 动作还没入库**（弦上带箭被弃），
所以暂时不挂 AI —— 挂了会出现"只播待机却凭空射箭"。素材齐了再加
`ArcherBrain : EnemyAgentBase`，重写 `OnAttackHit` 为"spawn 箭实体"即可。

---

## 五、群体作战（`EnemyGroup`）

| 机制 | 规则 | 解决的问题 |
|---|---|---|
| 攻击令牌 | 同屏最多 `maxConcurrentAttackers = 2` 个同时出招 | 一堆怪同时扑上来挤成一个点 |
| 包夹槽位 | 目标左右各 ±1.9 一个槽；挑人少的一侧；**已贴身（<2.2）不再换边** | 换边会横穿玩家，把玩家一路铲走 |
| 呼救 | 呼救 / 阵亡时广播，半径内同伴进入交战 | 远处的怪对队友遇袭毫无反应 |

---

## 六、防呆（这轮踩过的坑，都写进代码注释了）

1. **地面探针的起点必须在脚底【之上】**（2026-10-22 最狠的一个坑）：刚体静止时会停在离地
   0.01~0.02 处，探针原来看「脚底下方 0.02」→ 正好落进地面碰撞体内部 →
   射线从内部出发打不中 → 所有方向都判成悬崖 → **敌人完全不动，只播走路动画**。
   现象和「AI 没接上」一模一样。现在统一用 `footProbeLift = 0.06`（脚底**上方**）。
2. **`Bounds.Intersects` 在 2D 会栽在 z 轴**：主角 z = -3.30（相机深度），判定盒按 z=0 构造，
   z 轴不重叠 → 永远返回 false → **所有攻击全部挥空**。2D 命中判定必须手写 x/y 的 AABB 重叠。
3. **改完招式表要跑菜单 5，而且 `EnemyAIBind` 必须覆盖旧值**：原来写的是"招式表为空才填"，
   于是判定盒 / 距离档位在代码里改完，prefab 里还是旧值，游戏里一点变化都没有。
   现在按**招式名合并**：同名覆盖、新招追加。招式表的真源是 `MakeDefaultAttacks()`。
4. **别顶着玩家走**：朝玩家方向且贴身时停住；冲撞在 0.7 内收脚 —— 否则会把玩家铲下地图；
5. **悬崖保护必须放在移动的唯一入口 `EnemyMotor.SetVx`**：只写在追击里的话，
   后撤/闪避会绕过检查（实测两个怪朝反方向走下地形，直接消失）；
6. **掉出地图不销毁，送回出生点**：灰盒地形有坑，`Destroy` 会让"敌人凭空消失"极难排查；
7. **`collider.bounds` 在编辑模式下改过 transform 后是旧值**，装配时手算脚底高度；
8. **评分基线要高于迂回**：否则怪会一直绕圈不出手（实测 13 秒 0 次攻击）；
9. **位移招要给「远距离」加成**：不加的话 Approach 永远赢，冲撞一次都用不出来；
10. **`preferredGap` 不能落在自己招式够不到的地方**：掠夺者原来取 2.1，而横扫只够到 1.98，
    于是它停在 2.1 一直"等机会"= 站桩；
11. **人格数值在 prefab 里是序列化副本**，改代码默认值不会自动生效 → `EnemyAIBind` 每次重跑都重写。

---

## 六·五、调试与验收口径（怎么证明"打不到了"）

- 游戏内按 **F2**：每行末尾 `d=` 就是与玩家的 pivot 间距，可以直接对照招式档位看合不合理；
- `EnemyAgentBase.StatRecentAttacks`：最近 30 来次出招，格式 `招式名@出招时距离`，
  例如 `冲撞@7.5 蓄力重砸@4.2 横扫@1.6`；
- `EnemyAgentBase.StatMaxHitDist`：**命中那一刻**与玩家的最大间距。
  验收线 = `招式 Reach + 玩家半宽(0.42) + 余量`。掠夺者重砸 Reach 1.85 → 上限 2.27；
- `StatHits / StatAttacks`：命中率。全挥空（hits=0）先查第 2 条 z 轴坑。

---

## 七、怎么用

### 菜单

| 菜单 | 作用 |
|---|---|
| `Tools/敌人/5 - 接入战斗AI（幂等）` | 给 Raider/Goblin prefab 挂 Brain + 韧性，卸掉旧 `GoblinNPCAI` |
| `Tools/敌人/6 - 检查AI接入结果` | 打印每个敌人的 Brain / 招式数 / 韧性 / 是否有双 AI |
| `Tools/敌人/1 - 放进场景（幂等）` | 重新摆放（现在会自动吸附地面） |

### 运行期调试

- 场景里有 `AI Debug` 物体 → 按 **F2** 显示每个敌人的：状态 / 意图 / 分数 / 理由 / 血 / 韧 / 令牌；
- `EnemyAgentBase.StatAttacks / StatDodges / StatStaggers / StatBuffs` 是静态计数器，
  可以写进 PlayMode 测试做断言；
- Inspector 勾 `logBrain` 会打每次决策的完整分数；
- `drawGizmos` 会在 Scene 视图画感知半径与各招式的最大距离。

### 加一个新敌人

1. 写 `XxxBrain : EnemyAgentBase`，实现 5 个抽象成员（`ActionIdle/Walk/Hurt/Death`、
   `ApplyPoseRaw`、`Decide`），可选覆盖 `ActionStagger` / `ActionBuff` / `OnAttackHit` / `ActionNameGuess`；
2. 在 `EnemyAIBind` 里加一段（挂组件 + 写人格 + 写招式表）；
3. 菜单 5 跑一次，菜单 6 自检。

---

## 八、验收记录（2026-10-22 · SampleScene 实测）

| 项 | 结果 |
|---|---|
| 掠夺者进入交战 | ✅ Play 后主动推进，位置从 `x=-11.5` 追到玩家身边 |
| 三招式按距离选 | ✅ 近身选横扫 / 5m 选冲撞 / 破绽窗口选蓄力重砸 |
| 韧性破防 | ✅ 4 次 30 削韧 → Stagger，2.3s 后韧性回满 |
| 翻滚闪避（后撤步 + 无敌帧） | ✅ 玩家连打 8 秒触发 5 次 |
| 残血狂暴 | ✅ HP 45% 触发 Buff 一次，速度/伤害乘子生效 |
| 群体包夹 | ✅ 无令牌的一方绕侧，不叠点 |
| 悬崖/掉图 | ✅ 不再凭空消失（有保护 + 送回出生点） |
| 双 AI 冲突 | ✅ `GoblinNPCAI` 已从 prefab 与场景实例移除 |

> 已知遗留：`GoblinArcher` 仍无 AI（缺 Attack 动作）；闪避目前复用 Walk 循环演出，
> **建议补一个 6 帧的后撤步动作**（素材 backlog），换上去只需改 `TryDodge` 里的 `ActionWalk`。

---

## 九、第二轮返工（2026-10-22 下午 · 用户报「原地攻击能打到远处玩家」）

### 9.1 用户反馈的三件事与对应根因

| 反馈 | 根因 |
|---|---|
| 掠夺者好像没接行走动画 / 没有行为 | **地面探针起点落在地面碰撞体内部** → 前后都判成悬崖 → 敌人纹丝不动，只在原地播 Walk。AI 是活的，人被卡死了 |
| 原地做攻击动作就能打到远处玩家 | 命中判定是 `Mathf.Abs(d.x) > Mathf.Max(hitRange, maxRange)` —— **拿"选择距离上限"当命中容差**，冲撞（6.0）能在 6 米外原地命中、重砸（3.4）能在 3.4 米外砸空气 |
| 想要远距离突进 / 冲撞 | 冲撞原来只是"前摇期间往前挪一下"，既没途中判定，评分又压不过走路，实际几乎不出现 |

### 9.2 改了什么

1. **命中改成真实判定盒**：`hitOffsetX / hitWidth / hitHeight / hitOffsetY` + x/y AABB 相交；
2. **选择距离被判定盒夹住**：不靠位移的招式最多选到 `Reach + 玩家半宽`；
3. **冲撞变真位移攻击**：3~8.5m 起手 → 0.45s 前摇 → 9 u/s 冲刺 → **途中逐帧判定，撞到即停**
   → 被墙顶住 0.25s 或超时 1.1s 收脚 → 撞墙自己 0.6s 硬直；
4. **重砸在 2.4m 外变跳砸**：腾空 1.8（滞空时间由高度反推 `T=√(8H/g)`），落点瞄玩家身前 0.5；
5. **位移招 +0.30 分**（距离 > preferredGap+1.2 时），保证冲撞真的会被选；
6. **卡住脱困**：推进被挡 0.8s 且在地面 → 小跳一次（冷却 2.5s），灰盒里能翻过矮台阶；
7. **`EnemyAIBind` 招式表改成按名合并覆盖**；**`preferredGap` 2.1 → 1.9**（落在横扫够得到的范围内）。

### 9.3 实测（SampleScene）

| 项 | 结果 |
|---|---|
| 会不会走 | ✅ 掠夺者从 `x=-11.5` 追到 `-22.11`；哥布林同样贴身 |
| 行走动画 | ✅ Chase 状态下 Animator 当前 clip = `Goblin_Walk_Right` / `Raider_Walk_*` |
| 朝向 | ✅ `Dir=1 → *_Right`、`Dir=-1 → *_Left`（`RaiderSetup` 第 367 行绑定正确） |
| 远距离突进 | ✅ 玩家退到 7.5m → `冲撞@7.5` 触发并真的冲过去 |
| 跳砸 | ✅ 4.2m 处 `蓄力重砸@4.2`，腾空中 `pos.y=-6.84`（地面 -8.98），落地后接横扫 |
| 命中距离 | ✅ `StatMaxHitDist = 2.17`（重砸上限 2.27）—— 再远就打不到 |
| 招式序列 | ✅ `冲撞@7.5 → 蓄力重砸@4.2 → 横扫@1.6/1.3/2.0 → 突刺@1.4~1.9` |
| 伤害生效 | ✅ 玩家 HP 100 → 44（约 10 秒，两只怪） |

> 遗留：跳砸复用的是 Attack3 的原地重砸动画（腾空靠代码，美术上略像"滑步跳"）。
> **素材 backlog**：掠夺者跳跃突进动作（起跳 4 帧 + 滞空 4 帧 + 落地砸 6 帧），
> 有了之后把 `Attack3.leapHeight` 拆成独立招式即可，逻辑不用改。

## 十、臭企鹅：buff 魔法型的实装（2026-10-22 夜）

用户明确「buff 魔法型设定的就是臭企鹅」。它**不走 `EnemyAgentBase`**（1433 行的
`PenguinNPCAI` 自建状态机），所以不在上面四层框架里；但这不冲突——它是场景里唯一的
「控制 / 增益 / 减益」型敌人，价值在技能而不在近身微操。

### 10.1 三个技能的真实状态（改前）

| 技能 | 触发 | 实际效果 | 结论 |
|---|---|---|---|
| 战吼 Roar | 自身 HP≤60% 后再受击，仅 1 次 | 追击速度 ×1.25（`CurrentRunSpeed`）、飞踢伤害 ×1.35 | ✅ 生效，**只加自己** |
| 催眠 Hypno | 玩家被击倒必触发；玩家 HP<50% 每 1s 掷 35% | **没有任何效果**：只 `SetAction(Hypno)` + 计时 5s，玩家照常移动输出 | ❌ 空技能 |
| 哭泣 Cry | 自身 HP≤30%，仅 1 次，整套无敌 | `PlayerStatusSim.ApplyAttackDown(0.6, N)` → 7m 内玩家攻击力 ×0.6 | ✅ 生效 |

「催眠是空技能」是最严重的一条：企鹅对着玩家演 5 秒，自己完全不设防，
等于**主动白给 5 秒**；更糟的是「玩家被击倒必定触发」——玩家在地上时它开始唱，
玩家起身正好反打。

### 10.2 催眠实装（本轮做的）

控制状态不新造一套输入锁，而是复用 `PlayerController.hurtLockTimer` ——
那个变量本来就是「吞掉移动 / 跳跃 / Strike 输入」的统一入口（`Update` 第 308 行
`if (strikeLock||dodgeLock||externalActionLock||deadLock||hurtLock) _moveInput = 0`）。

**`PlayerStatusSim`**
- `ApplyDaze(float duration)` / `ClearDaze()` / `IsDazed` / `DazeLeft` / `IsActionLocked`
- `Update()` 里每帧把 `hurtLockTimer` **续到剩余催眠时长**（它自己会递减，
  所以玩家没法靠松手提前恢复）；到点自动清 + 给 `dazeRecoverInvincible`（0.5s）保护
- 表现：淡蓝色缓慢脉动（`UpdateVisual`），和悲伤 debuff 的紫色区分
- 语义是「控制」不是「硬直」：不无敌、不扣血，被打飞照样掉血

**`PlayerController`**
- `TryStartDodge` 起手成功那一刻调 `_status.ClearDaze()`（受 `dazeCanDodgeBreak` 开关控制）

**`LightAttackCombo`**
- `Update` 开头 `if (_status.IsActionLocked) { pressed=false; _buffered=false; if(_running) EndCombo(); return; }`
  —— 否则会出现「被控住还在挥刀」（`IsActionLocked` = 死亡 ∨ 催眠，以后加眩晕等控制直接复用）

**`PenguinNPCAI`**
- 新增 `hypnoEffectDuration`（默认 **2.5s**）：玩家实际失控时长
- `EnterHypno` → `ApplyDaze(hypnoEffectDuration)`
- `UpdateHypno` 的结束条件从 `hypnoDuration`（动画长度 5s）改成 `hypnoEffectDuration`
- 动画按 `hypnoDuration / hypnoEffectDuration`（=2x）加速播放，两者同时结束，
  不留「控完了还在演 2.5 秒」的空窗
- `HypnoAnimSpeedRoutine` 协程盯着 `_state`，**一离开 Hypno 立刻恢复 1x** ——
  不能改完就撒手，否则被受击/死亡打断后企鹅所有动作都会加速

### 10.3 为什么不做 IsDodging 轮询（踩过的弯路）

第一版是 `PlayerStatusSim.Update` 里每帧看 `_pc.IsDodging` 就清催眠。两个问题：
1. **时序不保证**：两个 `Update` 的执行顺序不定，起手那一帧可能漏掉；
2. **语义错**：轮询会让「先闪避、后被催眠」的玩家直接免疫控制。
   正确语义是「**被控住之后**才能闪出来」。所以改成闪避起手时事件通知。

### 10.4 验收（SampleScene · Play 模式实测）

```
[施放 2.0s]  dazed=True  left=2.0   hurtLock=2.0   locked=True
[2s 后]      dazed=False left=0     hurtLock=0     vx=0.00
[企鹅 EnterHypno] playerDazed=True  left=2.5  animSpeed=2
[2.5s 后]    dazed=False hurtLock=0  animSpeed=1        ← 动画速度已恢复
[催眠 30s + 闪避起手] dazed=False left=0 IsDodging=True invincible=True  ← 挣脱成功
```

### 10.5 还没做的（企鹅这块）

1. **战吼只惠及自己**，不是团队支援。要变成真正的「buff 魔法型」需要两条通路：
   `EnemyAgentBase.EnterBuff` 目前是 `protected`（外部调不到）→ 加 `public ApplyExternalBuff`；
   `EnemyGroup` 加「向 radius 内所有 agent 广播 buff」。
2. 企鹅仍跑在老状态机，没有 battle wisdom / 读招闪避 / 群体令牌 / 韧性破防 / F2 面板。
3. 催眠的「挣脱」只有闪避一条路，没有连打方向键之类的手动挣扎。

## 十一、催眠同化：叠层 → 变身成臭企鹅（2026-10-22 深夜）

### 11.1 规则（用户定）

| 项 | 规则 |
|---|---|
| 叠层口径 | **只有「催眠成功」才加层**：催眠自然走完 = 成功；中途用闪避挣脱 = 不算 |
| 变身条件 | 累计 **3 层** |
| 变身表现 | **保留主人公的头、换成企鹅的身子**；随机左右走 |
| 变身期间 | 玩家不能走/跳/打（角色自己乱走）；**臭企鹅停手不攻击**，其它怪照常打 |
| 解除方式 | **狂按 Ctrl**（15 次，且不按时进度会衰减） |

### 11.2 叠层落在哪一层代码

加层只写在 `PlayerStatusSim.Update()` 里**催眠自然到期**那条分支：

```csharp
if (_dazeLeft <= 0f) {
    _dazeLeft = 0f;
    ...
    AddHypnoStack(1);        // 只有这里加层
}
```

`ClearDaze()`（闪避挣脱 / 变身时收尾 / 重生）**完全不碰层数** —— 这就是
「挣脱不算」的实现方式，不需要额外的标志位。

配套：
- `hypnoStackDecay`（默认 **0 = 永不衰减**）：设成 >0 就变成「一段时间没被催眠掉一层」
- `hypnoImmuneAfterRecover`（默认 3s）：变身恢复后的催眠免疫，避免刚变回来又被三连控
- `possessLock`：变身期间置 true，`IsActionLocked` 因此为 true → `LightAttackCombo` 自动拦攻击

### 11.3 头顶 UI：3 个紫色眩晕圈

`Assets/Scripts/HypnoStackUI.cs`，挂在 Hero 上。

- **用世界空间 SpriteRenderer，不是 Canvas**：场景里目前 0 个 Canvas（HUD 走 OnGUI），
  为一个头顶指示器引进整套 uGUI 不值；而且眩晕圈要跟角色跑还要自转，Sprite 最省事。
- 圆环纹理**代码生成**（`MakeRingSprite`）：6 个齿的外径起伏 + 内圈淡光，看起来像「晕开的光环」
  而不是纯线框。零美术资源。
- 状态映射：
  - 亮起数 = `HypnoStacks`（0~3），已点亮的圈更大、转得更快（150°/s vs 40°/s）
  - 层数 0 且未变身 → **整组隐藏**（不显示 3 个灰圈当常驻噪音）
  - 满层时白色脉动提醒「马上要变身」
  - **变身期间改成挣脱进度**：洋红色，按 Ctrl 进度每 1/3 亮一个，按下瞬间闪白
- 变身时另有 `OnGUI` 文案「你被同化成了臭企鹅 / 狂按 Ctrl 挣脱」+ 底部进度条

> ⚠️ `Sprite.Create` 的 **pixelsPerUnit 必须 = 纹理像素 / 期望世界尺寸**。
> 第一版写成固定 128，结果 ringSize 参数完全不起作用、圈圈大了一圈。

### 11.4 变身实现

移动接管**复用 PlayerController 现成的通道**，不新造输入锁：

```
_pc.externalActionLock = true;   // 吞掉移动/跳跃/攻击输入
_pc.movementOverride  = true;    // FixedUpdate 走 override 分支
_pc.overrideVelocityX = _dir * walkSpeed;
```

外观：`Hero` 本体的 SpriteRenderer **禁用** + Animator **禁用**，
另建子物体 `PossessedVisual`（order 10 / Gameplay）显示合成图。
用子物体而不是直接换 `sr.sprite` 是为了能自由做「走路上下晃」（`bobAmplitude`）——
直接改本体 transform 会带动物理碰撞体和 GroundCheck。

恢复时 `anim.enabled = true` 之后**必须 `Rebind()` + `Update(0f)`**，
否则 Animator 不会自动回到当前状态（角色会停在旧 sprite / T-pose）。

### 11.5 外观合成：主人公的头 + 企鹅的身子

`Tools/pipeline/_make_possessed.py`（纯像素搬运，**零额度**、可反复迭代）。

结论：**能做，而且效果很好**。企鹅本身就是「人形角色套着企鹅服」，和主角同一套画风、
同 PPU(128)、同格尺寸(512)，所以不用 AI 重出图。

图层顺序（这是干净的关键）：

```
1. 企鹅原图，矩形挖掉它的头 (168,124)-(336,236)，下沿正好接在围巾顶(235)
2. 主角的头（裁片含脖子）缩放 1.16 后贴在脖子位置
3. 把企鹅「围巾及以下」按 alpha 合成回来 → 盖掉主角溢出的衣领和脖子断面
4. 围巾向上复制 3 条纹理，把围巾「加高」到 225（主角是立领，领子在下巴正下方，
   企鹅围巾顶盖不到，会露一截黄领）
```

踩过的坑（都试过、都失败）：

| 做法 | 结果 |
|---|---|
| 椭圆遮罩挖企鹅头 | 头发两侧留半透明残影 |
| 挖头挖到 216（没到下巴） | 企鹅下半脸还在 → 画面里「两个头」 |
| 颜色剔除主角黄衣 | 主角是**高领**，领子中间本身黑色镂空，剔掉亮黄后留一个黑洞 |
| 裁片只到下巴 | 黄色来自**两侧肩膀**（马尾左、右肩右），光削高度削不掉 |
| 脖子处收梯形遮罩 | 领子就在正中，和脖子重叠，削不干净 |
| 围巾加高 | ✅ 唯一有效的做法 |

主角头比企鹅原头窄约 25%，**不要撑到同宽**（会变形）：1.16 倍保留「小头大身」的喜感。

### 11.6 臭企鹅停手

`PenguinNPCAI.Update()`：

```csharp
bool playerPossessed = HypnoPossession.PlayerIsPossessed;
if (!playerPossessed) {
    if (TryEnterHypno()) return;
    UpdatePlayerInteraction();
}
```

**不能直接 `return`** —— 那样企鹅会卡在当前状态不动。只跳过两个「发起攻击」的入口，
巡逻/待机（Idle↔Walk↔Look）继续跑，看起来像「它放下手在附近晃」。

### 11.7 验收（SampleScene · Play 实测）

```
[催眠 3 次]  1/3 → 2/3 → 3/3 → [Hypno] 玩家被同化成臭企鹅（狂按 Ctrl 15 次可恢复）
[变身态]    变身=True 全局=True | 本体sr=False animator=False | possessLock=True
            IsActionLocked=True | movementOverride=True | 视觉=PossessedLeft order=10
            圈圈 active=True 子数=3
[随机走]    pos.x -14.02 → -16.47（走了 2.45 单位）
[按 7 下]   进度 7/15 = 0.47，放几秒 → 衰减回 0（确实"必须狂按"）
[按 15 下]  变身=False 层=0 | 本体sr=True sprite 恢复 animator=True |
            possessLock/movementOverride/externalLock 全 false |
            免疫=True 剩余 3.00s 无敌=True | 视觉隐藏
[免疫期催眠] 失控=False（被拦下）
```

### 11.8 两个致命坑（务必记住）

1. **`ApplyHurtKnockback()` / `EndCombo()` / `EndLunge()` 都会顺手把 `movementOverride = false`**
   → 变身后**被怪打一下玩家就永久定住**（FixedUpdate 再也回不到 override 分支）。
   三处都加了 `possessLock` 判断，另外 `HypnoPossession.Update` 每帧兜底复核一次。
2. **随机走会把玩家推出地形**（地形只到 x≈-23）→ 掉图判死。
   `PlayerController` 自带的悬崖保护在**它自己的移动分支**里，变身期间被 bypass，完全不起作用。
   `HasGroundAhead()` 自己打 Ground 层射线（起点在脚底**上方** `cliffProbeLift`，同 EnemyMotor 的教训），
   再加 `roamRadius` 第二道保险。

### 11.9 遗留

- 变身期间**没有独立的企鹅动作**（只有一张站立图 + 上下晃），转向只有左右翻图。
  要更生动需要企鹅 Walk 的 2~3 帧。
- 第 3 层满时给玩家的提示只有头顶圈圈变白脉动，没有明显的「即将变身」音效/闪屏。
- `autoRecoverAfter` 默认 0（永不自动恢复，严格按「必须狂按 Ctrl」）。实机若觉得卡手，
  调到 25~30 秒做兜底。

## 十二、哥布林弓手：远程 AI（2026-10-23）

### 12.1 之前为什么完全没有 AI

`ArcherNPC.cs` 只是**外观控制器**（把 Action / Dir 两个 Int 写进 Animator），
`GoblinArcher.prefab` 上只挂了 `EnemyHealth` + `ArcherNPC` —— 没有任何 Brain。
所以它站在地图上是个活靶子：不会走、不会看、不会射。

素材（Idle / Walk / Attack / Hurt / Death 各左右一套）其实早就齐了，
缺的只是 `ArcherBrain` 和「箭」这个实体。

### 12.2 远程和近战的本质区别

近战的核心是「走到能打到的距离」，远程的核心是**「保持能打中、又打不到自己的距离」**。
所以 `ArcherBrain.Decide()` 没有照搬 GoblinBrain 的推进评分，改成三档站位：

```
距离 < keepMin(4.2m)    → 后撤拉距（Retreat 1.15 分，压过射箭的 ~0.9）
keepMin ~ keepMax(8.0)  → 站桩射箭
距离 > keepMax          → 往前走（Approach 0.95）
```

两个细节：

- **退无可退时改成原地对射**：背后是墙/悬崖时 `_motor.BlockedOrCliff(away)` 为真，
  改发 `Hold(0.5)` —— 否则它会贴着墙一直"撤退"，看起来像卡住。
- **射箭不走攻击令牌**：`ScoreAttack` 的 tokenOk 固定传 true。
  弓手不需要贴身名额，如果让它抢令牌，场上有两只近战它就一直出不了手；
  密集度靠招式自己的 `cooldown(2.4s)` 控制。

### 12.3 两处必要的基类改动

1. **`AttackSpec.ranged` 字段** + `EnemySense.InRange()` 放行：
   原来所有非位移招式的 `maxRange` 都被 `Reach + 玩家半宽 + 0.15` 硬夹
   （这是修「6 米外原地挥刀命中」时加的）。弓手的 8.5m 射程会被夹到 1.5m
   → 永远进不了射程判定。现在 `ranged = true` 的招式跳过这条夹取。

2. **`OnAttackHit` 本来就有扩展点**（`protected virtual`，注释写着"远程怪重写成 spawn 投射物"），
   `ArcherBrain` 直接 override，不判定盒、只生成箭。

### 12.4 箭：`Assets/Scripts/Combat/EnemyArrow.cs`

**为什么箭必须是独立实体**：素材约定「弦上无箭」（动画只做空弦拉放）。
2026-10-22 实测过——参考图干净、prompt 写了硬禁令，模型仍会在帧里画箭，
接进游戏就是「双箭穿帮」。所以弓留在精灵里、箭由代码 spawn。

实现要点：

- **不用 prefab**：箭的贴图是代码生成的 32×8 像素（杆 / 箭头 / 箭羽），
  静态缓存一张纹理，字段一设就能飞。不占美术资源、不依赖 prefab 引用。
- **命中不用 OnTriggerEnter2D**：主角 z=-3.30、箭 z=0，2D 物理回调同样有 z 轴风险
  （这一条在 `InHitBox` 那边已经踩过一次）。直接比 x/y AABB。
- 用 `Time.deltaTime` 推进：卡肉时箭也一起停住，和全场冻结一致。
- `ppu = 像素宽 / 期望世界长度`（32 / 0.45），写死会让箭长错。

### 12.5 实测

```
[弓手] Hold(0.35) 射程内等冷却 d=6.50 hp=1.00      ← 站在 6.5m 不动
[弓手] 射箭 dx=-5.77 伤害=10.0                     ← 冷却好了就射
场上箭数=2 · Hero hp 100 → 80                      ← 两支箭各 10 伤，命中生效
```

---

## 十三、史莱姆：只有 6 帧 Idle 也能立住性格（2026-10-23）

### 13.1 素材现状

`Assets/Art/Enemy/史莱姆/Idle/spritesheet_1.png` = 1536×1024，**6 帧 512×512**，
带 `spritesheet_1.json`。**没有** Walk / Attack / Hurt / Death。

### 13.2 取舍：不上 Animator，用代码播帧 + 弹跳

为一个只有 6 帧循环的角色去生成 `.controller`、跑状态机，成本远大于收益。
所以：

- `SlimeNPC`：代码循环 6 帧 + 落地挤压（`squashX 1.22 / squashY 0.78`，正弦回弹一次）
- `SlimeBrain`：移动靠**弹跳**（`LaunchVelocity` 给垂直初速度，水平仍由基类 `SetVx` 给）

**为什么是弹跳而不是滑行**：素材没有 Walk，滑行会像一块贴图在地上平移（很假）；
弹跳是纯物理动作，不需要任何新动画帧就能让人相信"这是个活物"。
这也是"没有动画也能有性格"的通用手法。

### 13.3 踩的坑

- `EnemyMotor.IsGrounded` 是**方法不是属性**（`IsGrounded()`），少写括号编译直接报
  `Operator '&&' cannot be applied to operands of type 'bool' and 'method group'`。
- 弹跳**只给垂直速度**，水平必须继续走 `SetVx` —— 悬崖保护在那里，绕过就会跳出地图。
- 沙漠 x≈30~55 有一段高台（地面 y=3~7），史莱姆放那儿会站在台子上打不到玩家，配置里要避开。

### 13.4 体型

体型表 `Tools/pipeline/actor_scale.json` 加了「史莱姆」条目（`bodyType: small`），
`body_scale.py --sync` 测出 134px 高 → scale **1.220**（体高 1.28u，和哥布林 1.26u 同档）。
它的"头"是整颗球，测量值意义不大，最终以体高落在区间内为准。

### 13.5 遗留（**已于 2026-11-14 全部补齐，见 13.6**）

- 没有受击/死亡动画：被打只靠 `EnemyHealth` 的血条与闪白，死亡没有倒地过程。
  要补只能重拍素材（Walk 4 帧 + Hurt 4 帧 + Death 6 帧）。
- 没有攻击动画：撞击是"整个身体撞"，判定盒贴着身体，视觉上只能靠挤压。

### 13.6 2026-11-14 更新：跳扑攻击（出片看板 9.27）

> 13.1~13.5 保留作历史记录，**不要再按「只有 6 帧 Idle」排产或改判定**。

- 现状 `clips=6`：`Idle / Walk / Attack / Hurt / Death / AttackHop`。
  `SlimeNPC.ActionId` **只追加** `AttackHop=5`（prefab 里 clips 按整数序列化，重编号会整体错位）。
- **攻击不再是「靠近 → 闪光 → 掉血」**：用户明确否掉该表现，新增 12 帧 @12fps 的
  `AttackHop` 跳扑表（4s 绿幕片）。`extract.py --preserve-airborne` 保留画面内逐格腾空：
  贴地脚底 326、腾空 f03-05 = 244/198/257、水平中心 221→312 向右扑，首尾同姿。
  f06 撞击帧被视频右边界裁掉，用同片 f01 纯像素平移 `Δx=103` 零额度重建，不重拍。
- **物理侧不叠双跳**：`suppressHopInAttack=true` 清攻击期残留 `velocity.y` + 推迟
  `_hopT`；腾空完全由精灵帧负责，物理只给一段受控水平冲刺。
  `gapCloseFrom=0`（基类那条分支会被 `StopX` / 距离门槛打断，实测只到 `walkSpeed=1.6`），
  改由 `SlimeBrain.Update()` 按 `AttackSpec` 时间轴自驱 `SetVx(lungeSpeed=2.2)`。
- 命中对齐 **f06 撞击帧**：`windupHold 0.10 + hitTimeOverride 0.50 = HitTime 0.60s`，
  `TotalTime=1.15s` 覆盖 12 帧播完；`damage=8`、`hitstop=0.08`。
- 装配是**增量菜单 10**（`Assets/Editor/SlimeHopSetup.cs`）：不重跑菜单 9、旧表不重切、
  `.meta` GUID 不动。`attacks` 是序列化字段，必须从 `MakeDefaultAttacks()[0]` 生成
  fresh spec 写回 `Slime.prefab`。
- 验收 `Assets/Editor/SlimeHopSmokeTest.cs` **PASS**（`Library/slime_hop_smoke.txt`）：
  12/12 帧含 f06、`attackMaxDy=0.000u` 无双跳、`maxVx=2.200`/`dashFrames=94`、
  hit 0.626s、dmg 8、0 异常。**验收口径坑**：观察窗 1.80s > 招式 1.15s，收招后的
  正常巡逻跳（`3.2@1.62s/Chase`）会被全窗 `max(|vy|)` 误判成双跳 →
  只统计 `StateName=="Attack"` 且用物理 y 位移判据。

---

## 十四、世界地图的怪物分布（2026-10-23）

### 14.1 地形实测

用 Ground 图层射线从 y=20 往下扫，`World_Demo` 的三段式地形：

| 区段 | x 范围 | 地面 y | 备注 |
|---|---|---|---|
| 沙漠 | 0 ~ 85 | ≈1.0 | x≈30~55 有一段高台（y=3~7） |
| 高地 | 85 ~ 135 | ≈1.0 | x≈120 有坑（y=-1），x≈130 抬到 2 |
| 城镇 | 135 ~ 285 | ≈1.0 | 6 个功能区（商人区/广场/铁匠铺/修车棚/基地设施区/城镇出口） |

### 14.2 配置（用户 2026-10-23 拍板「安全城镇 + 野外刷怪」）

| 区域 | 怪物 | 设计意图 |
|---|---|---|
| 沙漠 | 哥布林 ×2（x=16/70）+ 史莱姆 ×3（x=20/62/78） | 杂兵教学区：数量多、单个弱 |
| 高地 | 哥布林 ×1（x=96）+ 弓手 ×2（x=110/128） | 压力区：远程逼走位，近战逼应战 |
| 城门外 | 掠夺者 ×1（x=134） | 精英门槛，打赢才算"出师" |
| 城镇 | **臭企鹅 Boss ×1（x=175）** | ⚠️ 用户 2026-10-23 点名的唯一例外；城内杂兵仍为 0 |
| **城镇内（杂兵）** | **0 只** | 6 个功能区是基地建设内容，保持安全 hub |

> **关于 Boss 破「安全城镇」**：用户明确要求「把臭企鹅接进城镇当 Boss」，所以规则没有放宽 ——
> 城内**巡逻杂兵仍然是 0**，只有这唯一一只 Boss 落地在入城主街 x≈175（过了门神掠夺者、
> 没到 6 个功能区深处，能看见但不堵门）。`WorldEnemyPlacer` 里它的 `insideTown=true`，
> 放置时会打一条带 ⚠️ 的台账日志，`Tools/敌人/10` 的报告会把它标成
> 「城镇·Boss（用户指定的唯一例外）」，避免以后有人顺着旧约定当 bug 删掉。

工具：`Tools/敌人/9 - 放置世界怪物（幂等）` / `Tools/敌人/10 - 检查世界怪物分布`。
Boss 的 prefab 由 `Tools/敌人/11 - 生成臭企鹅 Boss prefab（幂等）` 产出（**先跑 11，再跑 9**）。

### 14.3 幂等的两个关键

1. 所有实例命名 `WE_<Kind>_<n>`，重跑时**只删这个前缀**的，
   玩家手动摆的怪（没有前缀）不会被清掉。
2. **先按 prefab 原名应用体型，最后才改名** ——
   `ActorScale.ApplyForMount` 是按**物体名**去体型表查的。
   第一版先改名成 `WE_Goblin_01`，表里查不到 → scale 退回 1
   （哥布林变成 1.43 倍大）。这个坑很隐蔽：日志里只显示 `scale=1.000`，不报错。

### 14.4 与另一个 agent 的域划分（用户要求「资源域隔离」）

- **本 agent 负责**：`Assets/Scripts/**`、`Assets/Editor/**`、预制体、数据配置
- **另一个 agent 负责**：`World_Demo.unity` 的场景布局
- 放置工具只在 `Enemies` 根节点下工作，不碰 `Zones` / `Grid`，
  并且执行前会 `EditorSceneManager.SaveScene`。
  **对方正在调布局时先别跑**；跑完对方再改布局也没关系 —— 重跑一次即可幂等补齐。

---

## 十五、追击脱困：哥布林卡在 Tilemap 接缝（2026-11-14）

用户报「这个哥布林卡住了」：截图里持矛哥布林姿势定格、播着 Walk 却不移动。
这是 `EnemyAgentBase` **共用追击逻辑**的问题，与素材 / 动画 / 出片无关，零新增出片。
详见出片看板 9.28。

### 15.1 排除链

| 假设 | 判据 | 结论 |
|---|---|---|
| 攻击状态不退出 | `GoblinStuckProbe` 单目标 8s / 2094 帧：Chase 1.95s、每轮 Attack 1.55s 完整播 `AttackLeft 01→20` 后退出 | 排除；此前「长期 Attack」是约 7.8s 离散采样的假象 |
| 同伴 / 玩家物理互顶 | `PhysicsLayers.cs` 的 `IgnoreLayerCollision(10,10/9,10,true)`，Play 实机均为 True，开关对照不改变卡住 | 排除（关的是物理碰撞，攻击判定仍走显式 AABB / Overlap） |
| 常规墙 / 悬崖误判 | x=71~75 地形剖面全平 `y=1.000`、水平射线 `hits=0`、`WallAhead` / `BlockedOrCliff` / `ledge` 全 False | 排除 |

### 15.2 真因

多目标复现（玩家放在 `WE_Goblin_01/02` 中点）后 `WE_Goblin_02` 卡在 `x=72.672`：
`vx=1.600` + `WalkRight` + 位置恒定。`Rigidbody2D.GetContacts()` 读到
`Ground_Desert (L8)` 两条 `n=(1.000,0.000)` 水平法线接触（`sep=-0.003`），
即 `EnemyMotor.cs` 注释里的 **Tilemap 接缝幽灵顶点** —— 射线探不到，
但接触分离把水平速度吃掉。

但把「卡住」变成「永久卡住」的是脱困计时器：`ChaseMove()` 的 stall 分支每 0.30s
才进 1~2 帧，原来 `_stuckTimer += Time.deltaTime` 只累单帧 dt，攒到
`stuckHopAfter=0.8f` 要约 60 秒；正常路径里无条件 `_stuckTimer = 0f` 又在下一帧
抹掉累计 → 小跳脱困从未触发。**只修累加、不挪清零点，复跑仍卡死**。

### 15.3 修复与验收

- stall 分支先存 `stuckWindow = _chaseStall`，累加
  `_stuckTimer += Mathf.Max(stuckWindow, 0.10f)`（真墙命中时 `_chaseStall` 很小，给保底）。
- 正常路径不再无条件清零；归零改到 `TrackChaseStall()`「真的动了」那一帧：
  `else { _chaseStall = 0f; _stuckTimer = 0f; }`。`_chasePrevWrote=false` 那帧不清零。
  触发条件 / 2.5s 冷却 / `stuckHopSpeed=2.4` 起跳速度均未改。
- `WE_Goblin_02`：修复前 `70.000→72.672` 卡死、`maxVx=1.600`；
  修复后 `70.000→73.657`（最远 73.814、`span=3.814`）、`maxVx=2.400`、
  `y=1.620~2.410` 跳起 0.79u，越过卡点并拿到令牌打 Attack。
- 回归 `SlimeHopSmokeTest` **PASS**（`Library/slime_hop_smoke.txt`）：
  12/12 帧、`attackMaxDy=0.000u`、`maxVx=2.200`、`hit=0.990s`、`errors=0`，
  共用基类改动未影响史莱姆跳扑；`read_console(error)` 0 条、0 编译 / Play 异常。
- 日志 `Library/goblin_stuck_probe{,_before_fix,_single}.txt`，诊断菜单
  `Tools/哥布林/卡住逐帧诊断`（`Assets/Editor/GoblinStuckProbe.cs`）保留。
