using System.Collections;
using UnityEngine;

/// <summary>
/// Seedance 系角色（奶蛙 / 热气球投弹手 / 武士）共用的战斗大脑，派生 EnemyAgentBase。
///
/// 2026-11-12 之前是「骨架接入期」：attacks 为空、Decide 恒 Hold、ApplyPoseRaw 只翻朝向，
/// 因为那两个角色只有 2 条 clip，出招就会打空气。武士 15 条 clip 到齐后改成**双模**：
///   · fullAI=false（奶蛙 / 投弹手）：行为与骨架期完全一致，绝不改动；
///   · fullAI=true （武士）：完整接进项目统一的 AI / 伤害 / 前摇 / 特效管线。
///
/// fullAI 默认按 clip 自动判定（同时具备 Heavy / Tsuki / Hurt 即认为是武士），
/// 所以不用改 prefab 序列化数据也能跑；Inspector 里可手动覆盖。
///
/// 复用的既有管线（**不另起一套**）：
///   EnemyAgentBase 状态机与 AttackRoutine / EnemySense / EnemyMotor / BattleWisdom / EnemyGroup；
///   AttackSpec → DefaultMeleeHit → InHitBox → PlayerStatusSim.TakeDamage；
///   AttackTelegraph（前摇星辉，程序生成贴图）+ CombatFeedback（命中/挥刀反馈）
///   + HitStop + CameraShake（玩家侧统一触发）。
///   **所有特效都是运行时独立实体，绝不烧进精灵帧**。
///
/// 武士动作号 → clip 名的桥：AttackSpec.actionId 是整数，SeedanceActor 按名字切 clip，
/// 映射集中在 ClipForAction()，招式表索引常量 IDX_* 与 MakeDefaultAttacks() 的顺序一一对应。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(SeedanceActor))]
public class SeedanceBrain : EnemyAgentBase, IDamageInterceptor
{
    // ---------------- 动作号 ↔ clip 名 ----------------
    public const int A_Idle = 0;
    public const int A_Walk = 1;
    public const int A_Run = 2;
    public const int A_Jump = 3;
    public const int A_Fall = 4;
    public const int A_Landing = 5;
    public const int A_Hurt = 6;
    public const int A_Death = 7;
    public const int A_LightA = 10;
    public const int A_LightB = 11;
    public const int A_LightC = 12;
    public const int A_Heavy = 13;
    public const int A_ParryGuard = 14;
    public const int A_ParryCounter = 15;
    public const int A_Tsuki = 16;

    // 招式表索引（MakeDefaultAttacks 的顺序，Decide 的连段逻辑按它接续）
    public const int IDX_MEN = 0;
    public const int IDX_MEN2 = 1;
    public const int IDX_MEN3 = 2;
    public const int IDX_KESA = 3;
    public const int IDX_TSUKI = 4;
    public const int IDX_PARRY = 5;

    [Header("飞行单位（热气球投弹手）")]
    [Tooltip("true = 不受重力、常驻悬浮。EnemyMotor.Awake 会把 rb.gravityScale 刷回 4，必须在这里压住")]
    public bool flying = false;
    [Tooltip("悬浮时允许的小幅上下浮动速度；0 = 完全钉住")]
    public float hoverVy = 0f;

    [Header("武士完整 AI")]
    [Tooltip("true = 接进 EnemyAgentBase 完整战斗；false = 骨架期只翻朝向。Awake 会按 clip 自动判定")]
    public bool fullAI = false;
    [Tooltip("自动识别：同时具备 Heavy / Tsuki / Hurt 三条 clip 就启用完整 AI")]
    public bool autoDetectFullAI = true;
    [Tooltip("上一段轻击结束后多少秒内，优先接下一段（三段连击的接续窗口）")]
    public float comboChainWindow = 1.2f;
    [Tooltip("不连出两次袈裟深斩，给玩家留输出窗口（武士_动作设计.md §三 noDoubleKesa）")]
    public bool noDoubleKesa = true;
    [Tooltip("反技里格挡架势保持多久（秒），之后切 ParryCounter")]
    public float parryGuardHold = 0.18f;
    [Tooltip("可靠命中距离：超过它就不再原地挥刀，改为优先推进 / 用位移突刺。\n" +
             "2026-11-12 实机：站在 2.47u 外连招 Attack(1.72) 稳压 Approach(0.6)，" +
             "武士 10 秒 x 一动不动、26 招只中 4 —— 这就是「行走卡住 + 攻击距离短」的共同表现。\n" +
             "2026-11-12 16:1x 二次收口：判定基准改到根节点后，朝左真实够到 = hitOffsetX + hitWidth/2\n" +
             "= 2.4u（不再是 1.96u），停距收到 1.7 让刀实打实砍在玩家身上，而不是停在判定边缘。")]
    public float reliableHitDist = 1.7f;

    [Header("三段连击（连段不收回刀）")]
    [Tooltip("打面起手后接二段的概率")]
    [Range(0f, 1f)] public float combo2Chance = 0.85f;
    [Tooltip("二段后接三段的概率")]
    [Range(0f, 1f)] public float combo3Chance = 0.75f;

    [Header("防反（格挡 → 顺势横斩）")]
    [Tooltip("true = 举刀格挡（ParryGuard 定格）等玩家出招，挡住立刻接 ParryCounter")]
    public bool guardEnabled = true;
    [Tooltip("格挡架势最多架多久（秒）。用户口径 1~2s —— 不能一直举着等反击")]
    public float guardHoldTime = 1.3f;
    [Tooltip("格挡冷却（秒）：架过（含被打断）之后这段时间不再架刀")]
    public float guardCooldown = 4f;
    [Tooltip("玩家在这个距离内出招才值得架刀；太远抬手等于送破绽")]
    public float guardRange = 2.9f;
    [Tooltip("读到玩家起手时，成功架刀的概率（掷骰在起手上升沿做一次，不会每帧抖）")]
    [Range(0f, 1f)] public float guardChance = 0.8f;
    [Tooltip("格挡定格在 ParryGuard 的第几帧（0 起）。f5 = 刀斜挡在身前，最像格挡架势")]
    public int guardHoldFrame = 5;
    [Tooltip("格挡成功后的反击从 ParryCounter 第几帧起播（跳过举刀准备帧，0 起）。f3 = 刀已举到身后，顺势横斩")]
    public int parryStartFrame = 3;
    [Tooltip("格挡成功的定格时长（秒）：短促一顿，和命中卡肉同一套 HitStop")]
    public float parryHitstop = 0.10f;

