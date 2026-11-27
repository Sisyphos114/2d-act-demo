using System.Collections;
using UnityEngine;

/// <summary>
/// 机甲的火力挂件（导弹齐射 + 激光点阵拦截）。
///
/// 为什么不写进 SeedanceCombatBrain：
///   · 那个大脑是 6 个通用角色共用的，改它的攻击表映射会连带影响已经验收过的动作；
///   · 机甲的精灵现在只有本体动作（挥斩 / 膝击 / 驻立），**没有「开火」这一拍**，
///     所以开火不应该占一条攻击 clip，也不该和近战抢群体令牌；
///   · 做成独立组件后，导弹与点阵完全由代码驱动，与精灵帧彻底解耦。
///
/// 与大脑的协同只靠两条只读信息：Agent.IsCommitted（在出招/受击时不开火）、
/// Agent.Sense（有没有目标、多远、朝哪）。不写任何状态进大脑。
///
/// 红线：导弹与光点阵都是运行时 spawn 的独立实体，绝不烧进精灵帧。
/// </summary>
[DisallowMultipleComponent]
public class MechaOrdnance : MonoBehaviour
{
    [Header("引用（留空自动取）")]
    public EnemyAgentBase agent;
    public SeedanceActor actor;

    [Header("导弹")]
    [Tooltip("发射口相对机体的本地偏移（朝右时）。会按朝向自动镜像 x")]
    public Vector2 shoulderOffset = new Vector2(-0.10f, 1.42f);
    public float missileDamage = 14f;
    public float missileSpeed = 11f;
    [Tooltip("一次齐射几发")]
    public int missileBurst = 2;
    public float missileBurstGap = 0.13f;
    public float missileCooldown = 4.2f;
    [Tooltip("扇面散布（度）。0 = 完全同一条线")]
    public float missileSpreadDeg = 3.5f;

    [Header("开火条件")]
    public float fireRangeMin = 2.4f;
    public float fireRangeMax = 9.5f;
    [Tooltip("开火时给一点机体后退，弥补精灵里没有后坐这一拍")]
    public float recoilPush = 1.6f;

    [Header("激光点阵（拦截）")]
    public bool autoIntercept = true;
    [Tooltip("玩家投掷物进入这个半径就触发拦截")]
    public float interceptTriggerRadius = 2.8f;
    public float laserCooldown = 5.5f;
    public float laserDuration = 0.9f;
    public float laserForwardOffset = 0.55f;

    [Header("激光点阵（主动攻击）")]
    public bool offensiveLaser = true;
    public float offensiveLaserCooldown = 9.5f;

    private SeedanceActor _actor;
    private SpriteRenderer _sr;
    private Rigidbody2D _rb;
    private float _missileT;
    private float _laserT;
    private float _offensiveT;
    private float _scanT;
    private bool _busy;

    private int Dir
    {
        get { return (_sr != null && _sr.flipX) ? -1 : 1; }
    }

    private void Awake()
    {
        if (agent == null) agent = GetComponent<EnemyAgentBase>();
        if (actor == null) actor = GetComponent<SeedanceActor>();
        _sr = GetComponent<SpriteRenderer>();
        if (_sr == null) _sr = GetComponentInChildren<SpriteRenderer>(true);
        _rb = GetComponent<Rigidbody2D>();
    }

    private void OnEnable()
    {
        // 初始冷却各自错开，避免一进场就同时放两套技能
        _missileT = missileCooldown * 0.6f;
        _laserT = 0f;
        _offensiveT = offensiveLaserCooldown * 0.5f;
    }

    private void Update()
    {
        if (agent == null || !agent.IsAlive) return;
        float dt = Time.deltaTime;

        _missileT += dt;
        _laserT += dt;
        _offensiveT += dt;

        if (_busy) return;
        if (agent.IsCommitted) return;          // 出招 / 受击 / 破防时不插播

        if (autoIntercept && _laserT >= laserCooldown && ThreatIncoming())
        {
            _laserT = 0f;
            FireLaser();
            return;
        }

        if (offensiveLaser && _offensiveT >= offensiveLaserCooldown && CanSeeTargetInRange())
        {
            _offensiveT = 0f;
            FireLaser();
            return;
        }

        if (_missileT >= missileCooldown && CanSeeTargetInRange())
        {
            _missileT = 0f;
            StartCoroutine(MissileBurst());
        }
    }

    private bool CanSeeTargetInRange()
    {
        if (agent.Sense == null || !agent.Sense.HasTarget) return false;
        float d = agent.Sense.Dist;
        return d >= fireRangeMin && d <= fireRangeMax;
    }

    /// <summary>玩家阵营的投射物是否已经逼近机体（用于触发拦截）。</summary>
    private bool ThreatIncoming()
    {
        _scanT += Time.deltaTime;
        if (_scanT < 0.1f) return false;
        _scanT = 0f;

        int n = ProjectileRegistry.CountOf(ProjectileTeam.Player);
        if (n <= 0) return false;

        // 借注册表的拦截判定做一次「零半径扫描」是不行的（会真的打掉），
        // 这里只需要「有没有」，所以用一个成本极低的距离探测：临时遍历由 Registry 提供。
        return ProjectileRegistry.AnyWithin(transform.position, interceptTriggerRadius,
                                            ProjectileTeam.Player);
    }

    private IEnumerator MissileBurst()
    {
        _busy = true;
        for (int i = 0; i < Mathf.Max(1, missileBurst); i++)
        {
            FireOneMissile(i);
            yield return new WaitForSeconds(missileBurstGap);
        }
        _busy = false;
    }

    private void FireOneMissile(int index)
    {
        int dir = Dir;
        Vector2 offset = shoulderOffset;
        offset.x *= dir;
        Vector2 from = (Vector2)transform.position + offset;

        float spread = missileSpreadDeg * Mathf.Deg2Rad;
        // 用一条极短的虚拟枪管算发射点，避免两发弹在同一点生成后重叠
        from += new Vector2(Mathf.Cos(spread) * dir, Mathf.Sin(spread)) * (index * 0.16f);

        EnemyMissile.Spawn(from, dir, missileDamage, missileSpeed,
                           LayerMask.GetMask("Ground"), gameObject);

        // 后坐：精灵里没有这一拍，用一次轻微的物理反推补上（不改变动画）
        if (_rb != null && recoilPush > 0.01f)
            _rb.velocity = new Vector2(-dir * recoilPush, _rb.velocity.y);

        CombatFeedback.Whoosh(from);
    }

    /// <summary>铺一片点阵。对外公开，方便实机测试直接点亮。</summary>
    public void FireLaser()
    {
        MechaLaserGrid.Spawn(transform, Dir, laserDuration, laserForwardOffset);
    }
}
