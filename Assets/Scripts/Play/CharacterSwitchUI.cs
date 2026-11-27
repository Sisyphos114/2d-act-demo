using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

/// <summary>
/// 角色切换面板（uGUI）：把名单按 1、2、3… 竖向列在屏幕左侧，点一下就把操控权与镜头切过去。
///
/// 为什么用 uGUI 而不是 OnGUI：
///   这是**玩家在游戏里点的 UI**，不是调试浮层。项目里 PlayerHudUI 用 OnGUI 是过渡方案
///   （注释写着「场景里目前 0 个 Canvas，正式 UI 要等美术」），角色选择这种要长期留着的
///   交互面板按 uGUI 做，后面换美术资源只需要换 Sprite，不用重写逻辑。
///
/// 面板完全由代码在运行时搭出来，不依赖场景里预先摆好的 Canvas：
///   角色数量是运行时从 CharacterRoster 拿的，预先摆死反而要对齐两套数据。
///
/// 字体：优先用系统中文字体（微软雅黑 / 黑体），没有才退回内置 LegacyRuntime，
///      否则 uGUI 的默认字体没有中文字形，UI 上会全是方框。
/// </summary>
[DisallowMultipleComponent]
public class CharacterSwitchUI : MonoBehaviour
{
    [Header("布局")]
    [Tooltip("面板相对屏幕左上角的偏移")]
    public Vector2 screenOffset = new Vector2(18f, -136f);
    [Tooltip("最多显示多少行（超出后可以滚动，一般 16 个角色都放得下）")]
    public int maxRows = 20;

    // 尺寸用常量而不是序列化字段：面板是纯功能 UI，不需要在 Inspector 里调，
    // 而序列化字段会被场景里的旧值覆盖（改了代码默认值却不生效）。
    private const float PanelWidth = 220f;
    private const float RowHeight = 36f;
    private const int FontSize = 18;

    [Header("配色")]
    private static readonly Color ColPanel   = new Color(0.03f, 0.04f, 0.06f, 0.88f);
    private static readonly Color ColRow     = new Color(1f, 1f, 1f, 0.10f);
    private static readonly Color ColRowHover= new Color(1f, 1f, 1f, 0.16f);
    private static readonly Color ColRowOn   = new Color(0.96f, 0.74f, 0.26f, 0.95f);
    private static readonly Color ColText    = new Color(0.92f, 0.93f, 0.90f, 1f);
    private static readonly Color ColTextOn  = new Color(0.12f, 0.09f, 0.03f, 1f);
    private static readonly Color ColHint    = new Color(0.72f, 0.74f, 0.72f, 1f);

    private CharacterRoster _roster;
    private Canvas _canvas;
    private RectTransform _panel;
    private Font _font;
    private readonly List<Image> _rowBg = new List<Image>();
    private readonly List<Text> _rowLabel = new List<Text>();
    private Text _title;
    private bool _built;

    private void Start()
    {
        _roster = CharacterRoster.Instance != null ? CharacterRoster.Instance : FindObjectOfType<CharacterRoster>();
        if (_roster == null)
        {
            Debug.LogWarning("[CharacterSwitchUI] 场景里没有 CharacterRoster，角色面板不会出现");
            return;
        }

        EnsureEventSystem();
        Build();
        Refresh(_roster.CurrentIndex);
        _roster.OnChanged += Refresh;
    }

    private void OnDestroy()
    {
        if (_roster != null) _roster.OnChanged -= Refresh;
    }

    // ============================================================
    // 构建
    // ============================================================
    private void Build()
    {
        if (_built) return;
        _built = true;
        _font = MakeFont();

        // ---- Canvas ----
        var canvasGo = new GameObject("CharacterSwitchCanvas", typeof(RectTransform));
        canvasGo.transform.SetParent(transform, false);
        _canvas = canvasGo.AddComponent<Canvas>();
        _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        _canvas.sortingOrder = 50;

        var scaler = canvasGo.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920f, 1080f);
        scaler.matchWidthOrHeight = 0.5f;

        canvasGo.AddComponent<GraphicRaycaster>();

        // ---- 面板底板 ----
        var panelGo = new GameObject("Panel", typeof(RectTransform), typeof(Image));
        panelGo.transform.SetParent(canvasGo.transform, false);
        _panel = panelGo.GetComponent<RectTransform>();
        _panel.anchorMin = new Vector2(0f, 1f);
        _panel.anchorMax = new Vector2(0f, 1f);
        _panel.pivot = new Vector2(0f, 1f);
        _panel.anchoredPosition = screenOffset;

        int n = Mathf.Min(_roster.Count, maxRows);
        float titleH = 30f;
        float hintH = 24f;
        _panel.sizeDelta = new Vector2(PanelWidth, titleH + n * RowHeight + hintH + 12f);
        panelGo.GetComponent<Image>().color = ColPanel;

