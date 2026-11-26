using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 轻攻击三段连击（J 键）：上挑 L1 → 下劈 L2 → 横斩 L3。
/// 策划依据：Docs/轻攻击三段连击策划参考.md
///
/// 按键规则：
///   J 按 1 次 → 只出 L1；按 2 次 → L1→L2；按 3 次 → L1→L2→L3；第 4 次不再接段。
///   只有落在「取消窗口」内的 J 才算有效输入，窗口外按 J 被忽略（需等收招结束）。
///
/// 时间轴（逻辑帧 60fps，与 Clip 关键帧一一对应）：
///   L1 上挑  前摇 12f / 判定 4f / 后摇 30f = 46f = 0.767s   取消点 16f
///   L2 下劈  前摇 16f / 判定 5f / 后摇 30f = 51f = 0.850s   取消点 21f
///   L3 横斩  前摇 10f / 判定 6f / 后摇 26f = 42f = 0.700s   取消点 16f（终结技，不再接段）
///
/// Animator 约定（Hero.controller，由 Tools/轻攻击 菜单生成）：
///   Trigger  TriggerLight1 / TriggerLight2 / TriggerLight3
///   Int      Dir（1 右 / -1 左）
///   State    Light1..Light3 × Right/Left
///
/// 与 PlayerController 的协作（本脚本只读它的朝向、写它的两个公开锁位）：
///   pc.externalActionLock —— 吞掉移动/跳跃输入
///   pc.movementOverride / pc.overrideVelocityX —— 判定段前冲位移接管
/// </summary>
[RequireComponent(typeof(Animator))]
public class LightAttackCombo : MonoBehaviour
{
    [System.Serializable]
    public class Step
    {
        public string name;

        [Header("时间轴（秒）")]
        [Tooltip("前摇：按键到判定生效")]
        public float startup = 0.2f;
        [Tooltip("判定：命中盒开启时长")]
        public float active = 0.067f;
        [Tooltip("后摇：判定结束到可自由行动")]
        public float recovery = 0.5f;
        [Tooltip("取消窗口：开（一般=判定首帧）")]
        public float cancelOpen = 0.2f;
        [Tooltip("取消窗口：关（过此时间再按 J 不再接段）")]
        public float cancelClose = 0.567f;

        [Header("数值")]
        public int damage = 8;
        public int poiseDamage = 5;
        [Tooltip("耐力消耗（策划 §4.2：8 / 9 / 12）")]
        public float staminaCost = 8f;
        [Tooltip("命中卡肉（秒），0=不卡。基准 1/10 秒，终结技更重")]
        public float hitstop = 0.10f;
        [Tooltip("重击：敌人收到后播更长的受击硬直 + 更大击退（三段连击只给第三段勾）")]
        public bool heavy = false;
        [Tooltip("判定段内向前推进的距离（世界单位）")]
        public float lunge = 0.2f;
        [Tooltip("敌人水平击退初速（u/s）")]
        public float knockback = 0.4f;
        [Tooltip("敌人垂直击飞初速（u/s），0=不浮空")]
        public float launch = 0f;

        [Header("判定盒（相对角色原点；脚底约在 y=-1.02）")]
        public Vector2 hitboxCenter = new Vector2(0.85f, 0.3f);
        public Vector2 hitboxSize = new Vector2(1.6f, 1.9f);

        public float Total { get { return startup + active + recovery; } }
        public float CancelPoint { get { return startup + active; } }
    }

    [Header("输入")]
    public KeyCode attackKey = KeyCode.J;

    [Header("命中")]
    [Tooltip("敌人图层（默认全部，脚本内再按 PenguinNPCAI 组件过滤）")]
    public LayerMask enemyMask = ~0;
    [Tooltip("重击（三段终结段）的击退倍率：敌人进 Hurt 后不写速度，这段初速会真把它推出去")]
    public float heavyKnockbackMul = 2.2f;
    [Tooltip("命中顿帧总开关（用 Time.timeScale 冻结全场）")]
    public bool enableHitstop = true;

    [Header("空中攻击（M 档：专用 AirSlash 斜下斩 / S 档降级）")]
    [Tooltip("开 = 空中起手播 AirSlash_Right/Left 专用动画并用下面的 airSlash 数值；\n关 = 退回 S 档，复用地面 L1 帧与 steps[0] 数值")]
    public bool useAirSlash = true;
    [Tooltip("每次滞空只允许一次轻攻击，落地自动重置（防止空中无限连段）")]
    public bool limitOneAirAttackPerJump = true;
    [Tooltip("空中攻击判定盒额外下移（世界单位，乘角色缩放）：打身下/斜下方的敌人")]
    public float airHitboxDropY = 0.35f;
    [Tooltip("空中攻击判定盒额外增高（世界单位，乘角色缩放）")]
    public float airHitboxExtraH = 0.30f;
    [Tooltip("空中斩独立数值：35 逻辑帧 = 0.583s，与 AirSlash_*.anim 时长对齐。\n判定盒基准写 0.10，叠加 airHitboxDropY 后落在 -0.25，打身下而不是平挥")]
    public Step airSlash = new Step {
        name = "空中斜下斩",
        startup = 0.167f, active = 0.083f, recovery = 0.333f,
        cancelOpen = 0.167f, cancelClose = 0.250f,
        damage = 12, poiseDamage = 8, staminaCost = 9f, hitstop = 0.12f,
        lunge = 0f, knockback = 0.8f, launch = 0f,
        hitboxCenter = new Vector2(0.75f, 0.10f), hitboxSize = new Vector2(1.50f, 1.50f),
    };

