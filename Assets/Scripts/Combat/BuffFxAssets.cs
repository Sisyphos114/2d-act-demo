using System;
using UnityEngine;

/// <summary>
/// 常驻 Buff / 冻结特效的共享「贴图 + 材质」库，全部运行时程序生成，不依赖任何美术资源。
///
/// 约定（沿用 DodgeSuccessFx 踩过的坑）：
///   · 每个发光元素都用「加法辉光层 + 普通 alpha 色层」两层：
///     加法层叠在亮天空上会饱和成白，颜色必须靠普通混合那层显示。
///   · 所有 Sprite 都按 pixelsPerUnit = 贴图边长 创建 ⇒ 1 个 sprite = 1 世界单位，
///     transform.localScale 直接就是世界尺寸，调参不用换算。
///   · 材质优先取 Resources/TelegraphAdditive（构建时不会被剥离）。
/// </summary>
public static class BuffFxAssets
{
    // ============================================================
    // 材质
    // ============================================================
    private static Material _glowMat;
    /// <summary>加法发光（Blend SrcAlpha One）</summary>
    public static Material GlowMat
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
    /// <summary>普通 alpha 混合（负责把颜色显示出来）</summary>
    public static Material ColorMat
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

    // ============================================================
    // 贴图
    // ============================================================
    private static Sprite _dot;
    /// <summary>柔光圆点</summary>
    public static Sprite Dot
    {
        get
        {
            if (_dot != null) return _dot;
            _dot = Build("~BuffDot", 32, delegate (float u, float v)
            {
                float r = Mathf.Sqrt(u * u + v * v);
                float a = Mathf.Clamp01(1f - r);
                return a * a;
            });
            return _dot;
        }
    }

    private static Sprite _ring;
    /// <summary>细圆环：主环 + 内侧亮环</summary>
    public static Sprite Ring
    {
        get
        {
            if (_ring != null) return _ring;
            _ring = Build("~BuffRing", 128, delegate (float u, float v)
            {
                float r = Mathf.Sqrt(u * u + v * v);
                float main = Mathf.Clamp01(1f - Mathf.Abs(r - 0.82f) / 0.10f); main *= main;
                float inner = Mathf.Clamp01(1f - Mathf.Abs(r - 0.65f) / 0.035f); inner *= inner;
                return Mathf.Clamp01(main * 0.95f + inner * 0.48f);
            });
            return _ring;
        }
    }

    private static Sprite _hexRing;
    /// <summary>正六边形盾环：外圈粗边 + 内侧细边 + 极淡的面填充（霸体护盾用）</summary>
    public static Sprite HexRing
    {
        get
        {
            if (_hexRing != null) return _hexRing;
            _hexRing = Build("~BuffHexShield", 128, delegate (float u, float v)
            {
                float r = Mathf.Sqrt(u * u + v * v);
                float seg = Mathf.PI / 3f;
                float ang = Mathf.Atan2(v, u);
                float m = ang - seg * Mathf.Floor(ang / seg) - seg * 0.5f;
                // 正六边形边界半径（外接圆半径归一化为 1）
                float hexR = Mathf.Cos(Mathf.PI / 6f) / Mathf.Max(0.01f, Mathf.Cos(m));
                float q = r / hexR;                       // q=1 正好落在六边形边上

                float outer = Mathf.Clamp01(1f - Mathf.Abs(q - 0.84f) / 0.085f); outer *= outer;
                float inner = Mathf.Clamp01(1f - Mathf.Abs(q - 0.62f) / 0.035f); inner *= inner;
                float face = Mathf.Clamp01(1f - q) * 0.055f;
                return Mathf.Clamp01(outer * 0.95f + inner * 0.45f + face);
            });
            return _hexRing;
        }
    }

    private static Sprite _diamond;
    /// <summary>菱形晶片（护盾甲片 / 冰屑 / 格挡火星）</summary>
    public static Sprite Diamond
    {
        get
        {
            if (_diamond != null) return _diamond;
            _diamond = Build("~BuffDiamond", 32, delegate (float u, float v)
            {
                float d = Mathf.Abs(u) + Mathf.Abs(v);
                float body = Mathf.Clamp01(1f - d / 0.94f) * 0.34f;
                float edge = Mathf.Clamp01(1f - Mathf.Abs(d - 0.76f) / 0.15f) * 0.85f;
                return Mathf.Clamp01(body + edge);
            });
            return _diamond;
        }
    }

