using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 敌人血量组件：**所有敌人挂这一个，玩家就能打它，两条血条自动出现**。
/// 策划依据：Docs/敌人生命值系统策划案.md
///
/// 职责边界（很重要）：
///   本组件**不做任何 AI 决策**，只做"扣血 + 广播事件 + 死亡流程"。
///   战吼、受击反击这类"性格"由敌人自己的 AI 订阅 OnDamaged 实现 →
///   以后做一个"挨打只会后退"的杂兵，不用改这个类，不订阅事件就行。
///
/// 接入一个新敌人的 3 步：
///   1. 挂本组件，填 maxHp / displayName；要上屏幕顶部条就勾 showTopBar
///   2. （可选）订阅 OnDamaged / OnDeath 做自己的受击反应
///   3. 完成 —— 玩家连段靠 IDamageable 自动可打，头顶条自动生成
///
/// 事件：
///   OnDamaged(DamageInfo, hp01)  受击后（AI 用来做战吼/反击/硬直）
///   OnHealthChanged(hp01)        血量变化（血条用）
///   OnDeath                      死亡（死亡表现）
///   OnRevive                     复活（调试 / 重生用）
/// </summary>
[DisallowMultipleComponent]
public class EnemyHealth : MonoBehaviour, IDamageable
{
    [Header("身份")]
    [Tooltip("显示名，顶部血条用（如：臭企鹅）")]
    public string displayName = "敌人";

    [Header("血量")]
    public float maxHp = 100f;
    public float hp = 100f;

    [Header("受击")]
    [Tooltip("受击后无敌时间：0 = 每下都结算（ACT 常规，敌人不需要无敌帧）")]
    public float hitInvincible = 0f;
    [Tooltip("永久无敌（调试 / 剧情无敌用）。技能无敌请用 SetInvincibleFor(秒)，不要勾这里")]
    public bool invincible = false;
    [Tooltip("连段追打窗口（秒）：同一招的后续爪可以穿过自己上一爪给的受击无敌（同 PlayerStatusSim.chainHitWindow）")]
    public float chainHitWindow = 0.45f;

    [Header("血条")]
    [Tooltip("头顶血条（跟随角色，世界空间）")]
    public bool showWorldBar = true;
    [Tooltip("屏幕顶部血条（只给特殊 NPC / 首领勾，全局只显示最近的一个）")]
    public bool showTopBar = false;

    [Header("死亡")]
    [Tooltip("死亡时给 AI 发 OnEnemyDeath 消息，让它自己停下（不硬编码具体 AI 类型）")]
    public bool sendDeathMessage = true;
    [Tooltip("死亡时关闭所有碰撞体")]
    public bool disableCollidersOnDeath = true;
    [Tooltip("死亡时冻结刚体：关掉碰撞体后敌人会穿地一直往下掉，倒地动画就看不见了")]
    public bool freezeRigidbodyOnDeath = true;
    [Tooltip("精灵淡出时长（秒），0 = 不淡出")]
    public float fadeOutTime = 0.6f;
    [Tooltip("淡出后多久销毁（秒），<0 = 永不销毁（留尸体）")]
    public float destroyDelay = 3f;
    [Tooltip("死亡动画播放期间不淡出（秒）：由 AI 在 OnEnemyDeath 里用 SetDeathHold 设置")]
    public float deathHoldTime = 0f;

    /// <summary>由敌人的死亡表现（通常是 AI 播完倒地动作）告知"先别淡出，等这么久"。</summary>
    public void SetDeathHold(float seconds) { deathHoldTime = Mathf.Max(0f, seconds); }

    /// <summary>
    /// 伤害拦截器（格挡 / 防反用）。由 AI 在 Awake 里挂上，**在扣血之前**调用。
    /// 返回非 null 时直接作为 TakeDamage 的结果 —— 血量、削韧、受击硬直、卡肉全部不触发。
    /// </summary>
    [System.NonSerialized] public IDamageInterceptor interceptor;

    /// <summary>
    /// 按状态变化的受伤倍率（默认 1 = 全额）。由 AI 每帧写，用于「飞行期减伤 / Rest 全额」
    /// 这类护甲。为什么不走 IDamageInterceptor：DamageInfo 是 struct、按值传，
    /// 拦截器里改 info.damage 影响不了这里的扣血（2026-11-14 投弹手 B 阶段实测）。
    /// </summary>
    [System.NonSerialized] public float incomingDamageMul = 1f;

