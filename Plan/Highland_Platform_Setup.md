# 高地岩石与平台搭建方案（Highland_Platform_Setup）

**模块** M04（W2）　|　**日期** 2026-10-19　|　**状态** 完成待验收
**测试场景** `Assets/Scenes/Highland_Platform_Test.unity`（新建，未改动 `SampleScene` / `TerrainTest` / `Highland_Terrain_Test` / `GrassRuleTest`）
**关联文档** [`Tile_Grid_Convention.md`](Tile_Grid_Convention.md) §10 · [`Grass_Rule_Validation.md`](Grass_Rule_Validation.md) · [`Dirt_Cliff_Validation.md`](Dirt_Cliff_Validation.md)

---

## 0. 结论摘要

| 项 | 结果 |
|---|---|
| `RT_RockTerrain` | ✅ 新建，**15 条规则** |
| 岩石瓦片 | ✅ 合成 **17 张** 128×128（`Assets/Art/Tiles/DeepBlue/DB_Rock*.png`） |
| 8 形状回归 | ✅ 场景内铺 **144 格**，逐格断言 **144 / 144 通过** |
| Play 碰撞实测 | ✅ 5 组平台射线 **0 miss**、顶面高度全部等于理论值 |
| 单向平台 | ✅ 上穿可穿透、下落可承托（手动步进物理实测） |
| M04-4 接口 | ✅ `Assets/Scripts/TerrainFeature.cs`（只留接口，零逻辑） |
| 既有资源改动 | ✅ **零**（原 21 张 DeepBlue 瓦片未动；只新增 `DB_Rock*` 17 张） |

---

## 1. 素材决策：为什么必须"合成"而不是切 `02_Rocks`

M00 盘点结论（复核后仍成立）：

- `02_Rocks.png`（15 块装饰石）实测是**松散拼贴**：石块之间带树叶/描边，块尺寸非 128 网格（如 488×338），**底中 pivot 装饰块**。用滑动窗口在 128×128 全图搜索，**没有任何窗口能同时避开树叶与描边** → 不可直接当规则瓦片。
- `06_Platforms.png` 同理（22 块平台装饰图，非 1×1 规则瓦片）。
- 这两套应走 **M07 的 Prefab/装饰**路线，不是地形 RuleTile。

→ 故 M04 沿用 M02/M03 已验证的**程序化合成**：以 DeepBlue 泥土噪声为亮度基底，投到岩石色阶。

### 1.1 配色（用户 2026-10-19 拍板）

`02_Rocks` 石体是**浅暖灰**（mid ≈ 197,182,163），DeepBlue 泥土是**深暖棕**（84,53,33）。两套不同色系，直接取原石色会与地形严重脱节。拍板结论 = **中间调暖灰岩**（原石色 ×0.75）：

| 节点 | 色值 | 语义 |
|---|---|---|
| 0.00 | (52, 48, 47) | 深裂缝 |
| 0.18 | (78, 72, 71) | 暗面 |
| 0.40 | (108, 99, 96) | 暗调 |
| 0.62 | **(146, 135, 121)** | 中间调 = 02_Rocks mid ×0.75 |
| 0.84 | (172, 160, 146) | 亮调 |
| 1.00 | (199, 186, 169) | 高光 |

### 1.2 三条合成工艺（决定了能否无缝拼接）

1. **在「归一化亮度域」修接缝，再上 ramp。** 若先上色再修接缝，ramp 已把泥土 36 的亮度跨度放大 3.6~7 倍，接缝在色域里已经太晚（实测首次接缝差 28.5 > 内部 15.4，肉眼可见竖线）。
2. **环形高斯模糊（3×3 平铺后模糊再裁中心）。** PIL 的 `GaussianBlur` 是**边缘 clamp**，直接对单块瓦片模糊会把边界拉向自身，**破坏环形连续性**——实测这样得到的接缝差恰好是内部的 **2 倍**。
3. **低对比映射** `center = 0.66 + (lum − P50)/(P95 − P5) × 0.20 × 2`，并先做 1.2px 平滑去椒盐 → 读作硬质岩面而不是混凝土斑块。

生成脚本：`E:\sprite_scripts\_m04_build_rock_tiles.py`（幂等，只写 `Assets/Art/Tiles/DeepBlue/`）。

---

## 2. 产出瓦片 17 张（128×128，`Assets/Art/Tiles/DeepBlue/`）

