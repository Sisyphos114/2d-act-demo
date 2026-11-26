# 场景线开发方案 · OKR + 时间规划 + TODO

**版本** V1.0　|　**制定日期** 2026-10-19（周一）　|　**负责人** Agent（场景线）

> **进度（2026-10-21）**：M00 ✅ / M01 ✅ / M02 ✅ / M03 ✅ / M04 ✅ / M05 ✅（`Assets/Scenes/Desert_Border_Demo.unity`，主题＝荒漠边境）/ M06 ✅（`Assets/Scenes/Town_Road_Test.unity`，城镇石板路 RuleTile）/ M07 ✅（39 个建筑与环境 Prefab + `Assets/Scenes/Town_Prefab_Test.unity`）/ M08 ✅（`Assets/Scenes/Town_Demo.unity`，6 功能区城镇 Demo + `Plan/Town_Demo_Report.md`）/ **M09 ✅ 待验收**（统一只读审计 348 项 · 失败 0 + `Plan/Scene_System_Final_Report.md` + `Plan/New_Level_Creation_Guide.md` + `Tile_Grid_Convention.md` §11 RuleTile 总表）。KR2 进度 **32/32 用例**（草面/泥土/岩石/城镇道路各 8）。KR3 进度 **39/18 个 Prefab** ✅。**场景线 M00–M09 全部完成，待最终验收。**

**对齐文档**
- `Plan/场景策划+模块化开发任务书.docx`（M00–M09 模块与验收标准）
- `Plan/2D Act demo.docx`（阶段 A–F 全局闭环）
- `Plan/Phase1.docx`（阶段 A 战斗手感细化）

**分工**
- **战斗线 = 你**（并行推进，敌人/伙伴动画走每日视频生成额度）
- **场景线 = Agent**（设计 + 实现：地形 RuleTile、关卡搭建、Prefab 体系、碰撞与排序、规范文档）
- **交接面**：场景线提供「可跑地形 + 平台 + 正确碰撞/排序」；战斗线提供「跳跃高度/平台间距/敌人占位尺寸」需求；两边在 W1 结束时对齐一次接口。

---

## 0. 落地范围（本次不做）

- 不做玩家移动/攻击/闪避/受击/死亡、敌人 AI、命中与韧性（战斗线）
- 不做随机房间生成、卡牌、NPC 好感、基地经济、载具、首领（后续阶段 B–F）
- 不迁移 PPU、不重做已完成素材、不重写角色控制器
- 场景线只交付：**可跑地形 + 平台 + 碰撞 + 排序 + Prefab 体系 + 可复用规范文档**

---

## 1. O（目标）

> **在 2026-12-06 前，交付两张可正常运行的 Demo —— 高地战斗关卡 + 城镇安全区，并把 RuleTile / Prefab 体系定型为后续区域可直接复用的地图生产模板。**

---

## 2. KR（关键结果，可量化）

| # | 关键结果 | 可量化验收口径 | 对应模块 |
|---|---|---|---|
| KR1 | 两张 Demo 可正常打开并跑通 | Highland_Demo / Town_Demo 均无 Console 新错误；主路线可通行；无碰撞漏洞；无关键引用丢失 | M05 / M08 / M09 |
| KR2 | 4 套 RuleTile 定型并通过回归矩阵 | RT_GrassSurface、RT_DirtCliff、RT_RockTerrain、RT_TownRoad(+RT_TownGround) 各跑 **8 种形状**（单格/直线/凸台/凹槽/平台边缘/内角/T 口/十字口），**32 用例全通过** | M02 / M03 / M04 / M06 |
| KR3 | Prefab 体系成型 | ≥ **18 个**可重复放置 Prefab：Environment 6 / Buildings 8 / Interactables 4；Pivot 统一**底中**、碰撞与 Sorting Layer 全部规范 | M07 |
| KR4 | 规范文档可独立交付 | 3 份文档（Tile_Grid_Convention / Building_Module_Guide / New_Level_Creation_Guide），第三人按文档可独立产出新地图 | M01 / M07 / M09 |
| KR5 | 素材缺口清零或显式登记 | Missing_Assets_List 的 **P0 项 100%** 有可用素材（自产或明确占位），且**不使用风格不一致素材替代** | M00 / 全程 |