    private SeedanceActor _actor;
    private Rigidbody2D _rbFly;
    private EnemyMotor _motorFly;
    private string _smLastClip = "";
    private int _smLastAttack = -1;
    private float _smLastAttackT = -99f;
    private Coroutine _smParryCo;

    // ---- 连段运行时 ----
    private int _comboNext = -1;           // 本次出招计划接的下一段（-1 = 不接）
    private bool _chainNext;               // 下一次 EnterAttack 是连段接续（要应用 startFrame）
    private string _pendingStartClip;      // 下一次播这个 clip 时用 _pendingStartFrame 起播
    private int _pendingStartFrame;

    // ---- 防反运行时 ----
    private bool _guardActive;             // 正在架刀（拦截器只在这期间生效）
    private bool _guardParried;            // 这一架已经挡到并进入反击
    private float _guardCdLeft;
    private bool _prevPlayerStartup;       // 玩家起手的上升沿用（掷骰只做一次）
    private bool _guardRead;               // 本轮玩家起手是否读招成功
    private bool _parryOwned;              // 反击协程自己在播 ParryCounter（跳过旧的 Guard→Counter 协程）

    /// <summary>验收统计：成功格挡并反击的次数（进 Play 时由编辑器菜单清零）</summary>
    public static int StatParries;

    /// <summary>给 SeedanceLocomotion 用：完整 AI 接管时，巡逻/连招演示必须整段让位。</summary>
    public bool FullAI { get { return fullAI; } }
    /// <summary>索敌中：战斗态由 EnemyAgentBase 驱动，Locomotion 连一帧都不能抢。</summary>
    public bool CombatEngaged { get { return !_dead && _sense != null && _sense.HasTarget; } }

    protected override int ActionIdle { get { return fullAI ? A_Idle : 0; } }
    protected override int ActionWalk { get { return fullAI ? A_Walk : 0; } }
    protected override int ActionHurt { get { return fullAI ? A_Hurt : 0; } }
    protected override int ActionDeath { get { return fullAI ? A_Death : 0; } }
    // 武士没有 Stagger 素材：破防复用 Hurt；后撤/架势复用 ParryGuard（都不是无敌帧）
    protected override int ActionStagger { get { return fullAI ? A_Hurt : -1; } }
    /// <summary>
    /// 后撤步**不借 ParryGuard**：那条 clip 开头是「从待机举刀」，后撤时播它看起来像
    /// "举刀又放下"，而且会和真正的防反架势（定格在 f5）撞在一起。
    /// 返回 -1 让基类退回 Walk 循环演出，急退时更像"滑步拉开"。
    /// </summary>
    protected override int ActionDodge { get { return -1; } }
    protected override int ActionBuff { get { return fullAI ? A_ParryGuard : -1; } }

    /// <summary>动作号 → clip 名；找不到就退回 Idle，绝不把 sprite 置空。</summary>
    public static string ClipForAction(int id)
    {
        switch (id)
        {
            case A_Idle: return "Idle";
            case A_Walk: return "Walk";
            case A_Run: return "Run";
            case A_Jump: return "Jump";
            case A_Fall: return "Fall";
            case A_Landing: return "Landing";
            case A_Hurt: return "Hurt";
            case A_Death: return "Death";
            case A_LightA: return "LightA";
            case A_LightB: return "LightB";
            case A_LightC: return "LightC";
            case A_Heavy: return "Heavy";
            case A_ParryGuard: return "ParryGuard";
            case A_ParryCounter: return "ParryCounter";
            case A_Tsuki: return "Tsuki";
            default: return "Idle";
        }
    }

    // ============================================================
    // 生命周期
    // ============================================================
    protected override void Awake()
    {
        _actor = GetComponent<SeedanceActor>();
        if (autoDetectFullAI && _actor != null &&
            _actor.HasClip("Heavy") && _actor.HasClip("Tsuki") && _actor.HasClip("Hurt"))
            fullAI = true;

        // 前摇星辉由基类 Awake 按这个开关自动挂 AttackTelegraph 并 Configure
        telegraphEnabled = fullAI;
        if (fullAI && personality.label == "通用") personality = EnemyPersonality.Veteran();
        // 武士刀长（判定盒 2.4~3.1u），Veteran 默认 1.9u 会站得太靠外，看起来像够不到。
        // 2026-11-12 16:1x：判定基准已改到根节点，1.35 让两个角色的身体真正贴到一起。
        if (fullAI) personality.preferredGap = 1.35f;
        base.Awake();

        if (fullAI)
        {
            // 判定盒基准：武士的碰撞盒只框躯干（宽 0.63u、中心比视觉中心偏右 0.44u），
            // 用它当基准会让「朝左打得到、朝右打不到」差出 0.88u。改用根节点。
            // 悬崖保护保持开启（EnemyMotor 已改成近/远双探针，接缝不再误判成悬崖）；
            // 「原地踏步」由 SetVxChecked + TrackChaseStall 兜底，不走「关保护」这条险路。
            if (_motor != null)
            {
                _motor.hitAnchorOnPivot = true;
                _motor.ledgeGuard = true;
            }

            // 伤害前置拦截：格挡要在扣血之前把这一下挡下来（见 IDamageInterceptor）
            if (_health != null) _health.interceptor = this;
        }

        walkSpeed = fullAI ? 2.4f : 0f;   // 追击速度
        // 脱战时交回基类巡逻：0 会让 dx>0 每帧翻一次方向，武士原地抖（"行走卡住"之一）。
        patrolHalfRange = fullAI ? 1.2f : 0f;
        chaseRadius = 9f;

        if (fullAI)
        {
            // SeedanceLocomotion 是「骨架期巡逻演示」组件：它会每帧写 rb.position、
            // 把 velocity.x 清零、并按自己的巡逻方向播 Walk/Run。完整 AI 接管后必须整段停掉，
            // 否则短暂丢目标（HasTarget=false）它就抢回来，追击变成走走停停甚至倒退。
            SeedanceLocomotion loco = GetComponent<SeedanceLocomotion>();
            if (loco != null) loco.enabled = false;
        }
    }

