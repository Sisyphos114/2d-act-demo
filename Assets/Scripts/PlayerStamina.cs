using System;
using UnityEngine;

/// <summary>
/// 主角耐力值。策划依据：Docs/玩家生命值与耐力系统策划案.md 第 4 节。
///
/// 只做三件事：扣、回、力竭门控。**不碰动作本身** —— 谁来扣费由各动作脚本决定
/// （LightAttackCombo / PlayerController），本组件只负责"够不够"和"什么时候回"。
///
/// 消耗表：
///   轻攻击 L1/L2/L3   8 / 9 / 12
///   闪避（含后撤）     20
///   翻滚              22
///   滑铲              32
///   蓄力斩            30
///   冲刺              7/秒
///   跳跃              0（平台跳跃要自由）
///
/// 回复：最后一次消耗后静置 0.55s 开始，站定 40/s、移动中 30/s。
/// 力竭：耐力归零 → 1.2s 完全锁定（不回复也不能起手）→ 之后恢复回复，
///       但必须回到 25 才解除力竭（滞回，避免 1 点耐力反复起手抖动）。
/// </summary>
public class PlayerStamina : MonoBehaviour
{
    [Header("数值")]
    public float max = 100f;
    public float current = 100f;

    [Header("回复")]
    [Tooltip("最后一次消耗后静置多久开始回复（秒）")]
    public float regenDelay = 0.55f;
    [Tooltip("站定时的回复速度（点/秒）")]
    public float regenRate = 40f;
    [Tooltip("移动中的回复速度（点/秒）")]
    public float moveRegenRate = 30f;

    [Header("力竭")]
    [Tooltip("耐力归零后的完全锁定时长（不回复、不能起手）")]
    public float exhaustedLock = 1.2f;
    [Tooltip("解除力竭所需的耐力值（滞回阈值）")]
    public float recoverThreshold = 25f;

    [Header("冲刺")]
    [Tooltip("冲刺每秒消耗")]
    public float sprintCostPerSecond = 7f;
    [Tooltip("低于这个耐力无法继续冲刺（自动降为走路）")]
    public float sprintMinToRun = 10f;

    [Header("调试")]
    public bool logEvents = false;

    /// <summary>是否处于力竭（不能起手任何消耗动作）</summary>
    public bool IsExhausted { get; private set; }
    /// <summary>是否在归零后的完全锁定窗口内</summary>
    public bool IsLocked { get { return _exhaustLockLeft > 0f; } }
    public float Current01 { get { return max <= 0f ? 0f : Mathf.Clamp01(current / max); } }

    // 事件
    public event Action<float> OnChanged;      // 0~1，HUD 用
    public event Action OnExhausted;
    public event Action OnRecovered;
    public event Action OnDenied;              // 耐力不足被拒（HUD 闪一下）

    private float _regenDelayLeft;
    private float _exhaustLockLeft;
    private Rigidbody2D _rb;

    void Awake()
    {
        _rb = GetComponent<Rigidbody2D>();
        if (current <= 0f) current = max;
    }

    void Update()
    {
        float dt = Time.deltaTime;

        if (_exhaustLockLeft > 0f)
        {
            _exhaustLockLeft -= dt;              // 锁定期：既不回复也不能起手
            if (_exhaustLockLeft < 0f) _exhaustLockLeft = 0f;
        }
        else
        {
            if (_regenDelayLeft > 0f)
            {
                _regenDelayLeft -= dt;
            }
            else if (current < max)
            {
                float rate = IsMoving() ? moveRegenRate : regenRate;
                current = Mathf.Min(max, current + rate * dt);
                OnChanged?.Invoke(Current01);
            }

            // 回到阈值 → 解除力竭
            if (IsExhausted && current >= recoverThreshold)
            {
                IsExhausted = false;
                if (logEvents) Debug.Log("[耐力] 力竭解除（" + current.ToString("0") + "）");
                OnRecovered?.Invoke();
            }
        }
    }

    private bool IsMoving()
    {
        return _rb != null && Mathf.Abs(_rb.velocity.x) > 0.5f;
    }

    // ============================================================
    // 查询 / 消耗
    // ============================================================
    /// <summary>够不够（不扣）。力竭或锁定期一律 false。</summary>
    public bool CanSpend(float cost)
    {
        if (cost <= 0f) return true;
        if (IsExhausted || _exhaustLockLeft > 0f) return false;
        return current >= cost - 0.001f;
    }

    /// <summary>扣费；不足返回 false 且**不扣**，同时广播 OnDenied（HUD 用）。</summary>
    public bool TrySpend(float cost)
    {
        if (!CanSpend(cost))
        {
            if (logEvents) Debug.Log("[耐力] 不足：需要 " + cost + "，当前 " + current.ToString("0.0") + (IsExhausted ? "（力竭）" : ""));
            OnDenied?.Invoke();
            return false;
        }
        if (cost <= 0f) return true;

        current = Mathf.Max(0f, current - cost);
        _regenDelayLeft = regenDelay;
        OnChanged?.Invoke(Current01);

        if (current <= 0f && !IsExhausted) TriggerExhausted();
        return true;
    }

    /// <summary>持续消耗（冲刺用）。每帧调用，自动刷新回复延迟。</summary>
    public void Drain(float amount)
    {
        if (amount <= 0f) return;
        current = Mathf.Max(0f, current - amount);
        _regenDelayLeft = regenDelay;
        OnChanged?.Invoke(Current01);

        if (current <= 0f && !IsExhausted) TriggerExhausted();
    }

    /// <summary>能否继续冲刺（力竭或过低时自动降为走路）</summary>
    public bool CanSprint
    {
        get { return !IsExhausted && _exhaustLockLeft <= 0f && current > sprintMinToRun; }
    }

    /// <summary>进入力竭（两处调用：TrySpend 扣到 0 / Drain 持续扣到 0）</summary>
    private void TriggerExhausted()
    {
        IsExhausted = true;
        _exhaustLockLeft = exhaustedLock;
        _regenDelayLeft = regenDelay;
        if (logEvents) Debug.Log("[耐力] 力竭！锁定 " + exhaustedLock + "s");
        CombatFeedback.PlaySfx("Exhausted", transform.position);   // 喘气声
        OnExhausted?.Invoke();
    }

    public void RefillToFull()
    {
        current = max;
        IsExhausted = false;
        _exhaustLockLeft = 0f;
        _regenDelayLeft = 0f;
        OnChanged?.Invoke(Current01);
    }
}
