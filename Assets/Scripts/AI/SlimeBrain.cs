using UnityEngine;

/// <summary>
/// 史莱姆（沙漠杂兵）战斗大脑。
///
/// 它的性格不是靠动画，而是靠**移动方式**立住的：
///   · 不会走，只会**一下一下地弹**（水平速度由基类给，垂直靠周期性 LaunchVelocity）
///   · 弹到玩家面前就用整个身体撞（判定盒贴着身体）
///   · 慢、笨、没有闪避 —— 玩家很好躲，但被围住时很难受
///
/// 为什么用弹跳而不是"滑行"：素材只有 6 帧 Idle，没有 Walk。
/// 滑行会显得像一块贴图在地上平移（很假）；弹跳是**物理动作**，
/// 不需要任何新动画帧就能让人相信"这是个活物"。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(SlimeNPC))]
public class SlimeBrain : EnemyAgentBase
{
    [Header("弹跳")]
    [Tooltip("每次弹跳的垂直初速度。过高会像跳蚤，2.5~4 比较像果冻")]
    public float hopForce = 3.2f;
    [Tooltip("两次弹跳之间的间隔（秒）。越小越急")]
    public float hopInterval = 0.85f;
    [Tooltip("弹跳间隔的随机浮动（避免几只史莱姆完全同步，看起来很机械）")]
    public float hopJitter = 0.25f;
    [Tooltip("落地时是否会挤压一下")]
    public bool squashOnLand = true;

    [Header("跳扑攻击")]
    [Tooltip("跳扑 clip 自带完整腾空（extract.py --preserve-airborne 保留了逐格上移）。攻击期间禁止周期性物理弹跳与残留垂直速度，只留受控水平冲刺，否则「画面跳 + 物理跳」叠成双跳")]
    public bool suppressHopInAttack = true;

    private SlimeNPC _npc;
    private Rigidbody2D _rb;
    private float _hopT;
    private bool _wasGrounded = true;
    private float _attackT;          // 本次出招已进行的秒数（用于对齐跳扑冲刺窗口）
    private bool _wasAttacking;

    protected override int ActionIdle { get { return (int)SlimeNPC.ActionId.Idle; } }
    protected override int ActionWalk { get { return (int)SlimeNPC.ActionId.Walk; } }
    // 追击 / 撤退走 Run（复用 Walk 帧、fps 12→20，2026-12-08 加）
    protected override int ActionRun { get { return (int)SlimeNPC.ActionId.Run; } }
    protected override int ActionHurt { get { return (int)SlimeNPC.ActionId.Hurt; } }
    protected override int ActionDeath { get { return (int)SlimeNPC.ActionId.Death; } }

    protected override void Awake()
    {
        _npc = GetComponent<SlimeNPC>();
        _rb = GetComponent<Rigidbody2D>();
        // 史莱姆：笨重、耐心差、不太会躲（dodgeChance 低），靠数量压人
        if (personality.label == "通用") personality = EnemyPersonality.Pack();
        if (personality.label == "群狼")
        {
            // 在「群狼」基础上改：没那么聪明，也没那么会躲
            personality.aggression = 0.7f;
            personality.patience = 0.25f;
            personality.caution = 0.15f;
            personality.dodgeChance = 0.1f;
            personality.reactionTime = 0.35f;
            personality.preferredGap = 1.1f;
        }
        base.Awake();
        _hopT = Random.Range(0f, hopInterval);
    }

    protected override void EnsureDefaultAttacks()
    {
        if (attacks != null && attacks.Length > 0) return;
        attacks = MakeDefaultAttacks();
    }

    /// <summary>
    /// 星辉锚点：史莱姆没武器 → 闪在**身体前缘外侧**的撞击点。
    /// 别放身体中上部：前摇正好是压扁蓄力帧，那里就是它的脸，光会糊住眼睛。
    /// x 给到 1.02（略微超出包围盒）让光压在身体轮廓外沿，浅蓝身体上才分得清。
    /// </summary>
    protected override Vector2 DefaultTelegraphAnchor
    {
        get { return new Vector2(0.96f, 0.45f); }
    }

