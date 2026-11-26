using UnityEngine;

/// <summary>
/// 闪避成功 / 完美闪避的表现（程序生成，不依赖任何美术资源）。
///
/// 分两档：
///   普通闪避成功 —— 青**冲击环** + 8 道向外飞散的速度线 + 中心一闪
///   完美闪避     —— 金**双环**（更大） + 12 道速度线 + 中心十字星辉（复用攻击预警的星芒贴图）
///
/// 为什么每个环都是「两层」：
///   加法混合（Blend SrcAlpha One）叠在亮天空上会立刻饱和成纯白 ——
///   只加色的话金色和青色看起来一模一样。所以每个环都由
///     ① 加法辉光层（亮、透、负责"炸"的感觉）
///     ② 半透明色环层（普通 alpha 混合，负责**把颜色显示出来**）
///   两层叠在一起才是"有颜色的发光环"。
///
/// 三个约定（都是踩过的坑）：
///   1. 全部用 **unscaledDeltaTime**：完美闪避会进慢动作，特效必须按真实时间播，
///      否则 timeScale=0.32 时整个环会拖成 3 倍慢，看起来像卡顿而不是"炸开"。
///   2. 排序：拿玩家本体渲染器的 sortingLayer + order + N 传入，永远压在角色上面
///      （写死 order 的话，角色一换 sortingLayer 就会被自己的身子挡住）。
///   3. 贴图运行时生成，发光层复用 Resources/TelegraphAdditive（构建后不会被剥离）。
/// </summary>
public class DodgeSuccessFx : MonoBehaviour
{
    private const float NormalLife = 0.36f;
    private const float PerfectLife = 0.50f;

    private struct Particle
    {
        public Transform tr;
        public SpriteRenderer sr;
        public Vector3 dir;
        public float speed;
        public float size;
        public float delay;
    }

    // 每个环 2 层：加法辉光 + 半透明色环
    private SpriteRenderer[] _glow;
    private SpriteRenderer[] _colorRing;
    private int _ringCount;

    private float[] _ringFrom;
    private float[] _ringTo;
    private float[] _ringDelay;
    private float[] _ringAlpha;

    private Particle[] _sparks;
    private SpriteRenderer _core;
    private float _coreSize;

    private Color _color;      // 饱和色（色环层用它）
    private Color _glowColor;  // 偏白的辉光色
    private float _life;
    private float _t;
    private bool _perfect;

    // ============================================================
    // 对外
    // ============================================================

    /// <summary>
    /// 在指定位置放一次闪避成功的表现。
    /// </summary>
    /// <param name="pos">世界坐标（一般取玩家胸口）</param>
    /// <param name="diameter">基准直径（世界单位），建议传玩家身高的 1.2 倍左右</param>
    /// <param name="sortingLayerID">跟随玩家渲染器的排序层，保证不被角色挡住</param>
    /// <param name="sortingOrder">排序层内序号（内部会 +30）</param>
    /// <param name="perfect">true = 完美闪避（金色 + 更大 + 中心星辉）</param>
    public static void Spawn(Vector3 pos, float diameter, int sortingLayerID, int sortingOrder, bool perfect)
    {
        var go = new GameObject(perfect ? "[Fx_DodgePerfect]" : "[Fx_DodgeSuccess]");
        go.transform.position = pos;
        var fx = go.AddComponent<DodgeSuccessFx>();
        fx.Init(diameter, sortingLayerID, sortingOrder, perfect);
    }

