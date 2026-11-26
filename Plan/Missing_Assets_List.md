# M00 · 缺失素材清单（Missing_Assets_List）

**日期** 2026-10-19　|　**模块** M00-6　|　**状态** 初版（P0/P1 分级）

**口径**：
- **P0 = 阻塞模块**，无它则该模块无法完成验收。
- **P1 = 不阻塞**，有则提升丰富度。
- 产出方式（已拍板 D1）：**由 Agent 图像生成 + 自动切片**，用户仅验收。
- 风格基准（已拍板 D2）：**沿用现有 DeepBlue 调色板扩全**；荒漠/城镇只做**调色板派生**，不另起风格。
- 战斗线素材（敌人/精英/首领/NPC 动画）**不在本清单**。

---

## 1. P0 — 阻塞模块

| # | 素材 | 用途 | 阻塞模块 | 产出方式 |
|---|---|---|---|---|
| P0-1 | 草地规则补件：**左端点 / 右端点 / 底边 / 内角×2 / 单格孤立** | RT_GrassSurface 覆盖 8 形状 | **M02** | DeepBlue 草面派生 + 切片 |
| P0-2 | 泥土补件：**底边 / 底角（左/右）** | RT_DirtCliff 断面无透明缺口 | **M03** | DeepBlue 泥土派生 |
| P0-3 | 岩石崖壁套：**中心 / 左右边缘 / 内外角 / 顶边 / 底收边** | RT_RockTerrain | ~~M04~~ | ✅ **已解决（M04）**：`02_Rocks` 是松散拼贴装饰块（带树叶/描边、非 128 网格），**不可切** → 改为**程序化合成 17 张** `DB_Rock*`（DeepBlue 泥土噪声亮度场 → 中间调暖灰岩 ramp） |
| P0-4 | **荒漠地形调色板全套**（沙面/沙台/岩台/枯木/仙人掌/小镇外圈） | `Desert_Border_Demo` 主题地形 | ~~M05~~ | ✅ **已解决（M05）**：DeepBlue 体系**调色板派生**（沙黄/赭石/枯植被）—— 地形 38 张瓦片 + 3 套 RuleTile（`RT_DesertSandSurface/Cliff/Rock`）；装饰 4 张图集派生 + 仙人掌新出（106 个装饰 Tile）；背景 4 层派生。详见 `Plan/Desert_Border_Demo_Report.md` |
| P0-5 | 城镇石板路整套：**中心 / 端点 / 四外角 / 四内角 / T 口 / 十字口 / 死胡同 / 广场 / 石阶 / 路沿 / 排水沟 / 草地过渡块** | RT_TownRoad / RT_TownGround | ~~M06~~ | ✅ **已解决（M06）**：**程序化合成 50 张**（沿用 M04 `DB_Rock*` 同源管线：DeepBlue 亮度场 + 描边 + 石板错缝），暖灰砂岩主色；`RT_TownRoad`（20 规则/22 瓦片）+ `RT_TownGround`（12 规则）；逐格断言 198/198 + 隔离 3/3 + Play 全绿。详见 `Plan/Town_Road_Validation.md` |
| P0-6 | 建筑模块：**石墙 / 木墙 / 墙角 / 门窗 / 屋檐 / 屋顶 / 地基 / 台阶 / 城门 / 城墙** | Prefabs/Buildings（≥8） | ~~M07 / M08~~ | ✅ **已解决（M07）**：**程序化合成 13 张 PNG**（`Assets/Art/Buildings/`，128 整数倍尺寸/底中 Pivot；沿用 M06 同源管线：DeepBlue 亮度场 + 暖灰砂岩/木料/赭红瓦 ramp + 环形闭合错缝砌块 + 近黑描边）→ 13 个可拼接模块 + **3 栋组装整屋**（`BLD_House_Small` / `BLD_House_Stone` / `BLD_TownTower`）。详见 `Plan/Building_Module_Guide.md` |
| P0-7 | 商铺与设施道具：**摊位 / 铁匠铺 / 修车棚 / 告示牌 / 路灯 / 木桶 / 木箱 / 水井** | Prefabs/Interactables（≥4） | ~~M07 / M08~~ | ✅ **已解决（M07）**：水井/木桶**程序化合成**（`Assets/Art/Interactables/`）；摊位/铁匠铺/修车/告示牌/路灯/木箱/喷泉/帐篷**复用** `07_DecorativeProps` 已切帧 → 共 **10 个** Interactable Prefab（含 `TownProp` 交互接口 + `InteractZone` 触发区）。详见 `Plan/Building_Module_Guide.md` |

---

## 2. P1 — 非阻塞

| # | 素材 | 用途 |
|---|---|---|
| P1-1 | 高地环境：废墟残垣 / 洞穴口 / 桥梁 / 藤蔓 | M05 丰富度与探索点 |
| P1-2 | 地形纯视觉变体：泥土裂纹 / 石块 / 草丛点缀 | 降低地形重复感 |
| P1-3 | 装饰件补全：`ChatGPT Image …` 两个未登记图集的重新归类/命名 | 资产台账整洁 |

---

## 3. 复用的既有资产（无需新做）

| 类别 | 数量 | 说明 |
|---|---|---|
| 草面 / 草地拼块 | 33 + 34 | 见 `Scene_Asset_Audit.md` §2 |
| 泥土/崖壁套（DeepBlue） | 5 | Dirt + 2 边 + 2 角 |
| 装饰（岩石/树/植被/栅栏/平台/道具） | 144 | 已切片。**M05 ✅**：已生成 `TileAssets/Desert/{Rocks,Trees,Plants,Props,Cactus}`（荒漠派生 + 仙人掌）。基础版 `TileAssets/{Rocks,Trees,Plants,Platforms,Fences,Props}`（DeepBlue 原色）**仍缺** → **M07 摆装饰前需跑一次 `Tools/生成全部Tile资源`** |
| 四层视差背景 | 4 | Sky/Cloud/FarMountain/MidScene |
| 水系统 | 4 | Base/Flow/Grass/Highlight |

---

## 4. 缺口统计

| 分级 | 条目 | 阻塞模块 |
|---|---|---|
| P0 | 7 组（**P0-1 / P0-2 / P0-3 / P0-4 / P0-5 / P0-6 / P0-7 均已结案**） | — |
| P1 | 3 组 | M05（丰富度已用派生道具部分覆盖）/ M07 |

> **素材是硬瓶颈（风险 R1）**。W1 起按 M02 → M06 顺序「边出图边切片边验证」，缺件先登记不占位，避免撞车。