    /// <summary>星辉尺寸：身体小、没武器，光可以小一点</summary>
    protected override Vector2 DefaultTelegraphScale
    {
        get { return new Vector2(1.75f, 2.30f); }
    }

    /// <summary>
    /// 史莱姆身体本身就是浅蓝白，默认的青蓝星辉叠上去几乎同一个颜色 → 换成饱和蓝，
    /// 加法混合后才看得出"蓝光"，而不是一团白。
    /// </summary>
    protected override Color DefaultTelegraphLightColor
    {
        get { return new Color(0.16f, 0.58f, 1f, 1f); }
    }

    public static AttackSpec[] MakeDefaultAttacks()
    {
        return new AttackSpec[]
        {
            new AttackSpec
            {
                // 2026-11-14：换成「跳起来撞向人」的 12 帧跳扑表（AttackHop）。
                // 旧的 9 帧原地压扁版 + 闪光 = 用户明确否掉的「靠近→闪一下就掉血」。
                name = "跳扑撞击", actionId = (int)SlimeNPC.ActionId.AttackHop,
                // 12 帧 @12fps = 1.0s，逐格实测：f0/f11 同一姿势脚底 326；f3-5 腾空
                // （脚底 244/198/257）、水平中心 221→312；**f6 是撞击压扁**（高 108、脚底回 326、
                // 水平中心 321 最右）；f7-10 回弹晃两下并回到起跳位置。
                // 所以命中必须落在 clip 起播后 6/12=0.50s，而不是「前摇结束就掉血」。
                // hold 0.10 起手定格 → windup 0.25（≈ 蹬地那一刻）→ gapCloseFrom 冲刺 0.25s
                // → t=0.60 结算（= f6 撞击帧）。recover 0.65 让整招 1.15s ≥ clip 1.10s，
                // 否则后摇会砍掉落地回弹帧（SlimeNPC 无 Animator，clipLength 恒为 0）。
                windupHold = 0.10f,
                minRange = 0f, maxRange = 1.4f, windup = 0.25f, active = 0.15f, recover = 0.65f,
                hitTimeOverride = 0.50f,
                cooldown = 1.9f, damage = 8f, poiseDamage = 3f,
                knockback = 2.4f, hitstop = 0.08f,
                hitOffsetX = 0.45f, hitWidth = 1.05f, hitHeight = 1.05f, hitOffsetY = 0.45f,
                // 受控水平冲刺由 SlimeBrain.Update() 按本招时间轴自己驱动（见文件末尾）：
                // 蹬地 0.35s → 撞击 0.60s 这段给 x 速度，画面里的腾空/右扑仍由精灵帧负责。
                // gapCloseFrom 必须留 0：基类那条分支会 StopX/被距离门槛打断，实测拿不到 2.2u/s。
                // 也不用 hitDuringLunge（一进范围就结算，会在起跳瞬间掉血）。
                hitDuringLunge = false, gapCloseFrom = 0f, lungeSpeed = 2.2f,
                leapHeight = 0f,
                needsToken = false, weight = 1f,
            },
        };
    }

    protected override void ApplyPoseRaw(int actionId, int dir)
    {
        if (_npc == null) _npc = GetComponent<SlimeNPC>();
        if (_npc == null) return;
        _npc.SetDir(dir);
        _npc.SetAction((SlimeNPC.ActionId)actionId);
    }

    protected override string ActionNameGuess(int actionId)
    {
        switch ((SlimeNPC.ActionId)actionId)
        {
            case SlimeNPC.ActionId.Walk: return "Walk";
            case SlimeNPC.ActionId.Run: return "Run";
            case SlimeNPC.ActionId.Attack: return "Attack";
            case SlimeNPC.ActionId.AttackHop: return "AttackHop";
            case SlimeNPC.ActionId.Hurt: return "Hurt";
            case SlimeNPC.ActionId.Death: return "Death";
            default: return "Idle";
        }
    }

