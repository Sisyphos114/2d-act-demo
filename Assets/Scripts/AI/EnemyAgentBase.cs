using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 敌人 AI 基类：**决策（意图）与执行（速度 + 动画）分离**。
///
/// 分工：
///   · 子类只实现两件事 —— Decide()（这一帧想干什么）和 ApplyPose()（怎么播动作）；
///   · 基类负责所有"容易写错"的公共部分：血量事件、受击霸体判定、招式时序、
///     群体令牌的占用与归还、闪避无敌帧、死亡让位、巡逻与悬崖保护。
///
/// 状态机（Busy 状态由协程驱动，其余每帧决策）：
///   Idle / Walk ── 无目标时巡逻
///   Chase       ── 有目标时按意图推进 / 迂回 / 保持
///   Attack      ── 前摇 → 命中 → 后摇（可被受击打断，霸体招只被重击打断）
///   Dodge       ── 后撤步 + 无敌帧（素材暂无独立闪避动作，用走步循环演出）
///   Hurt        ── 受击硬直（不写水平速度，让击退惯性生效）
///   Stagger     ── 韧性破防（由 EnemyPoise 触发）
///   Dead        ── 终态
///
/// 为什么不用单个巨大状态机：这批敌人共用 8 成逻辑，只有"招式表"和"什么情况下出哪招"
/// 不同。把差异收敛到 Decide() 之后，加一个新怪 ≈ 写 80 行 + 配一张招式表。
/// </summary>
[RequireComponent(typeof(Rigidbody2D))]
public abstract class EnemyAgentBase : MonoBehaviour
{
    protected enum AiState { Idle, Walk, Chase, Attack, Hurt, Dodge, Stagger, Buff, Guard, Dead }

    [Header("人格（决定战斗风格）")]
    public EnemyPersonality personality = new EnemyPersonality();

    [Header("移动")]
    public float walkSpeed = 1.6f;
    [Tooltip("远距离接近时的小跑倍率。Run 动画步频是 Walk 的 1.6 倍（0.84s vs 1.33s），" +
             "速度不提就会滑步；提太多又会破坏追击平衡，1.5 是折中值")]
    public float runSpeedMul = 1.5f;
    [Tooltip("超过这个距离才小跑；贴到这个距离内改回走，避免顶着玩家冲刺")]
    public float runThreshold = 2.6f;
    [Tooltip("发现玩家的水平距离")]
    public float chaseRadius = 9f;
    [Tooltip("丢失目标的宽容距离")]
    public float loseExtra = 2.5f;
    [Tooltip("无目标时以出生点为中心巡逻的半宽")]
    public float patrolHalfRange = 3f;

    [Header("受击")]
    [Tooltip("受击硬直（秒）")]
    public float hurtStun = 0.4f;
    public float hurtKnockback = 2.5f;
    [Tooltip("硬直期间击退惯性的衰减系数")]
    public float hurtDecel = 8f;
    [Tooltip("受击重播保护（秒）：连段时不重复播第 1 帧")]
    public float hurtReplayGuard = 0.18f;

    [Header("闪避")]
    [Tooltip("闪避位移速度")]
    public float dodgeSpeed = 7f;
    public float dodgeDuration = 0.26f;
    [Tooltip("闪避无敌时长：故意短于位移时长，避免变成全程无敌")]
    public float dodgeInvincible = 0.18f;
    public float dodgeCooldown = 3.5f;

    [Header("破防")]
    [Tooltip("破防倒地硬直（秒）：策划 §4.2 精英 2s")]
    public float staggerDuration = 2f;
    [Tooltip("破防结束后是否回满韧性（由 EnemyPoise 自己处理回复，这里只控制停下多久）")]
    public bool staggerInterruptsAttack = true;

    [Header("死亡")]
    [Tooltip("死亡动作时长，播完才淡出")]
    public float deathHold = 1.85f;
    public float killY = -30f;

    [Header("卡住脱困（无寻路，遇到墙/台阶时靠小跳翻过去）")]
    [Tooltip("推进被挡住多少秒后尝试起跳")]
    public float stuckHopAfter = 0.8f;
    [Tooltip("小跳高度（世界单位）")]
    public float stuckHopHeight = 1.0f;
    [Tooltip("小跳时的水平速度")]
    public float stuckHopSpeed = 2.4f;

    [Header("攻击预警光")]
    [Tooltip("招式伤害 ≥ 该值 → 判为重攻击（红光）；否则轻攻击（蓝光）。与 DamageInfo.heavy 的阈值一致")]
    public float heavyTelegraphDamage = 22f;
    [Tooltip("关闭后这只怪不再显示预警光")]
    public bool telegraphEnabled = true;

    [Header("重击倒地")]
    [Tooltip("招式实际伤害 ≥ 该值 → 自动把主角打倒地（不用逐招勾 knockdown）。\n" +
             "默认 14：武士的 14/15/18、掠夺者的 16/18/28、浣熊拔刀斩 16、石像魔 15 都会倒地，\n" +
             "杂兵 7~12 的普攻以及狼人的单爪 3 不会。招式里的 neverKnockdown 可单独关掉。")]
    public float knockdownDamage = 14f;

    [Header("招式表（数据驱动，加招式不用改代码）")]
    public AttackSpec[] attacks = new AttackSpec[0];

    [Header("调试")]
    public bool logBrain = false;
    [Tooltip("在 Scene 视图画出感知半径 / 招式距离档位")]
    public bool drawGizmos = true;

    // ---------------- 运行时 ----------------
    protected EnemySense _sense;
    protected EnemyMotor _motor;
    protected EnemyHealth _health;
    protected EnemyPoise _poise;
    protected Rigidbody2D _rb;
    protected BattleWisdom _wisdom;

    protected AiState _state = AiState.Idle;
    protected float _stateTimer;
    protected int _dir = 1;

    protected float[] _cd;                 // 每个招式的剩余冷却
    protected AttackSpec _currentAttack;
    protected int _currentAttackIndex = -1;
    protected Coroutine _actCo;
    protected bool _holdingToken;

    protected bool _dead;
    protected bool _deathHandled;

    protected float _patrolOriginX;
    protected int _patrolDir = 1;

    protected float _dodgeCdLeft;
    protected float _reactionLock;         // 反应延迟：威胁出现后要迟钝一下才允许闪避
    private bool _wasPlayerStartup;

    protected float _speedMul = 1f;        // buff
    protected float _damageMul = 1f;
    protected float _buffLeft;
    private Coroutine _buffCo;

    protected float _alertTimer;           // 被同伴呼救后的警戒时长

    private float _stuckTimer;             // 推进被卡住的累计时长
    private float _hopCooldown;            // 小跳冷却，避免贴着高墙一直原地蹦
    private float _chasePrevX;             // 上一帧追击位置（真位移卡住检测）
    private int _chasePrevDir;
    private float _chaseStall;             // 同方向追击却几乎没位移的累计时长
    private bool _chasePrevWrote;          // 上一帧是否真的写进了速度（只有这时才统计位移）

    protected EnemyIntent _lastIntent;
    private int _lastPosedAction = int.MinValue;
    protected AttackTelegraph _telegraph;

    // ---- 运行统计（调试 / 自动化验收用，进 Play 时由编辑器菜单清零）----
    public static int StatAttacks;
    public static int StatDodges;
    public static int StatStaggers;
    public static int StatBuffs;
    /// <summary>命中次数</summary>
    public static int StatHits;
    /// <summary>命中那一刻与玩家的 pivot 间距的最大值（验收口径：不应超过 招式 Reach + 玩家半宽 + 余量）</summary>
    public static float StatMaxHitDist;
    /// <summary>最近若干次出招记录（招式名@出招时距离），验收用</summary>
    public static string StatRecentAttacks = "";

    // ---------------- 对外 ----------------
    public bool IsAlive { get { return !_dead; } }
    public EnemyHealth Health { get { return _health; } }
    public virtual int AgentId { get { return GetInstanceID(); } }
    /// <summary>与目标的水平间距（pivot 到 pivot），调试面板用来核对攻击范围</summary>
    public float LastDx { get { return _sense != null ? Mathf.Abs(_sense.Dx) : 0f; } }

    /// <summary>正在出招 / 受击 / 闪避 / 破防：此时不抢群体令牌，也不接受"再来一次"</summary>
    public bool IsCommitted
    {
        get
        {
            return _state == AiState.Attack || _state == AiState.Hurt
                || _state == AiState.Dodge || _state == AiState.Stagger
                || _state == AiState.Buff || _state == AiState.Guard
                || _state == AiState.Dead;
        }
    }

