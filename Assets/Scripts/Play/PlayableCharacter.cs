using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 通用「可被玩家操控」的角色驱动 —— 让场景里**任意一个**角色都能被玩家接管。
///
/// 为什么不是每个角色写一个脚本：
///   这批角色的**表现层有三套**，但操作意图完全一样（走/跑/跳/攻击/朝向）：
///     1. <see cref="SeedanceActor"/>：浣熊 / 奶蛙 / 武士 / 骷髅 / 狼人 / 弩手 / 法师 / 石像魔 / 投弹手
///        —— 没有 Animator，按 clip 名（Idle/Walk/Run/Jump/Fall/Attack）切帧；
///     2. <see cref="Animator"/> + 整型参数 Action/Dir：哥布林 / 弓手 / 掠袭者 / 企鹅首领
///        —— 老原型怪，参数只有 Action(0=Idle 1=Walk 2=Attack) 与 Dir；
///     3. <see cref="SlimeNPC"/>：史莱姆自己播帧，走 SetAction / SetDir。
///   本组件把「输入 → 物理 → 表现」里前三步做成通用，最后一步按身上挂的组件自动路由，
///   于是加一个新角色 = 挂一个组件 + 填个名字，不需要复制一份脚本。
///
/// 主角（Hero）特例：
///   Hero 身上已经有一套调好手感的 <see cref="PlayerController"/>（蓄力跳、闪避、连招）。
///   本组件检测到同物体上有 PlayerController 时**不接管物理**，只负责「受控状态」：
///   受控 → 打开 PlayerController；让位 → 关掉它。手感与原来完全一致。
///
/// 接管时要压掉的东西（本组件自动处理）：
///   · 敌人 AI（EnemyAgentBase 子类 + SeedanceLocomotion + 各 *AI / 剪辑演示器）→ enabled=false
///   · SeedanceActor 的自带 special 周期 → SetExternalControl(true)
///   让位时恢复 AI，让被切走的角色回到「自己的行为」，场景不会变成一堆木桩。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Rigidbody2D))]
public class PlayableCharacter : MonoBehaviour
{
    [Header("名单（UI 显示用）")]
    [Tooltip("UI 上显示的名字。留空则用物体名")]
    public string displayName = "";
    [Tooltip("名单序号，从 1 开始。Setup 菜单写入，UI 按它排序")]
    public int rosterIndex = 1;

    [Header("移动")]
    public float walkSpeed = 3.4f;
    public float runSpeed = 6.2f;
    [Tooltip("地面加速度（u/s²）。调大=起步更硬")]
    public float groundAccel = 65f;
    [Tooltip("空中加速度。比地面小，保留空中惯性")]
    public float airAccel = 28f;
    public float jumpVelocity = 8.6f;
    [Tooltip("空中额外跳跃次数。0=单段跳，1=二段跳")]
    public int maxAirJumps = 1;
    public float coyoteTime = 0.12f;

    [Header("重力")]
    public float gravityScale = 3.2f;
    [Tooltip("下落时重力放大倍数，落地干脆")]
    public float fallMultiplier = 1.6f;

    [Header("地面探测")]
    [Tooltip("只勾 Ground 层")]
    public LayerMask groundMask = 1 << 8;
    [Tooltip("悬崖探测的前向距离")]
    public float ledgeProbeForward = 0.45f;
    [Tooltip("悬崖探测的向下长度")]
    public float ledgeProbeLength = 0.6f;
    [Tooltip("前方没有地面时清零水平速度，防止走下断崖")]
    public bool ledgeGuard = true;

    [Header("飞行单位（热气球投弹手）")]
    [Tooltip("true = 忽略重力，空格上升、S/↓ 下降，松开悬停")]
    public bool flying = false;
    public float flySpeed = 3.6f;

    [Header("动作 clip 名（缺失会自动退回 Idle）")]
    public string idleClip = "Idle";
    public string walkClip = "Walk";
    public string runClip = "Run";
    public string jumpClip = "Jump";
    public string fallClip = "Fall";
    public string attackClip = "Attack";
    public KeyCode attackKey = KeyCode.J;

    [Header("调试")]
    [Tooltip("非 0 时强制覆盖左右输入（1=右，-1=左，0=用真实按键）。自动化验证用，正常游戏保持 0")]
    public float debugMoveInput = 0f;

    // ---------------- 运行时 ----------------
    private Rigidbody2D _rb;
    private Collider2D _col;
    private SeedanceActor _seedance;
    private Animator _anim;
    private SlimeNPC _slime;
    private PlayerController _hero;
    private readonly List<MonoBehaviour> _ai = new List<MonoBehaviour>();

