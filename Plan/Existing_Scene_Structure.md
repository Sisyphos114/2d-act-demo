# M00 · 现有场景结构（Existing_Scene_Structure）

**日期** 2026-10-19（W1-D1）　|　**模块** M00-1 / M00-4　|　**状态** 初版（只读盘点）

---

## 1. 场景清单

| 路径 | 说明 | 处理建议 |
|---|---|---|
| `Assets/Scenes/SampleScene.unity` | **当前主场景**（43 个 GameObject），视差+水+地形+装饰已接入 | 保留，作为「规范样板」 |
| `Assets/副本.unity` | 位于 Assets 根，疑似 SampleScene 副本 | 待确认；确认后移入 `Scenes/` 或删除 |

> 无 TerrainTest / Highland / Desert / Town 场景 —— M01/M05/M08 均需新建。

---

## 2. SampleScene 关键结构

### 2.1 网格与地形
| 对象 | 组件 | 实测参数 |
|---|---|---|
| `Grid` | Grid | CellSize (1, 1, 0)，CellGap (0,0,0)，Layout 0(Rectangle) |
| `Tilemap` | Tilemap + **TilemapCollider2D** | TileAnchor **(0.5, 0.5, 0)**；m_AnimatedTiles {}（无动画瓦片） |

- 场景中 **仅 1 个 Tilemap**（未做前后景分层 Tilemap）。
- GroundRuleTile 的瓦片以 `Tile0 / Tile0 (1) / Tile0 (2)` 命名（由 `GroundTileSetup` 生成）。

### 2.2 视差背景
- 父节点 `ParallaxBackground` → `Sky` / `Cloud` / `FarMountain` / `MidScene`，挂 `Parallax2D.cs`（仅基础视差位移，无循环）。
- 驱动：`CameraFollowPlayer.cs`（跟随 Hero X 轴）。

### 2.3 水系统（已接入，独立于场景线范围）
- `Water` / `WaterBase` / `WaterSurface` / `WaterHighlight` / `WaterFlow` / `WaterGrass` / `WaterUnderMask` / `WaterReflection`。
- 脚本：`WaterUnderMask.cs`（已修 alpha 累乘衰减 bug）、`WaterSurfaceWave.cs`、`WaterReflection.cs`。

### 2.4 装饰与 NPC
- 装饰实例：`Rocks_00`、`Plants_00/29/33`、`Trees_00`、`Fences_07/08`、`Platforms_19`。
- `NPCs` 父节点（臭企鹅 NPC 部署于此）。
- `GroundCheck`（Hero 子物体级地面检测）。

---

## 3. Sorting Layers（`ProjectSettings/TagManager.asset` 实测）

| 顺序 | 名称 | uniqueID | 用途 |
|---|---|---|---|
| 1 | Default | 0 | 兜底 |
| 2 | BG_Sky | 5 | 视差最远层 |
| 3 | BG_Cloud | 6 | 云 |
| 4 | Water | 55267967 | 水体 |
| 5 | BG_Far | 1 | 远景山 |
| 6 | BG_Mid | 2 | 中景城镇 |
| 7 | deco | 396629903 | 装饰物 |
| 8 | Ground | 535485579 | 地形 |
| 9 | Gameplay | 3 | 角色/敌人 |
| 10 | WaterUnderMask | 92964531 | 水下染色 |
| 11 | WaterSurface | 6558157 | 水面 |
| 12 | Foreground | 4 | 前景遮挡 |

- **无独立 Character / Enemy 层**，角色与敌人统一用 `Gameplay`。
- M07/M08 建筑前后遮挡需依赖 `deco` / `Foreground` + Sorting Order 组合。

---

## 4. 物理层与碰撞

| 项 | 值 |
|---|---|
| Layer 4 | `Water` |
| Layer 8 | `Ground` |
| LayerCollisionMatrix | **全 1（所有层两两互碰）** |
| Gravity | (0, -9.81) |
| Queries Hit Triggers | 开 |

> 全互碰是默认配置；单向平台（Platform Effector 2D）与水下触发器在 M04 需按需调整碰撞矩阵。

---

## 5. 资产侧现状（详见 `Scene_Asset_Audit.md`）

| 项 | 数量 |
|---|---|
| RuleTile | 1（`Ground Rule Tile`，5 规则） |
| Tile 资产 | 2（`Tile_Grass_0/1`） |
| Prefab | 3（`Player`、`Goblin`、`KickSpeedLine`）→ **环境/建筑 Prefab = 0** |
| 已切片精灵 | ≈211（草地 67 + 装饰 144） |

---

## 6. 与目标的差异（M00-8 差异记录）

| # | 现状 | 目标 | 处理 |
|---|---|---|---|
| D1 | 任务书写 32×32 / PPU32 | 现状 128 / 1×1 | **不改**（决策记录：按工程现状偏离） |
| D2 | 1 个 RuleTile，5 规则 | 4 套 RuleTile，32 用例回归 | M02–M06 |
| D3 | 3 个 Prefab，无环境/建筑 | ≥18 个可复用 Prefab | M07 |
| D4 | 无 TerrainTest/Highland/Town 场景 | 3 张新场景 | M01/M05/M08 |
| D5 | 02–07 图集平台压缩覆盖 | 无压缩 | M02/M04 |
| D6 | 无单向平台/可破坏地形接口 | M04 需预留 | M04 |

---

## 7. 施工风险（对齐方案 §8）

- **R5 改场景 YAML 风险**：改前备份；优先用 MCP 直控或 `Assets/Editor/Tools 一键…` 幂等构建器，禁止手改 YAML。
- **Unity MCP 可用 —— 2026-10-19 复核修正（原结论有误）**：
  - 首次探测 `mcp_Unity_manage_scene` 返回 `No Unity Editor instances found`，据此误判为「不可用」。**该错误由 MCP 服务器自身抛出，说明 Trae→MCP 链路本身是通的**，只是当时 Unity 编辑器侧 Session 尚未注册完成 → 属**瞬态**。
  - 复核结果：`telemetry_ping` → `telemetry ping queued`（success）；`telemetry_status` → success；`get_loaded_scenes` → `SampleScene`（23 root objects，isActive）。
  - 实测配置（见用户截图）：Transport = **Stdio**　|　Unity Socket Port **6400**　|　**Session Active (2D ACT Demo)**　|　Client = **Trae（Configured）**。
- **决策（替代原「MCP 不可用」结论）**：MCP 直控**优先**用于场景 / Tilemap / Prefab 创建；`Tools 一键` 脚本保留作**幂等与批量构建**。探测失败应先**重试**再判定，不得直接下「不可用」结论。
