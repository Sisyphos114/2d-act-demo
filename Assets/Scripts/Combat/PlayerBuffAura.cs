using UnityEngine;

/// <summary>
/// 主角身上两个常驻奖励的可视化：**霸体免伤** 与 **闪避移速加成**。
///
/// 架构上刻意做成「独立 GameObject + 每帧读真实状态」，而不是在发奖励那一刻 spawn 一个定时特效：
///   · 霸体由 PlayerStatusSim 管、加速由 PlayerController 管，两边都可能被重生 / 调试强制清掉，
///     读状态就不会出现「buff 没了光环还在」或者「光环还在但已经不掉血」；
///   · 不挂在玩家根物体下 ⇒ 不污染 PlayerRenderer / FreezeAgent 的 SpriteRenderer 快照；
///   · 排序层跟随本体渲染器，永远压在角色上面（地面环单独压在角色下面）。
///
/// 视觉分档沿用闪避的配色：普通蓝 / 完美（含霸体）金。
///   霸体：旋转的金色六角盾环 + 6 片环绕甲片 + 内层呼吸光环；被攻击挡下时额外一次格挡涟漪。
///   加速：脚下扁光环 + 3 道环绕风弧 + 身后持续喷出的速度线（按横向速度决定方向与密度）。
/// </summary>
public class PlayerBuffAura : MonoBehaviour
{
    // 配色：色环层吃饱和色，辉光层吃偏白色（加法叠亮天空时不会被压成灰白）
    private static readonly Color GoldColor = new Color(1f, 0.66f, 0.14f, 1f);
    private static readonly Color GoldGlow = new Color(1f, 0.90f, 0.60f, 1f);
    private static readonly Color BlueColor = new Color(0.18f, 0.50f, 1f, 1f);
    private static readonly Color BlueGlow = new Color(0.52f, 0.76f, 1f, 1f);

    private static PlayerBuffAura _live;

    private PlayerController _pc;
    private PlayerStatusSim _status;
    private SpriteRenderer _bodySr;
    private Collider2D _bodyCol;

    // 霸体层
    private SpriteRenderer _shieldGlow, _shieldColor, _innerGlow;
    private Transform _shieldGlowTr, _shieldColorTr, _innerTr;
    private SpriteRenderer[] _plates;
    private Transform[] _plateTrs;

    // 加速层
    private SpriteRenderer _groundGlow, _groundColor;
    private Transform _groundGlowTr, _groundColorTr;
    private SpriteRenderer[] _wind;
    private Transform[] _windTrs;

    private float _armorFade;
    private float _boostFade;
    private bool _prevArmor;
    private bool _prevBoost;
    private bool _prevPerfect;
    private float _diameter = 1.6f;
    private float _feetOffset = -0.7f;
    private int _layerID;
    private int _order;
    private float _trailTimer;
    private float _blockPulse;
    private Color _boostColor = BlueColor;
    private Color _boostGlow = BlueGlow;

    // ============================================================
    // 对外
    // ============================================================
    /// <summary>由 PlayerController.Awake 调一次；重复调用不会叠加对象。</summary>
    public static void Attach(PlayerController pc)
    {
        if (pc == null) return;
        if (_live != null && _live._pc == pc) return;
        if (_live != null) Destroy(_live.gameObject);

        var go = new GameObject("[Fx_PlayerBuffAura]");
        var aura = go.AddComponent<PlayerBuffAura>();
        aura.Setup(pc);
        _live = aura;
    }

    /// <summary>霸体挡下一次伤害时的即时反馈（涟漪 + 火星 + 护盾弹一下）。</summary>
    public static void Block(Vector3 pos)
    {
        if (_live == null) return;
        _live._blockPulse = 1f;
        FxBurst.Spawn(pos + new Vector3(0f, 0.25f, 0f), _live._diameter,
                      _live._layerID, _live._order + 8,
                      GoldColor, GoldGlow,
                      life: 0.30f, sparks: 6, sparkSprite: BuffFxAssets.Diamond,
                      ringFrom: 0.42f, ringTo: 1.25f, sparkSpeed: 1.9f, coreMul: 0.30f);
    }