    // ============================================================
    // 构建
    // ============================================================
    private void Init(float diameter, int sortingLayerID, int sortingOrder, bool perfect)
    {
        _perfect = perfect;
        _life = perfect ? PerfectLife : NormalLife;
        // 色环层吃的是饱和色（金色用偏橙的金、青色用饱和青，不要加白的淡色）
        // 普通档用「纯蓝」而不是青蓝：青蓝和金色的区分度在亮天空上不够，玩家会分不清自己吃的是哪一档
        _color = perfect ? new Color(1f, 0.64f, 0.12f, 1f) : new Color(0.16f, 0.46f, 1f, 1f);
        _glowColor = perfect ? new Color(1f, 0.92f, 0.70f, 1f) : new Color(0.50f, 0.74f, 1f, 1f);   // 蓝档别太偏白，否则在亮天空上会冲成灰白
        _t = 0f;

        int order = sortingOrder + 30;
        Material glowMat = GlowMat;
        Material colorMat = ColorMat;

        _ringCount = perfect ? 2 : 1;
        _glow = new SpriteRenderer[_ringCount];
        _colorRing = new SpriteRenderer[_ringCount];
        _ringFrom = new float[_ringCount];
        _ringTo = new float[_ringCount];
        _ringDelay = new float[_ringCount];
        _ringAlpha = new float[_ringCount];

        for (int i = 0; i < _ringCount; i++)
        {
            _glow[i] = MakeRenderer("ringGlow" + i, RingSprite, glowMat, sortingLayerID, order + i * 2);
            _colorRing[i] = MakeRenderer("ringColor" + i, RingSprite, colorMat, sortingLayerID, order + i * 2 + 1);

            _ringDelay[i] = i * 0.07f;
            _ringFrom[i] = (i == 0 ? 0.40f : 0.26f) * diameter;
            _ringTo[i] = (i == 0 ? 1.80f : 1.30f) * diameter;
            _ringAlpha[i] = i == 0 ? 1f : 0.55f;
        }

        // ---- 中心闪光 ----
        _coreSize = diameter * (perfect ? 0.60f : 0.42f);
        _core = MakeRenderer("core", perfect ? AttackTelegraph.StarSprite : DotSprite, glowMat,
                             sortingLayerID, order + 10);
        _core.transform.localScale = new Vector3(_coreSize, _coreSize, 1f);

        // ---- 飞散速度线 ----
        int sparkCount = perfect ? 12 : 8;
        _sparks = new Particle[sparkCount];
        for (int i = 0; i < sparkCount; i++)
        {
            float ang = (i / (float)sparkCount) * Mathf.PI * 2f + (perfect ? 0.13f : 0f);
            SpriteRenderer sr = MakeRenderer("spark" + i, DotSprite, glowMat, sortingLayerID, order + 20);
            _sparks[i] = new Particle
            {
                tr = sr.transform,
                sr = sr,
                dir = new Vector3(Mathf.Cos(ang), Mathf.Sin(ang), 0f),
                speed = diameter * (perfect ? 3.4f : 2.8f) * Random.Range(0.85f, 1.15f),
                size = diameter * (perfect ? 0.34f : 0.28f) * Random.Range(0.85f, 1.2f),
                delay = Random.Range(0f, 0.03f),
            };
            _sparks[i].tr.rotation = Quaternion.Euler(0f, 0f, ang * Mathf.Rad2Deg);
            _sparks[i].sr.color = new Color(_glowColor.r, _glowColor.g, _glowColor.b, 0f);
        }

        Apply(0f);
    }

    private SpriteRenderer MakeRenderer(string childName, Sprite sp, Material mat, int layerID, int order)
    {
        var go = new GameObject(childName);
        go.transform.SetParent(transform, false);
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = sp;
        sr.sharedMaterial = mat;
        sr.sortingLayerID = layerID;
        sr.sortingOrder = order;
        return sr;
    }

    // ============================================================
    // 每帧（真实时间）
    // ============================================================
    private void Update()
    {
        // 慢动作 / 卡肉期间也要按真实速度播完
        _t += Time.unscaledDeltaTime;
        if (_t >= _life) { Destroy(gameObject); return; }
        Apply(_t);
    }

    private void Apply(float t)
    {
        for (int i = 0; i < _ringCount; i++)
        {
            float k = Mathf.Clamp01((t - _ringDelay[i]) / (_life * 0.74f));
            float e = 1f - Mathf.Pow(1f - k, 2.4f);               // 先快后慢地炸开
            float size = Mathf.Lerp(_ringFrom[i], _ringTo[i], e);
            var s = new Vector3(size, size, 1f);
            _glow[i].transform.localScale = s;
            _colorRing[i].transform.localScale = s;

            float fade = Mathf.Pow(1f - k, 0.85f) * _ringAlpha[i];   // 线性偏慢衰减：蓝档在亮天空上要靠这一层「显色」，衰减太快就只剩一圈白

            // 辉光层：偏白的加法，亮到过曝很正常
            _glow[i].color = new Color(_glowColor.r, _glowColor.g, _glowColor.b, fade * 0.95f);
            // 色环层：普通混合 + 饱和色 → 颜色靠它显示（亮天空上不会被加成白）
            _colorRing[i].color = new Color(_color.r, _color.g, _color.b, fade * 1.0f);
        }

        // ---- 中心：星辉 / 光点（淡出到 life 的 62%，别闪一下就没了）----
        float coreK = Mathf.Clamp01(t / (_life * 0.62f));
        float coreA = Mathf.Pow(1f - coreK, 1.5f);
        _core.color = new Color(_glowColor.r, _glowColor.g, _glowColor.b, coreA);
        float cs = _coreSize * (1f + 0.75f * coreK);
        _core.transform.localScale = new Vector3(cs, cs, 1f);
        _core.transform.rotation = Quaternion.Euler(0f, 0f, coreK * 40f);

        // ---- 速度线：向外飞 + 越飞越慢 + 沿飞行方向拉长 ----
        for (int i = 0; i < _sparks.Length; i++)
        {
            Particle p = _sparks[i];
            float k = Mathf.Clamp01((t - p.delay) / (_life * 0.85f));
            if (k <= 0f) { p.sr.enabled = false; continue; }
            p.sr.enabled = true;

            float dist = p.speed * k * (1f - 0.4f * k);           // 空气阻力感
            p.tr.position = transform.position + p.dir * dist;

            float a = Mathf.Pow(1f - k, 1.6f);
            p.sr.color = new Color(_glowColor.r, _glowColor.g, _glowColor.b, a);
            p.tr.localScale = new Vector3(p.size * (1.3f + 2.6f * k), p.size * (1f - 0.5f * k), 1f);
        }
    }

