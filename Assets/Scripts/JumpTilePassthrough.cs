using UnityEngine;

/// <summary>
/// 跳跃贴台沿的三段式辅助（2026-11-07）。
///
/// 实测到的卡顿成因（同一段 vy=8 / vx=7 跳跃的逐帧日志）：
///   f52551 x=20.580 feet=2.599 vx=0.00   ← 胶囊右侧贴住台沿，水平速度被物理整帧吃掉
///   f52552~f52563 x 只从 20.58 挪到 20.69，vx 从 0.40 慢慢爬回 3.59
///   f52560 ledgeAssist 补了一记上升速度（vy 2.35 → 5.94）把人硬托上去
///   f52564 feet=3.010（刚越过台面 3.00）vx 才瞬间恢复 7.00
///   也就是：脚底离台面还差 0.4u 时整段贴墙上升期间水平方向完全动不了 ——
///   「卡一下才能过去」；补速条件没满足时就是「直接过不去」。
///
/// 用户最终确定的组合策略（「混着用」）：
///   ① 左右碰撞箱常驻变窄（bodyWidthScale）：半宽从 0.35 → 0.28，胶囊圆弧更窄，
///      贴墙时接触点更靠身体中心，咬住台角的概率整体下降。站立时也生效。
///   ② 上下碰撞箱缩短「控制时间长」：从起跳离地到下落、直到快落地才平滑恢复，
///      **整个滞空期都保持**；胶囊下缘抬高约 0.26u，是兜底的主力，全程不关任何碰撞。
///   ③ 关闭 Player×Ground「生效时间短」：只在贴台沿那一瞬间开一个 passPulseDuration
///      短脉冲（默认 0.16s）把水平速度放过去，脚底过顶或脉冲一到就立即恢复碰撞，
///      之后完全交给 ①+② 撑着。一次跳跃最多一发（reentryCooldown 防重入）。
///
/// 为什么不能长时间关碰撞：全程关闭会让角色从土台侧壁穿进实心块内部，恢复碰撞时被
/// Box2D 弹飞、甚至直接把人从墙面里顶到台面上（明明没跳够却瞬移上台）。
/// 短脉冲 + 长缩短刚好互补：脉冲负责「临门一脚」，缩短负责「之后全程不卡」。
///
/// 护栏：
///   ① 只在离地且仍有上升余力时新开窗口；明显下落中不开。
///   ② 脉冲到点强制恢复；恢复时若「脚底没过顶但碰撞体已越过墙面」→ 推回墙外，
///      避免恢复瞬间被土块顶上台面。
///   ③ 缩短碰撞体的恢复完全交给「下降 + 距下方地面 shrinkRestoreHeight 以内」的射线判定，
///      **不看 groundCheck**（贴台沿时那个 OverlapCircle 会误报落地，一误报就把尺寸硬弹回原值、
///      下缘瞬间下探插进土块）。恢复必须在落地前完成，否则下缘往下长 0.26u 会插进地面弹一下。
///   ④ 只关 Player×Ground 这一对层；射线查询、groundCheck、攻击判定都不受影响
///      （IgnoreLayerCollision 不影响 Physics2D.Raycast / OverlapBoxAll）。
///   ⑤ 与台面高度有关的所有判定都用「按原尺寸还原后的保守脚底」，因为缩短态下缘
///      比真实脚底高约 0.26u，直接比较会误判「已经过顶」。
///   ⑥ 短脉冲恢复碰撞时人若还嵌在土块里，Box2D 会用「向上顶」做穿透分离并附赠一记
///      向上速度，表现为「跳上台沿后先向上滑一段再落回来」。EndPass 现在按
///      「险胜（差 ≤ ledgeSnapTolerance）→ 直接对齐台面并清零 vy」/「没跳够 → 无条件清掉
///      向上速度 + 跨帧冲量护栏」分级处理，恢复后不再上滑。
///   ⑦ OnDisable / OnDestroy / BeforeSceneLoad 都会复位，退出 Play 不留残留状态。
///
/// 注意：ledgeAssist（边缘助推）保留，穿透只解决水平阻挡，垂直高度确实差一点时仍由它补一把；
/// wallSlideAssist 在穿透激活期间会被 PlayerController 跳过（它会把 vy 按成 -2.5 打断窗口）。
///
/// 调试：LastDecision / LastTopY / PassCount / 碰撞体 size 可在运行时直接读。
/// </summary>
public class JumpTilePassthrough : MonoBehaviour
{
    [Header("跳跃辅助 · 总开关")]
    [Tooltip("关掉即回到旧行为（只靠 ledgeAssist 补速），并且碰撞体保持原始尺寸。")]
    public bool allowPassThrough = true;

