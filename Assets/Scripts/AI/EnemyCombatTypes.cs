using System;
using UnityEngine;

// ============================================================
// 敌人 AI 的基础数据类型（意图 / 人格 / 招式规格 / 群体接口）
//
// 设计原则：
//   1. 决策与执行分离 —— 大脑只产出「意图」，基类负责把意图变成速度与动画；
//   2. 招式是数据 —— 加新招式只加一条 AttackSpec，不写新的 if 分支；
//   3. 人格是权重 —— 同一套评分器，不同权重就得到不同的怪（莽夫 / 老练 / 胆怯 / 群狼）。
// ============================================================

/// <summary>敌人意图类型。基类只认这几种，新怪只在这上面加"选哪个"的判断。</summary>
public enum EnemyIntentKind
{
    Idle,       // 原地待机
    Walk,       // 巡逻
    Approach,   // 直线推进到理想间距
    Flank,      // 迂回到侧翼（避开正面叠人）
    Hold,       // 保持当前距离，等冷却 / 等同伴让位
    Attack,     // 出招（attackIndex 指定招式）
    Dodge,      // 闪避（后撤步 / 侧闪，带无敌帧）
    Buff,       // 自我强化（魔法型 / 狂暴）
    Retreat,    // 脱离接触（重置距离）
    Guard,      // 摆架势格挡（武士防反：举刀等玩家出招，挡住就顺势反击）
}

/// <summary>一次决策的结果。带 reason 是为了在 Console 里能看懂"它为什么这么干"。</summary>
public struct EnemyIntent
{
    public EnemyIntentKind kind;
    public int moveDir;        // -1 / 0 / 1
    public float speedScale;   // 速度倍率（0.65 = 半速迂回）
    public int attackIndex;    // 招式下标（kind=Attack 时有效）
    public float score;        // 评分（调试 / 比较用）
    public string reason;

    public static EnemyIntent Of(EnemyIntentKind kind, float score, string reason)
    {
        EnemyIntent i = new EnemyIntent();
        i.kind = kind;
        i.moveDir = 0;
        i.speedScale = 1f;
        i.attackIndex = -1;
        i.score = score;
        i.reason = reason;
        return i;
    }

    public EnemyIntent WithMove(int dir, float scale)
    {
        moveDir = dir;
        speedScale = scale;
        return this;
    }

    public override string ToString()
    {
        return string.Format("{0}({1:0.00}) {2} dir={3} spd={4:0.00} atk={5}",
            kind, score, reason, moveDir, speedScale, attackIndex);
    }
}

/// <summary>
/// 人格权重：同一套打分器，改这几个数就能得到完全不同的战斗风格。
/// 数值都是 0~1，含义是"这一项在该怪心里的分量"。
/// </summary>
[Serializable]
public class EnemyPersonality
{
    [Tooltip("风格标签，只用于调试输出")]
    public string label = "通用";

    [Tooltip("压迫意愿：越高越爱主动贴身进攻")]
    [Range(0f, 1f)] public float aggression = 0.6f;

    [Tooltip("耐心：越高越愿意在攻击距离外等破绽，而不是硬冲")]
    [Range(0f, 1f)] public float patience = 0.5f;

    [Tooltip("谨慎：越怕受伤，越会在玩家起手时闪避 / 拉开")]
    [Range(0f, 1f)] public float caution = 0.4f;

    [Tooltip("协同：越高越会让位给同伴、越倾向包夹侧翼")]
    [Range(0f, 1f)] public float teamwork = 0.55f;

    [Tooltip("机动：越高越爱迂回走位（而不是直线贴脸）")]
    [Range(0f, 1f)] public float mobility = 0.5f;

    [Tooltip("看到玩家起手时尝试闪避的概率（还要过冷却）")]
    [Range(0f, 1f)] public float dodgeChance = 0.35f;

    [Tooltip("反应延迟（秒）：感知到威胁到做出判断之间的迟钝，越大越像杂兵")]
    public float reactionTime = 0.22f;

    [Tooltip("理想贴身距离：推进到这个距离就停下等机会")]
    public float preferredGap = 1.7f;

