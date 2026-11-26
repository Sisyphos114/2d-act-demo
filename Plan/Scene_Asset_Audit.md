# M00 · 场景素材审计（Scene_Asset_Audit）

**日期** 2026-10-19（W1-D1/D2）　|　**模块** M00-2 / M00-3 / M00-5　|　**状态** 初版（只读盘点，未改动任何资源）

---

## 1. 工程基准（实测值 vs 规范）

| 项 | 实测值 | 目标规范 | 结论 |
|---|---|---|---|
| Sliced Sprite PPU | **128** | 128 | ✅ 一致 |
| Grid Cell Size | (1, 1, 0)，CellGap 0，Layout 0 | 1×1 | ✅ 一致 |
| Tile Anchor | (0.5, 0.5, 0) | (0.5, 0.5, 0) | ✅ 已修正 |
| Filter Mode | Point（0） | Point | ✅ 一致 |
| Mipmap | 关闭（enableMipMap 0） | 关闭 | ✅ 一致 |
| Alpha Is Transparency | 开 | 开 | ✅ 一致 |
| 纹理压缩（编辑器 Default 平台） | None（textureCompression 0） | None | ✅ 一致 |
| 纹理压缩（Standalone / WebGL 覆盖） | **Normal Quality（1）** | None | ❌ 不符 |
| Max Texture Size | 2048 / **4096** 混用 | 与源尺寸匹配 | ⚠️ 不统一 |

> 说明：任务书原写「32×32 Tile / PPU 32」，与工程现状冲突；按既定决策 **不迁移**，以现状 128 / 1×1 为准（见 `场景线开发方案_OKR与TODO.md` §3）。

---

## 2. 已就绪素材清单

| 分类 | 来源文件 | 切片数 | SpriteMode | Pivot | 备注 |
|---|---|---|---|---|---|
| 草面（正视图/垂直面） | `Art/Tiles/01_GrassTiles_SideView_DeepBlue.png` | 33 | Multiple | Center | **Ground Rule Tile 草地规则引用此表**（guid `9669a790…`） |
| 草地拼块（合集） | `Art/Tiles/TileAssets/01_GrassTiles.png` | 34（GrassTiles_00..33） | Multiple | Center | 01_GrassTiles 家族独立一套 |
| 泥土/崖壁套 | `DeepBlue_Dirt / EdgeLeft / EdgeRight / CornerTL / CornerTR` | 5（Single） | Single | Center | Ground Rule Tile 的 5 条规则素材 |
| DeepBlue 原图 | `Art/Tiles/DeepBlue_.png` | — | Single | — | 大图源（4444 KB），未参与切片 |
| 岩石 | `02_Rocks.png` | 15（Rocks_00..14） | Multiple | **底中(0.5,0)** | maxSize 4096 |
| 树木 | `03_Trees.png` | 10（Trees_00..09） | Multiple | 底中 | |
| 植被 | `04_Plants.png` | 41（Plants_00..40） | Multiple | 底中 | |
| 栅栏/墙 | `05_FencesWalls.png` | 18（Fences_00..17） | Multiple | 底中 | |
| 平台 | `06_Platforms.png` | 22（Platforms_00..21） | Multiple | 底中 | |
| 装饰道具 | `07_DecorativeProps.png` | 38（Props_00..37） | Multiple | 底中 | maxSize 4096（宽 2170） |
| 未命名图集 | `ChatGPT Image 2026年9月26日 16_27_02.png` | 3 | Multiple | ? | 命名不规范，来源待确认 |
| 未命名图集 | `ChatGPT Image 2026年9月26日 16_27_06.png` | 18 | Multiple | ? | 命名不规范，来源待确认 |
| 背景 | `Art/Environment/{Sky,Cloud,FarMountain,MidScene}.png` | 4 | Single | — | 四层视差已接入 SampleScene |
| 水 | `Art/Water/{WaterBase,WaterFlow,WaterGrass,WaterHighlight}.png` | 4 | Single | — | 水系统已接入 |

**装饰系列合计**：15+10+41+18+22+38 = **144 块**；草地系列 33+34 = **67 块**。

---

## 3. 关键缺口：Tile / RuleTile 资源几乎为零

| 实测 | 数量 | 说明 |
|---|---|---|
| RuleTile 资产 | **1** | 仅 `Art/Tiles/Ground Rule Tile.asset`（5 条规则） |
| Tile 资产 | **2** | 仅 `TileAssets/Tile_Grass_0.asset`、`Tile_Grass_1.asset` |
| 已切片但**无对应 Tile 资源**的精灵 | **≈211** | 144 装饰 + 67 草地（除上面 2 个） |

> 结论：切片素材齐全，但「切片 → Tile 资源 → RuleTile 规则」后两步**基本没有做**。这是 M02–M06 的主工作量，也是 KR2/KR3 的核心。

---

## 4. Ground Rule Tile 现状（现有唯一 RuleTile）

`Art/Tiles/Ground Rule Tile.asset` — 5 条规则：

| m_Id | 引用精灵 | 约束邻居方向 | 推测用途 |
|---|---|---|---|
| 2 | CornerTL + SideView 草面×5 | up + left | 左上外角/转角 |
| 3 | CornerTR + SideView 草面×5 | up + right | 右上外角/转角 |
| 0 | SideView 草面×4 | left + right + up | 草面顶（左右有邻居、上无） |
| 1 | EdgeLeft + Dirt | left + right + up + down | 左侧竖边/内部 |
| 4 | EdgeRight | left + right + down + up | 右侧竖边 |
| Default | DeepBlue_Dirt | — | 兜底内部泥土（Collider=Sprite） |

- `m_DefaultColliderType: 1`（Sprite），所有规则 `m_ColliderType: 1`。
- ⚠️ 规则条数**不足以覆盖 8 形状**（缺草台左/右端点、底边、内角、单格孤立等）。M02 需扩全并跑回归矩阵。

---

## 5. 不合规 / 待处理项（P0-P1）

| # | 问题 | 影响 | 处理模块 |
|---|---|---|---|
| A1 | 02–07 图集在 **Standalone/WebGL 平台被覆盖为 Normal Quality 压缩** | 构建后像素发糊，违背「无压缩」 | M02/M04 统一改 None |
| A2 | maxTextureSize 2048/4096 混用 | 超尺寸表可能被降采样错切 | M04 |
| A3 | `01_GrassTiles.png` 与 `01_GrassTiles_SideView_DeepBlue.png` **两套草地并存** | 易混用，规则归属不清 | M02 明确分工 |
| A4 | 两个 `ChatGPT Image …` 图集命名不规范、来源未登记 | 资产台账混乱 | M00-8 登记或归档 |
| A5 | 144 装饰切片无 Tile 资源 | 无法直接绘制到 Tilemap | M04/M07 |
| A6 | 「装饰块底中 pivot / 地面块 Center pivot」两套 pivot 规则未成文 | 新人易错 | M01 写入规范文档 |

---

## 6. 结论

1. **素材本体充足**（地面/装饰/背景/水四大类齐全），瓶颈**不在出图，而在「切片→Tile/RuleTile」的资产化环节**。
2. 现有唯一 RuleTile 仅覆盖草面+泥土断面基础 5 形态，**无法支撑一整张关卡**；M02–M06 需按 KR2 扩到 4 套规则、32 用例。
3. 规范层面 PPU/Cell/Anchor/过滤/Mipmap **全部达标**；仅「压缩」与「maxSize」两项需在后续模块统一修正。
4. 尚未切片的 **荒漠调色板** 与 **城镇石板路/建筑模块** 属全新缺口，见 `Missing_Assets_List.md`。