    private static Sprite _snowflake;
    /// <summary>六芒冰晶雪花（冻结标记 / 冰爆碎片）</summary>
    public static Sprite Snowflake
    {
        get
        {
            if (_snowflake != null) return _snowflake;
            _snowflake = Build("~BuffSnowflake", 64, delegate (float u, float v)
            {
                float r = Mathf.Sqrt(u * u + v * v);
                float best = 999f;
                for (int i = 0; i < 3; i++)
                {
                    float a = i * Mathf.PI / 3f;
                    float c = Mathf.Cos(a), s = Mathf.Sin(a);
                    float px = u * c + v * s;        // 沿主枝方向
                    float py = -u * s + v * c;       // 到主枝的垂距
                    if (Mathf.Abs(px) <= 0.94f) best = Mathf.Min(best, Mathf.Abs(py));

                    // 两对 45° 小分叉，让它是"雪花"而不是单纯六芒星
                    float q = Mathf.Abs(px) - 0.52f;
                    if (q >= 0f && q <= 0.26f)
                        best = Mathf.Min(best, Mathf.Abs(Mathf.Abs(py) - q * 0.95f));
                }
                float line = Mathf.Clamp01(1f - best / 0.058f) * Mathf.Clamp01(1f - r / 1.05f);
                float core = Mathf.Clamp01(1f - r / 0.17f) * 0.85f;
                return Mathf.Clamp01(line + core);
            });
            return _snowflake;
        }
    }

    private static Sprite _streak;
    /// <summary>横向柔光条（速度线 / 风弧），左右两端自然淡出</summary>
    public static Sprite Streak
    {
        get
        {
            if (_streak != null) return _streak;
            _streak = Build("~BuffStreak", 64, delegate (float u, float v)
            {
                float h = Mathf.Pow(Mathf.Clamp01(1f - Mathf.Abs(u)), 0.65f);
                float w = Mathf.Clamp01(1f - Mathf.Abs(v) / 0.32f);
                return h * w;
            });
            return _streak;
        }
    }

    /// <summary>按强度函数生成白色 alpha 贴图（RGB 全白，颜色靠 SpriteRenderer.color 染）</summary>
    private static Sprite Build(string name, int n, Func<float, float, float> intensity)
    {
        var tex = new Texture2D(n, n, TextureFormat.RGBA32, false);
        tex.name = name;
        tex.filterMode = FilterMode.Bilinear;
        tex.wrapMode = TextureWrapMode.Clamp;

        var px = new Color32[n * n];
        for (int y = 0; y < n; y++)
        {
            for (int x = 0; x < n; x++)
            {
                float u = ((x + 0.5f) / n) * 2f - 1f;
                float v = ((y + 0.5f) / n) * 2f - 1f;
                float a = Mathf.Clamp01(intensity(u, v));
                px[y * n + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(a * 255f));
            }
        }
        tex.SetPixels32(px);
        tex.Apply(false, true);
        return Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f),
                             n, 0, SpriteMeshType.FullRect);
    }

    // ============================================================
    // 建渲染器小工具
    // ============================================================
    /// <summary>在 parent 下建一个 SpriteRenderer 子节点（localPosition = 0）</summary>
    public static SpriteRenderer Make(Transform parent, string name, Sprite sp, Material mat,
                                      int layerID, int order)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = sp;
        sr.sharedMaterial = mat;
        sr.sortingLayerID = layerID;
        sr.sortingOrder = order;
        return sr;
    }

    /// <summary>两层叠一个元素：加法辉光 + 普通 alpha 显色</summary>
    public static void MakeDual(Transform parent, string name, Sprite sp, int layerID, int order,
                                out SpriteRenderer glow, out SpriteRenderer color)
    {
        glow = Make(parent, name + "Glow", sp, GlowMat, layerID, order);
        color = Make(parent, name + "Color", sp, ColorMat, layerID, order + 1);
    }
}

/// <summary>
/// 通用一次性「环 + 碎片」爆发特效：霸体开启 / 加速开启 / 霸体格挡 / 冻结瞬间 / 解冻碎裂共用。
/// 全部按 unscaledDeltaTime 播，慢动作、卡肉、时停期间都不会被拖慢。
/// </summary>
public class FxBurst : MonoBehaviour
{
    private struct Spark
    {
        public Transform tr;
        public SpriteRenderer sr;
        public Vector3 dir;
        public float speed;
        public float size;
        public float delay;
        public float angleDeg;
    }

    private SpriteRenderer _ringGlow;
    private SpriteRenderer _ringColor;
    private SpriteRenderer _core;
    private Spark[] _sparks;

    private Color _color;
    private Color _glow;
    private float _life;
    private float _t;
    private float _diameter;
    private float _ringFrom;
    private float _ringTo;
    private float _coreSize;