    /// <summary>预设：莽夫（兽人 / 掠夺者）</summary>
    public static EnemyPersonality Brute()
    {
        EnemyPersonality p = new EnemyPersonality();
        p.label = "莽夫";
        p.aggression = 0.85f; p.patience = 0.25f; p.caution = 0.22f;
        p.teamwork = 0.4f;    p.mobility = 0.3f;  p.dodgeChance = 0.18f;
        p.reactionTime = 0.22f; p.preferredGap = 2.0f;
        return p;
    }

    /// <summary>预设：老练精英（会等破绽、会闪、会侧翼）</summary>
    public static EnemyPersonality Veteran()
    {
        EnemyPersonality p = new EnemyPersonality();
        p.label = "老练";
        p.aggression = 0.62f; p.patience = 0.62f; p.caution = 0.55f;
        p.teamwork = 0.7f;    p.mobility = 0.6f;  p.dodgeChance = 0.4f;
        p.reactionTime = 0.12f;
        // 2.1 会停在"自己横扫够不到"的地方干等（横扫真实够到 ≈1.5m + 玩家半宽 ≈1.8m），
        // 表现就是"站桩不打人"。取 1.9 正好落在横扫的有效距离内。
        p.preferredGap = 1.9f;
        return p;
    }

    /// <summary>预设：群狼（群体包夹、胆怯、呼救）</summary>
    public static EnemyPersonality Pack()
    {
        EnemyPersonality p = new EnemyPersonality();
        p.label = "群狼";
        p.aggression = 0.55f; p.patience = 0.45f; p.caution = 0.58f;
        p.teamwork = 0.92f;   p.mobility = 0.8f;  p.dodgeChance = 0.45f;
        p.reactionTime = 0.14f; p.preferredGap = 1.5f;
        return p;
    }

    /// <summary>预设：法师（远程 buff 型，站得远、放完就跑）</summary>
    public static EnemyPersonality Caster()
    {
        EnemyPersonality p = new EnemyPersonality();
        p.label = "施法者";
        p.aggression = 0.35f; p.patience = 0.8f;  p.caution = 0.75f;
        p.teamwork = 0.65f;   p.mobility = 0.55f; p.dodgeChance = 0.5f;
        p.reactionTime = 0.2f; p.preferredGap = 6.5f;
        return p;
    }
}

/// <summary>
/// 一条招式规格。所有时间单位都是秒，速度是世界单位/秒。
/// 基类用 windup 决定"第几秒结算命中"，用 TotalTime 决定"什么时候能收回控制权"。
/// </summary>
[Serializable]
public class AttackSpec
{
    [Tooltip("招式名，调试输出用")]
    public string name = "攻击";

    [Tooltip("播放的动画动作号（各 NPC 的 ActionId 整数）")]
    public int actionId = 2;

    [Header("距离档位（世界单位）")]
    [Tooltip("小于该距离才考虑用这招")]
    public float minRange = 0f;
    [Tooltip("大于该距离不考虑用这招")]
    public float maxRange = 2.2f;

    [Header("时序（秒）")]
    [Tooltip("首帧定格：出招瞬间把动画按在第 0 帧上停这么久，做「僵一下再挥」的蓄势。\n" +
             "这段时间会计入命中时刻（HitTime 自动加），所以不用为了它去改 windup —— " +
             "windup 仍然只表示「动画真正开始动之后到命中」的时长，倍速对齐关系不受影响")]
    public float windupHold = 0f;
    [Tooltip("前摇：动画开始动之后到命中判定")]
    public float windup = 0.5f;
    [Tooltip("判定持续")]
    public float active = 0.15f;
    [Tooltip("后摇")]
    public float recover = 0.5f;
    [Tooltip("命中时刻覆盖值（秒）：0=用 windup。用于把判定对齐到动画的挥砍帧")]
    public float hitTimeOverride = 0f;
    [Tooltip("冷却（秒）")]
    public float cooldown = 2.5f;

    [Header("数值")]
    public float damage = 18f;
    public float poiseDamage = 10f;
    public float knockback = 3f;
    public float launch = 0f;
    [Tooltip("命中玩家时的卡肉时长（秒）。0 = 由 PlayerStatusSim 按伤害分级兜底。\n" +
             "杂兵普攻 0.08~0.10；精英特殊技能（冲撞/跳砸/飞踢）0.15~0.25")]
    public float hitstop = 0f;

