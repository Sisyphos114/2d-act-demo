# Desert_Border_Demo 交付报告（M05 / W3）

> 主题：**荒漠边境**（D3 已拍板，与战斗线「荒漠重甲掠夺者」一致）
> 交付日：2026-10-19　｜　状态：**完成，待验收**
> 场景：`Assets/Scenes/Desert_Border_Demo.unity`
> 本报告对应的 TODO：M05-1 ~ M05-7（其中 TODO 原写 M05-7 交付物为 `Highland_Demo`，实际交付以 `Desert_Border_Demo` 为准，见文末更正说明）

---

## 1. 本次完成的内容

| 编号 | 内容 | 状态 |
|---|---|---|
| M05-1 | 用已验证 RuleTile 铺设主地形（沙面 + 崖体） | ✅ |
| M05-2 | 设置高低差台地与左右悬崖 | ✅ |
| M05-3 | 设置上层跳跃路线（4 段浮空岩台）并实测可达性 | ✅ |
| M05-4 | 放置荒漠装饰（枯木 / 废墟道具 / 干植被 / 仙人掌） | ✅ |
| M05-5 | 配置探索点 / 战斗区 / 撤离点 / 敌人 / 物资占位（不写战斗逻辑） | ✅ |
| M05-6 | 用现有角色跑跳落地实测（射线 / 无空洞 / 跳跃可达 / 视差 / 占位） | ✅ |
| M05-7 | 输出 `Desert_Border_Demo.unity` + 本报告 + 6 张验收截图 | ✅ |

---

## 2. 新增的文件

### 2.1 场景
- `Assets/Scenes/Desert_Border_Demo.unity`

### 2.2 Editor 构建 / 校验脚本（`Tools` 菜单，幂等）
- `Assets/Editor/DesertPaletteSetup.cs` — 地形调色板接入（38 张地形瓦片 + 3 套 RuleTile）
- `Assets/Editor/DesertDecorSetup.cs` — 荒漠装饰 + 视差背景素材接入（图集 .meta 复制保切片矩形 + 仙人掌单图导入 + 装饰 Tile 生成）
- `Assets/Editor/DesertBorderDemo.cs` — 场景生成 / 逐格规则选择断言 / Play 模式物理探针
  - `Tools/生成荒漠边境Demo场景`
  - `Tools/校验荒漠边境规则选择`
  - `Tools/校验荒漠边境可达性（Play）`

### 2.3 美术资源
- **RuleTile**：`Assets/Art/Tiles/RT_DesertSandSurface.asset`（12 规则）、`RT_DesertCliff.asset`（8 规则）、`RT_DesertRock.asset`（15 规则）
- **地形瓦片**：`Assets/Art/Tiles/TileAssets/Desert/`（38 张）
- **装饰 Tile**：`Assets/Art/Tiles/TileAssets/Desert/{Rocks,Trees,Plants,Props,Cactus}/`
  （Rocks 15 / Trees 10 / Plants 41 / Props 38 / Cactus 2，共 106 个 Tile）
- **装饰图集**：`Assets/Art/Decor/Desert/{02_Rocks,03_Trees,04_Plants,07_DecorativeProps}.png`（派生）+ `cactus_00.png` / `cactus_01.png`（新出，1×2 格）
- **视差背景**：`Assets/Art/Environment/Desert/{Sky,Cloud,FarMountain,MidScene}.png`（派生）

### 2.4 截图
`Assets/Screenshots/`
- `M05_01_start.png` — 起始区
- `M05_02_plateau.png` — 高低差台地
- `M05_03_upper.png` — 上层跳跃路线
- `M05_04_explore.png` — 探索点
- `M05_05_combat.png` — 战斗区
- `M05_06_extract.png` — 撤离点

---

## 3. 修改的文件

| 文件 | 修改内容 |
|---|---|
| `Assets/Art/Tiles/02_Rocks.png` 等 4 张源图集 | **未改动源图**；派生结果写入 `Assets/Art/Decor/Desert/`（同名新文件） |
| `Assets/Art/Environment/{Sky,Cloud,FarMountain,MidScene}.png` | **未改动源图**；派生结果写入 `Assets/Art/Environment/Desert/` |
| `Plan/场景线开发方案_OKR与TODO.md` | 勾选 M05-1 ~ M05-7；更正 M05-7 交付物名 |
| `Plan/Missing_Assets_List.md` | **P0-4（荒漠地形调色板全套）结案** |

