using UnityEngine;

/// <summary>
/// 掉坑保护：角色掉到 <see cref="fallY"/> 以下时，送回最后一次站稳的位置。
///
/// 为什么需要：分区分台之后，平台之间是 4 格宽的断崖，主角与怪物都可能被击退 /
/// 走空掉进去。原先整张地图是一块连续地面，掉坑是不可能的，所以项目里没有兜底。
///
/// 口径：
///   · 「站稳」= 竖直速度接近 0（贴地 / 站在桥上 / 站在台阶上），每帧更新缓存点；
///   · 掉到阈值以下不做伤害结算，直接瞬移回去并把速度清零 —— 这是测试场的兜底，
///     不是正式关卡的死亡逻辑（正式版应该接 PlayerStatusSim.Die() + 复活点）。
///   · 不用 Collider 触发器是因为坑底没有任何碰撞体，触发器根本不会触发。
/// </summary>
[DisallowMultipleComponent]
public class FallGuard : MonoBehaviour
{
    [Tooltip("掉到这个高度以下就送回安全点。地面顶面是 y=1，坑深到 -9，取 -5 足够早")]
    public float fallY = -5f;

    [Tooltip("记录安全点时允许的最大竖直速度。太大 = 把空中位置当安全点")]
    public float settledVy = 0.6f;

    [Tooltip("被送回后清零速度。刚体缺失时只改位置")]
    public bool resetVelocity = true;

    private Rigidbody2D _rb;
    private Vector3 _safe;

    private void Awake()
    {
        _rb = GetComponent<Rigidbody2D>();
        _safe = transform.position;
    }

    private void FixedUpdate()
    {
        Vector3 p = transform.position;

        if (p.y > fallY)
        {
            // 只有「几乎不上下动」的位置才当安全点，避免把起跳最高点记成落点
            if (_rb == null || Mathf.Abs(_rb.velocity.y) < settledVy) _safe = p;
            return;
        }

        transform.position = _safe;
        if (resetVelocity && _rb != null) _rb.velocity = Vector2.zero;
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(1f, 0.35f, 0.2f, 0.8f);
        Gizmos.DrawLine(new Vector3(transform.position.x - 6f, fallY),
                        new Vector3(transform.position.x + 6f, fallY));
    }
}
