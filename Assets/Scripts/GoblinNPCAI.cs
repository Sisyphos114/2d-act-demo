using System.Collections;
using UnityEngine;

/// <summary>
/// 哥布林 AI（第一阶段普通敌人）：巡逻 → 发现玩家追击 → 突刺 → 受击 → 死亡。
///
/// 数值依据 Docs/PHASE1_落地对齐.md §2.3（普通敌人取中值）：
///   HP 50 · 攻击伤害 10~15（取 12）· 攻击前摇 0.4~0.7s（取 0.5）· 后摇 0.5~0.8s（取 0.55）
///   · 移动速度低于玩家。
///
/// 结构参照 PenguinNPCAI，但**故意做减法**：哥布林只有 5 个动作、没有 buff / 控制类技能，
/// 所以不抄那套「多意图优先级队列」，用 4 个显式状态 + 协程就够，改起来不容易出隐藏 bug。
/// 后面做「荒漠重甲掠夺者」时再从那套优先级队列里拿。
///
/// 与 EnemyHealth 的分工：血量 / 死亡流程 / 血条全在 EnemyHealth，本脚本只做决策与表现。
/// 受击 / 死亡通过订阅 EnemyHealth 的事件驱动；EnemyHealth.Die() 还会 SendMessage("OnEnemyDeath")，
/// 这里两个通道都接，用 _dead 去重（和 PenguinNPCAI 一样）。
/// </summary>
[RequireComponent(typeof(GoblinNPC))]
[RequireComponent(typeof(EnemyHealth))]
public class GoblinNPCAI : MonoBehaviour
{
    private enum State { Idle, Walk, Attack, Hurt, Dead }
    [Header("巡逻")]
    [Tooltip("以出生点为中心左右巡逻的半宽（世界单位）")]
    public float patrolHalfRange = 3f;
    public float idleDurationMin = 1.2f;
    public float idleDurationMax = 2.6f;

    [Header("追击")]
    [Tooltip("发现玩家的水平距离")]
    public float chaseRadius = 8f;
    [Tooltip("丢失目标的额外宽容距离（避免边界抖动）")]
    public float loseExtra = 2.5f;
    [Tooltip("低于玩家：策划要求普通敌人速度慢于主角")]
    public float walkSpeed = 1.6f;

    [Header("攻击 · 突刺")]
    public float attackRadius = 1.9f;
    public float attackCooldown = 2.2f;
    [Tooltip("伤害 10~15，取 12")]
    public float attackDamage = 12f;
    [Tooltip("前摇：策划 0.4~0.7s，取 0.5s（要能看懂即将出招，所以帧不能太少）")]
    public float attackWindup = 0.5f;
    [Tooltip("判定持续（这一小段时间内玩家在身前的攻击圈里就吃伤害）")]
    public float attackActive = 0.18f;
    [Tooltip("后摇：策划 0.5~0.8s，取 0.55s")]
    public float attackRecover = 0.55f;
    public float attackHitRange = 1.7f;
    [Tooltip("突刺的前冲速度（前摇结束瞬间给一下）")]
    public float attackLungeSpeed = 4.2f;
    public float attackKnockback = 3.5f;

    [Header("受击")]
    [Tooltip("受击硬直（不取消，只停手）")]
    public float hurtStun = 0.33f;
    public float hurtKnockback = 2.5f;

    [Header("死亡")]
    [Tooltip("Death 24 帧 @15fps = 1.6s，留一点余量再让 EnemyHealth 淡出")]
    public float deathHold = 1.85f;

    [Header("物理")]
    public float gravityScale = 4f;
    [Tooltip("掉出这个世界高度就销毁（防止被击退到地图外一直坠落）")]
    public float killY = -30f;

    // ---------------- 内部 ----------------
    private GoblinNPC _npc;
    private EnemyHealth _health;
    private Rigidbody2D _rb;
    private Transform _player;
    private PlayerStatusSim _playerStatus;

    private State _state = State.Idle;
    private float _stateTimer;
    private float _attackCdLeft;
    private bool _dead;
    private float _patrolOriginX;
    private int _patrolDir = 1;