    private bool _controlled;
    private float _moveInput;
    private bool _runHeld;
    private bool _jumpQueued;
    private int _dir = 1;
    private bool _grounded;
    private float _coyote;
    private int _airJumps;
    private float _attackLock;
    private float _dropKeyHold;

    // Animator 参数探测（老角色只有 Action/Dir，Hero 才有 IsMove/IsRun/IsJump）
    private bool _hasMove, _hasRun, _hasJump, _hasAction, _hasDir;
    private int _idMove, _idRun, _idJump, _idAction, _idDir;

    /// <summary>当前是否由玩家操控</summary>
    public bool Controlled { get { return _controlled; } }
    /// <summary>是否是主角（物理交给 PlayerController）</summary>
    public bool IsHero { get { return _hero != null; } }
    public string Name { get { return string.IsNullOrEmpty(displayName) ? gameObject.name : displayName; } }
    public Rigidbody2D Body { get { return _rb; } }

    private void Awake()
    {
        _rb = GetComponent<Rigidbody2D>();
        _col = GetComponent<Collider2D>();
        _seedance = GetComponent<SeedanceActor>();
        _anim = GetComponent<Animator>();
        _slime = GetComponent<SlimeNPC>();
        _hero = GetComponent<PlayerController>();

        CacheAiComponents();
        ProbeAnimatorParams();

        if (_seedance != null) _seedance.SetExternalControl(true);
    }

    private void Start()
    {
        if (_rb != null) _rb.gravityScale = flying ? 0f : gravityScale;
        if (_hero != null) return;      // Hero 起步交给 PlayerController
        PlayIdle();
    }

    private void OnDisable()
    {
        // 被禁用/销毁时把 AI 还回去，避免场景里留下一个永远不动的怪
        if (_controlled) SetControlled(false);
    }

    // ============================================================
    // 受控开关（由 CharacterRoster 调用）
    // ============================================================
    /// <summary>
    /// 接管 / 让位。幂等：重复调用同一状态直接返回。
    /// 让位时恢复被压掉的 AI，角色回到自己的行为。
    /// </summary>
    public void SetControlled(bool on)
    {
        if (_controlled == on) return;
        _controlled = on;

        if (_hero != null)
        {
            // 主角：输入与手感仍由 PlayerController 负责，这里只开关它
            _hero.enabled = on;
            // gravityScale 由 PlayerController 自己按上升/下落改，这里绝不要碰，否则手感会变
            if (!on && _rb != null) _rb.velocity = new Vector2(0f, _rb.velocity.y);
            return;
        }

        if (on)
        {
            for (int i = 0; i < _ai.Count; i++)
                if (_ai[i] != null) _ai[i].enabled = false;

            if (_rb != null)
            {
                _rb.gravityScale = flying ? 0f : gravityScale;
                _rb.velocity = new Vector2(0f, flying ? 0f : _rb.velocity.y);
            }
            _moveInput = 0f;
            _runHeld = false;
            _jumpQueued = false;
            _airJumps = 0;
            _attackLock = 0f;
            PlayIdle();
        }
        else
        {
            if (_rb != null) _rb.velocity = new Vector2(0f, flying ? 0f : _rb.velocity.y);
            PlayIdle();
            for (int i = 0; i < _ai.Count; i++)
                if (_ai[i] != null) _ai[i].enabled = true;
        }
    }

    /// <summary>
    /// 让位后仍然压住 AI（「纯试玩台」模式用）。
    /// 调 SetControlled(false) 会把 AI 还回去，这里再关掉 —— 角色就变成一个安静的木桩。
    /// </summary>
    public void FreezeAI()
    {
        if (_hero != null) return;
        for (int i = 0; i < _ai.Count; i++)
            if (_ai[i] != null) _ai[i].enabled = false;
    }

    /// <summary>
    /// 缓存所有需要压掉的 AI 组件。
    /// 用「基类 + 具体类型名」双重判定：EnemyAgentBase 的子类（GoblinBrain / SeedanceBrain / SlimeBrain 等）
    /// 统一压掉；不继承它的独立 AI（NaiwaAI / BomberAI / PenguinNPCAI）与剪辑演示器按名字点名。
    /// </summary>
    private void CacheAiComponents()
    {
        _ai.Clear();
        foreach (var mb in GetComponents<MonoBehaviour>())
        {
            if (mb == null || ReferenceEquals(mb, this)) continue;
            if (mb is EnemyAgentBase) { _ai.Add(mb); continue; }

            // 注意：PenguinNPC / GoblinNPC / RaiderNPC / ArcherNPC 是**视觉控制器**（SetAction/SetDir），
            // 绝不能禁用，否则接管后角色不动也不换帧。
            string n = mb.GetType().Name;
            if (n == "SeedanceLocomotion" || n == "NaiwaAI" || n == "BomberAI"
                || n == "PenguinNPCAI" || n == "SamuraiClipTester")
            {
                _ai.Add(mb);
            }
        }
    }

