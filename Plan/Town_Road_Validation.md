# M06 · 城镇道路 RuleTile 验证报告（Town_Road_Validation）

**日期** 2026-10-19　|　**模块** M06（W4）　|　**状态** 完成，待验收
**交付物**：`Assets/Art/Tiles/RT_TownRoad.asset`、`Assets/Art/Tiles/RT_TownGround.asset`、`Assets/Scenes/Town_Road_Test.unity`
**关联**：`Plan/场景线开发方案_OKR与TODO.md` M06-1..M06-7；`Plan/Missing_Assets_List.md` P0-5

---

## 0. 拍板前提（2026-10-19，用户已确认）

| # | 决策 | 结论 |
|---|---|---|
| 1 | 石板路素材来源 | **程序化合成**（沿用 M04 `DB_Rock*` 同源管线：DeepBlue 明暗噪声场 + 描边 + 石板拼缝），不走图像生成 |
| 2 | 主色调 | **暖灰砂岩**（与荒漠沙黄衔接） |
| 3 | 产出范围 | **全量**：中心/端点/四外角/四内角/T 口/十字口/死胡同 + 广场/石阶/路沿/排水沟 + `RT_TownGround` + 草地/泥地过渡块 |

**盘点结论（M06-1 前半）**：`Assets/Art/Tiles` 下**无任何**石板路/城镇道路/石墙/房屋源素材（仅 DeepBlue 草泥土岩 + 02–07 装饰图集 + 4 张背景）→ P0-5「新出图」成立，按拍板 1 改为程序化合成。

---

## 1. 产出总览

| 类别 | 数量 | 位置 |
|---|---|---|
| 石板路 PNG（TR_*） | 24 张 | `Assets/Art/Tiles/Town/` |
| 城镇地面 PNG（TG_*） | 23 张 | 同上 |
| 过渡块 PNG（TG_Trans_*） | 2 张 | 同上（含于上） |
| **PNG 合计** | **50 张** | — |
| Tile 资源 | 50 个 | `Assets/Art/Tiles/TileAssets/Town/Tile_*.asset` |
| RuleTile | 2 套 | `RT_TownRoad`（20 规则 / 22 瓦片）、`RT_TownGround`（12 规则） |

生成脚本（可幂等重跑，只覆盖 Town 目录同名文件）：
- `E:\sprite_scripts\_m06_build_town_tiles.py`（瓦片合成）
- `Assets/Editor/TownRoadPaletteSetup.cs`（导入 + Tile + RuleTile，菜单 `Tools/接入城镇道路瓦片集`）
- `Assets/Editor/TownRoadTest.cs`（场景 + 断言 + Play 探针，菜单 `Tools/生成城镇道路测试场景` / `Tools/校验城镇道路规则` / `Tools/校验城镇道路可达性（Play）`）

---

## 2. RT_TownRoad · 石板路规则表（20 规则）

形状语义：`conn` = 4 邻接掩码；**开侧 = 无邻居方向 → 该侧加路沿（暗槽 + 亮沿立沿石）**。

| 优先级 | 瓦片 | 规则（1=This / 2=空或另一套 RuleTile） | 语义 |
|---|---|---|---|
| 1 | `TR_Cross` | `U1 D1 L1 R1` | 十字口（4 通） |
| 2 | `TR_Dead` | `U2 D2 L2 R2` | 死胡同 / 孤立单格 |
| 3 | `TR_E_U` | `U1 D2 L2 R2` | 端点（开口朝上） |
| 4 | `TR_E_D` | `U2 D1 L2 R2` | 端点（朝下） |
| 5 | `TR_E_L` | `U2 D2 L1 R2` | 端点（朝左） |
| 6 | `TR_E_R` | `U2 D2 L2 R1` | 端点（朝右） |
| 7 | `TR_H` / `TR_H2`（随机） | `U2 D2 L1 R1` | 横向直线 |
| 8 | `TR_V` / `TR_V2`（随机） | `U1 D1 L2 R2` | 纵向直线 |
| 9–12 | `TR_I_NW/NE/SE/SW` | `U2 D1 L2 R1 NW1` 等 4 条 | 四内角（相邻双通 + 共同对角**实**） |
| 13–16 | `TR_O_NW/NE/SE/SW` | `U2 D1 L2 R1 NW2` 等 4 条 | 四外角（相邻双通 + 共同对角**空**） |
| 17–20 | `TR_T_U/D/L/R` | `U2 D1 L1 R1` 等 4 条 | T 口（3 通，缺口方向即开口） |

