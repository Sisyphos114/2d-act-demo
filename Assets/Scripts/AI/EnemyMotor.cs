using UnityEngine;

/// <summary>
/// 敌人「运动层」：只负责把速度写进刚体、以及地面 / 墙 / 悬崖探测。
///
/// 从 PenguinNPCAI 里抽出来的那套探测逻辑（含踩过的坑）：
///   · Physics2D 开了 QueriesStartInColliders，射线起点落在自身碰撞体内会命中自己
///     → 脚下探测起点必须移到碰撞盒底边【下方】，且只探 Ground 图层；
///   · Tilemap 接缝会产生"幽灵顶点"斜法线，射线看不出来 → 额外提供接触式阻塞检测。
/// </summary>
[DisallowMultipleComponent]
public class EnemyMotor : MonoBehaviour
{
    [Header("物理")]
    public float gravityScale = 4f;

    [Header("探测")]
    [Tooltip("地面图层：只勾 Ground。不要用 Everything")]
    public LayerMask groundMask = 1 << 8;
    [Tooltip("脚下探测起点【高于脚底】多少 —— 必须为正！\n" +
             "2026-10-22 踩过的坑：刚体静止时会停在离地 0.01~0.02 处，" +
             "探针起点放在脚底【下方】会直接落进地面碰撞体内部，射线从内部出发打不中 → " +
             "所有方向都判成悬崖 → 敌人永远站着不动。")]
    public float footProbeLift = 0.06f;
    public float footProbeLength = 0.28f;
    public float edgeProbeForward = 0.45f;
    public float groundProbeLength = 0.7f;
    public float wallProbeLength = 0.5f;
    [Tooltip("接触法线水平分量超过该值即认为该方向被挡住")]
    public float contactBlockThreshold = 0.3f;
    [Tooltip("悬崖保护：前方探不到地面就清掉水平速度。\n" +
             "判定用【近/远双探针】：两点都探空才算悬崖 —— 单点会被 tilemap 接缝骗，\n" +
             "表现为「播着 Walk 却原地踏步」。只有在确有深坑、需要完全放开时才整个关掉。")]
    public bool ledgeGuard = true;

    [Header("攻击判定基准")]
    [Tooltip("true = 判定盒以根节点 x（视觉中心）为基准；false = 以碰撞盒中心为基准。\n" +
             "武士的碰撞盒是「只框躯干」的窄条（宽 0.63u、中心偏右 0.44u），\n" +
             "按碰撞盒算会让朝左 / 朝右的攻击距离差 0.88u，看起来「有时够得着有时够不着」。")]
    public bool hitAnchorOnPivot = false;

    private Rigidbody2D _rb;
    private BoxCollider2D _col;
    private bool _contactBlocked;
    private int _contactBlockedDir;

    public Rigidbody2D Body { get { return _rb; } }
    public Vector2 Velocity { get { return _rb != null ? _rb.velocity : Vector2.zero; } }

    private void Awake()
    {
        _rb = GetComponent<Rigidbody2D>();
        _col = GetComponent<BoxCollider2D>();
        if (_rb != null)
        {
            _rb.gravityScale = gravityScale;
            _rb.freezeRotation = true;
        }
    }

    /// <summary>
    /// 只改水平速度，保留重力造成的竖直速度。
    ///
    /// **所有水平移动都必须走这里** —— 因为悬崖保护写在这里。
    /// 之前保护只写在 ChaseMove 里，结果 Retreat（后撤）和 Dodge（后撤步）绕过检查，
    /// 实测两个怪会朝着反方向一路走下地形边缘掉到 killY 被销毁。
    /// </summary>
    public void SetVx(float vx)
    {
        if (_rb == null) return;

        if (Mathf.Abs(vx) > 0.01f && LedgeOrWallAhead(vx > 0f ? 1 : -1))
        {
            _rb.velocity = new Vector2(0f, _rb.velocity.y);
            return;
        }

        _rb.velocity = new Vector2(vx, _rb.velocity.y);
    }

    /// <summary>
    /// 水平推进是否真的生效（写进去后速度没被悬崖保护清掉）。
    /// 给 ChaseMove 用：被清掉却还播 Walk 就是玩家看到的「原地踏步」。
    /// </summary>
    public bool SetVxChecked(float vx)
    {
        SetVx(vx);
        if (_rb == null || Mathf.Abs(vx) < 0.01f) return false;
        return Mathf.Sign(_rb.velocity.x) == Mathf.Sign(vx) && Mathf.Abs(_rb.velocity.x) > 0.05f;
    }

