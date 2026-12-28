using UnityEngine;

/// <summary>
/// 敌人「战场感知」：把散落在玩家各个组件里的信息，整理成一份 AI 能直接读的快照。
///
/// 为什么单独一层：AI 最怕的是"每个怪各写一套 GetComponent + 判空"。
/// 统一在这里刷新一次，所有 Brain 都读同样的字段，行为才可比较、可调试。
///
/// 它是只读的 —— 不移动、不改血量、不下决策。
/// </summary>
[DisallowMultipleComponent]
public class EnemySense : MonoBehaviour
{
    [Header("感知")]
    [Tooltip("水平方向的发现半径（不含高度）")]
    public float sightRadius = 9f;
    [Tooltip("允许的高度差：玩家跳到高台上时不会追着往上扑")]
    public float sightHeight = 3f;

    [Header("刷新")]
    [Tooltip("目标丢失后仍记住最后位置的时长（秒）")]
    public float memoryTime = 2.5f;

    [Header("阵营（召唤物仇恨）")]
    [Tooltip("开着时：除了主角，还会把离得更近的玩家方召唤物当成目标")]
    public bool retargetAllies = true;
    [Tooltip("多久重新挑一次目标（秒）。太大反应迟钝，太小会来回横跳")]
    public float retargetInterval = 0.45f;
    [Tooltip("换目标的距离迟滞（世界单位）：新目标必须比当前目标近这么多才会换")]
    public float retargetHysteresis = 0.8f;
    [Tooltip("召唤物的感知距离倍数（相对 sightRadius）")]
    public float allySightScale = 1.2f;

    // ---------------- 对外只读快照 ----------------
    public bool HasTarget { get; private set; }
    /// <summary>玩家是否在视野内（有目标 且 没丢失）</summary>
    public bool TargetVisible { get; private set; }

    public Transform Player { get; private set; }
    public Vector3 PlayerPos { get; private set; }
    public Vector3 LastKnownPos { get; private set; }

    /// <summary>玩家相对我的水平差（目标 - 自身，右正左负）</summary>
    public float Dx { get; private set; }
    public float Dy { get; private set; }
    public float Dist { get; private set; }

    public float PlayerHp01 { get; private set; }
    public bool PlayerDead { get; private set; }
    public bool PlayerInvincible { get; private set; }
    /// <summary>玩家被击倒 / 大硬直：惩罚窗口</summary>
    public bool PlayerDown { get; private set; }

    /// <summary>玩家正在出招（轻攻击连段或重击）</summary>
    public bool PlayerAttacking { get; private set; }
    /// <summary>玩家处于出招前摇：威胁最大，也是闪避的最佳时机</summary>
    public bool PlayerStartup { get; private set; }
    /// <summary>玩家处于后摇：破绽，反打窗口</summary>
    public bool PlayerRecovery { get; private set; }
    public bool PlayerHeavyAttack { get; private set; }
    /// <summary>玩家的出招方向是否指向我</summary>
    public bool PlayerFacingMe { get; private set; }
    /// <summary>玩家是否在闪避（无敌帧期间打不中，别浪费招式）</summary>
    public bool PlayerDodging { get; private set; }

    /// <summary>破绽评分 0~1：击倒 &gt; 后摇 &gt; 前摇结束后的小间隙</summary>
    public float Vulnerability { get; private set; }

    /// <summary>距离威胁评分 0~1：玩家起手 + 朝向我 + 距离够近</summary>
    public float Threat { get; private set; }

    /// <summary>立刻会吃到的伤害（近似）：出招中且朝向我，越近越急</summary>
    public float IncomingUrgency { get; private set; }

    /// <summary>玩家碰撞体半宽：判定"够不够得着"时要算进去（不然体表还差半米就认为在射程内）</summary>
    public float PlayerHalfWidth { get; private set; }

    // ---------------- 内部 ----------------
    private LightAttackCombo _playerLight;
    private PlayerController _playerCtrl;
    private PlayerStatusSim _playerStatus;
    private float _lostTimer;
    private float _selfHalfWidth = 0.5f;
    private Collider2D _playerCol;
    private Transform _heroT;
    private float _retargetTimer;

    private void Awake()
    {
        var col = GetComponent<BoxCollider2D>();
        if (col != null) _selfHalfWidth = col.bounds.extents.x;
        ResolvePlayer();
    }