    public string StateName { get { return _state.ToString(); } }
    public EnemyIntent LastIntent { get { return _lastIntent; } }
    public EnemySense Sense { get { return _sense; } }

    // ---------------- 子类必须实现 ----------------
    protected abstract int ActionIdle { get; }
    protected abstract int ActionWalk { get; }
    protected abstract int ActionHurt { get; }
    protected abstract int ActionDeath { get; }
    /// <summary>
    /// 追击 / 撤退时用的移动动作。默认退回 Walk —— 没做 Run 素材的角色行为完全不变。
    /// 有 Run 的角色（目前只有哥布林）override 成自己的 Run，追击时步频更快。
    /// 注意：这里只换动画，不改移动速度，所以不要指望它带来追击速度变化。
    /// </summary>
    protected virtual int ActionRun { get { return ActionWalk; } }
    /// <summary>破防动作；返回 -1 表示该角色没有破防动作（则原地待机代替）</summary>
    protected virtual int ActionStagger { get { return -1; } }
    /// <summary>闪避专用动作（后撤步）。没做的角色返回 -1，TryDodge 会退回借用 Walk 循环演出。</summary>
    protected virtual int ActionDodge { get { return -1; } }
    /// <summary>buff 动作；-1 表示用待机动作代替</summary>
    protected virtual int ActionBuff { get { return -1; } }

    /// <summary>把动作号 + 朝向写进各自的 Animator（子类实现）</summary>
    protected abstract void ApplyPoseRaw(int actionId, int dir);

    /// <summary>统一的动作切换入口：顺便记住"当前播的是哪一招"，翻朝向时不会误切回待机</summary>
    protected void ApplyPose(int actionId, int dir)
    {
        _lastPosedAction = actionId;
        ApplyPoseRaw(actionId, dir);
    }

    /// <summary>命中结算：默认是近身单体判定，远程怪重写成 spawn 投射物</summary>
    protected virtual void OnAttackHit(AttackSpec spec) { DefaultMeleeHit(spec); }

    /// <summary>
    /// 冲撞（hitDuringLunge）撞到墙的回调 —— 撞墙不是"挥空"，而是这招打在了墙上。
    /// 派生脑据此做「撞墙硬直」（撞懵 → 一段不能攻击的破绽窗口），必须在 EndAttack 之后才起效，
    /// 因为此刻 AttackRoutine 还在跑，状态仍归它管。
    /// at = 墙面接触点（世界坐标），用来放墙体崩尘 / 硬直烟尘。
    /// </summary>
    protected virtual void OnLungeWallHit(Vector2 at) { }

    /// <summary>撞墙点：优先取碰撞盒前缘中点（体型差异大，不能用固定偏移估）</summary>
    protected Vector2 WallContactPoint(int dir)
    {
        Collider2D c = GetComponent<Collider2D>();
        if (c != null)
        {
            Bounds b = c.bounds;
            return new Vector2(b.center.x + Mathf.Sign(dir) * (b.extents.x + 0.10f),
                               b.min.y + b.size.y * 0.50f);
        }
        return new Vector2(transform.position.x + Mathf.Sign(dir) * 0.5f, FeetWorldY() + 0.8f);
    }

    /// <summary>
    /// 本次 OnAttackHit 属于这一招的第几段（0 = 首段，1.. = 连抓的后续爪）。
    /// 只由 AttackRoutine 在调用前后写入/清零；结算侧用它把后续段标成 `DamageInfo.chainHit`，
    /// 这样受击方知道「这是同一招的追打」，可以穿过自己上一爪给的受击无敌、但不刷新硬直。
    /// 做成字段而不是改签名：派生脑（SeedanceBrain / ArcherBrain / SeedanceCombatBrain）
    /// 全部重写过 `OnAttackHit(AttackSpec)`，改签名会同时断掉这三处。
    /// </summary>
    protected int _hitIndex;

    /// <summary>这一帧想干什么（子类核心逻辑）</summary>
    protected abstract EnemyIntent Decide();

    /// <summary>招式表为空时填默认值（子类实现；Editor 接入脚本会直接写进 prefab 序列化数据）</summary>
    protected virtual void EnsureDefaultAttacks() { }

    // ============================================================
    // 生命周期
    // ============================================================
    protected virtual void Awake()
    {
        _rb = GetComponent<Rigidbody2D>();
        _health = GetComponent<EnemyHealth>();

        _sense = GetComponent<EnemySense>();
        if (_sense == null) _sense = gameObject.AddComponent<EnemySense>();

        _motor = GetComponent<EnemyMotor>();
        if (_motor == null) _motor = gameObject.AddComponent<EnemyMotor>();
        // 2026-11-30：原来无条件 Mathf.Max(0.01f, rb.gravityScale)。飞行单位在装配时
        // rb.gravityScale 就是 0，被夹成 0.01 后会有「残余重力」—— 蝙蝠实测 8 秒从
        // y=3.14 一路飘到贴地 y=1.02。真·悬浮单位必须保持 0，贴地怪照旧走 4/原值。
        if (_rb == null) _motor.gravityScale = 4f;
        else if (_rb.gravityScale <= 0.001f) { _motor.gravityScale = 0f; _rb.gravityScale = 0f; }
        else _motor.gravityScale = Mathf.Max(0.01f, _rb.gravityScale);

        _poise = GetComponent<EnemyPoise>();
        _wisdom = new BattleWisdom(personality);

        // 攻击前摇星辉：前摇期间在武器尖端闪一颗十字光（见 AttackTelegraph）
        if (telegraphEnabled)
        {
            _telegraph = GetComponent<AttackTelegraph>();
            if (_telegraph == null) _telegraph = gameObject.AddComponent<AttackTelegraph>();

            // 尺寸单位 = 角色可见身高的倍数（1.0 = 十字臂总长正好一个身高）
            // 默认每次 Awake 都用 Brain 的默认值重刷，避免 prefab 里的旧序列化数据盖掉代码改动；
            // 真要在 Inspector 里手调，勾上 manualTuning 即可。
            if (!_telegraph.manualTuning)
            {
                Vector2 span = DefaultTelegraphScale;
                _telegraph.Configure(DefaultTelegraphAnchor, span.x, span.y, DefaultTelegraphLightColor);
            }
        }

        EnsureDefaultAttacks();      // 子类可在这里给空招式表填默认值（运行时挂载也能用）
        ResetCooldowns();
        _patrolOriginX = transform.position.x;

        // 反应迟钝的门槛：用感知半径覆盖 chaseRadius，避免"看不见却知道"
        _sense.sightRadius = Mathf.Max(_sense.sightRadius, chaseRadius);
    }

    protected virtual void OnEnable()
    {
        if (_health != null)
        {
            _health.OnDamaged += HandleDamaged;
            _health.OnDeath += HandleDeath;
        }
        if (_poise != null) _poise.OnBroken += HandlePoiseBroken;
        EnemyGroup.Register(this);
    }

    protected virtual void OnDisable()
    {
        if (_health != null)
        {
            _health.OnDamaged -= HandleDamaged;
            _health.OnDeath -= HandleDeath;
        }
        if (_poise != null) _poise.OnBroken -= HandlePoiseBroken;
        ReleaseToken();
        EnemyGroup.Unregister(this);
    }

    protected virtual void Start()
    {
        CacheClipLengths();
        ApplyPose(ActionIdle, _dir);
    }

    /// <summary>把动画长度写进招式表：总时长至少等于动画长度，避免动画被逻辑打断</summary>
    protected virtual void CacheClipLengths()
    {
        Animator anim = GetComponent<Animator>();
        if (anim == null || anim.runtimeAnimatorController == null) return;

        for (int i = 0; i < attacks.Length; i++)
        {
            AttackSpec spec = attacks[i];
            if (spec == null) continue;
            // 动作号 → 片段名不可靠（各角色命名不同），用"该动作的首个 clip"近似：
            // 这里只做兜底，真正的长度由子类在 InitAttacks 里显式填更准。
            if (spec.clipLength <= 0.01f)
            {
                string key = "_" + ActionNameGuess(spec.actionId) + "_";
                foreach (var c in anim.runtimeAnimatorController.animationClips)
                {
                    if (c != null && c.name.Contains(key)) { spec.clipLength = c.length; break; }
                }
            }
        }
    }

    /// <summary>子类可覆盖：动作号 → 片段名中的动作段（Raider_Attack1_Right → "Attack1"）</summary>
    protected virtual string ActionNameGuess(int actionId) { return actionId.ToString(); }