        // ---- 标题 ----
        _title = MakeText(_panel, "选择角色", 15, ColHint);
        var trt = _title.rectTransform;
        trt.anchorMin = new Vector2(0f, 1f);
        trt.anchorMax = new Vector2(1f, 1f);
        trt.pivot = new Vector2(0f, 1f);
        trt.offsetMin = new Vector2(12f, trt.offsetMin.y);
        trt.offsetMax = new Vector2(-12f, trt.offsetMax.y);
        trt.anchoredPosition = new Vector2(0f, -8f);
        trt.sizeDelta = new Vector2(trt.sizeDelta.x, 22f);
        _title.alignment = TextAnchor.MiddleLeft;

        // ---- 行 ----
        for (int i = 0; i < n; i++)
        {
            var ch = _roster.characters[i];
            string label = (i + 1) + "   " + (ch != null ? ch.Name : "(空)");
            CreateRow(i, label, titleH + 4f);
        }

        // ---- 底部提示 ----
        var hint = MakeText(_panel, "点击切换 · 数字键 1-9 · Tab 循环", 13, ColHint);
        var hrt = hint.rectTransform;
        hrt.anchorMin = new Vector2(0f, 0f);
        hrt.anchorMax = new Vector2(1f, 0f);
        hrt.pivot = new Vector2(0f, 0f);
        hrt.offsetMin = new Vector2(12f, 6f);
        hrt.offsetMax = new Vector2(-12f, 6f);
        hrt.sizeDelta = new Vector2(hrt.sizeDelta.x, 18f);
        hint.alignment = TextAnchor.MiddleLeft;
    }

    private void CreateRow(int index, string label, float topOffset)
    {
        var rowGo = new GameObject("Row" + index, typeof(RectTransform), typeof(Image), typeof(Button));
        rowGo.transform.SetParent(_panel, false);

        var rt = rowGo.GetComponent<RectTransform>();
        rt.anchorMin = new Vector2(0f, 1f);
        rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.offsetMin = new Vector2(8f, rt.offsetMin.y);
        rt.offsetMax = new Vector2(-8f, rt.offsetMax.y);
        rt.anchoredPosition = new Vector2(0f, -topOffset - index * RowHeight);
        rt.sizeDelta = new Vector2(rt.sizeDelta.x, RowHeight - 4f);

        var img = rowGo.GetComponent<Image>();
        img.color = ColRow;

        var btn = rowGo.GetComponent<Button>();
        btn.targetGraphic = img;
        btn.transition = Selectable.Transition.ColorTint;
        var colors = btn.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = new Color(1.25f, 1.25f, 1.25f, 1f);
        colors.pressedColor = new Color(0.85f, 0.85f, 0.85f, 1f);
        colors.fadeDuration = 0.06f;
        btn.colors = colors;

        int captured = index;   // 闭包必须捕获副本
        btn.onClick.AddListener(() => { if (_roster != null) _roster.SwitchTo(captured); });

        var text = MakeText(rt, label, FontSize, ColText);
        var trt = text.rectTransform;
        trt.anchorMin = Vector2.zero;
        trt.anchorMax = Vector2.one;
        trt.offsetMin = new Vector2(12f, 0f);
        trt.offsetMax = new Vector2(-8f, 0f);
        text.alignment = TextAnchor.MiddleLeft;

        _rowBg.Add(img);
        _rowLabel.Add(text);
    }

    private Text MakeText(Transform parent, string content, int size, Color color)
    {
        var go = new GameObject("Text", typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        var t = go.GetComponent<Text>();
        t.font = _font;
        t.fontSize = size;
        t.color = color;
        t.text = content;
        t.alignment = TextAnchor.MiddleLeft;
        t.horizontalOverflow = HorizontalWrapMode.Overflow;
        t.verticalOverflow = VerticalWrapMode.Overflow;
        t.raycastTarget = false;
        return t;
    }

    private void Refresh(int current)
    {
        for (int i = 0; i < _rowBg.Count; i++)
        {
            bool on = i == current;
            if (_rowBg[i] != null) _rowBg[i].color = on ? ColRowOn : ColRow;
            if (_rowLabel.Count > i && _rowLabel[i] != null)
                _rowLabel[i].color = on ? ColTextOn : ColText;
        }
    }

    // ============================================================
    // 依赖
    // ============================================================
    /// <summary>按钮点击需要 EventSystem，场景里没有就建一个</summary>
    private static void EnsureEventSystem()
    {
        if (FindObjectOfType<EventSystem>() != null) return;
        var go = new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
        DontDestroyOnLoad(go);
    }

    /// <summary>中文字体：系统字体优先，退回内置</summary>
    private static Font MakeFont()
    {
        Font f = Font.CreateDynamicFontFromOSFont(
            new string[] { "Microsoft YaHei", "微软雅黑", "SimHei", "黑体", "Noto Sans CJK SC", "Arial" }, 18);
        if (f != null) return f;
        return Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
    }
}
