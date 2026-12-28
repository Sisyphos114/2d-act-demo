using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Seedance 系**通用战斗大脑**（2026-11-27）。
///
/// 背景：`SeedanceBrain` 是武士专用的（三段连击 / 格挡反击 / 刀身接触帧表全部写死），
/// 它的 fullAI 只在「同时具备 Heavy + Tsuki + Hurt」时自动打开。于是 11-18 之后接入的
/// 浣熊浪人 / 骷髅兵 / 骷髅法师 / 狼人 / 兽人弩手 / 石像魔全部停在「骨架期」：
/// `SeedanceBrain.fullAI == false` → `Decide()` 恒返回 Hold → 只翻朝向，
/// 有攻击 clip 也永远不出招，玩家看到的就是「站在那儿挨打」。
///
/// 本组件补的就是这一段：一套**按 clip 集自动生成招式表**的通用 AI，接进项目既有管线，
/// 不另起一套：
///   · EnemyAgentBase 状态机 / EnemySense / EnemyMotor / BattleWisdom / EnemyGroup；
///   · AttackSpec → InHitBox → PlayerStatusSim.TakeDamage（近战）；
///   · 远程走代码 spawn 的独立投射物：弩手 = EnemyArrow，法师 = EnemyBolt（暗影弹）；
///   · 前摇 **星辉预警**（AttackTelegraph，基类自动挂载）：轻招蓝、重招红 —— 这就是
///     「攻击提示特效」，命中前 0.2s 爆闪，玩家能读招闪避；
///   · 命中反馈走 CombatFeedback（火花 + 音效 + 卡肉 HitStop）。
///   **所有特效都是运行时独立实体，绝不烧进精灵帧。**
///
/// 招式表怎么来：
///   1. `attackClips` 非空 → 按它给的名字取（缺的自动跳过）；
///   2. 为空 → 按固定优先级自动探测：Attack1/2/3 → Combo2/3 → IaiSlash → Attack →
///      LightA/B/C → Heavy → Tsuki（浣熊 6 条、其它角色 1 条）。
///   3. 命中时刻**不写死秒数**：按「接触帧 / 总帧数」的比例 × clip 真实时长反推，
///      12fps / 10fps / 16 帧混在一起也不会错位（比例来自逐帧像素前缘探针
///      Tools/pipeline/attack_contact_probe.py，可用 ClipTune 单条覆盖）。
///
/// ⚠ 一个对象只能有一个 EnemyAgentBase。挂本组件前必须把 SeedanceBrain 摘掉/禁用，
/// 否则两套 Decide 每帧互相顶（编辑器菜单 `Tools/敌人/12` 会自动处理）。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(SeedanceActor))]
public class SeedanceCombatBrain : EnemyAgentBase
{
    public enum CombatStyle
    {
        /// <summary>近战：判定盒 + 卡肉 + 命中火花</summary>
        Melee,
        /// <summary>远程：命中时刻 spawn 独立投射物</summary>
        Ranged,
    }

    // ---------------- 动作号 ----------------
    private const int ACT_IDLE = 0;
    private const int ACT_WALK = 1;
    private const int ACT_HURT = 2;
    private const int ACT_DEATH = 3;
    /// <summary>攻击动作号偏移：第 i 条攻击 clip = ACT_ATK_BASE + i</summary>
    public const int ACT_ATK_BASE = 100;

    [Header("角色档案")]
    public CombatStyle style = CombatStyle.Melee;

    [Tooltip("攻击 clip 名（按顺序）。留空 = 自动探测（Attack1/2/3 → Combo2/3 → IaiSlash → Attack …）")]
    public string[] attackClips = new string[0];

    [Tooltip("每招的基础伤害。单条可用 ClipTune.damage 覆盖")]
    public float attackDamage = 8f;
    [Tooltip("判定盒最远够到距离（身体中心 → 盒最远端）。单条可用 ClipTune.reach 覆盖")]
    public float attackReach = 1.25f;
    [Tooltip("每招冷却（秒）")]
    public float attackCooldown = 1.6f;
    [Tooltip("首帧定格（蓄势）：出招瞬间把动画按在第 0 帧停这么久，玩家能读出「要出手了」")]
    public float windupHold = 0.10f;

    [Header("判定盒")]
    [Tooltip("判定盒高度 = 角色碰撞体高度 × 这个值。<1 表示只框躯干以上")]
    public float hitHeightMul = 0.92f;
    [Tooltip("判定盒中心相对脚底的高度 = 身高 × 这个值")]
    public float hitCenterYMul = 0.5f;

    [Header("命中时刻（接触帧比例）")]
    [Tooltip("接触帧 / 总帧数。默认 0.55 ≈ 挥砍最伸展的那几帧；" +
             "骷髅兵实测 7.5/12 = 0.625、狼人 5.5/12 = 0.458、石像魔 7.5/12 = 0.625")]
    [Range(0.15f, 0.95f)] public float contactRatio = 0.55f;

    [Serializable]
    public class ClipTune
    {
        public string clip;
        [Tooltip("接触帧比例（覆盖全局 contactRatio）；<0 = 不覆盖")]
        public float contactRatio = -1f;
        public float damage = -1f;
        public float reach = -1f;
        public float cooldown = -1f;
        public float windupHold = -1f;
        [Tooltip("招式选择权重；<0 = 用 1")]
        public float weight = -1f;
        [Tooltip("最小距离（远程拉开射程用）；<0 = 用 0")]
        public float minRange = -1f;
        [Tooltip("最大距离；<0 = 用 reach + 1.6（远程用 keepMax + 1）")]
        public float maxRange = -1f;
        [Tooltip("这一招一共结算几次命中（含首段）。0/1 = 单段；3 = 三连抓")]
        public int hitCount = 0;
        [Tooltip("第 2 段起各次命中的时刻（占 clip 比例）；留空 = 从首段到 0.90 均分")]
        public float[] extraHitAt = new float[0];
        [Tooltip("命中卡肉时长（秒）；<0 = 按 damage 自动分级")]
        public float hitstop = -1f;
    }
    public ClipTune[] tunes = new ClipTune[0];

    [Serializable]
    public class ChainRule
    {
        public string from;
        public string to;
        [Tooltip("本段播到 clip 长度的百分之几就把控制权交给下一段（必须 > 接触帧比例）")]
        [Range(0f, 1f)] public float linkAt = 0.88f;
    }
    [Header("连段（可选）")]
    public ChainRule[] chains = new ChainRule[0];
    [Tooltip("连段触发概率（掷骰在出招成功之后做一次）")]
    [Range(0f, 1f)] public float chainChance = 0.7f;

    [Header("低血狂暴（0 = 关闭）")]
    [Tooltip("HP 比例掉到这个值以下进入狂暴：出招权重加分、移速提升。BOSS 二阶段用这个。")]
    [Range(0f, 1f)] public float enrageBelow = 0f;
    [Tooltip("狂暴后每次评估给的出招权重加成（0.45 约等于「更愿意出手」而不是「刷招」）")]
    public float enrageScoreBonus = 0.45f;
    [Tooltip("狂暴后移动速度倍率")]
    public float enrageSpeedMul = 1.25f;
    private bool _enraged;

    [Header("远程连发（1 = 单发）")]
    [Tooltip("一次 Attack clip 内连发几发。>1 时在命中时刻先发一发，其余按 gap 顺延。")]
    [Range(1, 6)] public int volleyCount = 1;
    [Tooltip("连发间隔（秒）。用 WaitForSeconds，卡肉/时停时跟着冻结")]
    public float volleyGap = 0.16f;
    private Coroutine _volley;

    [Header("落砸震地波（0 = 关）")]
    [Tooltip("震地波伤害 = 招式伤害 × 这个系数。> 0 才开启（岩石巨人 0.55）。\n" +
             "波在**命中时刻无条件放**（那是砸地的物理结果，不是命中特效），前后各一圈。")]
    public float quakeDamageMul = 0f;
    [Tooltip("波前推进速度（世界单位/秒）")]
    public float quakeSpeed = 9.5f;
    [Tooltip("前向波射程（世界单位）。这个才是这招真正的范围，reach 只管判定盒")]
    public float quakeRange = 4.4f;
    public float quakeHitstop = 0.10f;
    [Tooltip("后向波的射程/伤害折扣（0.55 = 余波只推一半远、打六成疼）")]
    [Range(0f, 1f)] public float quakeBackRatio = 0.55f;
    [Tooltip("波前实色（岩屑暖白）与辉光（岩苔绿）")]
    public Color quakeCore = new Color(0.95f, 0.88f, 0.62f, 1f);
    public Color quakeGlow = new Color(0.72f, 0.92f, 0.55f, 1f);
    private int _quakeCount;

    [Header("冲撞扑击（0 = 关）")]
    [Tooltip("「原地招够不到、但冲过去能撞到」的距离上限。> 0 才开启（熊 5.2）。\n" +
             "复用同一条 Attack clip：前摇播完就带冲刺，**途中撞到立刻结算并停下**。")]
    public float chargeFrom = 0f;
    public float chargeSpeed = 9.5f;
    [Tooltip("冲刺最长时长（撞不到就收脚进后摇）。\n" +
             "必须 ≤ clip 剩余时长：熊的 Attack 只有 1.0s@12fps，冲刺起点在前摇 0.89s，\n" +
             "留给冲刺的只有 ~0.3s。给 0.7s 会出现「动画已经回正、人还在往前滑」的滑步。")]
    public float chargeMaxTime = 0.55f;
    [Tooltip("冲撞独立冷却（秒）。不吃 Attack 自己的冷却，否则同一个冷却会互相顶掉")]
    public float chargeCooldown = 6f;
    [Tooltip("冲撞伤害倍率（扑击比原地拍更重）")]
    public float chargeDamageMul = 1.35f;
    public float chargeKnockback = 4.6f;
    public float chargeHitstop = 0.20f;
    [Tooltip("冲撞意图的评分。必须高于「推进到够得着」（推进在够不到时有 0.65 加成，实测约 1.4~1.5），" +
             "否则永远轮不到冲撞 —— 初次实测 1.15 就是这么被压掉的")]
    public float chargeScore = 1.95f;

    private float _chargeReadyAt;
    private bool _pendingCharge;
    private float _svLunge, _svGap, _svLungeMax, _svDamage, _svKnockback, _svHitstop;
    private bool _svKnockdown, _svHitDuringLunge;
    private AttackSpec _chargedSpec;
    private bool _charging;
    private int _chargeCount;

    private const string ChargeReason = "冲撞扑击";

    [Header("藤蔓地刺（二阶段招式，0 = 关）")]
    [Tooltip("地刺伤害 = 招式伤害 × 这个系数。> 0 才开启（森林守卫 0.55）。\n" +
             "和震地波同理：在**命中时刻无条件放**，它是「枝蔓扎进地里」的物理结果，不是命中特效。")]
    public float thornDamageMul = 0f;
    [Tooltip("整排地刺最远够到多远（世界单位）。这是这招真正的范围，reach 只管判定盒")]
    public float thornRange = 6.0f;
    [Tooltip("相邻两根刺的间距（世界单位）")]
    public float thornSpacing = 0.82f;
    [Tooltip("从施法者脚下多远开始钻第一根（避免刺穿自己）")]
    public float thornStart = 0.55f;
    [Tooltip("一排几根刺。根数 × 间距 会被 thornRange 截断")]
    [Range(2, 12)] public int thornCount = 6;
    [Tooltip("相邻两根的出土间隔（秒）。0.09 ≈ 读作「一路扎过去」")]
    public float thornInterval = 0.09f;
    [Tooltip("单根刺的地面预警时长（秒）。玩家靠这个来得及侧走")]
    public float thornWarnTime = 0.32f;
    [Tooltip("刺高（世界单位）。守卫体高 4.2u，刺到腰 1.4u 才有威胁感")]
    public float thornHeight = 1.85f;
    [Tooltip("地刺独立冷却（秒）。不吃 Attack 的冷却，否则同一个冷却会互相顶掉")]
    public float thornCooldown = 8f;
    [Tooltip("只在低血狂暴（二阶段）时才可以用")]
    public bool thornEnrageOnly = true;
    [Tooltip("地刺意图的评分。要高于「推进到够得着」（够不到时有 +0.65 加成），否则永远轮不到")]
    public float thornScore = 1.85f;
    [Tooltip("地刺击退（世界单位/秒）。比横扫轻：它主要靠范围压迫，不是把人打飞")]
    public float thornKnockback = 2.2f;
    public float thornKnockbackY = 0.9f;
    public float thornHitstop = 0.07f;
    public Color thornCore = new Color(0.88f, 1f, 0.55f, 1f);
    public Color thornGlow = new Color(0.45f, 0.86f, 0.32f, 1f);

