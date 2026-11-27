using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 攻击前摇「武器星辉」：轻攻击闪蓝、重攻击闪红（2026-11-06 用户需求）。
///
/// 视觉：一颗**十字星辉**（长横 + 长竖 + 四条短斜芒 + 白炽核心），
/// 用加法混合（Additive）叠在武器尖端上，脉冲闪烁、越接近命中越亮，
/// 命中前 0.2s 开始爆闪做最后提醒。
///
/// 位置：按角色**不透明像素轮廓**的包围盒做归一化定位（anchorUV），自动跟随朝向镜像。
///   x=0 轮廓最左缘 / 1 最右缘（朝右时 1 就是武器尖端）；y=0 脚底 / 1 头顶。
///   ⚠ 不能直接用 SpriteRenderer.bounds：精灵单元是 512×512（PPU 128 = 4×4 世界单位），
///   而角色本体只占其中 1.6×1.9，按画布归一化换算出来的锚点会整体偏出去接近一个身位
///   （2026-11-06 实机反馈的「闪光偏离原位」就是这个原因）。这里改用 Tight mesh 顶点求真实轮廓。
///
/// 尺寸：以「角色可见身高」为基准（lightSpan/heavySpan 倍数），不再写死世界单位，
///   否则小体型敌人（弓手 1.03 高）的闪光会比本体还大、大体型（掠夺者 2.04 高）又看不见。
///
/// 贴图是启动时程序生成的（两张 64×64），不占资源、不用管导入设置。
/// 不用改本体 color —— 受击闪白之类已经在用本体 color，独立图层互不干扰。
/// </summary>
[DisallowMultipleComponent]
public class AttackTelegraph : MonoBehaviour
{
    [Header("锚点：相对「角色可见像素」包围盒的归一化坐标（0~1），会自动按朝向镜像")]
    [Tooltip("x=0 轮廓最左缘 / 1 最右缘（朝右时 1 = 武器尖端）；y=0 脚底 / 1 头顶")]
    public Vector2 anchorUV = new Vector2(0.96f, 0.52f);
    [Tooltip("勾上 = 用本组件 Inspector 里手调的值。默认关：每次 Awake 都以各 Brain 的默认值为准，" +
             "避免 prefab 里旧的序列化数据把代码改过的默认值盖掉（上一轮就是这么翻车的）")]
    public bool manualTuning = false;
    [Tooltip("跟随速度：越大越紧贴武器，越小越飘")]
    public float anchorFollow = 22f;

    [Header("星辉尺寸（十字臂总长 = 角色可见身高 × 倍数）")]
    [Tooltip("1.0 = 整颗十字正好和角色一样高。轻攻击至少 1.0 才「占半个身位以上」")]
    public float lightSpan = 1.45f;
    public float heavySpan = 1.95f;
    [Tooltip("身体高度算不出来时的兜底世界尺寸（正常不会用到）")]
    public float fallbackSize = 1.6f;
    [Tooltip("星辉绝对尺寸上限（世界单位）。0 = 不限制。\n" +
             "投弹手 / 奶蛙这类轮廓里含气球或大装饰的角色，按身高倍数算会得到 2.4~3.3u 的巨型光斑，" +
             "直接把角色糊住（2026-11-27 实机截图验证）—— 用这个值按绝对尺寸封顶。")]
    public float maxWorldSpan = 0f;

    [Header("亮度")]
    [Tooltip("整体亮度倍率（加法混合）。超过 1.2 中心会糊成一片白，别再往上推")]
    public float brightness = 1.1f;
    [Tooltip("脉动的最低亮度：太高会变成常亮，太低会闪到看不见")]
    [Range(0f, 1f)] public float pulseFloor = 0.68f;

    [Header("轻攻击（蓝）")]
    [Tooltip("偏青的亮蓝：史莱姆本身就是蓝色，纯蓝星辉叠上去对比不够")]
    public Color lightColor = new Color(0.45f, 0.88f, 1f, 1f);
    [Tooltip("闪烁频率（Hz）")]
    public float lightPulseHz = 9f;

