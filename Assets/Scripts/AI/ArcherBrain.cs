using UnityEngine;

/// <summary>
/// 哥布林弓手（远程敌人）战斗大脑。
///
/// 和近战怪的本质区别：**它的核心不是"打中"，而是"保持能打中又打不到它的距离"**。
/// 所以 Decide 不照搬 GoblinBrain 那套「推进 → 贴身」的评分，而是三档站位：
///
///   距离 &lt; keepMin（被贴身）  → 后撤拉距（优先级最高，压过射箭）
///   keepMin ~ keepMax（射程内） → 站桩射箭
///   距离 &gt; keepMax（太远）    → 往前走
///
/// 箭不在动画里：角色做「空弦拉放」（素材里弦上必须是空的），箭由
/// `EnemyArrow.Spawn` 在**命中时刻**（= 前摇结束）生成，走独立实体飞行。
/// 这条约定是硬性的 —— 2026-10-22 实测：即使参考图干净 + prompt 写死禁令，
/// 模型仍会在帧里画箭，接进游戏就是「双箭穿帮」。
///
/// 与其它怪共享的部分全部继承：受击硬直 / 霸体 / 韧性破防 / 读招闪避 /
/// 群体呼救 / 悬崖保护 / 卡肉。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(ArcherNPC))]
public class ArcherBrain : EnemyAgentBase
{
    [Header("站位（远程的核心）")]
    [Tooltip("近于此距离就后撤拉距")]
    public float keepMin = 4.2f;
    [Tooltip("远于此距离就往前走")]
    public float keepMax = 8.0f;
    [Tooltip("后撤时的速度倍率")]
    [Range(0.3f, 1.5f)] public float retreatSpeedScale = 1.0f;

    [Header("箭")]
    [Tooltip("箭的飞行速度（世界单位/秒）")]
    public float arrowSpeed = 15f;
    [Tooltip("箭从身前多远处生成（避免在身体里就撞到玩家）")]
    public float arrowForward = 0.62f;
    [Tooltip("生成高度（相对角色原点）")]
    public float arrowHeight = 0.28f;
    [Tooltip("箭命中玩家的卡肉时长（秒）")]
    public float arrowHitstop = 0.09f;

    private ArcherNPC _npc;
    private LayerMask _groundMask;

    protected override int ActionIdle { get { return (int)ArcherNPC.ActionId.Idle; } }
    protected override int ActionWalk { get { return (int)ArcherNPC.ActionId.Walk; } }
    // 追击 / 撤退走 Run（同帧不同节奏，2026-12-08 加）
    protected override int ActionRun { get { return (int)ArcherNPC.ActionId.Run; } }
    protected override int ActionHurt { get { return (int)ArcherNPC.ActionId.Hurt; } }
    protected override int ActionDeath { get { return (int)ArcherNPC.ActionId.Death; } }

    protected override void Awake()
    {
        _npc = GetComponent<ArcherNPC>();
        // 弓手是脆皮远程：胆小、有耐心、反应中等 → 直接用「施法者」人格
        // （aggression 0.35 / caution 0.75 / patience 0.8 / preferredGap 6.5）
        if (personality.label == "通用") personality = EnemyPersonality.Caster();
        base.Awake();
        _groundMask = LayerMask.GetMask("Ground");
        if (_groundMask.value == 0) _groundMask = 1;
    }

    /// <summary>星辉锚点：弓身（身前那侧，略高于中线）</summary>
    protected override Vector2 DefaultTelegraphAnchor
    {
        get { return new Vector2(0.93f, 0.55f); }
    }

    /// <summary>星辉尺寸：弓身细，光稍小一点就够</summary>
    protected override Vector2 DefaultTelegraphScale
    {
        get { return new Vector2(1.55f, 2.05f); }
    }

    protected override void EnsureDefaultAttacks()
    {
        if (attacks != null && attacks.Length > 0) return;
        attacks = MakeDefaultAttacks();
    }

    public static AttackSpec[] MakeDefaultAttacks()
    {
        return new AttackSpec[]
        {
            new AttackSpec
            {
                name = "射箭", actionId = (int)ArcherNPC.ActionId.Attack,
                // 前摇 0.8s：精灵表松弦帧正好在 0.80s（19 帧 @15fps，动作全集中在 12-18 帧），
                // 所以这个值既把读招窗口拉长了，又和画面松弦对齐 —— 不用改动画倍速。
                minRange = 2.6f, maxRange = 8.5f,
                // 首帧定格 0.20s：拉弓蓄势（素材前 12 帧本来就几乎不动，补一拍更明显）
                windupHold = 0.20f,
                windup = 0.8f, active = 0.1f, recover = 0.45f,
                cooldown = 2.4f, damage = 10f, poiseDamage = 6f,
                knockback = 2.6f, hitstop = 0.09f,
                ranged = true,                 // 不做判定盒，命中时刻 spawn 箭
                needsToken = false,            // 远程不抢近战令牌，否则近战怪会被弓手冻住
                weight = 1.0f,
            },
        };
    }

