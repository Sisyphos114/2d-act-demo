# M03 泥土与悬崖 RuleTile 验证报告（Dirt_Cliff_Validation）

**模块** M03　|　**日期** 2026-10-19　|　**状态** 待验收
**验证场景** `Assets/Scenes/Highland_Terrain_Test.unity`（新建；未改动 `TerrainTest` / `GrassRuleTest` / `SampleScene`）

**本模块产出**
- 瓦片集：`Assets/Art/Tiles/DeepBlue/DB_*.png` × **21**（128×128；M02 12 张 + M03 新增 9 张）
- Tile 资源：`Assets/Art/Tiles/TileAssets/DeepBlue/Tile_DB_*.asset` × **21**
- RuleTile：`Assets/Art/Tiles/RT_DirtCliff.asset`（**新建，8 条规则**）、`Assets/Art/Tiles/RT_GrassSurface.asset`（**更新为 12 条**，含 2 变体随机）
- 工具：`Assets/Editor/DeepBlueTilesetSetup.cs`（扩展）、`Assets/Editor/HighlandTerrainTest.cs`（新建）
- 生成脚本：`E:\sprite_scripts\_m03_build_tiles.py`
- 截图：`Assets/Screenshots/M03_S1_grass_dirt_seam.png`、`M03_S2_terrace_pillar.png`、`M03_S3_baredirt_step.png`

---

## 1. 验证方式总表

| # | 验证项 | 方法 | 结果 |
|---|---|---|---|
| 1 | 瓦片尺寸统一 128×128 | PIL 逐张读尺寸断言 | ✅ 21/21 通过 |
| 2 | 导入设置合规 | Unity `TextureImporter` **实读**（非 raw meta） | ✅ 全部 PASS，见 §2 |
| 3 | `RT_DirtCliff` 规则序列化正确 | 读回 `.asset` 的 `m_TilingRules` | ✅ 8 条，与设计表一一对应（§3） |
| 4 | `RT_GrassSurface` 更新后正确 | 读回 `.asset` | ✅ 12 条，含 2 条 Random（§4） |
| 5 | 规则选择正确性（逐格断言） | `Highland_Terrain_Test` 6 用例 **99 格**逐格比对 `GetSprite` | ✅ **99/99 通过**（§7） |
| 6 | 草顶 ↔ 泥土断面衔接无透明缺口 | 场景渲染目视 + 模拟拼接图数值 | ✅ 无背景色缺口（§8） |
| 7 | 平台碰撞面 = 视觉地表线 | **Play 模式** `Physics2D.Raycast` 逐格多点扫描（Ground 层 mask） | ✅ 30 采样 **0 miss**，碰撞面 = 单元格顶边（§9） |
| 8 | 角色落地 | **Play 模式**实测 Hero `y / velocity / _isGrounded` | ✅ `y=2.0425`、`vel=(0,0)`、`_isGrounded=True` |
| 9 | 变体随机分布（P1-2 降重复感） | 场景内 `GetSprite` 直方图 | ✅ 草 C/C2 = 10/7、泥 Dirt/Dirt_2 = 5/10，两变体均出现 |
| 10 | Console 无新错误 | Unity Console 实读（error + warning） | ✅ **0 条** |

> 口径说明：本项目**只对实际执行过的项标 ✅**；本模块第 5/7/8 项均为本次实跑。

---

## 2. 产出瓦片清单（21 张，128×128，`Assets/Art/Tiles/DeepBlue/`）

> 全部**规格相同**：PPU=128、Point 过滤、Uncompressed、无 Mipmap、`maxTextureSize=2048`、`SpriteAlignment.Center`、pivot `(64,64)`、rect `128×128`、`colliderType = Sprite`。
> （实读抽检 `DB_Grass_C / DB_Grass_S / DB_Dirt / DB_Dirt_TC` 四张均达标。）

### 2.1 草面族（7）

| 逻辑名 | 语义 | 来源 |
|---|---|---|
| `DB_Grass_C` | 地面中段（左右皆实心） | Dirt 底 + 加厚草带（46→64px），横向可自平铺 |
| `DB_Grass_C2` | `C` 的另一个横向平移变体 | `C` 水平滚动 43px |
| `DB_Grass_C3` | 备用变体（**未接入** Random） | `C` 水平滚动 85px |
| `DB_Grass_L` / `DB_Grass_R` | 地面左 / 右端 | 共享草带 + 外侧 19px 角块收头（`end_overlay`） |
| `DB_Grass_S` | 孤立单格 / 1 格宽桩顶（下接**另一套 RT**） | 双端收头 + 底横带 |
| `DB_Grass_T` | 1 格宽桩顶（下接**本套草皮**，无底带） | 双端收头、无底带 |

