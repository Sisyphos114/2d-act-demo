using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 基础位移 + 动作切换（武士 / 哥布林热气球投弹手）。
///
/// 为什么单独一层，而不是改 SeedanceBrain / EnemyAgentBase：
///   · 基类每帧按 Decide() 写 StopX 与朝向，SeedanceBrain 又刻意不切 clip；
///   · EnemyMotor.SetVx 自带悬崖保护，飞行单位悬在半空会被判「前方是悬崖」把 vx 清 0；
///   · 奶蛙等旧角色已经调好，不该被牵连。
/// 这里在 LateUpdate 统一兜底写速度 / 朝向 / clip，等于覆盖掉基类这一帧的结果，
/// 但保留基类的受击、死亡、冻结、群体注册等全部逻辑。
///
/// 与 SeedanceActor：Awake 里 SetExternalControl(true) 关掉自带 special 周期，
/// 否则武士的 Walk、投弹手的 Draw 会周期性把 clip 抢回去。
///
/// 与完美闪避冻结：timeScale=0 时 deltaTime=0，本帧直接跳过，不推进状态也不写速度；
/// PlayClip 带去重，冻结期间不会重设 sprite，EnemyFreeze 的 LateUpdate 回拨仍然生效。
///
/// 2026-11-11 首版：左右往返巡逻 → 走/跑两档 → 折返换档 → 周期性一次性动作演示。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(SeedanceActor))]
[RequireComponent(typeof(Rigidbody2D))]
public class SeedanceLocomotion : MonoBehaviour
{
    [Header("巡逻")]
    [Tooltip("true = 悬浮单位：忽略地面探测，竖直速度钉在 hoverVy")]
    public bool flying = false;
    [Tooltip("飞行单位常驻竖直速度（0 = 完全悬停）")]
    public float hoverVy = 0f;
    [Tooltip("巡逻中心相对出生点的水平偏移：用来把相邻角色错开，避免精灵互相遮挡")]
    public float patrolCenterOffsetX = 0f;
    [Tooltip("以巡逻中心为准的左右半宽")]
    public float patrolRange = 2.5f;
    [Tooltip("慢速档（世界单位/秒）")]
    public float walkSpeed = 1.4f;
    [Tooltip("快速档（世界单位/秒）")]
    public float runSpeed = 2.8f;
    [Tooltip("每次折返切换慢/快档，让两种步态都能看到")]
    public bool alternateWalkRun = true;

    [Header("动作映射")]
    [Tooltip("慢速档播的 clip；留空则用 Idle（投弹手只有 IdleHover）")]
    public string walkClip = "Walk";
    [Tooltip("快速档播的 clip；没有就退回 walkClip")]
    public string runClip = "Run";
    [Tooltip("留空 = 用 SeedanceActor.idleClip")]
    public string idleClipOverride = "";

    [Header("一次性动作演示")]
    [Tooltip("轮流播放的一次性 clip，例如武士 Jump / ParryGuard、投弹手 Draw")]
    public string[] oneShotClips = new string[0];
    [Tooltip("两次演示之间的间隔（秒）")]
    public float oneShotInterval = 9f;
    [Tooltip("演示站定时间；12 帧 @12fps ≈ 1s，别设太短把动作掐断")]
    public float oneShotHold = 1.25f;

    [Header("连招演示（可选；配了就用它，优先于一次性动作）")]
    [Tooltip("每项是用逗号分隔的 clip 名，按顺序连播 = 一套连招，例如 \"ParryGuard,ParryCounter\"。\n" +
             "衔接点由 comboLinkAt 决定：上一段播到该比例就切下一段，最后一段总是完整播完。")]
    public string[] comboSequences = new string[0];
    [Tooltip("上一段播到这个比例切下一段。0.8 ≈ 前摇+判定之后、后摇过半时接招，\n" +
             "与「上一段后摇后 50% 区间输入跳下一段」的连招规范一致")]
    [Range(0.5f, 1f)] public float comboLinkAt = 0.8f;

