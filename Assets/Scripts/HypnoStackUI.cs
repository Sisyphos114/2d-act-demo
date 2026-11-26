using UnityEngine;

/// <summary>
/// 头顶「催眠叠层」指示器：3 个紫色眩晕圈，亮起几个就是几层。
///
/// 为什么用世界空间 Sprite 而不是 Canvas：
///   1. 场景里目前 0 个 Canvas（HUD 走的 OnGUI），为一个头顶指示器引进整套 uGUI 不值；
///   2. 眩晕圈要**跟着角色跑、还能自转**，世界空间 Sprite 最省事、也不会被相机缩放搞糊。
/// 圆环纹理是代码生成的（带 6 个齿），不依赖任何美术资源，换色/换尺寸只改常量。
///
/// 变身成企鹅期间，这 3 个圈改成「狂按 Ctrl」的进度指示（每 1/3 亮一个），
/// 玩家不用低头看屏幕就知道自己还差多少下。
/// </summary>
[DisallowMultipleComponent]
public class HypnoStackUI : MonoBehaviour
{
    [Header("布局")]
    [Tooltip("圈圈的显示直径（世界单位）。角色高约 1.9，0.34 大约是肩宽的一半")]
    public float ringSize = 0.34f;
    [Tooltip("圈圈离地高度：主角点顶在约 0.92，留一点余量")]
    public float baseHeight = 1.12f;
    [Tooltip("两个圈之间的间距（相对 ringSize 的倍数）")]
    public float spacing = 1.18f;
    [Tooltip("整体上下浮动幅度")]
    public float floatAmplitude = 0.05f;
    [Tooltip("排序层内的顺序（角色本体是 10）")]
    public int sortingOrder = 22;

    [Header("颜色")]
    public Color litColor = new Color(0.74f, 0.44f, 1f, 1f);
    public Color dimColor = new Color(0.36f, 0.30f, 0.46f, 0.30f);
    public Color possessColor = new Color(1f, 0.28f, 0.86f, 1f);
    public Color possessDim = new Color(0.42f, 0.12f, 0.36f, 0.34f);

    private PlayerStatusSim _status;
    private HypnoPossession _possess;
    private SpriteRenderer[] _rings;
    private Sprite _ringSprite;
    private float _t;
    private Transform _root;

    void Awake()
    {
        _status = GetComponent<PlayerStatusSim>();
        _possess = GetComponent<HypnoPossession>();
        Build();
    }

    private void Build()
    {
        if (_rings != null) return;

        _ringSprite = MakeRingSprite(128, ringSize);

        GameObject root = new GameObject("HypnoRings");
        root.transform.SetParent(transform, false);
        root.transform.localPosition = Vector3.zero;
        _root = root.transform;

        _rings = new SpriteRenderer[3];
        float step = ringSize * spacing;
        float startX = -step;                     // 3 个圈以角色为中心横排
        for (int i = 0; i < 3; i++)
        {
            GameObject go = new GameObject("Ring" + i);
            go.transform.SetParent(_root, false);
            go.transform.localPosition = new Vector3(startX + step * i, baseHeight, 0f);
            SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = _ringSprite;
            sr.sortingLayerName = "Gameplay";
            sr.sortingOrder = sortingOrder;
            sr.color = dimColor;
            _rings[i] = sr;
        }
    }

    void LateUpdate()
    {
        if (_rings == null) return;

        bool possessed = _possess != null && _possess.Possessed;
        int stacks = _status != null ? _status.HypnoStacks : 0;
        int max = _status != null ? _status.HypnoStacksMax : 3;

        // 变身中：按 Ctrl 进度（0~1）折成「亮几个」
        int lit;
        if (possessed)
        {
            float p = _possess.BreakProgress;
            lit = Mathf.Clamp(Mathf.FloorToInt(p * 3f + 0.35f), 0, 3);
        }
        else
        {
            lit = Mathf.Clamp(stacks, 0, 3);
        }

        // 完全没事时整组隐藏（不显示灰圈，避免屏幕上一直挂着 3 个空环）
        bool anyVisible = possessed || lit > 0;
        if (_root != null) _root.gameObject.SetActive(anyVisible);
        if (!anyVisible) return;

        _t += Time.unscaledDeltaTime;

        float step = ringSize * spacing;
        float startX = -step;
        float baseY = baseHeight + Mathf.Sin(_t * 2.4f) * floatAmplitude;

        for (int i = 0; i < _rings.Length; i++)
        {
            if (_rings[i] == null) continue;
            SpriteRenderer sr = _rings[i];
            bool on = i < lit;

            // 已点亮的圈稍微大一点、转得快，视觉上一眼分得出有几个
            float pulse = on ? 1f + 0.06f * Mathf.Sin(_t * 7f + i * 1.3f) : 0.78f;
            sr.transform.localScale = new Vector3(pulse, pulse, 1f);
            sr.transform.localPosition = new Vector3(startX + step * i, baseY, 0f);
            sr.transform.localRotation = Quaternion.Euler(0f, 0f,
                _t * (on ? 150f : 40f) * (i % 2 == 0 ? 1f : -1f));

            if (possessed)
            {
                // 变身中：全部圈用洋红，亮起的那几个外加「按下 Ctrl 时的闪白」
                Color c = on ? possessColor : possessDim;
                if (on && _possess.PressFlash > 0f) c = Color.Lerp(c, Color.white, 0.65f);
                sr.color = c;
            }
            else
            {
                // 普通叠层：亮紫 = 已中招次数
                Color c = on ? litColor : dimColor;
                // 满层（=马上要变身）时整体脉动提醒
                if (stacks >= max && on) c = Color.Lerp(c, Color.white, 0.35f + 0.35f * Mathf.Sin(_t * 12f));
                sr.color = c;
            }
        }
    }

