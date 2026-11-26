# Tile / Grid 约定（Tile_Grid_Convention）

**模块** M01（W1-D3）　|　**日期** 2026-10-19　|　**状态** 生效
**验证场景** `Assets/Scenes/TerrainTest.unity`（新建，未改动 `SampleScene`）

---

## 1. 验证场景基准（实测）

| 对象 | 组件 / 参数（实测值） |
|---|---|
| `Grid` | Grid，`cellSize = (1, 1, 0)`，Rectangle layout |
| `Grid/Ground` | **Tilemap** + **TilemapRenderer** + **TilemapCollider2D** |
| `Grid/Ground` Tilemap | `cellBounds = Position(-12,-2) Size(24,3)`、`tileAnchor = (0.5, 0.5, 0)` |
| `Grid/Ground` 层 | **Layer 8 = Ground**（碰撞层） |
| `Grid/Ground` 渲染 | Sorting Layer = **Ground**，Order = 0，Mode = Chunk |
| `Main Camera` | Orthographic，`size = 5`，pos `(0, 1.5, -10)` |
| `Hero` | Hero 副本（从 SampleScene 复制，原场景零改动） |

Tilemap 内容：以 `Ground Rule Tile.asset` 在 cell `y = 0 / -1 / -2` 铺 24 列，共 **72 格**。

---

## 2. 网格与锚点约定（关键，实测校正）

> **单元格 (x, y) 占据世界区间 `[x, x+1] × [y, y+1]`**（cell 原点在世界整数坐标，不是中心）。

推论（本次实测验证）：
- 在 `cell y = 0 / -1 / -2` 铺瓦片 → 地面占据世界 `y ∈ [-2, 1]`。
- **网格理论地面顶面 = `y = 1.0`**。
- **TilemapCollider2D 实测 top = `y = 1.02`**（多出的 0.02 来自 140×134 溢出的美术贴图，见 §6 问题 P0-1）。
- 站立时角色脚底应贴在 **`y ≈ 1.02`**。

`tileAnchor = (0.5, 0.5, 0)` 的含义：**精灵 pivot 对齐到单元格中心**。因此
- 尺寸正好 128px 的贴图（PPU 128 → 1.0 单位）恰好铺满单元格，相邻零间隙、零重叠；
- 尺寸 140×134 的贴图（1.094 × 1.047 单位）会**四向各溢出约 0.02–0.05 单位**并与邻格重叠。

---

## 3. Sprite 导入规范（沿用工程现状，已实测达标）

| 项 | 值 |
|---|---|
| Pixels Per Unit | **128** |
| Mesh Type / 切图模式 | Sprite Mode **Multiple**（图集）/ **Single**（单图） |
| Filter Mode | **Point (0)** |
| Mip Maps | **关闭** |
| Alpha Is Transparency | 开 |
| 压缩（编辑器平台） | **None**（Uncompressed）✅ 实测 |
| 压缩（Standalone / WebGL 覆盖） | ✅ Uncompressed —— M02-3 已显式打开覆盖并置为 None |
| Max Texture Size | ✅ 按贴图实际尺寸取 2 的幂（128 / 256 / 2048 / 4096），M02-3 统一 |
| Wrap Mode | **Clamp**（地形瓦片不做环绕平铺，靠 RuleTile 选边） |

**Pivot 约定（两套，按用途区分）**
- 地形块（地面 / 崖壁 / 岩石台面）：**Center `(0.5, 0.5)`** —— 配合 `tileAnchor (0.5,0.5)`。
- 装饰块（树 / 植被 / 道具 / 栅栏 / 平台）：**底中 `(0.5, 0)`** —— 画进 Tilemap 后底部贴单元格底、站在地面块顶上。

---

## 4. 排序层约定

渲染顺序（`ProjectSettings/TagManager.asset`）：`BG_Sky → BG_Cloud → Water → BG_Far → BG_Mid → deco → Ground → Gameplay → WaterUnderMask → WaterSurface → Foreground`。

- **地形（Tilemap）** = `Ground` 层，Order 0。
- **角色 / 敌人** = `Gameplay` 层（Hero 的 SpriteRenderer 实测 `sortingLayer=Gameplay, order=10`）。
- 建筑前后遮挡靠 `deco` / `Foreground` + Sorting Order 组合。
- ⚠️ 注意：**Hero 的 GameObject 层是 `Default(0)`**（不是 Ground/Gameplay）；SpriteRenderer 的 Sorting Layer 才是 Gameplay。二者是两套概念，勿混。

---

## 5. 物理与碰撞约定

- `Grid/Ground` 挂 **TilemapCollider2D**（不是逐块 BoxCollider2D）。
- **TilemapCollider2D 在 Edit 模式下不生成碰撞形状**：`bounds` 为 0、`Physics2D` 射线打不到。
  → **碰撞验证必须进 Play 模式**（Play 下实测 `bounds` 正确，(Extents 12.05, 1.51)）。