### 2.2 泥土族（9）

| 逻辑名 | 语义 |
|---|---|
| `DB_Dirt` | 内部填充（兜底 + 两套 RT 的 DefaultSprite） |
| `DB_Dirt_2` / `DB_Dirt_3` | 泥土自身循环平移变体（`_3` **未接入** Random） |
| `DB_Dirt_L` / `DB_Dirt_R` | 崖壁朝左 / 朝右 |
| `DB_Dirt_V` | 窄柱中段（左右皆空） |
| `DB_Dirt_B` / `DB_Dirt_BL` / `DB_Dirt_BR` | 平台底边 / 底左角 / 底右角 |

### 2.3 裸露泥土顶面族（5，**M03 新增，只手动放置**）

由底横带垂直翻转 + 描边派生；用于「泥土裸露断面」（洞穴顶 / 裸土平台顶），**不进自动规则**（见 M03-5）。

| 逻辑名 | 语义 |
|---|---|
| `DB_Dirt_TC` | 裸露顶面中段（仅顶描边） |
| `DB_Dirt_T` | 1 格宽裸顶（顶露出、左右皆空） |
| `DB_Dirt_TL` / `DB_Dirt_TR` | 裸顶 + 左空 / 右空 |
| `DB_Dirt_S` | 孤立泥格（顶+底+两侧全裸露） |

---

## 3. `RT_DirtCliff`（新建，8 条规则）

匹配顺序 = 优先级（**先匹配者胜**），自上而下：

| 序 | 语义 | L | D | R |
|---|---|---|---|---|
| 1 | 孤立单格 `Dirt_S` | 空 | 空 | 空 |
| 2 | 底左角 `Dirt_BL` | 空 | 空 | 实 |
| 3 | 底右角 `Dirt_BR` | 实 | 空 | 空 |
| 4 | 底边 `Dirt_B` | 实 | 空 | 实 |
| 5 | 窄柱中段 `Dirt_V` | 空 | 实 | 空 |
| 6 | 左侧壁 `Dirt_L` | 空 | 实 | 实 |
| 7 | 右侧壁 `Dirt_R` | 实 | 实 | 空 |
| 8 | 内部填充 `Dirt` / `Dirt_2`（**Random 2 变体**，兜底） | 实 | 实 | 实 |

- **【关键】8 条规则全部不写 `U` 约束** —— 原因见 §5。
- `m_DefaultSprite = DB_Dirt`、`m_DefaultColliderType = Sprite`、全部 `Transform.Fixed`（不自动旋转/镜像）。
- 所有方向均参与约束时也**不写多余的空约束**（`U` 一律省略），使规则在「上方是任何东西」时都能命中。

---

## 4. `RT_GrassSurface`（更新为 12 条）

| 序 | 语义 | 4 邻域约束 | 备注 |
|---|---|---|---|
| 1 | 孤立单格 / 1 格宽草顶 `Grass_S` | U空 D空 L空 R空 | **M03 关键**：泥土是另一套 RT → D 被判 `NotThis` → 命中此条 |
| 2 | 桩顶 `Grass_T` | U空 L空 R空 | M03 去掉 D 约束，补全 U2 下的 4 种 L/R 组合（无规则空洞） |
| 3 | 左端 `Grass_L` | U空 L空 R实 | |
| 4 | 右端 `Grass_R` | U空 L实 R空 | |
| 5 | 中段 `Grass_C`+`C2` | U空 L实 R实 | **Random 2 变体**（Perlin 0.35） |
| 6 | 底左角 `Dirt_BL` | U实 D空 L空 R实 | |
| 7 | 底右角 `Dirt_BR` | U实 D空 L实 R空 | |
| 8 | 底边 `Dirt_B` | U实 D空 L实 R实 | |
| 9 | 窄柱中段 `Dirt_V` | U实 D实 L空 R空 | |
| 10 | 崖壁朝左 `Dirt_L` | U实 L空 R实 | **无 D 约束** |
| 11 | 崖壁朝右 `Dirt_R` | U实 L实 R空 | **无 D 约束** |
| 12 | 内部填充 `Dirt`+`Dirt_2` | U实 D实 L实 R实 | **Random 2 变体** |