    protected override void Start()
    {
        base.Start();
        if (_actor == null) _actor = GetComponent<SeedanceActor>();
        if (_actor != null)
        {
            _actor.Play(_actor.idleClip, true);
            // 武士 ActorDef 的 specialClip = "Walk"（骨架期周期演示用）。
            // Locomotion 被禁用后没人替我们压住 TickSpecial，必须显式继续外部接管，
            // 否则每 4 秒会把正在播的攻击动画抢成 Walk。
            if (fullAI) _actor.SetExternalControl(true);
        }

        // EnemyMotor.Awake() 里写死 `_rb.gravityScale = gravityScale`（默认 4），
        // 会覆盖 prefab 给飞行单位设的 0 —— 所有 Awake 跑完后的 Start 才是可靠时机。
        if (flying)
        {
            _rbFly = GetComponent<Rigidbody2D>();
            _motorFly = GetComponent<EnemyMotor>();
            if (_motorFly != null) _motorFly.gravityScale = 0f;
            if (_rbFly != null)
            {
                _rbFly.gravityScale = 0f;
                _rbFly.velocity = new Vector2(0f, hoverVy);
            }
        }
    }

    /// <summary>每帧压掉竖直速度，保证悬浮期间不会缓慢下沉。</summary>
    protected override void Update()
    {
        base.Update();
        if (flying && _rbFly != null && Mathf.Abs(_rbFly.velocity.y - hoverVy) > 0.01f)
            _rbFly.velocity = new Vector2(_rbFly.velocity.x, hoverVy);
        // 基类的 TickTimers 是 private，防反冷却只能在这里自己走
        if (_guardCdLeft > 0f) _guardCdLeft -= Time.deltaTime;
    }

    protected override void OnEnable()
    {
        base.OnEnable();
        // 组件被禁用再启用时（编辑器热重载 / 池化复用），Awake 不会再跑一次，
        // 拦截器必须在 OnEnable 重新挂上 —— 否则防反会静默失效（实测踩点）。
        if (_health == null) _health = GetComponent<EnemyHealth>();
        if (fullAI && _health != null) _health.interceptor = this;
    }

    protected override void OnDisable()
    {
        if (_health != null && ReferenceEquals(_health.interceptor, this)) _health.interceptor = null;
        base.OnDisable();
    }

    /// <summary>
    /// 武士没有 Animator，基类从 runtimeAnimatorController 读 clipLength 会空转。
    /// 改用 SeedanceActor.DurationOf() 按真实帧数 / fps 兜底，避免 16 帧的 LightC / Heavy 被逻辑截断。
    /// </summary>
    /// <summary>
    /// 每条 clip 里「刀真正挥到最低 / 突刺伸到最远」的接触帧（0 起）。
    /// 2026-11-12 用 sheet_R 逐格做低饱和高亮像素的水平延伸曲线定位，配合接触表目检：
    ///   LightA #7 / LightB #8 / LightC #9 / Heavy #10 / Tsuki #5 / ParryCounter #6。
    /// 判定时刻不能写死秒数 —— 12fps、15fps、16 帧的 clip 混在一起会错位。
    /// </summary>
    public static int ContactFrameOf(int actionId)
    {
        // 2026-11-12 16:5x 按源帧逐帧刀身轨迹重校（Tools/pipeline/_diag_facing.py）：
        // 判据 = 刀身伸到最前 / 落到目标高度的那一帧。改之前 LightA=7、LightB=8，
        // 两帧的刀都还在身后或高举（LightA f07 刀尖朝后 −225px，LightB f08 刀身高 −110px），
        // 实机表现就是「刀还没落就判定命中」。
        switch (actionId)
        {
            case A_LightA: return 5;   // f04~f06 刀身伸到最前（+226/+222/+188px）
            case A_LightB: return 9;   // f06~f09 下劈，f09 落到胸高（+132px）
            case A_LightC: return 9;   // f08~f12 下劈到腰下，f09 最低（+173px，−22 高度）
            case A_Heavy: return 10;   // f08~f11 大上段落刀，f10 最远（+218px）
            case A_Tsuki: return 5;    // f04~f07 突刺伸到最前（−266/−227px，朝画面左）
            case A_ParryCounter: return 6;  // f05~f07 横斩完全伸展（+195px）
            default: return 0;
        }
    }

    protected override void CacheClipLengths()
    {
        base.CacheClipLengths();
        if (!fullAI || _actor == null || attacks == null) return;
        for (int i = 0; i < attacks.Length; i++)
        {
            AttackSpec spec = attacks[i];
            if (spec == null) continue;
            string clip = ClipForAction(spec.actionId);
            float dur = _actor.DurationOf(clip);
            bool parry = spec.actionId == A_ParryCounter && _actor.HasClip("ParryGuard");
            // 反技是「格挡定格 + 横斩」两段视觉，整招不能短于两者之和
            if (parry) dur += parryGuardHold;
            if (dur > 0.01f) spec.clipLength = Mathf.Max(spec.clipLength, dur);

            // 命中判定对齐到接触帧：AttackRoutine 在 t=windupHold 起播动画，
            // 等 spec.windup 秒后结算 → 动画正好播到「接触帧号 / fps」。
            // 前摇星辉 eta=HitTime、玩家完美闪避窗口、命中火花都会跟着一起对齐。
            //
            // 2026-11-12 16:5x 卡肉对齐（**必须严格相等，不能取 Max**）：
            // 旧写法 Mathf.Max(windup, contact) 只在 contact 更大时才纠正，于是
            // LightA（contact 0.417s < 手填 0.58s）与 ParryCounter（0.58 < 0.68）仍按手填值结算，
            // 判定落在动画第 7 帧 —— 那一帧刀已经甩到身后了，卡肉一定格就是"砍在空处/砍向身后"。
            // 卡肉要成立，冻结的必须是**刀落在目标身上**的那一帧，所以这里按帧号硬对齐。
            int cf = ContactFrameOf(spec.actionId);
            float fps = _actor.FpsOf(clip);
            if (cf > 0 && fps > 0.01f)
            {
                // 取接触帧的**中点**（cf + 0.5）而不是帧起点：cf/fps 正好落在帧边界上，
                // TickFrames 还没翻到那一格，卡肉会定格在「刀差一格」的前一帧（实测 LightC 定在 f8）。
                // +0.5 帧 = 该帧的显示区间中点，命中稳定定格在刀落在身上的那一格。
                float contact = (cf + 0.5f) / fps;
                if (parry) contact += parryGuardHold;   // Guard 定格那段 Counter 还没起播
                spec.windup = contact;
            }
        }
    }

    protected override string ActionNameGuess(int actionId)
    {
        return fullAI ? ClipForAction(actionId) : base.ActionNameGuess(actionId);
    }

