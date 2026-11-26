# 新地图制作流程（New_Level_Creation_Guide）

**模块** M09-4　|　**日期** 2026-10-21　|　**适用** Unity 2022.3.62f3c1 / 2D 像素工程
**配套规范** [`Tile_Grid_Convention.md`](Tile_Grid_Convention.md)（§1–§11）、[`Building_Module_Guide.md`](Building_Module_Guide.md)

> 目标：第三人只按本文档，就能从零产出一张**可跑、碰撞正确、排序正确、可被统一验收**的新地图。
> 全程遵守：**PPU 128 / Grid cell 1×1 / 只新增、不改既有场景与资源**（本工程非 git 仓库，无回滚）。

---

## 0. 五分钟速览

```
① 新建场景 <Region>_Demo.unity
② Grid + Ground Tilemap（Layer 8 / Sorting Ground / collider）
③ 用一套 RuleTile 铺地形（地台向下 ≥ 8 行防露空）
④ （可选）Road / Decor Tilemap
⑤ 摆 Prefab：贴地 = 地面顶面 y、pivot 底中、deco 层
⑥ 放 Hero（从 TerrainTest 复制）+ Main Camera（CameraFollowPlayer）
⑦ 四层视差背景（Parallax2D）
⑧ 跑 `Tools/场景系统统一验收` + 逐格断言 + Play 探针
⑨ 截图 + 写 `<Region>_Demo_Report.md`
```

---

## 1. 前置约定（硬约束）

| 项 | 值 | 来源 |
|---|---|---|
| Pixels Per Unit | **128** | §3 |
| Grid Cell Size | **(1, 1, 0)**，Rectangle，Cell Gap 0 | §2 |
| 单元格语义 | cell `(x,y)` 占据世界 `[x,x+1] × [y,y+1]`；**cell y=0 → 顶面 y=1.0** | §2 / §8.5 |
| Tile Anchor | 地形 Tilemap **`(0.5, 0.5, 0)`**；装饰 Tilemap `(0.5, 0)` | §2 / §3 |
| 地形 Sprite pivot | Center `(64,64)`（128×128）；装饰 Sprite 底中 `(w/2, 0)` | §3 |
| 纹理过滤 | Point / 无 Mipmap / Uncompressed / Wrap Clamp | §3 |
| 碰撞层 | **Layer 8 `Ground`**（地形与可站立的实体） | §5 |
| 排序层 | `BG_Sky → BG_Cloud → Water → BG_Far → BG_Mid → deco → Ground → Gameplay → WaterUnderMask → WaterSurface → Foreground` | §4 |
| 角色 | 场景对象 `Hero`（**不是 Prefab**），Sorting Layer `Gameplay` | §4 / P1-5 |

> 角色 GameObject 的 **Layer 是 Default**、SpriteRenderer 的 **Sorting Layer 才是 Gameplay**，两套概念不要混。

---

## 2. 第 1 步：创建场景骨架

1. `File → New Scene`，保存为 `Assets/Scenes/<Region>_Demo.unity`。
2. 新建空物体 **`Grid`**，加 `Grid` 组件：
   - Cell Size `(1,1,0)`、Cell Gap `(0,0,0)`、Layout `Rectangle`、位置 `(0,0,0)`。
3. 在 `Grid` 下新建 **`Ground`**：
   - 组件：`Tilemap` + `TilemapRenderer` + `TilemapCollider2D`
   - GameObject Layer = **Ground (8)**
   - `TilemapRenderer`：Sorting Layer = **Ground**，Order = `0`，Mode = `Chunk`
   - `Tilemap.Tile Anchor` = `(0.5, 0.5, 0)`
4. 需要「路面 / 装饰」时**另开子物体** `Road` / `Decor`（不要混在 Ground 里）：

| Tilemap | Sorting Layer / Order | Layer | 碰撞 | Tile Anchor |
|---|---|---|---|---|
| `Ground`（地形） | Ground / 0 | Ground (8) | `TilemapCollider2D` | (0.5, 0.5) |
| `Road`（路面覆盖） | Ground / 1 | Ground (8) | `TilemapCollider2D`（或关闭，只做视觉） | (0.5, 0.5) |
| `Decor`（纯装饰） | deco / 0 | Default | **无碰撞** | (0.5, 0) |

