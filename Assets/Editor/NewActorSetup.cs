using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.U2D;
using UnityEditor.U2D.Sprites;
using UnityEngine;

/// <summary>
/// 2026-11-09 新角色装配（幂等）：奶蛙 / 哥布林热气球投弹手。
///
/// 链路（与项目既有 Tools/敌人/0~5 完全同一套）：
///   切 512 格精灵表 → 建/更新 prefab → ActorSorting(Gameplay/1)
///   → ActorRig(按像素拟合碰撞箱，绝不手填) → ActorScale(按传统种族档：奶蛙 huge 1.60x / 投弹手 boss 2.50x，均 elite)
///   → EnemyMount(放进场景，脚底贴地) → 三套自检。
///
/// 素材来自 `Enemy/_outbox/<角色>/<动作>/sheet_R.png`（蓝幕抠像后 RGBA，
/// 4 列 × 512 格、脚底 127px、PPU 128），朝左靠 SeedanceActor.flipX，
/// `sheet_L.png` 不进 Unity。
///
/// **幂等是硬要求**（Agent 分工契约 §4）：重复跑不产生第二份 prefab / clip，
/// 也不会把已挂好的 Brain 抹掉 —— 组件一律「有就复用、没有才加」。
/// clip 到齐后只要把新 ActionDef 加进 Actors，重跑本菜单即可追加。
///
/// 菜单：Tools/敌人/12 - 生成新角色 prefab（幂等）
///       Tools/敌人/13 - 新角色接入全链（幂等）
/// </summary>
public static class NewActorSetup
{
    private const float PPU = 128f;
    private const int CELL = 512;
    private const int EnemyLayer = 10;      // PhysicsLayers.EnemyLayer

    private class ActionDef
    {
        public string dir;
        public string clip;
        public float fps;
        public bool loop;
        public ActionDef(string d, string c, float f, bool l) { dir = d; clip = c; fps = f; loop = l; }
    }

    /// <summary>
    /// 基础左右移动配置：null = 该角色保持骨架期原地表演。
    /// 2026-11-13：奶蛙也挂了 locomotion（用户要求 Walk/Run/Jump 补移动逻辑），
    /// 目前三个角色全部有基础移动。真源在这里，重跑全链幂等刷回同一组值。
    /// </summary>
    private class LocomotionDef
    {
        public bool flying;
        public float patrolCenterOffsetX;
        public float patrolRange;
        public float walkSpeed;
        public float runSpeed;
        public bool alternateWalkRun;
        public string walkClip;
        public string runClip;
        public string[] oneShotClips;
        public float oneShotInterval;
        public float oneShotHold;
        public bool cliffGuard;
        // 真跳跃（2026-11-13）：默认关闭，武士/投弹手保持原来的「站定播一次性动画」演示。
        // 奶蛙开：起跳给 velocity.y 冲量，空中播 Jump clip，落地切回走/跑。
        public bool realJump;
        public float jumpVelocity;
        public float jumpInterval;
        public string jumpClip;
        // 连招演示：每项是逗号分隔的 clip 名（按顺序连播），空 = 不演示连招
        public string[] comboSequences;
        public float comboLinkAt = 0.8f;
    }

    /// <summary>
    /// 独立武装件（不画在角色帧里的刀/鞘/盾）。
    ///
    /// 为什么走这条路而不是把刀画进帧里：浣熊的 9 条动作是按「空手浪人」设计的
    /// （Attack1 爪击 / Attack2 尾扫 / Attack3 跃击），基准图明确不带刀。
    /// 补刀有两种代价：刀画进帧 = 9 条全部重出；独立挂载 = 只出一张刀贴图。
    /// 用户 2026-11-17 选定独立挂载，刀作为**造型件**常驻腰侧，不参与攻击演出。
    ///
    /// 对位靠"同格画布"：贴图 512x512、pivot (0.5,0.5)、PPU 128，与 sheet 切片完全一致，
    /// 所以 basePx=0 就精确贴合，flipX 也绕同一根竖轴镜像（见 WeaponAttach 注释）。
    /// 蹲下/前倾会改变腰线位置，靠 offsetsPx 逐条回正。
    /// </summary>
    private class WeaponDef
    {
        public string png;
        public string childName = "Weapon";
        public int orderOffset = 1;
        public Vector2 basePx = Vector2.zero;
        public string[] clips = new string[0];
        public Vector2[] offsetsPx = new Vector2[0];
        // 大幅腾空/下蹲 clip 的逐帧偏移：腰线逐帧跨度 >30px 时单个 clip 偏移贴不住。
        // 每条的 px 是「该帧的绝对目标偏移」（相对 Idle 基准），命中即接管、不再叠加 clip 中位。
        public FrameOffDef[] frameOffsets = new FrameOffDef[0];
        // 整段隐藏武装件的 clip（趴地/倒地：身体横过来，静态刀无法跟着旋转 90°，干脆不显示）。
        public string[] hiddenClips = new string[0];
    }

    private class FrameOffDef
    {
        public string clip;
        public int frame;
        public Vector2 px;
    }

    private class ActorDef
    {
        public string prefab;
        public string artRoot;
        public string displayName;
        public string prefix;
        public float maxHp;
        public string idleClip;
        public string specialClip;
        public float specialInterval;
        public float specialDuration;
        public bool flying;
        public bool spriteFacesLeft;      // true = 原始帧角色整体朝画面左（武士 = false，朝右）
        public string[] oppositeBodyFacingClips;  // 原始帧朝向与基准相反的 clip（武士只有 Tsuki）
        public bool playDeathClip;         // true = 挂 SeedanceDeathClip，死亡时播 Death 并定格末帧
        public bool playHurtClip;          // true = 挂 SeedanceHurtClip，受击时播 Hurt（骨架期角色专用）
        public ActionDef[] actions;
        public LocomotionDef locomotion;   // null = 原地表演，不挂基础移动
        public WeaponDef weapon;           // null = 无独立武装件
    }