    /// <summary>本帧是否存在墙体接触（不含悬崖）</summary>
    public bool WallAhead(int dir)
    {
        if (dir == 0 || _col == null) return false;
        Bounds b = _col.bounds;
        Vector2 wallO = new Vector2(b.center.x + Mathf.Sign(dir) * (b.extents.x + 0.05f),
                                    b.min.y + b.size.y * 0.25f);
        return Physics2D.Raycast(wallO, new Vector2(dir, 0f), wallProbeLength, groundMask);
    }

    /// <summary>
    /// 前方是不是悬崖或墙（不看是否 grounded —— 空中被击退时也要能判）。
    /// 注意不能用 collider.bounds 之外的东西：pivot 在不同角色/体型下不一样，
    /// 只有世界空间的碰撞盒才是可靠的"脚在哪"。
    /// </summary>
    public bool LedgeOrWallAhead(int dir)
    {
        if (dir == 0 || _col == null) return false;
        Bounds b = _col.bounds;

        // ① 前方的地面：脚底略上方 → 向前 → 向下探
        //    起点必须在脚底【之上】（见 footProbeLift 注释：起点在地面碰撞体内部射线打不中）
        //    ledgeGuard=false 时跳过这道（只在完全不要悬崖保护时用）
        if (ledgeGuard && LedgeAhead(b, dir)) return true;

        // ② 前方的墙：胸口高度水平探 0.35
        Vector2 wallO = new Vector2(b.center.x + dir * (b.extents.x + 0.05f), b.min.y + b.size.y * 0.25f);
        if (Physics2D.Raycast(wallO, new Vector2(dir, 0f), 0.35f, groundMask)) return true;

        return false;
    }

    /// <summary>
    /// 前方是否真的踩空。
    ///
    /// **近/远双探针**：两个采样点都探不到地面才算悬崖。
    /// 单点（原来只用 extents.x+0.35）在 tilemap 接缝、窄缝、台阶边缘会探空，
    /// 但再往外 0.1u 就有地面 —— 结果 SetVx 清速度、动画还在播 Walk，
    /// 实机就是「武士走两步停一下 / 原地踏步」（2026-11-12 用户第二次反馈）。
    /// 双探针能同时满足：接缝不误判、真悬崖（两点都空）照样拦住。
    /// </summary>
    private bool LedgeAhead(Bounds b, int dir)
    {
        float far = Mathf.Max(0.2f, edgeProbeForward);
        float near = Mathf.Max(0.1f, far - 0.15f);
        return !GroundAt(b, dir, near) && !GroundAt(b, dir, far);
    }

    private bool GroundAt(Bounds b, int dir, float forward)
    {
        Vector2 o = new Vector2(b.center.x + dir * (b.extents.x + forward), b.min.y + footProbeLift);
        return Physics2D.Raycast(o, Vector2.down, groundProbeLength, groundMask).collider != null;
    }

    /// <summary>调试：打印前方探测的原始数据</summary>
    public string ProbeReport()
    {
        if (_col == null) return name + " 没有 BoxCollider2D";
        Bounds b = _col.bounds;
        var sb = new System.Text.StringBuilder();
        sb.Append(name).Append(" bounds.min=").Append(b.min.ToString("0.00"))
          .Append(" min.y=").Append(b.min.y.ToString("0.000"))
          .Append(" extents.x=").Append(b.extents.x.ToString("0.000"))
          .Append(" mask=").Append(groundMask.value);
        for (int s = -1; s <= 1; s += 2)
        {
            Vector2 frontO = new Vector2(b.center.x + s * (b.extents.x + 0.35f), b.min.y + footProbeLift);
            var foot = Physics2D.Raycast(frontO, Vector2.down, groundProbeLength, groundMask);
            sb.Append("  dir=").Append(s).Append(" foot=")
              .Append(foot.collider != null ? foot.point.y.ToString("0.000") : "none")
              .Append(" ledge=").Append(LedgeOrWallAhead(s));
        }
        return sb.ToString();
    }

    public void StopX()
    {
        if (_rb == null) return;
        _rb.velocity = new Vector2(0f, _rb.velocity.y);
    }

    public void SetVelocity(Vector2 v)
    {
        if (_rb == null) return;
        _rb.velocity = v;
    }

