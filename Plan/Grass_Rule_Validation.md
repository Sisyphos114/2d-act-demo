# M02 草地 RuleTile 验证报告（Grass_Rule_Validation）

**模块** M02　|　**日期** 2026-10-19　|　**状态** 待验收
**验证场景** `Assets/Scenes/GrassRuleTest.unity`（新建，未改动 `SampleScene` / `TerrainTest`）

**本模块产出**
- 瓦片集：`Assets/Art/Tiles/DeepBlue/DB_*.png` × 12（128×128）
- Tile 资源：`Assets/Art/Tiles/TileAssets/DeepBlue/Tile_DB_*.asset` × 12
- RuleTile：`Assets/Art/Tiles/RT_GrassSurface.asset`（12 条规则）
- 工具：`Assets/Editor/DeepBlueTilesetSetup.cs`、`Assets/Editor/GrassRuleRegression.cs`、`Assets/Editor/TileTextureImportFix.cs`
- 截图：`Assets/Screenshots/M02_*.png`

---

## 1. 验证方式总表

| # | 验证项 | 方法 | 结果 |
|---|---|---|---|
| 1 | 瓦片尺寸统一 128×128 | PIL 逐张读尺寸断言 | ✅ 12/12 通过 |
| 2 | 表面横条无黑竖线 | 逐列相邻像素差：拼接边界 vs 内部 | ✅ 边界 8.58 ≈ 内部均值 6.98（无异常尖峰） |
| 3 | `Grass_C` 可自平铺 | 3×3 平铺 + 环形接缝检测 | ✅ 接缝处在内部差异范围内 |
| 4 | 导入设置合规 | Unity `TextureImporter` 实读（非 raw meta） | ✅ 全部 PASS，见 §4 |
| 5 | RuleTile 规则序列化正确 | 读回 `RT_GrassSurface.asset` 的 `m_Neighbors`/`m_NeighborPositions` | ✅ 与设计表一一对应 |
| 6 | 8 形状解析正确 | 场景渲染截图逐形状目视 | ✅ 8/8 通过，见 §2 |
| 7 | 擦除 / 重绘后邻接更新 | 编辑器内 `SetTile(null)` + 新增格 + `RefreshAllTiles` | ✅ 邻格自动改判为端点 / 单格变体，见 §3 |
| 8 | Play 模式碰撞 | ❌ **未执行** | ⚠️ 本模块只做"选块正确性"，碰撞已在 M01 验证；Play 回归建议放在 8 形状汇总场景成型后 |

> 口径说明：本项目只对**实际执行过**的项标 ✅；第 8 项标 ⚠️ 未执行。

---

## 2. 8 形状回归矩阵

场景布局：4 列 × 2 行、每形状包围盒 10×6 cell、间距 12/10 cell；相机 `orthographicSize = 14`。

| # | 形状 | 期望解析 | 实测 |
|---|---|---|---|
| 0 | **单格** | 1 格全空邻 → `Grass_S` | ✅ 孤立单块，四面描边闭合 |
| 1 | **直线**（5×3 实心条） | 顶排左右端 `Grass_L/R`、中段 `Grass_C`；中间 `Dirt_L/R`；底排 `Dirt_BL/B/BR` | ✅ 草顶连续、左右崖壁描边、底边收口 |
| 2 | **凸台**（高台接平地） | 高台顶 `Grass_T`（无底带）、高台侧壁 `Dirt_L/R`、平地顶 `Grass_L/C/R` | ✅ 高台顶草面正确、无多余底带 |
| 3 | **凹槽**（顶面开 1 格缺口） | 缺口两侧壁 `Dirt_L/R` | ✅ 缺口两侧出现竖向崖壁描边 |
| 4 | **平台边缘**（悬空板） | 顶 `Grass_L/C/R`、侧 `Dirt_L/R`、底 `Dirt_BL/B/BR` | ✅ 板底收口、两侧崖壁正确 |
| 5 | **内角**（台阶） | 台阶竖面 `Dirt_R`（左暴露）、右侧 `Dirt` 填充 | ✅ 台阶内侧竖向描边正确 |
| 6 | **T 口**（竖柱接横梁） | 柱顶 `Grass_T`、柱身 `Dirt_V`、横梁两端 `Dirt_L/R` | ✅ 柱体左右描边、梁端收边 |
| 7 | **十字口** | 上柱顶 `Grass_T`、下柱底 `Dirt_B`、四周 `Dirt_L/R` | ✅ 上下柱与四周接缝全部正确 |

