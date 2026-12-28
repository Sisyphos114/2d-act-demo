using System;
using System.Collections;
using UnityEngine;

/// <summary>伤害信息包：所有打到玩家身上的伤害都走这一个结构。</summary>
public struct DamageInfo
{
    public float damage;
    /// <summary>击退速度（世界单位/秒，x 已含方向）</summary>
    public Vector2 knockback;
    /// <summary>true → 播 HeavyHit 并进入击倒；false → 播 Hit</summary>
    public bool knockdown;
    /// <summary>
    /// true → 重击（三段连击的终结段 / 蓄力 ≥ 2s 的重击）。
    /// 敌人侧据此播更长的受击硬直、吃更大的击退，是「重击击退」的唯一判据。
    /// </summary>
    public bool heavy;
    public float hitstop;
    public GameObject source;

    /// <summary>
    /// 削韧值：打在敌人身上会累计到 EnemyPoise，满则破防（Stagger）。
    /// 由攻击方填（轻攻击 5/7/20，蓄力重击 30），玩家受击时无意义。
    /// </summary>
    public float poiseDamage;

    /// <summary>
    /// 同一招式的后续段（三连抓的第 2/3 爪、多段连击的后续拍）。
    /// true 时：可以穿过「这一招自己上一次命中给的受击无敌」，但**不刷新硬直、不刷新无敌**。
    /// 由攻击方在 AttackSpec.hitCount &gt; 1 时对第 2 段起置位（EnemyAgentBase.DefaultMeleeHit）。
    /// </summary>
    public bool chainHit;

    public static DamageInfo Basic(float dmg, int dirSign, float kx = 3.5f, float ky = 2.5f,
                                   float hitstop = 0f)
    {
        DamageInfo d = new DamageInfo();
        d.damage = dmg;
        d.knockback = new Vector2(dirSign * kx, ky);
        d.knockdown = false;
        d.heavy = false;
        // 0 = 不指定，由 PlayerStatusSim 按伤害分级兜底（小伤害 0.08 / 大伤害到 0.25）。
        // 精英怪的特殊技能应该在 AttackSpec.hitstop 里显式给值，不走兜底。
        d.hitstop = hitstop;
        d.source = null;
        d.chainHit = false;
        return d;
    }
}

public enum DamageResult
{
    Ignored,   // 已死亡，不再结算
    Dodged,    // 无敌帧 / 闪避帧内，免伤
    Blocked,   // 被格挡（武士防反：架刀挡下，伤害归零，格挡方顺势反击）
    Applied,   // 正常受击
    Killed     // 本次伤害致死
}

/// <summary>
/// 主角生命值 / 受击 / 击倒 / 死亡重生。
///
/// 【历史说明】本文件原为「模拟存根」，因为企鹅的两条逻辑（玩家血量 &lt;50% 概率催眠、
/// 玩家被击倒必催眠）先于正式战斗系统落地。现在它已成正式模块，但**类名保持不变**：
/// PenguinNPCAI / CombatSimDebug 都用 GetComponent&lt;PlayerStatusSim&gt;() 拿引用，
/// 改名会同时断掉代码引用与场景里已序列化的组件。
///
/// 对外接口：
///   Hp01 / IsHpBelow(ratio)     血量比例（企鹅催眠判定用）
///   IsKnockedDown               是否处于击倒（企鹅必催眠判定用）
///   IsDead / IsInvincible / HitStunLeft / CanDodgeCancel
///   TakeDamage(DamageInfo)      正式伤害入口（推荐）
///   TakeDamage(float)           兼容旧调用，等价于 DamageInfo.Basic
///   Knockdown() / Die() / Respawn() / Heal() / ResetFull()
///
/// 事件：
///   OnDamaged(float)            旧接口（只给数值），CombatSimDebug 兼容
///   OnHit(DamageInfo)           新接口（带击退/来源）
///   OnKnockdown / OnKnockdownEnd
///   OnDeath / OnRespawn
///
/// 硬直来源：动画本身。Hit_* / HeavyHit_* 状态只有 exitTime→Idle 一条出边，
/// 状态机层面天然硬锁，脚本不用额外屏蔽输入；这里只负责计时与"0.25s 后可闪避取消"。
/// </summary>
[RequireComponent(typeof(Animator))]
public class PlayerStatusSim : MonoBehaviour, IDamageable
{
    [Header("血量")]
    [Tooltip("最大血量")]
    public float maxHp = 100f;
    [Tooltip("当前血量")]
    public float hp = 100f;