    private const string ThornReason = "藤蔓地刺";
    private float _thornReadyAt;
    private bool _pendingThorns;
    private bool _thisCastThorns;
    private int _thornCount;

    [Header("撞墙硬直（0 = 关）")]
    [Tooltip("冲撞撞墙后「撞懵」多久（秒）。这段里不追不打，是玩家白拿的惩罚窗口")]
    public float wallStunTime = 1.20f;
    [Tooltip("撞墙反弹速度（世界单位/秒）。被墙弹回来一点，读作「撞懵了」")]
    public float wallStunBounce = 2.6f;
    [Tooltip("反弹后多久开始原地锁死（秒）。太短会把反弹吃掉，看不出撞击")]
    public float wallStunSlide = 0.28f;
    private bool _wallHitPending;
    private int _wallStunCount;

    /// <summary>只读：当前是否处于低血狂暴（验收脚本/调试面板用，别在外部写它）</summary>
    public bool IsEnraged { get { return _enraged; } }
    /// <summary>只读：这一轮已放了几次震地波 / 冲撞 / 地刺 / 撞墙硬直（行为验收统计用）</summary>
    public int QuakeCount { get { return _quakeCount; } }
    public int ChargeCount { get { return _chargeCount; } }
    public int ThornCount { get { return _thornCount; } }
    public int WallStunCount { get { return _wallStunCount; } }
    public bool IsCharging { get { return _charging; } }
    public bool HasQuake { get { return quakeDamageMul > 0f; } }
    public bool HasCharge { get { return chargeFrom > 0f; } }
    public bool HasThorns { get { return thornDamageMul > 0f; } }
    public bool HasWallStun { get { return wallStunTime > 0f; } }
    /// <summary>只读：地刺累计命中次数（EnemyThorns 静态计数，含真·命中才 +1）</summary>
    public int ThornHitCount { get { return EnemyThorns.TotalHits; } }

    /// <summary>验收/调试用：把本轮技能计数归零。
    /// （Count 是累计值，不归零的话「这一轮触发几次」会被上一轮的战斗污染）</summary>
    public void ResetSkillCounters()
    {
        _quakeCount = 0;
        _chargeCount = 0;
        _thornCount = 0;
        _wallStunCount = 0;
        _breathSkillCount = 0;
        _boltSkillCount = 0;
        EnemyThorns.ResetHits();
    }

    [Header("远程")]
    [Tooltip("被贴身到这个距离就后撤拉距")]
    public float keepMin = 3.4f;
    [Tooltip("超出这个距离就走过去")]
    public float keepMax = 7.5f;
    [Tooltip("投射物飞行速度")]
    public float projectileSpeed = 13f;
    [Tooltip("生成点高度（相对角色原点）")]
    public float projectileHeight = 0.55f;
    [Tooltip("生成点身前距离（避免在身体里就撞到玩家）")]
    public float projectileForward = 0.72f;
    public float projectileHitstop = 0.09f;
    [Tooltip("true = 暗影弹（骷髅法师）；false = 弩箭（兽人弩手）")]
    public bool useBolt = false;
    [Tooltip("法球内芯色。alpha = 0 → 用 EnemyBolt 默认紫黑（骷髅法师）")]
    public Color projectileCore = new Color(0f, 0f, 0f, 0f);
    [Tooltip("法球辉光色。alpha = 0 → 跟内芯同色")]
    public Color projectileGlow = new Color(0f, 0f, 0f, 0f);

    [Header("特效素材（VfxLibrary，2026-12-07）")]
    [Tooltip("元素属性：fire / ice / dark / ghost / arcane / rock / normal / ground。\n" +
             "只写这一条，弹体 / 爆点 / 吐息光带的具体 prefab 由 VfxLibrary 的元素表决定。\n" +
             "空 = 全部退回旧版代码特效（Dot 球 + FxBurst），战斗逻辑不受影响。")]
    public string vfxElement = "";
    [Tooltip("吐息光带：远程出手时从嘴部朝目标方向喷一下（只对有吐息素材的属性生效）")]
    public bool vfxBreath = true;
    [Tooltip("吐息光带用**自己的**出生点，不跟随投射物。\n" +
             "飞龙是俯身低头喷、冰霜巨龙是平伸脖子喷，两者嘴的高度差 1.7u —— \n" +
             "共用 projectileHeight 必有一边浮在头顶。")]
    public bool breathOwnAnchor = false;
    [Tooltip("吐息出生点：身前距离（仅 breathOwnAnchor 生效）")]
    public float breathForward = 1.5f;
    [Tooltip("吐息出生点：相对角色原点的高度（仅 breathOwnAnchor 生效）")]
    public float breathHeight = 0.5f;
    [Tooltip("近战命中时在命中点补一个元素爆点（大体型 / 重击才开，小怪每爪都炸会糊屏）")]
    public bool vfxMeleeImpact = false;
    [Tooltip("贴地痕迹：出手时在脚下放一张会留在原地的地面特效（树人拍地 = Quake）")]
    public string groundVfx = "";
    [Tooltip("贴地痕迹在脚下往前偏移多少（0 = 正中，正值 = 朝面向方向偏）")]
    public float groundVfxForward = 0.8f;
    [Tooltip("贴地痕迹整体倍率")]
    public float groundVfxScale = 1f;
    private float _nextBreathAt;

    [Header("吐息演出（2026-12-08）")]
    [Tooltip("吐息期间把角色**钉在原地**：喷出到火自己烧完之间不推进、不后撤、不转身。\n" +
             "吐息是一次性 spawn 的世界对象，角色一退，火柱根部就和嘴错开 ——\n" +
             "玩家看到的是「火被丢在原地、人走了」。")]
    public bool breathLockMove = true;
    [Tooltip("吐息开始时给一点镜头轻震（火焰喷出的后坐感）")]
    public bool breathRecoil = true;
    [Tooltip("吐息时在火柱里补飞散火星（序列帧 HitSpark）。\n" +
             "粒子喷射（breathParticles）已经提供更自然的火星，这个默认关，留着当降级方案。")]
    public bool breathSparks = false;
    [Tooltip("吐息的粒子层：嘴部火星喷射流 + 地面余火。\n" +
             "序列帧火柱负责「形状」，粒子负责「不可预测性」—— 每颗火星轨迹都不同，眼睛读不出周期。")]
    public bool breathParticles = true;
    [Tooltip("火龙吐息改用「仿真粒子」版（2026-12-24）：不再用 30 帧序列帧火柱，\n" +
             "整条火柱由粒子系统实时模拟（火芯拉丝 + 外焰团 + 火星 + 嘴部辉光 + 烟尾）。\n" +
             "只对 vfxElement == \"fire\" 生效；关掉则回退到 BreathFire 序列帧。")]
    public bool breathSimFire = true;
    [Tooltip("冰霜巨龙吐息改用「仿真粒子」版 BreathIceSim（2026-12-25）：不再用 30 帧序列帧冰息，\n" +
             "整条冰息由粒子系统实时模拟（冰芯拉丝 + 霜雾团 + 冰晶碎屑 + 嘴部辉光 + 冷雾尾）。\n" +
             "只对 vfxElement == \"ice\" 生效；关掉则回退到 BreathFrost 序列帧。")]
    public bool breathSimIce = true;
    [Tooltip("仿真吐息的嘴部逐帧表（2026-12-25）：按攻击 clip 的帧号给出嘴部偏移（世界单位，相对角色原点，未乘朝向）。\n" +
             "喷火时每帧按 SeedanceActor.CurrentFrame 取对应帧的嘴位，火根才会跟着头一起探出去/收回来。\n" +
             "留空 = 用 breathForward / breathHeight 固定值（不做逐帧跟随）。")]
    public BreathFireSim.MouthKey[] breathMouthKeys;

    private float _breathLockUntil;      // 锁到这一刻（火焰播完）
    private FxFollowAnchor _breathFollow; // 当前火柱的跟随组件（转身时同步朝向）
    private BreathFireSim _breathSim;     // 仿真粒子版火柱（自带跟随/方向）
    private BreathIceSim _breathIceSim;   // 仿真粒子版冰息（同上）

    // ============================================================
    // 远程双技能：吐息 / 弹道（2026-12-25）
    //   背景：龙原来一次 Attack 的接触帧会同时 spawn 弹体（火球/冰棱）和吐息粒子 ——
    //   两个技能糊在同一下里，读起来既不是"喷火"也不是"射火球"。
    //   打开 splitBreathSkills 后拆成两个独立技能（共用同一条 Attack clip，不额外出片）：
    //     · 吐息：中近距离（≤ breathSkillRange）喷火柱/冰息，伤害用「持续伤害带」
    //              （BreathBeamHitRoutine，每 gap 跳一次烧伤/冻伤），不再 spawn 弹体；
    //     · 弹道：远距离（> breathSkillRange 加权）射一发火球/冰棱（EnemyBolt），不喷吐息。
    //   两个技能各有独立冷却，不会被同一招冷却互相顶掉。
    // ============================================================
    [Header("远程双技能：吐息 / 弹道（2026-12-25）")]
    [Tooltip("true = 把远程拆成「吐息」「弹道」两个独立技能（一次出招只出一个，各自冷却）。\n" +
             "只对有吐息素材的属性（vfxElement + vfxBreath）生效；false = 旧行为（弹体与吐息同出）。")]
    public bool splitBreathSkills = false;
    [Tooltip("吐息技能的最大使用距离（|dx| ≤ 这个值才选吐息）")]
    public float breathSkillRange = 4.8f;
    [Tooltip("吐息技能独立冷却（秒）")]
    public float breathSkillCooldown = 3.6f;
    [Tooltip("弹道技能独立冷却（秒）；≤ 0 用 Attack 自己的 attackCooldown")]
    public float boltSkillCooldown = 0f;
    [Tooltip("两技能都就绪时的评分权重（吐息默认略高：范围内优先喷，冷却时弹道补位）")]
    public float breathSkillWeight = 1.10f;
    public float boltSkillWeight = 1.0f;
    [Tooltip("吐息总伤害倍率（相对 spec.damage；按 breathHitTicks 分跳结算）")]
    public float breathDamageMul = 1.15f;
    [Tooltip("吐息伤害带长度（世界单位，从角色身前向施法方向）")]
    public float breathHitLength = 3.2f;
    [Tooltip("吐息伤害带半高（世界单位，以嘴部高度为中心）")]
    public float breathHitHalfHeight = 0.65f;
    [Tooltip("吐息伤害带每跳间隔（秒）；须 ≤ 0.45s 的追打窗口（5 跳 × 0.10 = 0.40s）")]
    public float breathHitGap = 0.10f;
    [Tooltip("吐息总伤害跳数（须在 Attack clip 的剩余时长内跳完）")]
    [Range(1, 12)] public int breathHitTicks = 5;