    // ============================================================
    // 主循环
    // ============================================================
    protected virtual void Update()
    {
        if (_dead) return;
        // 掉出地图：不再直接销毁 —— 灰盒地形有坑，一掉就"敌人凭空消失"很难查。
        // 改成送回出生点的地面（保留血量），玩家看到的是"它掉下去又爬回来了"，而不是少一个怪。
        if (transform.position.y < killY) { FallOutOfWorld(); return; }

        _sense.Refresh();
        TickTimers();

        switch (_state)
        {
            case AiState.Attack:
            case AiState.Hurt:
            case AiState.Dodge:
            case AiState.Stagger:
            case AiState.Buff:
            case AiState.Guard:
                return;   // 由协程驱动
            case AiState.Dead:
                return;
        }

        if (_sense.PlayerDead)
        {
            if (_state != AiState.Idle) EnterIdle(0.4f);
            else PatrolTick();
            return;
        }

        if (!_sense.HasTarget && _alertTimer <= 0f)
        {
            PatrolTick();
            return;
        }

        _lastIntent = Decide();
        Execute(_lastIntent);
    }

    private void TickTimers()
    {
        float dt = Time.deltaTime;
        if (_cd != null)
            for (int i = 0; i < _cd.Length; i++) if (_cd[i] > 0f) _cd[i] -= dt;

        if (_dodgeCdLeft > 0f) _dodgeCdLeft -= dt;
        if (_reactionLock > 0f) _reactionLock -= dt;
        if (_alertTimer > 0f) _alertTimer -= dt;
        if (_hopCooldown > 0f) _hopCooldown -= dt;
        if (_buffLeft > 0f)
        {
            _buffLeft -= dt;
            if (_buffLeft <= 0f) ClearBuff();
        }

        // 玩家"开始出招"的上升沿 → 进入反应延迟（模拟杂兵迟钝）
        bool startup = _sense.PlayerStartup && _sense.PlayerFacingMe;
        if (startup && !_wasPlayerStartup)
            _reactionLock = Mathf.Max(_reactionLock, personality.reactionTime);
        _wasPlayerStartup = startup;
    }

    // ============================================================
    // 意图执行
    // ============================================================
    protected virtual void Execute(EnemyIntent intent)
    {
        switch (intent.kind)
        {
            case EnemyIntentKind.Attack:
                if (intent.attackIndex >= 0 && intent.attackIndex < attacks.Length)
                    EnterAttack(intent.attackIndex, intent.reason);
                break;

            case EnemyIntentKind.Dodge:
                if (!TryDodge(intent.reason))
                {
                    // 冷却 / 反应延迟导致闪不出去：退化成"拉开距离"，不要站着发呆
                    _motor.StopX();
                    ApplyActionIfChanged(ActionIdle);
                }
                break;

            case EnemyIntentKind.Buff:
                EnterBuff(1.0f, 1.25f, 1.2f, intent.reason);
                break;

            case EnemyIntentKind.Approach:
                FaceTowardsTarget();
                if (intent.moveDir == 0) { _motor.StopX(); ApplyActionIfChanged(ActionIdle); break; }
                ChaseMove(intent.moveDir, BuffedWalkSpeed * intent.speedScale);
                break;

            case EnemyIntentKind.Flank:
                FaceTowardsTarget();
                if (intent.moveDir == 0) { _motor.StopX(); ApplyActionIfChanged(ActionIdle); break; }
                ChaseMove(intent.moveDir, BuffedWalkSpeed * intent.speedScale);
                break;

            case EnemyIntentKind.Retreat:
                SetStateIfNot(AiState.Chase);
                MoveBack(intent.speedScale);
                break;

            case EnemyIntentKind.Hold:
                SetStateIfNot(AiState.Chase);
                FaceTowardsTarget();
                _motor.StopX();
                ApplyActionIfChanged(ActionIdle);
                break;

            case EnemyIntentKind.Walk:
                EnterWalk();
                break;

            default:
                EnterIdle(0.25f);
                break;
        }
    }

    private void SetStateIfNot(AiState s)
    {
        if (_state != s) { _state = s; _stateTimer = 0f; }
    }

    protected void EnterIdle(float duration)
    {
        if (_state != AiState.Idle) ApplyPose(ActionIdle, _dir);
        _state = AiState.Idle;
        _stateTimer = duration;
        _motor.StopX();
    }

    protected void EnterWalk()
    {
        _state = AiState.Walk;
        ApplyPose(ActionWalk, _dir);
        _motor.SetVx(_dir * walkSpeed * 0.65f);
    }

    /// <summary>追击位移：贴到攻击距离就不再往前挤，避免推着玩家走</summary>
    protected virtual void ChaseMove(int dir, float speed)
    {
        _state = AiState.Chase;

        // 距离远时小跑接近：Run 的步频是 Walk 的 1.6 倍，速度不跟上就是「脚在打滑」；
        // 但全程冲刺会让玩家没法躲，所以贴近到 runThreshold 内就退回走。
        // 没有独立 Run 素材的角色（ActionRun 退回 ActionWalk）不提速 —— 否则等于把 Walk 播着却加速，滑步更明显。
        bool hasRunClip = ActionRun != ActionWalk;
        bool running = hasRunClip && _sense.HasTarget && _sense.Dist > runThreshold;
        float spd = running ? speed * runSpeedMul : speed;

        // 别顶着玩家走：朝玩家方向移动且已贴身时停住。
        // （敌人碰撞体是实心的，一直往前走会把玩家铲到地图外 —— 实测会一路推到悬崖）
        if (_sense.HasTarget && _sense.Dist < 0.9f && Mathf.Sign(_sense.Dx) == dir)
        {
            _motor.StopX();
            ApplyActionIfChanged(ActionIdle);
            _chaseStall = 0f;
            _chasePrevWrote = false;
            return;
        }

        // 「播着 Walk 却原地踏步」的真检测：上一帧写了速度，这一帧位置几乎没动。
        // 只靠 BlockedOrCliff 判不出来 —— 灰盒接缝 / 玩家顶着 / 接触分离都可能让速度被吃掉。
        TrackChaseStall(dir);

        // 悬崖 / 墙保护：不做寻路，但绝不能自己走下场。
        // （实测：不加这条，冲撞/追击会把怪一路推出地形边缘，掉到 killY 直接销毁）
        if (_motor.BlockedOrCliff(dir) || _chaseStall > 0.30f)
        {
            // _chaseStall 马上要被清零，先把「本次卡住窗口的真实时长」存下来给脱困计时用
            float stuckWindow = _chaseStall;
            _motor.StopX();
            ApplyActionIfChanged(ActionIdle);
            // ★ 必须清零：进入本分支后不再写速度，位移必然继续为 0。
            //   不清就会永久卡在「判定卡住 → 停下 → 又判定卡住」的死循环里（2026-11-12 实测踩到）。
            _chaseStall = 0f;
            _chasePrevWrote = false;

            // 被挡久了就小跳一下（灰盒里有台阶/矮墙，没有寻路只能这么脱困）。
            // 冷却 2.5s + 只在 grounded 时跳，避免贴着高墙无限原地蹦跶。
            //
            // 2026-11-14 修复「哥布林卡在 Tilemap 接缝上原地踏步」：
            // 本分支每 0.30s 才进入 1~2 帧，原来按 Time.deltaTime 累加，攒到
            // stuckHopAfter(0.8s) 要 200 次分支 ≈ 60 秒，小跳脱困形同虚设 —— 逐帧探针
            // 实测 G02 连续几十秒 vx=1.60 播 Walk 而 x 恒定，接触点里是两个
            // Ground_Desert 水平法线 n=(1,0) 的 tile 接缝（地形剖面本身是平的）。
            // 改为累加「本次卡住窗口的真实时长」；真墙（BlockedOrCliff 直接命中）时
            // _chaseStall 可能很小，给 0.10s 保底。真正在走时下面的正常路径会把
            // _stuckTimer 清零，不会误跳。
            _stuckTimer += Mathf.Max(stuckWindow, 0.10f);
            if (_stuckTimer > stuckHopAfter && _hopCooldown <= 0f && _motor.IsGrounded())
            {
                _stuckTimer = 0f;
                _hopCooldown = 2.5f;
                float g = _motor.Gravity;
                float vy = Mathf.Sqrt(2f * g * Mathf.Max(0.2f, stuckHopHeight));
                _motor.LaunchVelocity(new Vector2(dir * stuckHopSpeed, vy));
            }
            return;
        }

        // 不再在这里无条件清零 _stuckTimer：卡住分支每 0.30s 才进一次，
        // 下一帧走正常路径就会把累计抹掉，脱困小跳永远攒不到 stuckHopAfter。
        // 清零统一交给 TrackChaseStall 在「真的动了」的那一帧做。
        ApplyActionIfChanged(running ? ActionRun : ActionWalk);

        // SetVxChecked：速度被悬崖保护清掉时返回 false。
        // 这时**必须把动画切回 Idle** —— 否则就是玩家看到的「走路动画原地踏步」。
        _chasePrevWrote = _motor.SetVxChecked(dir * spd);
        if (!_chasePrevWrote)
        {
            ApplyActionIfChanged(ActionIdle);
            _stuckTimer += Time.deltaTime;
        }
    }