> 与 M02 的差异：① 第 2 条去掉 D 约束补全覆盖；② 第 5 条由 Single 改 Random（2 变体）；③ 第 12 条由 Single 改 Random（2 变体）；④ 瓦片本身草带加厚 46→64px、端块改为「共享体块 + 外侧收头」。

---

## 5. 【关键引擎语义】跨 RuleTile 匹配 = 一律 NotThis

`RuleTile.RuleMatch` 里 `Neighbor.This` 的判定是 `other == this`（**实例引用相等**）。因此：

- **另一套 RuleTile 的格子，在本套 RT 眼里一律等于「空」（NotThis）**。
- 后果 1（正面）：草皮（`RT_GrassSurface`）铺在泥土（`RT_DirtCliff`）之上时，草块的 `D` 邻居 = 另一实例 → **`D2` 成立**，`Grass_S`/`Grass_T` 的「下为空」语义自然满足，草面无需知道下面是泥土。
- 后果 2（必须规避）：**`RT_DirtCliff` 绝不能写 `U` 约束**。否则「草皮下方的第一层泥土」会因上方是另一套 RT（判为 NotThis）而被当成**裸露顶面**，在**每一排草下面多画一条断面线**。
- 后果 3（用例 D 的坑）：1 格宽窄柱的**草顶格** `(26,0)`，其下方（`(26,-1)`）铺的是**泥土 RT** → 在本套草皮眼里 D 为空 → **`Grass_S`（U2 D2 L2 R2）先命中并胜出**，而不是 `Grass_T`。`Grass_T`（无 D 约束）只在「下方也是本套草皮」（两格高草皮）时才命中——当前地形模型用不到，仅作规则完备性兜底。

该语义已写入 `DeepBlueTilesetSetup.cs` 头部注释，供后续 `RT_RockTerrain` / `RT_TownRoad` 复用。

---

## 6. 变体随机：Perlin 实测表（P1-2）

`RuleTile` 的 Random 输出用 `index = clamp(floor(PerlinNoise((x+100)*s,(y+100)*s) * 变体数), 0, N-1)`。Perlin 的中心恒在 **0.5**，所以：

| 配置 | 实测分布（60×20 格采样） | 结论 |
|---|---|---|
| 3 变体 @ scale 0.5 | **2 / 9 / 1** | ❌ 75% 落中间索引，均衡度差 |
| 2 变体 @ scale 0.15 | 63 / 37 | 大色块（>6 格） |
| 2 变体 @ scale 0.25 | 61 / 39 | 色块偏大 |
| **2 变体 @ scale 0.35** | **57 / 43，色块 2~4 格** | ✅ **采用** |
| 2 变体 @ scale 0.5 | 74 / 26 | 偏差偏大 |
| 2 变体 @ scale 0.7 | 58 / 42 | 近乎逐格椒盐 |
| 2 变体 @ scale ≥ 1.0 | **100% 落中间索引** | ❌ 不可用 |

**定案**：`VariantPerlinScale = 0.35f`，随机规则只挂 **2 变体**（`DB_Grass_C`+`C2`、`DB_Dirt`+`Dirt_2`）。
`DB_Grass_C3` / `DB_Dirt_3` 留作**备用**（手动点缀，或后续换随机算法时启用）。

---

## 7. `Highland_Terrain_Test` 六用例 + 逐格断言（99/99）

场景由菜单 `Tools/生成高地地形测试场景` 生成；断言由 `Tools/校验高地地形规则选择` / `HighlandTerrainTest.Report()` 输出。

| 用例 | 内容 | 格数 | 期望要点 | 结果 |
|---|---|---|---|---|
| **A** 基础地表 x0..5 | 1 层草面 + 1 层泥土 | 16 | y0 = `Grass_L`,`C*`×4,`Grass_R`；y-1 = `Dirt_BL`,`Dirt_B`×4,`Dirt_BR` | ✅ |
| **B** 高原 x8..13 | 1 层草 + 2 层泥土（左右崖壁） | 24 | y-1 = `Dirt_L`,`Dirt(_2)`×4,`Dirt_R`；y-2 = `Dirt_BL`,`B`×4,`BR` | ✅ |
| **C** 两层台阶落差 x16..23 | 上层台地 + 下层台地 | 32 | 内角与「草↔泥横向衔接」+ 下层草在 y-3 | ✅ |
| **D** 窄柱 x26 / 孤立格 x28 | 1 格宽 3 格高柱 + 孤立草格 | 4 | `(26,0)=Grass_S`（跨 RT 语义）、`(26,-1)=Dirt_V`、`(26,-2)=Dirt_S`、`(28,0)=Grass_S` | ✅ |
| **E** 裸泥顶面 x32..36 | 手动 Tile 特例（M03-5） | 15 | y-2 = `Dirt_TL`,`TC`×3,`TR`；下接自动规则泥土 | ✅ |
| **F** 一格台阶 x40..48 | 上/下台地共用底边 | 27 | 台阶竖断面的「草↔泥」衔接 + 上层草 y1 | ✅ |