> `TilemapCollider2D` 在 Edit 模式 `bounds = 0` 是**正常现象**，碰撞必须进 Play 验证（§5）。

---

## 3. 第 2 步：铺地形（RuleTile）

### 3.1 选套（一张 Tilemap 只用一套）

| 主题 | RuleTile | 规则数 | 参考 |
|---|---|---|---|
| 草地 / 草顶泥崖 | `Assets/Art/Tiles/RT_GrassSurface.asset` | 12 | §8 |
| 裸露泥土 / 崖体 | `Assets/Art/Tiles/RT_DirtCliff.asset` | 8 | §9 |
| 岩石 / 岩台 | `Assets/Art/Tiles/RT_RockTerrain.asset` | 15 | §10 |
| 荒漠沙面 / 崖体 / 岩台 | `RT_DesertSandSurface` / `RT_DesertCliff` / `RT_DesertRock` | 12 / 8 / 15 | `Desert_Border_Demo_Report.md` |
| 城镇地面 / 石板路 | `RT_TownGround` / `RT_TownRoad` | 12 / 20 | `Town_Road_Validation.md` |

完整索引见 [`Tile_Grid_Convention.md`](Tile_Grid_Convention.md) **§11.1**。

### 3.2 绘制规则

- 画笔直接刷 RuleTile，邻接自动更新；擦除后也会自动回退，不需要手动改边角。
- **地台深度**：主地面下面至少向下铺 **8–11 行**实心格，避免相机俯视 / 视差露出天空缝（M08 用 y = −10…0，共 11 行）。
- 地面横向要**超出可行走区两端**至少一个屏幕余量（M08 主街 x = −4…72，地台 x = −14…86）。
- 高低差：直接抬高/降低 cell 行即可，台阶差建议 ≤ 2 格（与角色跳跃能力对齐）。

### 3.3 跨套地形（硬规则）

`RuleTile` 只把**同一资产的实例**判为实心，**跨套一律视为空**（`Neighbor.This` 为实例相等，§9.3）：

- 草皮压在泥土上 → 泥土套**禁止写 `U` 约束**，否则每排草下多一条断面线。
- 岩石上叠草/泥 → 最上一排岩石会多顶亮棱，**手动放 `DB_Rock` / `_L` / `_R`**（§10.7）。
- 任何“跨套识别上下实体”的形态，**用独立 Tile 手动放**，不要扩规则。

### 3.4 单向平台

组件添加顺序固定（反序会导致 `CompositeCollider2D.pathCount = 0`，§10.4）：

```
TilemapCollider2D(usedByComposite = true)
→ Rigidbody2D(Static)
→ CompositeCollider2D(Outlines / Synchronous / usedByEffector)
→ PlatformEffector2D(OneWay / OneWayGrouping / arc 170 / offset 0)
```

---

## 4. 第 3 步：装饰（可选）

- 用 `Decor` Tilemap（Tile Anchor `(0.5,0)`、Sorting `deco`、**不挂碰撞**）铺树木 / 草丛 / 小石块。
- 装饰 Tile 的 Sprite pivot 必须是**底中 `(w/2, 0)`**，否则会浮空或陷地。
- 大批量重复装饰建议用 Prefab（见第 5 步），Tilemap 只做“贴地小件”。

---

## 5. 第 4 步：摆放 Prefab

### 5.1 资产位置

| 类别 | 目录 | 数量（现状） |
|---|---|---|
| 环境 | `Assets/Prefabs/Environment/` | 13 |
| 建筑 | `Assets/Prefabs/Buildings/` | 16 |
| 交互 | `Assets/Prefabs/Interactables/` | 10 |

### 5.2 摆放规范

1. **Pivot 底中**：Prefab 根 pivot 为 `(0.5, 0)`，摆放时把 `transform.position.y` 设为**地面顶面**（cell y=0 → `y = 1.0`）。
2. **像素对齐**：位置 × 128 应为整数（即 1/128 单位对齐）；允许 `.5` 这种半格值，但不要出现 `0.333`。
3. **排序**：
   - 一般建筑 / 摊位 / 树 → Sorting Layer `deco`；
   - 需要遮住角色的树冠 / 屋檐 → `Foreground`；
   - 同层前后关系用 `Order`（推荐 0 / 10 / 20 三档）。
