# 建筑与环境 Prefab 模块手册（M07）

> 适用模块：M07（建筑与环境 Prefab）；同时是 M08 城镇 Demo 的摆放依据。
> 规范基线：[Tile_Grid_Convention.md](./Tile_Grid_Convention.md)（PPU / Pivot / 图层 / 排序层）。
> 本文档独立可读：第三人按本手册 + 一键菜单，即可在任意新场景摆放城镇建筑与道具。

---

## 1. 目录结构与命名

```
Assets/
├─ Art/
│   ├─ Buildings/       ← M07 程序化合成（13 张 PNG，128 的整数倍尺寸）
│   └─ Interactables/   ← M07 程序化合成（3 张 PNG）
├─ Prefabs/
│   ├─ Environment/     ← 13 个：树木 / 岩石 / 栅栏 / 桥 / 梯 / 矮墙 / 树桩
│   ├─ Buildings/       ← 16 个：13 个可拼接模块 + 3 栋组装好的整屋
│   └─ Interactables/   ← 10 个：摊位 / 铁匠铺 / 修车 / 告示牌 / 路灯 / 桶 / 箱 / 井 / 喷泉 / 帐篷
├─ Scenes/Town_Prefab_Test.unity    ← M07 自检场景（三条地台带）
└─ Editor/
    ├─ TownBuildingSetup.cs   ← 生成 Prefab（菜单：Tools/接入城镇建筑Prefab）
    └─ TownBuildingTest.cs    ← 测试场景 + 断言 + Play 探针 + 相机取景
```

命名前缀固定：`ENV_` / `BLD_` / `INT_`。**Prefab 名 = 文件名 = GameObject 根名**，改名必须三处同步。

---

## 2. 统一规范（所有 Prefab 强制）

| 项 | 取值 | 说明 |
|---|---|---|
| PPU | **128** | 1 世界单元 = 1 格 |
| Pivot | **底中 (0.5, 0)** | 直接摆在「地台顶面 y」即贴地，无需再算偏移 |
| 排序层 | **`deco`** | 列在 `Ground` 与 `Gameplay` 之间（见 §6） |
| 排序序 | Environment **0** / Buildings **10** / Interactables **20** | 同层内的相对前后 |
| 碰撞层 | **Layer 8 = `Ground`** | 与角色 `GroundCheck` 同层，无需额外碰撞矩阵配置 |
| 实体碰撞 | **BoxCollider2D**（轴对齐矩形） | 参数随素材形状派生，见 §4「碰撞规格」 |
| 交互触发 | Interactables 额外挂 **CircleCollider2D (isTrigger)** | 挂在子物体 `InteractZone` |

> 断言现状：M07 自检 **449/449 通过**（唯一告警 = `ENV_Ladder` 按设计无碰撞）。

---

## 3. 模块清单

### 3.1 Environment（13）

素材来源 = 既有已切图集 `02_Rocks` / `03_Trees` / `06_Platforms`（**未新出图，直接复用**）。

| Prefab | 图集帧 | 碰撞规格 | 用途 |
|---|---|---|---|
| `ENV_Tree_Large` | `Trees_00` | Lower h=0.90 wf=0.16 | 大阔叶树（树干细、树冠可穿） |
| `ENV_Tree_Pine` | `Trees_01` | Lower 0.90 / 0.16 | 松树 |
| `ENV_Tree_Medium` | `Trees_03` | Lower 0.80 / 0.16 | 中阔叶树 |
| `ENV_Tree_Small` | `Trees_08` | Lower 0.60 / 0.18 | 小树 |
| `ENV_Stump` | `Trees_09` | Lower 0.55 / 0.55 | 树桩（可跳上） |
| `ENV_Rock_Large` | `Rocks_00` | Lower 1.60 / 0.80 | 大岩石（可跳上，占 0.8 宽） |
| `ENV_Rock_Medium` | `Rocks_10` | Lower 0.70 / 0.85 | 中岩石 |
| `ENV_Rock_Small` | `Rocks_11` | Full | 小岩石（整体实体） |
| `ENV_Fence_Wood` | `Platforms_16` | Full | 木栅栏（挡路） |
| `ENV_Wall_Low` | `Platforms_15` | Full | 矮石墙 |
| `ENV_Ladder` | `Platforms_17` | **None** | 梯子（纯视觉，攀爬逻辑由后续模块实现） |
| `ENV_Bridge_Wood` | `Platforms_13` | **Top** 0.25 / wf=1 | 木桥（只顶部 0.25 高可站立） |
| `ENV_Bridge_Rope` | `Platforms_19` | **Top** 0.25 / wf=1 | 绳桥 |