导入规格与既有 DeepBlue 完全一致：**PPU 128 / Sprite Single / Filter Point / Uncompressed / 无 Mipmap / maxSize 2048 / Wrap Clamp / alphaIsTransparency / Center pivot (0.5,0.5) / SpriteMeshType Tight / extrude 1**（MCP 实测回读通过）。

| 组 | 数量 | 瓦片 | 语义 |
|---|---|---|---|
| 体块族 | 5 | `Rock` / `Rock_2` / `Rock_L` / `Rock_R` / `Rock_V` | 填充（2 变体） / 内部 / 左壁 / 右壁 / 窄柱中段 |
| 底收边族 | 3 | `Rock_B` / `Rock_BL` / `Rock_BR` | 底边 / 底左角 / 底右角 |
| 顶面族 | 6 | `Rock_TC` / `Rock_TC2` / `Rock_TL` / `Rock_TR` / `Rock_T` / `Rock_S` | 裸岩顶中段（2 变体） / 顶左端 / 顶右端 / 1 格宽裸岩顶 / 孤立单格 |
| 浮空族 | 3 | `Rock_TB` / `Rock_TBL` / `Rock_TBR` | **1 格高浮空平台 / 凹槽底面**（顶亮棱 + 底收边同时存在） |

对应 Tile 资源：`Assets/Art/Tiles/TileAssets/DeepBlue/Tile_DB_Rock*.asset`（`colliderType = Sprite`）。
接入工具：`Assets/Editor/RockTerrainSetup.cs` → 菜单 **`Tools/接入岩石地形瓦片集`**（幂等）。

### 2.1 顶面光带与底收边（M04 视觉的关键）

- **顶面亮棱**：`0-2px 暗顶线(×0.34) → 2-7px 受光亮棱(×1.45) → 7-18px 亮面(×1.22) → 18-52px 渐隐回体块`。
  实测：初版 `3px/1.28` 的亮棱**过弱**，崖顶完全读不出来；加强到 `5px/1.45` 才成立。
- **底收边**：把「左描边带」旋转 90°（CCW）使**左列变底行**，再 `heal_seam` + **仅对 `112:T` 段 ×0.72**。

> ⚠️ **血泪坑（已修，务必不要改回）**：底收边的 ×0.72 **只能压 112:T 这 16 行**。
> 因为 `Rock_BL` / `Rock_BR` / `Rock_TB` / `Rock_S` 都只取 `BOTTOM_BAND[112:T]` 当收边，
> 若把 ×0.72 施加到**整块**，则 `DB_Rock_B` 的**体块**也被压暗（139.5 × 0.72 = 100.4），
> 与同族其他瓦片**差 39 亮度** → 铺成平台底排时在 `BL|B` / `B|BR` 交界处出现**肉眼可见的竖向断层**
> （M04 首次截图复现）。修复后底排接缝差从 **28.7 → 6.6**（内部噪声 1.75），断层消失。

---

## 3. `RT_RockTerrain`（15 条规则）

`Assets/Art/Tiles/RT_RockTerrain.asset`，匹配顺序 = 优先级（**先匹配者胜**），自上而下：

| 序 | 语义 | U | D | L | R | Sprite |
|---|---|---|---|---|---|---|
| 1 | 孤立单格 / 1 格宽岩柱底格 | — | 空 | 空 | 空 | `Rock_S` |
| 2 | 1 格高平台**左端** | 空 | 空 | 空 | 实 | `Rock_TBL` |
| 3 | 1 格高平台**右端** | 空 | 空 | 实 | 空 | `Rock_TBR` |
| 4 | 1 格高平台**中段** / 凹槽底面 | 空 | 空 | 实 | 实 | `Rock_TB` |
| 5 | 裸岩顶（1 格宽） | 空 | — | 空 | 空 | `Rock_T` |
| 6 | 裸岩顶左端 | 空 | — | 空 | 实 | `Rock_TL` |
| 7 | 裸岩顶右端 | 空 | — | 实 | 空 | `Rock_TR` |
| 8 | 裸岩顶中段（**2 变体 Random**） | 空 | — | 实 | 实 | `Rock_TC` + `Rock_TC2` |
| 9 | 悬空岩体底左角 / 凹形内角 | 实 | 空 | 空 | 实 | `Rock_BL` |
| 10 | 悬空岩体底右角 / 凹形内角 | 实 | 空 | 实 | 空 | `Rock_BR` |
| 11 | 悬空岩体底边 | 实 | 空 | 实 | 实 | `Rock_B` |
| 12 | 窄岩柱中段 | 实 | 实 | 空 | 空 | `Rock_V` |
| 13 | 岩体左侧壁 | 实 | — | 空 | 实 | `Rock_L` |
| 14 | 岩体右侧壁 | 实 | — | 实 | 空 | `Rock_R` |
| 15 | 内部填充（**2 变体 Random**，兜底） | 实 | 实 | 实 | 实 | `Rock` + `Rock_2` |