    // 2026-12-25：弹道技能（火球 / 冰棱）的「聚波」前摇。
    //   旧：远程一出手就是「站定 0.2s → 播 Attack clip 0.6s → 接触帧直接蹦出一颗火球」，
    //       玩家没有"它在蓄力"的读招依据（吐息至少有火柱持续喷）。
    //   今：弹道出招时先在起手定格里多站 boltChargeHold 秒，嘴边聚出一颗越来越大的能量球
    //       （MouthChargeSim：旋入火星 + 收束环 + 球体脉动），攻击 clip 照常播，接触帧球爆亮发射。
    //   只对 splitBreathSkills 下的弹道技能生效（火龙 / 冰龙），不影响其他远程怪。
    [Header("弹道聚波前摇（火球 / 冰棱，2026-12-25）")]
    [Tooltip("弹道技能额外前摇（秒）：加在起手定格里（角色站定聚波，之后才播攻击 clip）；0 = 不加")]
    public float boltChargeHold = 0.38f;
    [Tooltip("聚拢半径（世界单位）：火星 / 收束环从这么远处旋入嘴边")]
    public float boltChargeRadius = 1.05f;
    [Tooltip("聚波球体尺寸倍率")]
    public float boltChargeOrbScale = 1.0f;
    [Tooltip("聚波特效排序层内序号（默认 56：在吐息 50~53 之上、前景遮挡 60+ 之下）")]
    public int boltChargeOrder = 56;

    private float _breathSkillReadyAt;
    private float _boltSkillReadyAt;
    private int _pendingRangedMode;   // 0=旧行为 1=吐息 2=弹道（DecideRanged 写，EnterAttack 消费）
    private int _rangedMode;          // 本次出招实际模式（OnAttackHit / SpawnProjectile 读）
    private int _breathSkillCount;    // 验收统计：吐息技能已出次数
    private int _boltSkillCount;      // 验收统计：弹道技能已出次数
    private Coroutine _breathHitCo;   // 吐息持续伤害带协程
    private MouthChargeSim _chargeSim; // 本次弹道出招的聚波特效（发射时 Release，打断/结束销毁）
    private float _boltExtraHold;      // 本次出招的聚波额外前摇（AttackExtraHold 读，仅弹道模式 > 0）
    private const string BreathSkillReason = "龙息吐息";
    private const string BoltSkillReason = "远程弹道";

    /// <summary>只读：远程双技能各自已出次数（行为验收用）</summary>
    public int BreathSkillCount { get { return _breathSkillCount; } }
    public int BoltSkillCount { get { return _boltSkillCount; } }

    [Header("外观 / 提示")]
    [Tooltip("轻招星辉颜色（重招固定红）")]
    public Color telegraphLightColor = new Color(0.45f, 0.88f, 1f, 1f);
    [Tooltip("轻招星辉尺寸（角色可见身高倍数）。1.1 左右 = 比身体略大一圈，能看清又不挡动作")]
    public float telegraphLightSpan = 1.10f;
    [Tooltip("重招星辉尺寸（角色身高倍数）。IaiSlash / 石像魔重砸这类大招给 1.4~1.5")]
    public float telegraphHeavySpan = 1.35f;
    [Tooltip("星辉绝对尺寸上限（世界单位）。0 = 不限制。\n" +
             "石像魔 / 浣熊这类大体型按身高倍数算会得到 3u+ 的光斑盖住半个身子，用这个封顶")]
    public float telegraphMaxWorld = 1.90f;

    [Header("死亡")]
    [Tooltip("没有 Death clip 的角色（如石像魔）：死亡后停多久淡出")]
    public float noDeathHold = 1.2f;

    // ---------------- 运行时 ----------------
    private SeedanceActor _actor;
    private string[] _atk = new string[0];
    private float _bodyHeight = 1.6f;
    private LayerMask _groundMask;

    private string _lastClip = "";
    private int _lastAtkIndex = -1;
    private float _lastAtkTime = -99f;

    private int _comboNextIndex = -1;
    private float _comboLinkAt;

    /// <summary>给 PlayableCharacter 等外部逻辑看：这具身体现在由本大脑驱动。</summary>
    public bool CombatReady { get { return _atk.Length > 0; } }
    public int AttackCount { get { return _atk.Length; } }

    // ============================================================
    // 动作号 → clip
    // ============================================================
    protected override int ActionIdle { get { return ACT_IDLE; } }
    protected override int ActionWalk { get { return ACT_WALK; } }
    protected override int ActionHurt { get { return _actor != null && _actor.HasClip("Hurt") ? ACT_HURT : ACT_IDLE; } }
    protected override int ActionDeath { get { return HasDeath ? ACT_DEATH : ACT_IDLE; } }
    // 没有破防素材：原地待机代替（基类会停住不动，视觉上仍是硬直）
    protected override int ActionStagger { get { return -1; } }
    // 没有后撤步素材：返回 -1 让基类借用 Walk 循环演出（滑步拉开）
    protected override int ActionDodge { get { return -1; } }
    protected override int ActionBuff { get { return -1; } }

    private bool HasDeath { get { return _actor != null && _actor.HasClip("Death"); } }

    // ============================================================
    // 生命周期
    // ============================================================
    protected override void Awake()
    {
        _actor = GetComponent<SeedanceActor>();
        BuildAttackList();

        // 人格：远程自保、近战按体型分档（setup 会写 prefab，这里只是兜底）
        if (personality.label == "通用")
            personality = style == CombatStyle.Ranged ? EnemyPersonality.Caster() : EnemyPersonality.Brute();
        if (style == CombatStyle.Ranged)
        {
            personality.preferredGap = Mathf.Clamp(keepMin + 0.6f, 2.4f, 6f);
            // 法师 / 弩手不抢近战令牌，否则同屏有近战怪时永远轮不到它出手
            personality.patience = Mathf.Max(personality.patience, 0.7f);
        }
        else personality.preferredGap = Mathf.Max(1.25f, attackReach + 0.15f);

        telegraphEnabled = true;

        // 站定高度必须**在 base.Awake 之前**算好：基类 Awake 里会调 EnsureDefaultAttacks()
        // 生成招式表，判定盒高度依赖这个值（晚算会用默认 1.6 兜底，石像魔/浣熊的盒子就不对了）。
        _bodyHeight = MeasureBodyHeight();

        base.Awake();

        _groundMask = LayerMask.GetMask("Ground");
        if (_groundMask.value == 0) _groundMask = 1;

        if (style == CombatStyle.Ranged) walkSpeed = Mathf.Max(walkSpeed, 1.2f);

        // 星辉绝对尺寸封顶（基类 Awake 已经把组件建好并 Configure 过了）
        if (_telegraph != null && telegraphMaxWorld > 0.01f)
            _telegraph.maxWorldSpan = telegraphMaxWorld;
    }

    protected override void Start()
    {
        base.Start();
        SuppressLegacyDrivers();
        if (_actor != null) _actor.SetExternalControl(true);
        if (_actor != null) _actor.Play(_actor.idleClip, true);
        _lastClip = _actor != null ? _actor.CurrentClip : "";

        // 远程双技能：出生时两技能都立即可用（吐息优先：范围内先喷，之后冷却期由弹道补位）
        _breathSkillReadyAt = 0f;
        _boltSkillReadyAt = 0f;
        _pendingRangedMode = 0;
        _rangedMode = 0;
    }

    /// <summary>
    /// 把「骨架期」那一套视觉驱动全部让位：
    ///   · SeedanceLocomotion 会在 LateUpdate 写 rb.position / vx 并抢 Walk，必须整段停掉；
    ///   · SeedanceHurtClip / SeedanceDeathClip 也会在 LateUpdate 抢 Hurt/Death，
    ///     而本大脑已经由基类的 HurtRoutine / HandleDeath 播同一条 clip，两套重复播会闪帧。
    /// </summary>
    private void SuppressLegacyDrivers()
    {
        SeedanceLocomotion loco = GetComponent<SeedanceLocomotion>();
        if (loco != null && loco.enabled) loco.enabled = false;

        SeedanceHurtClip hurt = GetComponent<SeedanceHurtClip>();
        if (hurt != null && hurt.enabled) hurt.enabled = false;

        SeedanceDeathClip death = GetComponent<SeedanceDeathClip>();
        if (death != null && death.enabled) death.enabled = false;
    }

    /// <summary>角色可见高度（碰撞体世界高度优先；取不到就按精灵单元估）</summary>
    private float MeasureBodyHeight()
    {
        Collider2D col = GetComponent<Collider2D>();
        if (col != null && col.bounds.size.y > 0.2f) return col.bounds.size.y;

        SpriteRenderer sr = GetComponentInChildren<SpriteRenderer>();
        if (sr != null && sr.sprite != null)
        {
            // 精灵单元是 4×4，角色本体大约占 40% —— 只作兜底，正常走不到这里
            return Mathf.Max(0.8f, sr.bounds.size.y * 0.42f);
        }
        return 1.6f;
    }

    /// <summary>
    /// 收集攻击 clip：显式列表优先，空则按优先级自动探测。
    /// 顺序 = 招式表顺序（连段规则按名字解析，不依赖顺序）。
    /// </summary>
    private void BuildAttackList()
    {
        List<string> list = new List<string>(8);
        if (attackClips != null && attackClips.Length > 0)
        {
            for (int i = 0; i < attackClips.Length; i++)
            {
                string n = attackClips[i];
                if (!string.IsNullOrEmpty(n) && _actor != null && _actor.HasClip(n) && !list.Contains(n))
                    list.Add(n);
            }
        }

        if (list.Count == 0 && _actor != null)
        {
            string[] order = { "Attack1", "Attack2", "Attack3", "Combo2", "Combo3", "IaiSlash",
                               "Attack", "LightA", "LightB", "LightC", "Heavy", "Tsuki" };
            for (int i = 0; i < order.Length; i++)
                if (_actor.HasClip(order[i])) list.Add(order[i]);
        }

        _atk = list.ToArray();
        if (_atk.Length == 0)
            Debug.LogWarning("[战斗AI] " + name + " 没有任何攻击 clip → 只会追人不会出招", this);
    }

    // ============================================================
    // 招式表
    // ============================================================
    protected override void EnsureDefaultAttacks()
    {
        if (attacks == null || attacks.Length == 0) attacks = MakeAttacks();
    }

    private ClipTune TuneOf(string clip)
    {
        if (tunes == null) return null;
        for (int i = 0; i < tunes.Length; i++)
            if (tunes[i] != null && tunes[i].clip == clip) return tunes[i];
        return null;
    }