    private void Setup(PlayerController pc)
    {
        _pc = pc;
        _status = pc.GetComponent<PlayerStatusSim>();
        _bodySr = pc.GetComponent<SpriteRenderer>();
        if (_bodySr == null) _bodySr = pc.GetComponentInChildren<SpriteRenderer>();
        _bodyCol = pc.GetComponent<Collider2D>();

        _layerID = _bodySr != null ? _bodySr.sortingLayerID : 0;
        _order = _bodySr != null ? _bodySr.sortingOrder : 0;
        int hi = _order + 25;      // 压在角色上面
        int lo = _order - 2;       // 地面环压在角色后面，别盖住脚

        // ---- 霸体：六角盾环（双层）+ 内层呼吸环 + 6 片甲片 ----
        BuffFxAssets.MakeDual(transform, "shieldHex", BuffFxAssets.HexRing, _layerID, hi,
                              out _shieldGlow, out _shieldColor);
        _shieldGlowTr = _shieldGlow.transform;
        _shieldColorTr = _shieldColor.transform;

        _innerGlow = BuffFxAssets.Make(transform, "shieldInner", BuffFxAssets.Ring,
                                       BuffFxAssets.GlowMat, _layerID, hi + 2);
        _innerTr = _innerGlow.transform;

        _plates = new SpriteRenderer[6];
        _plateTrs = new Transform[6];
        for (int i = 0; i < 6; i++)
        {
            _plates[i] = BuffFxAssets.Make(transform, "plate" + i, BuffFxAssets.Diamond,
                                           BuffFxAssets.ColorMat, _layerID, hi + 3);
            _plateTrs[i] = _plates[i].transform;
        }

        // ---- 加速：地面扁环（双层，压在角色后） + 3 道环绕风弧 ----
        BuffFxAssets.MakeDual(transform, "groundRing", BuffFxAssets.Ring, _layerID, lo,
                              out _groundGlow, out _groundColor);
        _groundGlowTr = _groundGlow.transform;
        _groundColorTr = _groundColor.transform;

        _wind = new SpriteRenderer[3];
        _windTrs = new Transform[3];
        for (int i = 0; i < 3; i++)
        {
            // 用普通 alpha 混合显色：加法辉光在亮天空上会被冲成白，风弧会直接看不见
            _wind[i] = BuffFxAssets.Make(transform, "wind" + i, BuffFxAssets.Streak,
                                         BuffFxAssets.ColorMat, _layerID, hi + 4);
            _windTrs[i] = _wind[i].transform;
        }

        SetArmorEnabled(false);
        SetBoostEnabled(false);
    }

    // ============================================================
    // 每帧（真实时间）
    // ============================================================
    private void Update()
    {
        float dt = Time.unscaledDeltaTime;
        float now = Time.unscaledTime;

        if (_pc == null)
        {
            Destroy(gameObject);
            return;
        }

        // ---- 跟随本体：用碰撞盒求中心 / 身高 / 脚底，换体型也不会错位 ----
        if (_bodyCol == null) _bodyCol = _pc.GetComponent<Collider2D>();
        if (_bodySr == null) _bodySr = _pc.GetComponentInChildren<SpriteRenderer>();
        if (_bodySr != null)
        {
            _layerID = _bodySr.sortingLayerID;
            _order = _bodySr.sortingOrder;
        }
        Bounds b = _bodyCol != null ? _bodyCol.bounds
                                    : new Bounds(_pc.transform.position, new Vector3(1f, 1.6f, 0f));
        _diameter = Mathf.Max(0.8f, b.size.y * 1.15f);
        _feetOffset = b.min.y - b.center.y;
        transform.position = b.center;

        // ---- 读真实状态（不自己计时，重生 / 强制清除时特效会跟着消失）----
        bool armorOn = _status != null && _status.IsSuperArmor;
        bool boostOn = _pc.HasDodgeSpeedBoost;
        bool perfect = boostOn && _pc.IsPerfectSpeedBoost;

        _armorFade = Mathf.MoveTowards(_armorFade, armorOn ? 1f : 0f,
                                       dt / (armorOn ? 0.14f : 0.26f));
        _boostFade = Mathf.MoveTowards(_boostFade, boostOn ? 1f : 0f,
                                       dt / (boostOn ? 0.14f : 0.28f));

        // ---- 开启瞬间的爆发 ----
        if (armorOn && !_prevArmor)
        {
            FxBurst.Spawn(b.center, _diameter, _layerID, _order + 6,
                          GoldColor, GoldGlow,
                          life: 0.44f, sparks: 8, sparkSprite: BuffFxAssets.Diamond,
                          ringFrom: 0.30f, ringTo: 1.35f, sparkSpeed: 2.3f, coreMul: 0.38f);
        }
        if (boostOn && (!_prevBoost || (perfect && !_prevPerfect)))
        {
            Color col = perfect ? GoldColor : BlueColor;
            Color glow = perfect ? GoldGlow : BlueGlow;
            FxBurst.Spawn(b.center, _diameter, _layerID, _order + 5,
                          col, glow,
                          life: 0.36f, sparks: 6, sparkSprite: BuffFxAssets.Streak,
                          ringFrom: 0.55f, ringTo: 1.30f, sparkSpeed: 2.0f, coreMul: 0.28f);
        }
        _prevArmor = armorOn;
        _prevBoost = boostOn;
        _prevPerfect = perfect;

        // 挡下攻击的护盾脉冲
        if (_blockPulse > 0f) _blockPulse = Mathf.Max(0f, _blockPulse - dt / 0.22f);

        // 档位配色（普通 → 完美瞬间切金；金色和霸体同色，视觉上统一成"完美奖励"）
        Color wantColor = perfect ? GoldColor : BlueColor;
        Color wantGlow = perfect ? GoldGlow : BlueGlow;
        _boostColor = Color.Lerp(_boostColor, wantColor, Mathf.Clamp01(dt * 12f));
        _boostGlow = Color.Lerp(_boostGlow, wantGlow, Mathf.Clamp01(dt * 12f));

        // 即将结束时闪烁提示（只剩 0.6s）
        float armorBlink = armorOn && _status.SuperArmorLeft < 0.6f
            ? 0.55f + 0.45f * Mathf.Abs(Mathf.Sin(now * 15f)) : 1f;
        float boostBlink = boostOn && _pc.DodgeSpeedBoostLeft < 0.6f
            ? 0.55f + 0.45f * Mathf.Abs(Mathf.Sin(now * 15f)) : 1f;

        ApplyArmor(now, _armorFade * armorBlink);
        ApplyBoost(now, _boostFade * boostBlink, dt, boostOn);

        // 分组开关：淡出到 0 的那一帧直接关掉整组，避免把最后一帧的极淡颜色留在屏幕上
        SetArmorEnabled(_armorFade > 0.001f);
        SetBoostEnabled(_boostFade > 0.001f);
    }