    [Header("受击")]
    [Tooltip("受击后无敌时间（秒）：期间再被打只算免伤")]
    public float hitInvincibleTime = 0.55f;
    [Tooltip("受击硬直（秒）：Hit 动画全长 1.067s，这里取 1.05")]
    public float hitStunTime = 1.05f;
    [Tooltip("受击后多久允许用闪避取消硬直（秒）")]
    public float dodgeCancelAfter = 0.25f;
    [Tooltip("连段追打窗口（秒）：同一招的后续爪在这段时间内可以穿过自己上一爪给的受击无敌。\n" +
             "要比招式内两拍之间的间隔大、比 0.55s 受击无敌小。三连抓实测两爪间隔 0.167s（+卡肉），取 0.45 够宽")]
    public float chainHitWindow = 0.45f;
    [Tooltip("受伤卡肉：小伤害的保底时长（秒）。攻击方在 DamageInfo.hitstop 里填了值就用它的")]
    public float hurtHitstop = 0.08f;
    [Tooltip("受伤卡肉：大伤害的上限（秒）。按 damage 在 [hurtHitstopDamageLow, hurtHitstopDamageHigh] 之间线性插值")]
    public float hurtHitstopMax = 0.25f;
    [Tooltip("算作「小伤害」的阈值：低于它只吃 hurtHitstop")]
    public float hurtHitstopDamageLow = 10f;
    [Tooltip("算作「大伤害」的阈值：到它就吃 hurtHitstopMax（精英怪跳砸 / 冲撞落在这里）")]
    public float hurtHitstopDamageHigh = 30f;

    [Header("击倒")]
    [Tooltip("击倒阶段时长：到点强制起身（HeavyHit 动画有 3s，不等它播完）")]
    public float knockdownDuration = 1.6f;
    [Tooltip("击倒后的无敌时长（含起身保护 0.2s）")]
    public float knockdownInvincible = 1.8f;
    [Tooltip("[旧字段·保留] 击倒后自动回血复活。正式版请保持 false，死亡走 Death→Respawn")]
    public bool autoReviveAfterKnockdown = false;
    [Range(0f, 1f)]
    public float reviveHpRatio = 0.3f;

    [Header("减益 · 悲伤（企鹅哭泣）")]
    [Tooltip("减攻击倍率下限保护：0 = 可降到 0 伤害（不建议），一般 0.2~1")]
    [Range(0f, 1f)] public float minAttackMul = 0.2f;

    [Header("控制 · 催眠（臭企鹅）")]
    [Tooltip("催眠结束后给玩家的短暂无敌（防止刚醒就吃一发飞踢）")]
    public float dazeRecoverInvincible = 0.5f;
    [Tooltip("催眠期间允许用闪避挣脱（动作游戏惯例：控制类效果要留反制手段）。" +
             "开关在这里，实际触发点是 PlayerController.TryStartDodge —— 闪避起手那一刻清掉控制")]
    public bool dazeCanDodgeBreak = true;

    [Header("催眠叠层（被同化成臭企鹅的蓄积值）")]
    [Tooltip("被催眠「成功」（自然走完、没有闪避挣脱）一次加一层。中途挣脱不计层。")]
    public int hypnoStacks;
    [Tooltip("满这么多层就变身成臭企鹅")]
    public int hypnoStacksMax = 3;
    [Tooltip("叠层自然衰减：超过这么多秒没再被催眠就掉一层（0 = 永不衰减，永久累积）")]
    public float hypnoStackDecay = 0f;
    [Tooltip("变身恢复后的免疫时长：这段时间内催眠无效，避免刚变回来就被连着再控 3 次")]
    public float hypnoImmuneAfterRecover = 3f;

    /// <summary>叠层变化回调（参数 = 当前层数）。UI 靠它点亮紫圈。</summary>
    public event System.Action<int> OnHypnoStackChanged;

    [Header("死亡 / 重生")]
    [Tooltip("死亡动画时长（Death_* 全长 1.8s）")]
    public float deathDuration = 1.8f;
    [Tooltip("重生后的无敌时长")]
    public float respawnInvincibleTime = 2.0f;
    [Tooltip("掉出这个高度直接判死（地面 Composite 只覆盖 x∈[-22,-3.95]，被打飞出界会无限下落）")]
    public float outOfBoundsY = -20f;
    [Tooltip("死亡后自动重生（Demo 用；正式版接检查点）")]
    public bool autoRespawn = true;

    // ---------------- 对外状态 ----------------
    /// <summary>血量比例 0~1（敌方判定「低于 50%」用这个）</summary>
    public float Hp01 { get { return maxHp <= 0f ? 0f : Mathf.Clamp01(hp / maxHp); } }
    /// <summary>是否处于击倒（企鹅「玩家被击倒必催眠」读这个；死亡时为 false）</summary>
    public bool IsKnockedDown { get { return _knockTimer > 0f; } }
    public bool IsDead { get { return _dead; } }
    /// <summary>受击硬直剩余（供 PlayerController 做输入锁）</summary>
    public float HitStunLeft { get { return _hitElapsed > 0f ? Mathf.Max(0f, hitStunTime - _hitElapsed) : 0f; } }
    /// <summary>受击后是否已过了「可闪避取消」的门槛</summary>
    public bool CanDodgeCancel { get { return _hitElapsed <= 0f || _hitElapsed >= dodgeCancelAfter; } }
    /// <summary>当前是否免伤（击倒 ∨ 受击无敌 ∨ 重生无敌 ∨ 闪避无敌帧）</summary>
    public bool IsInvincible
    {
        get
        {
            // 倒地（击倒）期间一律免伤：人躺在地上还能被踢是明确的 bug 感受。
            // 这里显式判 _knockTimer，而不是只靠 _invulnLeft —— 后者会被受击流程重写成 hitInvincibleTime，
            // 一旦某个入口漏了取 max，倒地保护就悄悄没了。
            if (_knockTimer > 0f) return true;
            if (_invulnLeft > 0f || _respawnInvulnLeft > 0f) return true;
            if (_pc != null && _pc.IsInvincible) return true;
            return false;
        }
    }
    public bool IsHpBelow(float ratio) { return Hp01 < ratio; }