    [Header("模式（可单独 / 叠加，实机直接切着对比）")]
    [Tooltip("Passthrough = 只用短脉冲忽略 Player×Ground；\n" +
             "ShrinkCollider = 只用长时缩短碰撞体（全程保留物理碰撞）；\n" +
             "Both = 混合（默认）：长时缩短兜底 + 短脉冲临门一脚。\n" +
             "左右宽度 bodyWidthScale 与 mode 无关，始终生效。")]
    public AssistMode mode = AssistMode.Both;

    public enum AssistMode { Passthrough, ShrinkCollider, Both }

    [Header("① 左右碰撞箱 · 常驻变窄")]
    [Tooltip("身体胶囊宽度倍率（相对场景原始 size.x=0.70）。0.80 → 0.56，半宽 0.35→0.28。\n" +
             "对站立、走动、跳跃全程生效；只改水平尺寸，不影响脚底高度与地面检测。")]
    [Range(0.5f, 1f)] public float bodyWidthScale = 0.80f;

    [Header("② 上下碰撞箱 · 长时间（整个滞空期）")]
    [Tooltip("滞空期胶囊高度倍率。0.70 → 1.75 缩到 1.225，底部抬高约 0.26u、顶部降低约 0.26u，\n" +
             "胶囊下缘几乎不再与 2 格台子的侧壁重叠。注意结果不能小于缩小后的宽度。")]
    [Range(0.4f, 1f)] public float airShrinkScale = 0.70f;
    [Tooltip("缩小 / 恢复的插值时长（秒）：避免起跳瞬间碰撞体突变。")]
    public float shrinkBlendTime = 0.08f;
    [Tooltip("下降期脚底距下方地面小于此值（世界单位）就提前开始恢复原尺寸，保证落地前已恢复完。\n" +
             "调大 → 恢复更早更保险；调小 → 缩短保持更久，但高速下落时可能没恢复完就落地。")]
    public float shrinkRestoreHeight = 2.00f;
    [Tooltip("向下找地面的射线长度（世界单位）。")]
    public float shrinkRestoreProbe = 3.00f;
    [Tooltip("离下方地面小于此值就一律视为「贴地」，不允许缩短碰撞体（落地时的微小上弹速度不算起跳）。")]
    public float minAirClearance = 0.35f;

    [Header("③ 关闭地面碰撞 · 短脉冲")]
    [Tooltip("一次贴台沿窗口最长持续真实时间（秒）。到点立即恢复碰撞，剩余路程交给缩短碰撞体。\n" +
             "脚底过顶会更早恢复。0.16s ≈ 8 个物理帧，足够 vx=7 平移 1.1u 越过台沿。")]
    public float passPulseDuration = 0.16f;
    [Tooltip("墙顶高出脚底多少以内才允许开窗（世界单位）。0.55 ≈ 半格多；\n" +
             "差得更多的台子本来就跳不上去，不该靠穿透作弊。")]
    public float maxRise = 0.55f;
    [Tooltip("墙顶低于脚底多少以内仍算「贴着台沿」需要处理（世界单位）。")]
    public float maxAbove = 0.35f;
    [Tooltip("前方找墙的水平射线长度（世界单位）。变窄后半宽 0.28，0.70 足够贴墙时命中。")]
    public float probeReach = 0.70f;
    [Tooltip("垂直速度低于此值（u/s）时不再新开窗口：明显下落中不该往墙里钻。")]
    public float minRiseSpeed = -0.5f;
    [Tooltip("窗口结束（未干净过顶）后多久内不再开新脉冲（秒），保证一跳最多一发、不抖动。")]
    public float reentryCooldown = 0.25f;