    [Header("D 档：完整空战")]
    [Tooltip("开 = 空中斩取消窗口内再按 J 可接第二刀「空中横扫」AirSlash2；关 = 退回 M 档单刀")]
    public bool enableAirCombo = true;
    [Tooltip("二段跳刷新空中起手次数：每段跳跃各一次，才能打出「空中斩 → 二段跳 → 再斩」")]
    public bool refreshAirAttackOnAirJump = true;
    [Tooltip("空中横扫独立数值：31 逻辑帧 = 0.517s，与 AirSlash2_*.anim 时长对齐。\n判定盒略抬高，打同高度 / 斜上方的飞行单位")]
    public Step airSlash2 = new Step {
        name = "空中横扫",
        startup = 0.133f, active = 0.083f, recovery = 0.300f,
        cancelOpen = 0.133f, cancelClose = 0.216f,
        damage = 15, poiseDamage = 12, staminaCost = 10f, hitstop = 0.14f,
        lunge = 0f, knockback = 1.6f, launch = 0f,
        hitboxCenter = new Vector2(1.05f, 0.45f), hitboxSize = new Vector2(2.10f, 1.80f),
    };
    [Tooltip("空中横扫判定盒额外上抬（世界单位，乘角色缩放）：扫同高度 / 斜上方的飞行单位")]
    public float airComboHitboxUpY = 0.25f;
    [Tooltip("空中横扫判定盒额外增高（世界单位，乘角色缩放）")]
    public float airComboHitboxExtraH = 0.40f;

    [Header("调试")]
    public bool showHud = true;
    public bool drawGizmos = true;
    public bool logEvents = true;
    [Tooltip("自动连打：无需手按 J，自动在每段取消窗口内补按，循环演示整条三段连击")]
    public bool debugAutoPlay = false;

    [Header("三段数值（与策划文档第 3 节一致）")]
    public Step[] steps = new Step[]
    {
        // L1 上挑：快、轻、不浮空（浮空会让 L2 下劈打空）
        new Step {
            name = "上挑",
            startup = 0.200f, active = 0.067f, recovery = 0.500f,
            cancelOpen = 0.200f, cancelClose = 0.567f,
            damage = 8, poiseDamage = 5, staminaCost = 8f, hitstop = 0.10f,
            lunge = 0.20f, knockback = 0.4f, launch = 0f,
            hitboxCenter = new Vector2(0.85f, 0.30f), hitboxSize = new Vector2(1.60f, 1.90f),
        },
        // L2 下劈：举剑过顶，判定更长，落点冲击
        new Step {
            name = "下劈",
            startup = 0.267f, active = 0.083f, recovery = 0.500f,
            cancelOpen = 0.267f, cancelClose = 0.650f,
            damage = 10, poiseDamage = 7, staminaCost = 9f, hitstop = 0.10f,
            lunge = 0.35f, knockback = 0.9f, launch = 0f,
            hitboxCenter = new Vector2(0.80f, 0.10f), hitboxSize = new Vector2(1.50f, 2.20f),
        },
        // L3 横斩：终结技，顿帧最重 + 击飞，后摇不可被攻击取消
        new Step {
            name = "横斩",
            startup = 0.167f, active = 0.100f, recovery = 0.433f,
            cancelOpen = 0.167f, cancelClose = 0.500f,
            damage = 18, poiseDamage = 20, staminaCost = 12f, hitstop = 0.16f,
            heavy = true,     // 三段连击的终结段 → 触发敌人的重击击退表现
            lunge = 0.60f, knockback = 3.2f, launch = 4.0f,
            hitboxCenter = new Vector2(1.30f, 0.10f), hitboxSize = new Vector2(2.60f, 0.90f),
        },
    };