- `—` = 该方向**不参与约束**；`实` = `This`(1)，`空` = `NotThis`(2)。
- `m_DefaultSprite = DB_Rock`、`m_DefaultColliderType = Sprite`、全部 `m_RuleTransform = Fixed`（不自动旋转/镜像，左右端与内外角已显式建出）。
- 变体：`m_PerlinScale = 0.35f`（沿用 M03 实测定案，见 §9.4）。

### 3.1 两条设计取舍（都写进了脚本注释）

1. **规则 1 不写 `U` 约束**（照搬 `RT_DirtCliff`）：这样「1 格宽岩柱的**最下一格**」也能命中孤立单格收边，否则该格无规则可匹配、退化成纯填充块、**底部缺收边**。
2. **规则 2-4 必须排在顶面族（5-8）之前**：它需要「顶亮棱 + 底收边」**同时**存在；若排在后面，1 格高浮空平台的端头会命中**没有底收边**的顶面瓦片。

---

## 4. 三类地形的区分（M04-3）

| 类型 | 落地方案 | 物理行为 |
|---|---|---|
| **普通地形** | `Grid/Ground` 上的 `Tilemap` + `TilemapCollider2D`（`colliderType = Sprite`） | 四面实心阻挡；碰撞面 = 平顶整格盒，与单元格顶边逐格一致 |
| **单向平台** | `Grid/OneWayPlatform` **独立 Tilemap** + `Rigidbody2D(Static)` + `CompositeCollider2D` + `TilemapCollider2D(usedByComposite)` + `PlatformEffector2D` | 下方可穿行、上方可承托 |
| **特殊可交互地形** | 挂 `TerrainFeature` + `isTrigger` Collider（或纯空物体占位） | 无物理阻挡；由战斗线/后续模块读取字段实现行为 |

### 4.1 单向平台组件配置（实测参数）

```text
TilemapCollider2D   usedByComposite = true
Rigidbody2D         bodyType = Static
CompositeCollider2D geometryType = Outlines
                    generationType = Synchronous
                    usedByEffector = true
PlatformEffector2D  useOneWay = true
                    useOneWayGrouping = true
                    surfaceArc = 170
                    rotationalOffset = 0
                    useColliderMask = true, colliderMask = ~0
```

> ⚠️ **组件添加顺序敏感（Play 实测坑）**：必须
> **先绘制 Tilemap → 再加 `Rigidbody2D` → 再加 `CompositeCollider2D` → 最后加 `TilemapCollider2D(usedByComposite)`**。
> 若反序（先 `TilemapCollider2D` 再加 `CompositeCollider2D`），场景加载后 Composite **不会注册** Tilemap 的形状
> → `pathCount = 0` → **单向平台完全没有碰撞体**（连承托都没有）；
> 此时对 TilemapCollider2D 做一次 `enabled` 开关可手动救活（本次实测 `pathCount 0 → 1`），但不应依赖。

---

## 5. M04-2 平台尺寸规范（M05 关卡直接用）

世界坐标约定（`Tile_Grid_Convention.md` §2）：**单元格 `(x,y)` 占据世界 `[x,x+1] × [y,y+1]`，顶面 = `y+1`**。

| 类型 | 格尺寸（宽×高） | 测试用例 cell 范围 | 世界顶面 | 用途 |
|---|---|---|---|---|
| 短平台 | **2 × 2** | x 54-55, y 4-5 | `y = 6.0` | 单跳落脚点（约 2 个角色身宽，够落 + 起跳） |
| 中平台 | **5 × 2** | x 58-62, y 2-3 | `y = 4.0` | 中继平台 / 小战斗位 |
| 长平台 | **10 × 3** | x 65-74, y -1-1 | `y = 2.0` | 主通道 / 主要战斗平台 |
| 三级石阶 | 每级 **2 × 1**，下方实心填至 y = -2 | x 77-82 | `1.0 / 2.0 / 3.0` | 地形高差衔接 |
| 单向平台 | **12 × 1** | x 0-11, y 3（独立 Tilemap） | `y = 4.0` | 可穿透的捷径 / 隐藏路线 |

