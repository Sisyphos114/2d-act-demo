using System.Collections;
using UnityEngine;

/// <summary>
/// 哥布林（普通敌人 · 群狼）战斗大脑。
///
/// 与掠夺者的区别不是"数值低"，而是**性格不同**：
///   · 只有一个突刺（0 ~ 1.9m，前摇 0.5s，伤害 12）—— 不会处决，只能骚扰；
///   · 群体令牌意识最强：拿不到令牌就绕到侧翼，绝不跟同伴挤一个点（teamwork .92）；
///   · 胆怯：短时间内连挨三下 → 掉头就跑 1.2s，一边跑一边呼救（把远处的同伴叫醒）；
///   · 同伴死得多 → 变得更急（aggression 临时上调），符合"群狼失去掩护后疯狂反扑"。
///
/// 素材只有 5 个动作 + Run（2026-12-08 用 Walk 帧压节奏生成），
/// "跑"走 Run、"胆怯撤退"也走 Run —— 不新增美术。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(GoblinNPC))]
public class GoblinBrain : EnemyAgentBase
{
    [Header("胆怯")]
    [Tooltip("统计窗口内挨几下就怯战")]
    public int cowardlyHits = 3;
    public float cowardlyWindow = 5f;
    [Tooltip("怯战后逃跑时长（秒）")]
    public float cowardlyRetreat = 1.2f;
    [Tooltip("逃跑时呼救半径")]
    public float callHelpRadius = 10f;

    [Header("群体")]
    [Tooltip("同伴阵亡后攻击性上调（一次性）")]
    public float rallyAggressionBonus = 0.25f;

    [Header("动画节奏")]
    [Tooltip("Attack 动画播放倍速。0 = 自动（按刺出帧 0.80s / windup 反推），" +
             "保证画面刺出去的瞬间正好是判定生效的瞬间。手动填正数则强制使用该倍速")]
    public float attackAnimSpeed = 0f;

    private GoblinNPC _npc;
    private float _hitWindowLeft;
    private int _hitsInWindow;
    private float _cowardlyLeft;
    private bool _rallyApplied;
    private int _lastAllyCount = -1;
    private float _baseAggression = -1f;
    private bool _clipLenScaled;

    protected override int ActionIdle { get { return (int)GoblinNPC.ActionId.Idle; } }
    protected override int ActionWalk { get { return (int)GoblinNPC.ActionId.Walk; } }
    // 追击 / 胆怯撤退走 Run（同帧不同节奏，2026-12-08 加）：步频快 66%，不再"跑着像走路"
    protected override int ActionRun { get { return (int)GoblinNPC.ActionId.Run; } }
    protected override int ActionHurt { get { return (int)GoblinNPC.ActionId.Hurt; } }
    protected override int ActionDeath { get { return (int)GoblinNPC.ActionId.Death; } }

    /// <summary>源精灵表里"枪尖伸到最远"的那一帧时刻（20 帧 @15fps 采样 → 第 12 帧 = 0.80s）</summary>
    private const float StrikeFrameTime = 0.80f;

    protected override void Awake()
    {
        _npc = GetComponent<GoblinNPC>();
        if (personality.label == "通用") personality = EnemyPersonality.Pack();
        ResolveAnimSpeed();          // 必须在 base.Awake 之前：那边会读它折算 clipLength
        base.Awake();
        _baseAggression = personality.aggression;
    }

    /// <summary>倍速 = 刺出帧时刻 / 前摇。前摇改长 → 动画自动放慢，判定和画面始终对齐。</summary>
    private void ResolveAnimSpeed()
    {
        if (attackAnimSpeed > 0.01f) return;

        float windup = 0.5f;
        if (attacks != null && attacks.Length > 0 && attacks[0] != null && attacks[0].windup > 0.01f)
        {
            windup = attacks[0].windup;
        }
        else
        {
            AttackSpec[] def = MakeDefaultAttacks();
            if (def.Length > 0 && def[0] != null) windup = def[0].windup;
        }
        attackAnimSpeed = Mathf.Clamp(StrikeFrameTime / Mathf.Max(0.05f, windup), 0.5f, 2.5f);
    }

