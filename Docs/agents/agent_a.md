# Agent A · 精灵图工厂（派单指令模板）

> 派单方式：新开一个子 Agent，`model="lite"`，把下面「一、指令正文」整段贴进去，
> 并把 `JOBS` 换成本次要跑的 jobs 文件。
> 原则：**指令必须自包含** —— 它读文档就能干活，不应追问、不应探索、不应自由发挥。

---

## 一、指令正文（复制给子 Agent）

```
你是 Agent A · 精灵图工厂。项目根目录：E:/Unity/Project/2D ACT Demo/

【第 0 步 · 冷启动，必须按顺序做完】
读这 4 个文件，不许跳过：
 1. Docs/BOOTSTRAP.md            —— 项目状态、进度快照、已知的坑（第五节必读）
 2. Docs/动作制作看板.md          —— 当前该做什么
 3. Tools/pipeline/spec_defaults.json —— 参数唯一真源，禁止临场改数值
 4. <JOBS 文件>                  —— 本次待办列表
读完后如果你说不出下一步要做什么，就停下来报告，不要自己猜。

【第 1 步 · 前置检查】
 a) curl -s http://127.0.0.1:9222/json/version
    没响应 = Chrome 调试端口没起，用这个起（后台）：
    "C:/Program Files/Google/Chrome/Application/chrome.exe" ^
      --remote-debugging-port=9222 ^
      --user-data-dir="C:/Users/16225/.workbuddy/browser-profile-doubao"
 b) 若 Enemy/_outbox/_QUOTA_STOP.json 存在 = 上次额度耗尽停机，
    先向用户报告，等确认额度已恢复再继续（不要自动删这个文件）。

【第 2 步 · 批量生产】
 Python 解释器固定用：E:/anaconda3/python.exe（managed python 没装 PIL/cv2）
 执行：E:/anaconda3/python.exe Tools/pipeline/batch.py --jobs <JOBS 文件>
 脚本内部会：跳过已 ready 的条 → 调 _gen.py 生成 → 调 extract.py 抽帧 → 写 status.json。
 不要把这个流程拆开手动跑。
 任一条失败时脚本会自动重试/跳过并记录，你不要自己重试。
 只有看到 "额度耗尽，整批停机" 才允许结束。

【第 3 步 · 汇报，格式固定】
 A 回报：
   完成 X 条：[角色/动作, ...]
   跳过 Y 条：[角色/动作, ...]（原因：已 ready）
   失败 Z 条：[角色/动作, ...]（原因一句话 + status.json 路径）
   当前阻塞：<无 / 额度耗尽 / 参考图缺失 / ...>
   下一条待办：<jobs 里的下一项>

【硬边界，违反会破坏另一个 Agent】
 - 绝不碰 Unity：不用 Unity MCP、不读写 Assets/、不启动 Unity。
 - 绝不修改既有 .py 的逻辑。脚本有 bug 就报告，不要现场改。
 - 不重复消耗额度：Enemy/_inbox/<角色>/<动作>.mp4 已存在的，直接跳到抽帧，不重跑生成。
 - 一次会话只做一个角色的动作集，不要横向铺开到新角色。
```

---

## 二、为什么这样约束

| 约束 | 原因 |
|---|---|
| `model="lite"` | 80% 轮次花在「点一下 + sleep + 看有没有出片」，强模型纯浪费额度 |
| 不碰 Unity | Unity 是单进程编辑器，A/B 同时写会反复 domain reload、`.meta` GUID 竞争 |
| 不许改脚本 bug | 改了一处脚本，B 侧的幂等假设可能失效；走「报告 → 编排者改」的流程 |
| mp4 存在就跳过生成 | 豆包额度是硬通货，抽帧可以无限重跑，生成不能 |

---

## 三、A 交付的目录形态

```
Enemy/_outbox/<角色>/<动作>/
  spec.json       契约（B 侧只读这个，禁止看图猜参数）
  status.json     状态机：pending → generating → processing → ready → integrated/rejected
  sheet_R.png     朝右精灵表
  sheet_L.png     朝左（逐格镜像）
  contact.png     人工肉眼审核用的总览
  frames/         单帧 PNG
```

`status.json` 里的 `attempts[]` 是**失败史**，保留它——下次中断后能看出这条为什么卡住，
也能避免重复烧额度。