    public bool IsDead { get { return _dead; } }
    private State CurrentState { get { return _state; } }   // CS0053 修：State 是 private，属性改 private（无外部引用）

    private void Awake()
    {
        _npc = GetComponent<GoblinNPC>();
        _health = GetComponent<EnemyHealth>();
        _rb = GetComponent<Rigidbody2D>();
        if (_rb != null) _rb.gravityScale = gravityScale;
        _patrolOriginX = transform.position.x;
        _stateTimer = Random.Range(idleDurationMin, idleDurationMax);
    }

    private void OnEnable()
    {
        if (_health != null)
        {
            _health.OnDamaged += HandleDamaged;
            _health.OnDeath += HandleDeath;
        }
    }

    private void OnDisable()
    {
        if (_health != null)
        {
            _health.OnDamaged -= HandleDamaged;
            _health.OnDeath -= HandleDeath;
        }
    }

    private void Start()
    {
        ResolvePlayer();
    }

    private void ResolvePlayer()
    {
        if (_player != null) return;
        GameObject go = GameObject.FindGameObjectWithTag("Player");
        if (go == null) return;
        _player = go.transform;
        _playerStatus = go.GetComponent<PlayerStatusSim>();
    }

    private void Update()
    {
        if (_dead) return;
        if (transform.position.y < killY) { Destroy(gameObject); return; }

        if (_attackCdLeft > 0f) _attackCdLeft -= Time.deltaTime;
        ResolvePlayer();

        switch (_state)
        {
            case State.Idle: TickIdle(); break;
            case State.Walk: TickWalk(); break;
            // Attack / Hurt 由协程驱动，这里不出决策
        }
    }

    // ============================================================
    // 决策
    // ============================================================
    private void TickIdle()
    {
        Stop();

        if (PlayerInRange(chaseRadius)) { EnterChase(); return; }

        _stateTimer -= Time.deltaTime;
        if (_stateTimer > 0f) return;

        // 巡逻：在出生点左右来回走
        if (Mathf.Abs(transform.position.x - _patrolOriginX) > patrolHalfRange)
            _patrolDir = transform.position.x > _patrolOriginX ? -1 : 1;

        _state = State.Walk;
        _stateTimer = Random.Range(1.2f, 2.4f);
        _npc.SetAction(GoblinNPC.ActionId.Walk);
        _npc.SetDir(_patrolDir);
    }

    private void TickWalk()
    {
        // 发现玩家 → 立刻转追击
        if (PlayerInRange(chaseRadius)) { EnterChase(); return; }

        float dx = transform.position.x - _patrolOriginX;
        if (Mathf.Abs(dx) > patrolHalfRange) _patrolDir = dx > 0f ? -1 : 1;
        _npc.SetDir(_patrolDir);
        Move(_patrolDir * walkSpeed * 0.65f);

        _stateTimer -= Time.deltaTime;
        if (_stateTimer <= 0f) EnterIdle();
    }

    private void EnterChase()
    {
        if (_player == null) { EnterIdle(); return; }

        float dx = _player.position.x - transform.position.x;
        float dist = Mathf.Abs(dx);
        _npc.SetDir(dx >= 0f ? 1 : -1);

        // 进入攻击距离且冷却好了 → 突刺
        if (dist <= attackRadius && _attackCdLeft <= 0f && Mathf.Abs(_player.position.y - transform.position.y) < 2f)
        {
            StartCoroutine(AttackRoutine());
            return;
        }

        if (dist > chaseRadius + loseExtra)
        {
            EnterIdle();
            return;
        }

        _state = State.Walk;
        _npc.SetAction(GoblinNPC.ActionId.Walk);
        // 贴到攻击距离就不再往前挤，避免推着玩家走
        if (dist > attackRadius * 0.9f) Move(Mathf.Sign(dx) * walkSpeed);
        else Stop();
    }

    private void EnterIdle()
    {
        _state = State.Idle;
        _stateTimer = Random.Range(idleDurationMin, idleDurationMax);
        _npc.SetAction(GoblinNPC.ActionId.Idle);
        Stop();
    }

