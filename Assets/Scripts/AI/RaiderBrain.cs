using System.Collections;
using UnityEngine;

/// <summary>
/// 掠夺者（兽人战士 · 精英）战斗大脑。
///
/// 三个招式的距离档位（数值见 Docs/PHASE1_落地对齐.md §4.2）：
///   Attack1 横扫     0 ~ 2.3m    前摇 0.5s  伤害 18  削韧 10  —— 主力近身招
///   Attack2 冲撞     2.0 ~ 6.0m  前摇 0.8s  伤害 16  —— 拉近距离，撞墙自己晕
///   Attack3 蓄力重砸 1.2 ~ 3.4m  前摇 1.0s  伤害 28  削韧 30  —— 霸体，只有玩家重击能打断
///
/// 它不是"看到人就一直砍"，而是：
///   ① 玩家起手 → 有概率侧闪（谨慎 .35，精英会读招，但不会像小怪那样疯狂乱闪）；
///   ② 玩家后摇 / 被击倒 → 直接上最重的一招（处决窗口）；
///   ③ 拿不到群体令牌 → 后撤到 3m 外绕圈，而不是挤在同伴身上；
///   ④ 血量掉到 50% → 一次狂暴（速度 +25% / 伤害 +20%）；
///   ⑤ 冲撞若被墙挡住 → 自己吃 0.6s 硬直（"蛮力不可控"的性格）。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(RaiderNPC))]
public class RaiderBrain : EnemyAgentBase
{
    [Header("狂暴")]
    [Tooltip("血量比例低于该值时狂暴一次")]
    [Range(0f, 1f)] public float rageHpThreshold = 0.5f;
    public float rageSpeedMul = 1.25f;
    public float rageDamageMul = 1.2f;

    [Header("冲撞撞墙")]
    [Tooltip("冲撞结束时若仍被墙挡着，自己进入这段硬直（秒）")]
    public float wallSlamStun = 0.6f;

    private RaiderNPC _npc;
    private bool _raged;
    private bool _wallStunned;

    protected override int ActionIdle { get { return (int)RaiderNPC.ActionId.Idle; } }
    protected override int ActionWalk { get { return (int)RaiderNPC.ActionId.Walk; } }
    // 追击 / 撤退走 Run（同帧不同节奏，2026-12-08 加）
    protected override int ActionRun { get { return (int)RaiderNPC.ActionId.Run; } }
    protected override int ActionHurt { get { return (int)RaiderNPC.ActionId.Hurt; } }
    protected override int ActionDeath { get { return (int)RaiderNPC.ActionId.Death; } }
    protected override int ActionStagger { get { return (int)RaiderNPC.ActionId.Stagger; } }
    protected override int ActionDodge { get { return (int)RaiderNPC.ActionId.Backstep; } }   // 2026-10-25：专用后撤步入筐

    // ============================================================
    protected override void Awake()
    {
        _npc = GetComponent<RaiderNPC>();
        if (personality.label == "通用") personality = EnemyPersonality.Veteran();
        base.Awake();
    }

    /// <summary>星辉锚点：刀尖（刺出帧最右端，略高于中线）</summary>
    protected override Vector2 DefaultTelegraphAnchor
    {
        get { return new Vector2(0.96f, 0.48f); }
    }

    /// <summary>星辉尺寸：大刀刀身很大，光要更大才不被吃掉</summary>
    protected override Vector2 DefaultTelegraphScale
    {
        get { return new Vector2(1.45f, 1.95f); }
    }

    protected override void EnsureDefaultAttacks()
    {
        if (attacks != null && attacks.Length > 0) return;
        attacks = MakeDefaultAttacks();
    }

