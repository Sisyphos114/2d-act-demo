using UnityEngine;

/// <summary>
/// **屏幕顶部血条**：只服务"特殊 NPC / 首领"（EnemyHealth.showTopBar = true）。
/// 策划依据：Docs/敌人生命值系统策划案.md 第 4.2 节。
///
/// 与头顶条的分工（不是重复）：
///   头顶条 = "我打的是哪只、它还差多少"（所有敌人都有）
///   顶部条 = "这一仗还剩多久、进下一阶段没"（只有首领有，带名称 + 阶段刻度）
///
/// 规则：
///   · 只显示**距玩家最近**的那一个 showTopBar 目标（多首领也不会互相顶掉）
///   · 玩家距离 > maxDistance → 淡出；走近 → 淡入（0.2s）
///   · 目标死亡 → 淡出
///
/// 挂在一个常驻物体上（场景里挂一个即可）。换成 uGUI 时删掉本文件，逻辑侧零改动。
/// </summary>
public class BossBarUI : MonoBehaviour
{
    [Header("显示")]
    public bool showHud = true;
    [Tooltip("玩家距目标超过该距离就淡出")]
    public float maxDistance = 18f;
    [Tooltip("整体缩放（1 = 条宽 46% 屏宽）")]
    public float uiScale = 1f;

    [Header("阶段刻度")]
    [Tooltip("在这个血量比例处画一条竖线（0.6 = 战吼阈值）。<0 不画")]
    public float threshold01 = 0.6f;
    public Color thresholdColor = new Color(1f, 0.85f, 0.35f, 0.85f);

    [Header("配色")]
    public Color panelColor  = new Color(0f, 0f, 0f, 0.45f);
    public Color backColor   = new Color(0.13f, 0.07f, 0.07f, 0.95f);
    public Color delayColor  = new Color(0.95f, 0.80f, 0.76f, 0.9f);
    public Color fillColor   = new Color(0.80f, 0.22f, 0.19f, 1f);
    public Color textColor   = new Color(0.96f, 0.96f, 0.94f, 1f);

    private EnemyHealth _target;
    private Transform _player;
    private float _alpha;
    private float _delay01 = 1f;
    private float _delayHold;
    private GUIStyle _name, _num;

    void Start()
    {
        var p = GameObject.FindGameObjectWithTag("Player");
        if (p != null) _player = p.transform;
    }

    void Update()
    {
        if (!showHud) { _alpha = 0f; return; }

        // 每帧找最近的特殊目标（数量很少，直接遍历）
        _target = null;
        float best = float.MaxValue;
        Vector3 from = _player != null ? _player.position : Vector3.zero;

        var list = EnemyHealth.All;
        for (int i = 0; i < list.Count; i++)
        {
            var e = list[i];
            if (e == null || e.IsDead || !e.showTopBar) continue;
            float d = Vector3.Distance(from, e.transform.position);
            if (d > maxDistance) continue;
            if (d < best) { best = d; _target = e; }
        }

        float want = _target != null ? 1f : 0f;
        _alpha = Mathf.MoveTowards(_alpha, want, Time.unscaledDeltaTime / 0.2f);

        if (_target == null) { _delay01 = 1f; _delayHold = 0f; return; }

        // 延迟掉血条
        float hp01 = _target.Hp01;
        if (hp01 < _delay01)
        {
            _delayHold += Time.unscaledDeltaTime;
            if (_delayHold >= 0.5f)
                _delay01 = Mathf.MoveTowards(_delay01, hp01, 0.65f * Time.unscaledDeltaTime);
        }
        else
        {
            _delay01 = hp01;
            _delayHold = 0f;
        }
    }

    void OnGUI()
    {
        if (!showHud || _alpha <= 0.01f || _target == null) return;

        if (_name == null)
        {
            _name = new GUIStyle(GUI.skin.label) { fontSize = 14, alignment = TextAnchor.MiddleLeft };
            _num  = new GUIStyle(GUI.skin.label) { fontSize = 13, alignment = TextAnchor.MiddleRight };
        }

        float k = Mathf.Max(0.6f, uiScale);
        float barW = Mathf.Clamp(Screen.width * 0.46f, 320f, 900f) * k;
        float barH = 16f * k;
        float x = (Screen.width - barW) * 0.5f;
        float y = 40f * k;                       // 留出上方名称行
        float a = _alpha;

        // 名称 + 百分比
        _name.normal.textColor = Fade(textColor, a);
        _num.normal.textColor = Fade(textColor, a);
        GUI.Label(new Rect(x + 2f, y - 22f * k, barW * 0.6f, 20f * k), _target.displayName, _name);
        GUI.Label(new Rect(x + barW * 0.4f, y - 22f * k, barW * 0.6f - 2f, 20f * k),
                  Mathf.CeilToInt(_target.Hp01 * 100f) + "%", _num);

        // 底槽
        DrawRect(new Rect(x - 2f, y - 2f, barW + 4f, barH + 4f), Fade(panelColor, a));
        DrawRect(new Rect(x, y, barW, barH), Fade(backColor, a));

        // 延迟条 + 主条
        DrawRect(new Rect(x, y, barW * Mathf.Clamp01(_delay01), barH), Fade(delayColor, a));
        DrawRect(new Rect(x, y, barW * Mathf.Clamp01(_target.Hp01), barH), Fade(fillColor, a));

        // 阶段刻度
        if (threshold01 > 0f && threshold01 < 1f)
        {
            float tx = x + barW * threshold01;
            DrawRect(new Rect(tx, y - 3f * k, Mathf.Max(1f, 1.5f * k), barH + 6f * k), Fade(thresholdColor, a));
        }
    }

    private static Color Fade(Color c, float a)
    {
        return new Color(c.r, c.g, c.b, c.a * a);
    }

    private void DrawRect(Rect r, Color c)
    {
        Color old = GUI.color;
        GUI.color = c;
        GUI.DrawTexture(r, Texture2D.whiteTexture);
        GUI.color = old;
    }
}