- 地面碰撞层 = **Layer 8 `Ground`**。
- 角色地面检测：`Hero/GroundCheck` 子物体，`localPosition = (0, -0.98, 0)`，用 `OverlapCircle(r=0.15)` 检 `Ground` 层 → Play 实测返回 `isGrounded = true`。

---

## 6. 问题清单（M01 产出 → M02 复验状态）

### P0 — 已修 / 已澄清

| # | 问题 | 证据 | M02 结论 |
|---|---|---|---|
| **P0-1** | **贴图切片尺寸不统一** | `DeepBlue_CornerTL.png` / `CornerTR.png` = **140×134**；`01_GrassTiles_SideView_DeepBlue.png` 所切草面 = 140×134；而 `DeepBlue_Dirt / EdgeLeft / EdgeRight` = 128×128 | ✅ **已修**：M02-2 程序化合成 **12 张 128×128 规范化瓦片**（`Assets/Art/Tiles/DeepBlue/`），原 5 张保留不动。原 140×134 只是"带描边的草顶泥块"美术图，非可平铺地形瓦片，故不裁它、改为合成。详见 §8 |
| **P0-2** | 装饰图集（02–07）在 Standalone/WebGL 平台被覆盖为 **Normal Quality 压缩** | 各 `.meta` 平台覆盖块 | ⚠️ **原判定为误读**：这些条目同块内含 `overridden: 0` → **未启用覆盖**，构建期回落到基础平台设置；实测 `TextureImporter.GetPlatformTextureSettings("Standalone").overridden == false`。M02-3 已改为**显式打开覆盖 + Uncompressed**，消除歧义 |
| **P0-3** | `maxTextureSize` 2048 / 4096 混用 | 各 `.meta` | ✅ **已修**：M02-3 按每张贴图实际边长取 2 的幂（128/256/2048/4096），保证 `maxSize ≥ 实际尺寸`，07_DecorativeProps（2170px）不再被压到 2048 |

### P1 — 影响观感 / 效率

| # | 问题 | 证据 | 说明 |
|---|---|---|---|
| **P1-1** | **地面接缝暗线来自美术本身**（非缝隙） | 原 5 张源图**四周都带暗描边**（`CornerTL/TR` 尤重），平铺时每 128px 一条深色竖线 | ✅ **已修**：M02-2 新集里**中心泥块 / 草面中段不做左右描边**（描边只留给 `_L/_R/_B/_S/_V` 边角色），横条拼接实测边界列差 ≈ 内部列差（无黑线），见 `Grass_Rule_Validation.md` |
| **P1-2** | **逐格重复感极强** | RuleTile 在此配置下所有草面格只解析出 **1 种**精灵（`DeepBlue_00`） | ⚠️ **未修（已知）**：M02-4 的 `RT_GrassSurface` 每条规则仍为 `m_Output = Single`（每语义 1 个变体）。降低重复感需为 `DB_Dirt` / `DB_Grass_C` 扩充 2–3 个变体并把 `m_Output` 改 `Random`，已登记为 M03 的 P1 待办 |
| **P1-3** | **Edit 模式看不见 Hero** | Hero 的 `SpriteRenderer.sprite = NULL`，图由 Animator 运行时赋值 | 非 bug，但影响编辑期摆位与截图验收 |
| **P1-4** | **Hero 缩放 = 1.19** | `localScale = (1.19, 1.19, 1.19)` → CapsuleCollider2D 序列化 (0.70×1.75)，**实际 bounds 0.84×2.08** | 与"角色 64px / PPU128"口径不一致，需确认是否刻意 |
| **P1-5** | `Player.prefab` 是**旧的动画预览预制体** | 仅 `Transform + SpriteRenderer + Animator + PlayerAnimatorTester`，**无 Rigidbody2D / Collider2D / PlayerController** | 真正的 Hero 是**场景对象**（非预制体）；若后续要复用需重建预制体 |
| **P1-6** | 站立基准值 | Hero 中心 y = **2.066** 时站立（脚底 1.03 贴地 1.02） | 供后续摆位参考 |

---

## 7. 结论与交接

1. **PPU / Cell / Anchor / 过滤 / Mipmap / 碰撞层 / 排序层 全部符合约定**，网格与锚点语义已在 §2 澄清（原"cell 中心即原点"的直觉是错的）。
2. **TilemapCollider2D 必须进 Play 验证** —— Edit 模式 `bounds = 0` 是正常现象，不是配置错误。
3. **最大技术债 P0-1 已在 M02-2 清掉**：改为「以 128×128 为唯一基准**程序化合成**规范化瓦片集」，而不是去裁原来的 140×134（那本来就是美术插图，不是瓦片）。
4. M01 未改动任何既有资源：仅新增 `Assets/Scenes/TerrainTest.unity`。
5. **M02 新增资源全部是"只加不改"**：原 5 张 DeepBlue 贴图、`Ground Rule Tile.asset`、`SampleScene` 均未改动。

