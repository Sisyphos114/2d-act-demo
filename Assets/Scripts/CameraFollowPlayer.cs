using UnityEngine;

public class CameraFollowPlayer : MonoBehaviour
{
    [Header("玩家物体")]
    public Transform player;
    [Header("跟随平滑度，数值越大越顺滑，0=瞬间跟随")]
    public float smoothSpeed = 0.08f;

    [Header("镜头取景")]
    [Tooltip("正交尺寸基准值。1080p 下 4.21875 = 画面中 1 个世界单位正好 128 像素，\n" +
             "项目里 PPU=128、缩放=1 的场景素材就是 1:1 显示，不会糊。\n" +
             "调小=推近，调大=拉远。自动放宽只会在它之上放大，不会把它压小。")]
    public float orthographicSize = 4.21875f;

    [Tooltip("相机锁定的高度（世界坐标 Y）。越小画面越往下压，地面占屏幕越多。")]
    public float lockedY = 3f;

    [Header("切换角色")]
    [Tooltip("切换操控角色时镜头飞过去的时长（秒）。0 = 直接瞬移\n" +
             "用固定时长而不是固定速度：角色分布在整张地图上（相隔上百单位），" +
             "按 26u/s 平移要十几秒，玩家会以为卡住了")]
    public float switchPanDuration = 0.45f;

    [Header("按目标体型自动放宽（机甲 / 巨体型）")]
    [Tooltip("开启后，正交尺寸会在 orthographicSize 基准上，按跟随目标的实际身高自动放宽。\n" +
             "目标比基准矮时**不会**推近（保持 orthographicSize），避免普通小怪把镜头怼到脸上。\n" +
             "机甲体高从 3.42u 放大到 6.00u 后，靠它自动算到 ≈6.1，跳 7.2u 也不会切头。")]
    public bool autoFitToTarget = true;

    [Tooltip("目标身高占画面高度的比例。0.52 = 角色占一半左右，视野随体型等比放宽。\n" +
             "机甲 6u 体高在 0.52 下需要 ortho≈6.12（可见高 12.2u）。")]
    [Range(0.2f, 0.95f)]
    public float fitFill = 0.52f;

    [Tooltip("额外余量倍率：1.06 = 头顶和脚下各多留 3%。")]
    public float fitMargin = 1.06f;

    [Tooltip("自动放宽的上限。防止极端大体型把画面拉成远景，人物糊成一粒。")]
    public float fitMaxSize = 12f;

    [Tooltip("放宽 / 收回的过渡速度（世界单位每秒）。0 = 立即生效（会跳变，不推荐）。")]
    public float fitSpeed = 3.5f;

    private float fixedY;
    private bool _panning;
    private float _panT;
    private float _panFromX;

    // ---- 自动放宽取景 ----
    private float _sizeNow;      // 当前真正生效的正交尺寸（平滑值）
    private bool _sizeInit;      // false 表示还没算过，用 orthographicSize 兜底
    private float _sizeFloor;    // 外部强制下限（骑乘机甲时由 PlayableMecha 传入）
    private Transform _probeTarget;
    private Collider2D _probeCol;
    private SpriteRenderer _probeSr;

    /// <summary>当前生效的正交尺寸（含自动放宽后的结果），供调试 / 外部读取。</summary>
    public float CurrentSize { get { return _sizeInit ? _sizeNow : orthographicSize; } }

    void Awake()
    {
        _sizeNow = orthographicSize;
        _sizeInit = true;
        ApplyFraming();
        fixedY = transform.position.y; //锁定相机Y轴高度，不会上下晃动
    }

    void OnValidate()
    {
        if (orthographicSize < 0.1f) orthographicSize = 0.1f;
        if (!Application.isPlaying)
        {
            _sizeInit = false;
            _sizeNow = orthographicSize;
            ApplyFraming();
        }
    }

    /// <summary>当前锁定高度（世界 Y）。骑乘机甲起跳/推进时由 PlayableMecha 读它做抬升基准。</summary>
    public float LockedHeight { get { return lockedY; } }

    /// <summary>
    /// 运行时改锁定高度。必须同时改 fixedY —— LateUpdate 用的是 Awake 里缓存的 fixedY，
    /// 只改 lockedY 不会生效（这是本项目镜头"只跟 X 不跟 Y"的实现方式）。
    /// 机甲跳 7u 会直接飞出画面，所以骑乘期间需要这条通道。
    /// </summary>
    public void SetLockedHeight(float y)
    {
        lockedY = y;
        fixedY = y;
    }

