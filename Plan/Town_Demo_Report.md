# M08 城镇 Demo 交付报告

**场景**：`Assets/Scenes/Town_Demo.unity`
**生成脚本**：`Assets/Editor/TownDemo.cs`（可重复生成，不覆盖任何既有场景 / Prefab / 瓦片）
**日期**：2026-10-21

---

## 1. 交付物

| 类型 | 路径 |
| --- | --- |
| 场景 | `Assets/Scenes/Town_Demo.unity` |
| 生成 / 校验脚本 | `Assets/Editor/TownDemo.cs` |
| 截图（概览） | `Assets/Screenshots/M08_town_overview.png` |
| 截图（6 功能区） | `Assets/Screenshots/M08_zone_exit.png` / `_market` / `_plaza` / `_blacksmith` / `_repair` / `_base` |
| 本报告 | `Plan/Town_Demo_Report.md` |

菜单入口（`Tools/`）：

- `生成城镇Demo场景` —— 重建 Town_Demo（已有场景会被覆盖，前置场景需先保存）
- `校验城镇Demo布局` —— Edit 模式 8 组布局断言（Z1–Z8）
- `校验城镇Demo可通行（Play）` —— **必须先进入 Play**，物理实测（P1–P5）
- `城镇Demo相机 - 概览 / 出口 / 市场 / 广场 / 铁匠 / 修车 / 基地` —— 关闭 `CameraFollowPlayer` 后按锚点取景

---

## 2. 场景结构

```
Town_Demo
├─ Grid
│  ├─ Ground   Tilemap(RT_TownGround)  sortingLayer=Ground order=0  TilemapCollider2D
│  └─ Road     Tilemap(RT_TownRoad)    sortingLayer=Ground order=1  TilemapCollider2D
├─ Zones
│  ├─ Zone_城镇出口   ├─ Zone_商人区   ├─ Zone_广场
│  ├─ Zone_铁匠铺     ├─ Zone_修车棚   └─ Zone_基地设施区
├─ Placeholders   NPC 占位 ×4 + 基地升级入口占位 ×1
├─ ParallaxBackground   Sky / Cloud / FarMountain / MidScene（Parallax2D）
├─ Hero
└─ Main Camera    orthographic 6 / 背景色 (0.20,0.23,0.28) / CameraFollowPlayer
```

- 街道地面顶面世界坐标 **y = 1.0**（地台格 y = −10…0，共 11 行，避免俯视露空）
- 地面横向 x = −14…86，主街道路 x = −4…72（两端各留余量，相机跟随到街道首尾不露背景空洞）
- Grid cell = 1×1，PPU = 128（沿用 `Plan/Tile_Grid_Convention.md`）

---

## 3. 六功能区布局

坐标均为世界坐标 x，所有件底部对齐 y = 1.0。

| 功能区 | 摆设（x 坐标） |
| --- | --- |
| **城镇出口** | 城墙 ×4（0.5 / 1.5 / 4.5 / 5.5）+ 压顶 ×4（同上，y=3）+ 城门 `BLD_Gate`（3.0，2×3）+ 大树（8.5） |
| **商人区** | 木屋 `BLD_House_Small`（11.5，3×5.38）+ 石屋 `BLD_House_Stone`（16.0，4×6.38）+ 摊位（13.5）+ 帐篷（18.5）+ 木箱（10.2）+ 木桶（19.4） |
| **广场** | 告示牌（21.0）+ 喷泉（24.5）+ 水井（28.0）+ 路灯（20.4 / 31.6）；地面 x=20…32 换 `TR_Plaza` / `TR_Plaza_2` 方砖铺装 |
| **铁匠铺** | 石屋（35.0）+ 铁匠台（38.0）+ 木桶（33.4）+ 木箱（41.6） |
| **修车棚** | 木屋（46.0）+ 修理车（49.5）+ 木箱（44.6）+ 木桶（52.4） |
| **基地设施区** | 塔楼 `BLD_TownTower`（56.5）+ 石屋（60.5）+ 帐篷（64.0）+ 木箱（54.6）+ 木桶（67.0） |

占位标记（`Placeholders`，半透明色块，便于后续替换为真实 NPC / 入口）：

- `NPC_商人占位`（13.5）、`NPC_铁匠占位`（38.0）、`NPC_车匠占位`（49.5）、`NPC_基地管理员占位`（60.0），尺寸 0.9×2.2
- `基地升级入口占位`（57.2，尺寸 1.6×3，金色）

小镇总摆放 **35 件 Prefab**。

---

## 4. 碰撞与交互策略（设计取舍）

2D 侧视小镇中，**建筑 / 城墙 / 城门 / 摊位 / 帐篷 / 喷泉 / 路灯 / 水井 / 告示牌等全部作为「背景立面」**：实例化后关闭其非 Trigger 的 `Collider2D`，避免把主街堵死（否则角色无法在街道上移动）。