    // ---- Animator ----
    private static readonly int DirHash = Animator.StringToHash("Dir");
    private static readonly int IsWalkHash = Animator.StringToHash("IsWalk");
    private static readonly int IsMoveHash = Animator.StringToHash("IsMove");
    private static readonly int[] TriggerHashes =
    {
        Animator.StringToHash("TriggerLight1"),
        Animator.StringToHash("TriggerLight2"),
        Animator.StringToHash("TriggerLight3"),
    };
    // M 档空中斩独立 Trigger：和三段连击分开，避免空中起手误触发地面 L1
    private static readonly int AirSlashTriggerHash = Animator.StringToHash("TriggerAirSlash");
    // D 档空中二连斩第二刀
    private static readonly int AirSlash2TriggerHash = Animator.StringToHash("TriggerAirSlash2");
    // 二段跳会发 TriggerJump；Jump_* 状态不能自转换时它会一直挂着，必须显式清
    private static readonly int TriggerJumpHash = Animator.StringToHash("TriggerJump");
    // 允许起手的状态（其余状态 = 正在做别的动作，不吞输入）
    private static readonly int[] NeutralStates =
    {
        Animator.StringToHash("Idle_Right"),       Animator.StringToHash("Idle_Left"),
        Animator.StringToHash("Idle_Relax_Right"), Animator.StringToHash("Idle_Relax_Left"),
        Animator.StringToHash("Walk_Right"),       Animator.StringToHash("Walk_Left"),
        Animator.StringToHash("Run_Right"),        Animator.StringToHash("Run_Left"),
        Animator.StringToHash("Jump_Right"),       Animator.StringToHash("Jump_Left"),
        // 下落段 PlayerController 会强制 PlayAir("Fall_*")，不列进来等于滞空大半时间按 J 无反应
        Animator.StringToHash("Fall_Right"),       Animator.StringToHash("Fall_Left"),
    };
    // 连段进行中的状态（用于检测被受击/闪避打断）
    private static readonly int[] LightStates =
    {
        Animator.StringToHash("Light1_Right"), Animator.StringToHash("Light1_Left"),
        Animator.StringToHash("Light2_Right"), Animator.StringToHash("Light2_Left"),
        Animator.StringToHash("Light3_Right"), Animator.StringToHash("Light3_Left"),
        Animator.StringToHash("AirSlash_Right"), Animator.StringToHash("AirSlash_Left"),
        Animator.StringToHash("AirSlash2_Right"), Animator.StringToHash("AirSlash2_Left"),
    };

    // ---- 内部状态 ----
    private Animator _anim;
    private PlayerController _pc;
    private PlayerStamina _stamina;
    private PlayerStatusSim _status;      // 攻击力减益（悲伤 debuff）从这里读

    private bool _running;      // 连段进行中
    private int _step;          // 当前段（0基）
    private float _t;           // 当前段已过时间
    private bool _buffered;     // 窗口内按下，等待切段
    private bool _entered;      // 已真正切进 Light 状态（防起手帧误判为"被打断"）
    private int _enterWaitFrames; // 起手后等待 AnyState 转换的帧数（掉帧时别用时间误判）
    private int _dir = 1;       // 本次攻击朝向
    private float _autoRestTimer;                              // 自动演示的起手间隔
    private readonly HashSet<Collider2D> _hitThisStep = new HashSet<Collider2D>();

    // ---- 空中攻击（S 档）----
    private bool _airAttackUsed;   // 本次滞空是否已出过一次；落地清零
    private bool _airStep;         // 当前这一段是不是空中起手（决定禁连段 / 禁前冲 / 判定盒下移）

    /// <summary>当前段（0基，-1=未出招）</summary>
    public int CurrentStep { get { return _running ? _step : -1; } }
    public bool IsAttacking { get { return _running; } }

    /// <summary>
    /// 当前这一段的数值：空中起手且开了 M 档 → 用 airSlash / airSlash2 两段表，
    /// 否则用地面三段表。所有读数值的地方（时间轴、耐力、判定盒、HUD、AI 读招）
    /// 都必须走这里，否则会出现「动画是 0.583s、逻辑却按 0.767s 收招」的错拍。
    /// </summary>
    private Step CurStep
    {
        get
        {
            if (_step < 0) return steps[0];
            if (_airStep && useAirSlash) return AirStepAt(_step);
            return _step < steps.Length ? steps[_step] : steps[0];
        }
    }

    private bool InAirSlashTable { get { return _airStep && useAirSlash; } }
    private int CurStepCount { get { return InAirSlashTable ? (enableAirCombo ? 2 : 1) : steps.Length; } }
    private Step AirStepAt(int i) { return (enableAirCombo && i == 1) ? airSlash2 : airSlash; }
    private Step NextStep()
    {
        if (_step + 1 >= CurStepCount) return CurStep;
        return InAirSlashTable ? AirStepAt(_step + 1) : steps[_step + 1];
    }

    // ---- 敌人 AI 的"读招"接口：判断玩家在起手 / 判定 / 后摇 ----
    // 三个判断都基于 CurStep 的时间轴（空中会切到 airSlash），和命中逻辑用的是同一份数据，
    // 所以AI看到的"后摇了"和实际能被打到的时间点永远一致。