    /// <summary>
    /// 累计「同方向追击、写了速度但实际位移≈0」的时长；换方向 / 真走了 / 停了就清零。
    /// 只在上一帧真的写过速度时才统计 —— 否则「AI 主动停下」也会被算成卡住。
    /// </summary>
    private void TrackChaseStall(int dir)
    {
        float x = transform.position.x;
        if (_chasePrevWrote && _chasePrevDir == dir)
        {
            // 期望位移按 walkSpeed 的 30% 做门槛：真的在走时远超它，被顶住时接近 0。
            // 不用 100% 是因为物理步长和渲染帧长不同步，会有一两帧位移为 0 的抖动。
            float expect = Mathf.Max(0.005f, Mathf.Abs(walkSpeed) * Time.deltaTime * 0.3f);
            if (Mathf.Abs(x - _chasePrevX) < expect) _chaseStall += Time.deltaTime;
            else { _chaseStall = 0f; _stuckTimer = 0f; }  // 真的动了 → 脱困计时归零
        }
        else
        {
            // 这一帧可能只是 stall 分支刚把 _chasePrevWrote 置 false，不代表脱困成功，
            // 所以 _stuckTimer 不动（否则累计会被抹掉，小跳永远触发不了）。
            _chaseStall = 0f;
        }
        _chasePrevX = x;
        _chasePrevDir = dir;
    }

    protected virtual void MoveBack(float speedScale)
    {
        _state = AiState.Chase;
        FaceTowardsTarget();
        int away = Mathf.Abs(_sense.Dx) > 0.01f ? (_sense.Dx > 0f ? -1 : 1) : -_dir;
        // 撤退播的是 Run，速度同样要跟上步频，否则也是滑步；没 Run 素材的角色不提速
        bool hasRun = ActionRun != ActionWalk;
        _motor.SetVx(away * BuffedWalkSpeed * (hasRun ? runSpeedMul : 1f) * speedScale);
        ApplyActionIfChanged(ActionRun);
    }

    protected void ApplyActionIfChanged(int actionId)
    {
        if (_lastPosedAction == actionId) return;
        ApplyPose(actionId, _dir);
    }

    protected void FaceTowardsTarget()
    {
        if (!_sense.HasTarget) return;
        if (Mathf.Abs(_sense.Dx) < 0.05f) return;
        int want = _sense.Dx > 0f ? 1 : -1;
        if (_dir != want)
        {
            _dir = want;
            // 只翻朝向，不换动作：换动作会打断当前招式的表现
            ApplyPose(_lastPosedAction == int.MinValue ? ActionIdle : _lastPosedAction, _dir);
        }
    }

    // ============================================================
    // 巡逻
    // ============================================================
    protected virtual void PatrolTick()
    {
        if (_state == AiState.Walk)
        {
            float dx = transform.position.x - _patrolOriginX;
            if (Mathf.Abs(dx) > patrolHalfRange) _patrolDir = dx > 0f ? -1 : 1;
            if (_motor.BlockedOrCliff(_patrolDir)) _patrolDir = -_patrolDir;

            _dir = _patrolDir;
            ApplyPose(ActionWalk, _dir);
            _motor.SetVx(_dir * walkSpeed * 0.65f);

            _stateTimer -= Time.deltaTime;
            if (_stateTimer <= 0f) EnterIdle(Random.Range(1.2f, 2.6f));
            return;
        }

        _motor.StopX();
        ApplyActionIfChanged(ActionIdle);

        _stateTimer -= Time.deltaTime;
        if (_stateTimer > 0f) return;

        // 被呼救：朝目标方向警戒
        if (_alertTimer > 0f && _sense.Player != null) { _alertTimer = 0f; return; }

        float dxToOrigin = transform.position.x - _patrolOriginX;
        if (Mathf.Abs(dxToOrigin) > patrolHalfRange) _patrolDir = dxToOrigin > 0f ? -1 : 1;
        _state = AiState.Walk;
        _stateTimer = Random.Range(1.2f, 2.4f);
    }

    // ============================================================
    // 攻击
    // ============================================================
    protected virtual void EnterAttack(int index, string reason)
    {
        if (_state == AiState.Attack) return;
        AttackSpec spec = attacks[index];
        if (spec == null) return;

        if (spec.needsToken && !EnemyGroup.TryAcquireToken(this))
        {
            _motor.StopX();
            return;
        }
        _holdingToken = spec.needsToken;

        _currentAttack = spec;
        _currentAttackIndex = index;
        _cd[index] = spec.cooldown;

        CancelActRoutine();
        _actCo = StartCoroutine(AttackRoutine(spec));
        StatAttacks++;
        StatRecentAttacks = (StatRecentAttacks + " " + spec.name + "@" + Mathf.Abs(_sense.Dx).ToString("0.0")).Trim();
        if (StatRecentAttacks.Length > 260) StatRecentAttacks = StatRecentAttacks.Substring(StatRecentAttacks.Length - 260);
        if (logBrain) Debug.Log("[AI] " + name + " 出招 " + spec.name + "（" + reason + "）", this);
    }

    /// <summary>
    /// 连段接续点（秒，从本段**起播**算起）：本段播到这个时刻就把控制权交给下一段，
    /// 不再等收招。返回 &lt;0 = 本段不接续。
    ///
    /// 为什么放在时间轴而不是"播完再出下一招"：武士每条攻击 clip 末尾 3~4 帧是收刀归位，
    /// 等它播完再接，玩家看到的就是"每一刀都先把刀收回腰前、再抬一次"。
    /// 连段必须在刀还没收回时切到下一段的蓄势帧（见 AttackSpec.startFrame）。
    /// </summary>
    protected virtual float ComboLinkTime(AttackSpec spec) { return -1f; }

    /// <summary>连段下一招在 attacks 里的下标；-1 = 不接。</summary>
    protected virtual int ComboFollowUp(AttackSpec spec) { return -1; }

    /// <summary>
    /// 本招额外起手定格（秒），默认 0 = 原时序。
    /// 派生类用它给特定招式加「聚波」前摇（火球/冰棱）：起手先站定聚气 extraHold 秒，再播攻击 clip。
    /// 不走改写共享 AttackSpec.windupHold 的路子 —— 被打断时不需要还原，也不会把脏数据留给下一招。
    /// </summary>
    protected virtual float AttackExtraHold(AttackSpec spec) { return 0f; }