    /// <summary>按 clip 集生成招式表（不写死秒数：时序在 CacheClipLengths 里按真实帧长反推）</summary>
    public AttackSpec[] MakeAttacks()
    {
        AttackSpec[] arr = new AttackSpec[_atk.Length];
        for (int i = 0; i < _atk.Length; i++)
        {
            string clip = _atk[i];
            ClipTune t = TuneOf(clip);
            float reach = t != null && t.reach > 0f ? t.reach : attackReach;
            float dmg = t != null && t.damage > 0f ? t.damage : attackDamage;
            float cd = t != null && t.cooldown > 0f ? t.cooldown : attackCooldown;
            float hold = t != null && t.windupHold >= 0f ? t.windupHold : windupHold;
            float weight = t != null && t.weight >= 0f ? t.weight : 1f;

            float minR = t != null && t.minRange >= 0f ? t.minRange
                       : (style == CombatStyle.Ranged ? keepMin * 0.7f : 0f);
            // 近战的 maxRange 就取「判定盒真实够到 + 玩家半宽余量」，不要在够不着的地方出招
            // （否则原地挥空刷屏，看起来像 AI 坏了）；远程射程按 keepMax 给。
            // 余量从 0.6 收到 0.4（2026-11-27 实机：1.57u 处连出 Attack2/3，判定盒到 1.45u，全是空刀）。
            // 2026-11-28 再收到 0.30：主角胶囊体半宽 = 0.35u（Hero CapsuleCollider2D size.x 0.7），
            // 所以只要 maxRange ≤ reach + 0.30，出招那一刻判定盒**一定**能碰到人；
            // 取 0.4 会留 0.10u 的"看起来够得着、其实差一点"的空刀带（狼人实测就是这里挥空）。
            float maxR = t != null && t.maxRange > 0f ? t.maxRange
                       : (style == CombatStyle.Ranged ? keepMax + 1.2f : reach + 0.30f);

            // 多段命中：hitCount > 1 时把"拍子"算出来，后续段的时刻按 clip 比例定（跟 fps 无关）
            int hits = t != null && t.hitCount > 1 ? t.hitCount : 1;
            float[] extraHits = t != null && t.extraHitAt != null ? t.extraHitAt : new float[0];
            if (hits > 1 && extraHits.Length == 0)
            {
                // 没显式给拍子：从首段之后到 0.90 均分
                float first = t != null && t.contactRatio > 0f ? t.contactRatio : contactRatio;
                extraHits = new float[hits - 1];
                for (int h = 0; h < extraHits.Length; h++)
                    extraHits[h] = Mathf.Lerp(first, 0.90f, (h + 1f) / hits);
            }
            float stop = t != null && t.hitstop >= 0f ? t.hitstop
                       : (dmg >= 14f ? 0.16f : (dmg >= 9f ? 0.11f : 0.09f));

            arr[i] = new AttackSpec
            {
                name = clip,
                actionId = ACT_ATK_BASE + i,
                windupHold = hold,
                // 真正的值由 CacheClipLengths 按 contactRatio × clip 时长重算
                windup = Mathf.Max(0.12f, 0.4f),
                active = 0.10f,
                recover = 0.32f,
                minRange = minR,
                maxRange = maxR,
                cooldown = cd,
                damage = dmg,
                poiseDamage = Mathf.Max(4f, dmg * 0.9f),
                knockback = 2.0f + dmg * 0.08f,
                hitstop = stop,
                hitCount = hits,
                extraHitAt = extraHits,
                ranged = style == CombatStyle.Ranged,
                // 判定盒：中心在身前 55% 处、宽度 90% → 最远端正好 = reach
                hitOffsetX = reach * 0.55f,
                hitWidth = reach * 0.90f,
                hitHeight = _bodyHeight * hitHeightMul,
                hitOffsetY = _bodyHeight * hitCenterYMul,
                // 远程不抢近战令牌（否则同屏近战怪会把名额占死）
                needsToken = style == CombatStyle.Melee,
                weight = weight,
                interruptibleByHeavy = dmg >= 16f,
            };
        }
        return arr;
    }

    /// <summary>
    /// 把 clip 真实时长写进招式，并把 windup 对齐到「接触帧」。
    /// 接触帧按比例算（不写死秒数）：12fps / 15fps / 10fps 混排也不会错位。
    /// </summary>
    protected override void CacheClipLengths()
    {
        base.CacheClipLengths();
        if (_actor == null || attacks == null) return;

        for (int i = 0; i < attacks.Length && i < _atk.Length; i++)
        {
            AttackSpec spec = attacks[i];
            if (spec == null) continue;
            string clip = _atk[i];
            float dur = _actor.DurationOf(clip);
            if (dur <= 0.01f) continue;

            spec.clipLength = Mathf.Max(spec.clipLength, dur);
            ClipTune t = TuneOf(clip);
            float ratio = t != null && t.contactRatio > 0f ? t.contactRatio : contactRatio;
            float contact = dur * ratio;
            // HitTime = windupHold + windup，所以 windup 要扣掉定格那一段
            spec.windup = Mathf.Max(0.06f, contact - Mathf.Max(0f, spec.windupHold));
            if (style == CombatStyle.Ranged) spec.windup = Mathf.Max(0.18f, spec.windup);   // 远程留足读招窗口
        }
    }

    protected override string ActionNameGuess(int actionId)
    {
        if (actionId >= ACT_ATK_BASE)
        {
            int i = actionId - ACT_ATK_BASE;
            if (i >= 0 && i < _atk.Length) return _atk[i];
        }
        switch (actionId)
        {
            case ACT_WALK: return "Walk";
            case ACT_HURT: return "Hurt";
            case ACT_DEATH: return "Death";
            default: return "Idle";
        }
    }

    // ============================================================
    // 外观
    // ============================================================
    private string ClipFor(int actionId)
    {
        if (actionId >= ACT_ATK_BASE)
        {
            int i = actionId - ACT_ATK_BASE;
            if (i >= 0 && i < _atk.Length) return _atk[i];
            return _actor != null ? _actor.idleClip : "Idle";
        }
        switch (actionId)
        {
            case ACT_WALK:
                if (_actor != null && _actor.HasClip("Walk")) return "Walk";
                break;
            case ACT_HURT:
                if (_actor != null && _actor.HasClip("Hurt")) return "Hurt";
                break;
            case ACT_DEATH:
                if (HasDeath) return "Death";
                break;
        }
        return _actor != null ? _actor.idleClip : "Idle";
    }

    protected override void ApplyPoseRaw(int actionId, int dir)
    {
        if (_actor == null) _actor = GetComponent<SeedanceActor>();
        if (_actor == null) return;

        _actor.SetDir(dir);
        string clip = ClipFor(actionId);
        if (string.IsNullOrEmpty(clip)) return;

        // 去重：基类 FaceTowardsTarget 翻朝向时会重设同一个动作，
        // 不去重帧号会被每帧重置、动画卡在第 0 帧。
        if (clip == _lastClip && _actor.CurrentClip == clip) return;
        _lastClip = clip;

        _actor.Play(clip, true);

        // 挥砍风切（纯音效，不进精灵帧）：攻击 clip 起播的那一拍
        if (actionId >= ACT_ATK_BASE && style == CombatStyle.Melee)
            CombatFeedback.Whoosh(TipPos(0.85f, _bodyHeight * 0.55f));
    }

    private Vector3 TipPos(float offsetX, float offsetY)
    {
        return transform.position + new Vector3(_dir * offsetX, offsetY, 0f);
    }

    // 星辉（攻击提示）锚点 / 尺寸 / 颜色
    protected override Vector2 DefaultTelegraphAnchor
    {
        get { return style == CombatStyle.Ranged ? new Vector2(0.94f, 0.60f) : new Vector2(0.97f, 0.55f); }
    }

    protected override Vector2 DefaultTelegraphScale
    {
        get { return new Vector2(telegraphLightSpan, telegraphHeavySpan); }
    }

    protected override Color DefaultTelegraphLightColor { get { return telegraphLightColor; } }

    protected override bool IsHeavyAttack(AttackSpec spec)
    {
        if (spec == null) return false;
        // 地刺那一发按重招闪红：玩家要能一眼分出「这是横扫」还是「脚下要长刺了」
        if (_thisCastThorns) return true;
        if (spec.damage >= 14f || spec.launch >= 4f) return true;
        // 名字层面的大招也算重（星辉变红，提示更醒目）
        string n = spec.name ?? "";
        if (n.StartsWith("Iai") || n.StartsWith("Heavy") || n.StartsWith("Attack3") || n.StartsWith("Combo3"))
            return true;
        return false;
    }

    // ============================================================
    // 决策
    // ============================================================
    protected override EnemyIntent Decide()
    {
        if (_dead || _atk.Length == 0)
            return EnemyIntent.Of(EnemyIntentKind.Hold, 1f, "没有攻击素材：只贴近不进攻");

        // 吐息还没烧完：站定。攻击 clip 往往比火焰短（火焰 1.0s），
        // 结束瞬间如果立刻 Retreat，火柱就留在原地跟嘴分家 —— 用户 2026-12-08 反馈的正是这个。
        if (Time.time < _breathLockUntil)
            return EnemyIntent.Of(EnemyIntentKind.Hold, 1f, "吐息中站定");

        RenewEnrage();
        return style == CombatStyle.Ranged ? DecideRanged() : DecideMelee();
    }

    /// <summary>
    /// 吐息期间每帧按住水平速度。
    /// 只靠 AttackRoutine 开头那次 <c>StopX</c> 不够：受击击退、地面接触分离、
    /// 玩家物理顶着都会让身体滑出去几十像素，而火柱钉在世界坐标上 —— 一滑就错位。
    /// </summary>
    protected override void Update()
    {
        if (!_dead && Time.time < _breathLockUntil)
        {
            _motor.StopX();
            if (_breathFollow != null) _breathFollow.SetDir(_dir);
            if (_breathSim != null) _breathSim.SetDir(_dir);
            if (_breathIceSim != null) _breathIceSim.SetDir(_dir);
        }
        base.Update();
    }

    /// <summary>低血狂暴：只在跨越阈值那一帧翻转状态，别每帧写字段（Inspector 上看得出来、日志也不刷屏）</summary>
    private void RenewEnrage()
    {
        if (enrageBelow <= 0f || _health == null) return;
        bool now = _health.Hp01 <= enrageBelow;
        if (now == _enraged) return;
        _enraged = now;
        if (logBrain)
            Debug.Log("[战斗AI] " + name + (now ? " 进入狂暴（HP " + _health.Hp01.ToString("0.00") + "）" : " 狂暴结束"), this);
    }