    /// <summary>前摇中：最危险的时刻，也是敌人闪避的触发点</summary>
    public bool IsInStartup
    {
        get { return _running && _t < CurStep.startup; }
    }

    /// <summary>判定段中</summary>
    public bool IsInActive
    {
        get
        {
            if (!_running) return false;
            var s = CurStep;
            return _t >= s.startup && _t < s.startup + s.active;
        }
    }

    /// <summary>后摇中：破绽窗口</summary>
    public bool IsInRecovery
    {
        get
        {
            if (!_running) return false;
            var s = CurStep;
            return _t >= s.startup + s.active;
        }
    }

    /// <summary>当前段进度 0~1（调试 / 评分用）</summary>
    public float StepProgress01
    {
        get
        {
            if (!_running) return 0f;
            float total = Mathf.Max(0.01f, CurStep.Total);
            return Mathf.Clamp01(_t / total);
        }
    }

    void Awake()
    {
        _anim = GetComponent<Animator>();
        _pc = GetComponent<PlayerController>();
        _stamina = GetComponent<PlayerStamina>();
        _status = GetComponent<PlayerStatusSim>();
    }

    void OnDisable()
    {
        // 顿帧现在是全局服务管的，这里只收招，不再自己动 timeScale
        // （否则会跟其它组件的冻结互相踩）
        EndCombo();
    }

    void Update()
    {
        // 顿帧期间 Time.deltaTime=0，_t 自然不推进，无需特判
        bool pressed = Input.GetKeyDown(attackKey);
        // 落地即归还本次滞空的攻击次数（_pc 缺失时按地面处理，兼容纯动画预览场景）
        bool grounded = _pc == null || _pc.IsGrounded;
        if (grounded) _airAttackUsed = false;

        // 催眠（臭企鹅）：失控期间不能起手，正在进行的连段立刻收招。
        // 之前这里只看 hurtLockTimer，而催眠走的是同一把锁的「续写」而不是受击，
        // 会出现「被控住却还在挥刀」，所以这里按 IsActionLocked（死亡 ∨ 催眠）直接拦。
        if (_status != null && _status.IsActionLocked)
        {
            pressed = false;
            _buffered = false;
            if (_running) EndCombo();
            return;
        }

        if (!_running)
        {
            // 自动演示：空闲 0.5s 后自动起手
            if (debugAutoPlay)
            {
                _autoRestTimer += Time.deltaTime;
                if (_autoRestTimer >= 0.5f && CanStart())
                {
                    _autoRestTimer = 0f;
                    StartStep(0);
                }
            }
            else if (pressed && CanStart() && AirAttackAllowed(grounded))
            {
                _airStep = !grounded;
                if (_airStep) _airAttackUsed = true;
                StartStep(0);
            }
            return;
        }

        // 死亡：立刻终止连段并交还输入锁（否则 externalActionLock 会把死亡锁顶掉）
        if (_pc != null && _pc.deadLock) { EndCombo(); return; }

        var s = CurStep;
        _t += Time.deltaTime;

        // 自动演示：在每段取消窗口内补一次按键，等价于玩家在窗口内按 J
        if (debugAutoPlay && !_buffered && _step < CurStepCount - 1
            && _t >= s.cancelOpen + 0.02f && _t <= s.cancelClose)
            pressed = true;

        // ---- 是否真的切进了 Light 状态（AnyState 转换有 1 帧延迟）----
        bool inLight = InLightState();
        if (!_entered)
        {
            if (inLight) _entered = true;
            else
            {
                // 防呆退出：必须同时满足「时间够久」+「帧数够多」。
                // 批处理 / 掉帧时一帧 deltaTime 可能 0.05s+，单看 0.25s 会在
                // AnyState 转换还没被 Animator 评估之前就把连段收掉（2026-11-13 实测）。
                _enterWaitFrames++;
                if (_t > 0.25f && _enterWaitFrames > 3) { EndCombo(); return; }
            }
        }
        else if (!inLight)
        {
            EndCombo();                                    // 被受击/闪避/跳跃打断
            return;
        }

        // ---- 判定段：开命中盒 ----
        if (_t >= s.startup && _t < s.CancelPoint)
            DoHitCheck(s);
        else if (_t >= s.startup + s.active)
            EndLunge();

        // ---- 判定段：前冲位移（ease-out：起手快、收尾刹车）----
        // 空中不接管水平速度：movementOverride 会把滞空惯性直接覆盖掉（FixedUpdate:709）
        if (_t >= s.startup && _t < s.CancelPoint && !_airStep && _pc != null)
        {
            float p = Mathf.Clamp01((_t - s.startup) / Mathf.Max(0.0001f, s.active));
            float v = s.lunge / Mathf.Max(0.0001f, s.active) * 2f * (1f - p); // ∫v dt = lunge
            _pc.movementOverride = true;
            _pc.overrideVelocityX = _dir * v;
        }

        // ---- 窗口内按键 → 缓冲 ----
        // D 档：空中斩用 airSteps 表接第二刀（AirSlash2 专用动画）；
        // S 档关了 useAirSlash 时仍不接段，避免「空中原地连挥三刀」。
        bool chainable = !_airStep || useAirSlash;
        if (pressed && chainable && _t >= s.cancelOpen && _t <= s.cancelClose)
        {
            if (_step < CurStepCount - 1)
            {
                // 耐力不足就不缓冲：避免"按了却没出下一段"的错觉（策划 §4.5）
                if (_stamina == null || _stamina.CanSpend(NextStep().staminaCost))
                {
                    _buffered = true;
                    if (logEvents) Debug.Log("[轻攻击] 缓冲第 " + (_step + 2) + " 段（t=" + _t.ToString("0.000") + "s）");
                }
            }
        }

        // ---- 到取消点且有缓冲 → 切段（这就是"最短串联"的实现点）----
        if (_buffered && _t >= s.CancelPoint)
        {
            _buffered = false;
            StartStep(_step + 1);
            return;
        }

        // ---- 收招结束 ----
        if (_t >= s.Total) EndCombo();
    }