    /// <summary>正面朝向相机：2D 场景相机在 -z 看向 +z，Sprite 默认就正对，无需处理。</summary>

    // ==================== 圆环纹理（代码生成，不占美术资源） ====================
    private static Sprite MakeRingSprite(int size, float worldSize)
    {
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;
        tex.name = "HypnoRing";

        Color[] px = new Color[size * size];
        float c = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dx = x - c;
                float dy = y - c;
                float d = Mathf.Sqrt(dx * dx + dy * dy) / c;      // 0 = 圆心，1 = 贴边
                float ang = Mathf.Atan2(dy, dx);

                // 6 个齿：外径按角度起伏，像齿轮/眩晕星环
                float wobble = 0.05f * Mathf.Sin(ang * 6f);
                float outer = 0.90f + wobble;
                float inner = 0.58f;

                float a = Mathf.Clamp01((d - inner) / 0.10f) * Mathf.Clamp01((outer - d) / 0.10f);
                // 内圈一点淡光，让它看起来像「晕开的光环」而不是纯线框
                a = Mathf.Max(a, Mathf.Clamp01(1f - d / inner) * 0.10f);
                px[y * size + x] = new Color(1f, 1f, 1f, a);
            }
        }
        tex.SetPixels(px);
        tex.Apply();

        // ppu 必须 = 像素数 / 期望的世界尺寸，否则圈圈大小和 ringSize 对不上
        float ppu = size / Mathf.Max(0.01f, worldSize);
        return Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), ppu);
    }

    // ==================== 变身时的文字提示 ====================
    private GUIStyle _title, _hint;
    private Texture2D _barBg, _barFill;

    void OnGUI()
    {
        if (_possess == null || !_possess.Possessed) return;

        if (_title == null)
        {
            _title = new GUIStyle(GUI.skin.label);
            _title.fontSize = 26;
            _title.fontStyle = FontStyle.Bold;
            _title.alignment = TextAnchor.MiddleCenter;
            _title.normal.textColor = new Color(1f, 0.72f, 0.95f, 1f);

            _hint = new GUIStyle(GUI.skin.label);
            _hint.fontSize = 17;
            _hint.alignment = TextAnchor.MiddleCenter;
            _hint.normal.textColor = new Color(0.94f, 0.90f, 1f, 0.92f);

            _barBg = new Texture2D(1, 1); _barBg.SetPixel(0, 0, new Color(0.10f, 0.04f, 0.12f, 0.85f)); _barBg.Apply();
            _barFill = new Texture2D(1, 1); _barFill.SetPixel(0, 0, new Color(0.86f, 0.32f, 0.94f, 0.95f)); _barFill.Apply();
        }

        float w = 300f, h = 16f;
        float x = (Screen.width - w) * 0.5f;
        float y = Screen.height * 0.68f;

        GUI.Label(new Rect(0f, y - 62f, Screen.width, 34f), "你被同化成了臭企鹅", _title);
        GUI.Label(new Rect(0f, y - 34f, Screen.width, 26f), "狂按 Ctrl 挣脱！（按得慢会掉进度）", _hint);

        GUI.DrawTexture(new Rect(x, y, w, h), _barBg);
        float p = Mathf.Clamp01(_possess.BreakProgress);
        GUI.DrawTexture(new Rect(x + 1f, y + 1f, (w - 2f) * p, h - 2f), _barFill);
    }
}