**关卡内容硬指标**
- 高地 Demo：主路线 1 条 + 高低差/悬崖 1 处 + 上层跳跃路线 1 条 + 探索点 1 + 战斗区 1 + 撤离点 1
- 城镇 Demo：广场 / 商人区 / 铁匠铺 / 修车棚 / 基地设施区 / 城镇出口 **6 个功能区**齐备

---

## 3. 硬约束（不可偏离）

1. **PPU 保持 128、Grid Cell 1×1、Point 过滤、无压缩、无 Mipmap**；任务书中的 32×32/PPU32 视为「按工程现状偏离」，**不做全项目迁移**。
2. 素材统一走现有管线：Sprite 切片 → Tile 资源生成 → RuleTile 规则（沿用 `Assets/Editor/` 下 `Tools/一键…` 脚本模式）。
3. 每次只执行当前模块，**先盘点、后计划、再实施**；涉及角色控制器、场景引用、PPU 的风险点先停下汇报。
4. 缺素材**先登记入 Missing_Assets_List**，不得用风格不一致的素材顶上。
5. 每个模块交付前必须验证：场景可打开、Collider 无洞、Console 无新错误、角色可跑/跳/落地。
6. 「未测试」不得写成「测试通过」。

---

## 4. 七周时间规划（周视图）

| 周 | 日期 | 模块 | 交付物 | 验收 |
|---|---|---|---|---|
| W1 | 10/19–10/25 | **M00 + M01 + M02** | Scene_Asset_Audit / Existing_Scene_Structure / Missing_Assets_List / Tile_Grid_Convention / RT_GrassSurface 补全 / TerrainTest 场景 | 盘点无遗漏；规范落地；草地 8 形状回归通过 |
| W2 | 10/26–11/01 | **M03 + M04** | RT_DirtCliff / RT_RockTerrain / Highland_Platform_Setup.md / Dirt_Cliff_Validation.md | 草泥衔接无透明缺口；岩石边缘可拼接；单向平台可用 |
| W3 | 11/02–11/08 | **M05**（主题＝**荒漠边境**） | **Desert_Border_Demo.unity** + Demo 报告 | 主路线/高低差/上层路线/探索点/战斗区/撤离点齐备且可跑 |
| W4 | 11/09–11/15 | **M06** | RT_TownRoad / RT_TownGround / Town_Road_Test / Town_Road_Validation.md | 横/纵/L/T/十字路全部正确；与草地岩石不串规则 |
| W5 | 11/16–11/22 | **M07** | Prefabs/Environment、Prefabs/Buildings、Prefabs/Interactables + Building_Module_Guide.md | ≥18 个 Prefab 可重复放置；Pivot/碰撞/排序稳定 |
| W6 | 11/23–11/29 | **M08** | **Town_Demo.unity** + Town_Demo_Report.md | 6 功能区齐备；城内可移动；建筑前后遮挡正确 |
| W7 | 11/30–12/06 | **M09 + 总验收** | Scene_System_Final_Report.md / New_Level_Creation_Guide.md | 两 Demo 均可运行；新增地图可按同一规范生产 |

**里程碑**：**11/29 达成「两张 Demo 可跑」**；**12/06 达成 M2 全量（含体系定型与文档）**。

> 说明：W4–W6 的 M07/M08 受**建筑素材**供给制约；若素材提前就绪，可将 W5/W6 内容前压，最早 11/22 完成两张 Demo。

---

## 5. 第 1 周逐日 TODO

