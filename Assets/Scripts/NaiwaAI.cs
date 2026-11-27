using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 奶蛙 AI 状态机（2026-11-13 实装，2026-11-14 改造 Dash）：Patrol → Stance → Dash → Laugh → Convert 传染。
///
/// 设计真源：Enemy/新角色动作设计_奶蛙与热气球投弹手.md 第一节。
///   · Dash 全程锁 Stance 末帧，位移由本组件推 rb.position，不出新素材。
///   · 2026-11-14 用户定：Dash 不再「冲到玩家身边就收招」，而是跑满整条突进路线，
///     对路线矩形内**所有** IDamageable 目标各结算一次重击（heavy + knockdown）。
///     路线 = 起点→当前位置，逐帧累积扫描，不会因帧率跳过中间目标。
///   · Laugh 每 chainDelay 扫描 contagionRadius，把范围内其它奶蛙拉进 Laugh（链式），
///     其它敌人挂 NaiwaConverted 做 SpriteRenderer 交叉淡入 + squash/stretch（不出变形素材）。
///   · 大笑可被受击打断（设计文档注意点 1），不是无敌锁。
///   · maxChainDepth 必须设上限，否则同化链会把整关刷满。
///
/// 与 SeedanceLocomotion 的关系：Patrol 态让巡逻组件跑；其余态禁用它，
/// 避免它在 LateUpdate 把 velocity.x / clip 抢回去（武士踩过这个坑）。
/// 受击 / 死亡不禁用而是 Suppress，让 Hurt / Death clip 能完整播完。
///
/// 边界（如实记录）：玩家没有 EnemyHealth，OverlapCircle 会跳过 →
/// 玩家同化（锁攻击/闪避、保留移动）本轮未实装，避免改动刚验收完的主角输入系统。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(SeedanceActor))]
public class NaiwaAI : MonoBehaviour
{
    public enum State { Patrol, Stance, Dash, Laugh, Dead }

    [Header("索敌 / 起手")]
    [Tooltip("玩家进入这个半径才起手（比 EnemySense.sightRadius 小，避免隔屏摆架势）")]
    public float aggroRadius = 4.5f;
    [Tooltip("摆架势时长。11-14 放慢：Stance 改 12f@8fps = 1.5s，这里对齐，让架势完整播完再突进")]
    public float stanceDuration = 1.5f;

    [Header("架势锁定突进（跑满整条路线）")]
    public float dashSpeed = 9f;
    public float dashDuration = 0.55f;

    [Header("突进重击：路线内所有目标各命中一次")]
    [Tooltip("单次重击伤害（heavy + knockdown + 削韧）")]
    public float dashDamage = 22f;
    [Tooltip("路线矩形在垂直方向的半高（世界单位），要覆盖站立目标")]
    public float dashHitHalfHeight = 1.8f;
    [Tooltip("路线两端各外扩，避免擦边目标漏判")]
    public float dashHitPadX = 0.7f;
    public float dashKnockbackX = 9f;
    public float dashKnockbackY = 4f;
    public float dashPoiseDamage = 30f;
    [Tooltip("重击卡肉（玩家侧生效；敌人侧由各自 AI 决定）")]
    public float dashHitstop = 0.20f;

    [Header("大笑 / 同化")]
    public float laughDuration = 3f;
    public float contagionRadius = 3.5f;
    public float chainDelay = 0.25f;
    [Tooltip("同化链最大层深，必须有限值")]
    public int maxChainDepth = 3;
    [Tooltip("一次大笑结束后多久才允许再次起手，避免原地无限循环")]
    public float cooldownAfterLaugh = 2.5f;

    public State CurState { get { return _state; } }
    public int Depth { get { return _depth; } }
    /// <summary>本组件触发的同化次数（验收读它，不含被别人拉进 Laugh 的奶蛙）。</summary>
    public int Conversions { get; private set; }
    /// <summary>状态切换次数（验收读它，确认不是卡在 Patrol）。</summary>
    public int Transitions { get; private set; }
    /// <summary>累计「突进重击」有效命中数（验收读它，确认路线内多目标都被打到）。</summary>
    public int DashHits { get; private set; }
    /// <summary>本次 Dash 的起点 x；路线扫描从它一路累到当前位置。</summary>
    public float DashStartX { get { return _dashStartX; } }
    /// <summary>Dash 起手瞬间锁定的方向（+1 右 / -1 左），全程不变；验收读它。</summary>
    public int DashDir { get; private set; }