---

## 8. M02 落地：DeepBlue 规范化瓦片集 + RT_GrassSurface

> 详细测试与证据见 [`Plan/Grass_Rule_Validation.md`](Grass_Rule_Validation.md)。

### 8.1 为什么要"合成"而不是"重切"

原 5 张贴图（`DeepBlue_Dirt / EdgeLeft / EdgeRight / CornerTL / CornerTR`）实测结论：

- **全部 alpha = 255（完全不透明）**，不是抠图；它们的"角"其实是**带描边的草顶泥块**，不是透明切口。
- `DeepBlue_Dirt` 128×128：纯泥土噪声，**无描边**（暗像素在 ~100–200/8px 带内均匀分布）→ **可自平铺**。
- `DeepBlue_EdgeLeft / EdgeRight`：= Dirt + **左侧 / 右侧 ~16px 暗描边带**（其余像素与 Dirt 完全相同）→ 崖壁与边缘。
- `DeepBlue_CornerTL / CornerTR` = **140×134**，草顶泥块，**左右都有描边 + 草下暗带 + 底边暗带**；在 PPU128 / Center pivot 下四向溢出 1×1 格。
- `01_GrassTiles_SideView_DeepBlue.png`（1536×1024）是**松散拼贴**：33 个连通块全是带描边的"草顶泥块"变体，**没有一块是无描边、可平铺的纯净草面中心块** → 挑不出 128px 干净窗口。

→ 结论：这套素材是**插图风单片**，不是 tileable 地形集。硬裁只会得到"每格一条黑线"。故 M02-2 改为**程序化合成**：以 Dirt 为基底（唯一可平铺的源），把草带 / 描边作为"贴片"合成到 128×128 画布上，并做**环形接缝修复**使其横向可自平铺。

### 8.2 产出瓦片（12 张，128×128，`Assets/Art/Tiles/DeepBlue/`）

| 逻辑名 | 语义 | 4 邻域约束（U/D/L/R） | 来源 |
|---|---|---|---|
| `DB_Grass_S` | 孤立单格 | 空/空/空/空 | CornerTL 缩放 + CornerTR 右描边 + 旋转底带 |
| `DB_Grass_T` | 桩顶 / 凸台顶（下方有实体，**无底带**） | 空/实/空/空 | Grass_C + EdgeLeft/Right 侧描边 |
| `DB_Grass_L` | 地面**左端** | 空/—/空/实 | CornerTL 裁 (0,0,128,128) |
| `DB_Grass_R` | 地面**右端** | 空/—/实/空 | CornerTR 裁 (12,0,140,128) |
| `DB_Grass_C` | 地面**中段**（上暴露、左右皆实心） | 空/—/实/实 | Dirt + 横向可平铺草带（环形接缝修复） |
| `DB_Dirt_BL` / `DB_Dirt_BR` | 平台**底左角 / 底右角** | 实/空/空,实… | EdgeLeft/Right + 旋转 90° 底横带 |
| `DB_Dirt_B` | 平台**底边** | 实/空/实/实 | EdgeLeft 旋转 90° |
| `DB_Dirt_V` | 窄柱**中段** | 实/实/空/空 | Dirt + 左右侧描边 |
| `DB_Dirt_L` / `DB_Dirt_R` | 崖壁**朝左 / 朝右** | 实/—/空,实… | EdgeLeft / EdgeRight 原样 |
| `DB_Dirt` | 内部填充（兜底 + DefaultSprite） | 实/实/实/实 | Dirt 原样 |

- **Center pivot (0.5,0.5)**、PPU 128、Point、无压缩、无 Mipmap、maxSize 按实际尺寸。
- 对应 Tile 资源：`Assets/Art/Tiles/TileAssets/DeepBlue/Tile_DB_*.asset`（`colliderType = Sprite`）。
- 生成脚本：`E:\sprite_scripts\_m02_build_tiles.py`（幂等，只写 `Assets/Art/Tiles/DeepBlue/`）。

### 8.3 RuleTile：`Assets/Art/Tiles/RT_GrassSurface.asset`（12 条规则）

匹配顺序 = 优先级（**先匹配者胜**），按下表自上而下添加：

