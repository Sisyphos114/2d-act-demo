using UnityEngine;

public class CameraFollowPlayer : MonoBehaviour
{
    [Header("玩家物体")]
    public Transform player;
    [Header("跟随平滑度，数值越大越顺滑，0=瞬间跟随")]
    public float smoothSpeed = 0.08f;

    [Header("镜头取景")]
    [Tooltip("正交尺寸。1080p 下 4.21875 = 画面中 1 个世界单位正好 128 像素，\n" +
             "项目里 PPU=128、缩放=1 的场景素材就是 1:1 显示，不会糊。\n" +
             "调小=推近，调大=拉远。")]
    public float orthographicSize = 4.21875f;

    [Tooltip("相机锁定的高度（世界坐标 Y）。越小画面越往下压，地面占屏幕越多。")]
    public float lockedY = 3f;

    [Header("切换角色")]
    [Tooltip("切换操控角色时镜头飞过去的时长（秒）。0 = 直接瞬移\n" +
             "用固定时长而不是固定速度：角色分布在整张地图上（相隔上百单位），" +
             "按 26u/s 平移要十几秒，玩家会以为卡住了")]
    public float switchPanDuration = 0.45f;

    private float fixedY;
    private bool _panning;
    private float _panT;
    private float _panFromX;

    void Awake()
    {
        ApplyFraming();
        fixedY = transform.position.y; //锁定相机Y轴高度，不会上下晃动
    }

    void OnValidate()
    {
        if (orthographicSize < 0.1f) orthographicSize = 0.1f;
        if (!Application.isPlaying) ApplyFraming();
    }

    /// <summary>把取景参数真正写进相机：正交尺寸 + 锁定高度。</summary>
    public void ApplyFraming()
    {
        var cam = GetComponent<Camera>();
        if (cam != null)
        {
            cam.orthographic = true;
            cam.orthographicSize = orthographicSize;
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
}