### 3.2 Buildings（13 模块 + 3 组装）

素材来源 = `Assets/Art/Buildings/*.png`（M07 **程序化合成**，沿用 M04/M06 同源管线）。尺寸均为 128 的整数倍。

| Prefab | 尺寸 | 说明 |
|---|---|---|
| `BLD_Foundation` | 128×128（1×1） | 地基底带 |
| `BLD_StoneWall` | 128×128 | 石墙段（64×32 环形错缝砌块，**左右/上下可无缝平铺**） |
| `BLD_WoodWall` | 128×128 | 木墙段（32px 竖板缝 + 横梁 + 铆钉，横向可平铺） |
| `BLD_CornerPost` | 128×128 | 墙角包柱（两侧加宽，收口用） |
| `BLD_Door` | 128×256（1×2） | 石框 + 双开木门 + 铁箍 |
| `BLD_Window` | 128×128 | 石框 + 暖光窗芯 + 十字格 + 窗台 |
| `BLD_Eaves` | 128×128 | 檐板 + 齿饰 + 檐下阴影（屋面与墙之间的过渡层） |
| `BLD_RoofTile` | 128×128 | 屋面瓦（32px 瓦列错缝，横向可平铺） |
| `BLD_RoofCap` | 128×48 | 屋面压顶（脊） |
| `BLD_Step` | 128×64 | 两级踏步 |
| `BLD_CityWall` | 128×256（1×2） | 城墙段 |
| `BLD_CityWallTop` | 128×128 | 城垛顶（两个凹口） |
| `BLD_Gate` | 256×384（2×3） | 城门：塔身 + 拱洞 + 双开木门 + 垛口 |

组装件（由上述模块拼装，**不是独立出图**，可直接整栋摆放；也可照 §5 自己拼）：

| Prefab | 组成 | 实体碰撞 |
|---|---|---|
| `BLD_House_Small` | 3 格宽 × 3 格墙高 + 屋面 + 压顶（16 格）：地基行 / `木墙-门-木墙` / `窗-空-木墙` / 木墙行 / 屋面行 / 压顶行 | Box **3×4** |
| `BLD_House_Stone` | 4 格宽 × 3 格墙高 + 檐口 + 屋面 + 压顶（21 格）：地基行 / `石墙-门-石墙-石墙` / `窗-空-石墙-窗` / 石墙行 / 檐口行 / 屋面行 / 压顶行 | Box **4×4** |
| `BLD_TownTower` | `CityWall`（2 格高）+ `CityWallTop` | Box **1×3** |

### 3.3 Interactables（10）

前 8 件的图集来源 = `07_DecorativeProps` 既有帧；`INT_Well` / `INT_Barrel` = M07 程序化合成。

| Prefab | 素材 | kind | 触发半径 | 碰撞规格 |
|---|---|---|---|---|
| `INT_MarketStall` | `Props_01` | MarketStall | 1.60 | Lower 1.00 / 0.85 |
| `INT_Blacksmith` | `Props_18` | Blacksmith | 1.40 | Lower 0.80 / 0.60 |
| `INT_RepairCart` | `Props_11` | RepairShop | 1.50 | Lower 0.90 / 0.85 |
| `INT_NoticeBoard` | `Props_14` | NoticeBoard | 1.30 | Lower 1.40 / 0.60 |
| `INT_Lamp` | `Props_06` | StreetLamp | **0.00** | Lower 0.25 / 0.30（灯柱，`IsInteractable=false`） |
| `INT_Barrel` | `INT_Barrel` | Storage | 1.00 | Full |
| `INT_Crate` | `Props_12` | Storage | 1.00 | Full |
| `INT_Well` | `INT_Well` | Well | 1.30 | Lower 0.55 / 0.90 |
| `INT_Fountain` | `Props_03` | Fountain | 1.50 | Lower 0.60 / 0.85 |
| `INT_Tent` | `Props_00` | Tent | 1.70 | Lower 1.20 / 0.75 |