    [Header("地面保护")]
    [Tooltip("默认关闭：EnemyMotor.BlockedOrCliff 对这批新角色的碰撞盒会两边都判「悬崖」，\n" +
             "开了就原地来回掉头、净位移为 0。巡逻半宽本来就小，按边界往返足够安全；\n" +
             "换到真有悬崖的地形再手动打开。")]
    public bool cliffGuard = false;
    [Tooltip("掉头后的最小直行时间，避免贴着边缘来回抖")]
    public float turnCooldown = 0.45f;

    [Header("真跳跃（默认关；武士 / 投弹手保持原行为）")]
    [Tooltip("true = 起跳给 velocity.y 冲量、滞空播 Jump clip、落地切回步态；\n" +
             "false = 走 oneShotClips 的「站定播一次性动画」演示（不是真跳）")]
    public bool realJump = false;
    [Tooltip("起跳竖直初速度（世界单位/秒）")]
    public float jumpVelocity = 7.5f;
    [Tooltip("两次跳跃之间的间隔（秒）")]
    public float jumpInterval = 7f;
    [Tooltip("起跳 / 滞空期间播的 clip；没有这条 clip 就自动不跳")]
    public string jumpClip = "Jump";

    // ---------------- 运行时 ----------------
    private SeedanceActor _actor;
    private Rigidbody2D _rb;
    private EnemyMotor _motor;
    private EnemyHealth _hp;
    private SeedanceBrain _brain;
    private float _originX;
    private int _dir = 1;
    private bool _fast;
    private bool _dead;
    private float _turnLock;
    private float _oneShotT;
    private float _oneShotLeft;
    private int _oneShotIndex;
    // 连招 / 单动作轮流：默认先播连招，下一次轮到 oneShotClips，交替下去。
    // 武士的 oneShotClips 为空 → 永远走连招，行为与改动前完全一致。
    private bool _nextCombo = true;
    // 连招序列：当前正在播的那一组、播到第几段、本段已播时长与切换阈值
    private string[] _seq;
    private int _seqIdx;
    private float _seqT;
    private float _seqSpan;
    private int _comboIndex;
    private string _lastClip = "";
    private float _lastX;
    // 真跳跃运行时（2026-11-13 奶蛙）
    private float _jumpT;
    private float _airT;
    private float _jumpStartY;
    private float _restY;
    private bool _inAir;

    public int MoveDir { get { return _dir; } }
    public bool IsFast { get { return _fast; } }
    public bool IsPlayingOneShot { get { return _oneShotLeft > 0f || _seq != null; } }
    /// <summary>当前连招序列（验收用）：空 = 没在播连招</summary>
    public string[] CurrentSequence { get { return _seq; } }
    public string LastClip { get { return _lastClip; } }
    /// <summary>
    /// 外部短暂压制（奶蛙受击播 Hurt / 死亡播 Death 时用）。
    /// 不禁用组件是因为禁用后 SeedanceActor 的 ExternalControl 仍为 true，
    /// 但重新启用不会重跑 Awake，状态容易残留；这里只让 LateUpdate 空转几帧。
    /// </summary>
    [HideInInspector] public float suppressTimer;
    public void Suppress(float seconds) { suppressTimer = Mathf.Max(suppressTimer, seconds); }
    /// <summary>累计水平行程：验收用，用来区分「真的在走」和「被物理顶住原地」</summary>
    public float TravelledDistance { get; private set; }
    /// <summary>累计折返次数：0 且行程≈0 说明巡逻边界没生效</summary>
    public int TurnCount { get; private set; }

    private void Awake()
    {
        _actor = GetComponent<SeedanceActor>();
        _rb = GetComponent<Rigidbody2D>();
        _motor = GetComponent<EnemyMotor>();
        _hp = GetComponent<EnemyHealth>();
        _brain = GetComponent<SeedanceBrain>();
        _originX = transform.position.x + patrolCenterOffsetX;
        _dir = 1;
        _fast = false;
        _lastClip = "";
        _lastX = transform.position.x;
        _restY = transform.position.y;
        TravelledDistance = 0f;
        TurnCount = 0;
        if (_actor != null) _actor.SetExternalControl(true);
        if (_hp != null) _hp.OnDeath += OnDeath;
    }