    protected virtual IEnumerator AttackRoutine(AttackSpec spec)
    {
        _state = AiState.Attack;
        _stateTimer = 0f;
        FaceTowardsTarget();
        _motor.StopX();

        float t = 0f;
        bool hitResolved = false;
        _hitIndex = 0;

        // 腾空招式：滞空时间由"最高点高度"反推，保证跳起来的高度与落地时刻自洽
        // （对称抛物线：最高点 H = g·T² / 8 → T = √(8H/g)，g 取刚体实际重力加速度）
        // 距离小于 leapMinRange 时不出手腾空，就地砸 —— 否则贴脸还往上跳很蠢
        bool willLeap = spec.leapHeight > 0f && _sense.Dist >= spec.leapMinRange;
        float leapAirTime = 0f;
        float extraHold = Mathf.Max(0f, AttackExtraHold(spec));
        float hold = Mathf.Max(0f, spec.windupHold) + extraHold;
        float eta = spec.HitTime + extraHold;
        if (willLeap)
        {
            leapAirTime = Mathf.Sqrt(8f * Mathf.Max(0.1f, spec.leapHeight) / _motor.Gravity);
            eta = hold + spec.windup + leapAirTime;
        }

        // 告诉玩家"这一招还有多久到" → 完美闪避判定的依据（带判定盒中心做距离门槛）
        NotifyPlayerIncoming(eta, spec);

        // 前摇预警光：轻攻击蓝、重攻击红，时长 = 到命中的时间（命中瞬间自动收光）
        // 传 _dir：怪物用的是「左右两套预翻转精灵表」，不靠 flipX，锚点必须按朝向镜像
        if (_telegraph != null) _telegraph.Begin(eta, IsHeavyAttack(spec), _dir);

        // ---------- 阶段 0：起手定格（蓄势） ----------
        // 素材里很多招式"一抬手就打出来了"：前摇的时间全花在等预算上，画面上根本没有蓄势过程。
        // 这里让怪先**站定** hold 秒（保持 Idle 姿势、不放攻击动画），把"要出手了"这一拍拉出来，
        // 之后攻击动画才从第 0 帧开始播 —— 玩家于是能清楚读到「站住 → 抬手 → 刺出」。
        //
        // 不用 Animator.speed=0 那种"冻住第一帧"的写法：状态机切到攻击状态有 0.06s 混合，
        // 在混合途中把 speed 按成 0 会永远停在半 Idle 半攻击的姿势上。
        //
        // 定格时间已经并入 HitTime / TotalTime，所以判定与画面依旧是同一时刻。
        if (hold > 0.01f)
        {
            ApplyPose(ActionIdle, _dir);          // 站定（不走 → 不播 Walk）
            while (t < hold)
            {
                if (!AliveCommitted()) yield break;
                t += Time.deltaTime;
                yield return null;
            }
        }

        // ---------- 阶段 1：抬手 → 前摇（可被重击打断） ----------
        ApplyPose(spec.actionId, _dir);
        while (t < hold + spec.windup)
        {
            if (!AliveCommitted()) yield break;
            t += Time.deltaTime;
            yield return null;
        }
        if (!AliveCommitted()) yield break;

        // ---------- 阶段 2：位移 + 命中 ----------
        if (willLeap)
        {
            // 腾空突进：起跳后交给物理，落地瞬间才判定
            StartLeap(spec, leapAirTime);
            float air = 0f;
            while (air < leapAirTime)
            {
                if (!AliveCommitted()) yield break;
                air += Time.deltaTime;
                t += Time.deltaTime;
                yield return null;
            }
            _motor.StopX();
            OnAttackHit(spec);          // 落地砸下（判定盒自己会判断够不够得着）
            hitResolved = true;
        }
        else if (spec.hitDuringLunge)
        {
            // 冲撞：一路冲，撞到就停；被墙挡住 / 超时就收脚进后摇
            float dashT = 0f;
            float stalled = 0f;
            float dashDust = 0f;
            float wallT = 0f;           // 持续贴墙时长（区分"撞到玩家"与"撞到墙"）

            // 起步那一记明显的蹬地尘：冲刺真正开始的第一帧才冒（不能放在出招起手，
            // 起手到冲刺还有 0.5~0.7s 的蓄势，尘早冒出去就读成"还没冲就扬灰"）
            {
                int fxLayer0 = SortingLayer.NameToID("Gameplay");
                FxBurst.Spawn(new Vector3(transform.position.x - _dir * 0.35f, FeetWorldY() + 0.10f, 0f),
                              0.95f, fxLayer0, 9,
                              new Color(0.92f, 0.86f, 0.72f, 0.70f),
                              new Color(0.74f, 0.66f, 0.52f, 0.45f),
                              0.34f, 5, BuffFxAssets.Dot, 0.14f, 0.62f, 2.2f);
            }

            while (dashT < Mathf.Max(0.1f, spec.lungeMaxTime) && !hitResolved)
            {
                if (!AliveCommitted()) yield break;
                FaceTowardsTarget();

                bool wall = _motor.WallAhead(_dir);
                bool stop = wall || _motor.BlockedOrCliff(_dir) || _sense.Dist < 0.7f;
                if (stop) { _motor.StopX(); stalled += Time.deltaTime; }
                else { _motor.SetVx(_dir * spec.lungeSpeed); stalled = 0f; }
                wallT = wall ? wallT + Time.deltaTime : 0f;

                // 冲撞扬尘：脚下每 0.08s 撒一撮。只有配了 hitDuringLunge 的招式会走到这条
                // 分支（目前是熊的冲撞扑击），所以不影响其它近战怪。
                if (!stop)
                {
                    dashDust += Time.deltaTime;
                    if (dashDust >= 0.06f)
                    {
                        dashDust = 0f;
                        int fxLayer = SortingLayer.NameToID("Gameplay");
                        FxBurst.Spawn(new Vector3(transform.position.x, FeetWorldY() + 0.08f, 0f),
                                      0.58f, fxLayer, 9,
                                      new Color(0.92f, 0.85f, 0.70f, 0.62f),
                                      new Color(0.74f, 0.66f, 0.52f, 0.40f),
                                      0.30f, 3, BuffFxAssets.Dot, 0.12f, 0.48f, 1.9f);
                    }
                }

                // 撞墙（不是撞到玩家）：冲撞类怪该"撞懵"一下，而不是撞完就当没事发生。
                // 判据是被墙持续顶住 —— 单帧射线在 tilemap 接缝上会误判，0.10s 才算真的撞上了。
                // 结算顺序在 InHitBox 之前：撞在墙上时判定盒本来也够不到人，先认墙更符合画面。
                if (wallT >= 0.10f)
                {
                    _motor.StopX();
                    OnLungeWallHit(WallContactPoint(_dir));
                    hitResolved = true;
                    break;
                }

                if (InHitBox(spec))
                {
                    _motor.StopX();
                    OnAttackHit(spec);
                    hitResolved = true;
                    break;
                }
                if (stalled > 0.25f) break;      // 一直被墙（或玩家）顶着：认了

                dashT += Time.deltaTime;
                t += Time.deltaTime;
                yield return null;
            }
            _motor.StopX();
            if (!hitResolved) OnAttackHit(spec);   // 冲到最远还没够到 → 判定盒判定为空（挥空）
        }
        else if (spec.gapCloseFrom > 0f)
        {
            // 老式冲刺（不途中判定）：冲到命中时刻再结算
            while (t < spec.HitTime)
            {
                if (!AliveCommitted()) yield break;
                FaceTowardsTarget();
                if (_motor.BlockedOrCliff(_dir) || _sense.Dist < 0.7f) _motor.StopX();
                else _motor.SetVx(_dir * spec.lungeSpeed);
                t += Time.deltaTime;
                yield return null;
            }
            _motor.StopX();
            OnAttackHit(spec);
            hitResolved = true;
        }
        else
        {
            // 原地招式：等到命中时刻结算（离得太远就是挥空）
            while (t < spec.HitTime)
            {
                if (!AliveCommitted()) yield break;
                t += Time.deltaTime;
                yield return null;
            }
            OnAttackHit(spec);
            hitResolved = true;

            // ---------- 多段命中（连抓 / 多段连击） ----------
            // 一条 clip 里有 3 次爪击 → 就该结算 3 次，每段各自走「判定盒 → 伤害 → 卡肉 → 火花」。
            // 只打一次的话，表现上是「三爪只有一爪有肉感」，而且后两爪完全不掉血。
            if (spec.hitCount > 1 && spec.extraHitAt != null && spec.extraHitAt.Length > 0)
            {
                for (int h = 1; h < spec.hitCount; h++)
                {
                    float at = spec.ExtraHitTime(h);
                    while (t < at)
                    {
                        if (!AliveCommitted()) yield break;
                        t += Time.deltaTime;
                        yield return null;
                    }
                    _hitIndex = h;
                    OnAttackHit(spec);
                }
                _hitIndex = 0;
            }
        }

        // 已经打出去了：立刻收光，光只在"前摇→命中"这一段亮着
        if (_telegraph != null) _telegraph.Stop();

        if (!AliveCommitted()) yield break;

        // ---------- 阶段 3：后摇 ----------
        // 连段优先：到了接续点就把控制权交给下一段（不出收刀帧、不释放令牌）。
        // extraHold 不在共享 spec 里：HitTime/TotalTime 都要补回这一段，且 clip 是在 hold 之后才起播，
        // 所以 clip 结束时刻 = hold + clipLength（hold 已含 extraHold）。
        float clipEnd = hold + Mathf.Max(0.01f, spec.clipLength);
        float total = Mathf.Max(spec.TotalTime + extraHold,
                                Mathf.Max(t + spec.active + spec.recover, clipEnd));
        float linkAt = ComboLinkTime(spec);
        while (t < total)
        {
            if (!AliveCommitted()) yield break;

            if (linkAt > 0f && t >= linkAt)
            {
                int next = ComboFollowUp(spec);
                if (next >= 0 && next < attacks.Length && attacks[next] != null)
                {
                    if (_telegraph != null) _telegraph.Stop();
                    // 自己这一帧就是 _actCo：先摘掉再 EnterAttack，否则 CancelActRoutine 会停掉自己，
                    // 停在 StartCoroutine 之前，新招根本起不来（2026-11-12 连段实现踩点）。
                    _actCo = null;
                    _currentAttack = null;
                    _currentAttackIndex = -1;
                    _state = AiState.Idle;
                    // 令牌仍在自己手上：EnemyGroup.TryAcquireToken 对已持有者直接返回 true
                    EnterAttack(next, "连段接续（跳过收刀）");
                    yield break;
                }
            }

            t += Time.deltaTime;
            yield return null;
        }

        EndAttack();
    }