---

## 4. 碰撞规格语义（`ColSpec`）

| 模式 | 结果 |
|---|---|
| `Full` | 包住整个 Sprite：`size = (w, h)`，`offset.y = h/2` |
| `Lower h wf` | 底部实体：`size = (w×wf, min(h, h_sprite))`，`offset.y = size.y/2`（**h 是世界单位绝对值**，不是比例） |
| `Top h wf` | 顶部实体（桥面）：`size = (w×wf, min(h, h_sprite))`，`offset.y = h_sprite - size.y/2` |
| `None` | 不挂碰撞体（梯子等纯视觉件） |

**为什么用轴对齐 Box 而不是贴合多边形**：2D ACT 的落点判定要求可预测；矩形盒能让顶面射线、跳跃落点、墙贴判定全部稳定，且与 `TilemapCollider2D` 同层无缝协作。

---

## 5. 拼装规则（自己搭一栋新建筑）

以「北墙朝后、南墙朝前、角色从南侧进入」的 2D 侧视约定：

1. **放地台**：先用 `RT_TownGround` 把地台画到目标 y，建筑根节点 y = 地台顶面 y。
2. **摆地基**：一行 `BLD_Foundation` 铺满屋檐宽度。
3. **砌墙**：每行自左向右 `BLD_WoodWall` / `BLD_StoneWall`；两端用 `BLD_CornerPost` 收口。
4. **开洞**：`BLD_Door`（占 1×2）、`BLD_Window`（占 1×1）**直接替换**同位置的墙段（三者 Pivot 一致，替换即对齐）。
5. **加檐**（石屋建议）：墙顶铺一行 `BLD_Eaves`。
6. **铺屋面**：一行 `BLD_RoofTile`，长度 = 墙宽；再叠一行 `BLD_RoofCap` 做脊。
7. **整栋保存**：`PrefabUtility.SaveAsPrefabAsset`，根节点 `layer = Ground`，加一个覆盖下部 3 格的 `BoxCollider2D`。

城墙 / 城门：`BLD_CityWall` 相叠 N 段形成塔身，顶端放 `BLD_CityWallTop`；`BLD_Gate` 单独摆放（2×3），塔体自身即碰撞。

**排序**：一栋房屋的所有 Sprite 共用根节点的排序层 `deco` 与排序序 **10**（不要逐个改序，否则门窗会互相穿插）。

---

## 6. 排序层位置

```
BG_Sky → BG_Cloud → Water → BG_Far → BG_Mid → deco → Ground → Gameplay → WaterUnderMask → WaterSurface → Foreground
                                                 ↑
                                            建筑/环境/道具（本手册全部 Prefab）
```

- `deco` 在 **`Ground`（Tilemap 地面）之后**、**`Gameplay`（角色/NPC）之前** ⇒ 建筑与角色同屏时角色默认绘制在建筑之前（前排）。
- 需要「树冠 / 建筑前檐遮挡角色」时，把该 Sprite 单独改到 **`Foreground`**（M08-5 的检查项）。
- Play 探针已断言：`deco < Gameplay < Foreground`（顺序正确性）。

---

## 7. `TownProp` 交互接口（M07-6 交互逻辑与外观分离）

**本模块只留接口，不含任何交易 / 升级 / 触发逻辑**（与 M04 `TerrainFeature` 同思路）；行为由后续模块挂接。

Prefab 结构：