**截图**：`Assets/Screenshots/M02_grass_8shapes.png`

---

## 3. 擦除 / 重绘后邻接更新

操作（编辑器内，仅内存态，随后从磁盘重载场景丢弃）：

1. 在**形状 1 直线**顶排中间擦掉 1 格（`cell (16,-1)`）；
2. 在右侧空区新增 2 格悬空块（`cell (20,-4)`、`(21,-4)`）；
3. `tm.RefreshAllTiles()`。

结果：
- 被擦格左右两格**自动从 `Grass_C` 改判为端点变体**（原相邻的实心邻居消失）→ 渲染出两段带闭合端头的草面，中间留缺口；
- 新增的 2 格解析为 **左侧 + 右侧端点**（互补一对）→ 渲染为一小段草顶悬空块；
- 全程无残留旧贴图、无 Console 报错。

**截图**：`Assets/Screenshots/M02_grass_erase_redraw.png`

---

## 4. 纹理导入设置核验（M02-3）

用 Unity `TextureImporter` **实读**（而非 raw `.meta` 文本），`Assets/Art/Tiles` 下全部 `.png`：

| 贴图 | 尺寸 | 压缩 | Filter | Mipmap | Standalone 覆盖 | 判定 |
|---|---|---|---|---|---|---|
| 01_GrassTiles_SideView_DeepBlue | 1536×1024 | Uncompressed | Point | 关 | 开 / Uncompressed | PASS |
| 02_Rocks | 1484×1060 | Uncompressed | Point | 关 | 开 / Uncompressed | PASS |
| 03_Trees | 1372×1146 | Uncompressed | Point | 关 | 开 / Uncompressed | PASS |
| 04_Plants | 1798×875 | Uncompressed | Point | 关 | 开 / Uncompressed | PASS |
| 05_FencesWalls | 1445×1088 | Uncompressed | Point | 关 | 开 / Uncompressed | PASS |
| 06_Platforms | 1559×1009 | Uncompressed | Point | 关 | 开 / Uncompressed | PASS |
| 07_DecorativeProps | 2170×725 | Uncompressed | Point | 关 | 开 / Uncompressed | PASS |
| DeepBlue_ | 2048×1152 | Uncompressed | Point | 关 | 开 / Uncompressed | PASS |
| DeepBlue_Dirt / EdgeLeft / EdgeRight | 128×128 | Uncompressed | Point | 关 | 开 / Uncompressed | PASS |
| DeepBlue_CornerTL / CornerTR | 140×134 | Uncompressed | Point | 关 | 开 / Uncompressed | PASS |
| ChatGPT Image ×2 | 2172×724 / 1882×836 | Uncompressed | Point | 关 | 未启用（按设计跳过） | 免检 |

**关键更正（对 M00 审计的修正）**：

原文把 `02–07` 各 `.meta` 里的

```yaml
- buildTarget: Standalone
  maxTextureSize: 2048
  textureCompression: 1
  overridden: 0        # ← 关键
```

判成"构建后被 Normal 压缩"。**这是误读**：`overridden: 0` 表示该平台**未启用覆盖**，构建时回落到基础平台设置（当时基础平台本就是 `compression 0 / max 2048~4096`）。实测 `TextureImporter.GetPlatformTextureSettings("Standalone").overridden == false` 证实。