> 说明：派生脚本位于工程外 `E:\sprite_scripts\_m05_derive_bg.py` / `_m05_derive_decor.py`，为一次性工具，不纳入工程资产。

---

## 4. 复用的现有资源

- **RuleTile 规则表**：照搬 DeepBlue 已定型的草面 / 泥土 / 岩石三套规则（含邻居约束与 `Neighbor.This` 语义），**仅替换 Sprite**，规则体系零改动 —— 对齐 D2「沿用 DeepBlue 套扩全」。注意：另一套 RuleTile 一律判 `NotThis`，故 `RT_DesertCliff` 不写上方（U）约束。
- **源素材**：`Assets/Art/Tiles/{02_Rocks,03_Trees,04_Plants,07_DecorativeProps}.png`（4 张图集）、`Assets/Art/Environment/{Sky,Cloud,FarMountain,MidScene}.png`（4 张背景）
- **脚本**：`Assets/Scripts/CameraFollowPlayer.cs`（`smoothSpeed=0.08`，Start 锁 Y）、`Assets/Scripts/Parallax2D.cs`
- **角色**：Hero 从 `Assets/Scenes/TerrainTest.unity` 附加打开复制（源场景未改动）
- **工程规范**：`Plan/Tile_Grid_Convention.md`（PPU=128 / Grid 1×1 / Point / 无压缩 / 无 Mipmap）

---

## 5. 场景结构

### 5.1 地形（全部用已验证 RuleTile 铺设）

| 区段 | x 范围 | 沙面顶面世界 y | 崖体 |
|---|---|---|---|
| 主路线·左段 | −8 .. 12 | 1.0 | y −6 .. −1 |
| 高低差台地 | 13 .. 20 | 3.0（抬升 2 格） | y −6 .. 1 |
| 主路线·右段 | 21 .. 74 | 1.0 | y −6 .. −1 |

- **上层跳跃路线（M05-3）**：4 段 1 格厚浮空岩台
  `{22,24,2}`→顶面 3.0　`{27,29,4}`→5.0　`{32,34,4}`→5.0　`{37,42,6}`→7.0
- **战斗区掩体（M05-5）**：2 处岩台 `{46,48,2}`、`{57,59,2}`

### 5.2 装饰（17 处，地表顶面行 +1 单元格，底中 pivot）

枯木 / 废墟道具 / 干植被（4 张图集派生）+ 仙人掌（新出）×2，分布于 −7 / −4 / −1 / 3 / 7 / 11 / 13 / 16 / 19 / 39 / 50 / 55 / 61 / 63 / 67 / 70 / 73。

### 5.3 视差背景（自建 4 层，程序化定位）

| 层 | Sorting Layer | Order | 视差因子 | 说明 |
|---|---|---|---|---|
| Sky | BG_Sky | −3 | 0.99 | 荒漠天空 |
| Cloud | BG_Cloud | −2 | 0.95 | 云 |
| FarMountain | BG_Far | −1 | 0.90 | 远山 |
| MidScene | BG_Mid | 0 | 0.80 | 边境城镇天际线 |

定位依据：相机 orthographic size 5、16:9 半宽 9、地面顶面世界 y = 1 → 相机 Y 恒 4；相机 X ∈ [−6, 78]；覆盖条件 `a ≤ 6f − 15` 且 `a + W ≥ 87 − 78f`，两侧各留 2 格余量。

### 5.4 占位标记（8 个，`ZoneMarkers` 下，SpriteRenderer + BoxCollider2D isTrigger，sortingLayer `Gameplay` order −10）

| 标记 | 位置 | 尺寸 | 颜色 |
|---|---|---|---|
| 战斗区_A | (55, 3) | 18×5 | 红 0.18 |
| 探索点_A | (40, 7.6) | 3×1.5 | 黄 0.55 |
| 撤离点_A | (70, 3) | 5×4 | 绿 0.35 |
| 敌人占位_A/B/C | (48 / 55 / 62, 2) | 1×2 | 红 0.75 |
| 物资占位_A/B | (52 / 58, 1.9) | 1×1 | 蓝 0.75 |

> 按 M05-5 要求：**仅占位，不含任何战斗 / 交互逻辑**。

---

## 6. 验证方式与结果

### 6.1 逐格规则选择断言（Edit 模式，`Tools/校验荒漠边境规则选择`）

- **45 / 45 全部通过**
- 说明：崖体底行（y = −6）在 x = −8..74 为连续整条，**底角只出现在整个关卡两端**；据此把 x = 12 / 13 / 20 三格的期望值修正为 `DR_Cliff_B`（首版期望值写错，非规则问题）。