    private static readonly ActorDef[] Actors =
    {
        new ActorDef
        {
            prefab = "Assets/Prefabs/Naiwa.prefab",
            artRoot = "Assets/Art/Enemy/奶蛙",
            displayName = "奶蛙",
            prefix = "Naiwa",
            maxHp = 45f,
            idleClip = "Idle",
            specialClip = "Laugh",       // 大笑必闭眼，16 帧全闭环
            specialInterval = 5f,
            specialDuration = 3f,
            flying = false,
            // 2026-11-13 用户定：Walk/Run/Jump 都要做，否则没有移动逻辑（推翻设计文档里「Walk 暂缓」）。
            // Idle 必须是第 0 项：BuildOne 拿 actions[0] 的帧当 SpriteRenderer 默认 sprite。
            // 缺表时 BuildOne 会跳过该条并告警，所以 Walk/Run/Jump 出片到位前重跑装配不会报错。
            // 2026-11-14 用户定：整体动作偏快 → 全线降一档帧率；「摆架势」额外放慢
            // （12f@8fps = 1.5s，NaiwaAI.stanceDuration 同步对齐，让架势播完再突进）。
            // 只改 fps，不改帧数 / 帧序 / .meta 切片；招式判定一律走 DurationOf/FpsOf，别写死秒数。
            actions = new[]
            {
                new ActionDef("Idle",   "Idle",   10f, true),
                new ActionDef("Walk",   "Walk",   10f, true),
                new ActionDef("Run",    "Run",    11f, true),
                new ActionDef("Jump",   "Jump",   10f, false),
                new ActionDef("Stance", "Stance",  8f, false),   // 末帧保持 = 锁定架势；放慢到 1.5s
                new ActionDef("Laugh",  "Laugh",   9f, true),
                new ActionDef("Hurt",   "Hurt",   10f, false),
                new ActionDef("Death",  "Death",  10f, false),
            },
            // 巡逻中心左移 1u → [7, 9]，和投弹手 [9.8, 12.2]、武士 [12.8, 15.2] 错开不叠精灵。
            // oneShotClips 留空：Jump 改走 realJump 物理，不做「站定播动画」的假跳。
            locomotion = new LocomotionDef
            {
                flying = false,
                patrolCenterOffsetX = -1.0f,
                patrolRange = 1.0f,
                walkSpeed = 0.9f,
                runSpeed = 1.8f,
                alternateWalkRun = true,
                walkClip = "Walk",
                runClip = "Run",
                oneShotClips = new string[0],
                oneShotInterval = 7f,
                oneShotHold = 1.0f,
                cliffGuard = false,
                // 11-14 用户反馈「奶蛙突然又悬空了」：逐帧探针确认是每 7s 一次的自动真跳跃
                // （clip=Jump 时脚底离地峰值 0.657u），不是脚位。关掉自动跳，Jump clip 与
                // 参数都保留，以后要做「受击/落地触发跳」时把这里改回 true 即可（同步 prefab）。
                realJump = false,
                jumpVelocity = 7.5f,
                jumpInterval = 7f,
                jumpClip = "Jump",
            },
        },
        new ActorDef
        {
            prefab = "Assets/Prefabs/Bomber.prefab",
            artRoot = "Assets/Art/Enemy/哥布林热气球投弹手",
            displayName = "哥布林热气球投弹手",
            prefix = "Bomber",
            maxHp = 35f,
            idleClip = "IdleHover",
            specialClip = "Draw",        // 不循环，播完停在末帧 = Reveal 托举姿势
            specialInterval = 5f,
            specialDuration = 1.5f,      // 与四色光 Reveal 金光最长展示一致
            flying = true,
            // 2026-11-14 A 档：把 11-12 Dola 出的 Rest/Throw/Crash 与 11-13 豆包 Hurt v3
            // 一起接进来（看板 9.9 / 9.16）。实际出片是 4 列 12/16 帧，不是设计表里的
            // 5 列 20/24/30 帧；fps 按设计时长折算，让 DurationOf() 直接对齐设计：
            //   Rest 12f@8=1.5s 循环 / Throw 12f@12=1.0s / Crash 16f@8=2.0s / Hurt 16f@15=1.07s
            // Death 按设计复用 Crash 末段，但本轮**不接**：BuildOne 的 loaded 以 png 路径为 key，
            // 两条 ActionDef 指向同一张 Crash 表会被 Slice() 连切两次、第二次把 sprite 名
            // 覆盖成 BomberDeath_*，Crash 自己的帧引用就失效了；且骨架期 fullAI=false 的
            // SeedanceBrain 不会自动播 Death。留到 B 阶段写 BomberAI 时再决定别名方案。
            // 本轮纯装配：locomotion.oneShotClips 仍是 { "Draw" }，不碰玩法节奏。
            actions = new[]
            {
                new ActionDef("IdleHover", "IdleHover", 12f, true),
                new ActionDef("Draw",      "Draw",      12f, false),
                new ActionDef("Rest",      "Rest",       8f, true),
                new ActionDef("Throw",     "Throw",     12f, false),
                new ActionDef("Crash",     "Crash",      8f, false),
                new ActionDef("Hurt",      "Hurt",      15f, false),
            },
            // 空中左右飘：没有行走 clip，移动时保持 IdleHover；周期性举炸弹（Draw 末帧托举）。
            // 巡逻区间 [9.8, 12.2]，与武士 [12.8, 15.2] 错开，避免气球吊篮盖住武士。
            locomotion = new LocomotionDef
            {
                flying = true,
                patrolCenterOffsetX = 0f,
                patrolRange = 1.2f,
                walkSpeed = 0.85f,
                runSpeed = 0.85f,
                alternateWalkRun = false,
                walkClip = "",
                runClip = "",
                oneShotClips = new[] { "Draw" },
                oneShotInterval = 5.5f,
                oneShotHold = 1.35f,
                cliffGuard = false,
            },
        },
        // ---- 2026-11-11 武士（用户自制绿幕精灵表 → 统一 Idle 基准出片 → 循环剪辑）----
        // 素材：Assets/Art/Enemy/武士/<Clip>/sheet_R.png，全部 4 列 × 512 网格。
        // 循环类(Idle/Walk/Run) loop=true；一次性类(Jump/ParryGuard/ParryCounter/LightB/LightC/Heavy)
        // loop=false，末帧均回到收刀站姿，可平顺接回 Idle。
        // 2026-11-11 21:51 用户全部验收通过 → 本轮把 12 条 clip 一次接齐：
        //   · 攻击四件套 LightA/LightB/LightC/Heavy（LightA 来自 Dola 线，其余来自香港号）
        //   · ParryGuard/ParryCounter（ParryCounter 用 v2：起手不重新蓄力、横扫全程水平）
        //   · Fall/Landing（Dola 线，同一套归一化：ref_h × scale 全部 = 235，与香港号 9 条等高）
        // Landing 轻重不拆两条 clip，按落距在运行时选播放区间（武士_动作设计.md 第九节）。
        new ActorDef
        {
            prefab = "Assets/Prefabs/Samurai.prefab",
            artRoot = "Assets/Art/Enemy/武士",
            displayName = "武士",
            prefix = "Samurai",
            maxHp = 60f,
            idleClip = "Idle",
            specialClip = "Walk",        // 周期性演示循环行走，回到 Idle 仍可无限循环
            specialInterval = 4f,
            specialDuration = 2f,
            flying = false,
            // 2026-11-12 16:4x 实机定位「斩击方向反了」：原材料是「身体 + 武器一起朝画面右」，
            // 只有 Tsuki（突刺）是朝左。判据（逐帧数值 + 代表帧目检，Tools/pipeline/_diag_facing.py）：
            //   · LightA/B/C、Heavy、ParryGuard、ParryCounter 的刀身伸向画面右、披风甩在左后方；
            //   · Idle/Walk/Run 同样朝右（之前的「倒着走」就是基准设成 true 造成的）；
            //   · Tsuki 接触帧刀身向左伸到 x=7、披风甩在右后方 —— 只有它朝左。
            // 所以基准 = false（朝右），oppositeBodyFacingClips 只列 Tsuki。
            // ⚠ 上一轮按「刀尖朝左」设 true 是错的：腰前横持的刀尖朝向不等于身体朝向，
            //    结果所有斩击都被镜像成「砍向身后」。
            spriteFacesLeft = false,
            oppositeBodyFacingClips = new[] { "Tsuki" },
            actions = new[]
            {
                new ActionDef("Idle",        "Idle",        12f, true),
                new ActionDef("Walk",        "Walk",        12f, true),
                new ActionDef("Run",         "Run",         14f, true),
                new ActionDef("Jump",        "Jump",        12f, false),
                new ActionDef("Fall",        "Fall",        12f, true),    // 下落期间循环，落地才切走
                new ActionDef("Landing",     "Landing",     12f, false),   // 轻重两条共用一个 clip，播放区间按落距选
                new ActionDef("LightA",      "LightA",      12f, false),   // 12 帧 / 1.0s
                new ActionDef("LightB",      "LightB",      12f, false),   // 12 帧 / 1.0s
                new ActionDef("LightC",      "LightC",      12f, false),   // 16 帧 / 1.33s
                new ActionDef("Heavy",       "Heavy",       12f, false),   // 16 帧 / 1.33s
                new ActionDef("ParryGuard",  "ParryGuard",  12f, false),
                new ActionDef("ParryCounter","ParryCounter",12f, false),
                // 2026-11-12 补：源片是 10s，已在帧层面剪掉重复/举刀段（等效 2.9~3.2s），
                // 不重生成、不烧额度。受击/突刺走 15fps 快速播放，阵亡留 12fps 让末尾定格看得清。
                new ActionDef("Hurt",        "Hurt",        15f, false),
                new ActionDef("Tsuki",       "Tsuki",       15f, false),
                // Death 2026-11-12 18:2x 重抽：旧版只取了源片 60–115 帧，正好把「继续下沉到跪定」
                // 的后 50 帧剪掉，实机看着像没播完。现取 60–165 帧（h 286→238）抽 16 帧，
                // 覆盖 站立→翻刀→下沉→单膝跪地 全过程，16 帧 @12fps = 1.33s。
                new ActionDef("Death",       "Death",       12f, false),
            },
            // 一趟 Walk、下一趟 Run（折返换档），周期性站定演示连招 / 跳跃。
            // 中心右移 1.5 → [12.8, 15.2]，和投弹手拉开，实机里能看清整条动作。
            locomotion = new LocomotionDef
            {
                flying = false,
                patrolCenterOffsetX = 1.5f,
                patrolRange = 1.2f,
                walkSpeed = 1.25f,
                runSpeed = 2.6f,
                alternateWalkRun = true,
                walkClip = "Walk",
                runClip = "Run",
                oneShotClips = new string[0],        // 全走下面的连招演示，不再单条轮播
                oneShotInterval = 6f,
                oneShotHold = 1.25f,
                cliffGuard = false,
                // 四套轮换：三连斩整链 → 反技链 → 蓄力斩 → 跳跃→下落→落地。
                // 中间段播到 80%（后摇过半）切下一段，与「后摇后 50% 输入接下段」同一条规范。
                comboSequences = new[]
                {
                    "LightA,LightB,LightC",
                    "ParryGuard,ParryCounter",
                    "Heavy",
                    "Jump,Fall,Landing",
                },
                comboLinkAt = 0.8f,
            },
        },
        // ---- 2026-11-15 Wave1 第 1 批：骷髅兵（03 号）----
        // 素材：Enemy/_outbox/骷髅兵/<动作>/sheet_R.png，全部 12 帧 / 4 列 × 3 行 / 512 格。
        // 出片 prompt 统一写「角色面朝画面右」→ spriteFacesLeft=false，6 条同向，无反向 clip。
        // **Death 未出**（当日额度尽），actions 先不写；播出片后加一条 ActionDef 重跑本菜单即可。
        // 骨架期 fullAI=false：不配招式、不打空气；Attack 只作为 locomotion 周期演示播出。
        new ActorDef
        {
            prefab = "Assets/Prefabs/Skeleton.prefab",
            artRoot = "Assets/Art/Enemy/骷髅兵",
            displayName = "骷髅兵",
            prefix = "Skeleton",
            maxHp = 30f,
            idleClip = "Idle",
            specialClip = "Attack",     // 周期性演示一次挥砍（末帧回站姿）
            specialInterval = 4.5f,
            specialDuration = 1.0f,
            flying = false,
            spriteFacesLeft = false,
            // Death 出片时角色是**扑向画面左**倒地（其余 6 条都朝画面右），
            // 按「prompt 写哪个朝向就出哪个朝向」的老规律，这条要单独取反基准。
            oppositeBodyFacingClips = new[] { "Death" },
            playDeathClip = true,
            actions = new[]
            {
                new ActionDef("Idle",   "Idle",   12f, true),
                new ActionDef("Walk",   "Walk",   12f, true),
                new ActionDef("Run",    "Run",    12f, true),
                new ActionDef("Jump",   "Jump",   12f, false),
                new ActionDef("Attack", "Attack", 12f, false),
                new ActionDef("Hurt",   "Hurt",   12f, false),
                // 16 帧 @12fps ≈ 1.33s；loop=false → 播完停在末帧（一堆白骨）
                new ActionDef("Death",  "Death",  12f, false),
            },
            // 巡逻中心 [6.2, 7.8]：与奶蛙 [8,10] / 投弹手 [9.8,12.2] / 武士 [11.3,13.7] 错开，
            // 也不压住玩家出生点 x=6.0。notJump：骨架期不自动跳，避免验收时被误判成跳帧异常。
            locomotion = new LocomotionDef
            {
                flying = false,
                patrolCenterOffsetX = 0f,
                patrolRange = 0.8f,
                walkSpeed = 1.0f,
                runSpeed = 2.0f,
                alternateWalkRun = true,
                walkClip = "Walk",
                runClip = "Run",
                oneShotClips = new[] { "Attack" },
                oneShotInterval = 4.5f,
                oneShotHold = 1.0f,
                cliffGuard = false,
                realJump = false,
                jumpVelocity = 7f,
                jumpInterval = 6f,
                jumpClip = "Jump",
            },
        },
        // 2026-11-18 Wave1 09 浣熊浪人：绿幕、斗笠压眼、基准图无刀、素材朝画面右。
        // 9 条动作全部到片并接入：Idle / Walk / Run / Jump / Attack1（爪击）/ Attack2（尾扫）/
        // Attack3（跃击）/ Hurt（受击）/ PhaseShift（倒地捡帽起身）。
        // PhaseShift 全程趴地、静态刀无法跟随 → weapon.hiddenClips 整段隐藏刀。
        // 2026-11-18 实机行为全接入（仍 fullAI=false，不走武士那套专属战斗 AI）：
        //   Jump 真跳 / Attack1-3 三段连招 / PhaseShift 单动作轮播 / Hurt 由受击事件真触发。
        // Death 未出 → playDeathClip 保持 false，挂了 SeedanceDeathClip 会去播不存在的 clip。
        new ActorDef
        {
            prefab = "Assets/Prefabs/Raccoon.prefab",
            artRoot = "Assets/Art/Enemy/浣熊浪人",
            displayName = "浣熊浪人",
            prefix = "Raccoon",
            maxHp = 40f,
            idleClip = "Idle",
            specialClip = "Attack1",
            specialInterval = 4.5f,
            specialDuration = 1.0f,
            flying = false,
            spriteFacesLeft = false,     // 与 03/04 一致：素材朝画面右
            playHurtClip = true,         // 受击时播 Hurt（骨架期无其他组件会播）
            actions = new[]
            {
                new ActionDef("Idle",    "Idle",    12f, true),
                new ActionDef("Walk",    "Walk",    12f, true),
                new ActionDef("Run",     "Run",     12f, true),
                new ActionDef("Jump",    "Jump",    12f, false),
                new ActionDef("Attack1", "Attack1", 12f, false),
                new ActionDef("Attack2", "Attack2", 12f, false),
                new ActionDef("Attack3", "Attack3", 12f, false),
                new ActionDef("Hurt",    "Hurt",    12f, false),
                new ActionDef("PhaseShift", "PhaseShift", 12f, false),
                // 2026-11-21 持刀动作：拔刀斩 + 连招2（二连斩）。
                // 帧里自带刀 → weapon.hiddenClips 整段隐藏独立刀贴图，不叠两把。
                new ActionDef("IaiSlash", "IaiSlash", 12f, false),
                new ActionDef("Combo2",   "Combo2",   12f, false),
                // Combo3（空中翻滚落地斩）：抽帧 scale 260（不是 300）——这一条整段腾空 + 平面内翻滚，
                // 用 300 会让 7 帧的刀尖/斗笠顶出 512 格上边被切。260 只剩 1 帧轻微贴顶，尺寸差 13% 运动中看不出来。
                new ActionDef("Combo3",   "Combo3",   12f, false),
            },
            // 2026-11-17 摆位在玩家出生点 x=14.64 右侧的 x=17（见 EnemyMount 条目注释）：
            // 相机 Play 时跟玩家 X → 可见 x∈[9.02,20.27]，地面 y=1.0 铺到 x≈20.6，
            // 与 x≥23 的奶蛙/投弹手/武士、x=7 的骷髅兵都不叠精灵。
            locomotion = new LocomotionDef
            {
                flying = false,
                patrolCenterOffsetX = 0f,
                patrolRange = 0.8f,
                walkSpeed = 1.0f,
                runSpeed = 2.0f,
                alternateWalkRun = true,
                walkClip = "Walk",
                runClip = "Run",
                // 2026-11-18 完整动作接入：连招 ↔ 单动作轮流（locomotion 已改成交替触发）。
                // Attack1/2/3 串成三段连招；PhaseShift（倒地捡帽）作为单动作演示交替播。
                // Hurt 不放这里（不能平白无故自己受击），由 SeedanceHurtClip 订阅 OnDamaged 真触发。
                oneShotClips = new[] { "PhaseShift" },
                oneShotInterval = 6f,
                oneShotHold = 3.2f,           // PhaseShift 32帧@12fps≈2.7s，留足别掐断
                cliffGuard = false,
                realJump = true,              // Jump 真跳：物理冲量 + 滞空播 clip + 落地切回
                jumpVelocity = 7f,
                jumpInterval = 9f,
                jumpClip = "Jump",
                comboSequences = new[] { "Attack1,Attack2,Attack3", "IaiSlash,Combo2,Combo3" },
                comboLinkAt = 0.8f,
            },
            // 2026-11-17 用户定：武士刀做**独立精灵件**挂腰侧，不重出 9 条动作。
            // 贴图由 Tools/pipeline/make_katana.py 生成（零额度、同格坐标、调色板与角色一致）。
            // clipOffsets 的来历：用「白道服下摆最低点」当腰带线做逐帧统计，
            //   Idle 277 / Walk 279 / Run 282 / Attack1 307（下蹲）→ 相对 Idle 的差值
            //   换算成 Unity 像素偏移（y 向上为正）。Attack1 蹲得最狠，必须 -28 回正。
            weapon = new WeaponDef
            {
                png = "Assets/Art/Enemy/浣熊浪人/_weapon/katana_sheathed.png",
                childName = "Weapon_Katana",
                orderOffset = 1,          // 压在身体之上（刀挂在近侧，柄会盖住一点手臂）
                basePx = Vector2.zero,    // 同格画布，无需基准偏移
                clips = new[] { "Walk", "Run", "Attack1", "Attack2", "Hurt" },
                offsetsPx = new[]
                {
                    new Vector2(2f, -2f),
                    new Vector2(3f, -6f),
                    new Vector2(10f, -28f),
                    new Vector2(5f, -10f),   // Attack2 腰线中位 287（下移10），跨度仅13px 用单偏移够
                    new Vector2(3f, -14f),   // Hurt 腰线中位 291（下移14），跨度18px 用单偏移够
                },
                // Jump(跨度47px) / Attack3(跨度70px) 腾空帧腰线剧烈起伏，单偏移贴不住 → 逐帧接管。
                // 数据由白道服下摆最低点逐帧量出，y偏移=-(该帧腰线y - Idle基准277)，x 沿用 0。
                frameOffsets = new[]
                {
                    // Jump 逐帧腰线→刀偏移
                    new FrameOffDef { clip = "Jump", frame =  0, px = new Vector2(0f,   -2f) },
                    new FrameOffDef { clip = "Jump", frame =  1, px = new Vector2(0f,   -7f) },
                    new FrameOffDef { clip = "Jump", frame =  2, px = new Vector2(0f,  -27f) },
                    new FrameOffDef { clip = "Jump", frame =  3, px = new Vector2(0f,   18f) },
                    new FrameOffDef { clip = "Jump", frame =  4, px = new Vector2(0f,    0f) },
                    new FrameOffDef { clip = "Jump", frame =  5, px = new Vector2(0f,  -17f) },
                    new FrameOffDef { clip = "Jump", frame =  6, px = new Vector2(0f,  -14f) },
                    new FrameOffDef { clip = "Jump", frame =  7, px = new Vector2(0f,  -26f) },
                    new FrameOffDef { clip = "Jump", frame =  8, px = new Vector2(0f,  -29f) },
                    new FrameOffDef { clip = "Jump", frame =  9, px = new Vector2(0f,  -25f) },
                    new FrameOffDef { clip = "Jump", frame = 10, px = new Vector2(0f,   -1f) },
                    new FrameOffDef { clip = "Jump", frame = 11, px = new Vector2(0f,   -1f) },
                    // Attack3 逐帧腰线→刀偏移
                    new FrameOffDef { clip = "Attack3", frame =  0, px = new Vector2(0f,   -2f) },
                    new FrameOffDef { clip = "Attack3", frame =  1, px = new Vector2(0f,  -21f) },
                    new FrameOffDef { clip = "Attack3", frame =  2, px = new Vector2(0f,  -26f) },
                    new FrameOffDef { clip = "Attack3", frame =  3, px = new Vector2(0f,  -27f) },
                    new FrameOffDef { clip = "Attack3", frame =  4, px = new Vector2(0f,  -29f) },
                    new FrameOffDef { clip = "Attack3", frame =  5, px = new Vector2(0f,  -31f) },
                    new FrameOffDef { clip = "Attack3", frame =  6, px = new Vector2(0f,   25f) },
                    new FrameOffDef { clip = "Attack3", frame =  7, px = new Vector2(0f,   14f) },
                    new FrameOffDef { clip = "Attack3", frame =  8, px = new Vector2(0f,   14f) },
                    new FrameOffDef { clip = "Attack3", frame =  9, px = new Vector2(0f,   14f) },
                    new FrameOffDef { clip = "Attack3", frame = 10, px = new Vector2(0f,   13f) },
                    new FrameOffDef { clip = "Attack3", frame = 11, px = new Vector2(0f,   21f) },
                    new FrameOffDef { clip = "Attack3", frame = 12, px = new Vector2(0f,  -45f) },
                    new FrameOffDef { clip = "Attack3", frame = 13, px = new Vector2(0f,  -40f) },
                    new FrameOffDef { clip = "Attack3", frame = 14, px = new Vector2(0f,  -10f) },
                    new FrameOffDef { clip = "Attack3", frame = 15, px = new Vector2(0f,   -2f) },
                },
                // PhaseShift（被打倒→爬着捡帽→站起）全程趴地/横躺，静态刀无法跟着身体转 90°，
                // 腰线逐帧跨度 100px（趴地时"下摆最低点"已不代表腰带）→ 整段隐藏刀，不填偏移。
                hiddenClips = new[] { "PhaseShift", "IaiSlash", "Combo2", "Combo3" },
            },
        },
        // ---- 2026-11-26 Wave1 第 3 批：08 兽人弩手 / 09 狼人 / 10 骷髅法师 ----
        // 三条都是 11-26 当天出的片（豆包 + Dola 双通道），出片链路见 _排片总表.md。
        // 朝向：三份 prompt 正文都写「角色始终面朝画面右」→ spriteFacesLeft=false，没有反向 clip。
        // 骨架期一律 fullAI=false：不配招式、不打空气，Attack 只作 locomotion 周期演示。
        // 体型不按头尺度自动算，而是按「与主人公身高对比」写死 scale（见 actor_scale.json
        // 的 _overrideReason）—— 用户 11-26 明确口径：怪物身高按主角身高的倍数定。
        new ActorDef
        {
            prefab = "Assets/Prefabs/OrcCrossbow.prefab",
            artRoot = "Assets/Art/Enemy/兽人弩手",
            displayName = "兽人弩手",
            prefix = "OrcCrossbow",
            maxHp = 40f,
            idleClip = "Idle",
            specialClip = "Attack",      // 端弩瞄准 → 击发后坐（箭由程序 spawn，帧里干净）
            specialInterval = 5f,
            specialDuration = 1.2f,
            flying = false,
            spriteFacesLeft = false,
            playDeathClip = true,
            playHurtClip = true,
            actions = new[]
            {
                new ActionDef("Idle",   "Idle",   12f, true),
                new ActionDef("Walk",   "Walk",   12f, true),
                new ActionDef("Run",    "Run",    12f, true),
                new ActionDef("Jump",   "Jump",   12f, false),
                new ActionDef("Attack", "Attack", 12f, false),
                new ActionDef("Hurt",   "Hurt",   12f, false),
                new ActionDef("Death",  "Death",  12f, false),
            },
            // 远程单位：走得比近战慢，不自乱跑位（骨架期数值，进关卡时再按 AI 调）。
            locomotion = new LocomotionDef
            {
                flying = false,
                patrolCenterOffsetX = 0f,
                patrolRange = 0.6f,
                walkSpeed = 0.9f,
                runSpeed = 1.8f,
                alternateWalkRun = true,
                walkClip = "Walk",
                runClip = "Run",
                oneShotClips = new[] { "Attack" },
                oneShotInterval = 5f,
                oneShotHold = 1.2f,
                cliffGuard = false,
                realJump = true,
                jumpVelocity = 7f,
                jumpInterval = 9f,
                jumpClip = "Jump",
            },
        },
        new ActorDef
        {
            prefab = "Assets/Prefabs/Werewolf.prefab",
            artRoot = "Assets/Art/Enemy/狼人",
            displayName = "狼人",
            prefix = "Werewolf",
            maxHp = 45f,
            idleClip = "Idle",
            specialClip = "Attack",      // 双爪前挥（赤手空拳，帧里绝不带武器）
            specialInterval = 4.5f,
            specialDuration = 1.0f,
            flying = false,
            spriteFacesLeft = false,
            playDeathClip = true,
            playHurtClip = true,
            actions = new[]
            {
                new ActionDef("Idle",   "Idle",   12f, true),
                new ActionDef("Walk",   "Walk",   12f, true),
                new ActionDef("Run",    "Run",    13f, true),    // 兽足奔跑，略快一档
                new ActionDef("Jump",   "Jump",   12f, false),
                new ActionDef("Attack", "Attack", 12f, false),
                new ActionDef("Hurt",   "Hurt",   12f, false),
                new ActionDef("Death",  "Death",  12f, false),
            },
            // 近战追击型：比远程快一档，真跳开着，验收时能看清追玩家。
            locomotion = new LocomotionDef
            {
                flying = false,
                patrolCenterOffsetX = 0f,
                patrolRange = 0.8f,
                walkSpeed = 1.1f,
                runSpeed = 2.2f,
                alternateWalkRun = true,
                walkClip = "Walk",
                runClip = "Run",
                oneShotClips = new[] { "Attack" },
                oneShotInterval = 4.5f,
                oneShotHold = 1.0f,
                cliffGuard = false,
                realJump = true,
                jumpVelocity = 7f,
                jumpInterval = 8f,
                jumpClip = "Jump",
            },
        },
        // Wave1 06 蝙蝠：飞行远程（张嘴尖啸，帧里没有投射物 → 音波弹由代码 spawn）。
        // 2026-11-30 接入，素材 6/7（**缺 Jump**）：飞行单位本来就不需要 Jump，
        // locomotion.realJump 保持 false，别挂 jumpClip（会去播不存在的 clip）。
        // ⚠ 素材是**正面视角**（对称展开翅膀、面朝镜头），横版里 flipX 几乎看不出差别，
        //   spriteFacesLeft 取 false 即可，不要试图按侧面朝向去凑。
        new ActorDef
        {
            prefab = "Assets/Prefabs/Bat.prefab",
            artRoot = "Assets/Art/Enemy/蝙蝠",
            displayName = "蝙蝠",
            prefix = "Bat",
            maxHp = 20f,
            idleClip = "Idle",
            specialClip = "Attack",
            specialInterval = 3.6f,
            specialDuration = 0.9f,
            flying = true,
            spriteFacesLeft = false,
            playDeathClip = true,
            playHurtClip = true,
            actions = new[]
            {
                new ActionDef("Idle",   "Idle",   12f, true),
                new ActionDef("Walk",   "Walk",   12f, true),
                new ActionDef("Run",    "Run",    13f, true),
                new ActionDef("Attack", "Attack", 12f, false),
                new ActionDef("Hurt",   "Hurt",   12f, false),
                new ActionDef("Death",  "Death",  12f, false),
            },
            // 空中左右飘：有独立 Walk/Run 扇翅表，真跳关掉（无 Jump clip）
            locomotion = new LocomotionDef
            {
                flying = true,
                patrolCenterOffsetX = 0f,
                patrolRange = 1.4f,
                walkSpeed = 1.0f,
                runSpeed = 1.6f,
                alternateWalkRun = true,
                walkClip = "Walk",
                runClip = "Run",
                oneShotClips = new[] { "Attack" },
                oneShotInterval = 3.6f,
                oneShotHold = 0.9f,
                cliffGuard = false,
                realJump = false,
            },
        },
        // Wave1 12 蜥蜴人：7 条基础包齐（Idle/Walk/Run/Jump/Attack/Hurt/Death），
        // 素材 2026-11-30 出片 + 橄榄绿空隙清理完毕（蓝幕：青蓝鳞片主体，按一致性优先不换幕）。
        // Attack = 双手持矛向画面右突刺（近战，不是投掷），所以 specialClip 走近战、不生成投射物。
        // Jump 仍是 11-30 上午那一版（腾空偏弱），重跑失败的片子没换，先接入保证有完整状态机。
        new ActorDef
        {
            prefab = "Assets/Prefabs/Lizardman.prefab",
            artRoot = "Assets/Art/Enemy/蜥蜴人",
            displayName = "蜥蜴人",
            prefix = "Lizardman",
            maxHp = 42f,
            idleClip = "Idle",
            specialClip = "Attack",
            specialInterval = 4.2f,
            specialDuration = 1.0f,
            flying = false,
            spriteFacesLeft = false,
            playDeathClip = true,
            playHurtClip = true,
            actions = new[]
            {
                new ActionDef("Idle",   "Idle",   12f, true),
                new ActionDef("Walk",   "Walk",   12f, true),
                new ActionDef("Run",    "Run",    13f, true),
                new ActionDef("Jump",   "Jump",   12f, false),
                new ActionDef("Attack", "Attack", 12f, false),
                new ActionDef("Hurt",   "Hurt",   12f, false),
                new ActionDef("Death",  "Death",  12f, false),
            },
            // 持矛近战追击型：速度与狼人同档，真跳开着
            locomotion = new LocomotionDef
            {
                flying = false,
                patrolCenterOffsetX = 0f,
                patrolRange = 0.8f,
                walkSpeed = 1.1f,
                runSpeed = 2.1f,
                alternateWalkRun = true,
                walkClip = "Walk",
                runClip = "Run",
                oneShotClips = new[] { "Attack" },
                oneShotInterval = 4.2f,
                oneShotHold = 1.0f,
                cliffGuard = false,
                realJump = true,
                jumpVelocity = 7f,
                jumpInterval = 8f,
                jumpClip = "Jump",
            },
        },
        // Wave1 13 哥布林蜥：四足爬行近战（张口前扑咬）。素材 7/7 齐（2026-12-01 出片）。
        //   蓝幕、同一张 Idle 基准图贯穿 7 条、统一 ref_h=284；12 帧 ×6 + Death 16 帧。
        //   帧里不带任何武器，判定全靠 SeedanceCombatBrain 的 reach/contact。
        //   体型档 large（1.15x）写进 Tools/pipeline/actor_scale.json 的 roles.哥布林蜥.bodyType。
        new ActorDef
        {
            prefab = "Assets/Prefabs/GoblinLizard.prefab",
            artRoot = "Assets/Art/Enemy/哥布林蜥",
            displayName = "哥布林蜥",
            prefix = "GoblinLizard",
            maxHp = 62f,
            idleClip = "Idle",
            specialClip = "Attack",      // 张口前扑，帧里绝不带武器/投射物
            specialInterval = 4.6f,
            specialDuration = 1.0f,
            flying = false,
            spriteFacesLeft = false,
            playDeathClip = true,
            playHurtClip = true,
            actions = new[]
            {
                new ActionDef("Idle",   "Idle",   12f, true),
                new ActionDef("Walk",   "Walk",   12f, true),
                new ActionDef("Run",    "Run",    13f, true),    // 四足疾驰，略快一档
                new ActionDef("Jump",   "Jump",   12f, false),
                new ActionDef("Attack", "Attack", 12f, false),
                new ActionDef("Hurt",   "Hurt",   12f, false),
                new ActionDef("Death",  "Death",  12f, false),   // 16 帧侧翻倒地
            },
            // 四足近战追击型：体型比狼人/蜥蜴人重，走跑慢半档，但冲刺压迫感强
            locomotion = new LocomotionDef
            {
                flying = false,
                patrolCenterOffsetX = 0f,
                patrolRange = 0.8f,
                walkSpeed = 1.0f,
                runSpeed = 2.0f,
                alternateWalkRun = true,
                walkClip = "Walk",
                runClip = "Run",
                oneShotClips = new[] { "Attack" },
                oneShotInterval = 4.6f,
                oneShotHold = 1.0f,
                cliffGuard = false,
                realJump = true,
                jumpVelocity = 6.5f,
                jumpInterval = 8f,
                jumpClip = "Jump",
            },
        },
        // ==================== Wave1 14-17（2026-12-05 接入）====================
        // 四条全部 7/7 出片（Blue/Green 幕已抠成 RGBA 透明，幕色对 Unity 无影响）。
        // 统一口径：512 格 / 脚底 383 / 身高 286~291px / 12 帧×6 + Death 16 帧。
        // 全部朝画面右（spriteFacesLeft=false），无武器、判定靠 SeedanceCombatBrain。
        // 熊：前 3 帧四足、第 4 帧立起、5~8 帧双臂前挥，接触峰值 f8 → contact≈0.625。
        // Attack 是「站起挥掌」，所以不是四足低伏判定，hitHeightMul 取 1.0。
        new ActorDef
        {
            prefab = "Assets/Prefabs/Bear.prefab",
            artRoot = "Assets/Art/Enemy/熊",
            displayName = "熊",
            prefix = "Bear",
            maxHp = 120f,
            idleClip = "Idle",
            specialClip = "Attack",
            specialInterval = 5.0f,
            specialDuration = 1.1f,
            flying = false,
            spriteFacesLeft = false,
            playDeathClip = true,
            playHurtClip = true,
            actions = new[]
            {
                new ActionDef("Idle",   "Idle",   10f, true),
                new ActionDef("Walk",   "Walk",   10f, true),
                new ActionDef("Run",    "Run",    12f, true),
                new ActionDef("Jump",   "Jump",   10f, false),
                new ActionDef("Attack", "Attack", 11f, false),
                new ActionDef("Hurt",   "Hurt",   11f, false),   // 9 帧（出片尾帧被截，播 0.8s 够）
                new ActionDef("Death",  "Death",  11f, false),   // 16 帧侧倒
            },
            locomotion = new LocomotionDef
            {
                flying = false,
                patrolCenterOffsetX = 0f,
                patrolRange = 0.8f,
                walkSpeed = 1.0f,
                runSpeed = 2.0f,
                alternateWalkRun = true,
                walkClip = "Walk",
                runClip = "Run",
                oneShotClips = new[] { "Attack" },
                oneShotInterval = 5.0f,
                oneShotHold = 1.1f,
                cliffGuard = false,
                realJump = true,
                jumpVelocity = 6.5f,
                jumpInterval = 9f,
                jumpClip = "Jump",
            },
        },
        // 岩石巨人：1~2 站立、3~4 抬臂、5~7 双臂过顶蓄力、**f8 前压落砸**、9~12 回正。
        // 重型：帧率整体压到 9fps（一拍 0.33s），走跑都慢，真跳关掉（落砸判定和腾空混在一起会看不清）。
        new ActorDef
        {
            prefab = "Assets/Prefabs/RockGiant.prefab",
            artRoot = "Assets/Art/Enemy/岩石巨人",
            displayName = "岩石巨人",
            prefix = "RockGiant",
            maxHp = 180f,
            idleClip = "Idle",
            specialClip = "Attack",
            specialInterval = 5.6f,
            specialDuration = 1.3f,
            flying = false,
            spriteFacesLeft = false,
            playDeathClip = true,
            playHurtClip = true,
            actions = new[]
            {
                new ActionDef("Idle",   "Idle",    9f, true),
                new ActionDef("Walk",   "Walk",    9f, true),
                new ActionDef("Run",    "Run",    10f, true),
                new ActionDef("Jump",   "Jump",    9f, false),
                new ActionDef("Attack", "Attack",  9f, false),
                new ActionDef("Hurt",   "Hurt",    9f, false),
                new ActionDef("Death",  "Death",   9f, false),
            },
            locomotion = new LocomotionDef
            {
                flying = false,
                patrolCenterOffsetX = 0f,
                patrolRange = 0.6f,
                walkSpeed = 0.8f,
                runSpeed = 1.5f,
                alternateWalkRun = true,
                walkClip = "Walk",
                runClip = "Run",
                oneShotClips = new[] { "Attack" },
                oneShotInterval = 5.6f,
                oneShotHold = 1.3f,
                cliffGuard = false,
                realJump = false,
                jumpVelocity = 6f,
                jumpInterval = 10f,
                jumpClip = "Jump",
            },
        },
        // 飞龙：**地面单位**（四足踩地 + 扇翅，Idle/Walk 脚底都在 383，不是悬浮）。
        // Attack 是「前倾张口吐息」：帧里只有嘴前一小团白气（不构成飞行投射物），
        // 真正的火球由 EnemyBolt/投射物代码 spawn，所以战斗 AI 走 ranged。
        new ActorDef
        {
            prefab = "Assets/Prefabs/Wyvern.prefab",
            artRoot = "Assets/Art/Enemy/飞龙",
            displayName = "飞龙",
            prefix = "Wyvern",
            maxHp = 100f,
            idleClip = "Idle",
            specialClip = "Attack",
            specialInterval = 5.2f,
            specialDuration = 1.2f,
            flying = false,
            spriteFacesLeft = false,
            playDeathClip = true,
            playHurtClip = true,
            actions = new[]
            {
                new ActionDef("Idle",   "Idle",   10f, true),
                new ActionDef("Walk",   "Walk",   10f, true),
                new ActionDef("Run",    "Run",    11f, true),
                new ActionDef("Jump",   "Jump",   10f, false),
                new ActionDef("Attack", "Attack", 10f, false),   // 收翼→前倾→f6 张口→吐息→回正
                new ActionDef("Hurt",   "Hurt",   10f, false),
                new ActionDef("Death",  "Death",  10f, false),
            },
            locomotion = new LocomotionDef
            {
                flying = false,
                patrolCenterOffsetX = 0f,
                patrolRange = 0.8f,
                walkSpeed = 1.1f,
                runSpeed = 2.1f,
                alternateWalkRun = true,
                walkClip = "Walk",
                runClip = "Run",
                oneShotClips = new[] { "Attack" },
                oneShotInterval = 5.2f,
                oneShotHold = 1.2f,
                cliffGuard = false,
                realJump = false,
                jumpVelocity = 6f,
                jumpInterval = 9f,
                jumpClip = "Jump",
            },
        },
        // 森林守卫：BOSS（近战范围）。f2~4 张臂、f5~8 双臂前推 + 枝叶藤蔓延伸、9~12 回正。
        // 攻击范围天然大（藤蔓扫过），战斗 AI 的 reach 给到 2.3u，星辉也开大档。
        new ActorDef
        {
            prefab = "Assets/Prefabs/ForestGuardian.prefab",
            artRoot = "Assets/Art/Enemy/森林守卫",
            displayName = "森林守卫",
            prefix = "ForestGuardian",
            maxHp = 260f,
            idleClip = "Idle",
            specialClip = "Attack",
            specialInterval = 5.6f,
            specialDuration = 1.3f,
            flying = false,
            spriteFacesLeft = false,
            playDeathClip = true,
            playHurtClip = true,
            actions = new[]
            {
                new ActionDef("Idle",   "Idle",   10f, true),
                new ActionDef("Walk",   "Walk",   10f, true),
                new ActionDef("Run",    "Run",    11f, true),
                new ActionDef("Jump",   "Jump",   10f, false),
                new ActionDef("Attack", "Attack", 10f, false),
                new ActionDef("Hurt",   "Hurt",   10f, false),
                new ActionDef("Death",  "Death",  10f, false),
            },
            locomotion = new LocomotionDef
            {
                flying = false,
                patrolCenterOffsetX = 0f,
                patrolRange = 0.6f,
                walkSpeed = 0.9f,
                runSpeed = 1.7f,
                alternateWalkRun = true,
                walkClip = "Walk",
                runClip = "Run",
                oneShotClips = new[] { "Attack" },
                oneShotInterval = 5.6f,
                oneShotHold = 1.3f,
                cliffGuard = false,
                realJump = false,
                jumpVelocity = 6f,
                jumpInterval = 10f,
                jumpClip = "Jump",
            },
        },

        // ---- 2026-12-06 Wave1 18-20（亡灵骑士 / 冰霜巨龙 / 魔女）----
        // 素材：Enemy/_outbox/<角色>/<动作>/sheet_R.png → Assets/Art/Enemy/<角色>/<动作>/sheet_R.png
        // 全部 512 格 / 脚底 382 / PPU 128 / 一律面朝画面右（实测：Idle 重心 cx 254~283，
        // Attack 前伸峰值都在画面右侧）。
        //
        // 亡灵骑士（近战/召唤）：Attack f1~3 把斧举过头顶（左侧伸到 x=3）、f7~8 劈落到身前
        // （右界 470→496，比 Idle 的 337 多伸 159px）、f9 起回正 → 朝右劈，不是"砍向身后"。
        // 冰霜巨龙（远程吐息）：Attack f2~6 抬头立起（身高 258→377px）、f6 前伸到 411px 再回正；
        // 真火球由 EnemyBolt 代码 spawn，帧里不许有吐息光带（出片验收已核）。
        new ActorDef
        {
            prefab = "Assets/Prefabs/UndeadKnight.prefab",
            artRoot = "Assets/Art/Enemy/亡灵骑士",
            displayName = "亡灵骑士",
            prefix = "UndeadKnight",
            maxHp = 130f,
            idleClip = "Idle",
            specialClip = "Attack",
            specialInterval = 4.4f,
            specialDuration = 1.2f,
            flying = false,
            spriteFacesLeft = false,
            playDeathClip = true,
            playHurtClip = true,
            actions = new[]
            {
                new ActionDef("Idle",   "Idle",   10f, true),
                new ActionDef("Walk",   "Walk",   10f, true),
                new ActionDef("Run",    "Run",    11f, true),
                new ActionDef("Jump",   "Jump",   10f, false),
                new ActionDef("Attack", "Attack", 10f, false),   // 举斧过头 → f7~8 劈落 → 回正
                new ActionDef("Hurt",   "Hurt",   10f, false),
                new ActionDef("Death",  "Death",  10f, false),   // 16 帧：举斧→跪→侧倒横躺
            },
            locomotion = new LocomotionDef
            {
                flying = false,
                patrolCenterOffsetX = 0f,
                patrolRange = 0.7f,
                walkSpeed = 1.2f,
                runSpeed = 2.2f,
                alternateWalkRun = true,
                walkClip = "Walk",
                runClip = "Run",
                oneShotClips = new[] { "Attack" },
                oneShotInterval = 4.4f,
                oneShotHold = 1.2f,
                cliffGuard = false,
                realJump = false,
                jumpVelocity = 6f,
                jumpInterval = 9f,
                jumpClip = "Jump",
            },
        },
        new ActorDef
        {
            prefab = "Assets/Prefabs/FrostDragon.prefab",
            artRoot = "Assets/Art/Enemy/冰霜巨龙",
            displayName = "冰霜巨龙",
            prefix = "FrostDragon",
            maxHp = 170f,
            idleClip = "Idle",
            specialClip = "Attack",
            specialInterval = 5.0f,
            specialDuration = 1.1f,
            flying = false,          // 四足踩地：Idle/Walk 脚底 382，身体不离地（同飞龙）
            spriteFacesLeft = false,
            playDeathClip = true,
            playHurtClip = true,
            actions = new[]
            {
                new ActionDef("Idle",   "Idle",   10f, true),
                new ActionDef("Walk",   "Walk",   10f, true),
                new ActionDef("Run",    "Run",    11f, true),
                new ActionDef("Jump",   "Jump",   10f, false),
                new ActionDef("Attack", "Attack", 10f, false),   // 收翼→抬头(f2~6)→吐息→回正
                new ActionDef("Hurt",   "Hurt",   10f, false),   // 形变版（hurt_from_idle.py 从 Idle 帧合成）：同造型，后压 17%
                new ActionDef("Death",  "Death",  10f, false),   // 16 帧：瘫倒横躺
            },
            locomotion = new LocomotionDef
            {
                flying = false,
                patrolCenterOffsetX = 0f,
                patrolRange = 0.8f,
                walkSpeed = 1.0f,
                runSpeed = 1.8f,
                alternateWalkRun = true,
                walkClip = "Walk",
                runClip = "Run",
                oneShotClips = new[] { "Attack" },
                oneShotInterval = 5.0f,
                oneShotHold = 1.1f,
                cliffGuard = false,
                realJump = false,
                jumpVelocity = 6f,
                jumpInterval = 9f,
                jumpClip = "Jump",
            },
        },
        // 魔女（远程/召唤）：**只有 Idle/Walk/Run/Jump 四条**。
        // Attack 判废（帧内画了一道青色光束，与代码 spawn 的法球穿帮，废版在 Attack_v1_beam/）、
        // Hurt/Death 未拍 → 先不列这三条，也不开 playHurtClip / playDeathClip
        // （SeedanceHurtClip/DeathClip 会去播不存在的 clip，宁可不播也不报空引用）。
        // specialClip 暂指 Idle（无害自播），Attack 补上后改成 "Attack" + specialDuration 1.2。
        new ActorDef
        {
            prefab = "Assets/Prefabs/Witch.prefab",
            artRoot = "Assets/Art/Enemy/魔女",
            displayName = "魔女",
            prefix = "Witch",
            maxHp = 90f,
            idleClip = "Idle",
            specialClip = "Attack",      // 2026-12-07 Attack 落地，从 Idle 占位切回真招式
            specialInterval = 8f,
            specialDuration = 1.2f,
            flying = false,
            spriteFacesLeft = false,
            playDeathClip = true,
            playHurtClip = true,
            actions = new[]
            {
                new ActionDef("Idle",   "Idle",   10f, true),
                new ActionDef("Walk",   "Walk",   10f, true),
                new ActionDef("Run",    "Run",    11f, true),
                new ActionDef("Jump",   "Jump",   10f, false),
                new ActionDef("Attack", "Attack", 10f, false),   // 举杖前指：杖头推到身前一个身位就停，帧内不许有光束
                new ActionDef("Hurt",   "Hurt",   10f, false),   // 仰头后缩，无任何冲击来源
                new ActionDef("Death",  "Death",  10f, false),   // 16 帧：失力跪倒再侧倒
            },
            locomotion = new LocomotionDef
            {
                flying = false,
                patrolCenterOffsetX = 0f,
                patrolRange = 0.6f,
                walkSpeed = 0.95f,
                runSpeed = 1.7f,
                alternateWalkRun = true,
                walkClip = "Walk",
                runClip = "Run",
                oneShotClips = new[] { "Attack" },   // Attack 已落地：做一次性招式演示
                oneShotInterval = 8f,
                oneShotHold = 1.2f,
                cliffGuard = false,
                realJump = false,
                jumpVelocity = 5.5f,
                jumpInterval = 9f,
                jumpClip = "Jump",
            },
        },
        // 10 骷髅法师：目前只有 5 条（Idle/Walk/Run/Jump/Attack）。
        // Hurt / Death 当天两条通道额度都用尽还没出，**先不挂** playHurtClip / playDeathClip ——
        // SeedanceHurtClip / SeedanceDeathClip 会去播不存在的 clip，宁可不播也不报空引用。
        // 两条补齐后：actions 加两行、两个开关改 true、重跑菜单 12 即可（幂等）。
        new ActorDef
        {
            prefab = "Assets/Prefabs/SkeletonMage.prefab",
            artRoot = "Assets/Art/Enemy/骷髅法师",
            displayName = "骷髅法师",
            prefix = "SkeletonMage",
            maxHp = 28f,
            idleClip = "Idle",
            specialClip = "Attack",      // 举杖蓄力 → 推出（法球由程序 spawn，帧里不出飞行物）
            specialInterval = 5.5f,
            specialDuration = 1.4f,
            flying = false,
            spriteFacesLeft = false,
            playDeathClip = false,
            playHurtClip = false,
            actions = new[]
            {
                new ActionDef("Idle",   "Idle",   10f, true),
                new ActionDef("Walk",   "Walk",   10f, true),
                new ActionDef("Run",    "Run",    11f, true),
                new ActionDef("Jump",   "Jump",   10f, false),
                new ActionDef("Attack", "Attack", 12f, false),
            },
            // 布甲法师：移动最慢，真跳关掉（下摆长，跳起来帧内容易糊）。
            locomotion = new LocomotionDef
            {
                flying = false,
                patrolCenterOffsetX = 0f,
                patrolRange = 0.6f,
                walkSpeed = 0.8f,
                runSpeed = 1.5f,
                alternateWalkRun = true,
                walkClip = "Walk",
                runClip = "Run",
                oneShotClips = new[] { "Attack" },
                oneShotInterval = 5.5f,
                oneShotHold = 1.4f,
                cliffGuard = false,
                realJump = false,
                jumpVelocity = 6.5f,
                jumpInterval = 9f,
                jumpClip = "Jump",
            },
        },
        // ---- 2026-11-28 机甲（BOSS）：斜上劈 → 旋转斩 连招 ----
        // 素材：Enemy/_outbox/机甲/<动作>/sheet_R.png → Assets/Art/Enemy/机甲/<Clip>/sheet_R.png，
        // 全部 512 格 / 脚底 127 / PPU 128、朝画面右（设计文档锁「面朝画面右」，整套蓝幕）。
        // **帧率特意压低（3~8fps）**：重型机动兵器一拍 0.42s 是设计口径，不是抽帧错误；
        // 觉得动作卡就调这里，别去重出片。
        // Hurt / Death / Brace / Land / Fly / RisingSlash 未出片 → 不写 ActionDef、
        // 也不开 playHurtClip / playDeathClip（开了会去播不存在的 clip）。
        // ↑ 2026-11-29 已全部出片并接入（Hurt/Death/Brace/Land/Fly/RisingSlash 都在下表）。
        new ActorDef
        {
            prefab = "Assets/Prefabs/Mecha.prefab",
            artRoot = "Assets/Art/Enemy/机甲",
            displayName = "机甲",
            prefix = "Mecha",
            maxHp = 260f,
            idleClip = "Idle",
            specialClip = "ComboSlash",
            specialInterval = 7f,
            specialDuration = 3f,
            flying = false,
            spriteFacesLeft = false,
            playDeathClip = true,
            playHurtClip = true,
            actions = new[]
            {
                new ActionDef("Idle",       "Idle",       3f,   true),
                new ActionDef("Walk",       "Walk",       3.5f, true),
                new ActionDef("Run",        "Run",        4f,   true),
                new ActionDef("Jump",       "Jump",       3f,   false),
                new ActionDef("Knee",       "Knee",       6f,   false),
                new ActionDef("SlashDown",  "SlashDown",  7f,   false),
                new ActionDef("SlashSide",  "SlashSide",  6f,   false),
                new ActionDef("SpinKick",   "SpinKick",   7f,   false),
                // 斜上劈(B02 前段) → 旋转斩(SpinSlash) 拼合：24 帧 @8fps = 3.0s
                new ActionDef("ComboSlash", "ComboSlash", 8f,   false),
                // 2026-11-29 新出：后撤步扛后坐 / 受击 / 过载跪亡
                new ActionDef("Brace",      "Brace",      5f,   false),  // 后撤步扛后坐
                new ActionDef("Hurt",       "Hurt",       8f,   false),  // 受击后仰
                // 过载跪亡：14 帧 / 7 列。模型拍的时候镜头一路推近（刀长 224→281px，1.25x），
                // 已按刀长当标尺逐帧压回（frame_scale 0.99→0.82），刀长极差 31%→8%
                new ActionDef("Death",      "Death",      6f,   false),
                // 落地缓冲：已剔除开头 2 帧腾空（原片前两帧脚下悬空 42px），剩 10 帧 / 5 列 × 2 行，
                // 首帧即触地，fps 8 → 1.25s，接 Jump 末尾播
                new ActionDef("Land",       "Land",       8f,   false),
                // 悬停循环：屈膝悬停 12 帧循环
                new ActionDef("Fly",        "Fly",        8f,   true),
                // 回旋劈重拍版（旧片推镜 1.34x 判废）：12 帧 / 4×3，缩放极差 0.26x 已过审
                new ActionDef("SpinSlash",  "SpinSlash",  8f,   false),
                // LowSpinSlash：压胯贴地、膝高横扫一整圈（扫低段，逼玩家跳），16 帧 / 4×4
                // Dola 通道出片（豆包号当日 quota 用尽后切换），源 4s / ref_h 382，target-h 235
                new ActionDef("LowSpinSlash", "LowSpinSlash", 7f,  false),
            },
            // 位移交给 SeedanceLocomotion；机甲走得极慢、巡逻幅度小，免得跑出画面。
            // 连招演示两套轮换：拼合连招 / 四段原动作链（膝击→下劈→横斩→回旋踢）。
            locomotion = new LocomotionDef
            {
                flying = false,
                patrolCenterOffsetX = 0f,
                patrolRange = 0.5f,
                walkSpeed = 0.6f,
                runSpeed = 1.2f,
                alternateWalkRun = true,
                walkClip = "Walk",
                runClip = "Run",
                oneShotClips = new string[0],
                oneShotInterval = 7f,
                oneShotHold = 3f,
                cliffGuard = true,
                realJump = false,
                jumpVelocity = 6f,
                jumpInterval = 9f,
                jumpClip = "Jump",
                comboSequences = new[]
                {
                    // 2026-11-29 用户复盘后收敛：只留可用的 16 条动作重排连段
                    "SlashDown,SlashSide,SpinKick",   // 基础三连：下劈 → 横斩 → 回旋踢
                    "Knee,SlashSide",                 // 膝击顶开 → 横斩收
                    "SpinSlash,SpinKick",             // 回旋斩 → 补一记踢
                    "LowSpinSlash,SlashDown",         // 低扫逼跳 → 接落地劈
                    "ComboSlash",                     // 拼合连招（斜上劈 + 回旋斩），specialClip
                    "Jump,Land",                      // 跳劈 → 落地缓冲
                    "Brace",                          // 后撤步扛后坐（拉开距离）
                },
                comboLinkAt = 0.8f,
            },
        },
    };