    /// <summary>还在出招中（没死、没被打断）</summary>
    private bool AliveCommitted()
    {
        if (_dead || _state != AiState.Attack)
        {
            // 被打断（受击 / 破防 / 死亡 / 被闪避状态顶掉）：光要跟着灭，
            // 否则会出现"怪已经被打飞了身上还在闪红光"。
            if (_telegraph != null && _telegraph.IsPlaying) _telegraph.Stop();
            return false;
        }
        return true;
    }

    /// <summary>
    /// 这一招算不算"重攻击"（决定预警光颜色）。
    /// 阈值与 DamageInfo.heavy 一致（damage >= 22），另外带击飞的招式一律按重攻击处理。
    ///
    /// 2026-11-28：把"会倒地"的招也算进来（`knockdown` 显式标记 ∨ 伤害 ≥ knockdownDamage）。
    /// 否则会出现「蓝光轻击抬手，一挨就躺下」——预警光和实际后果对不上，玩家读不出该躲哪一招。
    /// </summary>
    protected virtual bool IsHeavyAttack(AttackSpec spec)
    {
        if (spec == null) return false;
        return spec.damage >= heavyTelegraphDamage || spec.launch >= 4f
               || spec.knockdown || spec.damage >= knockdownDamage;
    }

    /// <summary>
    /// 星辉锚点默认值：相对**角色可见像素轮廓**包围盒的归一化坐标（0~1，会自动按朝向镜像）。
    /// x=0 轮廓最左缘 / 1 最右缘（朝右时 1 = 武器尖端），y=0 脚底 / 1 头顶。
    /// 有武器的子类覆写这里，把锚点推到武器尖端（枪尖 / 刀尖 / 弓弦）。
    /// ⚠ 不是相对 512 的精灵单元：单元 4×4 世界单位，角色只占其中 1.6×1.9。
    /// </summary>
    protected virtual Vector2 DefaultTelegraphAnchor
    {
        get { return new Vector2(0.96f, 0.52f); }
    }

    /// <summary>
    /// 星辉尺寸默认值（**角色可见身高的倍数**：十字臂总长 = 身高 × 倍数）。x = 轻攻击，y = 重攻击。
    /// 1.0 ≈ 整颗十字和角色一样高；轻攻击建议 ≥1.1，否则看不清。
    /// 只在新建组件时应用一次，Inspector 里手调的值不会被覆盖。
    /// </summary>
    protected virtual Vector2 DefaultTelegraphScale
    {
        get { return new Vector2(1.45f, 1.95f); }
    }

    /// <summary>
    /// 轻攻击星辉颜色默认值。默认是偏青的亮蓝；
    /// 身体本身就是浅蓝的敌人（史莱姆）必须覆写成更饱和的蓝，否则加法混合下几乎看不见。
    /// </summary>
    protected virtual Color DefaultTelegraphLightColor
    {
        get { return new Color(0.45f, 0.88f, 1f, 1f); }
    }

    /// <summary>
    /// 起跳：给刚体一个抛物线初速度，落点瞄准玩家当前位置（略微前压）。
    /// 不用 transform 直接插值，是为了让墙 / 地形能真的挡住它。
    /// </summary>
    private void StartLeap(AttackSpec spec, float airTime)
    {
        float T = Mathf.Max(0.2f, airTime);
        float g = _motor.Gravity;

        float dx = _dir * Mathf.Min(2f, spec.leapMaxDist);
        if (_sense.HasTarget)
        {
            float targetX = _sense.PlayerPos.x + _dir * spec.leapAhead;
            dx = Mathf.Clamp(targetX - transform.position.x, -spec.leapMaxDist, spec.leapMaxDist);
            // 玩家跑到背后了：不追着他往回跳，象征性往前扑一下
            if (Mathf.Abs(dx) > 0.3f && Mathf.Sign(dx) != _dir) dx = _dir * 0.6f;
        }

        float vy = 0.5f * g * T;        // 对称抛物线：T 秒后回到起跳高度
        float vx = dx / T;
        _motor.LaunchVelocity(new Vector2(vx, vy));

        if (logBrain)
            Debug.Log("[AI] " + name + " 腾空 " + spec.name + " dx=" + dx.ToString("0.00") + " T=" + T.ToString("0.00"), this);
    }

    protected virtual void EndAttack()
    {
        if (_telegraph != null) _telegraph.Stop();
        ReleaseToken();
        _currentAttack = null;
        _currentAttackIndex = -1;
        _hitIndex = 0;          // 多段计数归零：中途被打断也不会把「第 3 段」的标记漏到下一招
        _state = AiState.Idle;
        _stateTimer = 0.12f;
        ApplyPose(ActionIdle, _dir);
    }

    /// <summary>
    /// 近身单体判定（默认实现）。
    ///
    /// **2026-10-22 重写（用户反馈「原地做攻击动作就能打到玩家」）**：
    /// 旧实现是 `Mathf.Abs(d.x) > Mathf.Max(hitRange, maxRange)` ——
    /// 拿"选择招式的距离上限"当命中容差，于是冲撞（maxRange 6.0）能在 6 米外原地出招命中，
    /// 蓄力重砸（3.4）能在 3.4 米外砸空气砸到人。
    /// 现在改成**真实判定盒**：在身前 `hitOffsetX` 处放一个 `hitWidth × hitHeight` 的盒子，
    /// 与玩家碰撞体做 AABB 相交。打不到就是打不到，跟动画够不够得着一致。
    ///
    /// 2026-11-12：**改为返回结算结果**。派生类要靠它区分「真打实」和「挥空 / 无敌帧吃掉」——
    /// 后者照样播命中火花和重卡肉的话，就成了"砍空气也有肉感"的假命中。
    /// </summary>
    protected DamageResult DefaultMeleeHit(AttackSpec spec)
    {
        if (!InHitBox(spec))
        {
            TryNotifyDodgeSuccess(spec);      // 打空但玩家正在闪避 → 算一次闪避成功
            if (logBrain)
                Debug.Log("[AI] " + name + " " + spec.name + " 挥空 dx=" + _sense.Dx.ToString("0.00")
                          + " dir=" + _dir + " 判定盒中心X=" + (transform.position.x + _dir * spec.hitOffsetX).ToString("0.00"), this);
            return DamageResult.Ignored;
        }

        IDamageable victim = ResolvePlayerVictim();
        if (victim == null) return DamageResult.Ignored;

        StatHits++;
        StatMaxHitDist = Mathf.Max(StatMaxHitDist, Mathf.Abs(_sense.Dx));
        if (logBrain)
            Debug.Log("[AI] " + name + " " + spec.name + " 命中 dx=" + _sense.Dx.ToString("0.00"), this);

        float dmg = spec.damage * _damageMul;
        // 多段招式的击退分配（三连抓必须这么给，否则"只有一爪有肉感"）：
        //   · **中间几爪完全不给击退**：狼人抓的时候自己原地不动，把玩家推开 0.2u 就等于
        //     把自己推出判定盒 —— 实机日志里就是「命中 dx=-1.42 → 挥空 dx=-1.65 ×2」；
        //   · **最后一爪才打飞**（85%）：这一下才是"收尾"，也正好把玩家送到下一招的距离外。
        // 单段招式（hitCount==1）保持原样，不受这条影响。
        bool chain = _hitIndex > 0;
        bool multi = spec.hitCount > 1;
        bool finalHit = _hitIndex >= spec.hitCount - 1;
        float kb = spec.knockback;
        float launch = Mathf.Max(2.2f, spec.launch);
        if (multi && !finalHit)
        {
            kb = 0f;          // 定身：让后两爪打得到
            launch = 0f;
        }
        else if (multi)
        {
            kb *= 0.85f;
        }
        else if (chain)       // 理论上不会走到（多段必然会命中上面两个分支），兜底
        {
            kb *= 0.5f;
        }
        DamageInfo info = DamageInfo.Basic(dmg, _dir, kb, launch, spec.hitstop);
        info.heavy = spec.damage >= 22f;
        // 重击倒地：只在**最后一段**给。
        // 多段招式的首段就把玩家打倒的话，躺地 1.8s 无敌会把后面几段全吃掉 ——
        // 表现就是"两刀只疼了一下"，和只有一次判定没区别。
        bool kdGate = !spec.neverKnockdown && (spec.knockdown || dmg >= knockdownDamage);
        info.knockdown = kdGate && finalHit;
        if (info.knockdown) info.heavy = true;      // 倒地一律按重击走受击表现
        info.poiseDamage = 0f;
        info.chainHit = chain;
        info.source = gameObject;
        return victim.TakeDamage(info);
    }

