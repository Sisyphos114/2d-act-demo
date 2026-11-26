using UnityEngine;

/// <summary>
/// 序列帧特效播放器（占位特效的驱动器）。
/// 挂在特效 Prefab 上，播完按帧数组长度自动销毁，不需要 Animator / AnimationClip。
///
/// 关键：默认用 **unscaledDeltaTime** —— 命中顿帧时 Time.timeScale = 0，
/// 特效必须照常播，否则会出现"打中了但火花定格"的怪感。
///
/// 换成正式美术时：
///   简单序列帧 → 直接替换 Prefab 里 frames 数组（或换图后重跑生成菜单）
///   复杂特效（粒子/拖尾/Shader）→ 整个 Prefab 换掉即可，本脚本可有可无，
///   只要 Prefab 自己会销毁（或在 FxAutoDestroy 上设生命周期）
/// </summary>
[RequireComponent(typeof(SpriteRenderer))]
public class FxSpriteBurst : MonoBehaviour
{
    public Sprite[] frames;
    [Tooltip("播放帧率（帧/秒）")]
    public float fps = 40f;
    [Tooltip("勾选时不受 Time.timeScale 影响（顿帧期间照样播）")]
    public bool useUnscaledTime = true;
    [Tooltip("播完是否自动销毁；关掉则留给 Prefab 自己的生命周期逻辑")]
    public bool destroyWhenDone = true;

    private SpriteRenderer _sr;
    private float _t;
    private bool _inited;

    void Awake()
    {
        _sr = GetComponent<SpriteRenderer>();
    }

    void OnEnable()
    {
        _t = 0f;
        _inited = false;
        if (frames != null && frames.Length > 0)
        {
            _sr.sprite = frames[0];
            _inited = true;
        }
    }

    void Update()
    {
        if (frames == null || frames.Length == 0)
        {
            if (destroyWhenDone) Destroy(gameObject);
            return;
        }
        if (!_inited)
        {
            _sr.sprite = frames[0];
            _inited = true;
        }

        _t += useUnscaledTime ? Time.unscaledDeltaTime : Time.deltaTime;
        int i = Mathf.FloorToInt(_t * Mathf.Max(1f, fps));
        if (i >= frames.Length)
        {
            if (destroyWhenDone) Destroy(gameObject);
            return;
        }
        _sr.sprite = frames[i];
    }
}