因此：
- **P0-2 实际不存在**（是审计口径问题）；
- **P0-3 半真**：基础 `maxTextureSize` 确为 2048/4096 混用，且 **07_DecorativeProps（2170px）在 2048 档下会被降采样**——这是真问题，已修。

修复动作（`Tools/统一地形纹理导入设置`，幂等）：
1. 基础平台：`Uncompressed` + `maxSize = NextPowerOfTwo(max(w,h))`（128/256/2048/4096）；
2. **显式打开** Standalone / WebGL 覆盖，写成 `overridden: 1` + `Uncompressed`，杜绝后续歧义。

---

## 5. 与 KR2 的对应

| KR2 要求 | M02 覆盖情况 |
|---|---|
| 4 套 RuleTile 定型 | ⏳ M02 完成第 1 套（`RT_GrassSurface`）；`RT_DirtCliff`（M03）/ `RT_RockTerrain`（M04）/ `RT_TownRoad`（M06）待做 |
| 各跑 8 形状 | ✅ 草面 8 形状全通过（§2） |
| 32 用例全通过 | ⏳ 8/32（剩 3 套 × 8） |

---

## 6. 已知问题 / 未完成

| # | 项 | 状态 |
|---|---|---|
| 1 | **逐格重复感（P1-2）** | ⚠️ 未修。每语义仅 1 个变体、`m_Output = Single`。建议 M03 给 `DB_Dirt` / `DB_Grass_C` 各扩 2–3 个变体并改 `Random` |
| 2 | **Play 模式回归** | ⚠️ 未执行（本模块为选块正确性验证；碰撞已在 M01 用 Hero 验证过） |
| 3 | **有 2 个瓦片（`Dirt_BL/BR`）的底部横带与侧带衔接处** | 目视可接受但非完美过渡，8 形状渲染下无可见缺陷；如需更顺滑可在 M03 精修 |
| 4 | **`DB_Dirt_V`（窄柱中段）** | 由程序合成，8 形状 T 口下表现正常；更复杂窄柱形态待 M03 岩石地形时再压测 |
| 5 | **草带状态循环** | `Grass_C` 的环形接缝用"取 1/4 周期处补丁"修复，接缝已不可见；但严格说不是真无缝（是"缝被换到别处且被羽化"）。目视与数值均达标 |

---

## 7. 结论

1. M02 目标达成：**以 128×128 为唯一基准的规范化草地瓦片集 + 12 条规则的 `RT_GrassSurface`** 已落地，8 形状回归全通过。
2. **零删改**：原 5 张 DeepBlue 贴图、`Ground Rule Tile.asset`、`SampleScene`、`TerrainTest` 全部保持原样；新增资源集中在 `Assets/Art/Tiles/DeepBlue/`、`Assets/Art/Tiles/TileAssets/DeepBlue/`、`RT_GrassSurface.asset`、`Assets/Scenes/GrassRuleTest.unity`、`Assets/Editor/` 三个工具脚本。
3. M00 的 P0-2 经复验为**审计误读**，已在文档中更正；P0-3 为真问题且已修。
4. 下一模块 M03 建议：建 `RT_DirtCliff`（草顶↔泥土断面无缝衔接，复用本集 `DB_Dirt_*` 底边/底角），同时顺手把 P1-2（变体随机）做掉。

---

## 8. 复现命令

| 目标 | 命令 |
|---|---|
| 重新合成 12 张瓦片 | `python E:\sprite_scripts\_m02_build_tiles.py` |
| 接缝数值检测 | `python E:\sprite_scripts\_m02_seamcheck.py` |
| 导入 + 建 Tile + 建 RuleTile | Unity 菜单 `Tools/接入DeepBlue地形瓦片集` |
| 重建 8 形状回归场景 | Unity 菜单 `Tools/生成草地8形状回归场景` |
| 统一纹理导入设置 | Unity 菜单 `Tools/统一地形纹理导入设置` |