    private EnemyIntent DecideMelee()
    {
        EnemySense s = _sense;
        float hp01 = _health != null ? _health.Hp01 : 1f;
        float dist = Mathf.Abs(s.Dx);
        bool tokenFree = EnemyGroup.TokenAvailable(this);
        bool haveToken = EnemyGroup.HasToken(this);

        // 超出「判定盒真实够到 + 玩家半宽」就不再原地挥空，改为推进
        bool outOfReliable = dist > attackReach + 0.40f;

        List<EnemyIntent> list = BattleWisdom.NewList();

        // ① 读招闪避
        bool dodgeReady = _dodgeCdLeft <= 0f && _reactionLock <= 0f;
        float dodge = _wisdom.ScoreDodge(s, hp01, dodgeReady);
        if (dodge > 0f)
            list.Add(EnemyIntent.Of(EnemyIntentKind.Dodge, dodge, "读招后撤"));

        // ② 招式评分
        for (int i = 0; i < attacks.Length; i++)
        {
            AttackSpec spec = attacks[i];
            if (spec == null) continue;
            float score = _wisdom.ScoreAttack(spec, s, CooldownLeft(i), tokenFree, hp01, _damageMul);
            if (score <= 0f) continue;

            // 够不到：原地招压分（避免"站桩挥空"刷屏）
            if (outOfReliable) score -= 0.85f;
            // 狂暴：整体更愿意出手（不缩短冷却，只抬权重，避免变成刷招机器）
            if (_enraged) score += enrageScoreBonus;
            // 连段接续：上一招刚打完的窗口内优先出下一段
            if (i == _comboNextIndex && Time.time - _lastAtkTime < 1.4f) score += 0.55f;
            // 抓破绽：重招加分
            if (s.Vulnerability >= 0.7f && spec.damage >= 14f) score += 0.30f;

            if (score <= 0f) continue;
            EnemyIntent it = EnemyIntent.Of(EnemyIntentKind.Attack, score, spec.name);
            it.attackIndex = i;
            list.Add(it);
        }

        // ②-b 冲撞扑击：原地拍够不到、冲过去撞得着的「中距真空带」
        // 不加这条的话，熊在「判定盒外一点」到「冲锋距离」之间只会一直往前走，
        // 玩家读到的就是「这熊不攻击只贴脸」。冲撞要令牌（同屏只许一个怪出招）。
        if (chargeFrom > 0f && Time.time >= _chargeReadyAt && attacks.Length > 0 && attacks[0] != null)
        {
            float standReach = attacks[0].Reach + 0.45f;   // 原地招真实够到 + 玩家半宽余量
            if (dist > standReach && dist <= chargeFrom && tokenFree)
            {
                EnemyIntent it = EnemyIntent.Of(EnemyIntentKind.Attack, chargeScore, ChargeReason);
                it.attackIndex = 0;
                it.speedScale = 1f;
                list.Add(it);
            }
        }

        // ②-c 藤蔓地刺（二阶段）：原地招够不太到、但还在"地刺射程"内的中距封锁。
        // 复用同一条 Attack clip（张臂前推），真正打人的是地上的刺 —— 所以它和
        // 冲撞一样，是"用同一条动画演出另一种招式"，不额外消耗出片额度。
        if (thornDamageMul > 0f && attacks.Length > 0 && attacks[0] != null
            && Time.time >= _thornReadyAt && tokenFree
            && (!thornEnrageOnly || _enraged))
        {
            // 只在「判定盒边缘之外」用地刺：贴身还放就是重复伤害，读不出"中距封锁"的定位
            float thornNear = attacks[0].Reach * 0.85f;
            if (dist > thornNear && dist <= thornRange)
            {
                EnemyIntent it = EnemyIntent.Of(EnemyIntentKind.Attack, thornScore, ThornReason);
                it.attackIndex = 0;
                it.speedScale = 1f;
                list.Add(it);
            }
        }

        // ③ 位置
        float approach = _wisdom.ScoreApproach(s, dist);
        if (outOfReliable) approach += 0.65f;      // 够不着就强制推进
        if (approach > 0f)
        {
            int dir = s.Dx >= 0f ? 1 : -1;
            if (dist < 1.0f && !tokenFree) dir = -dir;
            EnemyIntent it = EnemyIntent.Of(EnemyIntentKind.Approach, approach, "推进到够得着");
            it.moveDir = dir;
            it.speedScale = 1f * (_enraged ? enrageSpeedMul : 1f);
            list.Add(it);
        }

        int allies = EnemyGroup.AliveCountNear(transform.position, 7f, this);
        float flank = _wisdom.ScoreFlank(s, allies, haveToken, tokenFree);
        if (flank > 0f)
        {
            int side = EnemyGroup.SuggestFlankSide(this, s.PlayerPos.x);
            float slotX = EnemyGroup.FlankPointX(s.PlayerPos.x, side);
            int dir = transform.position.x < slotX ? 1 : -1;
            bool arrived = Mathf.Abs(transform.position.x - slotX) < 0.5f;
            EnemyIntent it = EnemyIntent.Of(EnemyIntentKind.Flank, arrived ? flank * 0.3f : flank,
                                           arrived ? "守住侧翼" : "绕到侧翼");
            it.moveDir = arrived ? 0 : dir;
            it.speedScale = 0.85f * (_enraged ? enrageSpeedMul : 1f);
            list.Add(it);
        }

        list.Add(EnemyIntent.Of(EnemyIntentKind.Hold, _wisdom.ScoreHold(s, hp01), "等冷却"));

        bool pressured = s.PlayerAttacking && s.PlayerFacingMe && dist < 3.0f;
        float retreat = _wisdom.ScoreRetreat(s, hp01, pressured);
        if (retreat > 0f)
        {
            EnemyIntent it = EnemyIntent.Of(EnemyIntentKind.Retreat, retreat, "脱离接触");
            it.speedScale = 0.9f * (_enraged ? enrageSpeedMul : 1f);
            list.Add(it);
        }

        EnemyIntent best = _wisdom.PickBest(list, EnemyIntent.Of(EnemyIntentKind.Hold, 0f, "观望"));
        // 只有「最终选中的就是这个冲撞/地刺意图」才在出招时改写这一招的玩法。
        // 用 reason 认领：列表里只有一处会写 ChargeReason / ThornReason，比按 score 比更稳。
        _pendingCharge = best.kind == EnemyIntentKind.Attack && best.reason == ChargeReason;
        _pendingThorns = best.kind == EnemyIntentKind.Attack && best.reason == ThornReason;
        if (logBrain) Debug.Log("[战斗AI] " + name + " " + best + " dist=" + dist.ToString("0.0"), this);
        return best;
    }

    /// <summary>远程：被贴身先撤、射程内站桩、太远走过去（口径同 ArcherBrain）</summary>
    private EnemyIntent DecideRanged()
    {
        EnemySense s = _sense;
        float hp01 = _health != null ? _health.Hp01 : 1f;
        float dist = Mathf.Abs(s.Dx);

        List<EnemyIntent> list = BattleWisdom.NewList();

        bool dodgeReady = _dodgeCdLeft <= 0f && _reactionLock <= 0f;
        float dodge = _wisdom.ScoreDodge(s, hp01, dodgeReady);
        if (dodge > 0f)
            list.Add(EnemyIntent.Of(EnemyIntentKind.Dodge, dodge + 0.25f, "被近身，后跳"));

        bool split = splitBreathSkills && vfxBreath;
        for (int i = 0; i < attacks.Length; i++)
        {
            AttackSpec spec = attacks[i];
            if (spec == null) continue;
            if (!split)
            {
                // 旧行为：远程固定传 tokenOk = true（射箭不该和近战抢出手名额，否则永远轮不到）
                float score = _wisdom.ScoreAttack(spec, s, CooldownLeft(i), true, hp01, _damageMul);
                if (_enraged) score += enrageScoreBonus;
                if (score > 0f)
                {
                    EnemyIntent it = EnemyIntent.Of(EnemyIntentKind.Attack, score, spec.name);
                    it.attackIndex = i;
                    list.Add(it);
                }
                continue;
            }

            // 双技能：不使用 Attack 的公用冷却（否则两个技能互相顶掉），各走自己的就绪时刻。
            // 基础射程/破绽评分仍用 ScoreAttack（cd 传 0）。
            float baseScore = _wisdom.ScoreAttack(spec, s, 0f, true, hp01, _damageMul);
            if (baseScore <= 0f) continue;
            if (_enraged) baseScore += enrageScoreBonus;

            // 吐息：中近距离内可用，越近越愿意喷
            if (Time.time >= _breathSkillReadyAt && dist <= breathSkillRange)
            {
                float sc = baseScore * breathSkillWeight;
                sc += 0.10f * Mathf.Clamp01(1f - dist / Mathf.Max(0.1f, breathSkillRange));
                EnemyIntent it = EnemyIntent.Of(EnemyIntentKind.Attack, sc, BreathSkillReason);
                it.attackIndex = i;
                list.Add(it);
            }

            // 弹道：远距离（吐息范围之外）加权；范围之内吐息冷却时自动由它补位
            if (Time.time >= _boltSkillReadyAt)
            {
                float sc = baseScore * boltSkillWeight;
                if (dist > breathSkillRange) sc += 0.22f;
                EnemyIntent it = EnemyIntent.Of(EnemyIntentKind.Attack, sc, BoltSkillReason);
                it.attackIndex = i;
                list.Add(it);
            }
        }

        int toward = s.Dx >= 0f ? 1 : -1;
        if (dist < keepMin)
        {
            int away = -toward;
            if (_motor != null && _motor.BlockedOrCliff(away))
            {
                list.Add(EnemyIntent.Of(EnemyIntentKind.Hold, 0.55f, "退无可退，原地施法"));
            }
            else
            {
                EnemyIntent it = EnemyIntent.Of(EnemyIntentKind.Retreat, 1.15f, "被贴身 → 后撤拉距");
                it.moveDir = away;
                it.speedScale = 1f * (_enraged ? enrageSpeedMul : 1f);
                list.Add(it);
            }
        }
        else if (dist > keepMax)
        {
            EnemyIntent it = EnemyIntent.Of(EnemyIntentKind.Approach, 1.0f, "太远 → 进入射程");
            it.moveDir = toward;
            it.speedScale = 0.9f * (_enraged ? enrageSpeedMul : 1f);
            list.Add(it);
        }
        else
        {
            EnemyIntent it = EnemyIntent.Of(EnemyIntentKind.Hold, 0.35f, "射程内等冷却");
            if (dist < keepMin + 1.0f) it.moveDir = -toward;
            it.speedScale = 0.6f * (_enraged ? enrageSpeedMul : 1f);
            list.Add(it);
        }

        EnemyIntent best = _wisdom.PickBest(list, EnemyIntent.Of(EnemyIntentKind.Hold, 0f, "观望"));
        _pendingRangedMode = 0;
        if (best.kind == EnemyIntentKind.Attack)
        {
            if (best.reason == BreathSkillReason) _pendingRangedMode = 1;
            else if (best.reason == BoltSkillReason) _pendingRangedMode = 2;
        }
        if (logBrain) Debug.Log("[远程AI] " + name + " " + best + " d=" + dist.ToString("0.00"), this);
        return best;
    }

    // ============================================================
    // 出招 / 连段
    // ============================================================
    protected override void EnterAttack(int index, string reason)
    {
        if (index < 0 || index >= attacks.Length || attacks[index] == null) return;

        // 冲撞扑击：在 base 起手之前就把这条 Attack 改成「冲刺撞人」——
        // 因为基类在起手时要读 spec.damage 决定星辉轻重（16 点应该是重招红圈）。
        bool wantCharge = _pendingCharge && index == 0 && Time.time >= _chargeReadyAt;
        _pendingCharge = false;
        if (wantCharge) BeginCharge(attacks[0]);

        // 藤蔓地刺：同一套改写思路，但只挂一个标记 —— 招式参数不变（仍是枝蔓横扫），
        // 只是"命中时刻额外从地里长出一排刺"。标记必须在 base.EnterAttack 之前写好，
        // 因为基类起手时就会用 IsHeavyAttack 决定星辉颜色（地刺按重招闪红）。
        bool wantThorns = _pendingThorns && index == 0 && Time.time >= _thornReadyAt
                          && thornDamageMul > 0f && (!thornEnrageOnly || _enraged);
        _pendingThorns = false;
        _thisCastThorns = wantThorns;

        // 远程双技能：DecideRanged 选中的模式（1 吐息 / 2 弹道）带到本次出招
        int wantRangedMode = (splitBreathSkills && style == CombatStyle.Ranged && vfxBreath) ? _pendingRangedMode : 0;
        _pendingRangedMode = 0;
        _rangedMode = wantRangedMode;

        // 弹道（火球/冰棱）：本次出招加「聚波」额外前摇（AttackRoutine 起手时读 AttackExtraHold）
        bool boltCast = wantRangedMode == 2 && useBolt;
        _boltExtraHold = boltCast ? Mathf.Max(0f, boltChargeHold) : 0f;

        _lastClip = "";        // 同一招连续出两次也要从第 0 帧重播
        bool wasAttacking = _state == AiState.Attack;   // 基类在 Attack 中会直接 return，不能误判成起手成功
        base.EnterAttack(index, reason);

        if (wasAttacking || _state != AiState.Attack || _currentAttack != attacks[index])
        {
            if (wantCharge) EndCharge();     // 起手就被打断：把 spec 还原，别把冲刺留给下一招
            _rangedMode = 0;
            _boltExtraHold = 0f;
            return;
        }

        // 聚波特效：从出招瞬间开始聚，总时长 = 额外前摇 + 到接触帧的 HitTime（发射那一下由 OnAttackHit Release）
        if (boltCast)
        {
            float total = _boltExtraHold + attacks[index].HitTime;
            float f0 = breathOwnAnchor ? breathForward : projectileForward;
            float h0 = breathOwnAnchor ? breathHeight : projectileHeight;
            if (breathMouthKeys != null && breathMouthKeys.Length > 0)
            {
                f0 = breathMouthKeys[0].forward;
                h0 = breathMouthKeys[0].height;
            }
            Color core = projectileCore.a > 0f ? projectileCore : EnemyBolt.BoltColor;
            Color glow = projectileGlow.a > 0f
                ? projectileGlow
                : new Color(projectileCore.r * 0.62f, projectileCore.g * 0.42f, projectileCore.b * 0.30f, 1f);
            ClearChargeFx();
            _chargeSim = MouthChargeSim.Spawn(transform, f0, h0, _dir, total,
                                              boltChargeRadius, boltChargeOrbScale, core, glow,
                                              breathMouthKeys, ActionNameGuess(attacks[index].actionId),
                                              boltChargeOrder);
        }

        _lastAtkIndex = index;
        _lastAtkTime = Time.time;

        // 双技能各自独立冷却（从起手计时）：吐息与弹道不互相顶掉。
        // 同时把基类写入的公用冷却清零，避免 split 分支之外再读它导致双重等待。
        if (wantRangedMode != 0)
        {
            _cd[index] = 0f;
            if (wantRangedMode == 1)
            {
                _breathSkillCount++;
                _breathSkillReadyAt = Time.time + Mathf.Max(0.5f, breathSkillCooldown);
            }
            else
            {
                _boltSkillCount++;
                _boltSkillReadyAt = Time.time + Mathf.Max(0.5f,
                    boltSkillCooldown > 0f ? boltSkillCooldown : attacks[index].cooldown);
            }
        }

        // 连段计划：按名字解析下一条（浣熊 Attack1 → Combo2 → Combo3）
        _comboNextIndex = -1;
        _comboLinkAt = 0f;
        if (chains == null || chains.Length == 0) return;
        string from = attacks[index].name;
        for (int i = 0; i < chains.Length; i++)
        {
            ChainRule r = chains[i];
            if (r == null || r.from != from || string.IsNullOrEmpty(r.to)) continue;
            int next = IndexOfClip(r.to);
            if (next < 0 || next == index) continue;
            if (CooldownLeft(next) > 0f) continue;
            if (UnityEngine.Random.value > chainChance) continue;
            _comboNextIndex = next;
            _comboLinkAt = Mathf.Clamp01(r.linkAt);
            break;
        }
    }

