# 场景系统最终报告（Scene_System_Final_Report）

**模块** M09-6（含 M09-1 / M09-2 / M09-5）　|　**日期** 2026-10-21　|　**状态** 待验收
**审计脚本** `Assets/Editor/SceneSystemAudit.cs`（菜单 `Tools/场景系统统一验收`）
**审计输出** `Temp/SceneSystemAudit.txt`
**配套文档** [`Tile_Grid_Convention.md`](Tile_Grid_Convention.md)（§1–§11）、[`New_Level_Creation_Guide.md`](New_Level_Creation_Guide.md)、[`Building_Module_Guide.md`](Building_Module_Guide.md)

---

## 1. 交付总览

| 类别 | 数量 | 位置 |
|---|---|---|
| 可运行场景（流水线内） | **9** | `Assets/Scenes/` |
| RuleTile | **9**（8 套新 + 1 套 legacy） | `Assets/Art/Tiles/` |
| 瓦片资源（Tile 资产） | **409** | `Assets/Art/Tiles/TileAssets/` |
| Prefab | **39** | `Assets/Prefabs/{Environment,Buildings,Interactables}/` |
| 规范文档 | **4** 份核心 | `Plan/` |
| 验证文档 | 6 份 | `Plan/` |
| 场景截图 | **60** 张（M02–M08） | `Assets/Screenshots/` |

**瓦片分布**：地形 159（DeepBlue 71 / Desert 38 / Town 50）+ 装饰 248（Plants 82 / Props 76 / Rocks 30 / Trees 20 / Fences 18 / Platforms 22 / Cactus 2）+ legacy 2。
**Prefab 分布**：Environment 13 / Buildings 16 / Interactables 10。

---

## 2. 场景清单

| # | 场景 | 用途 | 地形 RuleTile | 状态 |
|---|---|---|---|---|
| 1 | `SampleScene.unity` | 原主场景（样板） | legacy `Ground Rule Tile` | 保留，未改动 |
| 2 | `TerrainTest.unity` | M01 网格基准 | legacy | 保留 |
| 3 | `GrassRuleTest.unity` | M02 草地 8 形状回归 | `RT_GrassSurface` | 保留 |
| 4 | `Highland_Terrain_Test.unity` | M03 草泥衔接 / 裸泥 | `RT_GrassSurface` + `RT_DirtCliff` | 保留 |
| 5 | `Highland_Platform_Test.unity` | M04 岩石 / 单向平台 | `RT_RockTerrain` + `RT_GrassSurface` | 保留 |
| 6 | `Desert_Border_Demo.unity` | **M05 荒漠边境 Demo** | `RT_DesertSandSurface` + `RT_DesertCliff` + `RT_DesertRock` | 可跑 |
| 7 | `Town_Road_Test.unity` | M06 石板路回归 | `RT_TownGround` + `RT_TownRoad` | 保留 |
| 8 | `Town_Prefab_Test.unity` | M07 Prefab 展示/探针 | `RT_TownGround` | 保留 |
| 9 | `Town_Demo.unity` | **M08 城镇 Demo** | `RT_TownGround` + `RT_TownRoad` | 可跑 |

> `Assets/副本.unity` 为 SampleScene 的旧副本（不在流水线内），审计一并覆盖；建议后续由用户确认归档/删除。

---

## 3. M09-1 Grid / Tilemap 规范检查

**结论：9 个流水线场景全部通过（0 失败）。**

审计逐场景实测（`Temp/SceneSystemAudit.txt`）：