    // ---------------- 对外 ----------------
    public bool IsDead { get { return _dead; } }
    public float Hp01 { get { return maxHp <= 0f ? 0f : Mathf.Clamp01(hp / maxHp); } }
    public Transform Self { get { return transform; } }

    /// <summary>当前是否免伤（技能无敌 ∨ 永久无敌 ∨ 受击无敌）</summary>
    public bool IsInvincible { get { return invincible || _invulnLeft > 0f; } }

    /// <summary>技能无敌剩余（秒），HUD / 调试用</summary>
    public float InvincibleLeft { get { return Mathf.Max(0f, _invulnLeft); } }

    /// <summary>
    /// 给敌人挂一段无敌（技能释放期间用，例如企鹅哭泣）。
    /// 只延长不缩短：连call 取最大值，避免短无敌把长无敌覆盖掉。
    /// </summary>
    public void SetInvincibleFor(float seconds)
    {
        if (seconds <= 0f) return;
        _invulnLeft = Mathf.Max(_invulnLeft, seconds);
    }

    /// <summary>立即清除技能无敌（受击无敌也一并清）</summary>
    public void ClearInvincible() { _invulnLeft = 0f; }

    /// <summary>场景里所有活着的敌人（顶部条 / 小地图 / 击杀计数用）</summary>
    public static readonly List<EnemyHealth> All = new List<EnemyHealth>();

    public event Action<DamageInfo, float> OnDamaged;
    public event Action<float> OnHealthChanged;
    public event Action OnDeath;
    public event Action OnRevive;

    // ---------------- 内部 ----------------
    private bool _dead;
    private float _invulnLeft;
    private GameObject _chainSource;   // 上一次命中的来源（连段追打核对用）
    private float _chainUntil;         // 追打窗口截止（Time.time）
    private SpriteRenderer _sr;
    private Color _baseColor = Color.white;

    void Awake()
    {
        if (hp <= 0f) hp = maxHp;
        _sr = GetComponentInChildren<SpriteRenderer>();
        if (_sr != null) _baseColor = _sr.color;

        // 头顶血条自动生成，敌人侧不用手动挂
        if (showWorldBar && GetComponent<EnemyHealthBar>() == null)
            gameObject.AddComponent<EnemyHealthBar>();
    }

    void OnEnable()
    {
        if (!All.Contains(this)) All.Add(this);
    }

    void OnDisable()
    {
        All.Remove(this);
    }

    void Update()
    {
        if (_invulnLeft > 0f) _invulnLeft -= Time.deltaTime;
    }

    // ============================================================
    // 伤害结算
    // ============================================================
    /// <summary>正式入口（IDamageable）：带击退 / 击倒信息的伤害。</summary>
    public DamageResult TakeDamage(DamageInfo info)
    {
        if (_dead) return DamageResult.Ignored;
        if (info.damage <= 0f) return DamageResult.Ignored;

        // ⓪ 友伤过滤（2026-12-15）：主角与召唤物同属玩家方。
        //    主角的攻击判定用的是 LayerMask（轻攻击默认 ~0，会扫到所有层），
        //    光靠层分不开，所以在这一层统一按阵营挡掉，避免砍自己人。
        if (FactionMember.SameSide(info.source, gameObject)) return DamageResult.Ignored;

        // ① 先问拦截器（格挡 / 防反）。必须在无敌帧与扣血之前 ——
        //    格挡要的是"这一下根本不进结算"，而不是"扣了再补"。
        if (interceptor != null)
        {
            DamageResult? blocked = interceptor.InterceptDamage(info);
            if (blocked.HasValue) return blocked.Value;
        }

        // ② 状态护甲倍率（飞行减伤 / Rest 全额）。必须在扣血之前乘上，
        //    且要早于无敌帧判定，否则 OnDamaged 事件里读到的还是原始伤害。
        if (incomingDamageMul > 0f && Mathf.Abs(incomingDamageMul - 1f) > 0.001f)
            info.damage *= incomingDamageMul;
        if (info.damage <= 0f) return DamageResult.Ignored;

        if ((_invulnLeft > 0f || invincible) && !ChainHitAllowed(info)) return DamageResult.Dodged;

        // 命中点附近植被短时剧烈摇晃
        DecorWind.Pulse(transform.position, 1.6f);

        // 连段追打：只在第一段刷新无敌帧，否则后续爪会把自己锁在无敌里
        _chainSource = info.source;
        _chainUntil = Time.time + Mathf.Max(0f, chainHitWindow);

        hp = Mathf.Max(0f, hp - info.damage);
        if (hitInvincible > 0f && !info.chainHit) _invulnLeft = hitInvincible;

        OnHealthChanged?.Invoke(Hp01);
        OnDamaged?.Invoke(info, Hp01);

        if (hp <= 0f)
        {
            Die();
            return DamageResult.Killed;
        }
        return DamageResult.Applied;
    }