    private void ProbeAnimatorParams()
    {
        if (_anim == null || _anim.runtimeAnimatorController == null) return;
        _idMove = Animator.StringToHash("IsMove");
        _idRun = Animator.StringToHash("IsRun");
        _idJump = Animator.StringToHash("IsJump");
        _idAction = Animator.StringToHash("Action");
        _idDir = Animator.StringToHash("Dir");

        foreach (var p in _anim.parameters)
        {
            if (p.nameHash == _idMove) _hasMove = true;
            else if (p.nameHash == _idRun) _hasRun = true;
            else if (p.nameHash == _idJump) _hasJump = true;
            else if (p.nameHash == _idAction) _hasAction = true;
            else if (p.nameHash == _idDir) _hasDir = true;
        }
    }

    // ============================================================
    // 输入采样（Update）
    // ============================================================
    private void Update()
    {
        if (!_controlled || _hero != null) return;
        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        bool right = Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow);
        bool left = Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow);
        _moveInput = (right ? 1f : 0f) - (left ? 1f : 0f);
        if (Mathf.Abs(debugMoveInput) > 0.01f) _moveInput = Mathf.Sign(debugMoveInput);
        if (Mathf.Abs(_moveInput) > 0.01f) _dir = _moveInput > 0f ? 1 : -1;
        _runHeld = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

        _grounded = CheckGrounded();
        if (_grounded)
        {
            _coyote = coyoteTime;
            _airJumps = 0;
        }
        else _coyote -= dt;

        if (Input.GetKeyDown(KeyCode.Space))
        {
            if (_grounded || _coyote > 0f) { _jumpQueued = true; _coyote = 0f; }
            else if (_airJumps < maxAirJumps) { _airJumps++; _jumpQueued = true; }
        }

        if (Input.GetKeyDown(attackKey) && _attackLock <= 0f) StartAttack();

        if (_attackLock > 0f) _attackLock -= dt;
    }

    // ============================================================
    // 物理（FixedUpdate）
    // ============================================================
    private void FixedUpdate()
    {
        if (!_controlled || _hero != null || _rb == null) return;
        float dt = Time.fixedDeltaTime;
        if (dt <= 0f) return;

        float speed = _runHeld ? Mathf.Max(walkSpeed, runSpeed) : Mathf.Max(0.1f, walkSpeed);
        float targetVx = (_attackLock > 0f ? 0f : _moveInput) * speed;

        if (flying)
        {
            float vy = 0f;
            if (Input.GetKey(KeyCode.Space)) vy = flySpeed;
            else if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) vy = -flySpeed;
            _rb.velocity = new Vector2(Mathf.MoveTowards(_rb.velocity.x, targetVx, airAccel * dt), vy);
            return;
        }

        float vx = Mathf.MoveTowards(_rb.velocity.x, targetVx, (_grounded ? groundAccel : airAccel) * dt);

        // 悬崖保护：只有玩家主动往那边走时才拦，避免站在崖边被误判定住
        if (ledgeGuard && Mathf.Abs(vx) > 0.05f && !HasGroundAhead(vx > 0f ? 1 : -1)) vx = 0f;

        float vy_ = _rb.velocity.y;
        if (_jumpQueued)
        {
            vy_ = jumpVelocity;
            _jumpQueued = false;
            _grounded = false;
        }

        _rb.velocity = new Vector2(vx, vy_);
        _rb.gravityScale = _rb.velocity.y < 0f ? gravityScale * Mathf.Max(1f, fallMultiplier) : gravityScale;
    }

    // ============================================================
    // 表现（LateUpdate，晚于 SeedanceActor 的播帧）
    // ============================================================
    private void LateUpdate()
    {
        if (!_controlled || _hero != null) return;
        UpdateVisual();
    }

    private void UpdateVisual()
    {
        bool moving = Mathf.Abs(_moveInput) > 0.01f && _attackLock <= 0f;

        if (_seedance != null)
        {
            string want;
            if (_attackLock > 0f) want = ResolveAttackClip();
            else if (!_grounded) want = (_rb != null && _rb.velocity.y < -0.6f && HasSeedanceClip(fallClip)) ? fallClip : jumpClip;
            else if (moving) want = _runHeld && HasSeedanceClip(runClip) ? runClip : walkClip;
            else want = idleClip;
            if (!HasSeedanceClip(want)) want = _seedance.idleClip;
            if (!string.IsNullOrEmpty(want) && _seedance.CurrentClip != want) _seedance.Play(want, true);
            _seedance.SetDir(_dir);
            return;
        }

        if (_anim != null)
        {
            if (_hasMove) _anim.SetBool(_idMove, moving);
            if (_hasRun) _anim.SetBool(_idRun, moving && _runHeld);
            if (_hasJump) _anim.SetBool(_idJump, !_grounded);
            if (_hasAction) _anim.SetInteger(_idAction, _attackLock > 0f ? 2 : (moving ? 1 : 0));
            if (_hasDir) _anim.SetInteger(_idDir, _dir);
            return;
        }

        if (_slime != null)
        {
            _slime.SetAction(_attackLock > 0f ? SlimeNPC.ActionId.Attack
                          : (moving ? SlimeNPC.ActionId.Walk : SlimeNPC.ActionId.Idle));
            _slime.SetDir(_dir);
        }
    }

    private void StartAttack()
    {
        string clip = ResolveAttackClip();
        if (_seedance != null)
        {
            float dur = HasSeedanceClip(clip) ? _seedance.DurationOf(clip) : 0.5f;
            _attackLock = Mathf.Max(0.25f, dur);
            if (HasSeedanceClip(clip)) _seedance.Play(clip, true);
        }
        else _attackLock = 0.45f;
    }

    /// <summary>攻击 clip：优先 attackClip，其次各角色常见命名</summary>
    private string ResolveAttackClip()
    {
        if (_seedance != null)
        {
            if (HasSeedanceClip(attackClip)) return attackClip;
            string[] alts = { "LightA", "Attack1", "Attack" };
            for (int i = 0; i < alts.Length; i++)
                if (HasSeedanceClip(alts[i])) return alts[i];
            return "";
        }
        return attackClip;
    }

    private bool HasSeedanceClip(string n)
    {
        return _seedance != null && !string.IsNullOrEmpty(n) && _seedance.HasClip(n);
    }

    private void PlayIdle()
    {
        if (_seedance != null)
        {
            string idle = string.IsNullOrEmpty(idleClip) ? _seedance.idleClip : idleClip;
            if (!HasSeedanceClip(idle)) idle = _seedance.idleClip;
            if (HasSeedanceClip(idle)) _seedance.Play(idle, true);
            _seedance.SetDir(_dir);
            return;
        }
        if (_anim != null)
        {
            if (_hasAction) _anim.SetInteger(_idAction, 0);
            if (_hasDir) _anim.SetInteger(_idDir, _dir);
            return;
        }
        if (_slime != null)
        {
            _slime.SetAction(SlimeNPC.ActionId.Idle);
            _slime.SetDir(_dir);
        }
    }

    // ============================================================
    // 地面 / 悬崖探测
    // ============================================================
    private Vector2 FootPoint()
    {
        if (_col != null) return new Vector2(_col.bounds.center.x, _col.bounds.min.y);
        return transform.position;
    }

    /// <summary>
    /// 脚下是否有地。
    /// 用 OverlapBox 而不是从脚底向下打射线：刚体静止时脚底常停在离地 0.01~0.02 处，
    /// 射线起点落在碰撞体内部会打空（这个坑在 EnemyMotor 里踩过）。
    /// 只探 Ground 层，自身在 Player/Enemy 层不会被命中。
    /// </summary>
    private bool CheckGrounded()
    {
        Vector2 foot = FootPoint();
        float halfW = _col != null ? Mathf.Max(0.12f, _col.bounds.extents.x * 0.8f) : 0.2f;
        return Physics2D.OverlapBox(foot + Vector2.up * 0.05f, new Vector2(halfW * 2f, 0.14f), 0f, groundMask) != null;
    }

    private bool HasGroundAhead(int dir)
    {
        Vector2 foot = FootPoint();
        Vector2 o = new Vector2(foot.x + dir * ledgeProbeForward, foot.y + 0.3f);
        return Physics2D.Raycast(o, Vector2.down, 0.3f + ledgeProbeLength, groundMask).collider != null;
    }
}