    private int IndexOfClip(string clip)
    {
        for (int i = 0; i < _atk.Length; i++) if (_atk[i] == clip) return i;
        return -1;
    }

    /// <summary>弹道（火球/冰棱）出招时的聚波额外前摇（由 EnterAttack 写入，仅本次弹道 > 0）。</summary>
    protected override float AttackExtraHold(AttackSpec spec)
    {
        return _boltExtraHold;
    }

    protected override float ComboLinkTime(AttackSpec spec)    {
        if (_comboNextIndex < 0 || spec == null || _comboLinkAt <= 0.01f) return -1f;
        int i = spec.actionId - ACT_ATK_BASE;
        if (i < 0 || i >= _atk.Length) return -1f;
        float dur = _actor != null ? _actor.DurationOf(_atk[i]) : 0f;
        if (dur <= 0.01f) return -1f;
        float link = Mathf.Max(0f, spec.windupHold) + dur * _comboLinkAt;
        return Mathf.Max(0f, link);
    }

    protected override int ComboFollowUp(AttackSpec spec)
    {
        int next = _comboNextIndex;
        _comboNextIndex = -1;
        if (next < 0 || next >= attacks.Length || attacks[next] == null) return -1;
        if (CooldownLeft(next) > 0f) return -1;
        return next;
    }

    /// <summary>收掉还没发射的聚波特效并清掉额外前摇（收招 / 死亡 / 新一次出招前调用）。</summary>
    private void ClearChargeFx()
    {
        if (_chargeSim != null)
        {
            Destroy(_chargeSim.gameObject);
            _chargeSim = null;
        }
        _boltExtraHold = 0f;
    }

    protected override void EndAttack()
    {
        _comboNextIndex = -1;
        if (_charging) EndCharge();
        _thisCastThorns = false;
        if (_breathHitCo != null) { StopCoroutine(_breathHitCo); _breathHitCo = null; }
        ClearChargeFx();

        // 撞墙硬直：冲撞撞在墙上被结束掉这一招（reason 由基类的撞墙回调置位）。
        // 必须在 base.EndAttack() **之后**起协程 —— 基类会把状态改成 Idle，协程再接管成
        // Stagger，否则会被基类这一行覆盖掉，熊撞完墙立刻正常追人。
        bool wallStun = _wallHitPending;
        _wallHitPending = false;

        base.EndAttack();
        if (wallStun && !_dead && wallStunTime > 0.01f) StartCoroutine(WallStunRoutine());
    }

    // ============================================================
    // 冲撞扑击：临时改写 AttackSpec，让基类走「冲刺途中判定」分支
    // ============================================================
    private void BeginCharge(AttackSpec spec)
    {
        if (spec == null || _charging) return;

        _chargedSpec = spec;
        _svLunge = spec.lungeSpeed;
        _svGap = spec.gapCloseFrom;
        _svLungeMax = spec.lungeMaxTime;
        _svDamage = spec.damage;
        _svKnockback = spec.knockback;
        _svHitstop = spec.hitstop;
        _svKnockdown = spec.knockdown;
        _svHitDuringLunge = spec.hitDuringLunge;

        spec.lungeSpeed = chargeSpeed;
        spec.gapCloseFrom = 0.01f;      // > 0 才会走基类的位移分支
        spec.hitDuringLunge = true;     // 途中撞到立刻结算，不冲过头
        spec.lungeMaxTime = chargeMaxTime;
        spec.damage = _svDamage * chargeDamageMul;
        spec.knockback = chargeKnockback;
        spec.hitstop = chargeHitstop;
        spec.knockdown = true;          // 被熊正面撞飞该倒地，这是这招存在的理由

        _charging = true;
        _chargeCount++;
        _chargeReadyAt = Time.time + chargeCooldown;

        if (logBrain)
            Debug.Log("[战斗AI] " + name + " 冲撞扑击发动 伤害=" + spec.damage.ToString("0.0"), this);
    }

    private void EndCharge()
    {
        AttackSpec spec = _chargedSpec;
        if (spec != null)
        {
            spec.lungeSpeed = _svLunge;
            spec.gapCloseFrom = _svGap;
            spec.lungeMaxTime = _svLungeMax;
            spec.damage = _svDamage;
            spec.knockback = _svKnockback;
            spec.hitstop = _svHitstop;
            spec.knockdown = _svKnockdown;
            spec.hitDuringLunge = _svHitDuringLunge;
        }
        _chargedSpec = null;
        _charging = false;
    }

    // ============================================================
    // 命中结算 + 特效
    // ============================================================
    protected override void OnAttackHit(AttackSpec spec)
    {
        if (spec == null) return;

        if (style == CombatStyle.Ranged)
        {
            bool split = splitBreathSkills && vfxBreath;
            // 弹道发射：聚波球在此刻爆亮（先 Release 再 spawn 弹体，读作"球炸开变成火球/冰棱"）
            if (_rangedMode == 2 && _chargeSim != null)
            {
                _chargeSim.Release();
                _chargeSim = null;
            }
            // 内部按 _rangedMode 决定：split 下只出弹道 或 只出吐息
            SpawnProjectile(spec);

            if (split && _rangedMode == 1)
            {
                // 吐息：持续伤害带（每 gap 跳一次；玩家走出吐息带 / 被打断就吃不到）
                if (_breathHitCo != null) StopCoroutine(_breathHitCo);
                _breathHitCo = StartCoroutine(BreathBeamHitRoutine(spec));
            }
            else if (!split && volleyCount > 1)
            {
                // 旧行为连发（飞龙三连）：首发已经在命中时刻出去了，其余按 gap 顺延。
                // 用协程而不是计时器字段：卡肉/时停会冻结 Time.timeScale，协程跟着停，和全场一致。
                if (_volley != null) StopCoroutine(_volley);
                _volley = StartCoroutine(VolleyRoutine(spec, volleyCount - 1));
            }
            return;
        }

        DamageResult r = DefaultMeleeHit(spec);

        // 落砸震地波：**命中不命中都要放** —— 它是「砸在地上」的物理结果，
        // 不是命中特效。放得早于判定结果判断，玩家在判定盒外也会被波追上。
        if (quakeDamageMul > 0f) SpawnQuake(spec);

        // 贴地痕迹（纯视觉）：树人拍地这种「一招下去地面留痕」的读法，
        // 只放特效、不加判定 —— 范围伤害由判定盒和地刺负责，别在这里偷偷加伤害。
        if (!string.IsNullOrEmpty(groundVfx)) SpawnGroundMark();

        // 藤蔓地刺：同理无条件放。贴脸时有判定盒的横扫，够不着时靠地上这一排刺。
        if (_thisCastThorns)
        {
            _thisCastThorns = false;
            SpawnThorns(spec);
        }

        if (r != DamageResult.Applied && r != DamageResult.Killed) return;

        // 命中点取玩家躯干中心：火花贴在被打的人身上，而不是按自己刀尖估
        Vector3 at = transform.position;
        if (_sense.Player != null)
        {
            Collider2D pc = _sense.Player.GetComponent<Collider2D>();
            at = pc != null ? (Vector3)pc.bounds.center : _sense.Player.transform.position;
            at.y += 0.05f;
        }

        int strength = spec.damage >= 14f ? 2 : (spec.damage >= 9f ? 1 : 0);
        CombatFeedback.Hit(at, _dir, strength);

        // 元素爆点（重击 / 大体型才开）：叠在 CombatFeedback 的小火花之上，给"这一拳是冰/火/岩"的属性
        if (vfxMeleeImpact) SpawnMeleeImpact(at, strength);

        if (logBrain)
            Debug.Log("[战斗AI] " + name + " " + spec.name + " 命中·卡肉 " + spec.hitstop.ToString("0.00") + "s", this);
    }

    /// <summary>命中点的元素爆点（冰霜碎裂 / 火焰爆开 / 岩石崩裂）。</summary>
    private void SpawnMeleeImpact(Vector3 at, int strength)
    {
        string fx = VfxLibrary.ImpactOf(vfxElement);
        if (fx == null) return;
        float s = strength >= 2 ? 1.5f : (strength >= 1 ? 1.2f : 1.0f);
        VfxLibrary.Spawn(fx, at, s, 16, _dir);
    }

    /// <summary>
    /// 贴地痕迹（纯视觉，不带判定）：在脚前放一张会停在最后一帧的地面特效，
    /// 读作"这一下把地面砸开了"。损伤仍由判定盒 / 地刺结算，这里绝不加伤害。
    /// </summary>
    private void SpawnGroundMark()
    {
        Vector2 p = new Vector2(transform.position.x + _dir * groundVfxForward, FeetWorldY());
        // holdLastFrame：裂纹留在原地（播完压住最后一帧），而不是像爆点一样自己消失。
        // lifetime 必须给：留痕不会自己销毁，不给寿命每出一次招就永久多一张裂纹。
        // ⚠ 不要再叠 ShockRing：那套环是透视扁椭圆（2.0u × 0.5u），叠上去只剩一条细白线，
        //   加噪不加分。地面的"推力"靠裂纹 + 落地扬尘 + 镜头震动三件套读。
        // Vfx2/Quake 素材内容宽 2.81u（旧素材包 1.45u，宽了一倍），倍率按宽度换算，
        // 否则留痕会摊成 9.5u 糊满屏。
        VfxLibrary.Spawn(groundVfx, p, groundVfxScale * 0.52f, 7, _dir, true, null, 1f, 0.55f);
    }

    /// <summary>
    /// 落砸震地波：从脚底前后各推一圈贴地冲击波（前全额、后打折）。
    /// 波自己负责判定与视觉，大脑只负责"什么时候放、放多大"。
    /// </summary>
    private void SpawnQuake(AttackSpec spec)
    {
        float dmg = spec.damage * quakeDamageMul * _damageMul;
        // ⚠ 这些 prefab 的根节点在**精灵中心**，不是脚底（熊 root y=2.16 / 脚底 y=1.00）。
        // 直接用 transform.position 会把波放在腰高，看着像"半空里滚光环"。
        Vector2 feet = new Vector2(transform.position.x, FeetWorldY());
        EnemyQuake.SpawnPair(feet, _dir, dmg, quakeSpeed, quakeRange, quakeHitstop,
                             _groundMask, gameObject, quakeCore, quakeGlow, quakeBackRatio);
        // 砸地该有一下镜头震动：不靠卡肉（没打中人就没有卡肉），单独给一次轻震
        CameraShake.Pulse(0.35f, 0.20f);
        _quakeCount++;

        if (logBrain)
            Debug.Log("[战斗AI] " + name + " 震地波 ×2 伤害=" + dmg.ToString("0.0")
                      + " 射程=" + quakeRange.ToString("0.0"), this);
    }