    protected override Vector2 DefaultTelegraphAnchor
    {
        get { return new Vector2(0.94f, 0.52f); }   // 刀尖：轮廓前缘、略高于腰
    }

    protected override Vector2 DefaultTelegraphScale
    {
        get { return new Vector2(1.50f, 2.00f); }
    }

    // ============================================================
    // 外观
    // ============================================================
    /// <summary>
    /// 基类每帧都可能调 ApplyPose（PatrolTick / FaceTowardsTarget），
    /// 所以必须按「真正换了 clip」去重，否则帧号每帧被重置、动画卡在第 0 帧。
    /// </summary>
    protected override void ApplyPoseRaw(int actionId, int dir)
    {
        if (_actor == null) _actor = GetComponent<SeedanceActor>();
        if (_actor == null) return;
        _actor.SetDir(dir);
        if (!fullAI) return;

        string clip = ClipForAction(actionId);
        if (clip == _smLastClip) return;
        _smLastClip = clip;

        // 连段续接 / 格挡反击：从指定帧起播，跳过开头的抬刀准备帧。
        // pending 只在 EnterAttack 里按「这一招这次到底跳不跳」写入，播完即清，不会粘住。
        int sf = 0;
        if (_pendingStartClip == clip)
        {
            sf = Mathf.Max(0, _pendingStartFrame);
            _pendingStartClip = null;
            _pendingStartFrame = 0;
        }

        // 主动反技（决策选出来的那招）：Guard 架势 hold 一拍 → 切 Counter。判定时刻由 AttackSpec.windup 对齐到切刀那一帧。
        // 格挡成功后由 ParryCounterRoutine 直接起播（_parryOwned），不能再套一层 Guard 定格。
        if (actionId == A_ParryCounter && _actor.HasClip("ParryGuard") && !_parryOwned)
        {
            if (_smParryCo != null) StopCoroutine(_smParryCo);
            _smParryCo = StartCoroutine(ParrySequence());
            return;
        }

        _actor.Play(clip, true, sf);

        // 起手挥刀风切：复用项目统一的 CombatFeedback 音效槽（运行时特效层，不进精灵帧）
        if (actionId == A_LightA || actionId == A_LightB || actionId == A_LightC ||
            actionId == A_Heavy || actionId == A_Tsuki)
            CombatFeedback.Whoosh(TipPos(1.2f, 1.05f));
    }

    private IEnumerator ParrySequence()
    {
        _actor.Play("ParryGuard", true);
        _smLastClip = "ParryGuard";
        yield return new WaitForSeconds(Mathf.Max(0.05f, parryGuardHold));
        if (_dead || _state != AiState.Attack) { _smParryCo = null; yield break; }

        _actor.Play("ParryCounter", true);
        _smLastClip = "ParryCounter";
        // 格挡火花复用现成的 HitMid 槽（不新增美术、不烧进帧）
        CombatFeedback.PlayFx("HitMid", TipPos(1.15f, 1.05f), _dir);
        _smParryCo = null;
    }

    private Vector3 TipPos(float offsetX, float offsetY)
    {
        return transform.position + new Vector3(_dir * offsetX, offsetY, 0f);
    }

    // ============================================================
    // 打击反馈：刀口命中火花（卡肉本体走 AttackSpec.hitstop → HitStop）
    // ============================================================

    /// <summary>
    /// 命中回调（覆写基类，为的是拿回结算结果）。
    ///
    /// 卡肉本身**不在这里请求**：真源是 `AttackSpec.hitstop`，由 DefaultMeleeHit 填进
    /// DamageInfo → PlayerStatusSim.TakeDamage ⑥ 统一走 `HitStop.Request`（取最长 + CameraShake）。
    /// 在这里再 Request 一次只会多出一套口径，改数值时会互相打架。
    ///
    /// 这里补的是"刀口"这一层：命中点火花 + 音效。并且只在**真打实**
    /// （Applied / Killed）时补 —— 玩家在无敌帧 / 闪避 / 时停里被判到时 TakeDamage 返回
    /// Dodged，那一下没有肉感，也就不该有刀刀入肉的火花与重卡肉。
    /// </summary>
    protected override void OnAttackHit(AttackSpec spec)
    {
        if (spec == null) return;
        DamageResult r = DefaultMeleeHit(spec);
        if (r != DamageResult.Applied && r != DamageResult.Killed) return;

        // 命中点取玩家躯干中心（而不是按自己刀尖估算）：火花才贴在被打的人身上
        Vector3 at = transform.position;
        if (_sense.Player != null)
        {
            Collider2D pc = _sense.Player.GetComponent<Collider2D>();
            at = pc != null ? (Vector3)pc.bounds.center
                            : _sense.Player.transform.position;
            at.y += 0.05f;
        }

        // 分档复用玩家侧同一套特效池：轻斩 HitLight / 中段 HitMid / 重斩·反技 HitHeavy
        int strength = spec.damage >= 16f ? 2 : (spec.damage >= 10f ? 1 : 0);
        CombatFeedback.Hit(at, _dir, strength);

        if (logBrain)
            Debug.Log("[AI] " + name + " " + spec.name + " 命中·卡肉 " +
                      spec.hitstop.ToString("0.00") + "s", this);
    }

    protected override void EnsureDefaultAttacks()
    {
        if (!fullAI) return;   // 骨架期绝不让运行时自动填招式表
        if (attacks == null || attacks.Length == 0) attacks = MakeDefaultAttacks();
    }