    [MenuItem("Tools/敌人/12 - 生成新角色 prefab（幂等）", false, 12)]
    public static void Run()
    {
        AssetDatabase.Refresh();
        foreach (ActorDef d in Actors) BuildOne(d);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[NewActorSetup] prefab 装配完成：" + Actors.Length + " 个角色");
    }

    /// <summary>
    /// 只装配 prefab 名含关键字的角色（增量入口）。
    /// 菜单 12 会遍历全部角色、把所有人的表重切一遍（幂等但慢）；新角色只是追加一条 clip 时用这个，
    /// 不会碰到其他角色已经调好的 .meta / 碰撞盒。
    /// </summary>
    public static void RunOnly(string keyword)
    {
        AssetDatabase.Refresh();
        int hit = 0;
        foreach (ActorDef d in Actors)
        {
            if (d.prefab.IndexOf(keyword, System.StringComparison.OrdinalIgnoreCase) < 0) continue;
            BuildOne(d);
            hit++;
        }
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[NewActorSetup] 增量装配完成：" + hit + " 个角色（关键字 " + keyword + "）");
    }

    [MenuItem("Tools/敌人/12b - 只装配骷髅兵", false, 12)]
    // 关键字带上 .prefab：新加的 SkeletonMage.prefab 也含 "Skeleton"，
    // 只写 "Skeleton" 会把骷髅法师一起重切（它的 .meta 也换 spriteID）。
    public static void RunSkeleton() { RunOnly("Skeleton.prefab"); }