    [Header("恢复条件")]
    [Tooltip("脚底越过墙顶多少之后立即恢复碰撞（世界单位）。缩短碰撞体下缘已抬高，实际会触发得更早。")]
    public float releaseMargin = 0.08f;
    [Tooltip("脚底还没过顶且垂直速度低于此值（u/s）→ 判定「这一跳没上去」，恢复碰撞并退回墙外。\n" +
             "1.0 是物理判据：上升重力约 17.7u/s²，vy=1.0 时最多还能再升 0.03u，\n" +
             "早收手才不会让角色深嵌进墙里被弹上台面。")]
    public float giveUpVy = 1.0f;
    [Tooltip("没跳上去时，水平推回墙外允许的最大嵌入深度（世界单位）；超过就不硬拉，交给物理解算。")]
    public float maxSnapBackDepth = 0.90f;

    [Header("恢复护栏 · 防止落台前向上滑")]
    [Tooltip("脉冲结束时若「脚底离台面只差这么点（世界单位）且已经横越墙面」→ 判定险胜，\n" +
             "直接把脚底对齐到台面、清掉垂直速度再恢复碰撞，杜绝 Box2D 的向上分离冲量。\n" +
             "调小 = 更严格（更少判定险胜）；调大 = 更容易被扶上台面。")]
    public float ledgeSnapTolerance = 0.10f;
    [Tooltip("恢复碰撞后多久内（秒）禁止凭空冒出的向上速度。Box2D 的穿透分离冲量发生在\n" +
             "下一个物理步，只在 EndPass 当帧压 vy 不够，必须跨帧兜住。")]
    public float impulseGuardTime = 0.14f;

    /// <summary>当前是否处于「忽略地面碰撞」短脉冲（供 PlayerController 跳过 wallSlide）。</summary>
    public bool IsPassing { get { return _passing; } }

    /// <summary>最近一次窗口的目标台面高度（窗口结束后仍保留，调试用）。</summary>
    public float LastTopY { get; private set; }

    /// <summary>最近一次 Tick 的判定结果（调试用）：open / keep / cleared / pulse-* / 各种 skip。</summary>
    public string LastDecision { get; private set; }

    /// <summary>本次 Play 一共开过多少次短脉冲（调试 / 冒烟测试用）。</summary>
    public int PassCount { get; private set; }

    /// <summary>当前实际写入碰撞体的宽度（调试用）。</summary>
    public float CurrentWidth { get { return _capsule != null ? _capsule.size.x : 0f; } }

    private bool _passing;
    private float _topY;
    private float _wallX;
    private int _dir;
    private float _startAt;
    private float _nextAllowAt;
    private Rigidbody2D _rb;
    private Collider2D _col;
    private CapsuleCollider2D _capsule;
    private Vector2 _origSize;
    private Vector2 _origOffset;
    private float _shrink;          // 0 = 原尺寸，1 = 完全缩短
    private float _noShrinkUntil;   // 「这跳没上去」后短暂禁止再缩短，避免骑台角被斜弹
    private float _safeFeetY;       // Tick 当帧算好的「按原尺寸还原后的保守脚底」
    private float _impulseGuardUntil;   // 恢复碰撞后禁止凭空向上冲量的截止时间
    private float _impulseGuardMaxVy;   // 保护窗口内允许的最大 vy（0 = 不许上滑）
    private int _groundMask;

    private void Awake()
    {
        // 场景里已序列化的旧实例没有这两个新字段：Unity 反序列化会给 0，
        // 这里补回默认值，避免「护栏莫名其妙没生效」。
        if (ledgeSnapTolerance <= 0f) ledgeSnapTolerance = 0.10f;
        if (impulseGuardTime <= 0f) impulseGuardTime = 0.14f;
        _groundMask = 1 << PhysicsLayers.GroundLayer;
        _rb = GetComponent<Rigidbody2D>();
        _col = GetComponent<Collider2D>();
        _capsule = _col as CapsuleCollider2D;
        if (_capsule != null)
        {
            _origSize = _capsule.size;
            _origOffset = _capsule.offset;
            // 左右变窄是常驻的：不等第一帧 FixedUpdate，起手就把宽度应用上。
            _capsule.size = new Vector2(AppliedWidth(), _origSize.y);
        }
        LastDecision = "init";
    }

    private float AppliedWidth()
    {
        return Mathf.Clamp(_origSize.x * bodyWidthScale, 0.05f, _origSize.x);
    }