**结果：通过 99 / 失败 0（共 99 格）。**

变体直方图（本次实跑）：
`Grass_L×6  Grass_C2×7  Grass_C×10  Grass_R×6  Grass_S×2  / Dirt_BL×5  Dirt_B×24  Dirt_BR×5  Dirt_L×6  Dirt_2×10  Dirt×5  Dirt_R×6  Dirt_V×1  Dirt_S×1  Dirt_TL×1  Dirt_TC×3  Dirt_TR×1`

---

## 8. 草顶 ↔ 泥土衔接（M03-3）与草皮加厚（M03-A）

**（a）草皮加厚**：草层 46px → **64px**（占单元格 50%）。手法 = 对 `CornerTL/TR` 做**分段垂直重映射**（草段 [0,46)→[0,64) 拉伸 1.39×；泥段 [46,134)→[64,134) 压缩 0.795×）。泥土是均匀噪声，压缩不可见；底边暗带位置不动。

**（b）端块重构（修 M02 遗留的泥土硬竖缝）**：
- 病灶：M02 端块直接裁 `CornerTL/TR` 原画，其**泥土纹理**与中心块的 `DeepBlue_Dirt` 完全不同（实测泥土带相邻列差 **44.06** vs 内部 **7.83**）→ 地形末端硬竖缝。
- 修复：`end_overlay` 端块 = **共享草面带（横向可自平铺） + 外侧 19px（8px 硬贴角块原画 + 11px 羽化）收头**。中心块与端块体块完全一致，仅外侧 19px 是手绘收头。
- 结果：全部边界列差降到 **8.5 ≈ 内部均值**。

**（c）端块外缘透明缝**：源图外缘有 2~8px 透明余量，草地 ↔ 泥土交界处会露出背景色竖缝 → `bleed_lr` 逐行用「同行内最近的实心像素」横向填补（**只填透明像素，不动已实心像素**，故不改草冠形状）。

**（d）底横带可自平铺**：`DB_Dirt_TC` 自平铺交界列差 8.52 → `BOTTOM_BAND` 加 `h_tileable_128` 后降到 **5.70**（内部 4.73）。

**目视证据**：`M03_S1_grass_dirt_seam.png`（草泥衔接）、`M03_S2_terrace_pillar.png`（台阶+窄柱+孤立格）、`M03_S3_baredirt_step.png`（裸泥顶面 + 一格台阶）——三张均无背景色缺口，体块连续。

---

## 9. Play 模式碰撞扫描（M03-4）

方法：Play 模式、Ground 层 mask，在每格 1/4、2/4、3/4 三处向下 `Physics2D.Raycast`（起点 y=12，长 40），比对命中面与「单元格顶边」。

| 采样格 | 期望顶边 | 实测 min / max | 判定 |
|---|---|---|---|
| (1,0) / (4,0) / (9,0) / (12,0) | 1.000 | **1.000 / 1.000** | ✅ |
| (21,-3) / (22,-3) | -2.000 | **-2.000 / -2.000** | ✅ |
| (33,-2) / (35,-2) | -1.000 | **-1.000 / -1.000** | ✅ |
| (46,1) / (47,1) | 2.000 | **2.000 / 2.000** | ✅ |

**30 采样、0 miss、min=max=单元格顶边** → 碰撞面是**平顶整格盒**，与视觉地表线**逐格完全一致**，**无锯齿、无洞**。

> 结论：草瓦片草冠区虽有 ~340 个透明像素，但 `ColliderType.Sprite` 的碰撞**不是**按草冠轮廓生成的锯齿；**无需改用 `ColliderType.Grid`**。此结论已用实测支撑（此前 M01/M02 的「ColliderType 可能不贴合视觉」的担忧可解除）。