    /// <summary>星辉锚点：枪尖（刺出帧最右端，y 在身体中线略上）</summary>
    protected override Vector2 DefaultTelegraphAnchor
    {
        get { return new Vector2(0.96f, 0.50f); }
    }

    /// <summary>星辉尺寸：枪 + 长矛：星辉要压过矛头</summary>
    protected override Vector2 DefaultTelegraphScale
    {
        get { return new Vector2(1.50f, 2.00f); }
    }

    protected override void EnsureDefaultAttacks()
    {
        if (attacks != null && attacks.Length > 0) return;
        attacks = MakeDefaultAttacks();
    }

    /// <summary>
    /// 动画被按 attackAnimSpeed 加速了，招式占用时长（TotalTime）必须同步折算，
    /// 否则逻辑会以为动画还有 1.33s，刺完之后站着发呆半秒才收回控制权。
    /// </summary>
    protected override void CacheClipLengths()
    {
        base.CacheClipLengths();
        if (attackAnimSpeed <= 0.01f || _clipLenScaled) return;
        _clipLenScaled = true;
        int attackId = (int)GoblinNPC.ActionId.Attack;
        for (int i = 0; i < attacks.Length; i++)
        {
            AttackSpec spec = attacks[i];
            if (spec != null && spec.actionId == attackId) spec.clipLength /= attackAnimSpeed;
        }
    }

    public static AttackSpec[] MakeDefaultAttacks()
    {
        return new AttackSpec[]
        {
            new AttackSpec
            {
                name = "突刺", actionId = (int)GoblinNPC.ActionId.Attack,
                // 首帧定格 0.18s：素材开头 5 帧本身就是静止的，再按住一拍让"举枪蓄势"读得出来。
                // 定格时间会自动算进 HitTime，所以 windup 不用动，倍速对齐也不受影响。
                windupHold = 0.18f,
                minRange = 0f, maxRange = 1.9f, windup = 0.7f, active = 0.12f, recover = 0.55f,
                cooldown = 2.2f, damage = 12f, poiseDamage = 8f,
                knockback = 3.5f, hitstop = 0.09f,
                hitOffsetX = 0.75f, hitWidth = 1.20f, hitHeight = 1.6f, hitOffsetY = 0.80f,
                lungeSpeed = 0f, needsToken = true, weight = 1f,
            },
        };
    }

    protected override void ApplyPoseRaw(int actionId, int dir)
    {
        if (_npc == null) _npc = GetComponent<GoblinNPC>();
        if (_npc == null) return;
        _npc.SetDir(dir);
        _npc.SetAction((GoblinNPC.ActionId)actionId);
    }

    protected override string ActionNameGuess(int actionId)
    {
        switch ((GoblinNPC.ActionId)actionId)
        {
            case GoblinNPC.ActionId.Attack: return "Attack";
            case GoblinNPC.ActionId.Walk: return "Walk";
            case GoblinNPC.ActionId.Run: return "Run";
            case GoblinNPC.ActionId.Hurt: return "Hurt";
            case GoblinNPC.ActionId.Death: return "Death";
            default: return "Idle";
        }
    }

    // ============================================================
    protected override void HandleDamaged(DamageInfo info, float hp01)
    {
        base.HandleDamaged(info, hp01);
        if (_dead) return;

        // 怯战计数（只统计"真的挨到了"，霸体吃下的也算）
        if (_hitWindowLeft <= 0f) { _hitWindowLeft = cowardlyWindow; _hitsInWindow = 0; }
        _hitsInWindow++;
        if (_hitsInWindow >= cowardlyHits && _cowardlyLeft <= 0f && _state != AiState.Dead)
            _cowardlyLeft = cowardlyRetreat;

        // 同伴减少 → 群体激愤（一次）
        if (!_rallyApplied && _baseAggression >= 0f)
        {
            int alive = EnemyGroup.AliveCount;
            if (_lastAllyCount >= 0 && alive < _lastAllyCount)
            {
                personality.aggression = Mathf.Clamp01(_baseAggression + rallyAggressionBonus);
                _rallyApplied = true;
                LogBrain("同伴阵亡 → 攻击性上调到 " + personality.aggression.ToString("0.00"));
            }
            _lastAllyCount = alive;
        }
    }