    /// <summary>
    /// 武士六招（数值依据 Enemy/武士/武士_动作设计.md §二，判定盒按 2026-10-22 的真实 AABB 口径）。
    /// Editor 的 NewActorSetup / EnemyAttackTuneSync 直接调它写进 prefab，改数值只需改这一处。
    /// 索引必须与 IDX_* 常量一致。
    ///
    /// **卡肉口径（2026-11-12）**：`hitstop` 是武士命中卡肉的唯一真源 —— DefaultMeleeHit 把它填进
    /// DamageInfo → PlayerStatusSim.TakeDamage ⑥ 统一走 `HitStop.Request`（全局 timeScale=0 定格
    /// + `CameraShake` 抖动 + 受击闪红）。分档按「这一刀的重量」：
    /// 轻斩 0.11~0.13 / 突刺 0.16 / 反技 0.17 / 袈裟深斩 0.20（项目上限 0.25 是跳砸）。
    /// 校验：`0.05/0.06/0.07` 是接入初期的占位值，比杂兵（0.08~0.10）还轻，实机基本感觉不到。
    /// ⚠ 改完必须跑 `Tools/敌人/11 - 同步招式参数（代码 → prefab）`，否则 prefab 里的旧值会盖掉。
    ///
    /// **windup 是派生值**：这里填的是「`(接触帧+0.5)/fps`」的当前结果（LightA 5 / LightB 9 /
    /// LightC 9 / Heavy 10 / Tsuki 5 / ParryCounter 6，ParryCounter 另含 Guard 0.18）。
    /// 运行时 `CacheClipLengths()` 仍会用 `ContactFrameOf()` + `FpsOf()` 重算一遍，
    /// 换素材 / 改 fps 会自动跟上；这里只是让 prefab 与 Inspector 里的数字不再撒谎。
    /// </summary>
    public static AttackSpec[] MakeDefaultAttacks()
    {
        return new AttackSpec[]
        {
            // 0 打面 · 浅切（S）：贴身抢招，判定窗最短
            new AttackSpec
            {
                name = "打面", actionId = A_LightA,
                windupHold = 0.08f, minRange = 0f, maxRange = 3.0f,
                windup = 0.458f, active = 0.08f, recover = 0.28f, cooldown = 0.9f,
                damage = 8f, poiseDamage = 6f, knockback = 2.2f, hitstop = 0.11f,
                hitOffsetX = 1.20f, hitWidth = 2.40f, hitHeight = 1.55f, hitOffsetY = 1.05f,
                // 连段：刀刚甩过身体（f7）就把控制权交给二段，不等 f8~f11 收刀归位
                comboLinkAt = 0.63f,
                needsToken = true, weight = 1.00f,
            },
            // 1 连 · 二段
            new AttackSpec
            {
                name = "连斩二段", actionId = A_LightB,
                windupHold = 0.06f, minRange = 0f, maxRange = 3.0f,
                windup = 0.792f, active = 0.08f, recover = 0.28f, cooldown = 1.1f,
                damage = 9f, poiseDamage = 7f, knockback = 2.4f, hitstop = 0.12f,
                hitOffsetX = 1.25f, hitWidth = 2.40f, hitHeight = 1.60f, hitOffsetY = 1.02f,
                // 起播跳过 f0~f2 的抬刀准备帧；接触到 f9，f10 才交棒（0.90 > 9.58/12）
                startFrame = 3, comboLinkAt = 0.90f,
                needsToken = true, weight = 1.05f,
            },
            // 2 连 · 三段（16 帧，前摇略长、收招留还手）
            new AttackSpec
            {
                name = "连斩三段", actionId = A_LightC,
                windupHold = 0.10f, minRange = 0f, maxRange = 3.1f,
                windup = 0.792f, active = 0.10f, recover = 0.40f, cooldown = 1.8f,
                damage = 11f, poiseDamage = 9f, knockback = 2.8f, hitstop = 0.13f,
                hitOffsetX = 1.30f, hitWidth = 2.50f, hitHeight = 1.70f, hitOffsetY = 1.00f,
                // 三段是收尾，不再往外接；f2 刀横持身前，与二段结尾刀位最接近
                startFrame = 2,
                needsToken = true, weight = 1.10f,
            },
            // 3 袈裟 · 深斩（M）：重招，红光前摇 + 明显卡肉
            new AttackSpec
            {
                name = "袈裟深斩", actionId = A_Heavy,
                windupHold = 0.18f, minRange = 0f, maxRange = 3.2f,
                windup = 0.875f, active = 0.12f, recover = 0.55f, cooldown = 3.2f,
                damage = 18f, poiseDamage = 14f, knockback = 3.2f, launch = 2.0f, hitstop = 0.20f,
                hitOffsetX = 1.35f, hitWidth = 2.60f, hitHeight = 2.00f, hitOffsetY = 1.00f,
                needsToken = true, weight = 1.20f,
            },
            // 4 双手突刺（M）：唯一位移招，前摇后一路前冲、途中每帧判定，撞到就停
            new AttackSpec
            {
                name = "突刺", actionId = A_Tsuki,
                windupHold = 0.12f, minRange = 1.6f, maxRange = 5.2f,
                windup = 0.367f, active = 0.10f, recover = 0.45f, cooldown = 4.0f,
                damage = 15f, poiseDamage = 18f, knockback = 3.0f, hitstop = 0.16f,
                hitOffsetX = 1.70f, hitWidth = 3.00f, hitHeight = 0.95f, hitOffsetY = 1.05f,
                lungeSpeed = 6.5f, gapCloseFrom = 0.2f, hitDuringLunge = true, lungeMaxTime = 0.55f,
                needsToken = true, weight = 1.15f,
            },
            // 5 反技 · 格挡 → 顺势横斩（D）：只在玩家出招时高权重选它
            new AttackSpec
            {
                name = "反技横斩", actionId = A_ParryCounter,
                windupHold = 0.06f, minRange = 0f, maxRange = 3.1f,
                windup = 0.722f, active = 0.10f, recover = 0.32f, cooldown = 3.4f,
                damage = 14f, poiseDamage = 22f, knockback = 3.4f, hitstop = 0.17f,
                hitOffsetX = 1.35f, hitWidth = 2.40f, hitHeight = 0.85f, hitOffsetY = 0.95f,
                // 防反的反击不能被玩家的轻击打断（只有重击能破），否则格挡成功也白挡
                interruptibleByHeavy = true,
                needsToken = true, weight = 1.30f,
            },
        };
    }