    /// <summary>
    /// 解析「当前被打的那个身体」。
    ///
    /// 历史：这条管线原来写死 `GetComponent&lt;PlayerStatusSim&gt;()`，因为过去只有武士能当玩家。
    /// 2026-11-29 加了「玩家操控机甲试玩」（<see cref="PlayableMecha"/>）：
    /// 机甲的受击体是 EnemyHealth（它没有 Animator，套 PlayerStatusSim 会刷一屏警告），
    /// 于是这里补一条兜底 —— 玩家目标身上的任何**已启用** IDamageable 都算数。
    /// 主角仍然优先走 PlayerStatusSim，原有手感/无敌帧/倒地逻辑一字未动。
    /// </summary>
    private IDamageable ResolvePlayerVictim()
    {
        if (_sense.Player == null) return null;

        PlayerStatusSim status = _sense.Player.GetComponent<PlayerStatusSim>();
        if (status != null) return status;

        IDamageable[] list = _sense.Player.GetComponents<IDamageable>();
        for (int i = 0; i < list.Length; i++)
        {
            var b = list[i] as Behaviour;
            if (b != null && !b.enabled) continue;
            return list[i];
        }
        return null;
    }

    /// <summary>
    /// 判定盒空了，但玩家就在旁边**而且在闪避** → 这次挥空就是「闪避成功」。
    ///
    /// 为什么要单独判一段距离带（判定盒半宽 + 容差）：
    /// 怪物攻击一旦起手，无论玩家跑到多远都会照常打出去；
    /// 不设带的话，玩家在 8 米外随手翻滚也会被判成"躲掉了"并弹特效。
    ///
    /// 2026-11-09：容差改从 PlayerController.dodgeProximityPadding 读（默认 1.6，
    /// 手感不变，但可在 Inspector 统一调）；并改传判定盒中心，
    /// 让 NotifyAttackEvaded 的第二道距离兜底与这里用同一个基准点。
    /// </summary>
    private void TryNotifyDodgeSuccess(AttackSpec spec)
    {
        if (spec == null || _sense.Player == null) return;

        PlayerController pc = _sense.Player.GetComponent<PlayerController>();
        if (pc == null || !pc.IsInDodgeAction) return;   // 整个闪避动作期间都算（含可打断的收尾段）

        Bounds body = _motor.BodyBounds;
        Vector2 boxCenter = new Vector2(_motor.HitAnchorX + _dir * spec.hitOffsetX,
                                        body.min.y + spec.hitOffsetY);

        Collider2D pcol = _sense.Player.GetComponent<Collider2D>();
        Vector2 ppos = pcol != null ? (Vector2)pcol.bounds.center : (Vector2)_sense.PlayerPos;

        float band = Mathf.Max(spec.hitWidth, spec.hitHeight) * 0.5f
                     + Mathf.Max(0f, pc.dodgeProximityPadding);
        if (Vector2.Distance(boxCenter, ppos) > band) return;

        pc.NotifyAttackEvaded(new Vector3(boxCenter.x, boxCenter.y, transform.position.z));
    }

    /// <summary>
    /// 招式判定盒是否与玩家碰撞体相交（唯一命中判据）。
    ///
    /// ⚠️ **绝对不能直接用 `Bounds.Intersects`**：主角 z = -3.30（相机深度），
    /// 而判定盒按 z=0 构造 → z 轴不重叠 → `Intersects` 永远返回 false，
    /// 表现是"所有攻击全部挥空"（2026-10-22 实测踩到，白排查一轮）。
    /// 2D 只有 x/y 有意义，这里手写 x/y 轴 AABB 重叠判定。
    /// </summary>
    protected bool InHitBox(AttackSpec spec)
    {
        if (spec == null || _sense.Player == null) return false;

        Bounds body = _motor.BodyBounds;
        float cx = _motor.HitAnchorX + _dir * spec.hitOffsetX;
        float cy = body.min.y + spec.hitOffsetY;
        float hw = Mathf.Max(0.05f, spec.hitWidth) * 0.5f;
        float hh = Mathf.Max(0.1f, spec.hitHeight) * 0.5f;

        float px0, px1, py0, py1;
        Collider2D pc = _sense.Player.GetComponent<Collider2D>();
        if (pc != null)
        {
            Bounds pb = pc.bounds;
            px0 = pb.min.x; px1 = pb.max.x;
            py0 = pb.min.y; py1 = pb.max.y;
        }
        else
        {
            // 玩家没有碰撞体时退化成点判定（灰盒兜底）
            Vector3 p = _sense.PlayerPos;
            px0 = px1 = p.x; py0 = py1 = p.y;
        }

        return (cx - hw) <= px1 && (cx + hw) >= px0
            && (cy - hh) <= py1 && (cy + hh) >= py0;
    }

    private void NotifyPlayerIncoming(float eta, AttackSpec spec)
    {
        if (_sense.Player == null || spec == null) return;
        PlayerController pc = _sense.Player.GetComponent<PlayerController>();
        if (pc == null) return;

        // 用「判定盒中心」而不是 transform.position：大招盒子伸得远，
        // 按怪物根节点算距离会把明明够得着的招误判成「离太远」。
        // PlayerController.IsWithinDodgeProximity 会按水平/垂直半径卡一道，
        // 远处挥空不再喂出完美闪避 → 也就不会误触发 EnemyFreeze 全屏时停。
        Bounds body = _motor.BodyBounds;
        Vector3 boxCenter = new Vector3(_motor.HitAnchorX + _dir * spec.hitOffsetX,
                                        body.min.y + spec.hitOffsetY,
                                        transform.position.z);
        pc.RegisterIncomingAttack(eta + 0.1f, boxCenter);
    }

    // ============================================================
    // 闪避
    // ============================================================
    protected virtual bool TryDodge(string reason)
    {
        if (_state == AiState.Dodge || _dodgeCdLeft > 0f) return false;
        if (_reactionLock > 0f) return false;

        _dodgeCdLeft = dodgeCooldown;
        _state = AiState.Dodge;
        _stateTimer = 0f;

        // 后撤方向：背离玩家（2D 无法穿人，穿身闪避会卡碰撞）
        int away = Mathf.Abs(_sense.Dx) > 0.01f ? (_sense.Dx > 0f ? -1 : 1) : -_dir;
        if (_motor.BlockedOrCliff(away)) away = -away;      // 背后是墙就改成前冲

        if (_health != null) _health.SetInvincibleFor(dodgeInvincible);
        // 有专用后撤步动作就用它，没有的角色继续借用 Walk 循环
        ApplyPose(ActionDodge >= 0 ? ActionDodge : ActionWalk, _dir);   // 保持朝向玩家（急退步），不做转身

        CancelActRoutine();
        _actCo = StartCoroutine(DodgeRoutine(away));
        StatDodges++;
        if (logBrain) Debug.Log("[AI] " + name + " 闪避（" + reason + "）dir=" + away, this);
        return true;
    }

    private IEnumerator DodgeRoutine(int dir)
    {
        float t = 0f;
        while (t < dodgeDuration)
        {
            if (_dead) yield break;
            float k = Mathf.Lerp(1f, 0.35f, t / Mathf.Max(0.01f, dodgeDuration));
            _motor.SetVx(dir * dodgeSpeed * k);
            t += Time.deltaTime;
            yield return null;
        }
        _motor.StopX();
        _state = AiState.Idle;
        _stateTimer = 0.1f;
        ApplyPose(ActionIdle, _dir);
    }

    // ============================================================
    // Buff（魔法 / 狂暴）
    // ============================================================
    /// <param name="duration">动作时长（播完才生效）</param>
    /// <param name="buffDuration">强化持续时长：狂暴这类"打到死"的传一个大数（如 9999）</param>
    protected virtual void EnterBuff(float duration, float speedMul, float damageMul, string reason, float buffDuration = 12f)
    {
        if (_state == AiState.Buff) return;
        CancelActRoutine();
        _actCo = StartCoroutine(BuffRoutine(duration, speedMul, damageMul, reason, buffDuration));
    }

    private IEnumerator BuffRoutine(float duration, float speedMul, float damageMul, string reason, float buffDuration)
    {
        _state = AiState.Buff;
        _stateTimer = 0f;
        _motor.StopX();
        FaceTowardsTarget();

        int pose = ActionBuff >= 0 ? ActionBuff : ActionIdle;
        ApplyPose(pose, _dir);

        if (logBrain) Debug.Log("[AI] " + name + " 强化：" + reason, this);

        yield return new WaitForSeconds(Mathf.Max(0.2f, duration));

        _speedMul = speedMul;
        _damageMul = damageMul;
        _buffLeft = Mathf.Max(0.5f, buffDuration);
        StatBuffs++;
        _state = AiState.Idle;
        _stateTimer = 0.2f;
        ApplyPose(ActionIdle, _dir);
    }

