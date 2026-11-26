using UnityEngine;

/// <summary>
/// 敌人**头顶血条**：世界空间，跟随角色包围盒上沿。
/// 由 EnemyHealth 自动生成，**不需要手动挂**，也不需要美术资源（纯色矩形，代码生成）。
///
/// 规格（策划 §4.1）：
///   宽 = 角色宽 × widthFactor（默认 0.45，约角色宽度一半）
///   高 0.10u；位置上沿 +0.18u
///   排序 Gameplay / Order 60（角色是 10）—— 必须显式设，否则会被背景整层压住
///   受击：填充闪白 0.12s + 宽度缓动 0.15s（缓动是关键，瞬变看不清掉了多少）
///
/// 美术到位后替换方式：把 back/fill/border 的精灵换掉即可（或整个改成 Image + Canvas World Space）。
/// </summary>
public class EnemyHealthBar : MonoBehaviour
{
    [Header("尺寸")]
    [Tooltip("血条宽 = 角色精灵包围盒宽 × 该系数。注意包围盒是整格（可能远宽于角色本体），所以系数偏小")]
    public float widthFactor = 0.28f;
    [Tooltip("血条高（世界单位）")]
    public float height = 0.10f;
    [Tooltip("血条相对精灵包围盒上沿的偏移")]
    public float topOffset = 0.14f;
    [Tooltip("宽高范围钳制（世界单位）")]
    public Vector2 widthClamp = new Vector2(0.55f, 1.8f);

    [Header("显示")]
    [Tooltip("满血时隐藏（杂兵用）；首领可关掉，让它一直可见")]
    public bool hideWhenFull = true;

    [Header("配色")]
    public Color backColor   = new Color(0.10f, 0.055f, 0.047f, 0.95f);
    public Color borderColor = new Color(1f, 1f, 1f, 0.28f);
    public Color fillColor   = new Color(0.85f, 0.23f, 0.19f, 1f);

    [Header("动效")]
    [Tooltip("受击闪白时长")]
    public float flashTime = 0.12f;
    [Tooltip("填充宽度缓动时长（0 = 瞬变）")]
    public float widthLerpTime = 0.15f;

    private EnemyHealth _health;
    private SpriteRenderer _targetSr;
    private Transform _root;
    private SpriteRenderer _back, _border, _fill;
    private float _shown = 1f;
    private float _flash;
    private float _curWidth = 1f;
    private bool _visible = true;

    private static Sprite _whiteSprite;

    /// <summary>1×1 世界单位的白色精灵（全局共用一份，零美术依赖）</summary>
    private static Sprite WhiteSprite
    {
        get
        {
            if (_whiteSprite == null)
            {
                Texture2D tex = new Texture2D(4, 4, TextureFormat.RGBA32, false);
                tex.name = "EnemyBarWhite";
                Color[] px = new Color[16];
                for (int i = 0; i < px.Length; i++) px[i] = Color.white;
                tex.SetPixels(px);
                tex.Apply();
                _whiteSprite = Sprite.Create(tex, new Rect(0f, 0f, 4f, 4f), new Vector2(0f, 0.5f), 4f);
                _whiteSprite.name = "EnemyBarWhiteSprite";
            }
            return _whiteSprite;
        }
    }

    void Awake()
    {
        _health = GetComponent<EnemyHealth>();
        _targetSr = GetComponentInChildren<SpriteRenderer>();
        Build();
        if (_health != null)
        {
            _health.OnHealthChanged += HandleChanged;
            _health.OnDeath += HandleDeath;
            _health.OnRevive += HandleChanged0;
            _shown = _health.Hp01;
        }
        SetVisible(false);
    }

    void OnDestroy()
    {
        if (_health != null)
        {
            _health.OnHealthChanged -= HandleChanged;
            _health.OnDeath -= HandleDeath;
            _health.OnRevive -= HandleChanged0;
        }
        if (_root != null) Destroy(_root.gameObject);
    }

    private void Build()
    {
        // 血条做成独立根对象（不挂在敌人下面），避免继承敌人的非等比缩放
        GameObject root = new GameObject("EnemyBar_" + gameObject.name);
        _root = root.transform;

        _border = MakePart("border", 60);
        _back   = MakePart("back",   61);
        _fill   = MakePart("fill",   62);

        _border.color = borderColor;
        _back.color   = backColor;
        _fill.color   = fillColor;
    }

    private SpriteRenderer MakePart(string name, int order)
    {
        GameObject go = new GameObject(name);
        go.transform.SetParent(_root, false);
        SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = WhiteSprite;
        sr.sortingLayerName = "Gameplay";
        sr.sortingOrder = order;
        return sr;
    }

    void HandleChanged(float hp01) { _flash = flashTime; }
    void HandleChanged0() { _shown = _health != null ? _health.Hp01 : 1f; }
    void HandleDeath() { SetVisible(false); }

    void LateUpdate()
    {
        if (_health == null || _root == null) return;

        if (_health.IsDead)
        {
            SetVisible(false);
            return;
        }

        // ---- 跟随角色上沿 ----
        Vector3 pos;
        float charWidth;
        if (_targetSr != null)
        {
            Bounds b = _targetSr.bounds;
            pos = new Vector3(b.center.x, b.max.y + topOffset, b.center.z - 0.05f);
            charWidth = b.size.x;
        }
        else
        {
            pos = transform.position + Vector3.up * 1.2f;
            charWidth = 2f;
        }
        _root.position = pos;

        // ---- 尺寸 ----
        float w = Mathf.Clamp(charWidth * widthFactor, widthClamp.x, widthClamp.y);
        _curWidth = Mathf.Lerp(_curWidth, w, 12f * Time.deltaTime);

        // ---- 数值缓动 ----
        float target01 = _health.Hp01;
        if (widthLerpTime <= 0f) _shown = target01;
        else _shown = Mathf.MoveTowards(_shown, target01, Time.deltaTime / widthLerpTime);

        float h = height;
        _border.transform.localScale = new Vector3(_curWidth + h * 0.28f, h * 1.55f, 1f);
        _border.transform.localPosition = new Vector3(-h * 0.14f, 0f, 0f);

        _back.transform.localScale = new Vector3(_curWidth, h, 1f);
        _back.transform.localPosition = Vector3.zero;

        _fill.transform.localScale = new Vector3(_curWidth * Mathf.Clamp01(_shown), h * 0.62f, 1f);
        _fill.transform.localPosition = new Vector3(0f, 0f, 0f);

        // ---- 闪白 ----
        if (_flash > 0f)
        {
            _flash -= Time.deltaTime;
            _fill.color = Color.white;
        }
        else
        {
            _fill.color = fillColor;
        }

        // ---- 显隐 ----
        bool wantVisible = !(hideWhenFull && target01 >= 0.999f);
        if (wantVisible != _visible) SetVisible(wantVisible);
    }

    private void SetVisible(bool v)
    {
        _visible = v;
        if (_root == null) return;
        for (int i = 0; i < _root.childCount; i++)
        {
            SpriteRenderer sr = _root.GetChild(i).GetComponent<SpriteRenderer>();
            if (sr != null) sr.enabled = v;
        }
    }

    /// <summary>外部（如相机裁剪/多目标管理）强制隐藏</summary>
    public void ForceHide() { SetVisible(false); }
}
