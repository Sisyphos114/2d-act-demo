using UnityEngine;

/// <summary>
/// 相机微抖（camera shake）：卡肉时给镜头一点位移，这是打击感的另一半。
/// 只顿不抖 = 画面"卡住"，顿 + 抖 = "砸实了"。
///
/// 和 CameraFollowPlayer 的配合（这是唯一需要小心的地方）：
///   跟随脚本在 LateUpdate 里 `Lerp(transform.position, target, smooth)` —— 它的**起点是当前位置**。
///   如果我在它之后直接加偏移，下一帧 Lerp 就从「含偏移的位置」出发，
///   抖动会被平滑吃掉大半，还会让镜头整体缓慢漂移。
///   所以：**Update 里先把上一帧的偏移还原，LateUpdate 末尾再加新的**。
///   Unity 保证「所有 Update」早于「所有 LateUpdate」，还原一定发生在跟随计算之前。
///   本类用 [DefaultExecutionOrder(10000)] 保证自己排在跟随脚本之后。
///
/// 计费用 unscaledTime：卡肉（timeScale=0）期间镜头照样抖，否则冻帧时画面是死板的。
/// </summary>
[DefaultExecutionOrder(10000)]
[DisallowMultipleComponent]
public class CameraShake : MonoBehaviour
{
    [Header("幅度（世界单位）")]
    [Tooltip("最轻的命中（轻攻击 0.1s 卡肉）对应幅度")]
    public float minStrength = 0.05f;
    [Tooltip("最重的命中（跳砸 0.25s 卡肉）对应幅度")]
    public float maxStrength = 0.15f;

    [Header("形态")]
    [Tooltip("抖动频率（次/秒）")]
    public float frequency = 34f;
    [Tooltip("衰减曲线指数：越大收得越快、越干脆")]
    public float decayPower = 2.0f;
    [Tooltip("额外的轻微旋转（度）。2D 里少量旋转很有效，超过 1.5 度会晕")]
    public float rotationDegrees = 0.6f;

    private Vector3 _applied;          // 上一帧已经加到 transform 上的偏移
    private float _rotationApplied;    // 上一帧加过的旋转（度）
    private float _timeLeft;
    private float _duration;
    private float _strength;
    private float _seed;

    private static CameraShake _instance;

    // ==================== 对外入口 ====================
    /// <summary>
    /// 按卡肉时长自动定强度 —— 顿得越久说明打得越重，抖得也越狠。
    /// 这样所有命中（玩家打怪 / 怪打玩家）只要走 HitStop，就自动带抖动，不用到处加调用。
    /// </summary>
    public static void PulseForHitstop(float hitstopSeconds)
    {
        if (hitstopSeconds <= 0f) return;

        CameraShake cs = Ensure();
        if (cs == null) return;

        // 0.08s（杂兵普攻）→ 最轻；0.25s（跳砸）→ 最重
        float t = Mathf.InverseLerp(0.08f, 0.25f, hitstopSeconds);
        float strength = Mathf.Lerp(cs.minStrength, cs.maxStrength, t);
        // 抖动时长比卡肉略长一点点，冻结结束后还有一个"余震"尾音
        float dur = hitstopSeconds * 1.35f + 0.03f;
        cs.Play(strength, dur);
    }

    /// <summary>手动指定幅度与时长（特殊演出用）</summary>
    public static void Pulse(float strength, float duration)
    {
        CameraShake cs = Ensure();
        if (cs != null) cs.Play(strength, duration);
    }

    private void Play(float strength, float duration)
    {
        // 取更强的那个，不叠加（叠加会抖到失控）
        if (strength >= _strength || _timeLeft <= 0f)
        {
            _strength = Mathf.Max(strength, _strength * (_timeLeft / Mathf.Max(0.01f, _duration)));
            _duration = Mathf.Max(0.02f, duration);
            _timeLeft = _duration;
            _seed = Random.value * 100f;
        }
        else
        {
            // 已有更强的在抖：只延长一点
            _timeLeft = Mathf.Max(_timeLeft, duration * 0.6f);
            _duration = Mathf.Max(_duration, _timeLeft);
        }
    }

    // ==================== 偏移计算 ====================
    void Update()
    {
        // ① 还原上一帧加的偏移（必须在 CameraFollowPlayer 的 LateUpdate 之前）
        if (_applied != Vector3.zero || _rotationApplied != 0f)
        {
            transform.position -= _applied;
            if (_rotationApplied != 0f)
                transform.rotation = transform.rotation * Quaternion.Euler(0f, 0f, -_rotationApplied);
            _applied = Vector3.zero;
            _rotationApplied = 0f;
        }
    }

    void LateUpdate()
    {
        if (_timeLeft <= 0f) return;

        _timeLeft -= Time.unscaledDeltaTime;
        if (_timeLeft <= 0f) return;

        float k = Mathf.Clamp01(_timeLeft / Mathf.Max(0.01f, _duration));
        float falloff = Mathf.Pow(k, decayPower);          // 前猛后收
        float amp = _strength * falloff;

        float t = (Time.unscaledTime - _seed) * frequency;
        // Perlin 噪声比纯 sin 更"手抖"，两个轴用不同偏移取不相关
        float nx = Mathf.PerlinNoise(t, _seed) * 2f - 1f;
        float ny = Mathf.PerlinNoise(_seed, t) * 2f - 1f;

        Vector3 off = new Vector3(nx * amp, ny * amp * 0.85f, 0f);
        transform.position += off;
        _applied = off;

        if (rotationDegrees > 0.001f)
        {
            float r = nx * rotationDegrees * falloff;
            transform.rotation = transform.rotation * Quaternion.Euler(0f, 0f, r);
            _rotationApplied = r;
        }
    }

    void OnDisable()
    {
        // 被禁用时把偏移还原，否则相机会永久停在一个偏移位置
        if (_applied != Vector3.zero)
        {
            transform.position -= _applied;
            _applied = Vector3.zero;
        }
        if (_rotationApplied != 0f)
        {
            transform.rotation = transform.rotation * Quaternion.Euler(0f, 0f, -_rotationApplied);
            _rotationApplied = 0f;
        }
        _timeLeft = 0f;
    }

    // ==================== 自动挂载（不改场景） ====================
    private static CameraShake Ensure()
    {
        if (_instance != null) return _instance;

        Camera cam = Camera.main;
        if (cam == null) return null;

        _instance = cam.GetComponent<CameraShake>();
        if (_instance == null)
        {
            // 运行时挂：退出 Play 就消失，不会写进场景文件
            // （另一个 agent 在调 World_Demo 的场景布局，这边不去碰它）
            _instance = cam.gameObject.AddComponent<CameraShake>();
        }
        return _instance;
    }
}