    /// <summary>
    /// 藤蔓地刺（二阶段）：从脚底沿朝向前方，按间隔一路"扎"出去一排尖刺。
    /// 守卫本体只有一条枝蔓横扫的 clip，这招就是「同一条动画，威胁范围从 3.2u 推到 6u」——
    /// 玩家远距离站着不动的舒服区被它吃掉，二阶段才有"不能光退着打"的压迫感。
    /// </summary>
    private void SpawnThorns(AttackSpec spec)
    {
        float dmg = spec.damage * thornDamageMul * _damageMul;
        Vector2 feet = new Vector2(transform.position.x, FeetWorldY());

        // 根数按射程截断：最后一根不该长在 thornRange 之外（否则射程参数是假的）
        int n = thornCount;
        if (thornStart + (n - 1) * thornSpacing > thornRange)
            n = Mathf.Max(2, Mathf.FloorToInt((thornRange - thornStart) / Mathf.Max(0.05f, thornSpacing)) + 1);
        n = Mathf.Clamp(n, 2, 12);

        EnemyThorns.SpawnRow(feet, _dir, n, thornSpacing, thornStart, thornInterval, thornWarnTime,
                             thornHeight, dmg, thornCore, thornGlow, _groundMask, gameObject,
                             thornKnockback, thornKnockbackY, thornHitstop);

        _thornReadyAt = Time.time + thornCooldown;
        _thornCount++;
        CameraShake.Pulse(0.30f, 0.16f);

        if (logBrain)
            Debug.Log("[战斗AI] " + name + " 藤蔓地刺 ×" + n + " 伤害=" + dmg.ToString("0.0")
                      + " 射程=" + (thornStart + (n - 1) * thornSpacing).ToString("0.0"), this);
    }

    /// <summary>
    /// 撞墙硬直：冲撞撞到墙 → 反弹一下、原地"撞懵"，这段时间不追不打。
    /// 这是玩家正面躲开冲撞后应得的惩罚窗口（躲到侧面让熊撞墙，比硬拼更划算）。
    /// </summary>
    private System.Collections.IEnumerator WallStunRoutine()
    {
        _wallStunCount++;
        _state = AiState.Stagger;      // 基类 Update 里 Stagger 直接 return，由本协程驱动
        _stateTimer = 0f;
        _motor.StopX();

        // 撞击反冲：被墙弹回来一点，读作"撞懵了"而不是"贴着墙站着"
        _motor.LaunchVelocity(new Vector2(-_dir * wallStunBounce, 1.15f));

        // 有 Hurt 素材就播一次踉跄（只播一遍，不循环：循环会变成"一直在抖"）
        if (_actor != null && _actor.HasClip("Hurt"))
        {
            _lastClip = "";
            _actor.Play("Hurt", true);
        }
        else ApplyPose(ActionIdle, _dir);

        int layerID = SortingLayer.NameToID("Gameplay");
        float t = 0f;
        float starT = 0.12f;

        while (t < wallStunTime)
        {
            if (_dead || _state != AiState.Stagger) yield break;   // 死了 / 被破防接管：退出
            t += Time.deltaTime;

            // 前 0.28s 让反弹惯性把身体推出去，之后锁死（否则会一路滑走）
            if (t > Mathf.Max(0.05f, wallStunSlide)) _motor.StopX();

            // 头顶晕眩星：每 0.20s 在头顶撒三撮小亮点（左中右各一），读作「眼前转星星」。
            // 单个 FxBurst 只会在一点上"炸一下"，三点并排才像晕眩 —— 不为此新建特效系统。
            starT += Time.deltaTime;
            if (starT >= 0.20f)
            {
                starT = 0f;
                float headY = FeetWorldY() + _bodyHeight * 1.12f;
                float sway = Mathf.Sin(t * 9.0f) * 0.26f;
                for (int k = -1; k <= 1; k++)
                {
                    FxBurst.Spawn(new Vector3(transform.position.x + sway + k * 0.30f, headY + Mathf.Abs(k) * 0.05f, 0f),
                                  0.52f, layerID, 14,
                                  new Color(1f, 0.88f, 0.22f, 0.95f),
                                  new Color(1f, 0.72f, 0.12f, 0.70f),
                                  0.32f, 4, BuffFxAssets.Diamond, 0.16f, 0.95f, 1.4f);
                }
            }
            yield return null;
        }

        if (_dead) yield break;
        _state = AiState.Idle;
        _stateTimer = 0.20f;
        ApplyPose(ActionIdle, _dir);
        if (logBrain) Debug.Log("[战斗AI] " + name + " 撞墙硬直结束（" + wallStunTime.ToString("0.00") + "s）", this);
    }

    /// <summary>撞墙瞬间：墙体崩尘 + 一次明显的镜头震动（这是"撞懵"的听觉/视觉依据）</summary>
    protected override void OnLungeWallHit(Vector2 at)
    {
        if (wallStunTime <= 0.01f) return;
        _wallHitPending = true;

        int layerID = SortingLayer.NameToID("Gameplay");
        // 撞墙 = 大团尘土（序列帧的扬尘拱），比菱形火花更能读成"撞进墙里"
        // 2026-12-08 换新素材（视频生成 282x149，prefab 缩放 2 → 1 倍缩放约 4.4u 宽），
        // 旧素材 128px 时这里用 1.8 → 约 1.8u；按新素材宽度折算成 0.41 保持屏幕上大小不变。
        if (VfxLibrary.Spawn(VfxLibrary.DustBurst, new Vector3(at.x, at.y, 0f), 0.41f, 12, -_dir) == null)
        {
            FxBurst.Spawn(new Vector3(at.x, at.y, 0f), 1.15f, layerID, 12,
                          new Color(0.90f, 0.84f, 0.72f, 0.85f),
                          new Color(0.66f, 0.60f, 0.50f, 0.55f),
                          0.58f, 11, BuffFxAssets.Diamond, 0.20f, 1.30f, 2.6f);
        }
        CameraShake.Pulse(0.62f, 0.24f);

        if (logBrain) Debug.Log("[战斗AI] " + name + " 冲撞撞墙 → 硬直 " + wallStunTime.ToString("0.00") + "s", this);
    }

    /// <summary>
    /// 远程连发（飞龙吐息三连）：首发已在命中时刻发出，这里只补后续几发。
    /// 每发都用「当前」位置重新算生成点（怪可能已在后退拉距）。
    /// </summary>
    private System.Collections.IEnumerator VolleyRoutine(AttackSpec spec, int extra)
    {
        for (int k = 0; k < extra; k++)
        {
            yield return new WaitForSeconds(volleyGap);
            if (_dead) { _volley = null; yield break; }
            SpawnProjectile(spec);
        }
        _volley = null;
    }

    /// <summary>远程：在命中时刻生成独立投射物（弩手 = 箭，法师 = 暗影弹）</summary>
    private void SpawnProjectile(AttackSpec spec)
    {
        Vector2 from = (Vector2)transform.position + new Vector2(_dir * projectileForward, projectileHeight);
        float dmg = spec.damage * _damageMul;

        // 远程双技能：split 下按本次模式只出「弹道」或只出「吐息」；旧行为两者都出
        bool split = splitBreathSkills && vfxBreath;
        bool doBolt = !split || _rangedMode == 2;
        bool doBreath = !split || _rangedMode == 1;

        if (doBolt)
        {
            if (useBolt)
            {
                // 配色：alpha>0 才覆盖默认紫黑（飞龙吐息用橙红），glow 留空则跟内芯同色系
                Color core = projectileCore;
                Color glow = projectileGlow.a > 0f
                    ? projectileGlow
                    : new Color(projectileCore.r * 0.62f, projectileCore.g * 0.42f, projectileCore.b * 0.30f, 1f);
                if (projectileCore.a <= 0f) { core = EnemyBolt.BoltColor; glow = EnemyBolt.BoltGlow; }

                EnemyBolt.Spawn(from, _dir, dmg, projectileSpeed, projectileHitstop, _groundMask, gameObject,
                                core, glow,
                                VfxLibrary.ProjectileOf(vfxElement),
                                VfxLibrary.ImpactOf(vfxElement));
            }
            else
                EnemyArrow.Spawn(from, _dir, dmg, projectileSpeed, projectileHitstop, _groundMask, gameObject);
        }

        // 吐息光带：飞龙「从嘴里喷出去」的那一条。
        // 只在首发播（连发 3 发时每发都喷会叠成一片糊），且 0.6s 内不重复（多段招之间也是同一次吐息）。
        if (doBreath && vfxBreath && Time.time >= _nextBreathAt)
        {
            string breath = VfxLibrary.BreathOf(vfxElement);
            // 2026-12-24：火龙（fire）改走「仿真粒子」版 BreathFireSim；
            // 2026-12-25：冰霜巨龙（ice）同样改走 BreathIceSim。仿真失败自动回退序列帧。
            bool useSimFire = breathSimFire && vfxElement == "fire";
            bool useSimIce = breathSimIce && vfxElement == "ice";
            if (breath != null || useSimFire || useSimIce)
            {
                _nextBreathAt = Time.time + 0.6f;
                // pivot 在帧左端（beam 类 pivot.x≈0.05），放在嘴部正好从嘴边往外长。
                //
                // ⚠ 2026-12-08 第三次改：收火改成**倒放生长段**，不再靠整体淡出收尾。
                //
                //   前两版：素材换成 PB 原版的「生长段」后，只播到"喷满"就交给 lifetime 整体淡出。
                //   问题：火柱满长之后长度不变、整条同时变淡 → 读起来还是"被抹掉/被切断"，
                //   而不是火自己烧完。用户反馈"回放段还是播一下吧，不然还是会有被截断的感觉"。
                //
                //   但素材自带的 31-44 消散段不能直接用：那段是「火团被吹散」——
                //   从**根部**断开，远端那团悬空往前飘再碎成火星（帧 34 起根部已无火焰）。
                //   在 2D 横版里读起来是"火柱脱手飞出去"，比整体淡出更糟。
                //
                //   现在 prefab 用 30 帧 @30fps = 1.0s 的**正放+倒放**序列：
                //     5-11  生长 13px → 177px（0.23s 内"唰"地喷满）
                //     12-22 满长，火团同时扩散（高度 29 → 42px）
                //     21-5  倒放：火舌从远端一节节缩回嘴边 → 这才是"火自己烧完"
                //   倒放段隔帧抽稀过（素材 22-11 长度几乎不变，原样倒放会"挂着不动"0.37s）。
                //   末端停在 13px 小火苗，交给 FxAutoFade 淡出，像余烬。
                //   sprite 重复引用同一批贴图，没有新增资源。
                //
                //   lifetime 1.01s：1.0s 播完 → 立刻 0.35s 淡出（此时只剩嘴边一点火苗）。
                //
                //   yStretch 2.0：素材 192x64 只有 0.47u 高（旧 AI 素材 2.06u），
                //   直接铺出去是一条细线，和龙身（3.3u）不成比例；纵拉 2 倍后 0.94u，
                //   是龙身高的 1/4，读起来是"一股火"而不是"一根线"。
                //
                // ⚠ 2026-12-08 第四次改（用户：喷火时角色还在动，火就留在原地）：
                //   火柱是一次性 spawn 的世界对象，原来只决定"出生点"，之后不跟随。
                //   攻击 clip（1.2s）里角色是站定的，但 clip 一结束 AI 立刻 Retreat 拉距，
                //   而火焰要烧 1.0s —— 人退了、火留在原地，看起来就是"火被丢在地上"。
                //   现在三件事一起做：
                //     ① FxFollowAnchor：火柱每帧贴嘴（被击退/转身也脱不了嘴）
                //     ② breathLockMove：火焰播完之前角色不推进/不后撤（Update 里每帧 StopX）
                //     ③ FxFlicker + 火星 + 轻震：让"持续喷出"有体积感和后坐感
                //
                //   order 50（原来是 13）：World_Demo 的树丛/前景装饰在 35~39，
                //   13 会被整棵树盖住 —— 实机里只看到龙张嘴、没有火。火是发光体，
                //   应该压在角色与中景装饰之上；60+ 是前景遮挡层，留给它。
                float mouthFwd = breathOwnAnchor ? breathForward : projectileForward;
                float mouthHgt = breathOwnAnchor ? breathHeight : projectileHeight;
                Vector2 bpos = (Vector2)transform.position + new Vector2(_dir * mouthFwd, mouthHgt);

                const float BreathSimDuration = 1.0f;
                GameObject bfx = null;
                bool useSim = false;
                if (useSimFire || useSimIce)
                {
                    // 吐息由粒子系统实时模拟：自带贴嘴跟随（owner/forward/height/dir + 逐帧嘴位表），
                    // 不再需要 FxFollowAnchor / FxFlicker（湍流与随机寿命本身就是"活体感"）。
                    string simClip = ActionNameGuess(spec.actionId);
                    if (useSimFire)
                    {
                        _breathSim = BreathFireSim.Spawn(transform, mouthFwd, mouthHgt, _dir,
                                                         BreathSimDuration, 3.0f, true,
                                                         breathMouthKeys, simClip);
                        if (_breathSim != null) { bfx = _breathSim.gameObject; useSim = true; }
                    }
                    else
                    {
                        _breathIceSim = BreathIceSim.Spawn(transform, mouthFwd, mouthHgt, _dir,
                                                           BreathSimDuration, 3.0f, true,
                                                           breathMouthKeys, simClip);
                        if (_breathIceSim != null) { bfx = _breathIceSim.gameObject; useSim = true; }
                    }
                    // 粒子资源异常 → useSim 保持 false，回退序列帧
                }

                if (!useSim && breath != null)
                {
                    bfx = VfxLibrary.Spawn(breath, (Vector3)bpos, 1f, 50, _dir, false, null,
                                           1f, 1.01f, 2f, 0);
                    if (bfx != null)
                    {
                        FxFollowAnchor follow = bfx.AddComponent<FxFollowAnchor>();
                        follow.Setup(transform, mouthFwd, mouthHgt, _dir);
                        _breathFollow = follow;

                        bfx.AddComponent<FxFlicker>();
                    }
                }

                if (bfx != null)
                {
                    float dur = BreathSimDuration;
                    if (!useSim)
                    {
                        FxSpriteBurst burst = bfx.GetComponent<FxSpriteBurst>();
                        if (burst != null && burst.frames != null && burst.fps > 0.01f)
                            dur = burst.frames.Length / burst.fps;
                    }
                    if (breathLockMove)
                        _breathLockUntil = Mathf.Max(_breathLockUntil, Time.time + dur + 0.05f);

                    if (breathRecoil) CameraShake.Pulse(0.09f, 0.05f);
                    if (breathSparks) StartCoroutine(BreathSparks(mouthFwd, mouthHgt, dur));

                    if (breathParticles)
                    {
                        Color[] bc = vfxElement == "ice" ? BreathParticles.FrostColors : BreathParticles.FireColors;
                        // 仿真版内部已经带火星 + 嘴部辉光，不再叠独立火星流（会重复糊屏）
                        if (!useSim)
                            BreathParticles.AttachSpray(transform, mouthFwd, mouthHgt, _dir, dur, bc);
                        // 地面余火：火柱扫过的地面留 5 处，自己烧 3 秒后熄灭
                        BreathParticles.ScorchGround(bpos, _dir, 3f, _groundMask, 5, bc);
                    }
                }
            }
        }

        // 出手瞬间手上闪一下：让"法术/弩机真的放出来了"看得见（吐息技能不闪手，火从嘴里来）
        if (doBolt) CombatFeedback.PlayFx("HitLight", from, _dir);

        if (logBrain)
            Debug.Log("[远程AI] " + name + " 出手 " + spec.name + " 伤害=" + dmg.ToString("0.0"), this);
    }