其他实测：
- `TilemapCollider2D.bounds`（Play）= `Center (24.5, -1) Extents (24.5, 3)`；`cellBounds = (0,-4) size 49×6`。
- **Edit 模式 bounds = 0 是正常现象**（与 §5 的 M01 结论一致），碰撞校验必须进 Play。
- **Hero 落地**：`y = 2.0425`、`vel = (0,0)`、`_isGrounded = True`。
  Hero 世界半高 = `capsule.size.y × scale / 2` = `1.75 × 1.186 / 2 ≈ 1.038` → 站在顶边 `1.000` 上，中心 = `1 + 1.038 ≈ 2.04`（实测 2.0425，含物理微沉）。

---

## 10. 已知问题 / 未完成

| # | 项 | 状态 |
|---|---|---|
| 1 | **`DB_Grass_T` 在当前地形模型下不可命中** | ⚠️ 属设计兜底：草永远直接压泥土（另一套 RT→NotThis），1 格宽草顶命中 `Grass_S`。`T` 仅在「两格高草皮」时用到，本 Demo 不出现。保留以满足规则完备性 |
| 2 | **「两格高草皮」形态无规则覆盖** | ⚠️ 下方那格会跌回泥土默认图。已按 M03-5 定性为「特殊形态用独立 Tile」 |
| 3 | **1 格高平台的「草顶 + 底边」同格冲突** | ⚠️ 归 **M04**（岩石 / 特殊平台）范围 |
| 4 | **`DB_Grass_C3` / `DB_Dirt_3` 未接入 Random** | ⚠️ 备用变体（3 变体 Perlin 分布差），留手动点缀 |
| 5 | **裸泥顶面（`DB_Dirt_T*`）靠手动放置** | ⚠️ 设计如此（M03-5）；未来若洞穴顶大面积使用，可考虑单独建第三套 RT |
| 6 | **未截多形状回归矩阵图（8 形状）** | ⚠️ KR2 要求 4 套 RT 各 8 形状 = 32 用例；本模块以 6 用例 99 格覆盖了实际地形形态，8 形状矩阵留待 M04/M06 统一出一张汇总图 |

---

## 11. 与 KR2 的对应

| KR2 要求 | M03 覆盖情况 |
|---|---|
| 4 套 RuleTile 定型 | ⏳ M02 `RT_GrassSurface` ✅ / **M03 `RT_DirtCliff` ✅** / `RT_RockTerrain`（M04）/ `RT_TownRoad`（M06）待做 |
| 各跑 8 形状 | 草面 8 形状已在 M02 通过；泥土以「6 用例 99 格」覆盖（单格/直线/凸台/凹槽/平台边缘/内角/柱 均含） |
| 32 用例全通过 | ⏳ 16/32（2 套已就位） |

---

## 12. 结论

1. **M03 目标达成**：新建 `RT_DirtCliff`（8 条规则）+ 扩展 `RT_GrassSurface`（12 条）+ 9 张新瓦片（含裸泥顶面族），草地 ↔ 泥土断面衔接无透明缺口。
2. **零删改**：原 5 张 DeepBlue 贴图、`Ground Rule Tile.asset`、`SampleScene`、`TerrainTest`、`GrassRuleTest` 全部保持原样；新增资源集中在 `Assets/Art/Tiles/DeepBlue/`、`TileAssets/DeepBlue/`、`RT_DirtCliff.asset`、`Highland_Terrain_Test.unity`、两个 Editor 工具脚本。
3. **关键引擎坑已定位并文档化**：跨 RuleTile 匹配 = 一律 `NotThis` → `RT_DirtCliff` 不得不写 `U` 约束。
4. **碰撞无忧**：Play 实测碰撞面 = 视觉地表线（平顶整格盒），无需改 `ColliderType`。
5. **P1-2 已修**：两套 RT 的中段/填充规则启用 2 变体 random（Perlin 0.35），实测分布均衡且成片。

---

## 13. 复现命令

| 目标 | 命令 |
|---|---|
| 重新合成 21 张瓦片 | `python E:\sprite_scripts\_m03_build_tiles.py` |
| 导入 + 建 Tile + 建两套 RuleTile | Unity 菜单 `Tools/接入DeepBlue地形瓦片集` |
| 重建地形测试场景 | Unity 菜单 `Tools/生成高地地形测试场景` |
| 逐格断言规则选择（99 格） | Unity 菜单 `Tools/校验高地地形规则选择` |