    /// <summary>
    /// 连段追打是否放行（只对「同一来源、同一招的后续爪」生效）。
    ///
    /// 为什么需要：受击无敌 0.55s，而三连抓的两爪只隔 0.167s —— 不放行的话后两爪全被判成免伤，
    /// 表现就是"狼人抓三下，只有第一下有卡肉/掉血"。但不能无脑放行，下面几种情况必须挡住：
    ///   · 玩家翻滚/闪避的无敌帧 → 躲开了就是躲开了，不能被同一招继续追打；
    ///   · 击倒（躺地免伤）与重生保护 → 这两样是保命机制，任何招式都不许穿；
    ///   · 换了来源（另一只怪、另一招）→ 那是新的攻击，该重新走无敌判定。
    /// </summary>
    private bool ChainHitAllowed(DamageInfo info)
    {
        if (!info.chainHit) return false;
        if (info.source == null || info.source != _chainSource) return false;
        if (_knockTimer > 0f || _respawnInvulnLeft > 0f) return false;
        if (_pc != null && _pc.IsInvincible) return false;
        if (_invulnLeft <= 0f) return true;   // 本来就没有受击无敌：正常结算
        return _hitElapsed > 0f && _hitElapsed <= chainHitWindow;
    }

    // ---------------- 控制：催眠（臭企鹅） ----------------
    /// <summary>
    /// 催眠剩余时间 > 0 = 玩家被控制中：不能走、不能跳、不能攻击，但**可以闪避挣脱**
    /// （dazeCanDodgeBreak）。实现上不新造一套输入锁，而是每帧续写 PlayerController.hurtLockTimer
    /// —— 那个变量本来就是「吞掉移动/跳跃/Strike 输入」的统一入口。
    /// </summary>
    public bool IsDazed { get { return _dazeLeft > 0f; } }
    public float DazeLeft { get { return Mathf.Max(0f, _dazeLeft); } }
    /// <summary>是否禁止主动攻击（轻攻击 / Strike / 跳跃用）：死亡 / 催眠 / 变身成企鹅 时为 true</summary>
    public bool IsActionLocked { get { return _dead || _dazeLeft > 0f || possessLock; } }

    /// <summary>变身成臭企鹅期间由 HypnoPossession 写 true：禁主动攻击、禁跳跃</summary>
    [System.NonSerialized] public bool possessLock;

    /// <summary>给一段无敌（变身恢复时用，防止刚恢复就吃一发飞踢）</summary>
    public void GrantInvincible(float seconds)
    {
        if (seconds <= 0f) return;
        _invulnLeft = Mathf.Max(_invulnLeft, seconds);
    }

    /// <summary>
    /// 施放催眠：duration 秒内玩家失控。重复施放取更长的那个，不会叠加。
    /// 注意这是「控制」不是「硬直」：不无敌、不扣血、击退照常（被同伴打飞就会提前清醒，
    /// 因为离企鹅远了看不见——这里不做打断判定，保持简单）。
    /// </summary>
    public void ApplyDaze(float duration)
    {
        if (_dead || duration <= 0f || IsSuperArmor) return;   // 霸体期间不被控
        // 变身恢复后的免疫期：催眠直接无效（否则刚变回来又被三连控，玩家没有喘息窗口）
        if (_hypnoImmuneLeft > 0f)
        {
            Debug.Log("[PlayerStatus] 催眠被免疫（剩余 " + _hypnoImmuneLeft.ToString("0.#") + "s）");
            return;
        }
        if (_dazeLeft <= 0f)
            Debug.Log("[PlayerStatus] 催眠：玩家失控 " + duration.ToString("0.##") + "s");
        _dazeLeft = Mathf.Max(_dazeLeft, duration);
        if (_pc != null) _pc.hurtLockTimer = Mathf.Max(_pc.hurtLockTimer, _dazeLeft);
    }

    // ---------------- 霸体免伤（完美闪避奖励） ----------------
    /// <summary>霸体免伤是否生效：期间不掉血、不被击退、不进受击硬直、不被催眠</summary>
    public bool IsSuperArmor { get { return Time.unscaledTime < _superArmorUntil; } }
    /// <summary>剩余秒数（HUD / 调试用）</summary>
    public float SuperArmorLeft { get { return Mathf.Max(0f, _superArmorUntil - Time.unscaledTime); } }
    /// <summary>授予一段霸体免伤；重复调用取更晚的到期时刻，不会互相缩短</summary>
    public void GrantSuperArmor(float seconds)
    {
        _superArmorUntil = Mathf.Max(_superArmorUntil, Time.unscaledTime + Mathf.Max(0f, seconds));
    }