    // ============================================================
    // 起手 / 切段 / 收招
    // ============================================================
    private bool CanStart()
    {
        if (_anim.GetBool("IsDead")) return false;
        if (_pc != null && (_pc.deadLock || _pc.hurtLockTimer > 0f)) return false;
        var st = _anim.GetCurrentAnimatorStateInfo(0);
        for (int i = 0; i < NeutralStates.Length; i++)
            if (st.shortNameHash == NeutralStates[i]) return true;
        return false;
    }

    /// <summary>一次滞空只允许起手一次；地面不受限。</summary>
    private bool AirAttackAllowed(bool grounded)
    {
        return grounded || !limitOneAirAttackPerJump || !_airAttackUsed;
    }

    /// <summary>
    /// 实机验收入口：绕过 Input.GetKeyDown 直接起手（Editor 自动化脚本用，正常游戏不调）。
    /// 返回 true 表示真的进了 StartStep，false 表示被白名单 / 次数限制拦下。
    /// </summary>
    public bool DebugStartAttack()
    {
        if (_running || !CanStart()) return false;
        bool grounded = _pc == null || _pc.IsGrounded;
        if (!AirAttackAllowed(grounded)) return false;
        _airStep = !grounded;
        if (_airStep) _airAttackUsed = true;
        StartStep(0);
        return _running;   // StartStep 可能因耐力不足没真正起手，别再报假成功
    }

    /// <summary>本次滞空是否已用掉空中攻击（实机验收读它）。</summary>
    public bool AirAttackUsed { get { return _airAttackUsed; } }
    /// <summary>当前段是否为空中起手（实机验收读它）。</summary>
    public bool IsAirStep { get { return _airStep; } }

    /// <summary>
    /// 实机验收入口：只查询「当前滞空是否还有空中攻击次数」，不受连段是否正在进行干扰。
    /// 冒烟测试用它验证次数锁，避免受「攻击还没收招」和「落地太快」两个时序因素影响。
    /// </summary>
    public bool DebugAirSlotAvailable()
    {
        return AirAttackAllowed(false);
    }

    /// <summary>实机验收入口：直接归还本跳段的空中起手次数（Editor 自动化脚本用）。</summary>
    public void DebugResetAirSlot() { _airAttackUsed = false; }

    /// <summary>
    /// 实机验收入口：单独起手第二刀（用来独立验收 AirSlash2 的动画与判定盒，
    /// 不依赖第一刀接段）。正常游戏不会调。
    /// </summary>
    public bool DebugStartAirSlash2()
    {
        if (_running || !CanStart() || !useAirSlash || !enableAirCombo) return false;
        bool grounded = _pc == null || _pc.IsGrounded;
        if (grounded || !AirAttackAllowed(false)) return false;
        _airStep = true;
        _airAttackUsed = true;
        StartStep(1);
        return _running && _step == 1;
    }

    /// <summary>
    /// 实机验收入口：模拟「取消窗口内再按一次 J」，走的是和真实输入同一条缓冲分支。
    /// 必须在第一段 cancelOpen~cancelClose 之间调，否则返回 false。
    /// </summary>
    public bool DebugChainNext()
    {
        if (!_running || !InAirSlashTable || !enableAirCombo) return false;
        var s = CurStep;
        if (_step >= CurStepCount - 1 || _t < s.cancelOpen || _t > s.cancelClose) return false;
        if (_stamina != null && !_stamina.CanSpend(NextStep().staminaCost)) return false;
        _buffered = true;
        return true;
    }

