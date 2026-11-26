using System.Collections;
using UnityEngine;

/// <summary>
/// 催眠同化：被臭企鹅「成功催眠」累计 3 次 → 玩家变成臭企鹅。
///
/// 设计要点（2026-10-22 用户定）：
///   1. **只算成功催眠**：催眠自然走完才算一层；中途用闪避挣脱的不算（PlayerStatusSim 里
///      加层只发生在「自然到期」那条分支，ClearDaze 那条路不碰层数）。
///   2. **变身 = 失控**：玩家不能走/跳/打，角色自己随机左右晃；保留主人公的头、换成企鹅身子。
///   3. **解围靠狂按 Ctrl**：连续按够次数才恢复，按得慢会被衰减吃掉（逼真的「狂按」）。
///   4. **变身期间臭企鹅停手**（它已经把玩家同化了），其它怪照常打。
///
/// 移动接管用的是 PlayerController 已有的 movementOverride + externalActionLock，
/// 不新造一套输入锁 —— 那两条本来就是给「连段前冲」准备的外部接管通道。
/// </summary>
[DisallowMultipleComponent]
public class HypnoPossession : MonoBehaviour
{
    // 全局开关：企鹅 AI 靠它决定要不要停手；LightAttackCombo 靠 possessLock 拦攻击
    public static bool IsActive { get; private set; }

    [Header("触发")]
    [Tooltip("叠到这么多层就变身（与 PlayerStatusSim.hypnoStacksMax 取较小值，以那边为准）")]
    public int fallbackStacksMax = 3;
    [Tooltip("变身持续多久后会自动解除（0 = 不会自动解除，必须狂按 Ctrl）")]
    public float autoRecoverAfter = 0f;

    [Header("变身 · 行为（随机左右走）")]
    [Tooltip("变身期间的移动速度（u/s）")]
    public float walkSpeed = 2.2f;
    [Tooltip("朝一个方向走多久就换向（秒，随机区间）")]
    public float walkIntervalMin = 0.7f;
    public float walkIntervalMax = 1.8f;
    [Tooltip("停下来的概率（0 = 不停，一直来回走）")]
    [Range(0f, 1f)] public float pauseChance = 0.28f;
    public float pauseMin = 0.35f;
    public float pauseMax = 1.1f;
    [Tooltip("活动范围半径：以变身点为圆心，超出就掉头。这是第二道保险")]
    public float roamRadius = 3.5f;
    [Tooltip("悬崖检测：脚底往上这么高的点开始向下打射线（正数，相对脚底）")]
    public float cliffProbeLift = 0.35f;
    [Tooltip("悬崖检测射线长度（越长越保守）")]
    public float cliffProbeLength = 1.1f;

    [Header("变身 · 挣脱（狂按 Ctrl）")]
    [Tooltip("按 Ctrl 的总次数需求")]
    public int pressesNeeded = 15;
    [Tooltip("不按时进度衰减速度（次/秒）：设 0 = 按得慢也算数；设 2 = 必须真的连续猛按")]
    public float pressDecayPerSecond = 2.0f;

    [Header("变身 · 视觉")]
    [Tooltip("朝右的「企鹅身 + 主人公头」精灵。留空则只做逻辑变身（外观不变）")]
    public Sprite possessedRight;
    [Tooltip("朝左的（水平翻转版）")]
    public Sprite possessedLeft;
    [Tooltip("变身视觉的 Sorting Order（Hero 本体是 10）")]
    public int sortingOrder = 10;
    [Tooltip("走路时身体的上下晃动幅度（世界单位）")]
    public float bobAmplitude = 0.06f;

    [Header("恢复")]
    [Tooltip("恢复后的无敌时长")]
    public float recoverInvincible = 1.2f;

    // ---- 运行时 ----
    private PlayerStatusSim _status;
    private PlayerController _pc;
    private SpriteRenderer _heroSr;
    private Animator _anim;
    private HypnoStackUI _ui;