4. **碰撞取舍**（2D 侧视关键）：
   - 建筑、城门、摊位、喷泉等作为**背景立面**：实例化后**关闭其非 Trigger 的 `Collider2D`**，否则会把主路堵死；
   - 只保留**可跨越的小障碍**（木箱、木桶）：顶面 ≤ 地面顶面 + **1.05**；
   - 所有实体碰撞层 = **Ground (8)**。
5. **交互件**：统一使用 `Assets/Scripts/TownProp.cs` 的三层结构：

```
INT_xxx            TownProp(kind / promptText / interactRadius / onInteract)
├─ Art             SpriteRenderer（外观）
└─ InteractZone    CircleCollider2D(isTrigger = true)
```

### 5.3 分区与命名

- 一级容器按功能区建空物体：`Zones/Zone_<名称>`，每个 `Zone_*` **不能为空**。
- 同一父节点下**不要重名**；确需重复（如 4 段城墙）按 `_2 / _3 / _4` 后缀命名。

---

## 6. 第 5 步：Hero 与相机

1. **Hero 来源**：`Assets/Scenes/TerrainTest.unity` 里的 `Hero`（场景对象）。用生成器脚本 `OpenScene(..., Additive)` → `Instantiate` → `MoveGameObjectToScene` 复制到新场景，**不要改动 TerrainTest**。
2. Hero 需带：`Rigidbody2D` + `CapsuleCollider2D` + `PlayerController` + `Animator` + 子物体 `GroundCheck`（`localPosition ≈ (0,-0.98,0)`）。
3. 站位：`y = 地面顶面 + Collider 半高`（M08：`StreetTop(1.0) + 1.04 ≈ 2.04`）。
4. `Main Camera`：
   - Orthographic，`size = 6`（Demo 取景），`z = -10`
   - 挂 `CameraFollowPlayer`，`player = Hero.transform`，`smoothSpeed = 0.08`

---

## 7. 第 6 步：视差背景

复用 `Assets/Art/Environment/` 的四层通用背景，父节点 `ParallaxBackground`：

| 子物体 | 贴图 | Sorting Layer | Order | 视差系数 |
|---|---|---|---|---|
| `Sky` | `Sky.png` | `BG_Sky` | −3 | 0.99 |
| `Cloud` | `Cloud.png` | `BG_Cloud` | −2 | 0.95 |
| `FarMountain` | `FarMountain.png` | `BG_Far` | −1 | 0.90 |
| `MidScene` | `MidScene.png` | `BG_Mid` | 0 | 0.80 |

覆盖范围（M08 采用）：

```
halfW  = 32（概览 ortho 13 时的半宽 + 余量）
camX0 / camX1 = 关卡可行走范围
need   = (1 - f) * (camX1 - camX0) + 2 * halfW
scale  = max(1, need / 贴图宽 * 1.04)
a      = camX0 - halfW - f * camX0
```

- 每个 `Parallax2D` 只填 `parallaxFactor`，位移由 `CameraFollowPlayer` 驱动。
- **Edit 模式看到的是原位**（对应相机最左端），截图验收请进 Play。

---

## 8. 第 7 步：验收

### 8.1 统一审计（必跑）

菜单 **`Tools/场景系统统一验收`**（`Assets/Editor/SceneSystemAudit.cs`）：

- 只读：逐个 Additive 加载所有场景，不改任何场景；
- 输出：`Temp/SceneSystemAudit.txt` + Console；
- 判定：**失败项 = 0** 为通过；告警项需在报告中说明。

检查覆盖：Grid cellSize/layout、Tilemap 渲染层与碰撞层、Tile 的 PPU/过滤/Mipmap/pivot、tileAnchor、像素对齐、丢失脚本/Prefab、Hero/CameraFollowPlayer、Zone 空/重名。

### 8.2 逐格断言（有 RuleTile 时必跑）

为本关卡写一个 Edit 模式断言脚本（参考 `Assets/Editor/TownRoadTest.cs` / `DesertBorderDemo.cs`），逐格比对 `Tilemap.GetSprite()` 与“规则表推出的期望 Sprite”。验收口径：**N/N 全通过**。

### 8.3 Play 物理探针（必跑）

进 Play 后跑探针（参考 `Tools/校验城镇Demo可通行（Play）`）：