    private void ClearBuff()
    {
        _speedMul = 1f;
        _damageMul = 1f;
    }

    public bool HasBuff { get { return _buffLeft > 0f; } }
    protected float BuffedWalkSpeed { get { return walkSpeed * Mathf.Max(0.1f, _speedMul); } }

    // ============================================================
    // 受击 / 破防 / 死亡
    // ============================================================
    protected virtual void HandleDamaged(DamageInfo info, float hp01)
    {
        if (_dead) return;
        if (_health != null && _health.IsDead) return;

        // 霸体判定：蓄力类招式只有"重击"能打断；普通招式任何命中都能打断
        if (_state == AiState.Attack && _currentAttack != null)
        {
            bool stub = _currentAttack.interruptibleByHeavy && !info.heavy;
            if (stub)
            {
                // 不打断，但照样记录挨打（血量已由 EnemyHealth 扣过）
                if (logBrain) Debug.Log("[AI] " + name + " 霸体吃下轻击（" + _currentAttack.name + " 继续）", this);
                ApplyHurtKnockback(info, 0.5f);
                return;
            }
        }

        if (_state == AiState.Hurt && !info.heavy && _stateTimer < hurtReplayGuard) return;

        if (_state == AiState.Stagger) return;    // 破防期间不再叠受击硬直

        CancelActRoutine();
        ReleaseToken();

        _state = AiState.Hurt;
        _stateTimer = 0f;
        ApplyPose(ActionHurt, _dir);
        ApplyHurtKnockback(info, 1f);

        StartCoroutine(HurtRoutine());
    }

    private void ApplyHurtKnockback(DamageInfo info, float scale)
    {
        if (_motor == null) return;
        float kx = info.knockback.x;
        if (Mathf.Abs(kx) < 0.05f) kx = -_dir * hurtKnockback;
        _motor.SetVelocity(new Vector2(kx * scale, Mathf.Max(info.knockback.y * scale, 0f)));
    }

    private IEnumerator HurtRoutine()
    {
        float t = 0f;
        while (t < hurtStun)
        {
            if (_dead) yield break;
            if (_state != AiState.Hurt) yield break;
            _motor.DampX(hurtDecel);
            t += Time.deltaTime;
            yield return null;
        }
        _state = AiState.Idle;
        _stateTimer = 0.1f;
        ApplyPose(ActionIdle, _dir);
    }

    protected virtual void HandlePoiseBroken()
    {
        if (_dead) return;
        if (staggerInterruptsAttack || _state != AiState.Attack)
        {
            CancelActRoutine();
        }
        else
        {
            return;   // 霸体招式无视破防
        }

        ReleaseToken();
        _state = AiState.Stagger;
        _stateTimer = 0f;
        _motor.StopX();

        int pose = ActionStagger >= 0 ? ActionStagger : ActionIdle;
        ApplyPose(pose, _dir);

        StatStaggers++;
        if (logBrain) Debug.Log("[AI] " + name + " 韧性破防 → 停 " + staggerDuration + "s", this);
        StartCoroutine(StaggerRoutine());
    }

    private IEnumerator StaggerRoutine()
    {
        yield return new WaitForSeconds(Mathf.Max(0.1f, staggerDuration));
        if (_dead) yield break;
        _state = AiState.Idle;
        _stateTimer = 0.15f;
        ApplyPose(ActionIdle, _dir);
    }

    protected virtual void HandleDeath()
    {
        if (_deathHandled) return;
        _deathHandled = true;
        _dead = true;
        _state = AiState.Dead;

        CancelActRoutine();
        ReleaseToken();
        _motor.StopX();

        ApplyPose(ActionDeath, _dir);
        if (_health != null) _health.SetDeathHold(deathHold);

        // 死前通知同伴：群体士气变化（子类可覆盖）
        EnemyGroup.AlertAllies(transform.position, 8f, this);
        if (logBrain) Debug.Log("[AI] " + name + " 死亡", this);
    }

    /// <summary>EnemyHealth.SendMessage 的兜底通道</summary>
    private void OnEnemyDeath() { HandleDeath(); }

    /// <summary>掉出地图兜底：送回出生点地面，状态复位</summary>
    protected virtual void FallOutOfWorld()
    {
        float groundY = _motor != null ? _motor.FindGroundY(_patrolOriginX) : float.NaN;
        if (float.IsNaN(groundY)) { Destroy(gameObject); return; }

        Debug.LogWarning("[AI] " + name + " 掉出地图（x=" + transform.position.x.ToString("0.00") +
                         "）→ 送回出生点 (-" + Mathf.Abs(_patrolOriginX).ToString("0.00") + ")");

        CancelActRoutine();
        ReleaseToken();

        var col = GetComponent<BoxCollider2D>();
        float scaleY = transform.localScale.y;
        float feetOffset = col != null ? (col.offset.y - col.size.y * 0.5f) * scaleY : 0f;

        transform.position = new Vector3(_patrolOriginX, groundY - feetOffset, transform.position.z);
        if (_rb != null) { _rb.velocity = Vector2.zero; _rb.simulated = true; }

        _state = AiState.Idle;
        _stateTimer = 0.5f;
        ApplyPose(ActionIdle, _dir);
    }

    // ============================================================
    // 群体
    // ============================================================
    public virtual void ReceiveAlert(Vector3 pos)
    {
        _alertTimer = 4f;
        _sense.AlertAt(pos);
    }

    protected void ReleaseToken()
    {
        if (!_holdingToken) return;
        _holdingToken = false;
        EnemyGroup.ReleaseToken(this);
    }

    protected void CancelActRoutine()
    {
        if (_actCo != null)
        {
            StopCoroutine(_actCo);
            _actCo = null;
        }
    }

    // ============================================================
    // 通用工具
    // ============================================================
    protected void ResetCooldowns()
    {
        _cd = new float[attacks != null ? attacks.Length : 0];
    }

    protected float CooldownLeft(int index)
    {
        if (_cd == null || index < 0 || index >= _cd.Length) return 999f;
        return _cd[index];
    }

    protected int NearestAttackForRange(float dist, out AttackSpec spec)
    {
        spec = null;
        int best = -1;
        float bestScore = float.MinValue;
        for (int i = 0; i < attacks.Length; i++)
        {
            AttackSpec a = attacks[i];
            if (a == null) continue;
            if (dist < a.minRange || dist > a.maxRange) continue;
            float s = a.weight - Mathf.Abs(dist - (a.minRange + a.maxRange) * 0.5f) * 0.05f;
            if (s > bestScore) { bestScore = s; best = i; }
        }
        if (best >= 0) spec = attacks[best];
        return best;
    }

    /// <summary>子类调试输出入口</summary>
    protected void LogBrain(string msg)
    {
        if (logBrain) Debug.Log("[AI:" + personality.label + "] " + name + " " + msg, this);
    }

#if UNITY_EDITOR
    protected virtual void OnDrawGizmosSelected()
    {
        if (!drawGizmos) return;

        Gizmos.color = new Color(0f, 1f, 1f, 0.25f);
        Gizmos.DrawWireSphere(transform.position, chaseRadius);

        if (attacks == null) return;
        for (int i = 0; i < attacks.Length; i++)
        {
            AttackSpec a = attacks[i];
            if (a == null) continue;
            Gizmos.color = new Color(1f, 0.45f + 0.15f * i, 0f, 0.5f);
            Vector3 c = transform.position + Vector3.up * 0.9f;
            Gizmos.DrawWireSphere(c, a.maxRange);
        }
    }
#endif

    /// <summary>角色真实脚底的世界 y（精灵可见下缘）。这些 prefab 的根节点在精灵中心，
    /// 直接拿 transform.position.y 撒扬尘会撒在肚子上。</summary>
    protected float FeetWorldY()
    {
        // 碰撞盒下缘才是真脚底（ActorRig 拟合时已经把底边压到脚线，场景探针也是这么核的）。
        // 精灵 bounds 不可靠：sheet 是 512 整格，格底比脚低 129px（1.0u），会算到地下去。
        Collider2D c = GetComponent<Collider2D>();
        if (c != null) return c.bounds.min.y;
        SpriteRenderer sr = GetComponent<SpriteRenderer>();
        if (sr != null) return sr.bounds.min.y;
        return transform.position.y;
    }
}