    // ============================================================
    // 攻击（协程：前摇 → 判定 → 后摇）
    // ============================================================
    private IEnumerator AttackRoutine()
    {
        _state = State.Attack;
        _attackCdLeft = attackCooldown;
        _npc.SetAction(GoblinNPC.ActionId.Attack);
        Stop();

        // 前摇：留给玩家闪避的窗口，期间可以被打断（HandleDamaged 会把 _state 改成 Hurt）
        float t = 0f;
        while (t < attackWindup)
        {
            if (_state != State.Attack || _dead) yield break;
            t += Time.deltaTime;
            yield return null;
        }

        // 前冲一下 + 判定
        int dirSign = _npc.dir >= 0 ? 1 : -1;
        if (_rb != null) _rb.velocity = new Vector2(dirSign * attackLungeSpeed, _rb.velocity.y);
        DealDamageIfHit(dirSign);

        t = 0f;
        while (t < attackActive + attackRecover)
        {
            if (_state != State.Attack || _dead) yield break;
            t += Time.deltaTime;
            if (_state == State.Attack && t > attackActive) Stop();
            yield return null;
        }

        _state = State.Idle;
        _stateTimer = 0.2f;
        _npc.SetAction(GoblinNPC.ActionId.Idle);
    }

    private void DealDamageIfHit(int dirSign)
    {
        if (_player == null) return;
        if (_playerStatus == null) _playerStatus = _player.GetComponent<PlayerStatusSim>();
        if (_playerStatus == null) return;

        Vector3 d = _player.position - transform.position;
        if (Mathf.Abs(d.x) > attackHitRange || Mathf.Abs(d.y) > 1.6f) return;
        if (Mathf.Sign(d.x) != dirSign) return;   // 只打身前

        DamageInfo info = DamageInfo.Basic(attackDamage, dirSign, attackKnockback, 2.2f);
        info.source = gameObject;
        _playerStatus.TakeDamage(info);
    }

    // ============================================================
    // 受击 / 死亡
    // ============================================================
    private void HandleDamaged(DamageInfo info, float hp01)
    {
        if (_dead) return;
        // 死亡当帧不再播受击
        if (_health != null && _health.IsDead) return;

        StopCoroutineSafe();
        Stop();
        _state = State.Hurt;
        _npc.SetAction(GoblinNPC.ActionId.Hurt);

        // 朝击退的反方向（保持面向玩家一侧）
        if (_player != null) _npc.SetDir(_player.position.x >= transform.position.x ? 1 : -1);

        if (_rb != null && info.knockback.sqrMagnitude > 0.01f)
        {
            float kx = Mathf.Abs(info.knockback.x) > 0.1f ? info.knockback.x : (-_npc.dir * hurtKnockback);
            _rb.velocity = new Vector2(kx, Mathf.Max(info.knockback.y, 0f));
        }

        StartCoroutine(HurtRoutine());
    }

    private IEnumerator HurtRoutine()
    {
        yield return new WaitForSeconds(hurtStun);
        if (_dead) yield break;
        _state = State.Idle;
        _stateTimer = 0.15f;
        _npc.SetAction(GoblinNPC.ActionId.Idle);
    }

    /// <summary>EnemyHealth.Die() 会 SendMessage("OnEnemyDeath")，这里兜底（与 OnDeath 双通道）。</summary>
    private void OnEnemyDeath() { HandleDeath(); }

    private void HandleDeath()
    {
        if (_dead) return;
        _dead = true;
        StopAllCoroutines();
        _state = State.Dead;
        Stop();

        _npc.SetAction(GoblinNPC.ActionId.Death);
        if (_health != null) _health.SetDeathHold(deathHold);   // 让 EnemyHealth 等倒地动画播完再淡出
    }

    // ============================================================
    private bool PlayerInRange(float r)
    {
        if (_player == null) return false;
        Vector3 d = _player.position - transform.position;
        return Mathf.Abs(d.x) <= r && Mathf.Abs(d.y) <= 3f;
    }

    private void Move(float vx)
    {
        if (_rb == null) return;
        _rb.velocity = new Vector2(vx, _rb.velocity.y);
    }

    private void Stop()
    {
        if (_rb == null) return;
        _rb.velocity = new Vector2(0f, _rb.velocity.y);
    }

    private void StopCoroutineSafe()
    {
        StopAllCoroutines();
    }
}