    /// <summary>
    /// 连段追打是否放行（同一来源、同一招的后续爪）。
    /// 与 PlayerStatusSim.ChainHitAllowed 同一口径：只穿"自己上一爪给的受击无敌"，
    /// 永久无敌（剧情/调试）与换了来源的攻击一律照常吃无敌帧。
    /// </summary>
    private bool ChainHitAllowed(DamageInfo info)
    {
        if (!info.chainHit) return false;
        if (invincible) return false;
        if (info.source == null || info.source != _chainSource) return false;
        if (Time.time > _chainUntil) return false;
        return _invulnLeft > 0f;
    }

    /// <summary>便捷重载：只要伤害数字（旧调用方 / 调试键用）。</summary>
    public void ApplyDamage(float damage)
    {
        DamageInfo info = new DamageInfo();
        info.damage = damage;
        info.hitstop = 0f;
        TakeDamage(info);
    }

    // ============================================================
    // 死亡 / 复活
    // ============================================================
    public void Die()
    {
        if (_dead) return;
        _dead = true;
        hp = 0f;

        OnHealthChanged?.Invoke(0f);
        OnDeath?.Invoke();

        // 让 AI 自己停（不依赖具体类型：PenguinNPCAI / 未来任何 AI 实现 OnEnemyDeath 即可）
        if (sendDeathMessage)
            SendMessage("OnEnemyDeath", SendMessageOptions.DontRequireReceiver);

        if (freezeRigidbodyOnDeath)
        {
            // 必须冻结：碰撞体关掉后重力会把尸体拖穿地面，倒地动画等于白播
            Rigidbody2D rb = GetComponent<Rigidbody2D>();
            if (rb != null)
            {
                rb.velocity = Vector2.zero;
                rb.simulated = false;
            }
        }

        if (disableCollidersOnDeath)
        {
            Collider2D[] cols = GetComponentsInChildren<Collider2D>(true);
            for (int i = 0; i < cols.Length; i++) cols[i].enabled = false;
        }

        // 先播死亡表现（AI 会通过 SetDeathHold 告诉我等多久），再淡出/销毁
        StartCoroutine(DeathRoutine());

        Debug.Log("[EnemyHealth] " + displayName + " 死亡");
    }

    private IEnumerator DeathRoutine()
    {
        if (deathHoldTime > 0f) yield return new WaitForSeconds(deathHoldTime);

        if (fadeOutTime > 0f && _sr != null)
        {
            Color c = _sr.color;
            float t = 0f;
            while (t < fadeOutTime)
            {
                t += Time.deltaTime;
                c.a = Mathf.Lerp(_baseColor.a, 0f, t / fadeOutTime);
                _sr.color = c;
                yield return null;
            }
            c.a = 0f;
            _sr.color = c;
        }

        if (destroyDelay >= 0f)
        {
            if (destroyDelay > 0f) yield return new WaitForSeconds(destroyDelay);
            Destroy(gameObject);
        }
    }

    /// <summary>复活（调试 / 重生用）：回血、恢复碰撞、恢复颜色。</summary>
    public void Revive(float ratio = 1f)
    {
        _dead = false;
        hp = maxHp * Mathf.Clamp01(ratio);
        _invulnLeft = 0f;

        Collider2D[] cols = GetComponentsInChildren<Collider2D>(true);
        for (int i = 0; i < cols.Length; i++) cols[i].enabled = true;

        if (_sr != null) _sr.color = _baseColor;
        OnHealthChanged?.Invoke(Hp01);
        OnRevive?.Invoke();
    }

    /// <summary>回满 + 清状态（模拟 / 调试用，旧 ResetCombat 的等价物）</summary>
    public void ResetFull()
    {
        _dead = false;
        hp = maxHp;
        _invulnLeft = 0f;
        if (_sr != null) _sr.color = _baseColor;
        OnHealthChanged?.Invoke(Hp01);
    }
}
