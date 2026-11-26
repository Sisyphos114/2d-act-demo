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

    private float fixedY;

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

    void LateUpdate()
    {
        if (player == null) return;

        //只跟随X轴，Y保持固定不变
        Vector3 targetPos = new Vector3(player.position.x, fixedY, transform.position.z);
        transform.position = Vector3.Lerp(transform.position, targetPos, smoothSpeed);
    }
}