    private void OnDestroy()
    {
        if (_hp != null) _hp.OnDeath -= OnDeath;
    }

    private void OnDeath()
    {
        _dead = true;
        _seq = null;            // 死时立刻放开连招，别让尸体停在倒数第二段
        _seqIdx = 0;
        _inAir = false;         // 死在空中也要放开跳跃态，别把状态机锁死
        if (_rb != null) _rb.velocity = Vector2.zero;
    }

    private void LateUpdate()
    {
        if (_dead || _actor == null || _rb == null) return;
        float dt = Time.deltaTime;
        if (dt <= 0f) return;   // 完美闪避时停：物理也不推进，别写速度、别推状态
        if (suppressTimer > 0f) { suppressTimer -= dt; return; }   // 受击 / 死亡表现让位
        // 受击 / 破防 / 闪避 / 死亡期间让位给原有 AI，别把击退惯性顶掉
        // 连招被打断时把序列清掉，否则恢复后 _seq 还指着旧组、会卡在倒数第二段
        if (_brain != null && _brain.IsCommitted) { _seq = null; _seqIdx = 0; return; }

        // 2026-11-12 武士完整 AI 接入：追击 / 择招 / 出招全交给 EnemyAgentBase
        //（它写 velocity.x 与 clip），本组件必须**整段**让位，不能只在索敌态让位。
        // 只按 CombatEngaged 判断有致命漏洞：玩家短暂跑出视野 / 被遮挡那一两帧，
        // 本组件立刻抢回来把 velocity.x 清零并按自己的巡逻方向推 rb.position，
        // 与 AI 追击方向相反 → 实机表现就是「武士走走停停、卡在原地」。
        // brain.enabled=false 是调试器（6/7/8/9）手动接管信号的例外，那时连招演示照常跑。
        if (_brain != null && _brain.enabled && _brain.FullAI)
        { _seq = null; _seqIdx = 0; return; }

        // 统计真实位移（物理之后读 transform，站定/被顶住都是 0，一眼可查）
        float nowX = transform.position.x;
        TravelledDistance += Mathf.Abs(nowX - _lastX);
        _lastX = nowX;

        if (_turnLock > 0f) _turnLock -= dt;

        // ---- 真跳跃（2026-11-13 奶蛙）：起跳 → 滞空 → 落地切回步态 ----
        // 武士 / 投弹手 realJump=false，整段跳过，行为完全不变。
        // 竖直速度交给物理（重力），本组件只负责触发冲量、clip 与落地判定。
        if (realJump && !flying && !string.IsNullOrEmpty(jumpClip) && _actor.HasClip(jumpClip))
        {
            if (_inAir)
            {
                _airT += dt;
                _rb.velocity = new Vector2(0f, _rb.velocity.y);
                _actor.SetDir(_dir);
                PlayClip(jumpClip);                 // 带去重，不会每帧从头重播
                // 落地判据：下落 且 回到起跳高度（不依赖 groundMask，探针没配也能落地）
                bool landed = _airT > 0.20f && _rb.velocity.y <= 0.05f
                           && (transform.position.y <= _jumpStartY + 0.06f
                               || (_motor != null && _motor.IsGrounded()));
                if (landed || _airT > 3f)          // 兜底：卡住也不能永远悬在空中
                {
                    _inAir = false;
                    _airT = 0f;
                    _jumpT = 0f;
                    PlayClip(IdleClip());
                }
                return;
            }

            _jumpT += dt;
            if (_jumpT >= Mathf.Max(1f, jumpInterval) && OnGround())
            {
                _jumpT = 0f;
                _inAir = true;
                _airT = 0f;
                _jumpStartY = transform.position.y;
                _rb.velocity = new Vector2(0f, jumpVelocity);
                _actor.Play(jumpClip, true);
                _lastClip = jumpClip;
                _actor.SetDir(_dir);
                return;
            }
        }

        // ---- 连招序列播放中：站定，按段推进 ----
        if (_seq != null)
        {
            _seqT += dt;
            if (_seqT >= _seqSpan)
            {
                _seqIdx++;
                if (_seqIdx >= _seq.Length)
                {
                    _seq = null;
                    _oneShotT = 0f;
                    PlayClip(IdleClip());
                }
                else BeginSeqSegment();
            }
            _rb.velocity = new Vector2(0f, Vertical());
            _actor.SetDir(_dir);
            // 收尾帧（_seq 已置空）也已经切回 Idle 了，本帧到此为止，下一帧恢复巡逻
            return;
        }

        // ---- 一次性动作期间：站定、不切回 Idle ----
        if (_oneShotLeft > 0f)
        {
            _oneShotLeft -= dt;
            if (_oneShotLeft <= 0f)
            {
                _oneShotT = 0f;
                PlayClip(IdleClip());
            }
            _rb.velocity = new Vector2(0f, Vertical());
            _actor.SetDir(_dir);
            return;
        }

        // ---- 周期性触发：连招与单条一次性动作轮流 ----
        // 2026-11-18：原先「配了连招就永久优先」会让浣熊的 Hurt/PhaseShift 永远没机会播。
        // 改成 _nextCombo 交替；某一侧没有可用内容时自动走另一侧，不会卡死。
        // 武士 oneShotClips 为空 → 每次都走连招，行为不变。
        _oneShotT += dt;
        bool due = _oneShotT >= Mathf.Max(1f, oneShotInterval);
        if (due)
        {
            if (_nextCombo && TryStartCombo())
            {
                _nextCombo = false;
                _oneShotT = 0f;
                return;
            }
            if (oneShotClips != null && oneShotClips.Length > 0)
            {
                // 取一条本角色真正有的 clip（最多找一整轮，避免没有的 clip 空等）
                for (int k = 0; k < oneShotClips.Length; k++)
                {
                    string demo = oneShotClips[(_oneShotIndex + k) % oneShotClips.Length];
                    if (!_actor.HasClip(demo)) continue;
                    _oneShotIndex = (_oneShotIndex + k + 1) % oneShotClips.Length;
                    _nextCombo = true;
                    _oneShotT = 0f;
                    _oneShotLeft = Mathf.Max(0.3f, oneShotHold);
                    _actor.Play(demo, true);
                    _lastClip = demo;
                    _rb.velocity = new Vector2(0f, Vertical());
                    _actor.SetDir(_dir);
                    return;
                }
            }
            // 走到这里说明想播连招但没配/播失败，且没有可用单动作 → 交还巡逻，别每帧重试
            _nextCombo = true;
            _oneShotT = 0f;
        }

        // ---- 左右往返 ----
        float dx = transform.position.x - _originX;
        if (dx > patrolRange && _dir > 0) Turn(-1);
        else if (dx < -patrolRange && _dir < 0) Turn(1);

        // ---- 地面墙 / 悬崖保护（只掉头，不拦速度）----
        if (cliffGuard && !flying && _motor != null && _turnLock <= 0f && _motor.BlockedOrCliff(_dir))
            Turn(-_dir);

        // ---- 写位移 / 朝向 / clip ----
        // 2026-11-11 实测：贴地的 Dynamic 刚体写 velocity.x 会被物理步的接触分离抵消
        // （武士 42 秒原地不动，悬空的投弹手却正常飘）。改为直接推进 rb.position，
        // 竖直方向仍交给物理（重力 / 落地 / 击退），水平方向由本组件精确控制。
        float speed = _fast ? Mathf.Max(0.1f, runSpeed) : Mathf.Max(0.1f, walkSpeed);
        _rb.position = new Vector2(_rb.position.x + _dir * speed * dt, _rb.position.y);
        _rb.velocity = new Vector2(0f, Vertical());
        _actor.SetDir(_dir);

        string want = _fast ? runClip : walkClip;
        if (string.IsNullOrEmpty(want) || !_actor.HasClip(want)) want = IdleClip();
        PlayClip(want);
    }