    [Header("重攻击（红）")]
    public Color heavyColor = new Color(1f, 0.30f, 0.24f, 1f);
    [Tooltip("重攻击频率低一点，闪得更沉一些")]
    public float heavyPulseHz = 6.5f;

    [Header("包络")]
    [Tooltip("淡入时长（秒）")]
    public float fadeIn = 0.06f;
    [Tooltip("越接近命中越亮：0=全程一样亮，1=命中时最亮")]
    [Range(0f, 1f)] public float rampToHit = 0.65f;
    [Tooltip("命中前这么多秒开始爆闪（最后的提醒）")]
    public float burstLead = 0.20f;

    private SpriteRenderer _body;
    private SpriteRenderer _arm;      // 染色十字芒
    private SpriteRenderer _core;     // 白炽核心
    private Transform _armTr;
    private Transform _coreTr;
    private bool _ready;

    private float _t;
    private float _duration = 0.5f;
    private bool _playing;
    private bool _heavy;
    private bool _placed;
    private int _facing;              // 1 朝右 / -1 朝左 / 0 自动
    private Vector3 _cur;
    private float _size;              // 平滑后的世界尺寸

    // 每个精灵的可见轮廓包围盒（sprite 本地坐标，pivot 为原点）
    private static readonly Dictionary<Sprite, Rect> TightCache = new Dictionary<Sprite, Rect>(64);

    // ============================================================
    // 对外
    // ============================================================
    /// <summary>幂等挂载（敌人根节点即可，本体 SpriteRenderer 必须在自己身上）</summary>
    public static AttackTelegraph Ensure(GameObject owner)
    {
        if (owner == null) return null;
        AttackTelegraph t = owner.GetComponent<AttackTelegraph>();
        if (t == null) t = owner.AddComponent<AttackTelegraph>();
        return t;
    }

    /// <summary>
    /// 开始预警。duration 传招式的前摇时长（HitTime）；
    /// facing 传角色朝向（1 右 / -1 左，0 = 自动按 sprite 判断）。
    /// </summary>
    public void Begin(float duration, bool heavy, int facing = 0)
    {
        if (!_ready) Build();
        if (!_ready) return;

        _duration = Mathf.Max(0.08f, duration);
        _t = 0f;
        _heavy = heavy;
        _facing = facing;
        _playing = true;
        _placed = false;
        _size = 0f;                 // 尺寸也重新起算，避免上一招的体型残留
        _arm.enabled = true;
        _core.enabled = true;
        UpdateVisual();             // 立刻摆位，避免第一帧在原点闪一下
    }

    /// <summary>收光（命中 / 招式结束 / 被打断）</summary>
    public void Stop()
    {
        _playing = false;
        _placed = false;
        if (_arm != null) _arm.enabled = false;
        if (_core != null) _core.enabled = false;
    }

    /// <summary>
    /// 只改朝向镜像（不重启脉冲 / 不重置淡入）。
    /// 用于「前摇期角色还会转身跟着玩家」的招式（奶蛙架势 1.5s 内每帧对准玩家）：
    /// 重新 Begin 会把淡入和包络重置，光会一直忽明忽暗。
    /// </summary>
    public void SetFacing(int facing)
    {
        _facing = facing;
    }

    public bool IsPlaying { get { return _playing; } }

    /// <summary>批量配置（Awake 里由各 Brain 调用；避免外面直接摸一堆字段名）</summary>
    public void Configure(Vector2 anchor, float light, float heavy, Color color)
    {
        anchorUV = anchor;
        lightSpan = light;
        heavySpan = heavy;
        lightColor = color;
    }

    // ============================================================
    // 构建
    // ============================================================
    private void Build()
    {
        if (_body == null) _body = FindBody();
        if (_body == null) return;   // 没有本体就没有参照，静默退出

        _arm = MakeLayer("~TelegraphArm", StarSprite, _body.sortingOrder + 20);
        _core = MakeLayer("~TelegraphCore", CoreSprite, _body.sortingOrder + 21);
        _armTr = _arm.transform;
        _coreTr = _core.transform;
        _ready = true;
    }