    /// <summary>
    /// 三招式默认配置（Editor 接入脚本也用它填 prefab）。
    ///
    /// 2026-10-22 重做（用户反馈「原地做攻击动作就能打到玩家」）：
    ///   · 每个招式都填了**真实判定盒**（hitOffsetX / hitWidth / hitHeight），
    ///     不再拿 maxRange 当命中容差 —— 够不着就是够不着；
    ///   · 横扫是短兵器，实际够到约 1.5m（+ 玩家半宽 → 选择距离 2.0）；
    ///   · 冲撞是**位移招**：3m 外才起手，9 u/s 冲过去，**冲刺途中每帧判定**，撞到就停；
    ///   · 蓄力重砸在 2.4m 外会变成**跳砸**（腾空 1.8，落点在玩家身前）—— 这就是"扑到脸上再砸"。
    ///     （2026-10-27：JumpSlam 专用动画已备好接入位，等素材出片后再把跳砸拆成独立招式）
    /// </summary>
    public static AttackSpec[] MakeDefaultAttacks()
    {
        return new AttackSpec[]
        {
            new AttackSpec
            {
                name = "横扫", actionId = (int)RaiderNPC.ActionId.Attack1,
                // 挥击帧在素材第 6 帧（@15fps = 0.40s），windup 0.55 后判定 → 略晚一点，
                // 留给玩家读招；再长就会"刀已经收回去才掉血"，所以到此为止。
                // 首帧定格 0.16s：把刀举起来的那个瞬间按住一拍，读招靠它。
                //
                // 2026-11-28：**这条 clip 是两刀，不是一刀**（用户反馈"两次攻击只有一次受击判定"）。
                // Attack1Right.png 是 5×4=20 格 @15fps = 1.267s，逐格量刀身伸展：
                //   格 7~9 右端 463~466px = 第一刀挥到最前（对应 clip 内 0.50~0.57s，就是现在的 windup 0.55）
                //   格 10~12 又甩回左侧、格 13~14 右端 443~445px = **第二刀**挥到最前（clip 内 0.87~0.93s）
                // 所以首段保持 windup 0.55（第一刀），第二刀用 extraHitAt 0.70 × 1.267 ≈ 0.887s 补一刀。
                // 伤害从 18 拆成 9+9：总伤不变，但两刀各自走「判定 → 卡肉 → 火花」。
                windupHold = 0.16f,
                minRange = 0f, maxRange = 2.0f, windup = 0.55f, active = 0.12f, recover = 0.42f,
                cooldown = 2.6f, damage = 9f, poiseDamage = 6f,
                knockback = 3.0f, hitstop = 0.10f,
                hitOffsetX = 0.85f, hitWidth = 1.35f, hitHeight = 1.9f, hitOffsetY = 0.95f,
                hitCount = 2, extraHitAt = new float[] { 0.70f },
                needsToken = true, weight = 1.0f,
            },
            new AttackSpec
            {
                name = "冲撞", actionId = (int)RaiderNPC.ActionId.Attack2,
                windupHold = 0.12f,
                minRange = 3.0f, maxRange = 8.5f, windup = 0.55f, active = 0.10f, recover = 0.45f,
                // 冲撞是「特殊技能」：前摇后 9u/s 撞过来，命中必须要有一记重的卡肉
                cooldown = 6.0f, damage = 16f, poiseDamage = 12f,
                knockback = 3.6f, hitstop = 0.18f, knockdown = true,
                hitOffsetX = 0.80f, hitWidth = 1.60f, hitHeight = 1.9f, hitOffsetY = 0.90f,
                lungeSpeed = 9.0f, gapCloseFrom = 0.2f, hitDuringLunge = true, lungeMaxTime = 1.1f,
                needsToken = true, weight = 1.15f,
            },
            new AttackSpec
            {
                name = "蓄力重砸", actionId = (int)RaiderNPC.ActionId.Attack3,
                // windup 只是"起跳前的蓄力"，真正的命中还得等 leapTime 落地（HitTime = 1.0 + 0.5 = 1.5s），
                // 已经是最长的一招，不用再拉长。
                // 首帧定格 0.28s：重招，起手多僵一会儿，给玩家足够时间跑开或完美闪避。
                windupHold = 0.28f,
                minRange = 0f, maxRange = 4.6f, windup = 1.0f, active = 0.12f, recover = 0.6f,
                // 跳砸是掠夺者最重的一招（28 伤 / 30 削韧），卡肉吃到上限 1/4 秒
                // ⚠️ 2026-10-27 暂用 Attack3 动画（原地重砸 + 代码 leap 位移）——
                // JumpSlam 专用动画尚未出片（当晚豆包改版+网络劣化，5 次尝试零额度失败），
                // 素材入库后再拆成独立「跳砸」招式（actionId=JumpSlam），改动已备好。
                cooldown = 8f, damage = 28f, poiseDamage = 30f,
                knockback = 4.2f, launch = 3.0f, hitstop = 0.25f, knockdown = true,
                hitOffsetX = 0.95f, hitWidth = 1.80f, hitHeight = 2.2f, hitOffsetY = 0.95f,
                leapHeight = 1.8f, leapMinRange = 2.4f, leapMaxDist = 4.6f, leapAhead = 0.5f,
                needsToken = true, interruptibleByHeavy = true, weight = 1.3f,
            },
        };
    }

    protected override void ApplyPoseRaw(int actionId, int dir)
    {
        if (_npc == null) _npc = GetComponent<RaiderNPC>();
        if (_npc == null) return;
        _npc.SetDir(dir);
        _npc.SetAction((RaiderNPC.ActionId)actionId);
    }

    protected override string ActionNameGuess(int actionId)
    {
        switch ((RaiderNPC.ActionId)actionId)
        {
            case RaiderNPC.ActionId.Attack1: return "Attack1";
            case RaiderNPC.ActionId.Attack2: return "Attack2";
            case RaiderNPC.ActionId.Attack3: return "Attack3";
            case RaiderNPC.ActionId.JumpSlam: return "JumpSlam";
            case RaiderNPC.ActionId.Stagger: return "Stagger";
            case RaiderNPC.ActionId.Hurt: return "Hurt";
            case RaiderNPC.ActionId.Death: return "Death";
            case RaiderNPC.ActionId.Walk: return "Walk";
            case RaiderNPC.ActionId.Run: return "Run";
            case RaiderNPC.ActionId.Backstep: return "Backstep";
            default: return "Idle";
        }
    }