    /// <summary>强制解除催眠（闪避挣脱 / 重生 / 调试）</summary>
    public void ClearDaze()
    {
        if (_dazeLeft <= 0f) return;
        _dazeLeft = 0f;
        // 只清掉自己写进去的那部分锁：受击硬直（_hitElapsed > 0）不能被顺手解掉
        if (_pc != null && _hitElapsed <= 0f) _pc.hurtLockTimer = 0f;
        _invulnLeft = Mathf.Max(_invulnLeft, dazeRecoverInvincible);
        Debug.Log("[PlayerStatus] 催眠解除：玩家恢复行动");
    }

    // ---------------- 催眠叠层（被同化成臭企鹅的蓄积） ----------------
    /// <summary>当前叠层（0 ~ HypnoStacksMax）</summary>
    public int HypnoStacks { get { return hypnoStacks; } }
    public int HypnoStacksMax { get { return Mathf.Max(1, hypnoStacksMax); } }
    /// <summary>叠满了 —— 该变身了</summary>
    public bool HypnoFull { get { return hypnoStacks >= HypnoStacksMax; } }
    /// <summary>变身恢复后的短期免疫（期间 ApplyDaze 无效）</summary>
    public bool HypnoImmune { get { return _hypnoImmuneLeft > 0f; } }
    public float HypnoImmuneLeft { get { return Mathf.Max(0f, _hypnoImmuneLeft); } }

    /// <summary>加层。只在「催眠自然走完」时调用 —— 闪避挣脱不计层。</summary>
    public void AddHypnoStack(int n = 1)
    {
        if (n <= 0) return;
        int before = hypnoStacks;
        hypnoStacks = Mathf.Clamp(hypnoStacks + n, 0, HypnoStacksMax);
        _hypnoDecayTimer = 0f;
        if (hypnoStacks != before && OnHypnoStackChanged != null)
            OnHypnoStackChanged(hypnoStacks);
    }

    /// <summary>清空叠层（变身结束 / 重生）</summary>
    public void ClearHypnoStacks()
    {
        if (hypnoStacks == 0) return;
        hypnoStacks = 0;
        _hypnoDecayTimer = 0f;
        if (OnHypnoStackChanged != null) OnHypnoStackChanged(0);
    }

    /// <summary>给一段催眠免疫（变身恢复后调用，避免刚变回来就被连着控 3 次）</summary>
    public void GrantHypnoImmunity(float seconds)
    {
        if (seconds <= 0f) return;
        _hypnoImmuneLeft = Mathf.Max(_hypnoImmuneLeft, seconds);
    }

    // ---------------- 攻击力减益（企鹅哭泣的「悲伤」debuff） ----------------
    /// <summary>
    /// 当前攻击力倍率：1 = 无减益。轻攻击结算时乘这个值
    /// （LightAttackCombo.DoHitCheck），所以 debuff 掉的是"打出去的伤害"，不是面板数字。
    /// </summary>
    public float AttackMul { get { return _atkDebuffLeft > 0f ? _atkDebuffMul : 1f; } }
    /// <summary>减益剩余时间（秒）</summary>
    public float AttackDebuffLeft { get { return Mathf.Max(0f, _atkDebuffLeft); } }
    /// <summary>减益的倍率（无减益时 = 1）</summary>
    public float AttackDebuffMul { get { return _atkDebuffLeft > 0f ? _atkDebuffMul : 1f; } }
    public bool HasAttackDebuff { get { return _atkDebuffLeft > 0f; } }

    /// <summary>
    /// 挂「悲伤」减攻击：mul=0.6 表示伤害只剩 60%；duration 内重复命中取更强的倍率、并刷新时长。
    /// 返回 true 表示这次确实（重新）生效 —— 敌方 AI 可用它决定要不要播提示。
    /// </summary>
    public bool ApplyAttackDown(float mul, float duration)
    {
        if (duration <= 0f) return false;
        float m = Mathf.Clamp(mul, Mathf.Max(0.01f, minAttackMul), 1f);
        bool stronger = _atkDebuffLeft <= 0f || m < _atkDebuffMul - 0.001f;
        _atkDebuffMul = stronger ? m : _atkDebuffMul;
        _atkDebuffLeft = Mathf.Max(_atkDebuffLeft, duration);
        _debuffFlash = 0.35f;
        return true;
    }

    /// <summary>清掉所有减益（重生 / 调试用）</summary>
    public void ClearDebuffs()
    {
        _atkDebuffLeft = 0f;
        _atkDebuffMul = 1f;
        _debuffFlash = 0f;
        ClearDaze();   // 控制也一起清，否则重生后还动不了
        _superArmorUntil = 0f;   // 重生不继承上一局的霸体
    }

    /// <summary>IDamageable：受击者自身（敌人打玩家 / 通用管线取位置用）</summary>
    public Transform Self { get { return transform; } }

    // ---------------- 事件 ----------------
    public event Action<float> OnDamaged;
    public event Action<DamageInfo> OnHit;
    public event Action OnKnockdown;
    public event Action OnKnockdownEnd;
    public event Action OnDeath;
    public event Action OnRespawn;