    /// <summary>
    /// PlayerController.DoAirJump() 调用：二段跳是「新的一段跳跃」，归还空中起手次数。
    /// 否则第一刀打完再二段跳，_airAttackUsed 仍是 true，按 J 完全没反应。
    /// </summary>
    public void OnAirJump()
    {
        if (!refreshAirAttackOnAirJump) return;
        _airAttackUsed = false;
    }

    /// <summary>
    /// D 档 jump-cancel：二段跳打断空中斩后摇。先收招（释放输入锁 / 清 Trigger），
    /// 再由 PlayerController 调 DoAirJump()；顺序反了会留一个挂着的外部动作锁。
    /// </summary>
    public void CancelForAirJump()
    {
        if (_running) EndCombo();
    }

    private void StartStep(int index)
    {
        if (index >= CurStepCount) { EndCombo(); return; }
        // 空中整段都走专用动画与数值表（airSlash → airSlash2），地面走三段表
        bool airSlashStep = InAirSlashTable;
        var spec = airSlashStep ? AirStepAt(index) : steps[index];

        // 耐力门槛（策划 §4.2 / §4.5）：
        //   第 0 段扣不到 → 不起手；第 1/2 段扣不到 → 不切段，当前段照常收招
        if (_stamina != null && !_stamina.TrySpend(spec.staminaCost))
        {
            _buffered = false;
            // 起手在 StartStep 之前就占用了空中次数；耐力不足等于这一下没打出去，
            // 必须把次数还回去，否则玩家会「什么都没发生却用掉了本跳段唯一一击」。
            // 接第二刀失败时不能清次数（第一刀已经打完了），也不能把 _airStep 抹掉，
            // 否则当前段会瞬间切成地面数值表，时间轴错拍。
            if (index == 0 && _airStep) { _airStep = false; _airAttackUsed = false; }
            if (logEvents && index > 0) Debug.Log("[轻攻击] 耐力不足，放弃第 " + (index + 1) + " 段");
            return;
        }

        _running = true;
        _step = index;
        _t = 0f;
        _entered = false;
        _enterWaitFrames = 0;
        _hitThisStep.Clear();

        // 空中起手时 Animator 很可能正被 PlayerController 的「跳跃顶点冻结」锁成 speed=0。
        // 不在这里立刻解冻，AnyState 转换根本不会被评估，连段会在防呆守卫里被收掉。
        // 不能等 PlayerController.Update 去解冻：掉帧时本脚本的 Update 可能先跑。
        if (_airStep && _anim != null) _anim.speed = 1f;

        // 朝向：优先读 PlayerController 的"最后一次有效水平输入"，保证背身也能正确出招
        _dir = _pc != null ? _pc.LastDir : (_dir == 0 ? 1 : _dir);
        if (_dir == 0) _dir = 1;

        // 顺序：先就位 Dir，再发 Trigger（与项目既有 FireAction 约定一致）
        _anim.SetInteger(DirHash, _dir);
        _anim.SetBool(IsWalkHash, false);
        _anim.SetBool(IsMoveHash, false);
        // 所有 Trigger 互斥：残留没清会在下一帧把刚进的 AirSlash / Light1 状态抢走。
        // 尤其是 TriggerJump —— 二段跳时角色本来就在 Jump_*，而 AnyState→Jump_* 的
        // canTransitionToSelf=0，那一发 Trigger 不会被消费，会一直挂着；等 AirSlash
        // 一起手，它立刻从 AnyState 把状态抢回 Jump_*，连段脚本随即 EndCombo()。
        // 这就是「二段跳不能斜下斩」的真根因（2026-11-13 逐帧实测 f03→f07）。
        _anim.ResetTrigger(TriggerJumpHash);
        foreach (int h in TriggerHashes) _anim.ResetTrigger(h);
        _anim.ResetTrigger(AirSlashTriggerHash);
        _anim.ResetTrigger(AirSlash2TriggerHash);
        if (airSlashStep)
        {
            _anim.SetTrigger(index == 0 ? AirSlashTriggerHash : AirSlash2TriggerHash);
        }
        else
        {
            _anim.SetTrigger(TriggerHashes[index]);
        }

        if (_pc != null)
        {
            _pc.externalActionLock = true;
            _pc.airAttackDriftActive = airSlashStep;   // D 档：空中攻击保留水平惯性
        }

        // 挥砍风切音（三段共用一条；要区分手感就换 key）
        CombatFeedback.Whoosh(transform.position + new Vector3(_dir * 0.8f, 0.2f, 0f));

        if (logEvents)
            Debug.Log(string.Format("[轻攻击] 第 {0} 段 {1} 起手（前摇 {2:0.000}s / 判定 {3:0.000}s / 后摇 {4:0.000}s，取消点 {5:0.000}s）",
                index + 1, spec.name, spec.startup, spec.active, spec.recovery, spec.CancelPoint));
    }