    [Header("重击倒地")]
    [Tooltip("命中把主角打倒地（大写镜头 / 躺地 1.8s 无敌）。\n" +
             "**多段招式只在最后一段生效** —— 首段就把人打倒的话，后面几段会被倒地无敌全吃掉。\n" +
             "不勾也会按「实际伤害 ≥ knockdownDamage（默认 14）」自动倒地，见 EnemyAgentBase")]
    public bool knockdown = false;
    [Tooltip("永不倒地：覆盖「伤害够高就自动倒地」的规则。\n" +
             "轻招、连段的中间段、或者你不想让玩家躺下的招都勾它")]
    public bool neverKnockdown = false;

    [Header("多段命中（连抓 / 多段连击）")]
    [Tooltip("这一招一共结算几次命中（含首段）。1 = 单段；3 = 三连抓。\n" +
             "每一段都独立走「判定盒 → 伤害 → 卡肉 → 火花」，所以打中的是同一批人就会得到多次卡肉。")]
    public int hitCount = 1;
    [Tooltip("第 2 段起各次命中的时刻（占 clip 长度的比例 0~1，从早到晚，不含首段）。\n" +
             "例：狼人三连抓实测爪尖峰值帧 f5.5/f7.5/f9.5 of 12 → 首段 contact=0.458，这里填 [0.625, 0.792]。\n" +
             "留空 = 从首段时刻到 0.90 均分。")]
    public float[] extraHitAt = new float[0];

    [Header("远程（弓手）")]
    [Tooltip("远程招式：不做判定盒命中，改为在命中时刻 spawn 投射物（见 ArcherBrain.OnAttackHit）")]
    public bool ranged = false;

    [Header("判定盒（真实攻击范围 · 世界单位）")]
    [Tooltip("判定盒中心相对身体中心【身前】的偏移。0.8 = 贴身挥砍；1.6 = 长兵器")]
    public float hitOffsetX = 0.8f;
    [Tooltip("判定盒宽（沿朝向）。这个值 + hitOffsetX 决定招式真实的够到距离")]
    public float hitWidth = 1.4f;
    [Tooltip("判定盒高")]
    public float hitHeight = 1.9f;
    [Tooltip("判定盒中心相对脚底的高度")]
    public float hitOffsetY = 0.85f;

    [Header("位移")]
    [Tooltip("前摇结束后水平冲刺速度（0 = 原地不动）")]
    public float lungeSpeed = 0f;
    [Tooltip("gapCloseFrom：大于 0 时，在命中前这一段以 lungeSpeed 冲过去（冲撞类）")]
    public float gapCloseFrom = 0f;
    [Tooltip("冲刺途中每帧判定，撞到就立刻结算并停下（冲撞类必须是 true，否则会冲过头才算命中）")]
    public bool hitDuringLunge = false;
    [Tooltip("冲刺最长时长（秒）：撞不到就收脚进后摇。按 maxRange / lungeSpeed 估，留 20% 余量")]
    public float lungeMaxTime = 0.9f;

    [Header("腾空突进（跳劈类 · 无素材时可执行地加位移）")]
    [Tooltip("跳跃最高点高度。0 = 不腾空")]
    public float leapHeight = 0f;
    [Tooltip("滞空时间（秒）：落地瞬间结算命中")]
    public float leapTime = 0.5f;
    [Tooltip("距离 ≥ 该值才腾空；更近就原地打（0 = 只要 leapHeight>0 就腾空）")]
    public float leapMinRange = 0f;
    [Tooltip("一次腾空最多跨越的水平距离，超过就改用走路接近（防止 7 米外一蹦就贴脸）")]
    public float leapMaxDist = 5.5f;
    [Tooltip("落点相对玩家再往前压多少（正值 = 落在玩家身前一点，打得更稳）")]
    public float leapAhead = 0.6f;