    // ---------------- 内部 ----------------
    private static readonly int DirHash = Animator.StringToHash("Dir");
    private static readonly int TriggerHitHash = Animator.StringToHash("TriggerHit");
    private static readonly int TriggerHeavyHitHash = Animator.StringToHash("TriggerHeavyHit");
    private static readonly int TriggerDeathHash = Animator.StringToHash("TriggerDeath");

    private Animator _anim;
    private Rigidbody2D _rb;
    private SpriteRenderer _sr;
    private PlayerController _pc;
    private PlayerStamina _stamina;

    private float _invulnLeft;          // 受击无敌剩余
    private float _respawnInvulnLeft;   // 重生无敌剩余
    private float _atkDebuffLeft;       // 悲伤减益（攻击力）剩余
    private float _atkDebuffMul = 1f;   // 悲伤减益倍率
    private float _debuffFlash;         // 减益紫闪剩余
    private float _hitElapsed;          // 受击已过时间（>0 = 仍在硬直）
    private GameObject _chainSource;    // 上一次命中的来源（连段追打要核对是不是同一招同一个人）
    private float _knockTimer;          // 击倒剩余
    private float _dazeLeft;            // 催眠剩余（>0 = 失控中）
    private float _hypnoImmuneLeft;     // 变身恢复后的催眠免疫剩余
    private float _hypnoDecayTimer;     // 距上次叠层的秒数（配 hypnoStackDecay）
    private bool _dead;
    private float _flashRed;            // 受击红闪剩余
    private float _safeTimer;
    private Vector3 _lastSafePos;
    private LayerMask _groundMask;
    private float _superArmorUntil;     // 霸体免伤到期时刻（Time.unscaledTime）
    private float _lastArmorFxAt;       // 免伤反馈节流（避免同帧多段伤害刷屏）

    void Awake()
    {
        _anim = GetComponent<Animator>();
        _rb = GetComponent<Rigidbody2D>();
        _sr = GetComponent<SpriteRenderer>();
        _pc = GetComponent<PlayerController>();
        _stamina = GetComponent<PlayerStamina>();
        if (hp <= 0f) hp = maxHp;
        _lastSafePos = transform.position;
    }

    void OnDisable()
    {
        // 卡肉现在是全局服务管的：这里只复位，避免「冻结中被禁用」把整场 timeScale 冻死
        HitStop.ForceReset();
    }

    void Update()
    {
        float dt = Time.deltaTime;

        // ---- 计时 ----
        if (_invulnLeft > 0f) _invulnLeft -= dt;
        if (_respawnInvulnLeft > 0f) _respawnInvulnLeft -= dt;
        if (_hitElapsed > 0f)
        {
            _hitElapsed += dt;
            if (_hitElapsed >= hitStunTime) _hitElapsed = 0f;
        }
        if (_flashRed > 0f) _flashRed -= dt;
        if (_debuffFlash > 0f) _debuffFlash -= dt;

        // ---- 催眠叠层：免疫倒计时 + 自然衰减 ----
        if (_hypnoImmuneLeft > 0f)
        {
            _hypnoImmuneLeft -= dt;
            if (_hypnoImmuneLeft <= 0f) _hypnoImmuneLeft = 0f;
        }
        if (hypnoStackDecay > 0f && hypnoStacks > 0)
        {
            _hypnoDecayTimer += dt;
            if (_hypnoDecayTimer >= hypnoStackDecay)
            {
                _hypnoDecayTimer = 0f;
                AddHypnoStack(-1);
                Debug.Log("[PlayerStatus] 催眠叠层自然衰减 → " + hypnoStacks + "/" + HypnoStacksMax);
            }
        }

        // ---- 悲伤减益计时：到点自动解除 ----
        if (_atkDebuffLeft > 0f)
        {
            _atkDebuffLeft -= dt;
            if (_atkDebuffLeft <= 0f)
            {
                _atkDebuffLeft = 0f;
                _atkDebuffMul = 1f;
                Debug.Log("[PlayerStatus] 悲伤 debuff 结束，攻击力恢复 100%");
            }
        }

        // ---- 催眠计时：期间每帧续写 hurtLockTimer，玩家无法靠松手提前恢复 ----
        // 解除有两条路：① 到点自然结束；② 玩家闪避起手 → PlayerController.TryStartDodge
        //   主动调 ClearDaze()。**不做 IsDodging 轮询** —— 那样会让"先闪避后被催眠"的玩家
        //   直接免疫控制，而正确语义是"被控住之后才能闪出来"。
        if (_dazeLeft > 0f)
        {
            _dazeLeft -= dt;
            if (_dazeLeft <= 0f)
            {
                // hurtLockTimer 是「吞输入」的开关，必须和催眠同时结束
                _dazeLeft = 0f;
                if (_pc != null) _pc.hurtLockTimer = 0f;
                _invulnLeft = Mathf.Max(_invulnLeft, dazeRecoverInvincible);
                // 自然到期 = 这次催眠「成功」→ 记一层。
                // 中途被闪避挣脱走的是 ClearDaze()，不会到这里，所以不计层。
                AddHypnoStack(1);
                Debug.Log("[PlayerStatus] 催眠结束（未挣脱）：叠层 " + hypnoStacks + "/" + hypnoStacksMax);
            }
            else if (_pc != null)
            {
                // hurtLockTimer 自己会递减，所以每帧续到剩余催眠时长
                _pc.hurtLockTimer = Mathf.Max(_pc.hurtLockTimer, _dazeLeft);
            }
        }

        // ---- 击倒计时：到点强制起身（不等 HeavyHit 播完）----
        if (_knockTimer > 0f)
        {
            _knockTimer -= dt;
            if (_knockTimer <= 0f)
            {
                _knockTimer = 0f;
                ForceGetUp();
                OnKnockdownEnd?.Invoke();

                if (autoReviveAfterKnockdown && hp <= 0f)
                {
                    hp = maxHp * Mathf.Clamp01(reviveHpRatio);
                    _respawnInvulnLeft = respawnInvincibleTime;
                }
            }
        }

        // ---- 掉出地图判死 ----
        if (!_dead && transform.position.y < outOfBoundsY)
        {
            Debug.Log("[PlayerStatus] 掉出地图（y=" + transform.position.y.ToString("0.0") + "）→ 判死");
            Die();
        }

        // ---- 记录安全点（站稳了才记，重生用）----
        if (!_dead && _rb != null)
        {
            _safeTimer += dt;
            if (_safeTimer >= 0.3f)
            {
                _safeTimer = 0f;
                if (Mathf.Abs(_rb.velocity.y) < 1.0f && transform.position.y > outOfBoundsY + 10f
                    && HasGroundAround(transform.position))
                    _lastSafePos = transform.position;
            }
        }

        UpdateVisual();
    }