    private SeedanceActor _actor;
    private SeedanceLocomotion _loco;
    private Rigidbody2D _rb;
    private EnemyHealth _hp;
    private EnemySense _sense;
    private AttackTelegraph _telegraph;
    private State _state = State.Patrol;
    private float _t;
    private float _chainT;
    private float _cooldown;
    private int _dir = 1;
    private int _depth;
    private bool _dead;
    private float _dashStartX;
    /// <summary>架势期方向死区（世界单位）：玩家几乎正上/正下时不改向，避免左右横跳。</summary>
    private const float AimDeadZone = 0.15f;
    private readonly HashSet<int> _dashHitIds = new HashSet<int>();

    private void Awake()
    {
        _actor = GetComponent<SeedanceActor>();
        _loco = GetComponent<SeedanceLocomotion>();
        _rb = GetComponent<Rigidbody2D>();
        _hp = GetComponent<EnemyHealth>();
        _sense = GetComponent<EnemySense>();
        if (_hp != null)
        {
            _hp.OnDamaged += HandleDamaged;
            _hp.OnDeath += HandleDeath;
            // 11-14 全线降帧后 Death 变成 20f@10fps = 2.0s，定格时长必须跟着走 clip，
            // 不能写死 1.7s（否则死亡动画播到一半就开始淡出）。
            float deathLen = _actor != null ? _actor.DurationOf("Death") : 0f;
            _hp.SetDeathHold(Mathf.Max(1.7f, deathLen));
        }

        // 攻击提示（2026-11-27 补）：摆架势那 1.5s 亮一颗红色星辉，玩家能读出「要突进了」。
        // 之前 Stance 只是站定换姿势，隔屏看几乎看不出要打人 —— 这就是「攻击提示特效没做」。
        // 星辉是运行时独立实体（AttackTelegraph），不烧进精灵帧。
        _telegraph = AttackTelegraph.Ensure(gameObject);
        if (_telegraph != null)
        {
            // 奶蛙体型矮（≈1.6u），默认 1.5/2.0 会亮出一颗 3u 的光斑盖住半个身子。
            _telegraph.Configure(new Vector2(0.90f, 0.52f), 0.95f, 1.25f,
                                 new Color(0.45f, 0.88f, 1f, 1f));
            // 轮廓含头顶气泡，按身高倍数算会到 3.3u → 按绝对尺寸封顶
            _telegraph.maxWorldSpan = 1.35f;
        }
    }

    private void OnDestroy()
    {
        if (_hp == null) return;
        _hp.OnDamaged -= HandleDamaged;
        _hp.OnDeath -= HandleDeath;
    }

    private void Update()
    {
        if (_dead || _actor == null || _rb == null) return;
        float dt = Time.deltaTime;
        if (dt <= 0f) return;
        if (_cooldown > 0f) _cooldown -= dt;

        switch (_state)
        {
            case State.Patrol:
                if (_loco != null && !_loco.enabled) _loco.enabled = true;
                if (_sense != null && _sense.HasTarget && _sense.Dist <= aggroRadius && _cooldown <= 0f)
                    Enter(State.Stance);
                break;

            case State.Stance:
                _t += dt;
                // 11-14 用户反馈「摆架势前冲偶尔往反方向冲」：原来 _dir 只在 Enter(Stance) 锁一次，
                // 而 FaceTowards 每帧按玩家实时位置翻朝向；1.5s 架势里玩家一绕后，画面已朝新方向、
                // 冲刺却仍按旧 _dir 走。改成架势期间每帧同步「逻辑方向 + 视觉朝向」，
                // 到 Enter(Dash) 才锁定，两者永远同源。
                _dir = AimDir();
                if (_actor != null) _actor.SetDir(_dir);
                if (_telegraph != null) _telegraph.SetFacing(_dir);   // 架势期一直对准玩家，光跟着翻
                _rb.velocity = new Vector2(0f, _rb.velocity.y);
                if (_t >= stanceDuration) Enter(State.Dash);
                break;

            case State.Dash:
                _t += dt;
                // 和 SeedanceLocomotion 同一个原因：贴地 Dynamic 刚体写 velocity.x 会被
                // 物理接触分离抵消，直接推 rb.position 才真的动。方向用锁定值，中途绝不掉头。
                _rb.position = new Vector2(_rb.position.x + DashDir * dashSpeed * dt, _rb.position.y);
                _rb.velocity = new Vector2(0f, _rb.velocity.y);
                // 路线 = 起点→当前位置，逐帧累积扫描；不因「贴到玩家」提前收招，
                // 否则路线后半段的目标永远吃不到这一下（11-14 用户定的「路线上所有」）。
                SweepDashHits();
                if (_t >= dashDuration) Enter(State.Laugh);
                break;

            case State.Laugh:
                _t += dt;
                _chainT += dt;
                _rb.velocity = new Vector2(0f, _rb.velocity.y);
                if (_chainT >= Mathf.Max(0.05f, chainDelay)) { _chainT = 0f; SpreadContagion(); }
                if (_t >= laughDuration)
                {
                    _cooldown = cooldownAfterLaugh;
                    Enter(State.Patrol);
                }
                break;
        }
    }

