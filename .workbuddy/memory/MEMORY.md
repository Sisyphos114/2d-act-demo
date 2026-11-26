# 项目长期记忆 · 2D ACT Demo

## 接入班铁律（2026-10-21 起）
- **判断「要不要接」不能只看 `status.json` 的 `state`**：用户会自己改素材（删坏帧、换表）并把
  `status` 重置为 `ready`，也有老文件还是旧 schema（`status: ready`）。一律以
  **outbox `sheet_R/L.png` 与 `Assets/Art/...` 的 md5 是否一致**为准 —— 跑
  `E:/anaconda3/python.exe Tools/pipeline/_intake_check.py` 一条命令出全表。
- **用户手改过的素材，重接时不要跑 `rekey`**（rekey 会拿 mp4 重切，把删帧手术覆盖掉）。
  直接把 outbox 两张表覆盖到 Assets，再跑 `RaiderSetup.RunAll` —— 它按 `build.json` 的
  `frames/cols/rows` 重切，格子数不变时 Clip 时长/状态机都不用改。
- 覆盖顺序固定：`snapshot --tag before-relink-<日期>` → 覆盖表 → RunAll → 敌人 1/0/3/4 菜单链
  → 自检 + 装配检查 → `snapshot --tag auto-<日期>-intake`（新基线，双向可退）。

## 素材口径
- 幕色只认 `build.json` 的 `chroma`（缺省 → green）。哥布林=green（锁定）、掠夺者=blue；
  掠夺者 **Walk 是绿幕拍的**（早于蓝幕切换），已知待拍板项，别自动改。
- 绿皮角色破洞审计常报 2%~9%，**不能靠换绿幕解决**（更差），路线是目检 + 删坏帧 + 回填。
- 体型只认 `actor_scale.json` 的 `bodyType` 档位（哥布林 small 0.8x / 掠夺者 large 1.15x），
  区间只做校验。`json.currentScale` 是旧镜像值，`--sync` 会报假告警「需要调整 scale」，可忽略。
- 哥布林弓手（第 3 角色，蓝幕 / small 0.80x / HP50）：**验收红线是「弓弦自始至终无箭」**——
  10-22 首拍 Attack 就因模型画箭判 fail（prompt 硬禁令压不住），对策是单列「最高优先级禁令——关于箭」
  独立段 + 逐帧目检 contact.png 再接 Unity；箭由代码 spawn（EnemyArrow，未写），帧里有箭=双箭穿帮。

## 箭类素材判定（2026-10-23 接入班修正，推翻「看 contact.png 就够」）
- `contact.png` 每格只有约 170px，**3px 的箭杆会被压成 1px，肉眼看不见** —— 昨夜判定 PASS 的
  弓手 Attack 实际在 13/14/15 帧（松弦瞬间）有一条 82/95/108px 的细暗红杆 + 浅色尖端穿出弓外 20px。
- **正确口径**：① 512 原格 **4× 以上放大逐帧**看；② 量「暗红横杆最长行长度」——干净表 ≤35px
  （Idle 实测最大 32），**>60px 基本就是箭**。
- 两个现有定量工具都抓不到**贴身短箭**：`check_arrow.py`（连通域）只查离体箭，
  前景波动法只抓「飞出去的大箭」（短箭仅占整帧前景 0.3%，4.9% 波动里看不出来）。
- 发现疑似问题**不要擅自回滚**：回滚目标是已判 fail 的旧表（画箭更明显），退回去只会更差 →
  带放大图报给用户拍板「可接受 / 重拍（1 条额度）」。
- **2026-10-24 再次收紧**：阈值 >60px **太宽**，改 **>35px 即可疑**。逐帧实测「单行最长连续暗红像素」
  （Idle 全表 ≤7px / Attack f15=11px / **f16=36px 且伸出弓外约 20px**）→ 真可疑帧是 **f16**，
  不是 10-23 记的 f13~f15。放大图 `Enemy/_outbox/_diag_attack_arrow/_20261024_f16_10x.png`。

## 重切 / 重拍铁律（2026-10-24）
- **新动作切片后必须再跑一次 `rekey.py --shared-base Idle`**：`extract.py` 直出时 `scale_shared=false`、
  `ref_h_px` 取自本动作自身（Attack3 首切 287 vs Idle 289 → scale 0.8188 vs 0.8131），
  直接接进 Unity 会让该动作比其他动作大 0.7%，破掉 10-22 做的比例统一。（Backstep 10-25 已按此办理）
- **`rekey --drop-frames` 后帧数可能不整除**（24 剔 1 → 23，3~12 无因数）：保持 `cols=6`，
  表尾留 1 个空格子 —— **无害**，`SliceGrid` 只按 `build.json` 的 `frames` 造 Sprite。别改 cols。
- **受击类 prompt 的禁令要写成封闭式，别枚举名词**：哥布林 Hurt 第 3 版把橙红细刀线清零后，
  模型换个颜色画成浅灰白斜线（它不认为那叫光效）。正确写法加一句
  「除角色本体与其手持武器外，画面中不出现任何线段/笔触/残影/描边」。
- **重拍前必须先把旧 mp4 挪进 `_archive/`**（改名为 `...-before-reshoot-<原因>.mp4`）：
  10-23 踩过 `batch.py` 复用旧 mp4 的坑。顺序：snapshot → 归档旧 mp4 → 置 `status=failed` → 生成。