    [MenuItem("Tools/敌人/12d - 只装配浣熊浪人", false, 12)]
    public static void RunRaccoon() { RunOnly("Raccoon"); }

    /// <summary>
    /// 2026-11-26 本批三个新角色（08 兽人弩手 / 09 狼人 / 10 骷髅法师）的增量入口。
    /// 不走菜单 12 全量：全量会把 6 个已验收角色的 .meta 全部重切一遍
    /// （Slice 每次 GUID.Generate() 都会换 spriteID），既有 prefab 引用要跟着重写，
    /// 一旦中途失败就会把老角色带坏。这里只碰这三条。
    /// </summary>
    [MenuItem("Tools/敌人/12g - 只装配 08/09/10 三个新角色", false, 12)]
    public static void RunBatch1126()
    {
        RunOnly("OrcCrossbow");
        RunOnly("Werewolf");
        RunOnly("SkeletonMage");
    }

    [MenuItem("Tools/敌人/12h - 只装配机甲", false, 12)]
    public static void RunMecha() { RunOnly("Mecha"); }

    [MenuItem("Tools/敌人/12o - 只装配蜥蜴人", false, 12)]
    public static void RunLizardman() { RunOnly("Lizardman"); }

    [MenuItem("Tools/敌人/12p - 只装配蝙蝠", false, 12)]
    public static void RunBat() { RunOnly("Bat"); }