| 序 | 语义 | U | D | L | R |
|---|---|---|---|---|---|
| 1 | 孤立单格 `Grass_S` | 空 | 空 | 空 | 空 |
| 2 | 桩顶 `Grass_T` | 空 | 实 | 空 | 空 |
| 3 | 左端 `Grass_L` | 空 | — | 空 | 实 |
| 4 | 右端 `Grass_R` | 空 | — | 实 | 空 |
| 5 | 中段 `Grass_C` | 空 | — | 实 | 实 |
| 6 | 底左角 `Dirt_BL` | 实 | 空 | 空 | 实 |
| 7 | 底右角 `Dirt_BR` | 实 | 空 | 实 | 空 |
| 8 | 底边 `Dirt_B` | 实 | 空 | 实 | 实 |
| 9 | 窄柱中段 `Dirt_V` | 实 | 实 | 空 | 空 |
| 10 | 崖壁朝左 `Dirt_L` | 实 | — | 空 | 实 |
| 11 | 崖壁朝右 `Dirt_R` | 实 | — | 实 | 空 |
| 12 | 内部填充 `Dirt`（兜底） | 实 | 实 | 实 | 实 |

- `—` = 该方向**不参与约束**（`m_NeighborPositions` 中不列该方向）。
- `实` = `This`(1)，`空` = `NotThis`(2)。
- 12 条规则序列化格式：`m_Neighbors` 为小端 int 列表、`m_NeighborPositions` 列出被约束方向（与上表顺序一一对应）。
- 所有规则 `m_RuleTransform = Fixed`（**不做自动旋转/镜像**，因为左右端点与崖壁朝向右向之分已显式建出，自动旋转会串味）。
- `m_DefaultSprite = DB_Dirt`，`m_DefaultColliderType = Sprite`。
- 生成/重建脚本：`Assets/Editor/DeepBlueTilesetSetup.cs`（`Tools/接入DeepBlue地形瓦片集`，幂等）。

### 8.4 验证场景：`Assets/Scenes/GrassRuleTest.unity`

由 `Assets/Editor/GrassRuleRegression.cs`（`Tools/生成草地8形状回归场景`）生成，一次铺出 8 种形状（单格 / 直线 / 凸台 / 凹槽 / 平台边缘 / 内角 / T 口 / 十字口）。验收截图：

- `Assets/Screenshots/M02_grass_8shapes.png` —— 8 形状全貌
- `Assets/Screenshots/M02_grass_erase_redraw.png` —— 擦除 / 重绘后邻接自动更新
- `Assets/Screenshots/M02_deepblue_tileset_sheet.png` —— 12 张瓦片 2× 放大
- `Assets/Screenshots/M02_surface_seam_x3.png` —— 表面横条 3× 放大（查黑竖线）

### 8.5 地面高度基准（M05 关卡搭建立即要用）

- 在 cell `y = 0` 铺一行 → 地面占据世界 `y ∈ [0, 1]`，**顶面 = `y = 1.0`**。
- 新瓦片正好 128px @ PPU128 = 1.000 单位，`tileAnchor (0.5,0.5,0)` → **恰好铺满单元格，零溢出零重叠**（P0-1 已消除）。
- 站立时角色脚底贴 `y ≈ 1.0`（旧文档里的 1.02 来自 140×134 溢出，已不再出现）。

---

## 9. M03 落地：泥土与悬崖 RT_DirtCliff + 草皮加厚

> 详细测试与证据见 [`Plan/Dirt_Cliff_Validation.md`](Dirt_Cliff_Validation.md)。

### 9.1 产出瓦片扩展到 21 张（`Assets/Art/Tiles/DeepBlue/`）

M02 的 12 张 + M03 新增 9 张，规格全部一致（PPU 128 / Point / Uncompressed / 无 Mipmap / maxSize 2048 / Center pivot (64,64) / `colliderType = Sprite`）：

| 组 | 数量 | 瓦片 |
|---|---|---|
| 草面族 | 7 | `Grass_C` / `C2` / `C3` / `L` / `R` / `S` / `T` |
| 泥土族 | 9 | `Dirt` / `_2` / `_3` / `_L` / `_R` / `_V` / `_B` / `_BL` / `_BR` |
| **裸露泥土顶面族（M03 新增）** | 5 | `Dirt_TC` / `T` / `TL` / `TR` / `S` |

- 与 M02 的**实质变化**：① 草层由 46px **加厚到 64px**（分段垂直重映射，总高不变）；② 端块由「直接裁角块原画」改为「**共享草面带 + 外侧 19px 收头**」——消除 M02 遗留的泥土硬竖缝（泥土带相邻列差 44.06 → 8.5 ≈ 内部均值）；③ 端块外缘透明列做逐行 `bleed` 填补，消除草地↔泥土交界的背景竖缝。
- 生成脚本：`E:\sprite_scripts\_m03_build_tiles.py`（幂等，只写 `Assets/Art/Tiles/DeepBlue/`）。