### 5.1 石阶的两点设计说明

1. **每级高 1 格（1.0 世界单位）**，而角色身高约 **2 格**（246px ÷ 128 PPU × 1.19 scale ≈ 2.08 单位）→ **1 格台阶 = 半个身高的坎，需要跳跃**。
   本工程 `cellSize = 1×1`，**没有半格网格**，所以"可步行自动上台阶"无法实现；所有台阶都是**跳跃台阶**。M05 排布时按此设计落差。
2. **石阶下方必须实心填充**（不能只放台阶表层）：规则 9-11（`U1 D2 …`）只在**下方为空**时命中底收边；若台阶下方是空的，底排会命中 `Rock_B*` 而出底收边——这正是本次用例的构造，验证通过。

---

## 6. M04-4 接口预留：`Assets/Scripts/TerrainFeature.cs`

**只留接口，不含任何触发 / 伤害 / 破坏逻辑**（场景线不越界实现战斗逻辑）。

```csharp
public enum TerrainFeatureKind
{
    Plain = 0,           // 普通可站立地形（无需挂本组件）
    OneWayPlatform = 1,  // 单向平台（实体机制由 PlatformEffector2D 提供）
    BreakableRock = 2,   // 可破坏岩石（破坏后露出通道 / 掉落物）
    CaveMouth = 3,       // 洞口 / 通道入口
    VineAnchor = 4,      // 藤蔓锚点（攀爬 / 荡摆）
}
```

| 字段 | 用途 |
|---|---|
| `kind` | 类型标注（`OneWayPlatform` 仅作归档，行为由 Effector 提供） |
| `requiredTool` / `hitPoints` / `brokenState` | **可破坏岩石**：供战斗线读取破坏条件、命中次数、破坏后状态对象 |
| `linkTarget` | **洞口 / 藤蔓**：目标落点或目标场景对象 |
| `onActivated`（`UnityEvent`） | 由战斗线 / 后续模块挂接；场景线不实现触发 |
| `IsInteractable` | `BreakableRock / CaveMouth / VineAnchor` 为 `true`，其余 `false` |

测试场景里放了 3 个占位（只有 `isTrigger` BoxCollider2D，无渲染、无逻辑）：
`Interactables/可破坏岩石_A`（54.5, 6.5，短平台顶）· `洞口_A`（59.5, 5，中平台顶）· `藤蔓锚点_A`（67, 2.2，长平台顶）。

> 采用**非 `??` 写法**（`GetComponent` 后显式 `if (c == null) AddComponent`），规避 Unity **伪 null** 陷阱（详见 `Tile_Grid_Convention.md` 教训条目）。

---

## 7. 验证场景与结果

### 7.1 场景：`Assets/Scenes/Highland_Platform_Test.unity`

由 `Assets/Editor/HighlandPlatformTest.cs` 生成，菜单 **`Tools/生成岩石平台测试场景`**（**每次重建，幂等**）。
结构：`Grid`（Cell 1×1×0）→ `Grid/Ground`（Layer+Sorting `Ground`，`TilemapCollider2D`）+ `Grid/OneWayPlatform`（单向平台，配置见 §4.1）；`Interactables`（§6 占位）；`Hero`（**从 `TerrainTest.unity` 复制一份，源场景零改动**）；`Main Camera`（Orthographic size 5 + `CameraFollowPlayer`）。

用例布局（**144 格**）：
- **A. 岩石 8 形状**：S1 单格 / S2 1 格高 6 宽 / S3 1 格宽岩柱 3 高 / S4 2 格高凸台 / S5 3 格高崖壁 / S6 凹槽（内角）/ S7 T 口 / S8 十字口
- **B. 岩石上叠草地**（跨 RuleTile 语义，x 48-51）
- **C. 短 / 中 / 长平台**
- **D. 三级石阶**
- **E. 单向平台**（独立 Tilemap）

### 7.2 规则选择断言（`Tools/校验岩石平台规则选择`）