    /// <summary>
    /// Wave1 13 哥布林蜥（2026-12-01 出片 7/7）。走增量入口，不碰其他角色的 .meta。
    /// 注意关键字带 .prefab：将来若有 GoblinLizardArcher 之类不会被带上。
    /// </summary>
    [MenuItem("Tools/敌人/12q - 只装配哥布林蜥", false, 12)]
    public static void RunGoblinLizard() { RunOnly("GoblinLizard.prefab"); }

    /// <summary>
    /// Wave1 14-17（熊 / 岩石巨人 / 飞龙 / 森林守卫，2026-12-05 出片 7/7）。
    /// 只碰这四个 prefab，不走全量菜单 12 —— 全量 Slice() 会给已验收角色换 spriteID。
    /// </summary>
    [MenuItem("Tools/敌人/12t - 只装配 Wave1 14-17（熊/岩巨/飞龙/森林守卫）", false, 12)]
    public static void RunWave1b()
    {
        RunOnly("Bear.prefab");
        RunOnly("RockGiant.prefab");
        RunOnly("Wyvern.prefab");
        RunOnly("ForestGuardian.prefab");
    }

    /// <summary>
    /// Wave1 18-20（亡灵骑士 / 冰霜巨龙 / 魔女，2026-12-06 接入）。
    /// 只碰这三个 prefab；不走全量菜单 12 —— 全量 Slice() 会给已验收角色换 spriteID。
    /// 魔女只有 4 条动作，BuildOne 对缺失 clip 只告警不报错（缺的那条不进 clips 表）。
    /// </summary>
    [MenuItem("Tools/敌人/12u - 只装配 Wave1 18-20（亡灵骑士/冰霜巨龙/魔女）", false, 12)]
    public static void RunWave1c()
    {
        RunOnly("UndeadKnight.prefab");
        RunOnly("FrostDragon.prefab");
        RunOnly("Witch.prefab");
    }