    private SpriteRenderer MakeLayer(string layerName, Sprite sp, int order)
    {
        var go = new GameObject(layerName);
        go.layer = gameObject.layer;
        go.transform.SetParent(transform, false);   // 挂根节点，位置每帧用世界坐标写

        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = sp;
        sr.sharedMaterial = AdditiveMat;
        sr.sortingLayerID = _body.sortingLayerID;
        sr.sortingOrder = order;
        sr.enabled = false;
        return sr;
    }

    private SpriteRenderer FindBody()
    {
        SpriteRenderer sr = GetComponent<SpriteRenderer>();
        if (sr != null) return sr;
        return GetComponentInChildren<SpriteRenderer>(true);
    }

    // ============================================================
    // 每帧
    // ============================================================
    private void LateUpdate()
    {
        if (!_playing || !_ready) return;

        _t += Time.deltaTime;
        if (_t >= _duration) { Stop(); return; }
        UpdateVisual();
    }

    private void UpdateVisual()
    {
        if (_body == null || _arm == null) return;
        if (_body.sprite == null) { _arm.enabled = false; _core.enabled = false; return; }

        // ---- 真实可见轮廓（不是 512 的精灵单元） ----
        Rect r = TightLocalRect(_body.sprite);
        bool facesLeft = ResolveFacing() < 0;
        if (_body.flipX) r = MirrorX(r);        // 渲染层镜像只影响像素，不影响顶点，手动翻

        Transform bt = _body.transform;
        float hs = Mathf.Abs(bt.lossyScale.y);
        float bodyH = r.height * hs;            // 角色可见身高（世界单位）

        // ---- 锚点：先在本地坐标算，再转世界（朝向已镜像） ----
        float u = facesLeft ? (1f - anchorUV.x) : anchorUV.x;
        Vector3 localAnchor = new Vector3(r.xMin + u * r.width,
                                          r.yMin + anchorUV.y * r.height,
                                          0f);
        Vector3 target = bt.TransformPoint(localAnchor);
        target.z = transform.position.z;

        if (!_placed) { _cur = target; _placed = true; }
        else _cur = Vector3.Lerp(_cur, target, 1f - Mathf.Exp(-anchorFollow * Time.deltaTime));

        // ---- 包络 ----
        float p = Mathf.Clamp01(_t / _duration);
        float fade = fadeIn > 0.001f ? Mathf.Clamp01(_t / fadeIn) : 1f;
        float ramp = 1f + rampToHit * p;

        float hz = _heavy ? heavyPulseHz : lightPulseHz;
        float floor = Mathf.Clamp01(pulseFloor);
        float pulse = floor + (1f - floor) * Mathf.Abs(Mathf.Sin(_t * hz * Mathf.PI));

        // 命中前爆闪：频率翻倍 + 更亮，做"马上要打了"的最后提示
        float lead = Mathf.Max(0.02f, burstLead);
        float remain = _duration - _t;
        if (remain < lead)
        {
            float k = 1f - remain / lead;                          // 0 → 1
            float fast = 0.5f + 0.5f * Mathf.Sin(_t * hz * (2.4f + 1.6f * k) * Mathf.PI * 2f);
            pulse = Mathf.Max(pulse, fast * (0.75f + 0.75f * k));
        }

        // ---- 尺寸：按角色可见身高缩放，再叠前摇进度/脉动 ----
        float span = _heavy ? heavySpan : lightSpan;
        float want = bodyH > 0.01f ? bodyH * span : fallbackSize;
        want *= (0.88f + 0.12f * p) * (0.96f + 0.04f * pulse);
        // 绝对尺寸封顶：轮廓里含气球 / 大装饰的角色，按身高倍数算会大得糊屏
        if (maxWorldSpan > 0.01f) want = Mathf.Min(want, maxWorldSpan);
        if (_size <= 0.0001f) _size = want;
        else _size = Mathf.Lerp(_size, want, 1f - Mathf.Exp(-anchorFollow * 0.6f * Time.deltaTime));

        float intensity = Mathf.Clamp01(pulse * fade * ramp * brightness);

        Color c = _heavy ? heavyColor : lightColor;
        c.a = intensity;

        _arm.color = c;
        _core.color = new Color(intensity, intensity, intensity, 1f);

        SyncSorting();

        Vector3 ps = transform.lossyScale;
        float sx = Mathf.Max(0.0001f, Mathf.Abs(ps.x));
        float sy = Mathf.Max(0.0001f, Mathf.Abs(ps.y));
        _armTr.position = _cur;
        _armTr.localScale = new Vector3(_size / sx, _size / sy, 1f);
        _coreTr.position = _cur;
        float cs = _size * 0.52f;
        _coreTr.localScale = new Vector3(cs / sx, cs / sy, 1f);
    }