    /// <summary>霸体：六角盾环 + 甲片 + 内层呼吸环</summary>
    private void ApplyArmor(float now, float a)
    {
        if (a <= 0f) return;

        float rot = now * 9f;
        Quaternion q = Quaternion.Euler(0f, 0f, rot);
        float pulse = 1f + 0.10f * _blockPulse + 0.02f * Mathf.Sin(now * 3.2f);
        float size = _diameter * 1.06f * pulse;
        var s = new Vector3(size, size, 1f);
        _shieldGlowTr.rotation = q;
        _shieldColorTr.rotation = q;
        _shieldGlowTr.localScale = s;
        _shieldColorTr.localScale = s;
        _shieldGlow.color = new Color(GoldGlow.r, GoldGlow.g, GoldGlow.b, a * 0.34f);
        _shieldColor.color = new Color(GoldColor.r, GoldColor.g, GoldColor.b, a * 0.62f);

        float innerSize = _diameter * (0.70f + 0.05f * Mathf.Sin(now * 2.6f)) * pulse;
        _innerTr.localScale = new Vector3(innerSize, innerSize, 1f);
        _innerGlow.color = new Color(GoldGlow.r, GoldGlow.g, GoldGlow.b, a * 0.20f);

        for (int i = 0; i < _plates.Length; i++)
        {
            float ang = i * 60f + rot * 2.4f;
            float rad = ang * Mathf.Deg2Rad;
            float r = _diameter * 0.47f * pulse;
            _plateTrs[i].localPosition = new Vector3(Mathf.Cos(rad) * r, Mathf.Sin(rad) * r, 0f);
            _plateTrs[i].rotation = Quaternion.Euler(0f, 0f, ang);
            float ps = _diameter * 0.15f;
            _plateTrs[i].localScale = new Vector3(ps, ps * 1.35f, 1f);
            _plates[i].color = new Color(GoldColor.r, GoldColor.g, GoldColor.b, a * 0.85f);
        }
    }