    /// <summary>
    /// 放一次爆发。diameter 是基准直径（世界单位），ringFrom/ringTo 是它的倍数。
    /// </summary>
    public static void Spawn(Vector3 pos, float diameter, int layerID, int order,
                             Color color, Color glow,
                             float life = 0.42f, int sparks = 8, Sprite sparkSprite = null,
                             float ringFrom = 0.34f, float ringTo = 1.55f,
                             float sparkSpeed = 2.8f, float coreMul = 0.45f)
    {
        var go = new GameObject("[Fx_Burst]");
        go.transform.position = pos;
        var fx = go.AddComponent<FxBurst>();
        fx.Init(diameter, layerID, order, color, glow, life, sparks,
                sparkSprite != null ? sparkSprite : BuffFxAssets.Diamond,
                ringFrom, ringTo, sparkSpeed, coreMul);
    }

    private void Init(float diameter, int layerID, int order, Color color, Color glow,
                      float life, int sparks, Sprite sparkSprite,
                      float ringFrom, float ringTo, float sparkSpeed, float coreMul)
    {
        _color = color;
        _glow = glow;
        _life = Mathf.Max(0.05f, life);
        _diameter = diameter;
        _ringFrom = ringFrom;
        _ringTo = ringTo;
        _t = 0f;

        BuffFxAssets.MakeDual(transform, "ring", BuffFxAssets.Ring, layerID, order,
                              out _ringGlow, out _ringColor);

        _coreSize = diameter * coreMul;
        _core = BuffFxAssets.Make(transform, "core", BuffFxAssets.Dot,
                                  BuffFxAssets.GlowMat, layerID, order + 2);

        int n = Mathf.Max(0, sparks);
        _sparks = new Spark[n];
        for (int i = 0; i < n; i++)
        {
            float ang = (i / (float)Mathf.Max(1, n)) * Mathf.PI * 2f + 0.17f;
            var sr = BuffFxAssets.Make(transform, "spark" + i, sparkSprite,
                                       BuffFxAssets.GlowMat, layerID, order + 3);
            _sparks[i] = new Spark
            {
                tr = sr.transform,
                sr = sr,
                dir = new Vector3(Mathf.Cos(ang), Mathf.Sin(ang), 0f),
                speed = diameter * sparkSpeed * UnityEngine.Random.Range(0.82f, 1.18f),
                size = diameter * 0.16f * UnityEngine.Random.Range(0.8f, 1.25f),
                delay = UnityEngine.Random.Range(0f, 0.025f),
                angleDeg = ang * Mathf.Rad2Deg,
            };
        }
        Apply(0f);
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
        float e = 1f - Mathf.Pow(1f - k, 2.2f);
        float size = Mathf.Lerp(_ringFrom, _ringTo, e) * _diameter;
        var s = new Vector3(size, size, 1f);
        if (_ringGlow != null) _ringGlow.transform.localScale = s;
        if (_ringColor != null) _ringColor.transform.localScale = s;

        float fade = Mathf.Pow(1f - k, 1.1f);
        if (_ringGlow != null) _ringGlow.color = new Color(_glow.r, _glow.g, _glow.b, fade * 0.9f);
        if (_ringColor != null) _ringColor.color = new Color(_color.r, _color.g, _color.b, fade);

        float ck = Mathf.Clamp01(t / (_life * 0.55f));
        float ca = Mathf.Pow(1f - ck, 1.6f);
        if (_core != null)
        {
            _core.color = new Color(_glow.r, _glow.g, _glow.b, ca);
            float cs = _coreSize * (1f + 0.7f * ck);
            _core.transform.localScale = new Vector3(cs, cs, 1f);
        }

        for (int i = 0; i < _sparks.Length; i++)
        {
            Spark p = _sparks[i];
            float sk = Mathf.Clamp01((t - p.delay) / (_life * 0.85f));
            if (sk <= 0f) { p.sr.enabled = false; continue; }
            p.sr.enabled = true;
            float dist = p.speed * sk * (1f - 0.35f * sk);
            p.tr.position = transform.position + p.dir * dist;
            float a = Mathf.Pow(1f - sk, 1.4f);
            p.sr.color = new Color(_glow.r, _glow.g, _glow.b, a);
            p.tr.localScale = new Vector3(p.size * (1f + 0.6f * sk), p.size * (1f - 0.35f * sk), 1f);
            p.tr.rotation = Quaternion.Euler(0f, 0f, p.angleDeg + sk * 90f);
        }
    }
}