    /// <summary>
    /// 由 PlayerController.FixedUpdate 在写水平速度之后、ApplyLedgeAssist 之前调用。
    /// </summary>
    public void Tick(float moveInput, bool grounded, float feetY, Rigidbody2D rb)
    {
        if (rb != null) _rb = rb;
        if (_rb == null) { LastDecision = "no-rb"; return; }
        if (_col == null) _col = _rb.GetComponent<Collider2D>();
        if (_capsule == null) _capsule = _col as CapsuleCollider2D;
        if (_groundMask == 0) _groundMask = 1 << PhysicsLayers.GroundLayer;

        // 恢复碰撞后的那条物理步可能刚给角色灌了一记「穿透分离」的向上速度。
        // EndPass 当帧压 vy 压不住它（分离冲量发生在之后的模拟步），所以每个 FixedUpdate
        // 开头再兜一次：保护窗口内 vy 一律不许超过上限，人就不会贴着台沿往上滑一段再落回来。
        // 只钳「凭空冒出的分离冲量」（实测 1~2 u/s）；玩家主动起跳初速 8~11、
        // ledgeAssist 补速也可能到 7+，这些都不该被护栏吃掉，所以加一个上限判断。
        if (!_passing && Time.unscaledTime < _impulseGuardUntil &&
            _rb.velocity.y > _impulseGuardMaxVy && _rb.velocity.y < 4f)
        {
            _rb.velocity = new Vector2(_rb.velocity.x, _impulseGuardMaxVy);
        }

        float vy = _rb.velocity.y;

        // ①+②：常驻窄宽度 + 滞空期长时间缩短。两套几何辅助都不依赖层开关。
        ApplyColliderProfile(vy);

        // 缩短碰撞体会让 collider.bounds.min.y 抬高约 0.26u；直接拿它跟台面比会过于乐观
        // （判定「已经过顶」，可恢复原尺寸后下缘其实还插在土块里，会被 Box2D 顶上台面）。
        // 因此所有与台面高度有关的判定统一用「按原尺寸还原后」的保守脚底。
        float lift = _capsule != null ? Mathf.Max(0f, (_origSize.y - _capsule.size.y) * 0.5f) : 0f;
        float safeFeetY = feetY - lift;
        _safeFeetY = safeFeetY;

        // ③：短脉冲。
        bool usePassThrough = allowPassThrough &&
                              (mode == AssistMode.Passthrough || mode == AssistMode.Both);
        if (!usePassThrough)
        {
            if (_passing) EndPass(false, "mode-off");
            else LastDecision = allowPassThrough ? "skip-mode" : "skip-disabled";
            return;
        }

        // 站定 / 明确落地：立刻收手。上升途中 groundCheck 偶尔误报 grounded 时不能误关，
        // 所以只有「不再上升」才把 grounded 当作退出信号。
        if (grounded && vy <= 0.05f)
        {
            if (_passing) EndPass(false, "disabled-or-grounded");
            else LastDecision = "skip-grounded";
            return;
        }

        if (_passing)
        {
            bool overTop = safeFeetY >= _topY;                              // 保守脚底已经过顶
            bool cleared = safeFeetY >= _topY + releaseMargin;               // 恢复原尺寸后整个胶囊都在台面上方
            bool landedArc = overTop && vy < 0f;                            // 已过顶并开始回落 → 正常落台
            bool pulseDone = Time.unscaledTime - _startAt >= Mathf.Max(0.02f, passPulseDuration);
            // 脚底还没过顶就快升不动了 → 立刻收手并推回墙外。
            bool gaveUp = !overTop && vy < giveUpVy;

            if (cleared) { EndPass(false, "cleared"); return; }
            if (landedArc) { EndPass(false, "landed-arc"); return; }
            if (gaveUp) { EndPass(true, "gaveup"); return; }
            if (pulseDone)
            {
                // 脉冲到点：恢复碰撞，之后由「窄宽度 + 长缩短」继续兜底。
                // 只有「脚底没过顶、但碰撞体已经横越墙面进了土块」才需要推回墙外，
                // 否则恢复瞬间会被 Box2D 从墙里垂直顶到台面上（没跳够却瞬移上台）。
                bool needSnap = !overTop && EnteredWall();
                EndPass(needSnap, needSnap ? "pulse-snap" : "pulse-clean");
                return;
            }
            LastDecision = "keep";
            return;
        }

        // —— 尝试开新脉冲 ——
        if (Time.unscaledTime < _nextAllowAt) { LastDecision = "skip-cooldown"; return; }
        if (Mathf.Abs(moveInput) < 0.1f) { LastDecision = "skip-no-input"; return; }
        if (vy < minRiseSpeed) { LastDecision = "skip-falling"; return; }
        int dir = moveInput > 0f ? 1 : -1;

        // 1) 前方贴着墙？低 / 高两条射线兜底（贴墙上升时胶囊圆弧接触点会上下浮动）。
        Vector2 horizontal = new Vector2(dir, 0f);
        RaycastHit2D wall = Physics2D.Raycast(new Vector2(_rb.position.x, feetY + 0.12f),
                                              horizontal, probeReach, _groundMask);
        if (wall.collider == null)
            wall = Physics2D.Raycast(new Vector2(_rb.position.x, feetY + 0.60f),
                                     horizontal, probeReach, _groundMask);
        if (wall.collider == null) { LastDecision = "skip-no-wall"; return; }

        // 2) 这一侧地形的顶面：从墙面前方一点、脚底上方 2.2u 往下打；
        //    偶尔因起点落在 tile 内部射空，再往外挪一点补一次。
        RaycastHit2D top = Physics2D.Raycast(new Vector2(wall.point.x + dir * 0.06f, feetY + 2.2f),
                                             Vector2.down, 3.0f, _groundMask);
        if (top.collider == null)
            top = Physics2D.Raycast(new Vector2(wall.point.x + dir * 0.22f, feetY + 2.2f),
                                    Vector2.down, 3.0f, _groundMask);
        if (top.collider == null) { LastDecision = "skip-no-top"; return; }

        float gap = top.point.y - safeFeetY;   // 保守：还差多少才真的越得过去
        if (gap > maxRise) { LastDecision = "skip-too-high gap=" + gap.ToString("0.00"); return; }
        if (gap < -maxAbove) { LastDecision = "skip-too-low gap=" + gap.ToString("0.00"); return; }

        _passing = true;
        _topY = top.point.y;
        _wallX = wall.point.x;
        _dir = dir;
        _startAt = Time.unscaledTime;
        LastTopY = _topY;
        PassCount++;
        LastDecision = "open gap=" + gap.ToString("0.00");
        PhysicsLayers.SetPlayerTilePassthrough(true);
    }