| 日 | 日期 | 任务 | 产出 |
|---|---|---|---|
| D1 | 10/19 一 | M00-1：盘点目录/场景/Grid/Tilemap/RuleTile/PPU/过滤/压缩/碰撞/Sorting Layer | 盘点原始数据 |
| D2 | 10/20 二 | M00-2：素材盘点（草地/泥土/岩石/石墙/桥梁/树木/背景）+ 缺口清单分级 | Scene_Asset_Audit.md、Existing_Scene_Structure.md、Missing_Assets_List.md |
| D3 | 10/21 三 | M01：新建 TerrainTest 场景（最小 Grid+Tilemap+Collider），校验 PPU/Cell/Anchor/接缝，用 Hero 跑跳 | TerrainTest.unity、Tile_Grid_Convention.md + 截图 |
| D4 | 10/22 四 | M02-1：草地缺口素材生成（内角/端点/底边，**Agent 出图**）+ 切片 + 建 Tile 资源 | 新 Sprite 切片 + Tile 资源 |
| D5 | 10/23 五 | M02-2：RT_GrassSurface 规则扩全（中心/端点/外角/内角/底边） | 更新后的 RuleTile |
| D6 | 10/24 六 | M02-3：8 形状回归矩阵测试 + 重复绘制/擦除邻接校验 | Grass_Rule_Validation.md |
| D7 | 10/25 日 | 周报 + 与战斗线对齐接口 + W2 计划确认 | 周报 |

---

## 6. TODO 全量清单（勾选）

### M00 工程检查与资源盘点（P0）
- [x] M00-1 查找现有 Grid / Tilemap / 场景结构
- [x] M00-2 统计现有 RuleTile 类型与使用位置
- [x] M00-3 检查 Tile Sprite 尺寸 / PPU / 过滤 / 压缩
- [x] M00-4 检查碰撞组件 / Sorting Layer / 场景引用
- [x] M00-5 盘点地形与环境素材（草地/泥土/岩石/石墙/桥梁/树木/背景/装饰）
- [x] M00-6 登记缺失资源与不一致项（分级 P0/P1）
- [x] M00-7 输出 3 份审计报告
- [x] M00-8 标注现有设置与目标规范的差异（含 32×32 vs 128 决策记录）

### M01 格子规范与测试场景（P0）
- [x] M01-1 建立 TerrainTest 最小 Grid + Tilemap + TilemapCollider2D
- [x] M01-2 验证 Tile 尺寸 / PPU / Cell Size / Anchor
- [x] M01-3 验证像素过滤与相邻 Tile 接缝
- [x] M01-4 用现有角色验证地面高度与碰撞
- [x] M01-5 输出 Tile_Grid_Convention.md + 测试截图与问题清单

### M02 草地 RuleTile（P0）
- [x] M02-1 盘点草地 Sprite 完整性，登记缺口
- [x] M02-2 补产缺口素材（内角 ×2、左右端点、底边/过渡）→ 切片 → Tile 资源
- [x] M02-3 扩展 RT_GrassSurface：中心 / 左右端点 / 左上右上外角 / 左右内角 / 底边
- [x] M02-4 8 形状回归矩阵测试（单格/直线/凸台/凹槽/平台边缘/内角/T 口/十字口）
- [x] M02-5 重复绘制与擦除后邻接更新校验
- [x] M02-6 输出 Grass_Rule_Validation.md

### M03 泥土与悬崖 RuleTile（P0）
- [x] M03-1 建立/修复 RT_DirtCliff（现 Ground Rule Tile 升级为独立 RT）
- [x] M03-2 配置泥土填充 / 左右侧边 / 底边 / 底角
- [x] M03-3 草顶与泥土断面衔接测试（无透明缺口）
- [x] M03-4 平台碰撞与视觉边缘一致性校验
- [x] M03-5 特殊边角改用独立 Tile（不硬塞进自动规则）
- [x] M03-6 输出 Dirt_Cliff_Validation.md + Highland_Terrain_Test