- 关闭实体碰撞（**27 件**）：城门、城墙及压顶、三栋房屋、塔楼、摊位、帐篷、喷泉、水井、告示牌、路灯、铁匠台、修理车、前景大树
- **保留实体碰撞（8 件）**：木箱 `INT_Crate` ×4、木桶 `INT_Barrel` ×4 —— 作为 ≤ 2.05（StreetTop + 1.05）的小障碍，可跨越 / 可翻越
- 交互统一走 `Assets/Scripts/TownProp.cs`：交互件结构为 `TownProp`（`kind` / `promptText` / `interactRadius` / `onInteract`）+ 子物体 `Art`（外观）+ 子物体 `InteractZone`（`CircleCollider2D isTrigger=true`）。**18 个交互件全部符合该规范**

碰撞层统一 `Layer 8 Ground`，与地形一致。

---

## 5. 排序层与前景遮挡（M08-5）

实测层序：`deco = 6 < Gameplay = 8 < Foreground = 11`

- 建筑、摊位、树：`deco`
- 角色：`Gameplay`
- 前景遮挡示范：`ENV_Tree_Large_FG`（x=7.4）全部 `SpriteRenderer` 置于 `Foreground`，位于角色之前 —— 角色走到树后会被树冠遮挡，验证遮挡关系生效

---

## 6. 视差背景

复用 `Assets/Art/Environment/` 通用背景四层（`Parallax2D`，仅 X 轴位移）：

| 层 | 贴图 | 排序层 | 视差系数 |
| --- | --- | --- | --- |
| Sky | Sky.png（1920×1080） | BG_Sky | 0.99 |
| Cloud | Cloud.png（5024×880） | BG_Cloud | 0.95 |
| FarMountain | FarMountain.png（5024×880） | BG_Far | 0.90 |
| MidScene | MidScene.png（5104×768） | BG_Mid | 0.80 |

覆盖范围按最宽取景（Game 视图约 2.4:1、概览 ortho 13 → 半宽约 31）反推缩放，横向留 4% 余量，保证相机 x ∈ [−4, 72] 全程不露背景空洞。

> **注意**：`Parallax2D` 只在 Play 模式下按相机位置偏移，**Edit 模式看到的背景是生成时的原位**（对应相机最左端）。因此概览 / 功能区截图均在 Play 模式下取景拍摄。

---

## 7. 验收结果

### 7.1 Edit 布局断言 `Tools/校验城镇Demo布局` —— 20/20 通过

| 断言 | 内容 | 结果 |
| --- | --- | --- |
| Z1 | 6 功能区存在且非空 | 6/6 |
| Z2 | Ground / Road Tilemap 非空 | 通过 |
| Z3 | 摆放件贴地（最低点 ≈ y=1.0 ±0.06）与排序层合规 | 35 件：贴地 31、叠放 4（城墙压顶）、排序 31 |
| Z4 | 交互件规范（TownProp + Art + InteractZone isTrigger） | 18/18 |
| Z5 | 街道实体障碍顶面 ≤ StreetTop + 1.05 | 8 个，全部 ≤ 2.05 |
| Z6 | 排序层序 deco < Gameplay < Foreground | 6 < 8 < 11 |
| Z7 | Hero 站在地台顶面 + 相机有 `CameraFollowPlayer` | 通过 |
| Z8 | 存在 Foreground 层 SpriteRenderer（前景遮挡示范） | 通过 |

### 7.2 Play 可通行探针 `Tools/校验城镇Demo可通行（Play）` —— 8/8 通过

| 探针 | 内容 | 结果 |
| --- | --- | --- |
| P1 | 地面连续性：x = −3…71 每格向下射线（Layer 8 Ground） | 缺失 **0** 处 |
| P2 | 街道障碍高度检查 | 超高 **0** 个 |
| P3 | 每个 `TownProp.InteractZone` 可被 `OverlapCircleAll` 检出 | 18/18 |
| P4 | Hero 物理：Rigidbody2D Dynamic、gravityScale > 0、无 FreezePosition | Dynamic，重力 4.5 |
| P5 | 运行时排序层序 | 6 < 8 < 11 |

### 7.3 人工目检

- 7 张截图逐张确认：视差背景无空洞、地台无露空、城门与城墙连成连续立面、建筑门窗/屋顶层次正常、道具贴地无黑缝
- Console：生成与校验过程无新增报错（仅有预期的告警日志）

---

## 8. 已知限制 / 后续（M09 收口项）

1. **NPC 与基地升级入口为占位色块**，无美术资源（不影响通行与交互验证；后续替换真实 NPC Prefab）
2. 建筑为**背景立面**，不提供进入室内 / 碰撞阻挡；若后续需要「可进入的房屋」，需单独制作前景建筑 + 门 Trigger
3. 城镇右端（x ≥ 72）无收边结构，目前由地面延伸处理；后续可补「东侧城墙 / 关卡入口」
4. 视差背景为**单张贴图拉伸**（无循环平铺）；若后续关卡长度扩展到 > 80 单位，需要改为分块拼接

