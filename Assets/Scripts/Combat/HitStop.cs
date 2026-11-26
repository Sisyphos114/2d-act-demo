using UnityEngine;

/// <summary>
/// 卡肉（hitstop / 顿帧）的**唯一入口**。
///
/// 为什么必须收成一个服务：原来 LightAttackCombo / PlayerController / PlayerStatusSim
/// 各自 `Time.timeScale = 0` + 自己的协程恢复。问题在于**它们互不知情**——
/// 玩家这一刀冻 0.10s，同一帧精英怪的跳砸冻 0.24s，谁先结束谁就把 timeScale 拉回 1，
/// 另一个的冻结直接被砍掉。越是「双方同时命中」越容易踩，而这恰好是打击感最需要的一帧。
///
/// 语义：
///   - 多次请求**取最长的剩余时间**（长冻帧不会被短冻帧缩短，短冻帧也不会延后结束）
///   - 冻结期间再请求，只延长不重算起点
///   - 全程用 **unscaledTime** 计时（timeScale = 0 时 Time.deltaTime 是 0，只能用真实时间）
///
/// 用法：`HitStop.Request(0.1f);`  不需要关心谁先谁后、也不需要配对调用 Reset。
/// </summary>
public static class HitStop
{
    /// <summary>冻结结束时刻（Time.unscaledTime）</summary>
    private static float _endAt;
    /// <summary>冻结前的 timeScale（支持在慢动作里命中，恢复时还原成慢动作而不是 1）</summary>
    private static float _restoreScale = 1f;
    private static Runner _runner;

    /// <summary>当前是否处于冻结</summary>
    public static bool IsActive { get { return _endAt > 0f && Time.unscaledTime < _endAt; } }

    /// <summary>剩余冻结时间（秒，真实时间）</summary>
    public static float Remaining
    {
        get { return _endAt > 0f ? Mathf.Max(0f, _endAt - Time.unscaledTime) : 0f; }
    }

    /// <summary>
    /// 请求一次冻结。seconds &lt;= 0 直接忽略；已经在冻更久的则不动。
    /// </summary>
    public static void Request(float seconds)
    {
        if (seconds <= 0f) return;

        EnsureRunner();

        float now = Time.unscaledTime;
        float end = now + seconds;

        // 已经在冻更久的：不缩短（这是「长冻帧不被短冻帧吃掉」的关键）
        if (_endAt > now && end <= _endAt) return;

        if (_endAt <= now)
        {
            // 新的一次冻结：记住进入时的 timeScale（正常情况下是 1）
            _restoreScale = Time.timeScale > 0f ? Time.timeScale : 1f;
        }
        else
        {
            // 延长已有冻结：restoreScale 保持第一次进入时的值
        }

        _endAt = end;
        Time.timeScale = 0f;

        // 卡肉和相机抖动永远同源：只要冻结就抖，抖的强度由冻结时长决定
        // （0.08s 杂兵普攻最轻 → 0.25s 跳砸最重）。放在这里而不是各个攻击方，
        // 是为了不出现「冒了一个新招式忘了加抖动」的情况。
        CameraShake.PulseForHitstop(seconds);
    }

    /// <summary>立即结束冻结并还原 timeScale（切场景 / 禁用 / 调试用）</summary>
    public static void ForceReset()
    {
        _endAt = 0f;
        if (Time.timeScale <= 0f) Time.timeScale = _restoreScale > 0f ? _restoreScale : 1f;
    }

    private static void EnsureRunner()
    {
        if (_runner != null) return;
        GameObject go = new GameObject("[HitStop]");
        UnityEngine.Object.DontDestroyOnLoad(go);
        _runner = go.AddComponent<Runner>();
    }

    /// <summary>
    /// 计时宿主。用 Update 而不是协程：timeScale=0 时 Update 照常每帧执行，
    /// 而 Update 里能直接比对 unscaledTime，比 WaitForSecondsRealtime 更容易做
    /// 「被延长了就在新的一帧重新算」。
    /// </summary>
    private class Runner : MonoBehaviour
    {
        // 场景加载后建一次宿主，避免第一次命中时现造（虽然申请也兜住了）
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap() { EnsureRunner(); }

        void Update()
        {
            if (_endAt > 0f && Time.unscaledTime >= _endAt)
            {
                Time.timeScale = _restoreScale > 0f ? _restoreScale : 1f;
                _endAt = 0f;
            }
        }

        void OnDisable() { ForceReset(); }
    }
}