    /// <summary>
    /// 判断脚下左右两侧都有地面 —— 用于「安全点」筛选。
    /// 不筛的话，站在平台边缘时会被记成安全点：一旦前冲掉下去，重生回边缘又掉一次，形成死亡循环。
    /// </summary>
    private bool HasGroundAround(Vector3 pos)
    {
        if (_groundMask == 0) _groundMask = LayerMask.GetMask("Ground");
        if (_groundMask == 0) return true;               // 没配 Ground 图层就不额外限制

        Vector2 origin = new Vector2(pos.x, pos.y + 0.4f);
        for (int i = -1; i <= 1; i += 2)
        {
            var hit = Physics2D.Raycast(origin + new Vector2(i * 1.8f, 0f), Vector2.down, 3.2f, _groundMask);
            if (hit.collider == null) return false;      // 任一侧悬空 → 不算安全点
        }
        return true;
    }

    // ============================================================
    // 伤害入口
    // ============================================================    /// <summary>正式入口：带击退 / 击倒 / 来源。返回值可用于表现层分流（免伤/击杀）。</summary>
    public DamageResult TakeDamage(DamageInfo info)
    {
        if (_dead) return DamageResult.Ignored;
        if (info.damage <= 0f) return DamageResult.Ignored;

        // ⓪ 霸体免伤（完美闪避奖励）：不掉血 / 不击退 / 不进硬直。
        //    必须排在无敌判定之前，否则会被当成「闪避成功」演一遍冲击环 + 火花。
        if (IsSuperArmor)
        {
            if (Time.unscaledTime - _lastArmorFxAt > 0.15f)
            {
                _lastArmorFxAt = Time.unscaledTime;
                CombatFeedback.Dodge(transform.position);   // 通用免伤反馈（闪白/咻），不混成闪避
                PlayerBuffAura.Block(transform.position);   // 霸体专属：护盾涟漪 + 金色火星 + 盾环弹一下
            }
            return DamageResult.Dodged;
        }

        // ⓪-b 时停：触发瞬间被冻结的那批怪（画面中已有的）打不到玩家。
        //      在伤害入口统一拦截，就不用去每个敌人 AI / 箭的命中点各加一遍判断；
        //      后刷出来的怪不在快照里，照常可以攻击。
        if (EnemyFreeze.IsFrozenSource(info.source))
        {
            if (Time.unscaledTime - _lastArmorFxAt > 0.15f)
            {
                _lastArmorFxAt = Time.unscaledTime;
                CombatFeedback.Dodge(transform.position);
            }
            return DamageResult.Dodged;
        }

        // ① 无敌判定（闪避无敌帧 ∨ 受击无敌 ∨ 重生无敌）
        //    `chainHit` 是「同一招的后续爪」：拦的只是**这一招自己**上一次命中的受击无敌，
        //    否则 0.55s 的受击无敌会把三连抓的后两爪全吃掉 —— 表现就是"三爪只有一爪有反馈"。
        if (IsInvincible && !ChainHitAllowed(info))
        {
            // 免伤反馈分两种：
            //   正在闪避     → 交给 PlayerController 演「闪避成功」（冲击环 + 火花，完美档金色）
            //   不是闪避     → 受击无敌 / 重生保护，用通用免伤反馈（闪白/咻），别混成闪避
            Vector3 src = info.source != null ? info.source.transform.position : transform.position;
            bool handled = _pc != null && _pc.NotifyAttackEvaded(src);
            if (!handled) CombatFeedback.Dodge(transform.position);
            return DamageResult.Dodged;
        }

        // 受击点附近植被短时剧烈摇晃
        DecorWind.Pulse(transform.position, 1.4f);

        // ② 扣血
        hp = Mathf.Max(0f, hp - info.damage);
        _flashRed = 0.12f;
        OnDamaged?.Invoke(info.damage);
        OnHit?.Invoke(info);

        // 受击反馈：血花 + 受击音（方向用击退方向，火花朝被推的那侧爆）
        CombatFeedback.Hurt(transform.position + new Vector3(0f, 0.15f, 0f),
                            info.knockback.x >= 0f ? 1 : -1);

        // ③ 击退（接管 PlayerController 的水平速度，让它自然衰减）
        if (_rb != null && info.knockback.sqrMagnitude > 0.0001f)
            _rb.velocity = new Vector2(info.knockback.x, Mathf.Max(_rb.velocity.y, info.knockback.y));
        if (_pc != null) _pc.ApplyHurtKnockback();

        // ④ 进入硬直 + 受击无敌
        //    连段追打（第 2/3 爪）**不重置**这两样：重置会让硬直一轮一轮续到 3.15s（三爪 = 三次满硬直），
        //    玩家从第一爪起就彻底动不了。追打的语义是"在原有硬直里再挨一下"，所以只扣血、只补卡肉。
        _chainSource = info.source;
        if (info.chainHit && _hitElapsed > 0f)
        {
            // 留着已有的 _hitElapsed / _invulnLeft / hurtLockTimer
        }
        else
        {
            _hitElapsed = 0.0001f;
            _invulnLeft = hitInvincibleTime;
            if (_pc != null)
            {
                // Hit_* 状态没有移动打断转换，但 PlayerController 仍会按输入推速度 →
                // 必须显式吞掉输入，否则会出现「播着受击动画却在滑行」
                _pc.hurtLockTimer = info.knockdown ? Mathf.Max(knockdownDuration, hitStunTime) : hitStunTime;
            }
        }

        // ⑤ 播动作：先就位朝向，再发 Trigger（与 FireAction 约定一致）
        int dir = _pc != null ? _pc.LastDir : 1;
        _anim.SetInteger(DirHash, dir);
        if (info.knockdown)
        {
            _anim.SetTrigger(TriggerHeavyHitHash);
            _knockTimer = Mathf.Max(0.05f, knockdownDuration);
            _invulnLeft = Mathf.Max(_invulnLeft, knockdownInvincible);
            if (_pc != null) _pc.SetKnockdownLock(true);   // 倒地期间锁死水平位移
            OnKnockdown?.Invoke();
        }
        else
        {
            _anim.SetTrigger(TriggerHitHash);
        }

        // ⑥ 卡肉（hitstop）
        float stop = ResolveHurtHitstop(info);
        if (stop > 0f) HitStop.Request(stop);

        // ⑦ 死亡
        if (hp <= 0f)
        {
            Die();
            return DamageResult.Killed;
        }
        return DamageResult.Applied;
    }