### M04 岩石与特殊平台（P1）
- [x] M04-1 建立 RT_RockTerrain（中心/边缘/内外角/顶边/底收边）→ 17 张合成瓦片 + 15 条规则
- [x] M04-2 短/中/长平台与石阶摆放方案 → 2×2 / 5×2 / 10×3 / 三级石阶
- [x] M04-3 区分普通地形 / 单向平台（Platform Effector 2D）/ 特殊可交互地形
- [x] M04-4 预留可破坏岩石、洞口、藤蔓接口 → `Assets/Scripts/TerrainFeature.cs`
- [x] M04-5 输出 Highland_Platform_Setup.md + 岩石平台测试场景（144 格断言全通过）

### M05 荒漠边境 Demo（P0，主题＝荒漠边境 · D3 已拍板）
- [x] M05-1 用已验证 RuleTile 铺设主地形（沙面 + 崖体）
- [x] M05-2 设置高低差台地（抬升 2 格）与左右悬崖
- [x] M05-3 设置上层跳跃路线（4 段浮空岩台）并验证可达性
- [x] M05-4 放置枯木 / 废墟道具 / 干植被 / 仙人掌等环境资源
- [x] M05-5 配置探索点 / 战斗区 / 撤离点 / 敌人 / 物资占位（不写战斗逻辑）
- [x] M05-6 用现有角色跑跳落地测试（逐格规则断言 45/45 + Play 物理探针 7 段全绿）
- [x] M05-7 输出 **Desert_Border_Demo.unity** + Desert_Border_Demo_Report.md + 6 张截图

### M06 城镇道路 RuleTile（P1）
- [x] M06-1 石板路素材盘点/产出 → 切片 → Tile 资源（50 张程序化合成）
- [x] M06-2 建立 RT_TownRoad（中心/端点/四外角/四内角/T 口/十字口/死胡同，20 规则）
- [x] M06-3 建立 RT_TownGround（道路之外地面，12 规则）
- [x] M06-4 配置石板路 ↔ 泥地过渡块（TG_Trans_Grass / TG_Trans_Dirt + 广场/石阶/路沿/排水沟）
- [x] M06-5 路型连接测试（横/纵/L/T/十字/广场，逐格 198/198 + Play 全绿）
- [x] M06-6 规则隔离校验（不错误连到草地/荒漠/岩石，3/3 通过）
- [x] M06-7 输出 Town_Road_Test + Town_Road_Validation.md

### M07 建筑与环境 Prefab（P1）
- [x] M07-1 盘点现有房屋/石墙/树木/桥梁/环境物件（复用 02_Rocks/03_Trees/06_Platforms/07_DecorativeProps 已切帧，无需新出图）
- [x] M07-2 建立 Prefabs/Environment（13 个：树木×4/松/树桩/岩石×3/栅栏/矮墙/梯/桥×2，≥6 ✅）
- [x] M07-3 建立 Prefabs/Buildings（16 个 = 13 模块 + 3 组装整屋，≥8 ✅；程序化合成 128 整数倍 PNG）
- [x] M07-4 建立 Prefabs/Interactables（10 个：摊位/铁匠铺/修车/告示牌/路灯/木桶/木箱/水井/喷泉/帐篷，≥4 ✅）
- [x] M07-5 规范 Pivot（底中）/ 地面占位 / 碰撞（BoxCollider2D@Layer8 Ground）/ Sorting Layer（deco + 序 0/10/20）
- [x] M07-6 交互逻辑与美术外观分离（预留接口）→ `Assets/Scripts/TownProp.cs`（TownProp + Art + InteractZone 三层结构）
- [x] M07-7 输出 Building_Module_Guide.md

> M07 验收数据：Prefab **39 个**（Environment 13 / Buildings 16 / Interactables 10）；Edit 规范断言 **449/449**（1 项告警＝`ENV_Ladder` 按设计无碰撞）；Play 物理探针 **50/50**；测试场景 `Assets/Scenes/Town_Prefab_Test.unity`；带地台截图 3 张（`M07_env_band-2` / `M07_bld_band-1` / `M07_int_band-1`）。