    [Header("规则")]
    [Tooltip("是否需要群体攻击令牌（同屏同时出手的敌人有限）")]
    public bool needsToken = true;
    [Tooltip("蓄力期可被玩家的重击打断（重砸类）")]
    public bool interruptibleByHeavy = false;
    [Tooltip("选择权重：相同条件时越大越优先")]
    public float weight = 1f;

    [Header("连段衔接（武士三段连击用）")]
    [Tooltip("连段续接时的起播帧：跳过 clip 开头「从待机抬刀」的准备帧，直接从蓄势/挥砍开始。\n" +
             "0 = 从头播。武士 LightB = 3、LightC = 2（帧含义见 武士_动作设计.md §十一）。")]
    public int startFrame = 0;
    [Tooltip("连段接续点：本段播到 clip 长度的百分之几就把控制权交给下一段。\n" +
             "0 = 不接续（独立出招必须为 0）。\n" +
             "⚠ 必须大于「接触帧 / 总帧数」，否则会在刀还没落下时就被切掉（LightB 接触帧 9/12 → 至少 0.80）。")]
    [Range(0f, 1f)] public float comboLinkAt = 0f;

    // ---- 只读派生 ----
    /// <summary>招式真实的够到距离（身体中心 → 判定盒最远端）。选择距离不能超过它 + 玩家半宽。</summary>
    public float Reach { get { return Mathf.Max(0f, hitOffsetX) + Mathf.Max(0.1f, hitWidth) * 0.5f; } }

    /// <summary>这一招是不是"靠位移才能打到人"的类型（冲撞 / 跳劈）</summary>
    public bool IsGapCloser { get { return gapCloseFrom > 0f || leapHeight > 0f; } }

    // ---- 运行时只读 ----
    [NonSerialized] public float clipLength;   // 由 Brain 在 Awake 里从 Animator 读出来填入
    /// <summary>
    /// 起播帧折算成的时间（秒）。**只由 Brain 在连段续接 / 格挡反击起播时写入**，
    /// 表示"这次少播了开头这么多秒"，HitTime / TotalTime 会自动扣掉它。
    /// 每次 EnterAttack 都会重设（独立出招写 0），所以不会残留到下一招。
    /// </summary>
    [NonSerialized] public float runtimeSkipTime;

    /// <summary>命中判定时刻（秒）。首帧定格 + 腾空滞空都要算进去 —— 那两段也在耗时间。</summary>
    public float HitTime
    {
        get
        {
            float hold = Mathf.Max(0f, windupHold);
            float air = leapHeight > 0f ? leapTime : 0f;
            float t = hitTimeOverride > 0f ? hold + hitTimeOverride : hold + windup + air;
            // 连段从第 N 帧起播：那 N 帧的时间不用再等
            return Mathf.Max(0.02f, t - Mathf.Max(0f, runtimeSkipTime));
        }
    }

    /// <summary>
    /// 第 i 段（i 从 1 开始 = 首段之后的第 1 个补段）命中的绝对时刻（秒，从出招起算）。
    /// 比例是相对 clip 长度的，跟 fps 无关；首帧定格会把整段动画往后推，所以 hold 要加回来。
    /// </summary>
    public float ExtraHitTime(int i)
    {
        if (extraHitAt == null || i - 1 < 0 || i - 1 >= extraHitAt.Length) return HitTime;
        float hold = Mathf.Max(0f, windupHold);
        float t = hold + Mathf.Clamp01(extraHitAt[i - 1]) * Mathf.Max(0.01f, clipLength);
        return Mathf.Max(HitTime + 0.02f, t - Mathf.Max(0f, runtimeSkipTime));
    }

    /// <summary>整招占用时长：不低于动画长度，避免动画被打断</summary>
    public float TotalTime
    {
        get
        {
            float hold = Mathf.Max(0f, windupHold);
            float t = hold + windup + (leapHeight > 0f ? leapTime : 0f) + active + recover;
            // 定格把整段动画往后推了 hold 秒，所以拿动画长度兜底时也要算上它
            float total = clipLength > 0.01f ? Mathf.Max(t, clipLength + hold) : t;
            return Mathf.Max(0.05f, total - Mathf.Max(0f, runtimeSkipTime));
        }
    }
}