    private void EndLunge()
    {
        if (_pc != null && _pc.movementOverride)
        {
            // 同上：变身接管期间不释放，否则会被连段收招把自动走一并关掉
            if (_status != null && _status.possessLock) return;
            _pc.movementOverride = false;
            _pc.overrideVelocityX = 0f;
        }
    }

    private void EndCombo()
    {
        _running = false;
        _step = 0;
        _t = 0f;
        _buffered = false;
        _entered = false;
        _enterWaitFrames = 0;
        _airStep = false;          // 次数限制不在这里清，要等真正落地
        _hitThisStep.Clear();

        if (_pc != null)
        {
            _pc.externalActionLock = false;
            _pc.airAttackDriftActive = false;
            // 变身成企鹅期间移动被 HypnoPossession 接管，不要顺手释放（否则玩家变企鹅后原地不动）
            if (_status == null || !_status.possessLock)
            {
                _pc.movementOverride = false;
                _pc.overrideVelocityX = 0f;
            }
        }
        // 清残留 Trigger（转换没发生时会一直挂着，导致下次误触发）
        foreach (int h in TriggerHashes) _anim.ResetTrigger(h);
        _anim.ResetTrigger(AirSlashTriggerHash);
        _anim.ResetTrigger(AirSlash2TriggerHash);
        // 不在这里 ResetTrigger(TriggerJump)：二段跳取消空中斩时是「先 EndCombo 再 DoAirJump」，
        // 顺手清掉会把刚发的那一发跳跃 Trigger 吞掉。残留由 StartStep 和 DoAirJump 各自兜住。
    }

    // ============================================================
    // 命中判定：OverlapBox + 敌人受伤
    // ============================================================
    private void DoHitCheck(Step s)
    {
        // 判定盒尺寸按角色世界缩放放大：策划数值是"相对角色体型"写的，
        // Hero 物体本身带 localScale（当前 1.1858），不乘就会比剑刃短一截
        float sc = Mathf.Abs(transform.lossyScale.x);
        // 第一刀下劈 → 判定盒下移加高，打身下 / 斜下方；
        // 第二刀横扫 → 判定盒上抬加高，打同高度 / 斜上方的飞行单位（D 档）。
        float cy = s.hitboxCenter.y;
        float sy = s.hitboxSize.y;
        if (_airStep)
        {
            if (InAirSlashTable && _step == 1) { cy += airComboHitboxUpY; sy += airComboHitboxExtraH; }
            else { cy -= airHitboxDropY; sy += airHitboxExtraH; }
        }
        Vector3 center = transform.position + new Vector3(_dir * s.hitboxCenter.x * sc, cy * sc, 0f);
        Vector2 size = new Vector2(s.hitboxSize.x, sy) * sc;

        // ---- 箭矢偏转 / 弹反 ----
        // 箭没有 Collider2D（纯位移实体），OverlapBoxAll 永远扫不到它，必须单独按 AABB 扫一遍。
        // 段位决定普通偏转的去向：L1 上挑 / L3 横斩 → 弹飞，L2 下劈 → 掉落。
        // 空中斩是下劈，箭矢也该按「往下拍」处理，不能沿用 L1 的上挑
        ArrowHitKind arrowKind = _airStep
            ? (InAirSlashTable && _step == 1 ? ArrowHitKind.HorizontalSlash : ArrowHitKind.DownSlash)
            : _step == 0 ? ArrowHitKind.UpSlash
            : _step == 1 ? ArrowHitKind.DownSlash
            : ArrowHitKind.HorizontalSlash;
        ArrowParry.TryHitBox(center, size, arrowKind, _dir, transform);

        var cols = Physics2D.OverlapBoxAll(center, size, 0f, enemyMask);
        if (cols == null || cols.Length == 0) return;

        foreach (var col in cols)
        {
            if (col == null) continue;
            if (col.transform == transform || col.transform.IsChildOf(transform)) continue;  // 自己
            if (_hitThisStep.Contains(col)) continue;                                        // 同一段不重复命中

            // 只认通用受击接口：以后任何挂了 EnemyHealth 的新敌人自动可打，不用改这里
            var target = col.GetComponentInParent<IDamageable>();
            if (target == null || target.IsDead) continue;

            _hitThisStep.Add(col);

            // 攻击力减益（企鹅「悲伤」debuff）：直接乘在"打出去的伤害"上，
            // 面板 steps[i].damage 不动 —— 减益结束时自动恢复，不用还原配置。
            float atkMul = _status != null ? _status.AttackMul : 1f;

            DamageInfo info = new DamageInfo();
            info.damage = s.damage * atkMul;
            info.poiseDamage = s.poiseDamage;   // 削韧交给敌人的 EnemyPoise 累计
            // 重击（三段终结段 / 蓄力重击）击退更远：敌人进 Hurt 后不再主动写速度，
            // 这段初速会真的把它推出去，不会被 AI 的每帧重写吃掉
            float kx = s.heavy ? s.knockback * heavyKnockbackMul : s.knockback;
            info.knockback = new Vector2(_dir * kx, s.launch);
            info.knockdown = false;
            info.heavy = s.heavy;
            info.hitstop = s.hitstop;
            info.source = gameObject;
            DamageResult result = target.TakeDamage(info);

            // 格挡（武士防反）：伤害被前置拦截器吃掉 —— 不扣血、不削韧、不击退。
            // 这里只补一个「刀砍在对方刀上」的火花和短顿帧，反制由敌人自己的 AI 播。
            if (result == DamageResult.Blocked)
            {
                CombatFeedback.PlayFx("HitMid", col.bounds.center, -_dir);
                StartHitstop(0.06f);
                if (logEvents)
                    Debug.Log(string.Format("[轻攻击] {0} 被 {1} 格挡（防反）", s.name, target.Self.name));
                continue;
            }

            // 敌人技能无敌（如企鹅哭泣）挡下：不结算击退、不播打击反馈，只给一个"打不动"的咻
            if (result == DamageResult.Dodged)
            {
                CombatFeedback.Dodge(col.bounds.center);
                if (logEvents)
                    Debug.Log(string.Format("[轻攻击] {0} 被 {1} 的无敌帧挡下（技能释放中）",
                        s.name, target.Self.name));
                continue;
            }
            if (result == DamageResult.Ignored) continue;

            // 击退 / 击飞：敌人 AI 每帧重写 X 速度（保留 Y），所以水平只推一下、垂直能真正飞起来
            var rb = col.attachedRigidbody != null ? col.attachedRigidbody : col.GetComponentInParent<Rigidbody2D>();
            if (rb != null)
                rb.velocity = new Vector2(_dir * kx, rb.velocity.y + s.launch);

            if (logEvents)
                Debug.Log(string.Format("[轻攻击] {0} 命中 {1}：伤害 {2:0.#}{3}，削韧 {4}，顿帧 {5:0.000}s",
                    s.name, target.Self.name, info.damage,
                    atkMul < 0.999f ? string.Format("（悲伤 debuff ×{0:0.##}）", atkMul) : "",
                    s.poiseDamage, s.hitstop));

            // 命中反馈：火花 + 打击音（strength 直接用段位 0/1/2 → HitLight/HitMid/HitHeavy）
            CombatFeedback.Hit(col.bounds.center, _dir, _step);

            StartHitstop(s.hitstop);
        }
    }