**手动件（Tiles，不参与自动规则）**：`TR_Plaza` / `TR_Plaza_2`（广场，大块石 + 镶边 + 中心菱形）、`TR_Step`（4 级石阶）、`TR_Curb`（立沿石）、`TR_Drain`（格栅明沟）。

## 3. RT_TownGround · 城镇地面规则表（12 规则，结构照搬 RT_GrassSurface）

`TG_Surface_S/T/L/R/C(+C2)`（单格 / 桩顶 / 地面左端 / 右端 / 中段）、
`TG_Fill_BL/BR/B`（平台底角 / 底边）、`TG_Fill_V`（窄柱中段）、`TG_Fill_L/R`（崖壁朝左 / 右）、`TG_Fill(+_2)`（内部填充）。
另有 `TG_Bare_*` 5 张「裸土顶面」备用瓦片（暂未配规则，留作后续）。

## 4. 石板路合成工艺

```
底 = DB_Dirt 环形可平铺亮度场（点噪声小半径模糊 → 读作硬质石面）
  + 错缝拼缝（running bond：2 行 3 行错开，四周环形闭合 → 可自平铺）
  + 每块石板亮度抖动（hash 值 ±0.11，降重复感）
  + 拼缝暗槽（×0.42）+ 石板内侧亮棱（×1.16，倒角）
  → 暖灰砂岩色阶 ramp（7 档：44,40,36 → 214,208,196）
  + 开侧路沿：无邻居方向叠「暗 3px 槽 + 亮 5px 沿 + 9px 回正」
城镇地面 TG_* = DeepBlue 草面/泥土族 → 逐像素亮度映射到「城镇暖灰土」8 档 ramp
```

风格与既有 DeepBlue 套一致（同源亮度场 + 描边 + 统一明暗），符合拍板 D2「只做调色板派生、不另起风格」。

---

## 5. 验证方式与结果

### 5.1 逐格规则断言（Edit 模式）——**198 / 198 通过**

`Town_Road_Test.unity` 内含 189 个道路/地面格子 + 9 个手动件，逐格比对 `Tilemap.GetSprite()` 与「复刻规则表顺序」推出的期望 Sprite：

```
[TownRoadTest] 逐格断言：通过 198 / 失败 0（共 198 格）
---- 规则隔离（跨套一律 NotThis）----
  草面邻居@(1,16) 期望 TR_E_R 实得 TR_E_R  OK(未串联)
  荒漠邻居@(1,11) 期望 TR_O_SW 实得 TR_O_SW  OK(未串联)
  岩石邻居@(10,16) 期望 TR_E_L 实得 TR_E_L  OK(未串联)
---- 手动件（广场/石阶/路沿/排水沟/过渡块）----  （共 9 格，全通过）
---- 道路形状覆盖（22 种）----
  TR_E_R TR_H2 TR_H TR_E_L TR_T_R TR_V2 TR_V TR_E_D TR_O_SW TR_O_SE TR_O_NW
  TR_E_U TR_O_NE TR_I_NW TR_I_NE TR_I_SE TR_I_SW TR_Cross TR_T_U TR_T_D TR_T_L TR_Dead
```

**KR2 口径对齐**：8 种形状（单格/直线/凸台/凹槽/平台边缘/内角/T 口/十字口）在 M06 场景中被 **22 种实际瓦片**完全覆盖（含四向旋转），无缺型。

### 5.2 规则隔离校验（M06-6）——**3 / 3 通过**

在道路格**紧邻**或**压在对角**处放置 `RT_GrassSurface` / `RT_DesertSandSurface` / `RT_RockTerrain` 各 1 格：
- 草面置于道路端点左侧 → 端点仍判「左空」→ 仍为 `TR_E_R`（未变成直线/T 口）
- 荒漠压在外角 SW 对角 → 角仍判「对角空」→ 仍为 `TR_O_SW`（未变成内角 `TR_I_SW`）
- 岩石置于道路端点右侧 → 仍为 `TR_E_L`

→ 证明 **RuleTile 的 `Neighbor.This` 实例引用相等语义生效：另一套 RuleTile 一律判 NotThis**，三套地形互不串联。

### 5.3 Play 模式物理实测——**全绿**