    /// <summary>
    /// 外部强制的最小取景尺寸（骑乘机甲时用）。传 0 或负数取消。
    /// 注意它只是**下限**：自动放宽算出来更大时以自动值为准。
    /// </summary>
    public void SetSizeFloor(float size)
    {
        _sizeFloor = size > 0f ? size : 0f;
    }

    /// <summary>把取景参数真正写进相机：正交尺寸（含自动放宽）+ 锁定高度。</summary>
    public void ApplyFraming()
    {
        var cam = GetComponent<Camera>();
        if (cam != null)
        {
            cam.orthographic = true;
            cam.orthographicSize = _sizeInit ? Mathf.Max(0.1f, _sizeNow) : Mathf.Max(0.1f, orthographicSize);
        }
        Vector3 p = transform.position;
        p.y = lockedY;
        transform.position = p;
    }

    /// <summary>
    /// 换跟随目标（切换操控角色时由 CharacterRoster 调用）。
    /// animate=true 时在 switchPanDuration 内缓动过去，玩家能看清镜头飞向哪；false 直接瞬移。
    /// </summary>
    public void Focus(Transform target, bool animate = true)
    {
        player = target;
        _panFromX = transform.position.x;
        _panT = 0f;
        _panning = animate && switchPanDuration > 0.01f;
    }

    void LateUpdate()
    {
        if (player == null) return;

        // 先按当前目标体型算取景尺寸，再跟位置（尺寸和位置同帧生效，不会互相拉扯）
        TickSize(Time.unscaledDeltaTime);

        //只跟随X轴，Y保持固定不变
        float targetX = player.position.x;

        if (_panning)
        {
            // 跨屏切换：固定时长 + SmoothStep，起点是切换那一刻的相机 x，
            // 终点每帧取角色当前位置（角色可能已经在走）
            _panT += Time.unscaledDeltaTime / Mathf.Max(0.01f, switchPanDuration);
            float e = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(_panT));
            transform.position = new Vector3(Mathf.Lerp(_panFromX, targetX, e), fixedY, transform.position.z);
            if (_panT >= 1f) _panning = false;
            return;
        }

        Vector3 targetPos = new Vector3(targetX, fixedY, transform.position.z);
        transform.position = Vector3.Lerp(transform.position, targetPos, smoothSpeed);
    }

    // ============================================================
    // 自动放宽取景
    // ============================================================
    private void TickSize(float dt)
    {
        float target = Mathf.Max(0.1f, orthographicSize);

        if (autoFitToTarget && player != null)
        {
            float bodyH = TargetBodyHeight(player);
            if (bodyH > 0.01f)
            {
                float fill = Mathf.Clamp(fitFill, 0.2f, 0.95f);
                float margin = Mathf.Max(1f, fitMargin);
                // 让身高 bodyH 占可见高度(2*size)的 fill 比例 → size = bodyH*margin / (2*fill)
                float need = bodyH * margin / (2f * fill);
                if (need > target) target = need;   // 只放宽，不推近
            }
        }

        if (_sizeFloor > 0.01f && _sizeFloor > target) target = _sizeFloor;
        if (fitMaxSize > 0.1f && target > fitMaxSize) target = fitMaxSize;

        if (!_sizeInit)
        {
            _sizeNow = target;
            _sizeInit = true;
        }
        else if (dt > 0f && fitSpeed > 0.01f)
        {
            _sizeNow = Mathf.MoveTowards(_sizeNow, target, fitSpeed * dt);
        }
        else
        {
            _sizeNow = target;
        }

        var cam = GetComponent<Camera>();
        if (cam != null && !Mathf.Approximately(cam.orthographicSize, _sizeNow))
            cam.orthographicSize = _sizeNow;
    }

    /// <summary>
    /// 目标身高的世界尺寸：优先碰撞盒（就是命中判定用的那个盒子，最贴近"能打到的范围"），
    /// 没有碰撞盒才退回根节点精灵。**不做子节点合并** —— 血条、武器是运行时挂在头顶/手上的，
    /// 合并会把身高算虚高，镜头会莫名其妙被推远。
    /// </summary>
    private float TargetBodyHeight(Transform t)
    {
        if (t == null) return 0f;

        if (_probeTarget != t)
        {
            _probeTarget = t;
            _probeCol = t.GetComponent<Collider2D>();
            _probeSr = t.GetComponent<SpriteRenderer>();
        }

        if (_probeCol != null && _probeCol.enabled) return _probeCol.bounds.size.y;
        if (_probeSr != null && _probeSr.sprite != null) return _probeSr.bounds.size.y;
        return 0f;
    }
}