    /// <summary>
    /// 批处理入口（-executeMethod NewActorSetup.Wave1cChainBatch）：
    /// 切图 → prefab → 放场景 → 体型/碰撞箱/脚底对齐 → 存 World_Demo → 自检。
    /// batchmode 不会恢复上次场景，必须显式 OpenScene，否则实例落进空场景。
    /// </summary>
    public static void Wave1cChainBatch()
    {
        const string scenePath = "Assets/Scenes/World_Demo.unity";
        if (UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene().path != scenePath)
            UnityEditor.SceneManagement.EditorSceneManager.OpenScene(
                scenePath, UnityEditor.SceneManagement.OpenSceneMode.Single);

        RunWave1c();
        EnemyMount.MountWave1c();
        ActorScale.ApplyAll();
        UnityEditor.SceneManagement.EditorSceneManager.SaveOpenScenes();

        Debug.Log(Report());
        Debug.Log(ActorSorting.Report());
        Debug.Log(ActorRig.Report());
        Debug.Log(ActorScale.Report());
        Debug.Log("[NewActorSetup] Wave1 18-20 增量链完成");
    }

    /// <summary>
    /// 批处理入口（-executeMethod NewActorSetup.Wave1bChainBatch）：
    /// 切图 → prefab → 放场景 → 体型/碰撞箱/脚底对齐 → 存 World_Demo → 自检。
    /// batchmode 不会恢复上次场景，必须显式 OpenScene，否则实例落进空场景。
    /// </summary>
    public static void Wave1bChainBatch()
    {
        const string scenePath = "Assets/Scenes/World_Demo.unity";
        if (UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene().path != scenePath)
            UnityEditor.SceneManagement.EditorSceneManager.OpenScene(
                scenePath, UnityEditor.SceneManagement.OpenSceneMode.Single);

        RunWave1b();
        EnemyMount.MountWave1b();
        ActorScale.ApplyAll();
        UnityEditor.SceneManagement.EditorSceneManager.SaveOpenScenes();

        Debug.Log(Report());
        Debug.Log(ActorSorting.Report());
        Debug.Log(ActorRig.Report());
        Debug.Log(ActorScale.Report());
        Debug.Log("[NewActorSetup] Wave1 14-17 增量链完成");
    }

    /// <summary>
    /// 批处理入口（-executeMethod）：本批三个新角色全链 ——
    /// 切图/prefab → 放场景 → 体型落地 → 自检。
    /// batchmode 不会恢复上次场景，必须先显式打开 World_Demo，否则实例落进空场景。
    /// </summary>
    public static void Batch1126()
    {
        const string scenePath = "Assets/Scenes/World_Demo.unity";
        if (UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene().path != scenePath)
            UnityEditor.SceneManagement.EditorSceneManager.OpenScene(
                scenePath, UnityEditor.SceneManagement.OpenSceneMode.Single);

        RunOnly("OrcCrossbow");
        RunOnly("Werewolf");
        RunOnly("SkeletonMage");
        EnemyMount.MountNewActors();
        ActorScale.ApplyAll();
        UnityEditor.SceneManagement.EditorSceneManager.SaveOpenScenes();

        Debug.Log(Report());
        Debug.Log(ActorSorting.Report());
        Debug.Log(ActorRig.Report());
        Debug.Log(ActorScale.Report());
        Debug.Log("[NewActorSetup] 08/09/10 三个新角色增量链完成");
    }

    /// <summary>
    /// 批处理入口（-executeMethod），机甲专用增量链：
    /// 切图 → prefab → 放场景 → 体型/碰撞箱/脚底对齐 → 存场景 → 自检。
    /// 只碰 Mecha.prefab 与它的场景实例，不重切其他角色、不重摆老敌人。
    /// </summary>
    [MenuItem("Tools/敌人/13m - 机甲接入全链（切图→prefab→放场景→体型）", false, 13)]
    public static void MechaChainMenu() { MechaChainBatch(); }

    public static void MechaChainBatch()
    {
        const string scenePath = "Assets/Scenes/World_Demo.unity";
        if (UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene().path != scenePath)
            UnityEditor.SceneManagement.EditorSceneManager.OpenScene(
                scenePath, UnityEditor.SceneManagement.OpenSceneMode.Single);

        RunOnly("Mecha");
        EnemyMount.MountMecha();
        ActorScale.ApplyAll();
        UnityEditor.SceneManagement.EditorSceneManager.SaveOpenScenes();

        Debug.Log(Report());
        Debug.Log(ActorSorting.Report());
        Debug.Log(ActorRig.Report());
        Debug.Log(ActorScale.Report());
        Debug.Log("[NewActorSetup] 机甲增量链完成");
    }

