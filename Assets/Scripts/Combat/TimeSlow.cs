using UnityEngine;

/// <summary>
/// 【已废弃 / DEPRECATED】全局 timeScale 慢放。2026-11-06 起完美闪避改用 EnemyFreeze：
/// 只冻结触发瞬间画面里已有的怪，玩家与特效保持正常时间，因此不再需要本服务，
/// 也不再需要配套的那整套「玩家侧时间补偿」。
///
/// 保留文件仅作备用（若以后要做"整个世界一起慢"的电影感效果可以再启用），
/// 目前项目中没有任何调用点 —— 请勿在战斗逻辑里再调用 TimeSlow.Request。
///
/// 慢动作（时间减速）的唯一入口。目前只有「完美闪避」在用。
///
/// 为什么不直接写 Time.timeScale = 0.3：
///   HitStop 也会改 timeScale，而且它的语义是「冻结结束后还原成进入时的值」。
///   如果两边各自随意赋值，慢动作期间吃到一次顿帧，冻结结束时会把 timeScale 还原成慢速值，
///   慢动作结束后画面就永远卡在 0.3 —— 这类问题排查起来极其费时。
///
/// 与 HitStop 的分工：
///   - HitStop：瞬时冻结（timeScale = 0），用 unscaledTime 计时，结束时还原
///   - TimeSlow：持续慢放（timeScale = slowScale），同样 unscaledTime 计时
///   - 两者同时存在时**以 HitStop 为准**（冻结期间不去抢 timeScale），
///     冻结结束后由本服务重新压到慢速值；慢动作已过期但还在冻结里的话，
///     等冻结结束再还原成 1（见 Runner.Update 的 _pendingRestore）。
///
/// 用法：`TimeSlow.Request(0.55f, 0.32f);`  不需要配对调用 Reset。
/// </summary>
public static class TimeSlow
{
    /// <summary>慢动作结束时刻（Time.unscaledTime）</summary>
    private static float _endAt;
    /// <summary>目标时间倍率</summary>
    private static float _slowScale = 0.3f;
    /// <summary>慢动作已过期、但被冻结挡住，等解冻后要还原成 1</summary>
    private static bool _pendingRestore;
    private static Runner _runner;

    public static bool IsActive { get { return _endAt > 0f && Time.unscaledTime < _endAt; } }
    public static float Scale { get { return _slowScale; } }

    /// <summary>
    /// 请求一次慢动作。duration 用**真实时间**（秒），scale 是目标 timeScale（0~1）。
    /// 已在慢动作中再次请求 → 重新计时（可以靠连续完美闪避续上）。
    /// </summary>
    public static void Request(float duration, float scale)
    {
        if (duration <= 0f) return;
        scale = Mathf.Clamp(scale, 0.05f, 1f);

        EnsureRunner();

        _slowScale = scale;
        _endAt = Time.unscaledTime + duration;
        _pendingRestore = false;

        // 冻结中不抢 timeScale：HitStop 结束时它会还原成进入时的值（就是我们想要的慢速）
        if (!HitStop.IsActive) Time.timeScale = _slowScale;
    }

    /// <summary>立即结束慢动作并还原（切场景 / 调试用）</summary>
    public static void ForceReset()
    {
        _endAt = 0f;
        _pendingRestore = false;
        if (!HitStop.IsActive && Time.timeScale > 0f) Time.timeScale = 1f;
    }

    private static void EnsureRunner()
    {
        if (_runner != null) return;
        GameObject go = new GameObject("[TimeSlow]");
        Object.DontDestroyOnLoad(go);
        _runner = go.AddComponent<Runner>();
    }

    private class Runner : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap() { EnsureRunner(); }

        void Update()
        {
            bool frozen = HitStop.IsActive;

            // 到点：等冻结过去再还原，否则会把冻结状态清掉
            if (_pendingRestore)
            {
                if (!frozen)
                {
                    if (Time.timeScale > 0f) Time.timeScale = 1f;
                    _pendingRestore = false;
                }
                return;
            }

            if (_endAt <= 0f) return;

            if (Time.unscaledTime >= _endAt)
            {
                _endAt = 0f;
                if (frozen) { _pendingRestore = true; return; }   // 解冻后由上面那条分支还原成 1
                if (Time.timeScale > 0f) Time.timeScale = 1f;
                return;
            }

            // ---- 慢放进行中：冻结结束后必须**重新压回慢速** ----
            // 这是踩过的坑：完美闪避起手先 HitStop（timeScale=0），TimeSlow.Request 在冻结中
            // 按约定不去抢 timeScale，而 HitStop 解冻时还原的是"进入冻结前的值"= 1（不是慢速）。
            // 如果这里不补一手，慢放就永远不会生效 —— 表现是"完美闪避只有金光、世界并没有变慢"。
            if (!frozen && Mathf.Abs(Time.timeScale - _slowScale) > 0.001f)
                Time.timeScale = _slowScale;
        }
    }
}