```
[PlatformTest] 规则选择断言：通过 144 / 失败 0（共 144 格）
变体统计：Rock_S×3 Rock_TBL×4 Rock_TBR×4 Rock_TB×19 Rock_V×2 Rock_T×3
         Rock_TL×10 Rock_TC×10 Rock_TR×8 Rock_BL×9 Rock_B×20 Rock_BR×9
         Rock_L×4 Rock×14 Rock_R×6 Rock_TC2×9 Rock_2×6
         Grass_L×1 Grass_C×2 Grass_R×1
```

→ `TC/TC2 = 10/9`、`Rock/Rock_2 = 14/6`，**2 变体 Random 生效且分布接近均衡**。

### 7.3 接缝自检（生成脚本输出，修复 §2.1 之后）

```
[seam] Rock fill x4        interior=1.94 | boundaries=1.5, 1.5, 1.5
[seam] top  TL|TC|TC|TR    interior=1.91 | boundaries=1.6, 1.6, 1.6
[seam] bottom BL|B|B|BR    interior=1.75 | boundaries=6.6, 2.4, 6.4
```

内部噪声 1.5~1.9 量级；边界差不超过内部的 4 倍且肉眼不可辨（对比修复前底排 28.7）。

### 7.4 Play 模式物理实测（`Tools/校验岩石平台碰撞（Play）`）

```
短平台(x54..55)   raycast hit=32 miss=0 topY[6.000,6.000] 期望=6.000  OK
中平台(x58..62)   raycast hit=35 miss=0 topY[4.000,4.000] 期望=4.000  OK
长平台(x65..74)   raycast hit=40 miss=0 topY[2.000,2.000] 期望=2.000  OK
1格高直线(x4..7)  raycast hit=34 miss=0 topY[1.000,1.000] 期望=1.000  OK
单向平台(x1..10)  raycast hit=40 miss=0 topY[4.000,4.000] 期望=4.000  OK
单向探针 start_y=2.00 vy=8.0 → end_y=4.753 顶面=4.00  OK(已穿透)
单向探针 start_y=6.00 vy=0.0 → end_y=4.215 顶面=4.00  OK(被承托)
Hero pos=(69.0000, 3.0425) vy=0.000 grounded=True
单向平台配置：effector.useOneWay=True surfaceArc=170 usedByEffector=True
             compositePathCount=1 tilemapCollider.usedByComposite=True
```

- 单向探针用 `Physics2D.simulationMode = SimulationMode2D.Script` + `Physics2D.Simulate(dt)` **手动步进**，避免依赖自动模拟时序；探针刚体设 `CollisionDetectionMode2D.Continuous` 防高速上行漏检。
- **Edit 模式 `TilemapCollider2D.bounds = 0` 是正常现象**，碰撞验证必须进 Play（沿用 M01 结论）。
- Hero 落位 = 长平台顶面 `2.0` + 世界半高 `≈1.0425` → `y = 3.0425`，`grounded = true`。

### 7.5 验收截图（`Assets/Screenshots/`，全部 **1:1 原生像素密度**渲染）

| 文件 | 内容 |
|---|---|
| `M04_rock_shapes_left.png` | 8 形状左半：孤立单格 / 1 格高直线 / 岩柱 / 凸台 / 高崖壁 |
| `M04_rock_shapes_right.png` | 8 形状右半：凹槽(内角) / T 口 / 十字口 / 草覆岩 |
| `M04_platforms_stairs.png` | 短-中-长三档平台 + 三级石阶（Hero 站在长平台上） |
| `M04_oneway_platform.png` | 单向平台 1 格高 12 宽（+ 下方岩石地面） |
| `M04_rock_vs_dirt.png` | 岩石 ↔ 草地/泥土 叠放与相邻的色系协调性 |

---

## 8. 已知问题（不阻塞 M05，登记在案）