    /// <summary>击退惯性衰减（受击期间不用每帧归零，让惯性真的把身体推出去）</summary>
    public void DampX(float decel, float epsilon = 0.05f)
    {
        if (_rb == null) return;
        Vector2 v = _rb.velocity;
        v.x *= Mathf.Exp(-Mathf.Max(0.1f, decel) * Time.deltaTime);
        if (Mathf.Abs(v.x) < epsilon) v.x = 0f;
        _rb.velocity = v;
    }

    public bool IsGrounded()
    {
        if (_col == null) return false;
        Bounds b = _col.bounds;
        Vector2 origin = new Vector2(b.center.x, b.min.y + footProbeLift);
        return Physics2D.Raycast(origin, Vector2.down, footProbeLength + footProbeLift, groundMask).collider != null;
    }

    /// <summary>dir 方向上是否撞墙 / 踩空</summary>
    public bool BlockedOrCliff(int dir)
    {
        if (dir == 0 || _col == null) return false;
        Bounds b = _col.bounds;

        Vector2 wallOrigin = new Vector2(
            b.center.x + Mathf.Sign(dir) * (b.extents.x + 0.05f),
            b.min.y + b.size.y * 0.25f);
        if (Physics2D.Raycast(wallOrigin, new Vector2(dir, 0f), wallProbeLength, groundMask)) return true;

        // ledgeGuard=false：完全不判悬崖（只在确定不会有坑的场景用）
        if (!ledgeGuard) return false;

        return LedgeAhead(b, dir);
    }

    /// <summary>
    /// 攻击判定盒的水平基准（身体中心 x）。
    /// 默认用碰撞盒中心（= 真实躯干中心）。武士这类「碰撞盒只框躯干、比视觉中心偏一截」的角色
    /// 必须切到根节点（hitAnchorOnPivot=true），否则朝左 / 朝右的够到距离不对称。
    /// </summary>
    public float HitAnchorX
    {
        get
        {
            if (hitAnchorOnPivot || _col == null) return transform.position.x;
            return _col.bounds.center.x;
        }
    }

    /// <summary>接触式阻塞：这帧之内是否有与行进方向相反的接触（捕捉射线漏掉的接缝卡顿）</summary>
    public bool ContactBlocked(int dir)
    {
        return _contactBlocked && _contactBlockedDir == dir;
    }

    public void ClearContactBlocked() { _contactBlocked = false; }

    private void OnCollisionStay2D(Collision2D collision)
    {
        int count = collision.contactCount;
        for (int i = 0; i < count; i++)
        {
            Vector2 n = collision.GetContact(i).normal;
            // 与 PenguinNPCAI 同一判据（已实测有效）：法线由对方指向我方，
            // 竖直法线（站地面）水平分量≈0，不会误判。
            if (n.x >= contactBlockThreshold) { _contactBlocked = true; _contactBlockedDir = -1; }
            else if (n.x <= -contactBlockThreshold) { _contactBlocked = true; _contactBlockedDir = 1; }
        }
    }

    /// <summary>在某 x 处向下找地面高度（找不到返回 float.NaN）</summary>
    public float FindGroundY(float x, float fromY = 0f, float dist = 60f)
    {
        RaycastHit2D hit = Physics2D.Raycast(new Vector2(x, fromY), Vector2.down, dist, groundMask);
        return hit.collider != null ? hit.point.y : float.NaN;
    }

    /// <summary>本帧的落脚点世界 y（脚底）</summary>
    public float FootY()
    {
        return _col != null ? _col.bounds.min.y : transform.position.y;
    }

    /// <summary>本帧的身体包围盒（命中判定的基准 —— 比 pivot 准，pivot 会因体型/偏移漂）</summary>
    public Bounds BodyBounds
    {
        get
        {
            if (_col != null) return _col.bounds;
            return new Bounds(transform.position, new Vector3(0.6f, 1.8f, 0f));
        }
    }

    /// <summary>直接给一次跳跃冲量（腾空突进 / 卡住脱困用）。不经过悬崖保护 —— 跳跃本身就是越过障碍的手段。</summary>
    public void LaunchVelocity(Vector2 v)
    {
        if (_rb == null) return;
        _rb.velocity = v;
    }

    public float Gravity
    {
        get
        {
            float g = Mathf.Abs(Physics2D.gravity.y) * (_rb != null ? Mathf.Abs(_rb.gravityScale) : 1f);
            return g < 0.01f ? 9.81f : g;
        }
    }
}