    private float Vertical()
    {
        return flying ? hoverVy : _rb.velocity.y;
    }

    /// <summary>
    /// 真跳起跳前的接地判定：优先用 EnemyMotor 的脚底探针；
    /// prefab 上 groundMask 没配时退回「竖直速度≈0 且高度≈出生高度」，
    /// 否则探针永远返回 false 会导致一次都跳不起来。
    /// </summary>
    private bool OnGround()
    {
        if (Mathf.Abs(_rb.velocity.y) > 0.25f) return false;
        if (_motor != null && _motor.IsGrounded()) return true;
        return Mathf.Abs(transform.position.y - _restY) < 0.08f;
    }

    private string IdleClip()
    {
        return string.IsNullOrEmpty(idleClipOverride) ? _actor.idleClip : idleClipOverride;
    }

    /// <summary>只在真正换 clip 时 Play，避免每帧重置帧号、也避免覆盖冻结时回拨的 sprite。</summary>
    private void PlayClip(string name)
    {
        if (string.IsNullOrEmpty(name)) return;
        if (_actor.CurrentClip == name) { _lastClip = name; return; }
        _actor.Play(name, true);
        _lastClip = name;
    }

    /// <summary>
    /// 取下一组连招开始播。comboSequences 里每项是逗号分隔的 clip 名，
    /// 先剔除本角色没有的 clip（例如 LightA 还没出片），剩至少一段才播。
    /// </summary>
    private bool TryStartCombo()
    {
        if (comboSequences == null || comboSequences.Length == 0) return false;
        int idx = _comboIndex;
        _comboIndex++;
        return PlayCombo(idx);
    }