### M08 城镇 Demo（P1）
- [x] M08-1 用 RuleTile 绘制道路与广场
- [x] M08-2 手动搭建城门、房屋与主要建筑
- [x] M08-3 放置 NPC / 商人 / 修车点 / 基地升级入口占位
- [x] M08-4 配置交互对象 Collider / Trigger
- [x] M08-5 建筑前后移动排序检查（树冠/建筑前景遮挡角色）
- [x] M08-6 输出 Town_Demo.unity + Town_Demo_Report.md + 布局截图

> M08 验收数据：场景 `Assets/Scenes/Town_Demo.unity`；6 功能区齐备；摆放 Prefab **35 件**（背景立面 27 / 保留实体碰撞的小障碍 8）；交互件 **18 个**（TownProp + InteractZone 触发区）；Edit 布局断言 **20/20**；Play 可通行探针 **8/8**（地面连续缺失 0、超高障碍 0、触发区 18/18、Hero 物理正常）；截图 7 张（`M08_town_overview` + `M08_zone_{exit,market,plaza,blacksmith,repair,base}`）。

### M09 统一验收与场景扩展规范（P1）
- [x] M09-1 两场景 Grid / Tilemap 规范检查
- [x] M09-2 Sorting Layer / 碰撞 / 像素对齐 / 引用完整性检查
- [x] M09-3 记录 RuleTile 使用方式
- [x] M09-4 输出 New_Level_Creation_Guide.md（新地图制作流程）
- [x] M09-5 整理未完成事项与后续扩展接口
- [x] M09-6 输出 Scene_System_Final_Report.md + 最终验收清单

> M09 验收数据：只读审计脚本 `Assets/Editor/SceneSystemAudit.cs`（菜单 `Tools/场景系统统一验收`，输出 `Temp/SceneSystemAudit.txt`）；覆盖 **10 个场景 / 348 项检查 / 失败 0 / 告警 4**（告警＝既有场景 `MidScene→中景` 重名、建筑模块内部同名，均为正常现象）；排序层 11 层链序通过；Tile 的 PPU 128 / Point / 无 Mipmap / pivot / 像素对齐全部通过；引用完整性（丢失脚本 0 / 丢失 Prefab 0 / 空瓦片 0）。修复：Town_Demo 同区 7 个重名实例改为唯一名（复跑 M08 断言 **20/20**、Play 探针 **8/8**）。新增 `Plan/New_Level_Creation_Guide.md`、`Plan/Scene_System_Final_Report.md`、`Tile_Grid_Convention.md` §11 RuleTile 总表。

### M09-A 城镇 Demo 训练场扩展（只新增，2026-10-23）
- [x] M09-A1 确认 Unity MCP 可用 + 复刻角色实际参数（走 7 / 跑 11 / 蓄力跳 3.4 + 二段 2.29 / 长滑铲 10.2u）
- [x] M09-A2 地面延伸 x 87–133（507 格）+ 岩台 Tilemap 5 级（顶 2/3/4/6/7）
- [x] M09-A3 深沟 x 114–118（深 2u）+ 跑动滑铲区（拱门视觉件）+ 攻击靶场（3 个训练木桩）
- [x] M09-A4 Edit 布局断言 L1–L11 **37/37**、Play 探针 P1–P7 **10/10**、M08 回归 20/20 + 8/8
- [x] M09-A5 深沟背板 `Grid/TrainingBackdrop`（10 格，无碰撞，Ground/−1，调暗）修复「坑内看穿天空」
- [x] M09-A6 5 个分区截图 + `Plan/Town_Demo_Report.md` §9 训练场说明

> M09-A 约束：本轮**只做新增**，未删改任何既有 Tile / Prefab / Zone / Hero / 相机；生成器与补背板均带幂等护栏（已存在即中止）。滑铲不缩碰撞体 → 拱门只做视觉引导。


---

## 7. 素材缺口清单（初版，W1 D2 定稿）