```
---- 1. 顶面点采样（自上向下；Road/Ground 合并碰撞体已按对象名过滤）----
地面主台地顶 x=0  期望 y=4.00  实得 4.000  OK(Ground)
悬空台顶     x=15 期望 y=9.00  实得 9.000  OK(Ground)
窄柱顶       x=20 期望 y=11.00 实得 11.000 OK(Ground)
抬升台地顶   x=19 期望 y=6.00  实得 6.000  OK(Ground)
道路横线顶   x=5  期望 y=17.00 实得 17.000 OK(Road)
十字口顶     x=17 期望 y=18.00 实得 18.000 OK(Road)
---- 2. 无碰撞空洞（自上向下扫描 x=0.05..23.95）----
扫描 96 条  miss=0（最低命中 y=4.000）  OK
---- 3. Hero / 相机 ----
Hero pos=(3.000, 5.039, 0.000) vy=0.000 grounded=True
Camera=(9.771, 7.000, -10.000) ortho=7
```

> 注：本工程 `TilemapCollider2D` 会**合并为整块碰撞体**，不同 Tilemap 会互相遮挡射线 → 探针已按对象名（`Ground` / `Road`）过滤命中。

### 5.4 截图

| 文件 | 内容 |
|---|---|
| `Assets/Screenshots/M06_TownRoad_Overview.png` | 全景：地面台地 + 道路网络 + 手动件 + Hero |
| `Assets/Screenshots/M06_TownRoad_RoadShapes.png` | 路型特写：十字口 / T 口 / 内外角 / 端点 / 直线 / 死胡同 + 路沿与拼缝细节 |

---

## 6. 场景结构（Town_Road_Test.unity）

| 对象 | 内容 |
|---|---|
| `Grid` | cellSize 1×1，Rectangle |
| `Grid/Ground`（层 `Ground`，排序层 `Ground` order 0） | `RT_TownGround`：主台地 x0..15 顶 y=3 + 抬升台地 x16..23 顶 y=5 + 悬空 1 格台 x14..16@y8 + 独立窄柱 x20@y8..10 + 孤立单格 (22,8)；另含 3 格隔离样本（草面/荒漠/岩石） |
| `Grid/Road`（层 `Ground`，排序层 `Ground` order 1） | `RT_TownRoad` 道路网络（y7..17）+ 手动件（广场 2×2 / 石阶 / 路沿 / 排水沟 / 草地·泥地过渡，y=20..21） |
| `Hero` | 自 `TerrainTest.unity` 复制，站主台地顶面；`Main Camera` + `CameraFollowPlayer` |

道路网络整体上移 4 格（y7..17），与地面（y0..5）**完全不重叠**，避免 Play 射线互相遮挡。

---

## 7. 已知问题

1. **道路网络在测试场景中「悬空」摆放**（y7..17 无地面承托）—— 这是为让 6 种路型互不干扰而做的**测试场景取舍**，非资源/规则缺陷；M08 城镇 Demo 中道路将铺在城镇地面上。
2. `TG_Bare_*` 5 张「裸土顶面」瓦片已生成但**暂未配规则**（与 M02 草地一致的处理）；需要「泥地裸顶」时再补规则。
3. 石板路为**程序化合成**，石板尺寸（约 2 行 × 2 列 / 格，错缝）与亮度抖动为固定参数；如需更碎/更整的石板，调 `_m06_build_town_tiles.py` 的 `FAIL_BOND` / `hash01` 幅度即可。

## 8. 未完成事项

- 无阻塞项。M06 全部 TODO（M06-1..M06-7）已完成。

## 9. 与规范的偏差

- 无。PPU=128 / cell 1×1 / Point / 无压缩 / 无 Mipmap / alphaIsTransparency / maxSize 2048 / Center pivot 全部符合 `Plan/Tile_Grid_Convention.md`。
- Tile 资源命名沿用既有 `Tile_<名>.asset` 前缀惯例（与 `TileAssets/Desert` 一致），RuleTile 置于 `Assets/Art/Tiles/` 根（与 `RT_GrassSurface` 等一致）。

---

## 10. 下一项建议任务

**M07 建筑与环境 Prefab**（P1）：建立 `Prefabs/Environment`（≥6）、`Prefabs/Buildings`（≥8）、`Prefabs/Interactables`（≥4），统一 Pivot 底中 / 碰撞 / Sorting Layer，输出 `Building_Module_Guide.md`。
> 依赖 P0-6 / P0-7 建筑与商铺素材 —— 按 D1 由 Agent 生成或程序化合成；先做素材盘点与缺口再开工。
