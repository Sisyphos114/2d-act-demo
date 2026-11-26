# 2D ACT Demo

Unity 2D 横版动作游戏（第一阶段：战斗系统 + 测试场 + 两类敌人），角色精灵图由 AI 视频流水线产出后接入。

## 仓库用途

私人备份仓库，用于**本地出问题时可回滚**。只存「重建工程必需」的文本与最终美术资源，
不存视频原片、抽帧、生成中间产物（这两块合计约 11GB，靠本地磁盘与 `_outbox` 保留）。

## 目录

| 路径 | 说明 |
|---|---|
| `Assets/` | Unity 工程资源：场景、预制体、脚本、动画、最终精灵图（`Art/`） |
| `Packages/` `ProjectSettings/` | Unity 工程配置，缺了打不开 |
| `Tools/pipeline/` | 素材流水线脚本：抽帧、抠像、切片、重建 meta、体型表、prompt 校验 |
| `Docs/` `Plan/` | 设计文档与排期 |
| `Enemy/` | 敌人设定文档、动作设计、排片总表、出片脚本与 prompt（媒体素材已排除） |
| `.workbuddy/memory/` | 项目工作记忆（每日工作日志 + 长期约定） |

## 排除内容（可再生成，故不占仓库）

- `Library/` `Temp/` `Logs/` `obj/` `UserSettings/`：Unity 自动生成
- `Demo/` `PenguinSpritePipeline/` `_captures/` `Captures/` `outputs/` `_backup/`：视频与渲染中间产物
- `Enemy/_outbox/`：出片结果（sheet / frames / contact）
- `Enemy/_inbox/` 除 `*.py`、`prompts/`、`*.json` 之外的内容：原始视频、抽帧、参考图
- `Assets/Screenshots/`：调试截图

## 恢复方式

```bash
git clone git@github.com:Sisyphos114/2d-act-demo.git
# 用 Unity 2022.3 打开，等待 Library 重建
```

精灵图若需重新生成，走 `Tools/pipeline/` 与 `Enemy/_inbox/` 里的脚本，
prompt 全文在 `Enemy/_inbox/prompts/`。