    /// <summary>
    /// 批处理入口（-executeMethod），浣熊浪人专用增量链：
    /// 切图 → prefab → 放场景（12e）→ 体型/碰撞箱/脚底对齐 → 存场景 → 自检。
    /// batchmode **不会**恢复上次场景，必须先显式打开 World_Demo，否则实例落进空场景、SaveScene 白存。
    /// 只碰 Raccoon.prefab 与它的场景实例，不重切其他角色、不重摆老敌人。
    /// </summary>
    public static void RaccoonChainBatch()
    {
        const string scenePath = "Assets/Scenes/World_Demo.unity";
        if (UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene().path != scenePath)
            UnityEditor.SceneManagement.EditorSceneManager.OpenScene(
                scenePath, UnityEditor.SceneManagement.OpenSceneMode.Single);

        RunOnly("Raccoon");
        EnemyMount.MountRaccoon();
        ActorScale.ApplyAll();          // 读 actor_scale.txt（已手工追加浣熊一行，不会漂其他角色）
        UnityEditor.SceneManagement.EditorSceneManager.SaveOpenScenes();

        Debug.Log(Report());
        Debug.Log(ActorSorting.Report());
        Debug.Log(ActorRig.Report());
        Debug.Log(ActorScale.Report());
        Debug.Log("[NewActorSetup] 浣熊浪人增量链完成");
    }

    /// <summary>全链入口：切图 → prefab → 放场景 → 排序层 → 碰撞箱 → 体型 → 自检。</summary>
    [MenuItem("Tools/敌人/13 - 新角色接入全链（幂等）", false, 13)]
    public static void RunAll()
    {
        Run();
        // 只放新角色：MountAll() 会把旧地形坐标下的老敌人重新挪回虚空（见 EnemyMount 注释）。
        // EnemyMount 内部已对每个实例做完 ActorSorting / ActorRig / ApplyForMount / AlignFeet，
        // 这里只需再刷一次体型表，把 prefab 资产自身的 localScale 也落到位。
        EnemyMount.MountNewActors();
        ActorScale.ApplyAll();
        Debug.Log(Report());
        Debug.Log(ActorSorting.Report());
        Debug.Log(ActorRig.Report());
        Debug.Log(ActorScale.Report());
        Debug.Log("[NewActorSetup] 全链完成");
    }

    // ==================== 切图 ====================
    /// <summary>
    /// 用 ISpriteEditorDataProvider 切 4 列 × 512 网格。
    /// 顺序照抄 SlimeActionSetup 的踩坑结论：**先**设 importer / maxTextureSize 再读尺寸，
    /// 否则 2048×1536 会被默认 2048 上限压过，网格算错。平台覆盖条目也必须逐个设。
    /// </summary>
    private static Sprite[] Slice(string png, string prefix)
    {
        TextureImporter ti = AssetImporter.GetAtPath(png) as TextureImporter;
        if (ti == null) { Debug.LogError("[NewActorSetup] 拿不到 TextureImporter：" + png); return null; }

        ti.textureType = TextureImporterType.Sprite;
        ti.spriteImportMode = SpriteImportMode.Multiple;
        ti.spritePixelsPerUnit = PPU;
        ti.filterMode = FilterMode.Point;                 // 像素风，Bilinear 会糊边
        ti.textureCompression = TextureImporterCompression.Uncompressed;
        ti.alphaIsTransparency = true;
        ti.mipmapEnabled = false;
        ti.maxTextureSize = 4096;
        foreach (string pf in new[] { "DefaultTexturePlatform", "Standalone", "WebGL", "Android", "iPhone" })
        {
            TextureImporterPlatformSettings ps = ti.GetPlatformTextureSettings(pf);
            if (ps == null) continue;
            ps.maxTextureSize = 4096;
            ti.SetPlatformTextureSettings(ps);
        }
        ti.SaveAndReimport();

        Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(png);
        if (tex == null) { Debug.LogError("[NewActorSetup] 读不到贴图：" + png); return null; }
        if (tex.width % CELL != 0 || tex.height % CELL != 0)
        {
            Debug.LogError("[NewActorSetup] " + png + " 尺寸 " + tex.width + "×" + tex.height + " 不是 512 整数倍");
            return null;
        }
        int cols = tex.width / CELL, rows = tex.height / CELL;
        int total = cols * rows;

        var factory = new SpriteDataProviderFactories();
        factory.Init();
        ISpriteEditorDataProvider dp = factory.GetSpriteEditorDataProviderFromObject(ti);
        dp.InitSpriteEditorDataProvider();

        var rects = new SpriteRect[total];
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                int i = r * cols + c;
                rects[i] = new SpriteRect
                {
                    name = prefix + (i + 1).ToString("00"),
                    spriteID = GUID.Generate(),
                    // 纹素原点左下；第 r 行（自上往下）对应 y=(rows-1-r)*CELL
                    rect = new Rect(c * CELL, (rows - 1 - r) * CELL, CELL, CELL),
                    alignment = SpriteAlignment.Center,
                    pivot = new Vector2(0.5f, 0.5f),
                    border = Vector4.zero,
                };
            }
        dp.SetSpriteRects(rects);

        ISpriteNameFileIdDataProvider nameId = dp.GetDataProvider<ISpriteNameFileIdDataProvider>();
        if (nameId != null)
        {
            var pairs = new List<SpriteNameFileIdPair>(total);
            foreach (SpriteRect sr in rects) pairs.Add(new SpriteNameFileIdPair(sr.name, sr.spriteID));
            nameId.SetNameFileIdPairs(pairs);
        }
        dp.Apply();
        ti.SaveAndReimport();