### 9.2 RuleTile：`Assets/Art/Tiles/RT_DirtCliff.asset`（新建，8 条规则）

匹配顺序 = 优先级（先匹配者胜），自上而下：

| 序 | 语义 | L | D | R |
|---|---|---|---|---|
| 1 | 孤立单格 `Dirt_S` | 空 | 空 | 空 |
| 2 | 底左角 `Dirt_BL` | 空 | 空 | 实 |
| 3 | 底右角 `Dirt_BR` | 实 | 空 | 空 |
| 4 | 底边 `Dirt_B` | 实 | 空 | 实 |
| 5 | 窄柱中段 `Dirt_V` | 空 | 实 | 空 |
| 6 | 左侧壁 `Dirt_L` | 空 | 实 | 实 |
| 7 | 右侧壁 `Dirt_R` | 实 | 实 | 空 |
| 8 | 内部填充 `Dirt`+`Dirt_2`（Random 2 变体） | 实 | 实 | 实 |

- **【硬规则】8 条全部不写 `U` 约束** —— 理由见 §9.3。
- `m_DefaultSprite = DB_Dirt`、`m_DefaultColliderType = Sprite`、全部 `Transform.Fixed`。

### 9.3 【关键】跨 RuleTile 匹配 = 一律 NotThis

`RuleTile.RuleMatch` 里 `Neighbor.This` 判定为 `other == this`（**实例引用相等**）。故**另一套 RuleTile 的格子在别套 RT 眼里恒为「空」**：

1. 草皮（`RT_GrassSurface`）压在泥土（`RT_DirtCliff`）上时，草块的 `D` 邻居 = 另一实例 → **`D2` 成立**，草面无需知道下面是泥土。
2. 反推 → **`RT_DirtCliff` 绝不能写 `U` 约束**：否则「草下第一层泥土」会被误判为裸露顶面，**每排草下多一条断面线**。
3. 1 格宽窄柱的草顶格（下方铺泥土 RT）→ `D` 判空 → 命中 **`Grass_S`** 而非 `Grass_T`；`Grass_T` 只在「下方也是本套草皮」时命中。

→ **后续 `RT_RockTerrain`（M04）/ `RT_TownRoad`（M06）必须沿用此语义**：只对本套 RT 的实心格做约束，跨套一律视为空；需要「跨套也能识别上方/下方有实体」的形态，用**独立 Tile 手动放置**。

### 9.4 变体随机（P1-2 降重复感）

`RuleTile` Random 输出用 Perlin 按格坐标选变体，Perlin 中心恒在 0.5 → 易偏中间索引。实测定案：

- **只用 2 变体 + `m_PerlinScale = 0.35f`**（实测 57/43、色块 2~4 格）。
- 3 变体 @0.5 实测 2/9/1（75% 偏中间）→ **不用**；scale ≥ 1.0 会 100% 落中间索引 → **禁用**。
- 生效位置：`Grass_C`+`C2`（中段）、`Dirt`+`Dirt_2`（两套 RT 的内部填充）。
- `Grass_C3` / `Dirt_3` 为备用（未接入）。

### 9.5 碰撞约定（M03 实测校正）

- **`ColliderType.Sprite` 的碰撞面 = 平顶整格盒**，与单元格顶边**逐格完全一致**，**不按草冠轮廓生成锯齿**。
- 结论：**无需改用 `ColliderType.Grid`**。Play 模式逐格 Raycast 扫描 30 采样 0 miss 已证实。

### 9.6 验证场景：`Assets/Scenes/Highland_Terrain_Test.unity`（M03-6）

由 `Assets/Editor/HighlandTerrainTest.cs` 生成，6 用例 99 格（基础地表/高原/两层台阶落差/窄柱+孤立格/裸泥顶面/一格台阶），逐格断言 **99/99 通过**。截图：`Assets/Screenshots/M03_S1_grass_dirt_seam.png` / `M03_S2_terrace_pillar.png` / `M03_S3_baredirt_step.png`。

---

## 10. M04 落地：岩石地形 RT_RockTerrain + 单向平台

> 详细测试与证据见 [`Plan/Highland_Platform_Setup.md`](Highland_Platform_Setup.md)。

### 10.1 产出瓦片扩展到 38 张（`Assets/Art/Tiles/DeepBlue/`）

M02+M03 的 21 张 + M04 新增 **17 张岩石**。**导入规格与既有完全一致**（PPU 128 / Single / Point / Uncompressed / 无 Mipmap / maxSize 2048 / Wrap Clamp / alphaIsTransparency / **Center pivot (0.5,0.5)** / Tight / extrude 1），MCP 回读实测通过。