    protected override void Update()
    {
        base.Update();
        if (_dead) return;
        if (_state == AiState.Dead) return;   // 2026-10-24 拆两行：合写在旧编译器下报 CS0019

        // 2026-11-14 用户拍板「画面内完整腾空扑出」：腾空已经画在精灵帧里，
        // 物理侧再跳一次会变成双跳。攻击期间清掉残留垂直速度、把弹跳计时器往后推，
        // 并按本招时间轴给一段受控水平冲刺。
        if (_state == AiState.Attack)
        {
            if (!_wasAttacking) { _attackT = 0f; _wasAttacking = true; }
            _attackT += Time.deltaTime;

            if (suppressHopInAttack && _rb != null && Mathf.Abs(_rb.velocity.y) > 0.01f)
                _rb.velocity = new Vector2(_rb.velocity.x, 0f);

            // 冲刺窗口 = 「前摇结束（蹬地）」→「命中时刻（f06 撞击）」。
            // 直接读 _currentAttack 的字段，时序只以 AttackSpec 为真源，不另存第二套常量。
            // 只写 x 速度、不碰 y —— 腾空完全由 --preserve-airborne 抽出的逐格上移表现。
            AttackSpec cur = _currentAttack;
            if (cur != null && cur.actionId == (int)SlimeNPC.ActionId.AttackHop && _motor != null)
            {
                float a = Mathf.Max(0f, cur.windupHold) + cur.windup;
                float b = cur.HitTime;
                if (_attackT >= a && _attackT < b)
                    _motor.SetVx(_dir * cur.lungeSpeed);
            }

            _hopT = Mathf.Max(_hopT, 0.12f);   // 攻击结束后别立刻补一跳
            return;
        }
        _wasAttacking = false;
        UpdateHop();
    }

    /// <summary>
    /// 弹跳节奏。
    /// 注意：**水平速度不能在这里写** —— `EnemyMotor.SetVx` 是唯一水平移动入口，
    /// 悬崖保护就在里面。这里只给垂直初速度，水平由基类的追击逻辑照常给。
    /// </summary>
    private void UpdateHop()
    {
        bool grounded = _motor != null && _motor.IsGrounded();

        // 着地瞬间挤压
        if (grounded && !_wasGrounded && squashOnLand && _npc != null)
            _npc.PlaySquash(1f);
        _wasGrounded = grounded;

        _hopT -= Time.deltaTime;
        if (_hopT > 0f) return;

        // 只在"想动"的时候跳：待机/观望时趴着不动，别像抽筋
        bool wantsMove = _state == AiState.Chase || _state == AiState.Walk;
        if (grounded && wantsMove && _rb != null)
        {
            _motor.LaunchVelocity(new Vector2(_rb.velocity.x, hopForce));
            _hopT = hopInterval + Random.Range(-hopJitter, hopJitter);
        }
        else if (!wantsMove)
        {
            _hopT = 0.25f;
        }
    }

    protected override EnemyIntent Decide()
    {
        EnemySense s = _sense;
        float hp01 = _health != null ? _health.Hp01 : 1f;
        float dist = Mathf.Abs(s.Dx);

        var list = BattleWisdom.NewList();

        // 撞（不需要令牌：史莱姆是数量型，靠围上来消耗玩家）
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

        // 一直往前压（史莱姆不会迂回、不会等）
        // ⚠️ 分数必须**低于**撞的基线（≈0.85），否则会永远"再靠近一点"：
        // 原来 Approach=1.05 / Hold=0.8，实测 dist=1.17 且在 1.4 射程内时，
        // 它仍然选 Approach 一路顶到玩家身上，然后就 Hold 不动 —— 一次都不出招
        // （2026-11-06 实测：站在旁边 2 秒，_cd=0、InRange=true、状态 Chase，就是不打）。
        if (dist > 0.9f)
        {
            EnemyIntent it = EnemyIntent.Of(EnemyIntentKind.Approach, 0.80f, "压过来");
            it.moveDir = s.Dx >= 0f ? 1 : -1;
            it.speedScale = 1f;
            list.Add(it);
        }
        else
        {
            list.Add(EnemyIntent.Of(EnemyIntentKind.Hold, 0.55f, "贴住了"));
        }

        EnemyIntent best = _wisdom.PickBest(list, EnemyIntent.Of(EnemyIntentKind.Hold, 0f, "蠕动"));
        if (logBrain) Debug.Log("[史莱姆] " + best + " d=" + dist.ToString("0.00"), this);
        return best;
    }
}