    protected override void ApplyPoseRaw(int actionId, int dir)
    {
        if (_npc == null) _npc = GetComponent<ArcherNPC>();
        if (_npc == null) return;
        _npc.SetDir(dir);
        _npc.SetAction((ArcherNPC.ActionId)actionId);
    }

    protected override string ActionNameGuess(int actionId)
    {
        switch ((ArcherNPC.ActionId)actionId)
        {
            case ArcherNPC.ActionId.Attack: return "Attack";
            case ArcherNPC.ActionId.Walk: return "Walk";
            case ArcherNPC.ActionId.Run: return "Run";
            case ArcherNPC.ActionId.Hurt: return "Hurt";
            case ArcherNPC.ActionId.Death: return "Death";
            default: return "Idle";
        }
    }

    // ==================== 核心：远程决策 ====================
    protected override EnemyIntent Decide()
    {
        EnemySense s = _sense;
        float hp01 = _health != null ? _health.Hp01 : 1f;
        float dist = Mathf.Abs(s.Dx);

        var list = BattleWisdom.NewList();

        // ① 读招后退：看到玩家起手就先躲，弓手被近身基本就是死
        bool dodgeReady = _dodgeCdLeft <= 0f && _reactionLock <= 0f;
        float dodge = _wisdom.ScoreDodge(s, hp01, dodgeReady);
        if (dodge > 0f)
            list.Add(EnemyIntent.Of(EnemyIntentKind.Dodge, dodge + 0.25f, "看到玩家起手，后跳"));

        // ② 射箭
        // 令牌那一路固定传 true：远程不需要贴身名额，否则两只近战在场时弓手永远出不了手。
        // 密集度靠招式自己的 cooldown(2.4s) 控制。
        for (int i = 0; i < attacks.Length; i++)
        {
            AttackSpec spec = attacks[i];
            if (spec == null) continue;
            float score = _wisdom.ScoreAttack(spec, s, CooldownLeft(i), true, hp01, _damageMul);
            if (score > 0f)
            {
                EnemyIntent it = EnemyIntent.Of(EnemyIntentKind.Attack, score, spec.name);
                it.attackIndex = i;
                list.Add(it);
            }
        }

        // ③ 三档站位
        int towardPlayer = s.Dx >= 0f ? 1 : -1;
        if (dist < keepMin)
        {
            // 被贴身：后撤优先级要压过射箭（115 vs 射箭 ~0.9）
            int away = -towardPlayer;
            // 背后是墙/悬崖时别硬退，改成原地射（否则会贴着墙一直"撤退"卡住）
            if (_motor != null && _motor.BlockedOrCliff(away))
            {
                list.Add(EnemyIntent.Of(EnemyIntentKind.Hold, 0.5f, "退无可退，原地对射"));
            }
            else
            {
                EnemyIntent it = EnemyIntent.Of(EnemyIntentKind.Retreat, 1.15f, "被贴身 → 后撤拉距");
                it.moveDir = away;
                it.speedScale = retreatSpeedScale;
                list.Add(it);
            }
        }
        else if (dist > keepMax)
        {
            EnemyIntent it = EnemyIntent.Of(EnemyIntentKind.Approach, 0.95f, "太远 → 进入射程");
            it.moveDir = towardPlayer;
            it.speedScale = 0.9f;
            list.Add(it);
        }
        else
        {
            // 射程内且冷却没好：微调站位（保持能射又不太近）
            EnemyIntent it = EnemyIntent.Of(EnemyIntentKind.Hold, 0.35f, "射程内等冷却");
            if (dist < keepMin + 1.0f) it.moveDir = -towardPlayer;
            it.speedScale = 0.6f;
            list.Add(it);
        }

        EnemyIntent best = _wisdom.PickBest(list, EnemyIntent.Of(EnemyIntentKind.Hold, 0f, "观望"));
        if (logBrain)
            Debug.Log("[弓手] " + best + " d=" + dist.ToString("0.00") + " hp=" + hp01.ToString("0.00"), this);
        return best;
    }

    // ==================== 命中：发箭而不是判定盒 ====================
    protected override void OnAttackHit(AttackSpec spec)
    {
        if (spec == null || !spec.ranged)
        {
            base.OnAttackHit(spec);
            return;
        }

        // 箭从身前一点生成，避免"在身体里就与玩家重叠"导致瞬间命中
        Vector2 from = (Vector2)transform.position + new Vector2(_dir * arrowForward, arrowHeight);
        float dmg = spec.damage * _damageMul;
        // 传 owner：完美弹反把箭打回来路时，能知道原本是谁射的（日志 / 后续仇恨用）
        EnemyArrow.Spawn(from, _dir, dmg, arrowSpeed, arrowHitstop, _groundMask, gameObject);

        if (logBrain)
            Debug.Log("[弓手] 射箭 dx=" + _sense.Dx.ToString("0.00") + " 伤害=" + dmg.ToString("0.0"), this);
    }
}