| 组 | 数量 | 瓦片 |
|---|---|---|
| 体块族 | 5 | `Rock` / `Rock_2` / `Rock_L` / `Rock_R` / `Rock_V` |
| 底收边族 | 3 | `Rock_B` / `Rock_BL` / `Rock_BR` |
| 顶面族 | 6 | `Rock_TC` / `Rock_TC2` / `Rock_TL` / `Rock_TR` / `Rock_T` / `Rock_S` |
| **浮空族（M04 新增形态）** | 3 | `Rock_TB` / `Rock_TBL` / `Rock_TBR`（顶亮棱 + 底收边并存，供 1 格高浮空平台与凹槽底面） |

生成脚本：`E:\sprite_scripts\_m04_build_rock_tiles.py`（幂等，只写 `Assets/Art/Tiles/DeepBlue/`）。接入脚本：`Assets/Editor/RockTerrainSetup.cs`（`Tools/接入岩石地形瓦片集`）。

配色 = 用户拍板的**中间调暖灰岩**（`02_Rocks` 石色 ×0.75）；结构复用 DeepBlue 泥土噪声的**归一化亮度场**再投 ramp（不逐颜色替换），故 `EdgeLeft/Right` 的暗描边带自动变成岩石侧壁。

### 10.2 RuleTile：`Assets/Art/Tiles/RT_RockTerrain.asset`（15 条规则）

匹配顺序 = 优先级（先匹配者胜），自上而下：

| 序 | 语义 | U | D | L | R | Sprite |
|---|---|---|---|---|---|---|
| 1 | 孤立单格 / 1 格宽岩柱底格 | — | 空 | 空 | 空 | `Rock_S` |
| 2 | 1 格高平台左端 | 空 | 空 | 空 | 实 | `Rock_TBL` |
| 3 | 1 格高平台右端 | 空 | 空 | 实 | 空 | `Rock_TBR` |
| 4 | 1 格高平台中段 / 凹槽底面 | 空 | 空 | 实 | 实 | `Rock_TB` |
| 5 | 裸岩顶（1 格宽） | 空 | — | 空 | 空 | `Rock_T` |
| 6 | 裸岩顶左端 | 空 | — | 空 | 实 | `Rock_TL` |
| 7 | 裸岩顶右端 | 空 | — | 实 | 空 | `Rock_TR` |
| 8 | 裸岩顶中段（Random 2 变体） | 空 | — | 实 | 实 | `Rock_TC` + `TC2` |
| 9 | 悬空岩体底左角 / 凹形内角 | 实 | 空 | 空 | 实 | `Rock_BL` |
| 10 | 悬空岩体底右角 / 凹形内角 | 实 | 空 | 实 | 空 | `Rock_BR` |
| 11 | 悬空岩体底边 | 实 | 空 | 实 | 实 | `Rock_B` |
| 12 | 窄岩柱中段 | 实 | 实 | 空 | 空 | `Rock_V` |
| 13 | 岩体左侧壁 | 实 | — | 空 | 实 | `Rock_L` |
| 14 | 岩体右侧壁 | 实 | — | 实 | 空 | `Rock_R` |
| 15 | 内部填充（Random 2 变体，兜底） | 实 | 实 | 实 | 实 | `Rock` + `Rock_2` |

- 沿用 §9.3 的**跨套 NotThis 语义**：只对本套 RT 的实心格做约束。
- 沿用 §9.4 的变体参数 `m_PerlinScale = 0.35f`（实测 `TC/TC2 = 10/9`、`Rock/Rock_2 = 14/6`）。
- **规则 1 不写 `U`**（同 `RT_DirtCliff`）：保证「1 格宽岩柱最下一格」命中孤立单格收边，否则退化成纯填充块、底部缺收边。
- **规则 2-4 必须排在顶面族之前**：它需要「顶亮棱 + 底收边」同时存在，否则 1 格高浮空平台端头会命中无底收边的顶面瓦片。

### 10.3 【新增硬规则】底收边强度只能作用于尾部行

岩石的底收边 = 「左描边带旋转 90° 使左列变底行」+ **仅对 `112:T` 段 ×0.72**。

> ⚠️ **若把 ×0.72 施加到整块**，`DB_Rock_B` 的**体块**也会被压暗（139.5 × 0.72 = 100.4），与同族差 39 亮度
> → 平台底排 `BL|B` / `B|BR` 交界出现肉眼可见竖向断层。已修，接缝差 28.7 → 6.6。
> **规则：局部收边 / 暗带的亮度系数一律只作用于目标行段，不得整块相乘。**

### 10.4 【新增硬规则】单向平台的组件添加顺序

```text
TilemapCollider2D   usedByComposite = true
Rigidbody2D         bodyType = Static
CompositeCollider2D geometryType = Outlines, generationType = Synchronous, usedByEffector = true
PlatformEffector2D  useOneWay = true, useOneWayGrouping = true, surfaceArc = 170, rotationalOffset = 0
```