| 场景 | Grid cell | Tilemap（实际格 / 唯一 Tile 种） | tileAnchor | 碰撞层 | 结果 |
|---|---|---|---|---|---|
| Desert_Border_Demo | 1×1 / Rectangle | Ground 618 / 3；Decor 17 / 16 | (0.5,0.5) / (0.5,0) | 8 Ground | ✓ |
| GrassRuleTest | 1×1 | Ground 183 / 1 | (0.5,0.5) | 8 Ground | ✓ |
| Highland_Platform_Test | 1×1 | Ground 132 / 2；OneWayPlatform 12 / 3 | (0.5,0.5) | 8 Ground | ✓ |
| Highland_Terrain_Test | 1×1 | Ground 99 / 5 | (0.5,0.5) | 8 Ground | ✓ |
| SampleScene | 1×1 | Tilemap 108 / 1 | (0.5,0.5) | 8 Ground | ✓ |
| TerrainTest | 1×1 | Ground 72 / 1 | (0.5,0.5) | 8 Ground | ✓ |
| **Town_Demo** | 1×1 | Ground 1111 / 1；Road 77 / 3 | (0.5,0.5) | 8 Ground | ✓ |
| Town_Prefab_Test | 1×1 | Ground 387 / 1 | (0.5,0.5) | 8 Ground | ✓ |
| Town_Road_Test | 1×1 | Ground 119 / 1；Road 79 / 8 | (0.5,0.5) | 8 Ground | ✓ |

检查项明细（每个场景都做）：

- `Grid.cellSize = (1,1,0)`、`cellGap = 0`、`layout = Rectangle`；
- `Tilemap.tileAnchor`：有碰撞 = `(0.5,0.5)`；无碰撞装饰层 = `(0.5,0)`；
- `TilemapRenderer` 存在，Sorting Layer 名称在工程排序层表中存在；
- 有 `TilemapCollider2D` 的 Tilemap：GameObject Layer = **8 Ground**、组件 enabled；
- 每格 `HasTile → GetTile != null`（无空瓦片）。

### 3.1 本次修复

- `Town_Demo` 中同区重名实例 **7 个**已改为唯一名（`BLD_CityWall_2/3/4`、`BLD_CityWallTop_2/3/4`、`INT_Lamp_2`）；
- `Assets/Editor/TownDemo.cs` 的 `Place()` 增加 `UniqueName()`（后续重新生成也不会再产生重名），`Z3` 叠放判定改为 `StartsWith("BLD_CityWallTop")`；
- 修改后复跑 M08 布局断言：**20/20 通过**；Play 探针：**8/8 通过**。

---

## 4. M09-2 排序层 / 碰撞 / 像素对齐 / 引用完整性

### 4.1 全局统计

| 检查 | 结果 |
|---|---|
| 场景总数 | 10（9 流水线 + `副本.unity`） |
| 检查项总数 | **348** |
| 失败项 | **0** |
| 告警项 | 4（均为"模块化 Prefab 内部同名"，不影响运行） |
| 排序层链序 | ✓ 11 层顺序正确（含 Default 共 12 层） |

排序层实测链序：`BG_Sky=1 → BG_Cloud=2 → Water=3 → BG_Far=4 → BG_Mid=5 → deco=6 → Ground=7 → Gameplay=8 → WaterUnderMask=9 → WaterSurface=10 → Foreground=11`。

### 4.2 碰撞

- 所有地形 / 路面 Tilemap：`TilemapCollider2D` 存在且 enabled，层 = **Ground (8)**；
- 装饰 Tilemap（`Desert/Decor`）**无碰撞**，符合设计；
- `Town_Demo` Play 实测（改动后复跑）：
  - 地面连续性 x = −3…71：**缺失 0 处**
  - 街道实体障碍：**超高 0 个**
  - 交互触发区：**18/18 检出**
  - Hero：Dynamic、重力 4.5、可站立
- Edit 模式 `TilemapCollider2D.bounds = 0` 属正常现象，不参与失败判定（§5）。

### 4.3 像素对齐

- Grid / Tilemap 位置 × 128 全部为整数；
- 地形 Sprite：PPU = 128、Point 过滤、无 Mipmap、Center pivot（128×128 → 64,64）；
- 装饰 Sprite：pivot 为底中 `(w/2, 0)`；奇数宽度精灵的 pivot 为 `x.5`（中心对齐的必然结果，非错位）；
- 装饰 Tilemap 的 `tileAnchor = (0.5, 0)`，与底中 pivot 配套；
- Prefab 实例位置 × 128 未发现非整数值。