```
INT_MarketStall            ← TownProp + BoxCollider2D（Layer=Ground，实体碰撞）
├─ Art                     ← 仅 SpriteRenderer（美术外观，可整块替换而不影响逻辑）
└─ InteractZone            ← CircleCollider2D (isTrigger)，radius = 触发半径
```

`TownProp` 字段（`Assets/Scripts/TownProp.cs`）：

| 字段 | 含义 |
|---|---|
| `kind` | 道具类型：`MarketStall` / `Blacksmith` / `RepairShop` / `NoticeBoard` / `StreetLamp` / `Well` / `Fountain` / `Tent` / `Storage` |
| `artRoot` | 指向 `Art` 子物体，换皮只动这里 |
| `promptText` | 提示文案（默认「交互」） |
| `interactRadius` | 触发半径（与 `InteractZone` 一致） |
| `interactionAnchor` | 交互时角色的站位锚点（可空） |
| `onInteract` | `UnityEvent`，由业务模块挂接 |
| `IsInteractable` | 非 None 且非 StreetLamp 时为 true |
| `IsActorInRange(Vector2)` | 供业务侧查询 |

**美术换皮不影响逻辑**：只要 `kind` 与 `InteractZone` 保持，Sprite 可任意替换。

---

## 8. 一键工具（菜单）

| 菜单 | 作用 |
|---|---|
| `Tools/接入城镇建筑Prefab` | 生成/刷新全部 39 个 Prefab（幂等**覆盖**，不删除既有资源） |
| `Tools/生成城镇Prefab测试场景` | 重建 `Assets/Scenes/Town_Prefab_Test.unity`（三条地台带 + Hero + 相机） |
| `Tools/校验城镇Prefab规范` | Edit 模式逐件断言（Pivot / 排序 / 图层 / 贴地 / 触发区） |
| `Tools/校验城镇Prefab碰撞（Play）` | **需先进 Play**：射线 / 实体盒 / 触发区物理实测 |
| `Tools/城镇Prefab相机 - 环境带 / 建筑带 / 道具带` | 取景到对应带，便于截图 |

> ⚠️ **务必从菜单运行**。经 MCP `execute_code` 直接反射调用 `Build()` 时，Unity 不会提交 `Tilemap.SetTile` 的原生写入，地台看起来是空的——这是调用上下文问题，**不是脚本缺陷**（菜单运行结果为 `groundTiles=1`，地台正常）。

---

## 9. 验证方式与结果

| 项 | 结果 |
|---|---|
| Edit 规范断言（A1–A7：Sprite / Pivot (w/2,0) / 排序层+序 / Layer=Ground / BoxCollider2D 贴地 / 三者包围盒 minY == 根 y / 触发区） | **449/449 通过**，1 项告警（`ENV_Ladder` 设计上无碰撞） |
| Play 物理探针（P1 层序 / P2 逐件向下射线命中自身 / P3 实体盒 + OverlapCircle 检出 isTrigger） | **50/50 通过** |
| 截图 | `Assets/Screenshots/M07_env_band-2.png`（环境带，含 Hero 与地台）、`M07_bld_band-1.png`（建筑带）、`M07_int_band-1.png`（道具带） |

---

## 10. 已知限制

1. `BLD_*` / `INT_Well` / `INT_Barrel` 为**程序化合成**，与既有 `07_DecorativeProps` 手工帧相比细节层级略低；如后续接入真人美术，**只需替换 `Assets/Art/Buildings|Interactables` 下同名 PNG**（保持尺寸为 128 的整数倍、Pivot 底中）后重跑 `Tools/接入城镇建筑Prefab`。
2. `ENV_Ladder` 无碰撞，攀爬机制未实现（属战斗/角色线职责）。
3. 组装件 `BLD_House_Small` / `BLD_House_Stone` 的碰撞盒为**整体矩形**，不含门洞的凹形；若 M08 需要「可穿行的门」，改为在门位置留空 + 拆分碰撞盒。
4. 建筑**无多层透视**：当前为单层侧视（前墙）。若要「可进入室内」，需 M08 另做剖面/内景切换。