    /// <summary>
    /// 立即播第 index 组连招（0 起，自动取模）。调试器 / 未来的 AI 强制触发都走这里，
    /// 播完自动回 Idle 并恢复巡逻；与自动轮播共用一套时序，测到的就是实机行为。
    /// </summary>
    public bool PlayCombo(int index)
    {
        if (comboSequences == null || comboSequences.Length == 0) return false;
        int n = comboSequences.Length;
        string raw = comboSequences[((index % n) + n) % n];
        if (string.IsNullOrEmpty(raw)) return false;

        var valid = new List<string>();
        foreach (string part in raw.Split(','))
        {
            string name = part.Trim();
            if (name.Length > 0 && _actor.HasClip(name)) valid.Add(name);
        }
        if (valid.Count == 0) return false;

        _seq = valid.ToArray();
        _seqIdx = 0;
        _oneShotT = 0f;
        _comboIndex = index + 1;
        BeginSeqSegment();
        return true;
    }

    /// <summary>
    /// 起播当前段并算出「这段该占多久」：中间段只播到 comboLinkAt（后摇过半就接下一段），
    /// 最后一段完整播完（含收招），否则收刀会被切掉、看起来像砍一半就回 Idle。
    /// </summary>
    private void BeginSeqSegment()
    {
        _seqT = 0f;
        string clip = _seq[_seqIdx];
        float dur = Mathf.Max(0.15f, _actor.DurationOf(clip));
        bool last = _seqIdx >= _seq.Length - 1;
        _seqSpan = last ? dur : dur * Mathf.Clamp(comboLinkAt, 0.5f, 1f);
        // 序列里相邻两段同名几乎不会出现，但这里强制重播，避免 PlayClip 去重把它当成「没换」
        _actor.Play(clip, true);
        _lastClip = clip;
    }

    private void Turn(int newDir)
    {
        int d = newDir >= 0 ? 1 : -1;
        if (d == _dir) return;
        _dir = d;
        _turnLock = Mathf.Max(0.05f, turnCooldown);
        TurnCount++;
        if (alternateWalkRun) _fast = !_fast;   // 一趟走、下一趟跑
    }
}