### 4.4 引用完整性

- 丢失脚本：**0**
- 丢失 Prefab 资源：**0**
- `HasTile` 但 `GetTile` 为空：**0**
- Tile 缺 sprite：**0**
- `Hero` 与 `CameraFollowPlayer`：两张 Demo（`Town_Demo` / `Desert_Border_Demo`）均存在；Hero 具备 `Rigidbody2D` + `Collider2D`
- Zone：`Town_Demo` 6 个功能区全部非空、无重名

### 4.5 告警说明（4 项，均为正常现象）

| 告警 | 场景 | 说明 |
|---|---|---|
| `MidScene → 中景` 子物体同名 | `SampleScene` / `副本.unity` | 既有场景的历史结构，按"不改既有场景"保留 |
| `BLD_House_*` 内部 `BLD_*Wall_*` 同名 | `Town_Demo` / `Town_Prefab_Test` | 建筑由同名模块拼装，属模块化正常现象 |

---

## 5. M09-3 RuleTile 使用方式

已写入 [`Tile_Grid_Convention.md` §11](Tile_Grid_Convention.md#11-ruletile-使用方式总表m09-3)，包含：

- **§11.1 现有 RuleTile 清单**：9 套资产的规则数 / 变体数 / Random 规则 / 语义覆盖 / 使用场景 / Default Sprite（M09 通过序列化反射实测）；
- **§11.2 使用方式**：选套、Tilemap 建法、绘制、跨套语义、单向平台、验证；
- **§11.3 新增 RT 固定流程**：素材 → Tile 资产 → RuleTile → 规则 → 变体 → 8 形状回归 → 文档同步。

核心硬规则（三套以上 RT 共用）：

1. 跨套一律 `NotThis`（只约束本套实心格）；
2. 规则全部 `Transform = Fixed`；
3. Random 只用 2 变体 + `PerlinScale 0.35`；
4. `Default Collider = Sprite`（平顶整格盒）。

---

## 6. M09-4 新地图制作流程

已输出 [`New_Level_Creation_Guide.md`](New_Level_Creation_Guide.md)：

- 0–1：五分钟速览 + 硬约束；
- 2–4：场景骨架、地形绘制（含跨套 / 单向平台）、装饰层；
- 5–7：Prefab 摆放（贴地 / 排序 / 碰撞 / 交互三层结构）、Hero 与相机、视差；
- 8–10：统一审计 / 逐格断言 / Play 探针 / 截图，10 条常见坑，12 项交付清单；
- 11：参考实现文件索引。

第三人可按该文档独立产出新地图。

---

## 7. M09-5 未完成事项与后续扩展接口

### 7.1 已预留的扩展接口

| 接口 | 文件 / 内容 | 用途 |
|---|---|---|
| 可破坏岩石 / 洞口 / 藤蔓 | `Assets/Scripts/TerrainFeature.cs`（M04-4） | 战斗线接入地形交互 |
| 单向平台 | `Highland_Platform_Test.unity` 的 `Grid/OneWayPlatform` | 平台跳跃关卡 |
| 交互物 | `Assets/Scripts/TownProp.cs`（`kind` / `promptText` / `interactRadius` / `UnityEvent onInteract`） | NPC / 商人 / 修车 / 升级入口逻辑 |
| 占位件 | `Town_Demo` 的 `Placeholders`（NPC ×4 + 基地升级入口 ×1） | 替换为真实 NPC / 入口 |
| 视差 | `Assets/Scripts/Parallax2D.cs`（`parallaxFactor`） | 新关卡背景 |
| 地面检测 | `Hero/GroundCheck` | 角色控制器 |

### 7.2 未完成（不阻塞 M2 交付）

| # | 项 | 说明 | 建议 |
|---|---|---|---|
| 1 | 构建场景列表 | `EditorBuildSettings` 仅登记 `SampleScene` | 做可执行构建时把 `Town_Demo` / `Desert_Border_Demo` 加入列表 |
| 2 | `Assets/副本.unity` | SampleScene 旧副本，不在流水线 | 由用户确认后归档或删除（本轮未动） |
| 3 | `SampleScene` 迁移 | 仍用 legacy `Ground Rule Tile` | 按"不改既有"约束保留；如需迁移单独开模块 |
| 4 | 真实 NPC / 敌人 / 战斗 | 战斗线负责 | 通过 `TownProp` / `TerrainFeature` 接入 |
| 5 | 城镇昼夜 / 天气 / 音效 | 未在 M 系列范围 | 后续阶段 |
| 6 | `TG_Bare_*` 裸土顶面 | 瓦片已生成，未配规则（`Town_Road_Validation.md` P1） | 需要时按 §11.3 补规则 |
| 7 | 装饰 Tile 半像素 pivot | 奇数宽度精灵的中心对齐结果 | 无需处理；换偶数尺寸素材才会消失 |
| 8 | 组合件内部重名 | 建筑模块同名拼装 | 正常现象；如需脚本查找请用 `GetComponentsInChildren` |

### 7.3 素材缺口

[`Missing_Assets_List.md`](Missing_Assets_List.md)：**P0 共 7 组全部结案**；剩余 P1 3 组（高地废墟/洞穴/桥梁/藤蔓、地形纯视觉变体、未登记图集归类），均不阻塞 M2。

---

## 8. 最终验收清单

| # | 验收项 | 口径 | 结果 |
|---|---|---|---|
| 1 | 两张 Demo 可打开、可跑 | 无 Console 新错误；主路线可通行 | ✅ Town_Demo 8/8、Desert 7 段探针 |
| 2 | 无碰撞漏洞 | Play 逐格射线 | ✅ Town 缺失 0；Desert 全绿 |
| 3 | 无关键引用丢失 | 丢失脚本 / Prefab / Tile sprite | ✅ 0 / 0 / 0 |
| 4 | 4 套 RuleTile 回归 | 32 用例 | ✅ 32/32（草/泥/岩/城镇各 8） |
| 5 | Prefab 体系 | ≥18 个，Pivot/碰撞/排序规范 | ✅ 39 个；M07 断言 449/449、Play 50/50 |
| 6 | 城镇 6 功能区 | 出口/市场/广场/铁匠/修车/基地 | ✅ 6/6，摆放 35 件、交互 18 件 |
| 7 | 规范文档可独立交付 | Tile_Grid_Convention / Building_Module_Guide / New_Level_Creation_Guide | ✅ 3 份齐备（+ 本报告） |
| 8 | 素材缺口 | P0 100% 有可用素材 | ✅ 7/7 结案 |
| 9 | 统一场景审计 | 失败项 0 | ✅ 348 项检查，失败 0，告警 4（已说明） |
| 10 | 排序层 | 11 层链序 | ✅ 顺序正确 |
| 11 | 像素规范 | PPU 128 / Point / 无 Mipmap / pivot / 对齐 | ✅ 全部通过 |
| 12 | 未测试项不写通过 | — | ✅ 仅记录实测项；构建列表等未做项列在 §7.2 |

---

## 9. 结论

- **M09 完成**：两场景（及全部流水线场景）的 Grid / Tilemap / 排序 / 碰撞 / 像素 / 引用完整性通过只读审计，失败 0；
- RuleTile 体系（9 套）与使用方式已索引到 `Tile_Grid_Convention.md` §11；
- 新地图生产流程已形成可独立执行的文档（`New_Level_Creation_Guide.md`）；
- 场景线 M00–M09 全部模块交付完毕，可进入战斗线接入阶段。

> 本轮仅修改 `Assets/Editor/TownDemo.cs`（唯一命名 + 断言放宽）与 `Town_Demo` 的 7 个实例名称；未删除 / 覆盖任何既有资源、场景或 Prefab。