    /// <summary>加速：脚下扁环 + 环绕风弧 + 身后速度线</summary>
    private void ApplyBoost(float now, float a, float dt, bool boostOn)
    {
        if (a <= 0f) return;

        float breathe = 1f + 0.10f * Mathf.Sin(now * 6f);
        float gw = _diameter * 0.92f * breathe;
        float gh = _diameter * 0.23f * breathe;
        var gs = new Vector3(gw, gh, 1f);
        Vector3 feet = new Vector3(0f, _feetOffset + _diameter * 0.05f, 0f);
        _groundGlowTr.localPosition = feet;
        _groundColorTr.localPosition = feet;
        _groundGlowTr.localScale = gs;
        _groundColorTr.localScale = gs;
        _groundGlow.color = new Color(_boostGlow.r, _boostGlow.g, _boostGlow.b, a * 0.42f);
        _groundColor.color = new Color(_boostColor.r, _boostColor.g, _boostColor.b, a * 0.72f);

        for (int i = 0; i < _wind.Length; i++)
        {
            float ang = i * 120f + now * 105f;
            float rad = ang * Mathf.Deg2Rad;
            float r = _diameter * 0.45f;
            _windTrs[i].localPosition = new Vector3(Mathf.Cos(rad) * r, Mathf.Sin(rad) * r, 0f);
            _windTrs[i].rotation = Quaternion.Euler(0f, 0f, ang + 90f);   // 切向拉长
            _windTrs[i].localScale = new Vector3(_diameter * 0.42f, _diameter * 0.09f, 1f);
            _wind[i].color = new Color(_boostColor.r, _boostColor.g, _boostColor.b, a * 0.70f);
        }

        // 速度线只在真的在动的时候喷：站着不动却满屏风线会显得像 bug
        if (!boostOn) return;
        float vx = _pc.HorizontalSpeed;
        if (Mathf.Abs(vx) < 0.8f) return;

        _trailTimer -= dt;
        if (_trailTimer > 0f) return;
        float mul = Mathf.Max(1f, _pc.DodgeSpeedBoostMul);
        _trailTimer = 0.055f / mul;

        float sign = Mathf.Sign(vx);
        float jitter = UnityEngine.Random.Range(-0.32f, 0.32f) * _diameter;
        Vector3 pos = transform.position
                    + new Vector3(-sign * _diameter * 0.24f, jitter, 0f);
        SpeedTrail.Spawn(pos, -sign, _diameter * 0.55f, _boostColor, _boostGlow,
                         _layerID, _order + 2, 0.28f + 0.06f * mul);
    }

    private void SetArmorEnabled(bool on)
    {
        if (_shieldGlow == null) return;
        _shieldGlow.enabled = on; _shieldColor.enabled = on; _innerGlow.enabled = on;
        for (int i = 0; i < _plates.Length; i++) _plates[i].enabled = on;
    }

    private void SetBoostEnabled(bool on)
    {
        if (_groundGlow == null) return;
        _groundGlow.enabled = on; _groundColor.enabled = on;
        for (int i = 0; i < _wind.Length; i++) _wind[i].enabled = on;
    }

    private void OnDestroy()
    {
        if (_live == this) _live = null;
    }
}

/// <summary>
/// 一条加速速度线：独立 GameObject，按 unscaledDeltaTime 向后飞 + 拉长 + 淡出，播完自毁。
/// 独立而不是挂在 aura 下面，是为了让它在玩家突然停下 / 转身之后仍按自己的轨迹走完。
/// </summary>
public class SpeedTrail : MonoBehaviour
{
    private SpriteRenderer _sr;          // 饱和色层（普通 alpha 混合：亮天空上靠它显色）
    private SpriteRenderer _glowSr;      // 加法辉光层
    private Color _c;
    private Color _g;
    private float _dir;
    private float _size;
    private float _life;
    private float _t;

    public static void Spawn(Vector3 pos, float dir, float size, Color color, Color glow,
                             int layerID, int order, float life)
    {
        var go = new GameObject("[Fx_SpeedTrail]");
        go.transform.position = pos;
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = BuffFxAssets.Streak;
        sr.sharedMaterial = BuffFxAssets.ColorMat;
        sr.sortingLayerID = layerID;
        sr.sortingOrder = order;

        // 两层叠：只加色的话亮背景上会饱和成白，颜色必须靠普通混合那层显示
        var glowSr = BuffFxAssets.Make(go.transform, "glow", BuffFxAssets.Streak,
                                       BuffFxAssets.GlowMat, layerID, order - 1);

        var t = go.AddComponent<SpeedTrail>();
        t._sr = sr;
        t._glowSr = glowSr;
        t._c = color;
        t._g = glow;
        t._dir = dir;
        t._size = size;
        t._life = life;
        t.Apply(0f);
    }

    private void Update()
    {
        _t += Time.unscaledDeltaTime;
        if (_t >= _life) { Destroy(gameObject); return; }
        Apply(_t);
    }

    private void Apply(float t)
    {
        float k = Mathf.Clamp01(t / _life);
        float a = Mathf.Pow(1f - k, 1.5f);
        _sr.color = new Color(_c.r, _c.g, _c.b, a * 0.80f);
        _glowSr.color = new Color(_g.r, _g.g, _g.b, a * 0.55f);
        transform.position += new Vector3(_dir * _size * 2.2f * Time.unscaledDeltaTime, 0f, 0f);
        // 辉光层是子物体，localScale 保持 1 继承根的缩放即可（写 s 会变成 s*s）
        transform.localScale = new Vector3(_size * (0.65f + 1.5f * k), _size * 0.11f, 1f);
    }
}