    // ============================================================
    // 程序生成贴图 / 材质
    // ============================================================
    private static Sprite _ringSprite;
    private static Sprite _dotSprite;

    /// <summary>冲击环贴图：主环 + 内侧细亮环 + 外沿柔光</summary>
    private static Sprite RingSprite
    {
        get
        {
            if (_ringSprite != null) return _ringSprite;

            const int N = 128;
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, false);
            tex.name = "~DodgeRing";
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

                    // 主环：中心 0.80、半宽 0.17 的软边环（比之前厚，远看才看得见）
                    float main = Mathf.Clamp01(1f - Mathf.Abs(r - 0.80f) / 0.17f);
                    main *= main;

                    // 内侧细亮环：让环有层次，不像甜甜圈
                    float inner = Mathf.Clamp01(1f - Mathf.Abs(r - 0.58f) / 0.07f);
                    inner *= inner;

                    // 外沿柔光
                    float glow = Mathf.Clamp01(1f - r) * Mathf.Clamp01((r - 0.55f) / 0.25f) * 0.30f;

                    float i = Mathf.Clamp01(main * 0.95f + inner * 0.70f + glow);
                    px[y * N + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(i * 255f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            _ringSprite = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), N, 0, SpriteMeshType.FullRect);
            return _ringSprite;
        }
    }

    /// <summary>柔光圆点（速度线 / 普通档的中心闪光）</summary>
    private static Sprite DotSprite
    {
        get
        {
            if (_dotSprite != null) return _dotSprite;

            const int N = 32;
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, false);
            tex.name = "~DodgeDot";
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
                    float i = Mathf.Clamp01(1f - r);
                    i = i * i;
                    px[y * N + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(i * 255f));
                }
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            _dotSprite = Sprite.Create(tex, new Rect(0, 0, N, N), new Vector2(0.5f, 0.5f), N, 0, SpriteMeshType.FullRect);
            return _dotSprite;
        }
    }

    private static Material _glowMat;

    /// <summary>加法发光材质（与攻击星辉共用，构建后不会被剥离）</summary>
    private static Material GlowMat
    {
        get
        {
            if (_glowMat != null) return _glowMat;

            _glowMat = Resources.Load<Material>("TelegraphAdditive");
            if (_glowMat != null) return _glowMat;

            Shader sh = Shader.Find("ACT/SpritesAdditive");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            _glowMat = new Material(sh);
            _glowMat.hideFlags = HideFlags.HideAndDontSave;
            return _glowMat;
        }
    }

    private static Material _colorMat;

    /// <summary>普通 alpha 混合材质（色环层用：加法叠亮天空会被压成白色，颜色只能靠这一层）</summary>
    private static Material ColorMat
    {
        get
        {
            if (_colorMat != null) return _colorMat;
            Shader sh = Shader.Find("Sprites/Default");
            _colorMat = new Material(sh);
            _colorMat.hideFlags = HideFlags.HideAndDontSave;
            return _colorMat;
        }
    }
}

/// <summary>
/// 闪避残影：直接把当前帧的精灵复制一份、染色、淡出。
///
/// 用「复制本体精灵」而不是预生成贴图：
///   角色是左右两套动画 + Animator 驱动的，残影必须和当前帧**完全一致**，
///   否则会出现"残影还在待机、本体已经在翻滚"的穿帮。
/// 代价是每次生成一个 GameObject（一次闪避 4~6 个，播完自动销毁），可以接受。
/// </summary>
public class DodgeAfterimage : MonoBehaviour
{
    private SpriteRenderer _sr;
    private Color _color;
    private float _life = 0.22f;
    private float _t;

    public static void Spawn(SpriteRenderer src, Color tint, float life)
    {
        if (src == null || src.sprite == null) return;

        var go = new GameObject("[DodgeAfterimage]");
        go.transform.position = src.transform.position;
        go.transform.rotation = src.transform.rotation;
        go.transform.localScale = src.transform.lossyScale;

        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = src.sprite;
        sr.flipX = src.flipX;
        sr.flipY = src.flipY;
        sr.sharedMaterial = src.sharedMaterial;
        sr.sortingLayerID = src.sortingLayerID;
        sr.sortingOrder = src.sortingOrder - 1;      // 压在本体后面

        var ai = go.AddComponent<DodgeAfterimage>();
        ai._sr = sr;
        ai._color = tint;
        ai._life = life;
        sr.color = tint;
    }

    private void Update()
    {
        // 和闪避特效一致：慢动作期间也按真实时间淡出
        _t += Time.unscaledDeltaTime;
        float k = Mathf.Clamp01(_t / _life);
        if (_sr != null) _sr.color = new Color(_color.r, _color.g, _color.b, _color.a * (1f - k));
        if (k >= 1f) Destroy(gameObject);
    }
}