    // ============================================================
    // 决策（照 RaiderBrain 的评分骨架，加武士择招规矩）
    // ============================================================
    protected override EnemyIntent Decide()
    {
        if (!fullAI)
            return EnemyIntent.Of(EnemyIntentKind.Hold, 1f, "骨架接入：只朝向，不移动不出招");

        EnemySense s = _sense;
        float dist = Mathf.Abs(s.Dx);
        // 判定盒中心在身前 1.2~1.7u，站得太远时 InRange 仍可能放行（cap≈2.9u），
        // 但挥出去基本是空刀。这一段必须交给「推进 / 突刺」，不能让原地连招刷屏。
        bool outOfReliable = dist > reliableHitDist;
        float hp01 = _health != null ? _health.Hp01 : 1f;
        bool tokenFree = EnemyGroup.TokenAvailable(this);
        bool haveToken = EnemyGroup.HasToken(this);

        var list = BattleWisdom.NewList();

        // ① 读招：玩家起手时举刀格挡（防反）。挡住 → 顺势横斩；架空 → 收刀回正常决策。
        //    掷骰只在「玩家开始出招」的上升沿做一次，避免每帧 Random 让架势闪烁。
        //    条件放到 PlayerAttacking（不只前摇）：玩家轻击前摇只有 0.2s，
        //    武士刚才要是在出招/受击里跳过了 Decide，只认前摇会永远来不及架刀。
        bool startupNow = (s.PlayerStartup || s.PlayerAttacking) && s.PlayerFacingMe;
        if (startupNow && !_prevPlayerStartup) _guardRead = Random.value < guardChance;
        _prevPlayerStartup = startupNow;

        bool wantGuard = guardEnabled && !_dead && _state != AiState.Guard
                         && _guardCdLeft <= 0f && _guardRead
                         && (s.PlayerStartup || s.PlayerAttacking) && s.PlayerFacingMe
                         && dist <= guardRange;
        if (wantGuard)
            list.Add(EnemyIntent.Of(EnemyIntentKind.Guard, 1.75f, "举刀格挡（防反）"));

        // ② 读招后撤：格挡是主手段，后撤只留一点点（武士不像杂兵那样疯狂乱闪）
        float dodge = _wisdom.ScoreDodge(s, hp01, _dodgeCdLeft <= 0f && _reactionLock <= 0f);
        if (dodge > 0f)
            list.Add(EnemyIntent.Of(EnemyIntentKind.Dodge, dodge * 0.35f, "读招后退"));

        // ② 招式评分 + 武士特色权重
        for (int i = 0; i < attacks.Length; i++)
        {
            AttackSpec spec = attacks[i];
            if (spec == null) continue;
            float score = _wisdom.ScoreAttack(spec, s, CooldownLeft(i), tokenFree, hp01, _damageMul);
            if (score <= 0f) continue;

            float since = Time.time - _smLastAttackT;
            // 贴身三段连击（武士_动作设计.md §三：贴身 Men 45%）。
            // 不给这段加分的话，远距离的突刺与高 weight 的反技会一直压过轻击，三连永远出不来。
            // 打面是连段起手，必须给它单独一份基础优势；否则二/三段靠接续加分一直抢跑，
            // 结果就是「二段 → 三段 → 二段」永远没有第一段（2026-11-12 实机实测）。
            if (!outOfReliable && i == IDX_MEN) score += 0.55f;
            if (!outOfReliable && (i == IDX_MEN2 || i == IDX_MEN3)) score += 0.20f;
            // 超出可靠命中带：原地招式全部压分（突刺是唯一位移招，留着让它冲过去）
            if (outOfReliable && i != IDX_TSUKI) score -= 0.85f;
            if (i == IDX_MEN2 && _smLastAttack == IDX_MEN && since < comboChainWindow) score += 0.65f;
            if (i == IDX_MEN3 && _smLastAttack == IDX_MEN2 && since < comboChainWindow) score += 0.65f;
            if (noDoubleKesa && i == IDX_KESA && _smLastAttack == IDX_KESA) score *= 0.12f;
            // 反技是「玩家喂招」才用的破绽：没读到招时压低，别变成主力平砍；读到招才大幅优先
            if (i == IDX_PARRY) score -= 0.35f;
            if (i == IDX_PARRY && (s.PlayerStartup || s.PlayerAttacking) && dist < 2.8f) score += 0.95f;
            // 贴身不突刺：突刺的本职是中距拉近；远了反而要主动用它冲过去
            if (i == IDX_TSUKI && dist < 2.0f) score -= 0.45f;
            if (i == IDX_TSUKI && outOfReliable) score += 0.20f;
            // 抓破绽：后摇/倒地时上重招
            if (s.Vulnerability >= 0.7f && (i == IDX_KESA || i == IDX_TSUKI || i == IDX_MEN3)) score += 0.28f;

            EnemyIntent it = EnemyIntent.Of(EnemyIntentKind.Attack, score, spec.name);
            it.attackIndex = i;
            list.Add(it);
        }

        // ③ 位置意图（与掠夺者同口径）
        float approach = _wisdom.ScoreApproach(s, dist);
        // 距离超出可靠命中带时强制推进，别站着挥空（这是「行走卡住」的决策层根因）
        if (outOfReliable) approach += 0.65f;
        if (approach > 0f)
        {
            int dir = s.Dx >= 0f ? 1 : -1;
            if (dist < 1.1f && !tokenFree) dir = -dir;
            EnemyIntent it = EnemyIntent.Of(EnemyIntentKind.Approach, approach, "推进到刀够得着的距离");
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
                arrived ? "守住侧翼" : "绕到侧翼");
            it.moveDir = arrived ? 0 : dir;
            it.speedScale = 0.85f;
            list.Add(it);
        }

        list.Add(EnemyIntent.Of(EnemyIntentKind.Hold, _wisdom.ScoreHold(s, hp01), "保持距离等冷却"));

        bool pressured = s.PlayerAttacking && s.PlayerFacingMe && dist < 3.0f;
        float retreat = _wisdom.ScoreRetreat(s, hp01, pressured);
        if (retreat > 0f)
        {
            EnemyIntent it = EnemyIntent.Of(EnemyIntentKind.Retreat, retreat, "脱离接触");
            it.speedScale = 0.9f;
            list.Add(it);
        }