    // ============================================================
    // 朝向 / 轮廓
    // ============================================================
    private int ResolveFacing()
    {
        if (_facing != 0) return _facing >= 0 ? 1 : -1;
        if (_body.flipX) return -1;
        string n = _body.sprite != null ? _body.sprite.name : string.Empty;
        if (n.Contains("Left") || n.EndsWith("_L")) return -1;   // 左右双表：靠名字认
        return 1;
    }

    private static Rect MirrorX(Rect r)
    {
        float xMin = -r.xMax;
        return new Rect(xMin, r.yMin, r.width, r.height);
    }

    /// <summary>
    /// 精灵的不透明像素包围盒（本地坐标系，pivot 为原点，单位=世界单位）。
    /// 图集是 Tight mesh，顶点即轮廓；没有顶点时退回整流尺寸。
    /// </summary>
    private static Rect TightLocalRect(Sprite sp)
    {
        Rect cached;
        if (TightCache.TryGetValue(sp, out cached)) return cached;

        Rect r = FullLocalRect(sp);
        Vector2[] vs = sp.vertices;
        if (vs != null && vs.Length > 0)
        {
            float minX = float.MaxValue, minY = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue;
            for (int i = 0; i < vs.Length; i++)
            {
                if (vs[i].x < minX) minX = vs[i].x;
                if (vs[i].x > maxX) maxX = vs[i].x;
                if (vs[i].y < minY) minY = vs[i].y;
                if (vs[i].y > maxY) maxY = vs[i].y;
            }
            if (maxX > minX && maxY > minY) r = Rect.MinMaxRect(minX, minY, maxX, maxY);
        }

        if (TightCache.Count > 512) TightCache.Clear();   // 防止换图后无限增长
        TightCache[sp] = r;
        return r;
    }

    private static Rect FullLocalRect(Sprite sp)
    {
        float ppu = sp.pixelsPerUnit <= 0f ? 100f : sp.pixelsPerUnit;
        float w = sp.rect.width / ppu;
        float h = sp.rect.height / ppu;
        float xMin = -sp.pivot.x / ppu;
        float yMin = -sp.pivot.y / ppu;
        return new Rect(xMin, yMin, w, h);
    }

    private void SyncSorting()
    {
        if (_body == null) return;
        if (_arm != null)
        {
            _arm.sortingLayerID = _body.sortingLayerID;
            _arm.sortingOrder = _body.sortingOrder + 20;
        }
        if (_core != null)
        {
            _core.sortingLayerID = _body.sortingLayerID;
            _core.sortingOrder = _body.sortingOrder + 21;
        }
    }

    private void OnDisable() { Stop(); }

    // ============================================================
    // 程序生成星辉贴图
    // ============================================================
    private static Sprite _armSprite;
    private static Sprite _coreSprite;
    private static Material _additiveMat;

    /// <summary>十字星芒贴图（闪避特效的完美档也复用它，保证全场星光长一个样）</summary>
    public static Sprite StarSprite
    {
        get
        {
            if (_armSprite == null) _armSprite = BuildArmSprite();
            return _armSprite;
        }
    }

    private static Sprite CoreSprite
    {
        get
        {
            if (_coreSprite == null) _coreSprite = BuildCoreSprite();
            return _coreSprite;
        }
    }

    private static Material AdditiveMat
    {
        get
        {
            if (_additiveMat != null) return _additiveMat;

            // 首选工程内的加法材质（带 shader 引用，构建后不会被剥离）
            _additiveMat = Resources.Load<Material>("TelegraphAdditive");
            if (_additiveMat != null) return _additiveMat;

            // 兜底：自己建一个
            Shader sh = Shader.Find("ACT/SpritesAdditive");
            if (sh == null) sh = Shader.Find("Legacy Shaders/Particles/Additive");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            _additiveMat = new Material(sh);
            _additiveMat.hideFlags = HideFlags.HideAndDontSave;
            return _additiveMat;
        }
    }

