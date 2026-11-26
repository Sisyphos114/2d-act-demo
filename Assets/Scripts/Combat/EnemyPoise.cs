using System;
using UnityEngine;

/// <summary>
/// 敌人「韧性 / 破防」：把玩家的削韧值累计起来，满则破防（Stagger）。
///
/// 策划口径（Docs/PHASE1_落地对齐.md）：
///   精英掠夺者 韧性 100，玩家轻攻击削韧 5 / 7 / 20（三段），重击（蓄力）更高；
///   破防后停顿 2s，这段时间是玩家的处决窗口。
///
/// 与 EnemyHealth 的分工：
///   EnemyHealth 管血、管死亡；本组件管"扛不扛得住打"。
///   子弹类小怪把 maxPoise 设小（如 30）就会频繁被打断，精英设大（100）才需要打满一套。
///
/// 事件 OnBroken 由 EnemyAgentBase 订阅 → 播 Stagger 动作并停 2s。
/// 破防结束后自己回满韧性（不依赖 AI 的计时，避免"AI 被打断导致永远破防"）。
/// </summary>
[DisallowMultipleComponent]
public class EnemyPoise : MonoBehaviour
{
    [Header("韧性")]
    public float maxPoise = 100f;
    [Tooltip("多少秒没挨打就开始回复")]
    public float regenDelay = 2.5f;
    [Tooltip("每秒回复量")]
    public float regenPerSec = 18f;

    [Header("破防")]
    [Tooltip("破防后多久回满韧性（应 ≥ AI 的 staggerDuration，默认 2s + 0.3 余量）")]
    public float breakRecover = 2.3f;
    [Tooltip("没有削韧信息时的兜底削韧（兼容老调用方）")]
    public float fallbackPoiseDamage = 4f;

    [Tooltip("调试：每次削韧都打日志")]
    public bool logHits = false;

    /// <summary>韧性归零</summary>
    public event Action OnBroken;

    public float Poise { get { return _poise; } }
    public float Poise01 { get { return maxPoise <= 0f ? 0f : Mathf.Clamp01(_poise / maxPoise); } }
    public bool IsBroken { get { return _broken; } }

    private float _poise;
    private float _regenTimer;
    private bool _broken;
    private float _breakTimer;
    private EnemyHealth _health;

    private void Awake()
    {
        _poise = maxPoise;
        _health = GetComponent<EnemyHealth>();
    }

    private void OnEnable()
    {
        if (_health == null) _health = GetComponent<EnemyHealth>();
        if (_health != null) _health.OnDamaged += HandleDamaged;
    }

    private void OnDisable()
    {
        if (_health != null) _health.OnDamaged -= HandleDamaged;
    }

    private void HandleDamaged(DamageInfo info, float hp01)
    {
        if (_broken) return;                       // 破防期间不再累计

        float cut = info.poiseDamage > 0.01f ? info.poiseDamage : fallbackPoiseDamage;
        _poise = Mathf.Max(0f, _poise - cut);
        _regenTimer = Mathf.Max(0f, regenDelay);

        if (logHits)
            Debug.Log(string.Format("[Poise] {0} 削韧 {1:0.#} → {2:0.#}/{3:0.#}",
                name, cut, _poise, maxPoise), this);

        if (_poise <= 0.001f) Break();
    }

    private void Break()
    {
        _broken = true;
        _breakTimer = Mathf.Max(0.2f, breakRecover);
        if (OnBroken != null) OnBroken();
        if (logHits) Debug.Log("[Poise] " + name + " 破防", this);
    }

    private void Update()
    {
        if (_broken)
        {
            _breakTimer -= Time.deltaTime;
            if (_breakTimer <= 0f)
            {
                _broken = false;
                _poise = maxPoise;
                _regenTimer = 0f;
            }
            return;
        }

        if (_poise >= maxPoise) return;

        if (_regenTimer > 0f) { _regenTimer -= Time.deltaTime; return; }
        _poise = Mathf.Min(maxPoise, _poise + regenPerSec * Time.deltaTime);
    }

    /// <summary>调试 / 复活：回满韧性</summary>
    public void ResetPoise()
    {
        _broken = false;
        _breakTimer = 0f;
        _poise = maxPoise;
        _regenTimer = 0f;
    }
}