    private void Enter(State s)
    {
        if (_dead) return;
        // 任何状态切换先收光：星辉只在「架势 → 突进」这一段亮着，
        // 突进 / 大笑 / 巡逻期间还亮着就成了误导（玩家会以为还要再打一下）。
        if (_telegraph != null) _telegraph.Stop();
        _state = s;
        Transitions++;
        _t = 0f;
        _chainT = 0f;
        bool patrol = s == State.Patrol;
        if (_loco != null) _loco.enabled = patrol;

        switch (s)
        {
            case State.Patrol:
                _actor.Play(_actor.idleClip, true);
                break;
            case State.Stance:
                _dir = AimDir();
                if (_actor != null) _actor.SetDir(_dir);
                _actor.Play("Stance", true);
                // 架势全程亮红灯（重招），命中时刻 ≈ Dash 起手 → 光在起手瞬间自动收掉
                if (_telegraph != null) _telegraph.Begin(stanceDuration, true, _dir);
                break;
            case State.Dash:
                _dashStartX = _rb != null ? _rb.position.x : transform.position.x;
                DashDir = _dir;                  // 起手锁定，Dash 全程不再变
                _dashHitIds.Clear();
                _actor.HoldLastFrame("Stance");   // 架势全程锁定，不切 clip
                CombatFeedback.Whoosh(transform.position);
                break;
            case State.Laugh:
                if (_actor.HasClip("Laugh")) _actor.Play("Laugh", true);
                break;
        }
    }

    /// <summary>
    /// 求「当前该朝哪边冲」。优先读玩家 Transform 的**实时**位置（不是 sense 的快照，
    /// 玩家在 1.5s 架势里绕后会立刻反映），玩家丢失时用 LastKnownPos，再不行保持上次方向；
    /// |dx| &lt; AimDeadZone 时保持上次方向，避免玩家站在正上/正下时每帧左右横跳。
    /// </summary>
    private int AimDir()
    {
        if (_sense == null) return _dir;
        Transform p = _sense.Player;
        Vector3 target;
        if (p != null) target = p.position;
        else if (_sense.HasTarget) target = _sense.PlayerPos;
        else if (_sense.LastKnownPos != Vector3.zero) target = _sense.LastKnownPos;
        else return _dir;

        float selfX = _rb != null ? _rb.position.x : transform.position.x;
        float dx = target.x - selfX;
        if (Mathf.Abs(dx) < AimDeadZone) return _dir;
        return dx >= 0f ? 1 : -1;
    }

    /// <summary>
    /// 实机验收入口：强制回到 Patrol 并放开巡逻组件。
    /// 场景里玩家出生点就在 aggroRadius 内，Play 一跑就会起手，
    /// 不先归零就没法单独验收巡逻 / 跳跃（Editor 脚本用，正常游戏不调）。
    /// </summary>
    public void DebugForcePatrol()
    {
        if (_dead) return;
        _state = State.Patrol;
        _t = 0f;
        _chainT = 0f;
        _cooldown = 0f;
        if (_loco != null) { _loco.enabled = true; _loco.suppressTimer = 0f; }
        if (_actor != null) _actor.Play(_actor.idleClip, true);
    }

    /// <summary>被别的奶蛙同化：按层深进 Laugh，继续往下扩散。</summary>
    public void ForceLaugh(int depth)
    {
        if (_dead) return;
        _depth = Mathf.Min(depth, maxChainDepth);
        Enter(State.Laugh);
    }