    // ============================================================
    // 决策
    // ============================================================
    protected override EnemyIntent Decide()
    {
        EnemySense s = _sense;
        float hp01 = _health != null ? _health.Hp01 : 1f;
        float dist = Mathf.Abs(s.Dx);
        bool haveToken = EnemyGroup.HasToken(this);
        bool tokenFree = EnemyGroup.TokenAvailable(this);

        // ① 狂暴：一次性，直接中断当前决策
        if (!_raged && hp01 <= rageHpThreshold)
        {
            _raged = true;
            return EnemyIntent.Of(EnemyIntentKind.Buff, 2f, "血量跌破 50% → 狂暴");
        }

        var list = BattleWisdom.NewList();

        // ② 闪避（精英会读招，但不会神反应）
        bool dodgeReady = _dodgeCdLeft <= 0f && _reactionLock <= 0f;
        float dodge = _wisdom.ScoreDodge(s, hp01, dodgeReady);
        if (dodge > 0f)
            list.Add(EnemyIntent.Of(EnemyIntentKind.Dodge, dodge, "玩家" + (s.PlayerStartup ? "起手" : "出招")));

        // ③ 招式：逐个算分
        for (int i = 0; i < attacks.Length; i++)
        {
            AttackSpec spec = attacks[i];
            if (spec == null) continue;
            float score = _wisdom.ScoreAttack(spec, s, CooldownLeft(i), tokenFree, hp01, _damageMul);

            // 精英的"处决嗅觉"：破绽窗口里最重的招优先，哪怕距离勉强
            if (score > 0f && s.Vulnerability >= 0.7f && spec.damage >= 26f) score += 0.35f;

            if (score > 0f)
            {
                EnemyIntent it = EnemyIntent.Of(EnemyIntentKind.Attack, score, spec.name);
                it.attackIndex = i;
                list.Add(it);
            }
        }

        // ④ 位置意图
        float approach = _wisdom.ScoreApproach(s, dist);
        if (approach > 0f)
        {
            int dir = s.Dx >= 0f ? 1 : -1;
            // 贴身太近（有令牌但还在冷却）→ 退半步，别顶着玩家
            if (dist < 1.2f && !tokenFree) dir = -dir;
            EnemyIntent it = EnemyIntent.Of(EnemyIntentKind.Approach, approach, "推进");
            it.moveDir = dir;
            it.speedScale = 1f;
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
                arrived ? "守住侧翼槽位" : "绕到侧翼");
            it.moveDir = arrived ? 0 : dir;
            it.speedScale = 0.8f;
            list.Add(it);
        }

        float hold = _wisdom.ScoreHold(s, hp01);
        list.Add(EnemyIntent.Of(EnemyIntentKind.Hold, hold, "保持距离等冷却"));

        bool pressured = s.PlayerAttacking && s.PlayerFacingMe && dist < 3.5f;
        float retreat = _wisdom.ScoreRetreat(s, hp01, pressured);
        if (retreat > 0f)
        {
            EnemyIntent it = EnemyIntent.Of(EnemyIntentKind.Retreat, retreat, "脱离接触");
            it.speedScale = 0.9f;
            list.Add(it);
        }

        EnemyIntent best = _wisdom.PickBest(list, EnemyIntent.Of(EnemyIntentKind.Hold, 0f, "观望"));
        if (logBrain) Debug.Log("[掠夺者] " + best + "  hp=" + hp01.ToString("0.00") + " dist=" + dist.ToString("0.0"), this);
        return best;
    }

    // ============================================================
    // 撞墙惩罚
    // ============================================================
    protected override void EndAttack()
    {
        AttackSpec finished = _currentAttack;
        bool wasCharge = finished != null && finished.gapCloseFrom > 0f;
        bool blocked = wasCharge && (_motor.ContactBlocked(_dir) || _motor.BlockedOrCliff(_dir));

        base.EndAttack();

        if (blocked && !_wallStunned && wallSlamStun > 0f)
            StartCoroutine(WallSlamRoutine());
    }

    private IEnumerator WallSlamRoutine()
    {
        _wallStunned = true;
        _state = AiState.Stagger;
        _motor.StopX();
        ApplyPose(ActionStagger, _dir);   // 复用破防动作演"撞懵"
        yield return new WaitForSeconds(wallSlamStun);
        _wallStunned = false;
        if (_dead) yield break;
        _state = AiState.Idle;
        _stateTimer = 0.1f;
        ApplyPose(ActionIdle, _dir);
    }

    // ============================================================
    // 覆盖：狂暴走基类的 buff 机制（播一段动作 → 挂速度/伤害乘子）
    // ============================================================
    protected override void Execute(EnemyIntent intent)
    {
        if (intent.kind == EnemyIntentKind.Buff && intent.reason.Contains("狂暴"))
        {
            // 狂暴打到死（不是 12 秒的临时 buff）：精英的"第二阶段"应该持续存在
            EnterBuff(0.9f, rageSpeedMul, rageDamageMul, "狂暴：" + intent.reason, 9999f);
            return;
        }
        base.Execute(intent);
    }
}
