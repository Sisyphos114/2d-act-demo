using UnityEngine;

/// <summary>
/// 臭企鹅「飞踢」的**地面绿色速度线**特效。
///
/// 来历
/// ----
/// 新原画在 #17~#29（正好是起跳→落地的空中段）画了一条贴着地面的绿色动感线。
/// 它原本是精灵表格子内的像素，会跟着 transform 一起移动 —— 于是看起来
/// 「跟着企鹅飞」。现在把它从精灵表里剥离出来（见 PenguinSpritePipeline/
/// newkick_speedline.py），由本组件在运行时生成一个独立对象播放：
///
///   世界 Y 永远锁死在生成瞬间的**地面高度**，只跟随企鹅的 X
///   （followX=true）—— 于是它始终贴在地面上，不再升空。
///
/// 帧映射
/// ------
/// 贴图 KickSpeedLineRight/Left.png 共 13 帧，与动画帧一一对应：
///   特效第 1 帧  = 原画 #17 = 起跳瞬间
///   特效第 13 帧 = 原画 #29 = 落地前一帧
/// 因此 15fps 播放 13 帧 = 13/15 秒 = kickLandTime - kickTakeoffTime，
/// 正好覆盖空中段；落地后（原画 #30 起已无绿线）对象自行销毁。
///
/// 由 PenguinNPCAI 在**起跳瞬间**实例化（见 UpdateKick 的 kickTookOff 分支）。
/// </summary>
public class KickSpeedLineFx : MonoBehaviour
{
    [Header("帧序列（13 帧 = 原画 #17~#29）")]
    [Tooltip("朝右的 13 帧；由 KickSpeedLineRight.png 切片按顺序拖入")]
    public Sprite[] framesRight;
    [Tooltip("朝左的 13 帧；由 KickSpeedLineLeft.png 切片按顺序拖入")]
    public Sprite[] framesLeft;

    [Header("播放参数")]
    [Tooltip("帧率，必须与企鹅动画一致（15）")]
    public float frameRate = 15f;
    [Tooltip("出现前的延迟（秒）。起跳瞬间生成时填 0")]
    public float delay = 0f;
    [Tooltip("总时长（秒）；超过即自动销毁。空中段 = 13/15")]
    public float duration = 13f / 15f;

    [Header("锚定方式")]
    [Tooltip("勾选：世界 Y 锁死在生成时的地面高度，只跟随企鹅的 X —— 绿线留在地面滑行。\n" +
             "取消：完全钉在起跳点不动（不跟随）。两种都不会升空。")]
    public bool followX = true;

    /// <summary>生成时由 PenguinNPCAI 调用，指定朝向/跟随目标/时序。</summary>
    public void Setup(int direction, Transform owner, float delayTime, float durationTime)
    {
        dir = direction >= 0 ? 1 : -1;
        _owner = owner;
        delay = delayTime;
        duration = durationTime;
    }

    [HideInInspector] public int dir = 1;

    private Transform _owner;
    private SpriteRenderer _sr;
    private Vector3 _anchor;      // 生成瞬间的位置（其 y 即地面高度）
    private float _t;
    private bool _done;

    private void Awake()
    {
        _sr = GetComponent<SpriteRenderer>();
        _anchor = transform.position;
        if (_sr != null) _sr.enabled = false;   // 起始帧之前不显示
    }

    private void Update()
    {
        if (_done) return;

        _t += Time.deltaTime;
        float u = _t - delay;
        if (u < 0f) return;

        Sprite[] arr = (dir >= 0) ? framesRight : framesLeft;
        if (u >= duration || arr == null || arr.Length == 0)
        {
            _done = true;
            Destroy(gameObject);
            return;
        }

        if (_sr == null) return;
        int n = Mathf.Clamp(Mathf.FloorToInt(u * frameRate), 0, arr.Length - 1);
        _sr.sprite = arr[n];
        _sr.enabled = true;

        // 只动 X，Y 始终回到生成时的地面高度
        Vector3 p = _anchor;
        if (followX && _owner != null) p.x = _owner.position.x;
        transform.position = p;
    }
}