    /// <summary>
    /// 沿「起点 → 当前位置」整条突进路线做矩形扫掠，对路线内**所有** IDamageable
    /// 各结算一次重击（heavy + knockdown）。逐帧累积调用：即使某帧位移很大、
    /// 或一次 Log 拖慢帧率，中间目标也不会被跳过（矩形是累积的，不是当帧的小框）。
    /// instanceID 去重，保证一个目标身上挂多个 collider 也只挨一下。
    /// </summary>
    private void SweepDashHits()
    {
        if (_rb == null || dashDamage <= 0f) return;
        float x0 = Mathf.Min(_dashStartX, _rb.position.x) - dashHitPadX;
        float x1 = Mathf.Max(_dashStartX, _rb.position.x) + dashHitPadX;
        if (x1 <= x0) return;

        Vector2 center = new Vector2((x0 + x1) * 0.5f, _rb.position.y);
        Vector2 size = new Vector2(x1 - x0, dashHitHalfHeight * 2f);
        Collider2D[] hits = Physics2D.OverlapBoxAll(center, size, 0f);
        for (int i = 0; i < hits.Length; i++)
        {
            Collider2D col = hits[i];
            if (col == null || col.gameObject == gameObject) continue;
            // 具体类型优先：Unity 各版本对「接口版 GetComponentInParent<T>」支持不一致，
            // 先查两个正式实现者，再留接口兜底，保证敌人 / 玩家 / 未来新单位都能命中。
            IDamageable target = null;
            EnemyHealth eh = col.GetComponentInParent<EnemyHealth>();
            if (eh != null) target = eh;
            if (target == null)
            {
                PlayerStatusSim ps = col.GetComponentInParent<PlayerStatusSim>();
                if (ps != null) target = ps;
            }
            if (target == null) target = col.GetComponentInParent<IDamageable>();
            if (target == null || target.IsDead || target.Self == null) continue;
            GameObject go = target.Self.gameObject;
            if (go == gameObject) continue;
            if (!_dashHitIds.Add(go.GetInstanceID())) continue;

            DamageInfo info = new DamageInfo();
            info.damage = dashDamage;
            info.poiseDamage = dashPoiseDamage;
            info.knockback = new Vector2(DashDir * dashKnockbackX, dashKnockbackY);
            info.knockdown = true;
            info.heavy = true;
            info.hitstop = dashHitstop;
            info.source = gameObject;

            DamageResult r = target.TakeDamage(info);
            // 火花只在真正结算时播；格挡 / 无敌 / 已死都不该冒火星。
            if (r == DamageResult.Applied || r == DamageResult.Killed)
            {
                DashHits++;
                CombatFeedback.Hit(go.transform.position, DashDir, 2);   // strength 2 = HitHeavy
            }
        }
    }

    private void SpreadContagion()
    {
        if (contagionRadius <= 0f) return;
        Collider2D[] hits = Physics2D.OverlapCircleAll(transform.position, contagionRadius);
        for (int i = 0; i < hits.Length; i++)
        {
            GameObject go = hits[i].gameObject;
            if (go == gameObject) continue;
            EnemyHealth hp = go.GetComponent<EnemyHealth>();
            if (hp == null || hp.IsDead) continue;      // 玩家 / 装饰物直接跳过

            NaiwaAI other = go.GetComponent<NaiwaAI>();
            if (other != null)
            {
                if (_depth >= maxChainDepth) continue;
                if (other._state != State.Laugh && !other._dead)
                {
                    other.ForceLaugh(_depth + 1);
                    Conversions++;
                }
                continue;
            }

            if (go.GetComponent<NaiwaConverted>() != null) continue;
            NaiwaConverted mark = go.AddComponent<NaiwaConverted>();
            mark.Init(_depth + 1);
            Conversions++;
        }
    }

    /// <summary>大笑可被玩家攻击打断：退出当前态 → 播 Hurt → 压制巡逻组件让 Hurt 播完。</summary>
    private void HandleDamaged(DamageInfo info, float dmg)
    {
        if (_dead) return;
        _state = State.Patrol;
        Transitions++;
        _t = 0f;
        _chainT = 0f;
        _cooldown = Mathf.Max(_cooldown, 0.8f);
        // 11-14 降帧后 Hurt 变成 16f@10fps = 1.6s；压制时长跟着 clip 走，
        // 否则巡逻组件 0.45s 就把 Hurt 抢回 Idle，看起来「受击一闪而过」。
        float hurtLen = _actor != null ? _actor.DurationOf("Hurt") : 0f;
        if (_loco != null) { _loco.enabled = true; _loco.Suppress(Mathf.Max(0.45f, hurtLen)); }
        if (_actor.HasClip("Hurt")) _actor.Play("Hurt", true);
    }

    private void HandleDeath()
    {
        if (_dead) return;
        _dead = true;
        _state = State.Dead;
        if (_loco != null) { _loco.enabled = true; _loco.Suppress(999f); }
        if (_actor != null && _actor.HasClip("Death")) _actor.Play("Death", true);
    }
}