    /// <summary>兼容旧调用（CombatSimDebug / 旧敌人代码）：等价于不带击倒的普通伤害。</summary>
    public void TakeDamage(float dmg)
    {
        if (dmg <= 0f) return;
        int dir = _pc != null ? -_pc.LastDir : 1;   // 从正面来 → 往背后推
        TakeDamage(DamageInfo.Basic(dmg, dir));
    }

    /// <summary>击倒：播重击受击 + 击倒计时。敌方的「玩家被击倒必催眠」读的是这个状态。</summary>
    public void Knockdown()
    {
        if (_dead) return;
        _knockTimer = Mathf.Max(0.05f, knockdownDuration);
        _invulnLeft = Mathf.Max(_invulnLeft, knockdownInvincible);
        _hitElapsed = 0.0001f;
        if (_pc != null)
        {
            _pc.hurtLockTimer = Mathf.Max(knockdownDuration, hitStunTime);
            _pc.SetKnockdownLock(true);        // 倒地：水平位移全锁，按方向键不会滑
        }

        int dir = _pc != null ? _pc.LastDir : 1;
        _anim.SetInteger(DirHash, dir);
        _anim.SetTrigger(TriggerHeavyHitHash);
        OnKnockdown?.Invoke();
    }

    // ============================================================
    // 死亡 / 重生
    // ============================================================
    public void Die()
    {
        if (_dead) return;
        _dead = true;
        hp = 0f;
        _knockTimer = 0f;
        _hitElapsed = 0f;
        _invulnLeft = 0f;

        _anim.speed = 1f;                        // 防止停在跳跃冻结帧
        int dir = _pc != null ? _pc.LastDir : 1;
        _anim.SetInteger(DirHash, dir);
        _anim.SetTrigger(TriggerDeathHash);

        if (_rb != null) _rb.velocity = Vector2.zero;
        if (_pc != null)
        {
            _pc.deadLock = true;
            _pc.hurtKnockback = false;
            _pc.hurtLockTimer = 0f;
            _pc.SetKnockdownLock(false);    // 死亡由 deadLock 接管，倒地锁要让位
        }

        Debug.Log("[PlayerStatus] 死亡");
        CombatFeedback.PlaySfx("Death", transform.position);
        OnDeath?.Invoke();

        if (autoRespawn) StartCoroutine(DeathRoutine());
    }