顺序必须是 **绘制 Tilemap → `Rigidbody2D` → `CompositeCollider2D` → `TilemapCollider2D(usedByComposite)`**。
反序时 Composite **不注册** Tilemap 形状 → `pathCount = 0` → **单向平台完全没有碰撞体**（Play 实测复现；对 TilemapCollider2D 做一次 `enabled` 开关可救活，但不应依赖）。

### 10.5 碰撞结论补充（M04 实测）

- `ColliderType.Sprite` 对**岩石**同样生成**平顶整格盒**，顶面与单元格顶边逐格一致 —— 5 组平台射线 30+ 采样 **0 miss**。
- 单向平台的承托 / 穿透用 `Physics2D.simulationMode = Script` + `Physics2D.Simulate(dt)` **手动步进**验证（探针刚体需 `CollisionDetectionMode2D.Continuous`）。
- **`TilemapCollider2D.bounds = 0` 在 Edit 模式是正常现象**（§5 已述），M04 再次确认。

### 10.6 验证场景：`Assets/Scenes/Highland_Platform_Test.unity`（M04-5）

由 `Assets/Editor/HighlandPlatformTest.cs` 生成，**144 格用例**（岩石 8 形状 / 草覆岩 / 短中长平台 / 三级石阶 / 单向平台），逐格断言 **144/144 通过**；Play 5 组平台射线 0 miss、单向平台穿透+承托 OK、Hero `grounded = true`。截图：`Assets/Screenshots/M04_rock_shapes_left.png` / `M04_rock_shapes_right.png` / `M04_platforms_stairs.png` / `M04_oneway_platform.png` / `M04_rock_vs_dirt.png`。

### 10.7 已知取舍：跨套语义下"岩石上叠草/泥"

顶面族用 `U2`（上方为空），而**跨套一律判 `NotThis`** → 草/泥压在岩石上时岩石的 `U` 仍判定为空 → **最上一排岩石多出一条顶亮棱**。若某处不能接受，**手动放 `DB_Rock` / `DB_Rock_L` / `DB_Rock_R`**，不要在自动规则里解决（跨套无法自动识别）。详见 `Highland_Platform_Setup.md` §8 P1-A。

---

## 11. RuleTile 使用方式总表（M09-3）

> 本章是**所有 RuleTile 的唯一索引**。规则矩阵细节见 §8–§10 与 `Grass_Rule_Validation.md` / `Dirt_Cliff_Validation.md` / `Highland_Platform_Setup.md` / `Town_Road_Validation.md` / `Desert_Border_Demo_Report.md`。

### 11.1 现有 RuleTile 清单（实测：M09 只读审计读取的序列化值）

| RuleTile 资产 | 规则数 | 变体精灵数 | Random 规则 | 语义覆盖 | 主要使用场景 | Default Sprite |
|---|---|---|---|---|---|---|
| `Assets/Art/Tiles/Ground Rule Tile.asset`（legacy） | 5 | 19 | 0 | 旧版草地 5 形状 | `SampleScene` / `Assets/副本.unity` | `DeepBlue_Dirt` |
| `Assets/Art/Tiles/RT_GrassSurface.asset` | 12 | 14 | 2 | 草面：单格 / 桩顶 / 左右端 / 中段 + 泥土底角 / 底边 / 窄柱 / 左右壁 / 填充 | `GrassRuleTest` / `Highland_Terrain_Test` / `Highland_Platform_Test` | `DB_Dirt` |
| `Assets/Art/Tiles/RT_DirtCliff.asset` | 8 | 9 | 1 | 裸泥：单格 / 底角 / 底边 / 窄柱 / 左右壁 / 填充（**不写 U 约束**） | `Highland_Terrain_Test` / `Highland_Platform_Test` | `DB_Dirt` |
| `Assets/Art/Tiles/RT_RockTerrain.asset` | 15 | 17 | 2 | 岩石：顶面族 / 体块族 / 底收边族 / 1 格高浮空平台 | `Highland_Platform_Test` | `DB_Rock` |
| `Assets/Art/Tiles/RT_DesertSandSurface.asset` | 12 | 14 | 2 | 荒漠沙面（结构照搬 GrassSurface，仅换 Sprite） | `Desert_Border_Demo` | `DR_Cliff` |
| `Assets/Art/Tiles/RT_DesertCliff.asset` | 8 | 9 | 1 | 荒漠崖体（结构照搬 DirtCliff，仅换 Sprite） | `Desert_Border_Demo` | `DR_Cliff` |
| `Assets/Art/Tiles/RT_DesertRock.asset` | 15 | 17 | 2 | 荒漠岩台（结构照搬 RockTerrain，仅换 Sprite） | `Desert_Border_Demo` | `DR_Rock` |
| `Assets/Art/Tiles/RT_TownRoad.asset` | 20 | 22 | 2 | 石板路：中心 / 端点 / 四外角 / 四内角 / T 口 / 十字口 / 死胡同 | `Town_Road_Test` / `Town_Demo` | `TR_Cross` |
| `Assets/Art/Tiles/RT_TownGround.asset` | 12 | 14 | 2 | 城镇地面（结构照搬 GrassSurface） | `Town_Road_Test` / `Town_Demo` | `TG_Fill` |