        EnemyIntent best = _wisdom.PickBest(list, EnemyIntent.Of(EnemyIntentKind.Hold, 0f, "观望"));
        if (logBrain)
            Debug.Log("[武士] " + best + "  hp=" + hp01.ToString("0.00") + " dist=" + dist.ToString("0.0"), this);
        return best;
    }

    // ============================================================
    // 三段连击：跳过抬刀准备帧，刀不收回腰前
    // ============================================================
    /// <summary>
    /// 连段接续点 = 起手定格的时长 + clip 长度的 comboLinkAt。
    /// 按 clip 真实时长算，12 帧 / 16 帧混在一起也不会把接触帧切掉。
    /// </summary>
    protected override float ComboLinkTime(AttackSpec spec)
    {
        if (!fullAI || spec == null || spec.comboLinkAt <= 0.01f) return -1f;
        if (_comboNext < 0) return -1f;
        float clip = _actor != null ? _actor.DurationOf(ClipForAction(spec.actionId)) : 0f;
        if (clip <= 0.01f) return -1f;
        // 时间轴从 AttackRoutine 开始算：起手定格 hold 不因跳帧而减少，动画部分才少播 skip 秒。
        // 不减 skip 会在连段续接的那一段算出「超过总时长」的接续点，永远不会触发（实测踩点）。
        float link = Mathf.Max(0f, spec.windupHold) + clip * spec.comboLinkAt
                     - Mathf.Max(0f, spec.runtimeSkipTime);
        return Mathf.Max(0f, link);
    }

    protected override int ComboFollowUp(AttackSpec spec)
    {
        int next = _comboNext;
        _comboNext = -1;
        if (next < 0 || attacks == null || next >= attacks.Length || attacks[next] == null) return -1;
        if (CooldownLeft(next) > 0f) return -1;
        _chainNext = true;     // 下一招是连段续接 → EnterAttack 会应用它的 startFrame
        return next;
    }

    protected override void EnterAttack(int index, string reason)
    {
        if (!fullAI || attacks == null || index < 0 || index >= attacks.Length || attacks[index] == null)
        {
            base.EnterAttack(index, reason);
            return;
        }

        AttackSpec spec = attacks[index];
        string clip = ClipForAction(spec.actionId);

        // ① 起播帧：只有连段续接才跳开头准备帧。
        //    独立出招必须从 f0 播 —— 否则玩家看到的是「刀凭空从半空开始挥」，反而更怪。
        int sf = _chainNext ? Mathf.Max(0, spec.startFrame) : 0;
        _chainNext = false;
        float fps = _actor != null ? _actor.FpsOf(clip) : 0f;

        _pendingStartClip = clip;
        _pendingStartFrame = sf;
        // ② 少播了 sf 帧 → HitTime / TotalTime 自动提前（见 AttackSpec.runtimeSkipTime）
        spec.runtimeSkipTime = (sf > 0 && fps > 0.01f) ? sf / fps : 0f;

        base.EnterAttack(index, reason);

        if (!IsCommitted || _currentAttack != spec)
        {
            // 令牌没抢到 / 被状态顶掉：把这一招的临时改动收干净，别污染下一次出招
            _pendingStartClip = null;
            _pendingStartFrame = 0;
            spec.runtimeSkipTime = 0f;
            _comboNext = -1;
            return;
        }

        _smLastAttack = index;
        _smLastAttackT = Time.time;

        // ③ 连段计划：打面起手 → 二段；二段 → 三段。二三段不再往后接。
        _comboNext = -1;
        if (index == IDX_MEN && Random.value < combo2Chance && CooldownLeft(IDX_MEN2) <= 0f)
            _comboNext = IDX_MEN2;
        else if (index == IDX_MEN2 && Random.value < combo3Chance && CooldownLeft(IDX_MEN3) <= 0f)
            _comboNext = IDX_MEN3;
    }

    protected override void EndAttack()
    {
        _pendingStartClip = null;
        _pendingStartFrame = 0;
        if (_currentAttack != null) _currentAttack.runtimeSkipTime = 0f;
        _parryOwned = false;
        base.EndAttack();
    }

    /// <summary>
    /// 轻重击的**视觉分档**（前摇星辉：重击红 / 轻击蓝）。
    ///
    /// 基类按 `damage >= heavyTelegraphDamage(22)` 判，而武士六招伤害只有 8~18，
    /// 结果六招全是蓝光 —— 突刺和连斩三段这种明显"重"的招，实机看着跟打面一模一样。
    /// 这里改成按**招式语义**显式点名，不再用伤害数值反推（数值会随平衡调整漂移）。
    ///
    ///   轻（蓝）：打面 LightA、连斩二段 LightB
    ///   重（红）：连斩三段 LightC、袈裟深斩 Heavy、突刺 Tsuki、反技横斩 ParryCounter
    /// </summary>
    protected override bool IsHeavyAttack(AttackSpec spec)
    {
        if (spec == null) return false;
        // 腾空/击飞类不论哪个角色都算重（与基类规则保持一致）
        if (spec.launch >= 4f || spec.damage >= heavyTelegraphDamage) return true;

        switch (spec.actionId)
        {
            case A_LightC:        // 连斩三段：整套连招的收尾重斩
            case A_Heavy:         // 袈裟深斩
            case A_Tsuki:         // 突刺
            case A_ParryCounter:  // 防反后的横斩
                return true;
            default:
                return false;
        }
    }

    protected override void HandleDamaged(DamageInfo info, float hp01)
    {
        // 挨打就收势：架势只在「玩家出招 → 我架刀」这段有效，被绕后/破防打断后不能继续吃格挡
        _guardActive = false;
        _guardParried = true;
        _pendingStartClip = null;
        _pendingStartFrame = 0;
        _parryOwned = false;
        if (_currentAttack != null) _currentAttack.runtimeSkipTime = 0f;
        base.HandleDamaged(info, hp01);
    }

    // ============================================================
    // 防反：举刀格挡 → 挡住就顺势横斩
    // ============================================================
    protected override void Execute(EnemyIntent intent)
    {
        if (intent.kind == EnemyIntentKind.Guard)
        {
            EnterGuard(intent.reason);
            return;
        }
        base.Execute(intent);
    }

    private void EnterGuard(string reason)
    {
        if (!guardEnabled || _dead || _state == AiState.Guard) return;
        if (_guardCdLeft > 0f) return;
        // 已经在出招 / 受击 / 破防 / 闪避 / 强化中：不能凭空切成架势（会把正在播的动作掐断）
        if (_state == AiState.Attack || _state == AiState.Hurt || _state == AiState.Stagger ||
            _state == AiState.Dodge || _state == AiState.Buff) return;
        if (_actor == null || !_actor.HasClip("ParryGuard")) return;
        CancelActRoutine();
        _actCo = StartCoroutine(GuardRoutine());
        if (logBrain) Debug.Log("[武士] 架刀格挡（" + reason + "）", this);
    }

    /// <summary>
    /// 格挡架势：动画**定格**在 ParryGuard 的举刀格挡帧上，最多架 guardHoldTime 秒。
    /// 期间玩家攻击命中 → InterceptDamage 把伤害挡掉并转 ParryCounterRoutine；
    /// 没人上钩 → 收刀回 Idle，下一帧正常决策接着出招。
    /// </summary>
    private IEnumerator GuardRoutine()
    {
        _state = AiState.Guard;
        _stateTimer = 0f;
        _guardActive = true;
        _guardParried = false;
        _motor.StopX();

        if (!_sense.HasTarget)
        {
            _guardActive = false;
            _state = AiState.Idle;
            yield break;
        }

        _dir = _sense.Dx >= 0f ? 1 : -1;
        _actor.SetDir(_dir);
        // 定格：Finished=true 后 TickFrames 直接返回，帧号不再推进
        _actor.HoldFrame("ParryGuard", guardHoldFrame);
        _smLastClip = "ParryGuard";
        // 起势提示：刀身亮一下（复用现成特效槽，不新增美术、不进精灵帧）
        CombatFeedback.PlayFx("HitLight", TipPos(0.95f, 1.10f), _dir);

        float hold = Mathf.Max(0.3f, guardHoldTime);
        float t = 0f;
        while (t < hold && !_guardParried)
        {
            if (_dead) { _guardActive = false; yield break; }
            if (_state != AiState.Guard) { _guardActive = false; yield break; }

            // 玩家绕到背后 / 跑出交战距离：举着没意义，收势
            if (!_sense.HasTarget || _sense.Dist > guardRange + 1.4f) break;

            int want = _sense.Dx >= 0f ? 1 : -1;
            if (want != _dir) { _dir = want; _actor.SetDir(_dir); }

            t += Time.deltaTime;
            yield return null;
        }

        _guardActive = false;
        if (_guardParried) yield break;                        // 挡到了，反击协程已接管
        if (_dead || _state != AiState.Guard) yield break;

        _guardCdLeft = guardCooldown;
        _state = AiState.Idle;
        _stateTimer = 0.05f;
        ApplyPose(ActionIdle, _dir);
        if (logBrain) Debug.Log("[武士] 空架 " + hold.ToString("0.00") + "s 没人上钩 → 收刀", this);
    }

    /// <summary>
    /// 伤害前置拦截（IDamageInterceptor）：格挡只在「正面、近战、架势中」生效。
    /// 背后偷袭 / 陷阱 / 远程照常吃伤害 —— 否则等于开了无敌。
    /// </summary>
    public DamageResult? InterceptDamage(DamageInfo info)
    {
        if (!fullAI || !guardEnabled) return null;
        if (_state != AiState.Guard || !_guardActive || _guardParried) return null;
        if (info.damage <= 0f) return null;

        if (info.source != null)
        {
            float sx = info.source.transform.position.x - transform.position.x;
            if (Mathf.Abs(sx) > 0.2f && Mathf.Sign(sx) != _dir) return null;   // 背后来的不挡
        }

        TriggerParryCounter();
        return DamageResult.Blocked;
    }

    private void TriggerParryCounter()
    {
        _guardParried = true;
        _guardActive = false;
        _guardCdLeft = guardCooldown;
        StatParries++;

        // 正在跑的是 GuardRoutine：先摘掉引用再停，否则会把马上要起的新协程一起带走
        if (_actCo != null) { StopCoroutine(_actCo); _actCo = null; }
        _actCo = StartCoroutine(ParryCounterRoutine());
    }

    /// <summary>
    /// 格挡成功后的顺势横斩。
    ///
    /// 不走 AttackRoutine：那一套是「站定 → 抬手 → 命中 → 后摇」，而这里的抬刀动作
    /// 已经由格挡架势完成了，再套一层就会看到「格挡 → 又举一次刀 → 才砍」。
    /// 这里只保留命中结算（OnAttackHit：判定盒 / 火花 / 卡肉全走既有管线）。
    /// </summary>
    private IEnumerator ParryCounterRoutine()
    {
        if (attacks == null || IDX_PARRY >= attacks.Length || attacks[IDX_PARRY] == null) yield break;
        AttackSpec spec = attacks[IDX_PARRY];

        _state = AiState.Attack;
        _stateTimer = 0f;
        _currentAttack = spec;
        _currentAttackIndex = IDX_PARRY;
        if (_cd != null && IDX_PARRY < _cd.Length) _cd[IDX_PARRY] = spec.cooldown;

        _motor.StopX();
        if (_sense.HasTarget) _dir = _sense.Dx >= 0f ? 1 : -1;

        int sf = Mathf.Max(0, parryStartFrame);
        if (_actor != null) sf = Mathf.Min(sf, Mathf.Max(0, _actor.FrameCountOf("ParryCounter") - 1));
        float fps = _actor != null ? _actor.FpsOf("ParryCounter") : 0f;

        _parryOwned = true;
        _pendingStartClip = "ParryCounter";
        _pendingStartFrame = sf;
        spec.runtimeSkipTime = 0f;      // 反击自己算时序，不借用 AttackRoutine 的跳帧扣时
        ApplyPose(A_ParryCounter, _dir);

        // 格挡成功反馈：刀口火花 + 短促定格（和命中卡肉共用 HitStop，不会互相打架）
        Vector3 at = TipPos(0.95f, 1.05f);
        CombatFeedback.PlayFx("HitMid", at, _dir);
        CombatFeedback.PlaySfx("HitMid", at);
        HitStop.Request(parryHitstop);
        if (logBrain) Debug.Log("[武士] 格挡成功 → 反击起播 f" + sf + "（" + parryHitstop.ToString("0.00") + "s 定格）", this);

        // 接触时刻按「接触帧 - 起播帧」算：12fps 下 f6 起播 f3 → 0.29s
        int cf = ContactFrameOf(A_ParryCounter);
        float hitAt = fps > 0.01f ? Mathf.Max(0.05f, (cf + 0.5f - sf) / fps) : 0.3f;

        float t = 0f;
        while (t < hitAt)
        {
            if (_dead || _state != AiState.Attack) { _parryOwned = false; yield break; }
            t += Time.deltaTime;
            yield return null;
        }

        OnAttackHit(spec);

        float clipLen = _actor != null ? _actor.DurationOf("ParryCounter") : 0f;
        float skip = fps > 0.01f ? sf / fps : 0f;
        float total = Mathf.Max(clipLen - skip, t + spec.active + spec.recover);
        while (t < total)
        {
            if (_dead || _state != AiState.Attack) { _parryOwned = false; yield break; }
            t += Time.deltaTime;
            yield return null;
        }

        EndAttack();
    }

    /// <summary>
    /// 脱战时交回基类巡逻。骨架期靠 SeedanceLocomotion 做左右往返，完整 AI 期间那个组件
    /// 已被禁用（见 Awake），再空转 PatrolTick 会让武士站着一动不动 —— 看起来就是「行走卡住」。
    /// 基类会按 patrolHalfRange 折返、按 walkSpeed 走并播 Walk clip。
    /// </summary>
    protected override void PatrolTick()
    {
        base.PatrolTick();
    }
}