        var map = new Dictionary<string, Sprite>();
        foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(png))
        {
            Sprite sp = o as Sprite;
            if (sp != null && sp.name.StartsWith(prefix)) map[sp.name] = sp;
        }
        var list = new List<Sprite>(map.Values);
        list.Sort(delegate (Sprite a, Sprite b) { return string.CompareOrdinal(a.name, b.name); });
        if (list.Count != total)
            Debug.LogWarning("[NewActorSetup] " + png + " 切出 " + list.Count + " 帧，期望 " + total);
        return list.ToArray();
    }

    // ==================== 建 / 更新 prefab ====================
    private static void BuildOne(ActorDef d)
    {
        // 先切好这一角色全部 clip
        var loaded = new Dictionary<string, Sprite[]>();
        foreach (ActionDef a in d.actions)
        {
            string png = d.artRoot + "/" + a.dir + "/sheet_R.png";
            if (!File.Exists(png)) { Debug.LogWarning("[NewActorSetup] 缺素材，跳过：" + png); continue; }
            Sprite[] frames = Slice(png, d.prefix + a.clip + "_");
            if (frames != null && frames.Length > 0) loaded[png] = frames;
        }
        if (loaded.Count == 0) { Debug.LogError("[NewActorSetup] " + d.displayName + " 一条 clip 都没切出来"); return; }

        bool exists = AssetDatabase.LoadAssetAtPath<GameObject>(d.prefab) != null;
        string goName = Path.GetFileNameWithoutExtension(d.prefab);
        GameObject root = exists ? PrefabUtility.LoadPrefabContents(d.prefab) : new GameObject(goName);
        try
        {
            root.name = goName;
            root.layer = EnemyLayer;             // EnemyFreeze / 攻击判定都按这个层找怪

            SpriteRenderer sr = root.GetComponent<SpriteRenderer>();
            if (sr == null) sr = root.AddComponent<SpriteRenderer>();
            Sprite[] idleFrames;
            loaded.TryGetValue(d.artRoot + "/" + d.actions[0].dir + "/sheet_R.png", out idleFrames);
            if (idleFrames != null && idleFrames.Length > 0) sr.sprite = idleFrames[0];
            ActorSorting.Apply(root, ActorSorting.DefaultOrder);
            EnsureWeapon(root, d, sr);

            Rigidbody2D rb = root.GetComponent<Rigidbody2D>();
            if (rb == null) rb = root.AddComponent<Rigidbody2D>();
            rb.gravityScale = d.flying ? 0f : 4f;   // 投弹手悬浮，不落地
            rb.freezeRotation = true;
            rb.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
            rb.interpolation = RigidbodyInterpolation2D.Interpolate;

            BoxCollider2D col = root.GetComponent<BoxCollider2D>();
            if (col == null) col = root.AddComponent<BoxCollider2D>();
            // 只是占位；真正尺寸由 ActorRig.Fit 按像素反推（幂等）
            col.size = new Vector2(0.9f, 1.0f);
            col.offset = new Vector2(0f, -0.5f);
            col.edgeRadius = 0f;

            EnemyHealth hp = root.GetComponent<EnemyHealth>();
            if (hp == null) hp = root.AddComponent<EnemyHealth>();
            hp.displayName = d.displayName;
            hp.maxHp = d.maxHp;
            hp.hp = d.maxHp;

            SeedanceActor actor = root.GetComponent<SeedanceActor>();
            if (actor == null) actor = root.AddComponent<SeedanceActor>();
            actor.idleClip = d.idleClip;
            actor.specialClip = d.specialClip;
            actor.specialInterval = d.specialInterval;
            actor.specialDuration = d.specialDuration;
            actor.spriteFacesLeft = d.spriteFacesLeft;
            actor.oppositeBodyFacingClips = d.oppositeBodyFacingClips;
            actor.clips = BuildClips(d, loaded);

            // 战斗大脑二选一：已经有 SeedanceCombatBrain（通用 AI，机甲/新角色）时绝不能再装
            // SeedanceBrain —— 一个对象只能有一个 EnemyAgentBase，两套 Decide 会每帧互顶。
            // 2026-11-29 踩点：机甲切成战斗 AI 后再跑 13m 全链，会被这里装回骨架脑 → 又站着不动。
            SeedanceCombatBrain combatBrain = root.GetComponent<SeedanceCombatBrain>();
            SeedanceBrain brain = root.GetComponent<SeedanceBrain>();
            if (brain == null && combatBrain == null) brain = root.AddComponent<SeedanceBrain>();
            if (brain != null)
            {
                bool isSamurai = d.prefab.IndexOf("Samurai", System.StringComparison.OrdinalIgnoreCase) >= 0;
                if (isSamurai)
                {
                    // 武士 15 条 clip 到齐 → 完整 AI（招式表 / 前摇星辉 / 破防）一次装配到位。
                    // 招式数值真源只有 SeedanceBrain.MakeDefaultAttacks() 一处，别在这里手写第二份。
                    brain.fullAI = true;
                    brain.attacks = SeedanceBrain.MakeDefaultAttacks();
                    brain.telegraphEnabled = true;
                    if (root.GetComponent<EnemyPoise>() == null) root.AddComponent<EnemyPoise>();
                    if (root.GetComponent<AttackTelegraph>() == null) root.AddComponent<AttackTelegraph>();
                }
                else
                {
                    brain.fullAI = false;
                    brain.attacks = new AttackSpec[0];   // 骨架期不配招式，绝不打空气
                    brain.telegraphEnabled = false;
                }
                brain.flying = d.flying;
                brain.hoverVy = 0f;
            }
            else if (combatBrain != null)
            {
                // 通用战斗 AI：招式表 / 手感参数由 SeedanceCombatSetup（菜单 12m）负责，这里不覆盖。
                Debug.Log("[NewActorSetup] " + d.prefab + " 已由 SeedanceCombatBrain 接管，跳过 SeedanceBrain");
            }

            // 死亡表现：骨架期（fullAI=false）角色不会自己播 Death，需要这个小组件补上。
            // 幂等：先删后加，避免重跑堆组件。
            SeedanceDeathClip death = root.GetComponent<SeedanceDeathClip>();
            if (d.playDeathClip)
            {
                if (death == null) death = root.AddComponent<SeedanceDeathClip>();
                death.clip = "Death";
            }
            else if (death != null)
            {
                UnityEngine.Object.DestroyImmediate(death);
            }

            // 受击表现：骨架期（fullAI=false）角色受击不会自己播 Hurt，用这个组件订阅 OnDamaged。
            // 幂等：先删后加，避免重跑堆组件。武士/奶蛙有自己的受击逻辑，不开这个开关。
            SeedanceHurtClip hurtFx = root.GetComponent<SeedanceHurtClip>();
            if (d.playHurtClip)
            {
                if (hurtFx == null) hurtFx = root.AddComponent<SeedanceHurtClip>();
                hurtFx.clip = "Hurt";
                hurtFx.hold = 1.0f;
            }
            else if (hurtFx != null)
            {
                UnityEngine.Object.DestroyImmediate(hurtFx);
            }

            // 基础移动：只有配了 LocomotionDef 的角色挂；
            // 重跑时把误挂的组件删掉，保证幂等。
            SeedanceLocomotion loco = root.GetComponent<SeedanceLocomotion>();
            if (d.locomotion != null)
            {
                if (loco == null) loco = root.AddComponent<SeedanceLocomotion>();
                loco.flying = d.locomotion.flying;
                loco.hoverVy = 0f;
                loco.patrolCenterOffsetX = d.locomotion.patrolCenterOffsetX;
                loco.patrolRange = d.locomotion.patrolRange;
                loco.walkSpeed = d.locomotion.walkSpeed;
                loco.runSpeed = d.locomotion.runSpeed;
                loco.alternateWalkRun = d.locomotion.alternateWalkRun;
                loco.walkClip = d.locomotion.walkClip;
                loco.runClip = d.locomotion.runClip;
                loco.idleClipOverride = "";
                loco.oneShotClips = d.locomotion.oneShotClips;
                loco.oneShotInterval = d.locomotion.oneShotInterval;
                loco.oneShotHold = d.locomotion.oneShotHold;
                loco.cliffGuard = d.locomotion.cliffGuard;
                loco.realJump = d.locomotion.realJump;
                loco.jumpVelocity = d.locomotion.jumpVelocity;
                loco.jumpInterval = d.locomotion.jumpInterval;
                loco.jumpClip = d.locomotion.jumpClip;
                loco.comboSequences = d.locomotion.comboSequences != null
                    ? d.locomotion.comboSequences : new string[0];
                loco.comboLinkAt = d.locomotion.comboLinkAt;
            }
            else if (loco != null)
            {
                Object.DestroyImmediate(loco, true);
            }

            if (root.GetComponent<EnemySense>() == null) root.AddComponent<EnemySense>();
            if (root.GetComponent<EnemyMotor>() == null) root.AddComponent<EnemyMotor>();
            // 飞行单位必须把 EnemyMotor 的 gravityScale 也置 0：它 Awake 里会用这个字段
            // **覆盖**刚体的 gravityScale（默认 4），光设 rb.gravityScale=0 不够 ——
            // 蝙蝠 2026-11-30 实测从 y=3.14 一路掉到贴地 y=1.02 就是这个原因。
            {
                EnemyMotor m = root.GetComponent<EnemyMotor>();
                if (m != null) m.gravityScale = d.flying ? 0f : 4f;
            }

            // 2026-11-13 奶蛙 AI 状态机（Patrol → Stance → Dash → Laugh → Convert）。
            // 只挂奶蛙；重跑全链时把误挂到别处的组件删掉，保证幂等。
            bool isNaiwa = d.prefab.IndexOf("Naiwa", System.StringComparison.OrdinalIgnoreCase) >= 0;
            if (isNaiwa)
            {
                if (root.GetComponent<NaiwaAI>() == null) root.AddComponent<NaiwaAI>();
            }
            else
            {
                NaiwaAI stray = root.GetComponent<NaiwaAI>();
                if (stray != null) Object.DestroyImmediate(stray, true);
            }

            string rigInfo;
            ActorRig.Fit(root, out rigInfo);       // 按像素拟合，不手填
            EditorUtility.SetDirty(root);

            PrefabUtility.SaveAsPrefabAsset(root, d.prefab);
            Debug.Log("[NewActorSetup] " + d.displayName + " → " + d.prefab
                + "  clips=" + actor.clips.Length + "  " + rigInfo);
        }
        finally
        {
            if (exists) PrefabUtility.UnloadPrefabContents(root);
            else Object.DestroyImmediate(root);
        }
    }

    /// <summary>
    /// 幂等维护「独立武装件」子节点：有就复用、没有才建，配置缺则删掉。
    ///
    /// 子节点上只有 SpriteRenderer + WeaponAttach，**不挂碰撞体**（ActorRig.Fit 用的是
    /// root 的 GetComponent，不会被刀带偏）；排序 order 由 WeaponAttach 每帧写回，
    /// 因为后面 ActorSorting 会把所有子渲染器统一刷成同一个 order。
    /// </summary>
    private static void EnsureWeapon(GameObject root, ActorDef d, SpriteRenderer bodySr)
    {
        const string strayPrefix = "Weapon_";
        // 先清掉所有旧武装件（配置被删掉时也要能回退，保证幂等）
        var olds = new List<GameObject>();
        for (int i = 0; i < root.transform.childCount; i++)
        {
            Transform c = root.transform.GetChild(i);
            if (c.name.StartsWith(strayPrefix, System.StringComparison.Ordinal)) olds.Add(c.gameObject);
        }
        foreach (GameObject o in olds)
        {
            if (d.weapon != null && o.name == d.weapon.childName) continue;   // 这个待复用
            Object.DestroyImmediate(o, true);
        }
        if (d.weapon == null) return;

        Sprite sp = EnsureSpriteImport(d.weapon.png);
        if (sp == null)
        {
            Debug.LogWarning("[NewActorSetup] 武装件贴图缺失或导入失败，跳过：" + d.weapon.png);
            return;
        }

        Transform t = root.transform.Find(d.weapon.childName);
        GameObject go;
        if (t == null)
        {
            go = new GameObject(d.weapon.childName);
            go.transform.SetParent(root.transform, false);
        }
        else go = t.gameObject;

        go.layer = root.layer;
        go.transform.localPosition = Vector3.zero;
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale = Vector3.one;

        SpriteRenderer wsr = go.GetComponent<SpriteRenderer>();
        if (wsr == null) wsr = go.AddComponent<SpriteRenderer>();
        wsr.sprite = sp;
        wsr.sortingLayerName = ActorSorting.LayerName;
        wsr.sortingOrder = ActorSorting.DefaultOrder + d.weapon.orderOffset;
        wsr.color = Color.white;

        WeaponAttach wa = go.GetComponent<WeaponAttach>();
        if (wa == null) wa = go.AddComponent<WeaponAttach>();
        wa.body = bodySr;
        wa.weapon = wsr;
        wa.basePx = d.weapon.basePx;
        wa.orderOffset = d.weapon.orderOffset;
        wa.pixelsPerUnit = PPU;
        wa.visible = true;
        var list = new List<WeaponAttach.ClipOffset>();
        if (d.weapon.clips != null && d.weapon.offsetsPx != null)
        {
            for (int i = 0; i < d.weapon.clips.Length && i < d.weapon.offsetsPx.Length; i++)
                list.Add(new WeaponAttach.ClipOffset { clip = d.weapon.clips[i], px = d.weapon.offsetsPx[i] });
        }
        wa.clipOffsets = list.ToArray();

        var flist = new List<WeaponAttach.FrameOffset>();
        if (d.weapon.frameOffsets != null)
        {
            for (int i = 0; i < d.weapon.frameOffsets.Length; i++)
            {
                FrameOffDef fo = d.weapon.frameOffsets[i];
                if (fo != null) flist.Add(new WeaponAttach.FrameOffset { clip = fo.clip, frame = fo.frame, px = fo.px });
            }
        }
        wa.frameOffsets = flist.ToArray();
        wa.hiddenClips = d.weapon.hiddenClips ?? new string[0];
    }

    /// <summary>
    /// 强制武装件贴图按「与角色帧同规格」导入：Sprite / 单图 / PPU 128 /
    /// pivot 居中 / Point 过滤 / 不压缩。规格不一致 = 对位全崩（尺寸或轴心差一点，
    /// 刀就会偏出十几像素，且 flipX 的镜像轴也会错开）。
    /// </summary>
    private static Sprite EnsureSpriteImport(string png)
    {
        if (!File.Exists(png)) return null;
        var ti = AssetImporter.GetAtPath(png) as TextureImporter;
        if (ti != null)
        {
            bool dirty = false;
            if (ti.textureType != TextureImporterType.Sprite) { ti.textureType = TextureImporterType.Sprite; dirty = true; }
            if (ti.spriteImportMode != SpriteImportMode.Single) { ti.spriteImportMode = SpriteImportMode.Single; dirty = true; }
            if (!Mathf.Approximately(ti.spritePixelsPerUnit, PPU)) { ti.spritePixelsPerUnit = PPU; dirty = true; }
            if (ti.filterMode != FilterMode.Point) { ti.filterMode = FilterMode.Point; dirty = true; }
            if (ti.mipmapEnabled) { ti.mipmapEnabled = false; dirty = true; }
            if (ti.textureCompression != TextureImporterCompression.Uncompressed)
            { ti.textureCompression = TextureImporterCompression.Uncompressed; dirty = true; }
            if (ti.maxTextureSize < CELL) { ti.maxTextureSize = CELL; dirty = true; }
            var st = new TextureImporterSettings();
            ti.ReadTextureSettings(st);
            if (st.spriteAlignment != (int)SpriteAlignment.Center)
            { st.spriteAlignment = (int)SpriteAlignment.Center; ti.SetTextureSettings(st); dirty = true; }
            if (dirty) ti.SaveAndReimport();
        }
        else
        {
            AssetDatabase.ImportAsset(png, ImportAssetOptions.ForceUpdate);
        }
        return AssetDatabase.LoadAssetAtPath<Sprite>(png);
    }

    private static SeedanceActor.Clip[] BuildClips(ActorDef d, Dictionary<string, Sprite[]> loaded)
    {
        var list = new List<SeedanceActor.Clip>();
        foreach (ActionDef a in d.actions)
        {
            string png = d.artRoot + "/" + a.dir + "/sheet_R.png";
            Sprite[] frames;
            if (!loaded.TryGetValue(png, out frames) || frames == null || frames.Length == 0) continue;
            list.Add(new SeedanceActor.Clip
            {
                name = a.clip, frames = frames, fps = a.fps, loop = a.loop
            });
        }
        return list.ToArray();
    }

    // ==================== 自检 ====================
    public static string Report()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("=== 新角色接入自检 ===");
        foreach (ActorDef d in Actors)
        {
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(d.prefab);
            sb.Append(d.displayName).Append(" (").Append(Path.GetFileNameWithoutExtension(d.prefab)).Append(")：");
            if (prefab == null) { sb.AppendLine("❌ prefab 缺失"); continue; }

            SeedanceActor actor = prefab.GetComponent<SeedanceActor>();
            SpriteRenderer sr = prefab.GetComponent<SpriteRenderer>();
            BoxCollider2D col = prefab.GetComponent<BoxCollider2D>();
            EnemyHealth hp = prefab.GetComponent<EnemyHealth>();
            SeedanceBrain brain = prefab.GetComponent<SeedanceBrain>();
            SeedanceLocomotion loco = prefab.GetComponent<SeedanceLocomotion>();

            string clips = "";
            if (actor != null && actor.clips != null)
                foreach (SeedanceActor.Clip c in actor.clips)
                    clips += c.name + "(" + (c.frames != null ? c.frames.Length : 0) + "帧) ";
            sb.Append("✅ layer=").Append(prefab.layer)
              .Append(" sorting=").Append(sr != null ? sr.sortingLayerName + "/" + sr.sortingOrder : "无")
              .Append(" box=").Append(col != null ? col.size.ToString("0.00") + "@" + col.offset.y.ToString("0.00") : "无")
              .Append(" hp=").Append(hp != null ? hp.maxHp.ToString("0") : "无")
              .Append(" brain=").Append(brain != null ? "有" : "❌无")
              .Append(" 移动=").Append(loco != null ? "±" + loco.patrolRange.ToString("0.0") : "无")
              .Append(" clips=[").Append(clips.Trim()).Append("]")
              .AppendLine();
        }
        return sb.ToString();
    }
}