**P0（阻塞模块）**
| 素材 | 用途 | 阻塞 |
|---|---|---|
| 草地内角 ×2、左右端点、底边/过渡 | RT_GrassSurface 完整 | M02 |
| 泥土底边 / 底角 | RT_DirtCliff 完整 | M03 |
| 岩石崖壁素材（边缘/内外角/顶边/底收边） | RT_RockTerrain | M04 |
| 城镇石板路整套（中心/端点/四外角/四内角/T/十字/死胡同/广场/过渡/石阶/路沿/排水沟） | RT_TownRoad | M06 |
| 建筑模块（石墙/木墙/墙角/门窗/屋檐/屋顶/地基/台阶/城门城墙） | Prefabs/Buildings | M07 / M08 |
| 商铺道具（摊位/铁匠铺/修车棚/告示牌/路灯/木桶/箱/水井） | Prefabs/Interactables | M07 / M08 |

**P1（不阻塞但有则更好）**
| 素材 | 用途 |
|---|---|
| 高地环境（废墟/洞穴口/桥梁/藤蔓） | M05 丰富度 |
| 泥土裂纹/石块等纯视觉变体 | 地形重复感 |

> 战斗线负责的素材（敌人/精英/首领/NPC 动画）不在此清单内。

---

## 8. 依赖与风险

| # | 风险 | 影响 | 对策 |
|---|---|---|---|
| R1 | 素材供给是硬瓶颈 | M02/M04/M06/M07 可能停摆 | W1 先出缺口清单；素材与代码并行产出；缺则占位并登记 |
| R2 | 风格一致性 | ~~后期大面积返工~~ | ✅ 已拍板沿用 DeepBlue 扩全；出图固定风格提示词 + 统一调色板，荒漠/城镇只做**调色板派生** |
| R3 | 关卡主题不一致（场景书写高地/城镇，Demo 写荒漠） | 内容重复建设 | W1 内拍板：地形系统做工具，内容按主题换调色板/Tile，不做第二套规则体系 |
| R4 | 与战斗线的地形接口未对齐 | Demo 平台高度不适配跳跃 | W1 周末固定一次接口对齐（跳跃高度/平台间距/敌人占位） |
| R5 | 直接改场景 YAML 的风险 | 引用丢失/组件被剥 | 优先用批量构建器脚本（Tools 一键）或 Unity MCP 直控；改前备份 |
| R6 | 你同时在忙战斗线，验收被挤压 | 周期拉长 | 每周日固定验收节奏；模块交付即停等确认 |

---

## 9. 单模块汇报模板（对齐任务书阶段 E）

```text
任务编号：
任务状态：完成 / 部分完成 / 阻塞

1. 本次完成的内容
2. 新增的文件
3. 修改的文件
4. 复用的现有资源
5. 验证方式与结果
6. 已知问题
7. 未完成事项
8. 下一项建议任务
```

---

## 10. 待你拍板的决策

| # | 决策 | 结论（2026-10-19 已拍板） |
|---|---|---|
| D1 | 场景线缺的素材由谁产出 | ✅ **由 Agent 图像生成 + 自动切片**；你负责验收 |
| D2 | 地形美术基准 | ✅ **沿用现有 DeepBlue 套扩全**（零返工）；荒漠/城镇靠**派生调色板**出图，不另起风格 |
| D3 | 首张战斗关卡主题 | ✅ **荒漠边境**（复用高地地形系统换调色板；与战斗线「荒漠重甲掠夺者」一致） |
| D4 | 是否启用 Unity MCP 直控工程 | ✅ **可用，启用**（2026-10-19 复核：Stdio / 端口 6400 / Session Active / Client=Trae Configured；`get_loaded_scenes` 返回 `SampleScene`）。**优先用 MCP 建场景/Tilemap/Prefab**，`Tools 一键脚本` 保留作幂等与批量构建。首次探测的 `No Unity Editor instances found` 属**瞬态**（编辑器侧 Session 未就绪），需重试后再判定 |