    private void UpdateCowardly()
    {
        if (_hitWindowLeft > 0f)
        {
            _hitWindowLeft -= Time.deltaTime;
            if (_hitWindowLeft <= 0f) _hitsInWindow = 0;
        }
        if (_cowardlyLeft > 0f) _cowardlyLeft -= Time.deltaTime;
    }

    protected override void Update()
    {
        UpdateCowardly();          // 计时不受"出招/受击"状态影响，逃跑时长才准
        base.Update();
    }

    protected override EnemyIntent Decide()
    {
        EnemySense s = _sense;
        float hp01 = _health != null ? _health.Hp01 : 1f;
        float dist = Mathf.Abs(s.Dx);
        bool tokenFree = EnemyGroup.TokenAvailable(this);
        bool haveToken = EnemyGroup.HasToken(this);
        int allies = EnemyGroup.AliveCountNear(transform.position, 7f, this);

        // ① 怯战：优先逃跑 + 呼救（最高优先级，压过一切进攻）
        if (_cowardlyLeft > 0f)
        {
            EnemyGroup.AlertAllies(transform.position, callHelpRadius, this);
            EnemyIntent flee = EnemyIntent.Of(EnemyIntentKind.Retreat, 2f, "连挨打 → 怯战呼救");
            flee.speedScale = 1f;
            return flee;
        }

        var list = BattleWisdom.NewList();

        bool dodgeReady = _dodgeCdLeft <= 0f && _reactionLock <= 0f;
        float dodge = _wisdom.ScoreDodge(s, hp01, dodgeReady);
        if (dodge > 0f)
            list.Add(EnemyIntent.Of(EnemyIntentKind.Dodge, dodge, "看到玩家起手"));

        for (int i = 0; i < attacks.Length; i++)
        {
            AttackSpec spec = attacks[i];
            if (spec == null) continue;
            float score = _wisdom.ScoreAttack(spec, s, CooldownLeft(i), tokenFree, hp01, _damageMul);
            if (score > 0f)
            {
                EnemyIntent it = EnemyIntent.Of(EnemyIntentKind.Attack, score, spec.name);
                it.attackIndex = i;
                list.Add(it);
            }
        }

        // ② 拿不到令牌：包夹绕侧（群狼的核心行为）
        float flank = _wisdom.ScoreFlank(s, allies, haveToken, tokenFree);
        if (flank > 0f)
        {
            int side = EnemyGroup.SuggestFlankSide(this, s.PlayerPos.x);
            float slotX = EnemyGroup.FlankPointX(s.PlayerPos.x, side);
            bool arrived = Mathf.Abs(transform.position.x - slotX) < 0.45f;
            EnemyIntent it = EnemyIntent.Of(EnemyIntentKind.Flank, arrived ? flank * 0.25f : flank,
                arrived ? "侧翼待机" : "绕侧面");
            it.moveDir = arrived ? 0 : (transform.position.x < slotX ? 1 : -1);
            it.speedScale = 0.85f;
            list.Add(it);
        }

        float approach = _wisdom.ScoreApproach(s, dist);
        if (approach > 0f)
        {
            EnemyIntent it = EnemyIntent.Of(EnemyIntentKind.Approach, approach, "扑上去");
            it.moveDir = s.Dx >= 0f ? 1 : -1;
            list.Add(it);
        }

        list.Add(EnemyIntent.Of(EnemyIntentKind.Hold, _wisdom.ScoreHold(s, hp01), "等冷却"));

        EnemyIntent best = _wisdom.PickBest(list, EnemyIntent.Of(EnemyIntentKind.Hold, 0f, "观望"));
        if (logBrain) Debug.Log("[哥布林] " + best + " hp=" + hp01.ToString("0.00") + " ally=" + allies, this);
        return best;
    }

    /// <summary>死亡时把同伴叫醒（群体作战的"士气"表现）</summary>
    protected override void HandleDeath()
    {
        EnemyGroup.AlertAllies(transform.position, callHelpRadius, this);
        base.HandleDeath();
    }
}