    /// <summary>由 Brain 每帧调用一次（Update 里）。</summary>
    public void Refresh()
    {
        if (Player == null) ResolvePlayer();

        if (retargetAllies)
        {
            _retargetTimer -= Time.deltaTime;
            if (_retargetTimer <= 0f) { _retargetTimer = Mathf.Max(0.1f, retargetInterval); Retarget(); }
        }

        if (Player == null)
        {
            HasTarget = false; TargetVisible = false;
            Dx = Dy = Dist = 0f;
            Vulnerability = Threat = IncomingUrgency = 0f;
            return;
        }

        PlayerPos = Player.position;
        Dx = PlayerPos.x - transform.position.x;
        Dy = PlayerPos.y - transform.position.y;
        Dist = Mathf.Max(0f, Mathf.Abs(Dx) - _selfHalfWidth);

        bool inBox = Mathf.Abs(Dx) <= sightRadius && Mathf.Abs(Dy) <= sightHeight;
        if (inBox)
        {
            HasTarget = true;
            TargetVisible = true;
            LastKnownPos = PlayerPos;
            _lostTimer = 0f;
        }
        else if (HasTarget)
        {
            // 脱离视野：记一段时间最后位置，用于"追到最后已知点"
            _lostTimer += Time.deltaTime;
            TargetVisible = false;
            if (_lostTimer > memoryTime) HasTarget = false;
        }

        RefreshPlayerCombat();
        ComputeScores();
    }

    /// <summary>外部强制指定目标（群体呼救 / 调试）</summary>
    public void SetTarget(Transform t)
    {
        Player = t;
        _lostTimer = 0f;
        if (t != null) { HasTarget = true; LastKnownPos = t.position; }
    }

    /// <summary>被同伴呼救：把目标位置记为最后已知点，没目标时也会朝那边警戒</summary>
    public void AlertAt(Vector3 pos)
    {
        if (Player != null) { HasTarget = true; LastKnownPos = pos; }
    }

    private void ResolvePlayer()
    {
        var hero = HeroTransform;
        if (hero == null) return;
        Bind(hero);
    }

    /// <summary>主角（标签 Player）。缓存一次，避免每个怪每帧 Find。</summary>
    private Transform HeroTransform
    {
        get
        {
            if (_heroT != null) return _heroT;
            GameObject go = GameObject.FindGameObjectWithTag("Player");
            if (go != null) _heroT = go.transform;
            return _heroT;
        }
    }

    /// <summary>切换目标时把「目标身上的表现组件」一并重绑，否则会拿前任的攻击/闪避状态做决策</summary>
    private void Bind(Transform t)
    {
        Player = t;
        _playerLight = t.GetComponent<LightAttackCombo>();
        _playerCtrl = t.GetComponent<PlayerController>();
        _playerStatus = t.GetComponent<PlayerStatusSim>();
        _playerCol = t.GetComponent<Collider2D>();
    }

    /// <summary>
    /// 重新挑目标：主角 与 玩家方召唤物 里取更近的那个。
    ///
    /// 摆在这里而不是各个 Brain 里，是因为所有怪（近战/远程/首领）都读同一份 _sense，
    /// 一处改完，30 种怪的行为一起生效，不会出现「加了新怪忘了接仇恨」。
    /// </summary>
    private void Retarget()
    {
        Transform hero = HeroTransform;
        Transform best = hero;
        float bestD = hero != null ? Mathf.Abs(hero.position.x - transform.position.x) : float.MaxValue;

        var ally = FactionMember.Nearest(transform.position, FactionId.Player,
                                         Mathf.Max(sightRadius, 1f) * Mathf.Max(0.1f, allySightScale), hero);
        if (ally != null && ally.IsAlive)
        {
            float d = Mathf.Abs(ally.transform.position.x - transform.position.x);
            // 迟滞：只有明显更近（差 retargetHysteresis 以上）才换，避免两个目标之间来回横跳
            if (d + retargetHysteresis < bestD) { best = ally.transform; bestD = d; }
        }

        if (best == null) return;
        if (best != Player)
        {
            Bind(best);
            HasTarget = true;
            LastKnownPos = best.position;
            _lostTimer = 0f;
        }
    }