    private IEnumerator DeathRoutine()
    {
        yield return new WaitForSeconds(deathDuration);
        Respawn();
    }

    public void Respawn()
    {
        StopAllCoroutines();
        if (Time.timeScale <= 0f) Time.timeScale = 1f;

        transform.position = _lastSafePos;
        hp = maxHp;
        _dead = false;
        _knockTimer = 0f;
        _hitElapsed = 0f;
        _invulnLeft = 0f;
        _respawnInvulnLeft = respawnInvincibleTime;
        _flashRed = 0f;
        ClearDebuffs();

        if (_rb != null) _rb.velocity = Vector2.zero;
        if (_stamina != null) _stamina.RefillToFull();

        // Death_* 没有出边，只能直接 Play 回 Idle（绕过状态机转换）
        int dir = _pc != null ? _pc.LastDir : 1;
        _anim.Play(dir > 0 ? "Idle_Right" : "Idle_Left", 0, 0f);

        if (_pc != null)
        {
            _pc.deadLock = false;
            _pc.hurtKnockback = false;
            _pc.hurtLockTimer = 0f;
            _pc.SetKnockdownLock(false);
            _pc.externalActionLock = false;
            _pc.movementOverride = false;
        }

        Debug.Log("[PlayerStatus] 重生：满血 " + maxHp + "，无敌 " + respawnInvincibleTime + "s");
        CombatFeedback.PlaySfx("Respawn", transform.position);
        OnRespawn?.Invoke();
    }

    /// <summary>击倒到点强制起身：CrossFade 回 Idle，不等 3s 的 HeavyHit 播完。</summary>
    private void ForceGetUp()
    {
        if (_dead) return;
        int dir = _pc != null ? _pc.LastDir : 1;
        _anim.CrossFade(dir > 0 ? "Idle_Right" : "Idle_Left", 0.12f, 0);
        // 起身 = 硬直结束，交还输入
        if (_pc != null)
        {
            _pc.hurtLockTimer = 0f;
            _pc.hurtKnockback = false;
            _pc.SetKnockdownLock(false);    // 站起来之后才允许移动
        }
    }

    // ============================================================
    // 回血 / 重置
    // ============================================================
    public void Heal(float value)
    {
        if (value <= 0f || _dead) return;
        hp = Mathf.Min(maxHp, hp + value);
    }

    public void ResetFull()
    {
        hp = maxHp;
        _knockTimer = 0f;
        _hitElapsed = 0f;
        _invulnLeft = 0f;
        if (_pc != null) _pc.SetKnockdownLock(false);   // 清计时器时必须一起解锁，否则人会被永久钉住
        ClearDebuffs();
        if (_stamina != null) _stamina.RefillToFull();
    }

    // ============================================================
    // 表现
    // ============================================================
    private void UpdateVisual()
    {
        if (_sr == null) return;

        Color c = Color.white;
        if (_flashRed > 0f)
        {
            c = new Color(1f, 0.45f, 0.45f, 1f);       // 受击红闪
        }
        else if (_debuffFlash > 0f)
        {
            c = new Color(0.62f, 0.55f, 0.95f, 1f);    // 悲伤减益紫闪
        }
        else if (IsDazed)
        {
            // 催眠常驻：淡蓝缓慢脉动，和悲伤的紫色区分开（玩家要一眼看出「现在动不了」）
            float p = 0.5f + 0.5f * Mathf.Sin(Time.time * 3f);
            c = Color.Lerp(new Color(0.70f, 0.88f, 1f, 1f), new Color(0.46f, 0.70f, 0.98f, 1f), p);
        }
        else if (HasAttackDebuff)
        {
            // 减益常驻：轻微压暗偏紫，玩家一眼能看出「现在打人不疼」
            float p = 0.5f + 0.5f * Mathf.Sin(Time.time * 4f);
            c = Color.Lerp(new Color(0.74f, 0.70f, 0.92f, 1f), new Color(0.60f, 0.55f, 0.86f, 1f), p);
        }
        else if (IsInvincible)
        {
            float a = 0.35f + 0.65f * Mathf.Abs(Mathf.Sin(Time.time * 16f));
            c = new Color(1f, 1f, 1f, a);              // 无敌闪烁
        }
        _sr.color = c;
    }

    /// <summary>
    /// 这次挨打该卡多久肉。
    /// 优先级：攻击方显式填的 DamageInfo.hitstop > 按伤害分级。
    /// 分级的意义：哥布林突刺（12）这种杂兵攻击只该「顿一下」，
    /// 掠夺者跳砸（28）这种精英特技要顿到 1/4 秒才有「被打懵」的分量。
    /// </summary>
    private float ResolveHurtHitstop(DamageInfo info)
    {
        if (info.hitstop > 0f) return info.hitstop;
        if (hurtHitstop <= 0f && hurtHitstopMax <= 0f) return 0f;
        float t = Mathf.InverseLerp(hurtHitstopDamageLow, hurtHitstopDamageHigh, info.damage);
        return Mathf.Lerp(hurtHitstop, Mathf.Max(hurtHitstop, hurtHitstopMax), t);
    }

}