    /// <summary>
    /// ①+② 的统一写入口：宽度常驻变窄，高度按滞空时长缩短。
    ///
    /// 判据**完全不看** PlayerController 的 grounded：groundCheck 是个 OverlapCircle，贴台沿
    /// 上升时（脚底离台面 0.08u）经常误报落地；早期版本一误报就把 size.y 硬弹回 1.75，
    /// 下缘瞬间下探 0.26u 插进土块 —— 表现为「没跳够却被顶上台面」，而且尺寸在
    /// 1.225↔1.750 之间来回抖。
    /// 改用几何事实：向上走 / 离下方地面还远 → 保持缩短；向下走且离地面足够近 → 插值恢复。
    /// 恢复总是发生在落地之前，恢复完的下缘仍高于地面，不会插入、不会弹跳。
    /// </summary>
    private void ApplyColliderProfile(float vy)
    {
        if (_capsule == null || _origSize.y < 0.001f) return;

        bool useShrink = allowPassThrough &&
                         (mode == AssistMode.ShrinkCollider || mode == AssistMode.Both);

        float feet = _col != null ? _col.bounds.min.y : _rb.position.y;
        float dist = shrinkRestoreProbe;
        if (shrinkRestoreProbe > 0f)
        {
            RaycastHit2D floor = Physics2D.Raycast(new Vector2(_rb.position.x, feet + 0.05f),
                                                   Vector2.down, shrinkRestoreProbe, _groundMask);
            dist = floor.collider != null ? Mathf.Max(0f, feet - floor.point.y) : shrinkRestoreProbe;
        }
        bool rising = vy > 0.05f;
        bool nearFloor = dist <= shrinkRestoreHeight;
        // 旧判据只问「脚底离下方地面是否 > 0.35u」：跳上台沿的上升段脚底离台面常只有 0.2u，
        // 于是被误判成「贴地」→ size.y 硬弹回 1.750，两帧后又缩短，整段滞空在
        // 1.225 ↔ 1.750 之间反复抖（逐帧日志实测）。真正要禁止缩短的只有「站在地上」：
        // 贴地 + 垂直几乎静止。上升途中哪怕离台面很近也仍是滞空，缩短要贯穿整段上升。
        bool standing = dist <= minAirClearance && Mathf.Abs(vy) <= 0.6f;
        // 「这跳没上去」收手后：人已被推回墙外，此时带缩短碰撞体继续撞台角会形成
        // 「下缘刚好骑在台沿」的几何，Box2D 会沿斜法线把角色弹上台面。强制恢复原尺寸，
        // 让下缘落到台面下方足够多，撞的就是平直侧壁，结果变成正常贴墙滑落。
        bool forceRestore = Time.unscaledTime < _noShrinkUntil;
        float target = (!forceRestore && !standing && useShrink && (rising || !nearFloor)) ? 1f : 0f;

        float step = shrinkBlendTime > 0.001f ? Time.fixedDeltaTime / shrinkBlendTime : 1f;
        _shrink = forceRestore ? 0f : Mathf.MoveTowards(_shrink, target, step);

        float width = AppliedWidth();
        float minHeight = Mathf.Max(width, _origSize.y * airShrinkScale);
        float height = Mathf.Lerp(_origSize.y, minHeight, _shrink);
        Vector2 want = new Vector2(width, height);
        if (_capsule.size != want) _capsule.size = want;
        if (_capsule.offset != _origOffset) _capsule.offset = _origOffset;   // 对称缩短：底/顶各收一半
    }