    // ============================================================
    // 顿帧：冻结全场 Time.timeScale（动画/物理一起停，打击感最强）
    // ============================================================
    private void StartHitstop(float duration)
    {
        if (!enableHitstop || duration <= 0f) return;
        // 统一走 HitStop 服务：和「玩家挨打」「蓄力重击」共用一份冻结计时，
        // 避免多个协程各自 Time.timeScale=0 然后互相提前解除。
        HitStop.Request(duration);
    }

    private bool InLightState()
    {
        int h = _anim.GetCurrentAnimatorStateInfo(0).shortNameHash;
        for (int i = 0; i < LightStates.Length; i++) if (h == LightStates[i]) return true;
        return false;
    }

    // ============================================================
    // 调试
    // ============================================================
    void OnDrawGizmosSelected()
    {
        if (!drawGizmos || steps == null) return;
        int idx = _running ? _step : 0;
        if (idx < 0 || idx >= steps.Length) return;
        var s = steps[idx];
        int dir = _running ? _dir : 1;
        float sc = Mathf.Abs(transform.lossyScale.x);
        Gizmos.color = (_running && _t >= s.startup && _t < s.CancelPoint) ? new Color(1f, 0.2f, 0.2f, 0.9f) : new Color(0.3f, 0.8f, 1f, 0.5f);
        Gizmos.DrawWireCube(transform.position + new Vector3(dir * s.hitboxCenter.x * sc, s.hitboxCenter.y * sc, 0f),
            new Vector3(s.hitboxSize.x * sc, s.hitboxSize.y * sc, 0f));
    }

    void OnGUI()
    {
        if (!showHud || !_running) return;
        var s = CurStep;
        string phase = _t < s.startup ? "前摇" : (_t < s.CancelPoint ? "判定" : "后摇");
        GUIStyle st = new GUIStyle(GUI.skin.box);
        st.alignment = TextAnchor.UpperLeft;
        st.fontSize = 14;
        st.normal.textColor = Color.white;
        string txt = string.Format(
            "轻攻击 L{0} {1}\n阶段：{2}\n时间：{3:0.000} / {4:0.000}s\n取消点：{5:0.000}s{6}\n伤害 {7}  顿帧 {8:0.000}s",
            _step + 1, s.name, phase, _t, s.Total, s.CancelPoint,
            _buffered ? "  [已缓冲下一段]" : "",
            s.damage, s.hitstop);
        GUI.Box(new Rect(12f, 100f, 230f, 118f), txt, st);
    }
}