| # | 问题 | 影响 | 处置 |
|---|---|---|---|
| **P1-A** | **跨 RT 语义导致「岩石上叠草/泥时最上一排岩石仍出顶亮棱」** | 顶面族用 `U2`（上方为空）+ 跨套一律判 `NotThis` → 草/泥压在岩石上时，岩石的 `U` 仍判定为空 → 命中裸岩顶规则，多出一条光棱 | **文档化取舍**。若某处不能接受：该排岩石**手动放 `DB_Rock` / `DB_Rock_L` / `DB_Rock_R`**（不要在自动规则里解决，跨套无法自动识别）|
| **P1-B** | 底排 `BL|B|B|BR` 接缝差 6.6（内部 1.75） | 视觉上不可辨（对比修复前 28.7） | **已缓解，接受**。根因是 `BL/BR` 体块来自旋转后的 `rock_base` 列、与 `B` 的列不是同一批；如需归零需重建整个底排族为「单条连续带」，收益低 |
| **P1-C** | `TileAssets/{Rocks,Platforms,…}` 装饰块 Tile 资源**不存在** | `TileAssetGenerator.cs` 从未运行过；M05/M07 摆装饰前必须补跑 | 登记为 **M05 / M07 前置条件** |
| **P1-D** | `Docs/闪避动作触发策划参考.md` 仍为 v0.2，未同步 2026-10-15 按键改版 | 只影响文档一致性 | 属战斗线文档，**不由场景线改** |

---

## 9. 复用的既有资源（未改动）

- `Assets/Art/Tiles/DeepBlue/DB_Dirt.png` / `DB_Dirt_L.png` / `DB_Dirt_R.png` —— **只读**作为岩石的亮度基底。
- `Assets/Art/Tiles/DeepBlue/*.png`（M02/M03 的 21 张草/泥瓦片）与 `RT_GrassSurface.asset` / `RT_DirtCliff.asset` —— **未改动**，只被本模块的规则语义参考（跨套 NotThis）。
- `Assets/Scenes/TerrainTest.unity` —— **未改动**，仅被复制 Hero 到新场景。
- `Assets/Scenes/SampleScene.unity` / `Ground Rule Tile.asset` —— **未触碰**。
- 变体随机参数 `m_PerlinScale = 0.35f` —— 沿用 M03 实测定案。

---

## 10. 新增 / 修改文件清单

**新增**
- `Assets/Art/Tiles/DeepBlue/DB_Rock*.png`（17 张）
- `Assets/Art/Tiles/TileAssets/DeepBlue/Tile_DB_Rock*.asset`（17 个）
- `Assets/Art/Tiles/RT_RockTerrain.asset`
- `Assets/Editor/RockTerrainSetup.cs`（菜单 `Tools/接入岩石地形瓦片集`）
- `Assets/Editor/HighlandPlatformTest.cs`（菜单 `Tools/生成岩石平台测试场景` / `Tools/校验岩石平台规则选择` / `Tools/校验岩石平台碰撞（Play）`）
- `Assets/Scripts/TerrainFeature.cs`
- `Assets/Scenes/Highland_Platform_Test.unity`
- `Assets/Screenshots/M04_*.png`（5 张）
- 本文件

**修改**
- `E:\sprite_scripts\_m04_build_rock_tiles.py`（底收边 ×0.72 作用域修正 + 注释，见 §2.1）
- `Plan/Tile_Grid_Convention.md`（追加 §10）
- `Plan/场景线开发方案_OKR与TODO.md`（勾 M04 全项 + 进度行）

**环境脚本（临时，模块完成后可删）**：`E:\sprite_scripts\_m04_build_rock_tiles.py`、`E:\sprite_scripts\_m04_check_bottom.py`

---

## 11. 交接给 M05 的清单

1. **地形铺法**：普通地形全部用 `RT_RockTerrain` 画在 `Grid/Ground`（Layer 8 + Sorting `Ground`）；草/泥层用 `RT_GrassSurface` / `RT_DirtCliff`，**上下叠放即自动出正确断面**（跨套判空）。
2. **平台尺寸**：按 §5 表的格尺寸选型；**注意台阶/落差 = 1 格即需跳跃**（角色约 2 格高，无半格网格）。
3. **单向平台**：复制 `Grid/OneWayPlatform` 的组件配置（**顺序**见 §4.1 警告），路径设置做成捷径。
4. **交互物**：挂 `TerrainFeature` 标 `kind` 即可，逻辑交给战斗线。
5. **前置待办**：跑 `Tools/生成全部Tile资源` 补 `TileAssets/{Rocks,Platforms,Fences,Props}`（P1-C），否则 M05/M07 摆装饰时无 Tile 可用。
6. **不要动**：`SampleScene` / `TerrainTest` / `Highland_Terrain_Test` / `GrassRuleTest` 与既有 21 张 DeepBlue 瓦片。