    private bool _possessed;
    private GameObject _visualObj;
    private SpriteRenderer _visualSr;
    private float _bobPhase;
    private int _dir = 1;
    private Vector3 _roamAnchor;
    private int _presses;
    private float _pressDecayAccum;     // 衰减累积器（int 直接减小数会丢掉零头）
    private float _pressFlash;
    private float _possessTime;
    private Coroutine _wander;

    /// <summary>变身中</summary>
    public bool Possessed { get { return _possessed; } }
    /// <summary>按 Ctrl 的进度 0~1</summary>
    public float BreakProgress
    {
        get { return pressesNeeded <= 0 ? 1f : Mathf.Clamp01((float)_presses / pressesNeeded); }
    }
    /// <summary>刚按下 Ctrl 的闪光计时（UI 用）</summary>
    public float PressFlash { get { return _pressFlash; } }
    public float PossessTime { get { return _possessTime; } }

    void Awake()
    {
        _status = GetComponent<PlayerStatusSim>();
        _pc = GetComponent<PlayerController>();
        _heroSr = GetComponent<SpriteRenderer>();
        _anim = GetComponent<Animator>();
        _ui = GetComponent<HypnoStackUI>();
        _groundMask = LayerMask.GetMask("Ground");
        if (_groundMask == 0) _groundMask = 1 << 0;   // 没配 Ground 层就退化成 Default，至少不会打空
    }

    void OnEnable()
    {
        if (_status != null)
        {
            _status.OnDeath += HandleDeath;
            _status.OnRespawn += HandleRespawn;
        }
    }

    void OnDisable()
    {
        if (_status != null)
        {
            _status.OnDeath -= HandleDeath;
            _status.OnRespawn -= HandleRespawn;
        }
        if (_possessed) ForceExit(true);
    }

    void Update()
    {
        if (_pressFlash > 0f) _pressFlash -= Time.unscaledDeltaTime;

        if (!_possessed)
        {
            // 叠满 → 变身。放在 Update 里查而不是事件里，是为了避免
            // 「事件在 PlayerStatusSim 的 Update 里抛出、本组件还没初始化」的时序问题。
            if (_status != null && _status.HypnoFull && !_status.IsDead)
                EnterPossession();
            return;
        }

        _possessTime += Time.deltaTime;

        // ---- 兜底：接管状态每帧复核 ----
        // 受击（ApplyHurtKnockback）、连段收招（EndCombo/EndLunge）、重生都可能顺手把
        // movementOverride 关掉。那些地方已经加了 possessLock 判断，这里再兜一层：
        // 变身期间「玩家走不动」是致命体验 bug，宁可多写一次。
        if (_pc != null)
        {
            if (!_pc.externalActionLock) _pc.externalActionLock = true;
            if (!_pc.movementOverride) _pc.movementOverride = true;
        }
        if (_status != null && !_status.possessLock) _status.possessLock = true;

        // ---- 狂按 Ctrl ----
        // 按一次 +1；同时按「衰减速度」持续扣。按得快就净增长，按得慢（或停手）
        // 进度会往回掉 —— 这才叫「狂按」，慢慢点 15 下是没用的。
        if (BreakKeyDown())
        {
            _presses++;
            _pressFlash = 0.14f;
        }
        if (pressDecayPerSecond > 0f && _presses > 0)
        {
            _pressDecayAccum += pressDecayPerSecond * Time.deltaTime;
            if (_pressDecayAccum >= 1f)
            {
                int drop = Mathf.FloorToInt(_pressDecayAccum);
                _pressDecayAccum -= drop;
                _presses = Mathf.Max(0, _presses - drop);
            }
        }

        if (_presses >= pressesNeeded) { ExitPossession(); return; }

        // ---- 自动恢复（可选） ----
        if (autoRecoverAfter > 0f && _possessTime >= autoRecoverAfter) { ExitPossession(); return; }

        // ---- 走路晃动 ----
        if (_visualObj != null && _visualObj.activeSelf)
        {
            _bobPhase += Time.deltaTime * (_dir == 0 ? 2f : 11f);
            float bob = Mathf.Abs(Mathf.Sin(_bobPhase)) * bobAmplitude;
            Vector3 lp = _visualObj.transform.localPosition;
            lp.y = bob;
            _visualObj.transform.localPosition = lp;
        }
    }