### 6.2 Play 模式物理探针（`Tools/校验荒漠边境可达性（Play）`，7 段全绿）

| 探针 | 结果 |
|---|---|
| ① 顶面射线采样 | 各段顶面 y = **1.0 / 3.0 / 3.0 / 5.0 / 5.0 / 7.0 / 1.0 / 1.0**，全部符合期望 |
| ② 全关卡无空洞扫描 | x −7.5 .. 74.5 步长 0.25，共 **329 条射线，miss = 0**，最低命中 y = 1.000 |
| ③ 跳跃能力实测 | 满蓄力单跳顶点 **3.380 格**；加二段跳 **5.636 格** |
| ④ 可达性逐跳断言 | **5 处跳跃的上升高度 / 水平跨距全部 OK** |
| ⑤ Hero / 相机 | 跟拍正常（`CameraFollowPlayer` 仅 X 插值、Y 锁定） |
| ⑥ 视差铺满断言 | 4 层在相机 X ∈ [−6, 78] 全程铺满，**无缺口** |
| ⑦ 占位标记 | 8 个 trigger 均正常 |

### 6.3 提交前检查（硬约束第 5 条）

- 场景可打开：✅
- TilemapCollider2D 无洞：✅（Edit 模式 bounds = Center(33.5, 0.5) / Extents(41.5, 6.5)；Play 射线 miss = 0）
- Console 无新 error / warning：✅（Play 退出后复查 30 条，0 条）
- 角色可跑 / 跳 / 落地：✅（跳跃实测见 6.2）

### 6.4 美术一致性抽查（派生调色板）

| 检查项 | 结果 |
|---|---|
| 装饰图集 `03_Trees` / `04_Plants` 各取样 Sprite | 均在 Unity 内直读像素：meanRGB ≈ (127,112,62) / (130,117,69)，**绿色像素占比 0.000** |
| 中景背景 `MidScene.png` | 绿色像素 0.0%，蓝>红 0.0%（全暖） |
| 仙人掌 | 唯一保留的绿色（仙人掌本色，新出素材） |
| 视差 / 装饰未被旧导入缓存污染 | 已 `ForceUpdate` 复检，渲染与磁盘一致 |

- 排查记录：`撤离点_A` 绿色半透明标记（α 0.35）会对其覆盖区域（含背景城镇）产生整体绿色调；**隐藏标记后同区域装饰树为干橄榄色**，确认非素材残留绿色。

---

## 7. 已知问题

1. **占位标记为纯色半透明块**：`撤离点_A`（绿 α 0.35）覆盖范围内会带绿色调，属占位期间的预期表现，接入正式撤离点美术后消除。
2. **敌人 / 物资 / 战斗区 / 探索点 / 撤离点无逻辑**：按 M05-5 约定仅占位，战斗与交互逻辑归战斗线，不在本模块范围。
3. **装饰中以仙人掌为绿色**：为荒漠主题刻意保留（仙人掌本色），其余装饰均已派生为干植被金褐色。
4. **M05-4 的「废墟」为道具图集复用**：`07_DecorativeProps` 中的边境道具直接派生复用，未单独新出废墟建筑件（建筑件归 M07）。对应 P1「高地环境（废墟/洞穴口/桥梁/藤蔓）」，暂不阻塞。

---

## 8. 未完成事项

- 无阻塞项。战斗逻辑、NPC、建筑 Prefab（M07）按规划在后续模块交付。
- `Plan/Missing_Assets_List.md` 的 **P0-4 已结案**；P1「高地环境（废墟/洞穴口/桥梁/藤蔓）」保留登记（M05 丰富度用，不阻塞）。

---

## 9. 下一项建议任务

**M06 城镇道路 RuleTile（P1 / W4）**
- 石板路 / 城镇地面素材盘点 → 切片 → Tile 资源
- `RT_TownRoad`（中心/端点/四外角/四内角/T 口/十字口/死胡同）+ `RT_TownGround`
- 路型连接测试（横/纵/L/T/十字/广场）+ 与草地/岩石的规则隔离校验

---

## 10. 更正说明

TODO 清单 M05-7 原写交付物为 `Highland_Demo.unity + Highland_Demo_Report.md`，**实际 W3 主题（D3 已拍板）为「荒漠边境」**，交付物以 `Desert_Border_Demo.unity` + 本报告为准；已在 `Plan/场景线开发方案_OKR与TODO.md` 同步更正该条。
</content>