## 装配铁律（2026-10-24 接入班，两条都是"自检全绿但游戏里不对"）
- **`RunAll`（重建 prefab）会抹掉 AI Brain**：`GoblinSetup/RaiderSetup/ArcherSetup.RunAll` 重建 prefab 后，
  `Tools/敌人/5` 挂的 `*Brain`/`EnemyPoise`/`EnemySense`/`EnemyMotor` 全没了，哥布林还会被装回废弃 `GoblinNPCAI`。
  自检菜单不报，症状＝进游戏敌人站着不动。**每接一次新素材后必须补跑 `EnemyAIBind.BindAll()`**
  （**已根治 2026-10-25**：三个 RunAll 收尾已自动调 `EnemyAIBind.BindAll()`，当夜实测生效，不用再手动补）。
- **活跃场景要在"每批菜单"前后各查一次**：`BindAll` 内的 `AssetDatabase.Refresh()` 会触发域重载，
  Unity 可能把活跃场景换成别的（10-24 换成 `World_Demo`，不在 EditorBuildSettings 里），
  后续 `MountAll` 就会在错场景根下乱建实例。**只有 SampleScene 进了构建设置**。

## Unity 装配班铁律
- **开局必查 `activeScene.path` 是否 `Assets/Scenes/SampleScene.unity`**：已连续两次踩到
  （10-20 是 `Town_Prefab_Test`、10-23 是 `Town_Demo`），症状是 `find_gameobjects` 搜不到敌人。
  先 `OpenScene` 切回再跑装配链。
- 素材零变化（md5 全 SAME）时**不要重跑三个 `RunAll`**（会重建 prefab），只跑幂等链
  `EnemyMount.MountAll` → `ActorSorting.ApplyAll` → `ActorRig.FitAll` → `ActorScale.ApplyAll`。
- 校验必须自己算，不能只看菜单没报错：父节点 NPCs / Gameplay·1 / box 尺寸与 offset 反推盒底=脚底 /
  localScale 与体型表一致 / 三角色脚底世界 Y 相等（零漂移）/ 每个 Clip `长度×15=帧数`。
- **编译失败时旧 `Assembly-CSharp-Editor.dll` 仍被加载，菜单/自检全绿但跑的是旧代码**（10-24 踩到）。
  判据只有两条：① dll 时间戳比 .cs 新（只在**成功**编译时写）② `grep -a "error CS" Editor.log`
  最近一段为 0（`grep` 不加 `-a` 会因 NUL 字节被当二进制跳过）。修完必须 `refresh_unity(compile=request)`。
- **MCP `execute_code` 动态片段**：`StringBuilder` 要写全 `System.Text.StringBuilder`；
  `Object` 有歧义要写全 `UnityEngine.Object.FindObjectsOfType<GameObject>()`。这是片段问题，别翻项目源码。
- **未修**：`Assets/Editor/PenguinNPCSetup.cs` CS0103（`PrefabPath` vs 实际 `BossPrefabPath`，
  154/191/192/197 行）→ 企鹅 Boss 菜单不可用。属代码班职责，改动会污染 Boss 入口，未擅自改。

## 豆包国内网页版（www.doubao.com，香港号 用户519923）
- **2026-11-11 实名后视频生成可用**（Seedance 2.0 Mini，扣每日免费额度）。13:05 的「体验套餐不可用于创作」
  只对当时未实名的这个号成立，**不要外推**成「国内豆包一律不可用」。
- **上传参考图会静默退出视频生成模式**（切到「图片理解」，出现「解释图片 →」）——
  此时发送走普通对话，模型回「我没办法直接生成…视频文件」，极易误判成权限被禁。
  正确顺序：点「视频生成」→ 上传 → **再点一次「视频生成」** → 确认 chips 有 Seedance → 设参 → 写 prompt → 发送；
  发送后必须看到气泡以「生成视频：」开头，否则就是走错了。
- 参数默认「自动 · 10s」，**不显式设 1:1 · 4s/5s 就会出 10s 废片**；时长滑块 aria 0..11 对应 4..15s。
- 取直链：内容区是内部滚动容器（`window.scrollTo` 无效），滚到底后新视频常未挂 `video`，
  要先点开封面图才出 `currentSrc`；一律真下载算 sha256 查重。
- **`| head -N` 会杀掉常驻 Chrome**（head 关管道 → SIGPIPE → 进程组回收），守候脚本必须 `>> log 2>&1 </dev/null`。
- 本机默认 `python` 缺 `websockets`，一律 `/e/anaconda3/python`。
- **模型档位（2026-11-11 用户定）**：不复杂的动作一律用 **Seedance 2.0 Mini**（默认档、1 倍消耗、
  支持图生图、今日 5 条均为 Mini）；只有「一条出整段多段连招 / 大范围位移转身 / 多拍精确衔接」
  才升到 **2.0 Fast**（1 倍）。面板里 **2.0（2 倍）、2.5（5 倍）带「升级」角标 = 付费档，绝不点**。
  每次发送前回读底部 chip `模型 Seedance 2.x xxx` 确认档位，新会话/新号会回落默认值。
  详见 `Enemy/武士/精灵图_用户制作/_出片排产.md` 第十二节。
- **挥砍方向一律写屏幕坐标**（2026-11-11 定）：prompt 里「自右上向左下」「自右向左」会被模型按屏幕坐标执行，
  结果是砍向角色身后（Heavy / ParryCounter 两条因此判废）。正确写法：先声明「角色面朝画面右，身前=画面右半边」，
  再用「起于画面左上方、落向画面右下方，刀尖停在画面右侧」+ 反向硬禁令 + 「冲突以本条为准」。
- 巨型扇面刃是「劈到底」的模型定式，与 prompt 无关；**定位靠算不靠看**：
  刀刃质心相对身体中心偏移为负 = 朝身后；刀身像素面积 >2.2× 中位 = 扇面刃。定位后单帧替换/drop，不重拍整条。