    private bool BreakKeyDown()
    {
        return Input.GetKeyDown(KeyCode.LeftControl) || Input.GetKeyDown(KeyCode.RightControl);
    }

    // ==================== 变身 ====================
    private void EnterPossession()
    {
        if (_possessed) return;
        _possessed = true;
        IsActive = true;
        _possessTime = 0f;
        _presses = 0;
        _roamAnchor = transform.position;

        EnsureVisual();
        if (_heroSr != null) _heroSr.enabled = false;      // 藏掉主角原本的 Aniamtor 精灵
        if (_anim != null) _anim.enabled = false;          // 停掉 Animator，否则它会一直抢 sprite
        if (_visualObj != null) _visualObj.SetActive(true);

        if (_status != null)
        {
            _status.possessLock = true;
            _status.ClearDaze();        // 结束当前这次催眠（这次不计层，层已经满）
        }
        if (_pc != null)
        {
            _pc.externalActionLock = true;   // 吞掉移动/跳跃/攻击输入
            _pc.movementOverride = true;     // 速度改由本组件写
            _pc.overrideVelocityX = 0f;
        }

        if (_wander != null) StopCoroutine(_wander);
        _wander = StartCoroutine(WanderRoutine());

        Debug.Log("[Hypno] 玩家被同化成臭企鹅（叠层已满）→ 狂按 Ctrl " + pressesNeeded + " 次可恢复");
    }

    private void ExitPossession()
    {
        if (!_possessed) return;
        ForceExit(false);
        Debug.Log("[Hypno] 玩家挣脱同化，恢复行动");

        if (_status != null)
        {
            _status.ClearHypnoStacks();                                   // 层数清零，重新攒
            _status.GrantHypnoImmunity(_status.hypnoImmuneAfterRecover);   // 短期免疫
            _status.GrantInvincible(recoverInvincible);
        }
    }

    /// <summary>强制退出（死亡 / 禁用 / 挣脱共用）。silent=true 时不清层也不给免疫。</summary>
    private void ForceExit(bool silent)
    {
        _possessed = false;
        IsActive = false;
        if (_wander != null) { StopCoroutine(_wander); _wander = null; }

        if (_visualObj != null) _visualObj.SetActive(false);
        if (_heroSr != null) _heroSr.enabled = true;
        if (_anim != null)
        {
            _anim.enabled = true;
            // 关掉再打开 Animator 不会自动回到当前状态，必须 Rebind + Update 一次，
            // 否则角色会停在 T-pose 或者继续用旧 sprite。
            _anim.Rebind();
            _anim.Update(0f);
        }
        if (_pc != null)
        {
            _pc.externalActionLock = false;
            _pc.movementOverride = false;
            _pc.overrideVelocityX = 0f;
        }
        if (_status != null)
        {
            _status.possessLock = false;
            if (silent) return;
        }
    }

    private void HandleDeath()
    {
        if (!_possessed) return;
        ForceExit(true);
        if (_status != null) _status.ClearHypnoStacks();
        Debug.Log("[Hypno] 变身期间死亡 → 强制退出同化");
    }

    private void HandleRespawn()
    {
        // 重生必须清层：否则死亡前攒的层会把刚重生的玩家立刻又变一次
        if (_status != null) _status.ClearHypnoStacks();
        if (_possessed) ForceExit(true);
    }

    // ==================== 调试 / 自动化验收 ====================
    /// <summary>给挣脱进度加次数（Play 模式自动化测试用，等价于按了 n 次 Ctrl）</summary>
    public void DebugAddBreakPress(int n = 1)
    {
        if (!_possessed) return;
        _presses += Mathf.Max(1, n);
        _pressFlash = 0.14f;
        if (_presses >= pressesNeeded) ExitPossession();
    }

    /// <summary>已按次数</summary>
    public int BreakPresses { get { return _presses; } }