    /// <summary>碰撞体是否已经横向越过墙面、进入土块范围（用于脉冲结束时判断要不要推回）。</summary>
    private bool EnteredWall()
    {
        if (_rb == null) return false;
        float halfW = _col != null ? _col.bounds.extents.x : 0.28f;
        return _dir > 0f ? (_rb.position.x + halfW > _wallX)
                         : (_rb.position.x - halfW < _wallX);
    }

    /// <summary>
    /// 恢复碰撞。核心是处理「恢复那一帧人还嵌在土块里」的情况：
    ///
    /// 逐帧实测（贴台沿 vy=4.6 的低跳）：脉冲到点时脚底 2.969 / 台面 3.000、x 已经横越
    /// 墙面 0.88u。恢复 Player×Ground 后 Box2D 必须把角色从土块里分离出去，垂直方向只要
    /// 抬 0.03u 就够了，于是它选了「向上顶」，并附赠一记向上速度（vy 1.07 → 1.97）。
    /// 角色就这样贴着台沿继续上滑 0.17u，到顶点才落回台面 —— 就是用户看到的
    /// 「跳上平台边缘会向上滑一段距离然后再落地」。
    ///
    /// 旧版只在「成功把人推回墙外」之后才压 vy；一旦嵌入深度超过 maxSnapBackDepth
    /// 提前 return，压制根本没执行，分离冲量全部保留。
    /// </summary>
    private void EndPass(bool snapOut, string reason)
    {
        bool cleanTop = (reason == "cleared" || reason == "landed-arc");
        // 没进墙的 pulse-clean 不该打断正常上升；干净过顶更完全不干预。
        // 只有「没过顶 + 已经横越墙面」才会被穿透分离向上顶。
        bool inWall = !cleanTop && _rb != null && EnteredWall();
        // 这一帧 ApplyColliderProfile 可能刚改过 size.y，Tick 传进来的 feetY 是改尺寸之前
        // 读的，直接拿它算 gap 会有最多 0.13u 误差。这里按「当前碰撞体」重算保守脚底。
        float liftNow = _capsule != null ? Mathf.Max(0f, (_origSize.y - _capsule.size.y) * 0.5f) : 0f;
        float feetNow = _col != null ? _col.bounds.min.y : (_rb != null ? _rb.position.y : 0f);
        _safeFeetY = feetNow - liftNow;
        float gapToTop = _topY - _safeFeetY;      // >0 = 脚底还低于台面

        _passing = false;
        LastDecision = reason;

        if (inWall)
        {
            // 先把碰撞体还原成原尺寸：若带着缩短态对齐台面，之后 size.y 恢复时下缘
            // 会再下探 0.26u 插进土块，等于把刚压下去的上滑又顶回来。
            _shrink = 0f;
            _noShrinkUntil = Time.unscaledTime + Mathf.Max(0.25f, reentryCooldown);
            if (_capsule != null)
            {
                _capsule.size = new Vector2(AppliedWidth(), _origSize.y);
                _capsule.offset = _origOffset;
            }
            Physics2D.SyncTransforms();

            if (gapToTop > 0f && gapToTop <= ledgeSnapTolerance)
            {
                // 险胜：在恢复碰撞「之前」把脚底直接对齐台面、垂直速度清零。
                // 恢复后没有任何重叠 → Box2D 既不会顶位置、也不会给向上冲量，直接落地。
                // 注意 Hero 有 1.186 的统一缩放：_origSize.y 是**局部**尺寸，直接用 0.875
                // 当半高会少算 0.163u，脚底反而插进台面又被顶回去。取实际世界 bounds。
                float halfH = _col != null ? _col.bounds.extents.y
                                          : _origSize.y * 0.5f * Mathf.Abs(transform.lossyScale.y);
                _rb.position = new Vector2(_rb.position.x, _topY + halfH + 0.004f);
                _rb.velocity = new Vector2(_rb.velocity.x, 0f);
                Physics2D.SyncTransforms();
                snapOut = false;
                LastDecision = reason + "+ledge-snap";
            }
            else
            {
                // 确实没跳够：无论后面能否把人推回墙外，向上速度都必须无条件清掉。
                _rb.velocity = new Vector2(_rb.velocity.x, Mathf.Min(_rb.velocity.y, -0.8f));
            }

            // 分离冲量发生在恢复碰撞之后的那个物理步，EndPass 当帧压不到，跨帧再兜一层。
            _impulseGuardUntil = Time.unscaledTime + Mathf.Max(0f, impulseGuardTime);
            _impulseGuardMaxVy = 0f;
        }

        PhysicsLayers.SetPlayerTilePassthrough(false);

        // 一跳最多一发短脉冲：只要不是「干净过顶」就上冷却，避免贴墙反复开窗抖动。
        if (!cleanTop)
            _nextAllowAt = Time.unscaledTime + Mathf.Max(0f, reentryCooldown);

        if (!snapOut || _rb == null) return;

        float halfW = _col != null ? _col.bounds.extents.x : 0.28f;
        float safeX = _wallX - _dir * (halfW + 0.02f);
        float depth = Mathf.Abs(_rb.position.x - safeX);
        bool insideWall = _dir > 0 ? _rb.position.x > safeX : _rb.position.x < safeX;
        if (!insideWall || depth > maxSnapBackDepth) return;

        _rb.position = new Vector2(safeX, _rb.position.y);
        // 同时明确进入下落：只把 x 推回墙外还不够，Box2D 的穿透恢复会给角色一个向上的
        // 分离速度，下一帧 ledgeAssist 又可能顺着它补一记 vy，最后人还是被「蹭」上台面。
        // 压成小负值后，ApplyLedgeAssist（要求 vy > 0.05）与 wallSlideAssist 都会自然接管，
        // 结果就是干净的贴墙滑落。
        _rb.velocity = new Vector2(0f, Mathf.Min(_rb.velocity.y, -0.8f));
        Physics2D.SyncTransforms();
    }

    /// <summary>强制收尾（退出 Play / 组件禁用 / 换场景都调用）。</summary>
    public void ForceReset()
    {
        _noShrinkUntil = 0f;
        _impulseGuardUntil = 0f;
        if (_capsule != null && _origSize.y > 0.001f)
        {
            _shrink = 0f;
            _capsule.size = _origSize;      // 连常驻变窄一起还原到场景原始尺寸
            _capsule.offset = _origOffset;
        }
        if (_passing)
        {
            _passing = false;
            PhysicsLayers.SetPlayerTilePassthrough(false);
        }
        LastDecision = "force-reset";
    }

    private void OnDisable() { ForceReset(); }
    private void OnDestroy() { ForceReset(); }
}