    // ============================================================
    // 吐息持续伤害带（远程双技能 · 吐息技能，2026-12-25）
    // ============================================================
    /// <summary>
    /// 吐息技能：split 模式下吐息不再靠 EnemyBolt 结算伤害，而是在与仿真粒子同长的窗口里
    /// 对着「从嘴边往前的一整条矩形带」分跳结算。玩家停在火柱里会一直吃跳伤（烧伤 / 冻伤），
    /// 走出火柱就停 —— 读起来是「喷射压制」，和「一发弹体」区分开。
    /// 每跳走 PlayerStatusSim.TakeDamage（与火球同入口），击退 / 卡肉给小值，
    /// 避免连续硬直把玩家锁死。
    /// </summary>
    private System.Collections.IEnumerator BreathBeamHitRoutine(AttackSpec spec)
    {
        int ticks = Mathf.Max(1, breathHitTicks);
        float gap = Mathf.Max(0.04f, breathHitGap);
        float total = Mathf.Max(0.1f, spec.damage * _damageMul * breathDamageMul);
        float per = total / ticks;
        string clip = ActionNameGuess(spec.actionId);

        for (int k = 0; k < ticks; k++)
        {
            if (_dead) break;
            // 被打断（切 Hurt / 离开 Attack clip）就停喷停烧
            if (_state != AiState.Attack || _actor == null || _actor.CurrentClip != clip)
                break;

            float mouthHgt = breathOwnAnchor ? breathHeight : projectileHeight;
            TryBreathBeamTick(per, mouthHgt, k);
            if (k < ticks - 1) yield return new WaitForSeconds(gap);
        }
        _breathHitCo = null;
    }

    /// <summary>吐息带单跳判定：玩家碰撞体 AABB 与「嘴前矩形带」是否相交，是就结算一跳。</summary>
    private bool TryBreathBeamTick(float dmg, float mouthHgt, int tickIndex)
    {
        if (dmg <= 0.01f) return false;
        GameObject hero = GameObject.FindGameObjectWithTag("Player");
        if (hero == null) return false;
        PlayerStatusSim ps = hero.GetComponent<PlayerStatusSim>();
        if (ps == null || ps.IsDead) return false;
        Collider2D col = hero.GetComponent<Collider2D>();
        if (col == null) return false;

        Bounds b = col.bounds;
        Vector3 p = transform.position;
        float near = p.x + _dir * 0.35f;                               // 不烧自己脚下
        float far = p.x + _dir * Mathf.Max(0.6f, breathHitLength);
        float xmin = Mathf.Min(near, far), xmax = Mathf.Max(near, far);
        float yc = p.y + mouthHgt;
        float hh = Mathf.Max(0.1f, breathHitHalfHeight);
        if (b.max.x < xmin || b.min.x > xmax) return false;
        if (b.max.y < yc - hh || b.min.y > yc + hh) return false;

        DamageInfo info = DamageInfo.Basic(dmg, _dir, 1.1f, 0.18f, 0.02f);
        info.source = gameObject;
        // 后续跳过「同一招受击无敌」（0.55s）但不刷新硬直/无敌：读起来是被火柱持续烧，
        // 不是每 0.1s 被打一次硬直锁死
        info.chainHit = tickIndex > 0;
        DamageResult r = ps.TakeDamage(info);
        if (r == DamageResult.Dodged) CombatFeedback.Dodge(b.center);

        if (logBrain)
            Debug.Log("[吐息带] " + name + " 第" + (tickIndex + 1) + "跳 伤害=" + dmg.ToString("0.0") + " 结果=" + r, this);
        return r == DamageResult.Applied || r == DamageResult.Killed;
    }

    /// <summary>
    /// 吐息期间的火星：在火柱中段随机点冒小火花，向前飞散。
    ///
    /// 单纯一条序列帧火柱是"匀速滚动的一张图"——玩家看得出它是贴图。
    /// 叠加**不规则**火星之后才有"火一直在往外喷"的体积感：
    /// 位置随机、大小随机、播放速率随机，每一次都不同，眼睛就读不出周期。
    /// 位置每次按嘴部重算，角色被击退也照样从嘴边冒出（不钉死在出生点）。
    /// </summary>
    private System.Collections.IEnumerator BreathSparks(float mouthFwd, float mouthHgt, float duration)
    {
        float t = 0f;
        float end = Mathf.Max(0.25f, duration * 0.8f);
        while (t < end)
        {
            if (_dead) yield break;

            Vector2 mouth = (Vector2)transform.position + new Vector2(_dir * mouthFwd, mouthHgt);
            float fwd = UnityEngine.Random.Range(0.35f, 1.55f);
            Vector3 p = new Vector3(mouth.x + _dir * fwd, mouth.y + UnityEngine.Random.Range(-0.16f, 0.16f), 0f);
            VfxLibrary.Spawn(VfxLibrary.HitSpark, p, UnityEngine.Random.Range(0.20f, 0.32f), 51, _dir,
                             false, null, UnityEngine.Random.Range(0.9f, 1.4f), 0.22f, 1f, 0);

            float wait = UnityEngine.Random.Range(0.12f, 0.22f);
            t += wait;
            yield return new WaitForSeconds(wait);
        }
    }

    // ============================================================
    // 死亡：没有 Death clip 的角色也要停够时间再淡出
    // ============================================================
    protected override void HandleDeath()
    {
        ClearChargeFx();
        base.HandleDeath();
        if (_health == null) return;
        float hold = HasDeath && _actor != null ? _actor.DurationOf("Death") + 0.35f : noDeathHold;
        // 基类的 HandleDeath 就在 EnemyHealth.OnDeath 事件里跑，此时设置仍然有效
        _health.SetDeathHold(Mathf.Max(0.6f, hold));
    }

    /// <summary>给编辑器 / 诊断用：当前招式表摘要</summary>
    public string DescribeAttacks()
    {
        if (attacks == null || attacks.Length == 0) return "(空)";
        System.Text.StringBuilder sb = new System.Text.StringBuilder();
        for (int i = 0; i < attacks.Length; i++)
        {
            AttackSpec s = attacks[i];
            if (s == null) continue;
            sb.Append(s.name).Append("[dmg ").Append(s.damage.ToString("0"))
              .Append(" reach ").Append(s.Reach.ToString("0.00"))
              .Append(" hit@").Append(s.HitTime.ToString("0.00")).Append("s] ");
        }
        return sb.ToString();
    }

    // ============================================================
    // 调试视图：把判定盒画出来（drawGizmos 开关沿用基类）
    // ============================================================
    protected override void OnDrawGizmosSelected()
    {
        base.OnDrawGizmosSelected();
        if (attacks == null || attacks.Length == 0) return;
        Gizmos.color = new Color(1f, 0.35f, 0.2f, 0.35f);
        for (int i = 0; i < attacks.Length; i++)
        {
            AttackSpec s = attacks[i];
            if (s == null) continue;
            Vector3 c = transform.position + new Vector3(0f, s.hitOffsetY, 0f);
            Gizmos.DrawWireCube(c + new Vector3(s.hitOffsetX, 0f, 0f),
                                new Vector3(s.hitWidth, s.hitHeight, 0.1f));
            Gizmos.DrawWireCube(c + new Vector3(-s.hitOffsetX, 0f, 0f),
                                new Vector3(s.hitWidth, s.hitHeight, 0.1f));
        }
    }
}