| 探针 | 通过标准 |
|---|---|
| 地面连续 | 可行走区间每格向下射线，缺失 **0** |
| 障碍高度 | 所有实体障碍顶面 ≤ 地面顶面 + 1.05 |
| 交互触发区 | 每个 `InteractZone` 可被 `OverlapCircleAll` 检出 |
| Hero | `isGrounded = true`，可跑/跳/落地 |

### 8.4 截图

- 概览 1 张 + 每个功能区 1 张；
- 命名 `M<模块>_<场景>_overview.png` / `M<模块>_zone_<功能区>.png`，存 `Assets/Screenshots/`。

---

## 9. 常见坑（实测）

| # | 现象 | 原因 / 处理 |
|---|---|---|
| 1 | Edit 模式 `TilemapCollider2D.bounds = 0` | 正常，必须进 Play 验证（§5） |
| 2 | 每格之间一条黑竖线 | 源图自带描边；瓦片必须用程序化合成的无描边中心块（§8.1 / P1-1） |
| 3 | 草下的泥土每排多一条断面线 | 泥套 RuleTile 写了 `U` 约束；跨套一律 `NotThis`（§9.3） |
| 4 | 单向平台没碰撞（`pathCount = 0`） | 组件顺序错了（§10.4） |
| 5 | 建筑把街道堵死 | 背景立面必须关闭非 Trigger Collider（§5.2） |
| 6 | 背景出现空洞 | 视差层宽度不足；按 §7 公式加 `1.04` 余量 |
| 7 | 装饰浮空 / 陷地 | Sprite pivot 不是底中 `(w/2,0)`，或 Tile Anchor 不是 `(0.5,0)` |
| 8 | 截图背景错位 | `Parallax2D` 只在 Play 生效；Edit 截图取的是原位 |
| 9 | 同区物件重名 | 用 `_2 / _3` 后缀；生成器已内置 `UniqueName` |
| 10 | 生成脚本弹「保存场景？」卡住 | 生成前先保存当前场景，避免在自动化流程里调用模态保存 |

---

## 10. 新关卡交付清单

| # | 项 | 通过标准 | ✔ |
|---|---|---|---|
| 1 | 场景文件 | `Assets/Scenes/<Region>_Demo.unity`，可正常打开、Console 无新错误 | ☐ |
| 2 | Grid / Tilemap | cell 1×1、Rectangle、tileAnchor 正确、渲染层与碰撞层合规 | ☐ |
| 3 | 地形 | 主路线连通、无碰撞漏洞、地台足够深、像素对齐 | ☐ |
| 4 | RuleTile | 只用一套/Tilemap；跨套形态用手动件；逐格断言 N/N | ☐ |
| 5 | 内容 | 关卡硬指标齐备（主路线 / 高低差 / 上层路线 / 探索点 / 战斗区 / 撤离点 等） | ☐ |
| 6 | Prefab | 贴地 = 地面顶面、pivot 底中、排序层正确、背景立面关闭碰撞 | ☐ |
| 7 | 交互 | `TownProp + Art + InteractZone(isTrigger)` 全规范 | ☐ |
| 8 | Hero / 相机 | Hero 组件完整、站位于地面、`CameraFollowPlayer` 已绑定 | ☐ |
| 9 | 视差 | 四层齐全、覆盖无空洞、系数正确 | ☐ |
| 10 | 统一审计 | `Tools/场景系统统一验收` 失败项 0 | ☐ |
| 11 | Play 探针 | 地面连续 0 缺失、障碍高度合规、交互区全检出 | ☐ |
| 12 | 截图 / 报告 | 概览 + 功能区截图；`<Region>_Demo_Report.md` 已写 | ☐ |

---

## 11. 参考实现

| 内容 | 文件 |
|---|---|
| 城镇 Demo 生成器（含 Hero 导入 / 视差 / 断言 / Play 探针 / 相机取景） | `Assets/Editor/TownDemo.cs` |
| 荒漠 Demo 生成器 | `Assets/Editor/DesertBorderDemo.cs` |
| 城镇道路测试与规则断言 | `Assets/Editor/TownRoadTest.cs` |
| RuleTile 回归场景生成 | `Assets/Editor/GrassRuleRegression.cs` |
| 统一只读审计 | `Assets/Editor/SceneSystemAudit.cs` |