    private void RefreshPlayerCombat()
    {
        if (_playerLight == null && Player != null) _playerLight = Player.GetComponent<LightAttackCombo>();
        if (_playerCtrl == null && Player != null) _playerCtrl = Player.GetComponent<PlayerController>();
        if (_playerStatus == null && Player != null) _playerStatus = Player.GetComponent<PlayerStatusSim>();

        PlayerHp01 = _playerStatus != null ? _playerStatus.Hp01 : 1f;
        PlayerDead = _playerStatus != null && _playerStatus.IsDead;
        PlayerDown = _playerStatus != null && (_playerStatus.IsKnockedDown || _playerStatus.HitStunLeft > 0.05f);
        PlayerInvincible = (_playerStatus != null && _playerStatus.IsInvincible)
                           || (_playerCtrl != null && _playerCtrl.IsInvincible);
        PlayerDodging = _playerCtrl != null && _playerCtrl.IsDodging;

        // 轻攻击三段：有连段状态机；重击：PlayerController 自己的 Strike 状态机
        bool lightAtk = _playerLight != null && _playerLight.IsAttacking;
        bool strike = _playerCtrl != null && _playerCtrl.IsStriking;

        PlayerAttacking = lightAtk || strike;
        PlayerStartup = (_playerLight != null && _playerLight.IsInStartup) || (_playerCtrl != null && _playerCtrl.IsStrikeStartup);
        PlayerRecovery = (_playerLight != null && _playerLight.IsInRecovery) || (_playerCtrl != null && _playerCtrl.IsStrikeRecovery);
        PlayerHeavyAttack = (_playerCtrl != null && _playerCtrl.IsStrikeHeavy)
                            || (_playerLight != null && _playerLight.CurrentStep >= 2);

        // 玩家「面向我」= 玩家朝向 与「玩家 → 我」的方向一致。
        // Dx = 玩家位置 − 我的位置（从我这指向玩家），所以「玩家 → 我」是 −Dx。
        //
        // ⚠ 2026-11-12 修正：旧写法 Mathf.Sign(Dx) == Mathf.Sign(face) 判的其实是
        // **「玩家背对我」**（玩家朝左、我在他左边时，face=−1、Dx=−1，被误判成面向我）。
        // 实测玩家贴着武士挥刀，PlayerFacingMe 全程 false → Threat 一直走"没在威胁我"那一支、
        // 闪避只拿 25% 权重、武士的防反永远不触发。所有 EnemyAgentBase 派生怪都受影响。
        int face = _playerCtrl != null ? _playerCtrl.LastDir : 1;
        PlayerFacingMe = (Mathf.Sign(Dx) * Mathf.Sign(face) < 0f) || Mathf.Abs(Dx) < 0.05f;

        if (_playerCol == null && Player != null) _playerCol = Player.GetComponent<Collider2D>();
        PlayerHalfWidth = _playerCol != null ? Mathf.Max(0.1f, _playerCol.bounds.extents.x) : 0.3f;
    }

    private void ComputeScores()
    {
        float dist01 = Mathf.Clamp01(Mathf.Abs(Dx) / Mathf.Max(0.5f, sightRadius));

        // 破绽：击倒最优先，其次后摇，再次"刚出招还没收回"
        float vuln = 0f;
        if (PlayerDown) vuln = 1f;
        else if (PlayerRecovery) vuln = 0.75f;
        else if (PlayerDodging) vuln = 0.5f;        // 玩家在闪避：等落点
        else if (!PlayerAttacking && Mathf.Abs(Dx) < 3.5f) vuln = 0.2f;
        Vulnerability = vuln;

        // 威胁：玩家正在出招 + 朝我 + 距离近
        float threat = 0f;
        if (PlayerAttacking && PlayerFacingMe)
        {
            threat = PlayerStartup ? 0.85f : 0.55f;
            threat *= Mathf.Clamp01(1.15f - dist01 * 1.6f);
        }
        else if (PlayerAttacking && !PlayerFacingMe)
        {
            threat = 0.15f * Mathf.Clamp01(1f - dist01);
        }
        Threat = Mathf.Clamp01(threat);

        IncomingUrgency = PlayerStartup && PlayerFacingMe
            ? Mathf.Clamp01(1.2f - dist01 * 2.2f)
            : 0f;
    }

    /// <summary>
    /// 是否在「某个距离档位」内（用于招式筛选）。
    ///
    /// **关键约束（2026-10-22 用户反馈「原地做攻击动作就能打到人」）**：
    /// 不靠位移的招式，选择距离上限被它的判定盒硬夹住 ——
    /// 最多只到 `Reach + 玩家半宽`，超出就根本选不出这一招，
    /// 从源头上杜绝"站在 3 米外砸空气却把人砸倒"。
    /// 冲撞 / 跳劈这类靠位移才能命中的招式才允许用 maxRange 做远距离选择条件。
    /// </summary>
    public bool InRange(AttackSpec spec)
    {
        if (spec == null) return false;
        if (Mathf.Abs(Dy) > 2.5f) return false;

        float d = Mathf.Abs(Dx);
        if (d < spec.minRange) return false;

        float cap = spec.maxRange;
        // 近战招式的 maxRange 被「判定盒真实够到距离」硬夹（否则会出现 6 米外原地挥刀命中）。
        // 远程招式（弓手）不适用这条 —— 它的伤害由飞行物在远处结算，判定盒不参与。
        if (!spec.IsGapCloser && !spec.ranged)
            cap = Mathf.Min(cap, spec.Reach + PlayerHalfWidth + 0.15f);

        if (d > cap) return false;

        // 跳劈：太远就老老实实走路，不要 7 米外一蹦贴脸
        if (spec.leapHeight > 0f && d > spec.leapMaxDist) return false;

        return true;
    }
}