    /// <summary>
    /// 一条芒：along = 沿芒方向距离(0~len)，perp = 到芒中轴的垂距。
    /// 亮度沿长度的曲线：前 62% 基本满亮，之后收成尖 —— 之前用 Pow(1-t,1.8) 一路衰减，
    /// 结果肉眼只看得见中心一小团（实机反馈「太小」的主因之一）。
    /// </summary>
    private static float Spike(float along, float perp, float halfWidth, float len)
    {
        if (along >= len) return 0f;
        float w = Mathf.Clamp01(1f - perp / halfWidth);
        w *= w;                                        // 横向快速收窄 → 尖
        float t = along / len;
        // 前 80% 满亮，最后 20% 收成尖：尖端的可见长度直接决定"看起来多大"
        float fall = t < 0.80f ? 1f : Mathf.Pow(1f - (t - 0.80f) / 0.20f, 0.55f);
        return w * fall;
    }

    /// <summary>十字芒：横最长、竖稍短、四条斜芒短而细</summary>
    private static Sprite BuildArmSprite()
    {
        const int N = 64;
        var tex = new Texture2D(N, N, TextureFormat.RGBA32, false);
        tex.name = "~TelegraphArm";
        tex.filterMode = FilterMode.Bilinear;
        tex.wrapMode = TextureWrapMode.Clamp;

        var px = new Color32[N * N];
        for (int y = 0; y < N; y++)
        {
            for (int x = 0; x < N; x++)
            {
                float u = ((x + 0.5f) / N) * 2f - 1f;
                float v = ((y + 0.5f) / N) * 2f - 1f;
                float ax = Mathf.Abs(u), ay = Mathf.Abs(v);

                float i = Mathf.Max(Spike(ax, ay, 0.095f, 0.99f),     // 横芒
                                    Spike(ay, ax, 0.095f, 0.92f));    // 竖芒

                // 四条 45° 斜芒
                float d = (ax + ay) * 0.7071f;
                float perp = Mathf.Abs(ax - ay) * 0.7071f;
                i = Mathf.Max(i, Spike(d, perp, 0.055f, 0.66f) * 0.95f);

                // 中心柔光（填掉十字交叉处的缝）
                float r = Mathf.Sqrt(ax * ax + ay * ay);
                i += Mathf.Clamp01(1f - r / 0.50f) * 0.26f;

                byte a = (byte)Mathf.RoundToInt(Mathf.Clamp01(i) * 255f);
                px[y * N + x] = new Color32(255, 255, 255, a);
            }
        }
        tex.SetPixels32(px);
        tex.Apply(false, true);
        return Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), N, 0, SpriteMeshType.FullRect);
    }

    /// <summary>白炽核心：一个过曝的白点 + 外圈柔光，叠在十字芒中心</summary>
    private static Sprite BuildCoreSprite()
    {
        const int N = 64;
        var tex = new Texture2D(N, N, TextureFormat.RGBA32, false);
        tex.name = "~TelegraphCore";
        tex.filterMode = FilterMode.Bilinear;
        tex.wrapMode = TextureWrapMode.Clamp;

        var px = new Color32[N * N];
        for (int y = 0; y < N; y++)
        {
            for (int x = 0; x < N; x++)
            {
                float u = ((x + 0.5f) / N) * 2f - 1f;
                float v = ((y + 0.5f) / N) * 2f - 1f;
                float r = Mathf.Sqrt(u * u + v * v);

                float i = Mathf.Pow(Mathf.Clamp01(1f - r / 0.34f), 1.5f);   // 硬核
                i = Mathf.Max(i, Mathf.Clamp01(1f - r / 0.88f) * 0.32f);    // 柔光

                byte a = (byte)Mathf.RoundToInt(Mathf.Clamp01(i) * 255f);
                px[y * N + x] = new Color32(255, 255, 255, a);
            }
        }
        tex.SetPixels32(px);
        tex.Apply(false, true);
        return Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), N, 0, SpriteMeshType.FullRect);
    }
}