    // ==================== 随机左右走 ====================
    private IEnumerator WanderRoutine()
    {
        while (_possessed)
        {
            // 先挑一个「脚下和前方都有地」的方向；两边都没地就站着不动
            int want = PickSafeDir();
            if (want == 0)
            {
                if (_pc != null) _pc.overrideVelocityX = 0f;
                yield return new WaitForSeconds(Random.Range(0.3f, 0.7f));
                continue;
            }
            _dir = want;

            ApplyFacing();
            if (_pc != null) _pc.overrideVelocityX = _dir * walkSpeed;

            float walkT = Random.Range(walkIntervalMin, walkIntervalMax);
            float t = 0f;
            while (t < walkT && _possessed)
            {
                // 每帧复核：走到边界 / 前方是悬崖 → 立刻掉头，不等计时结束
                if (!HasGroundAhead(_dir)) break;
                if (_dir > 0 && transform.position.x > _roamAnchor.x + roamRadius) break;
                if (_dir < 0 && transform.position.x < _roamAnchor.x - roamRadius) break;
                t += Time.deltaTime;
                yield return null;
            }

            if (_pc != null) _pc.overrideVelocityX = 0f;

            if (Random.value < pauseChance)
            {
                float pauseT = Random.Range(pauseMin, pauseMax);
                float p = 0f;
                while (p < pauseT && _possessed) { p += Time.deltaTime; yield return null; }
            }
        }
    }

    /// <summary>挑一个安全方向：优先随机、但必须前方有地且在半径内。返回 0 = 都不安全</summary>
    private int PickSafeDir()
    {
        bool left = DirSafe(-1);
        bool right = DirSafe(1);
        if (left && right) return Random.value < 0.5f ? -1 : 1;
        if (left) return -1;
        if (right) return 1;
        return 0;
    }

    private bool DirSafe(int dir)
    {
        if (dir < 0 && transform.position.x < _roamAnchor.x - roamRadius) return false;
        if (dir > 0 && transform.position.x > _roamAnchor.x + roamRadius) return false;
        return HasGroundAhead(dir);
    }

    /// <summary>
    /// 前方还有地面吗？
    /// **变身期间玩家的输入被接管，PlayerController 自己的悬崖保护（在它的移动分支里）不起作用**，
    /// 必须在这里自己判 —— 实测漏掉这条会一路走出地形边界（x≈-23）掉图判死。
    /// </summary>
    private bool HasGroundAhead(int dir)
    {
        Vector2 origin = (Vector2)transform.position + new Vector2(dir * 0.62f, -0.55f + cliffProbeLift);
        RaycastHit2D hit = Physics2D.Raycast(origin, Vector2.down, cliffProbeLength + 0.55f, _groundMask);
        if (hit.collider != null) return true;
        // 脚底本身悬空（被打飞在空中）→ 不判安全，原地等落地
        return false;
    }

    private int _groundMask = -1;

    private void ApplyFacing()
    {
        if (_visualSr == null) return;
        _visualSr.sprite = (_dir < 0 && possessedLeft != null) ? possessedLeft
                          : (possessedRight != null ? possessedRight : _visualSr.sprite);
        // 精灵已经分左右两套，不再用 flipX（双保险会翻两次）
        _visualSr.flipX = false;
    }

    // ==================== 视觉 ====================
    private void EnsureVisual()
    {
        if (_visualObj != null) return;
        if (possessedRight == null && possessedLeft == null) return;   // 没配图 → 只做逻辑

        _visualObj = new GameObject("PossessedVisual");
        _visualObj.transform.SetParent(transform, false);
        _visualObj.transform.localPosition = Vector3.zero;
        _visualObj.transform.localRotation = Quaternion.identity;

        _visualSr = _visualObj.AddComponent<SpriteRenderer>();
        _visualSr.sprite = possessedRight;
        _visualSr.sortingLayerName = "Gameplay";
        _visualSr.sortingOrder = sortingOrder;
        _visualObj.SetActive(false);
    }

    // ==================== 对外（给企鹅 AI / UI 用） ====================
    /// <summary>变身期间臭企鹅停手：由 PenguinNPCAI 每帧查</summary>
    public static bool PlayerIsPossessed { get { return IsActive; } }
}