- 全部 RuleTile：`Default Collider Type = Sprite`（平顶整格盒，见 §9.5）。
- 全部规则 `Transform = Fixed`（**不做自动旋转/镜像**；左右向、端点已显式建出，旋转会串味）。
- Random 规则的 `PerlinScale = 0.35`（唯一例外：legacy `Ground Rule Tile` 的 0.527/0.601 为历史值，未参与 Random）。
- 瓦片资源统一在 `Assets/Art/Tiles/TileAssets/<组>/`：`DeepBlue/`(71)、`Desert/`(38)、`Town/`(50)、`Cactus/`(2)、`Plants/`(82)、`Props/`(76)、`Rocks/`(30)、`Trees/`(20)、`Fences/`(18)、`Platforms/`(22)。

### 11.2 使用方式（落地步骤）

1. **选套**：按区域主题选一套（草地 `RT_GrassSurface` / 裸泥 `RT_DirtCliff` / 岩石 `RT_RockTerrain` / 荒漠 `RT_Desert*` / 城镇 `RT_TownGround` + `RT_TownRoad`）。同一 Tilemap **只用一套**；需要两套叠放时（草压泥、路面压地面）**另开一个 Tilemap**。
2. **建 Tilemap**：`Grid cellSize = 1×1`、`TileAnchor = (0.5,0.5,0)`、`TilemapRenderer` Sorting Layer = `Ground`、`Order = 0`（道路等覆盖层可 +1）、GameObject Layer = **8 Ground**、挂 `TilemapCollider2D`。
3. **绘制**：画笔直接刷 RT 资产；邻接由规则自动更新（擦除后同样自动回退），无需手动改边角。
4. **跨套形态**：`RT` 只把**本套实例**判为实心（`Neighbor.This` 为实例相等），跨套一律 `NotThis`。因此：
   - 草压泥：泥套 **禁止写 U 约束**（§9.3）；
   - 岩上叠草/泥：最上一排岩石的顶亮棱无法自动消失 → **手动放 `DB_Rock` / `_L` / `_R`**（§10.7）；
   - 任何需要"跨套识别上下实体"的形态，都用手动 Tile，不扩规则。
5. **单向平台**：组件顺序见 §10.4（`Rigidbody2D → CompositeCollider2D → TilemapCollider2D(usedByComposite) → PlatformEffector2D`）。
6. **验证**：进 Play 用 `OverlapCircle/射线` 验碰撞（Edit 模式 `TilemapCollider2D.bounds = 0` 属正常，§5）；规则选择用逐格断言脚本（参考 `Tools/校验城镇道路规则`）。

### 11.3 新增一套 RuleTile 的固定流程

| 步 | 动作 | 产出 / 校验 |
|---|---|---|
| 1 | 素材：128×128 或 128 整数倍，PPU 128、Point、无 Mipmap、Uncompressed、Center pivot (64,64)；装饰块可底中 (w/2,0) | `Assets/Art/Tiles/<组>/` + `.meta` 实测回读 |
| 2 | 生成 Tile 资产（`colliderType = Sprite`），放 `Assets/Art/Tiles/TileAssets/<组>/` | 幂等构建脚本（参考 `_m04_build_rock_tiles.py`） |
| 3 | 新建 RuleTile：Default Sprite / Default Collider = Sprite | `Assets/Art/Tiles/RT_<名>.asset` |
| 4 | 规则按"特殊 → 通用"顺序添加，全部 `Fixed`；只约束本套 | 规则表写入本文件新章节 + 对应 Validation 文档 |
| 5 | 变体：Random + **2 个**变体 + `PerlinScale 0.35`（≥3 变体实测偏中间索引，禁用） | 变体比例记录在 Validation 文档 |
| 6 | 生成 8 形状回归场景 + 逐格断言（单格/直线/凸台/凹槽/平台边缘/内角/T 口/十字口） | `Assets/Scenes/<名>_Test.unity` + 断言全通过 |
| 7 | 更新本表 §11.1 与顶部索引 | 文档同步 |

- **禁止**：在既有 RT 里"顺手"加另一套的形态；改既有 RuleTile 前必须先在测试场景跑 8 形状回归（非 git 仓库，无回滚）。