---

## 9. 训练场扩展（M09-A，2026-10-23）

**生成 / 校验脚本**：`Assets/Editor/TrainingGround.cs`
**原则**：**只新增**。未改动既有 Tile、Prefab、Zone、Hero、相机；坐标为全新扩展区，不覆盖城镇原内容。

菜单（`Tools/训练场/`）：

- `生成训练场（新增到城镇Demo）` —— 幂等：已存在 `TrainingGround` 根节点时直接中止
- `补深沟背板（只新增）` —— 单独补 `Grid/TrainingBackdrop`（已存在则中止）
- `校验训练场布局（Edit）` —— 只读断言 L1–L11
- `校验训练场可通行（Play）` —— **必须先进入 Play**，物理实测 P1–P7
- `相机 - 概览 / 跑动滑铲 / 跳跃 / 深沟 / 攻击靶场`

### 9.1 场地布局（坐标系：地面顶面 y = 1.0）

| 区域 | 世界 x | 说明 |
| --- | --- | --- |
| 跑动 / 滑铲助跑道 | 74 – 99 | 平直 26u；奔跑 11u/s，长滑铲 ≈10.2u，跑道足够满速起滑 |
| 滑铲拱门 | 82.6 / 86.4 立柱，84.5 横梁 | **纯视觉**，全部关闭实体碰撞；梁底 3.2 > 站立头顶 3.08 |
| 跳跃区 5 级岩台 | 98–99 / 101–102 / 104–105 / 108–109 / 111–112 | 顶面 2.0 / 3.0 / 4.0 / 6.0 / 7.0；单段上升 ≤ 2.0（蓄力跳 3.4 + 二段 2.29） |
| 深沟 | 114 – 118 | 只保留 y ≤ −2，沟底顶面 −1.0（深 2u），宽 5u |
| 攻击靶场 | 120 – 133 | 3 个训练木桩（x 122.5 / 126.0 / 129.5），`EnemyHealth` 9999 HP、`destroyDelay = -1`，可反复测连段 |

### 9.2 新增对象

| 对象 | 内容 |
| --- | --- |
| `Grid/TrainingPlatforms` | 岩台 Tilemap（`RT_RockTerrain`），16 格，Layer Ground，排序 Ground/2，`TilemapCollider2D` |
| `Grid/TrainingBackdrop` | 深沟背板 Tilemap（`Tile_TG_Fill / _2 / _3`），10 格（x 114–118 × y −1–0），**无碰撞**，排序 Ground/−1，`Tilemap.color` 调暗为坑内阴影 |
| `TrainingGround` 根节点 | 4 分区 `Course_跑动滑铲 / Course_跳跃 / Course_深沟 / Course_攻击靶场` |
| 指路牌 | `TRN_Sign_Run / Slide / Jump / Gap / Attack` ×5（`INT_NoticeBoard`，关闭实体碰撞） |
| 滑铲拱门 | `TRN_Arch_L1..L3 / R1..R3` 石柱 + `TRN_Arch_Beam` 木梁，共 7 件 |
| 环境与收边 | 岩台顶 `ENV_Rock_Small` ×3、树 ×3、靶场后挡墙 `BLD_StoneWall` 2 列 × 4 层 |
| 训练木桩 | `TRN_Dummy_1..3`（`ENV_Stump` + Trigger 碰撞 + `EnemyHealth`） |

### 9.3 验证结果

| 项目 | 结果 |
| --- | --- |
| Edit 布局断言 L1–L11 | **37/37 通过**（含深沟背板：存在 / 无碰撞 / 排序压在 Ground 之下 / 补满 10 格） |
| Play 可通行探针 P1–P7 | **10/10 通过**（地面连续、沟底 −1.0、5 级岩台顶面、跳跃可达性、木桩命中、Hero 刚体、跑道 ≥ 10.2u） |
| M08 城镇回归 | 布局 20/20、Play 8/8，交互件 18 → 23 仍全部通过 |
| 截图 | `M09_training_overview.png`、`M09_training_run.png`、`M09_training_jump.png`、`M09_training_gap.png`（背板前）、`M09_training_gap_final.png`（背板后）、`M09_training_attack.png` |

### 9.4 设计限制

1. **滑铲不能穿过实体低矮通道**：`DodgeKind.SlideLong` 不缩小碰撞体（`PlayerController.cs`），所以拱门仅作视觉引导，不做净空判定。
2. **深沟是 2u 深坑**，非即死深渊；沟底可站人（截图 `M09_training_gap_final.png` 为 Hero 站沟底）。若后续要做「跌落伤害 / 即死」，需另加 Trigger。
3. 岩台为灰色石块（`RT_RockTerrain`），与城镇泥土表面材质不同，属刻意区分「可跳平台」与「地面」。

