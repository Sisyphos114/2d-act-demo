using UnityEngine;

/// <summary>
/// 视差相机驱动（适配本项目「角色不做 Transform 位移、只播原地动画」的硬约定）：
/// 按住 D / A（或 → / ←）时相机横向平移，营造关卡推进感，视差层随之滚动；
/// 按住 LeftShift 时为跑动速度。W/S 的纯竖向输入不移动相机。
/// R 键：相机 x 归零，方便测试。
/// </summary>
[RequireComponent(typeof(Camera))]
public class ParallaxCameraDriver : MonoBehaviour
{
    [Header("推进速度（世界单位/秒）")]
    [Tooltip("走动时相机推进速度（对应地面后退速度）")]
    [Min(0f)]
    public float walkSpeed = 3f;

    [Tooltip("跑动（按住 LeftShift）时相机推进速度")]
    [Min(0f)]
    public float runSpeed = 6f;

    private Transform _t;

    void Awake()
    {
        _t = transform;
    }

    void LateUpdate()
    {
        bool right = Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow);
        bool left  = Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow);
        int dir = (right ? 1 : 0) - (left ? 1 : 0);

        if (dir != 0)
        {
            bool run = Input.GetKey(KeyCode.LeftShift);
            Vector3 p = _t.position;
            p.x += dir * (run ? runSpeed : walkSpeed) * Time.deltaTime;
            _t.position = p;
        }

        if (Input.GetKeyDown(KeyCode.R))
        {
            Vector3 p = _t.position;
            p.x = 0f;
            _t.position = p;
        }
    }
}
