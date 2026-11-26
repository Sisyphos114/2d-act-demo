using UnityEngine;

/// <summary>
/// 主角 HUD：生命条 + 耐力条（OnGUI 快速版）。
/// 策划依据：Docs/玩家生命值与耐力系统策划案.md 第 5.2 节。
///
/// 为什么先用 OnGUI：场景里目前 0 个 Canvas，正式 UI 要等美术出条框/图标。
/// 这里只负责"数值看得见、能验收手感"，**纯读不写**，之后换 uGUI 时删掉本文件即可。
///
/// 显示规则：
///   生命条  主条即时跟随；**延迟白条** 0.35s 后缓降，看清这一下掉了多少
///   耐力条  ≥60% 绿 / 30~60% 黄 / <30% 红；回复延迟期压暗；力竭闪烁
///   被拒反馈  耐力不足时整条闪一下红
///   死亡    全屏压暗 + 居中提示
/// </summary>
public class PlayerHudUI : MonoBehaviour
{
    [Header("显示")]
    public bool showHud = true;
    [Tooltip("整体缩放（1 = 条宽 260px，1080p 下约占屏宽 14%）")]
    public float uiScale = 1f;

    private PlayerStatusSim _status;
    private PlayerStamina _stamina;
    private GUIStyle _label, _num, _center;

    private float _hpDelayed = -1f;
    private float _hpHoldTimer;
    private float _deniedFlash;

    // 布局基准（像素，未缩放）
    private const float BarW = 260f, BarH = 14f, RowGap = 6f, PadX = 26f, PadY = 12f;

    private static readonly Color ColPanel   = new Color(0f, 0f, 0f, 0.55f);
    private static readonly Color ColBorder  = new Color(1f, 1f, 1f, 0.10f);
    private static readonly Color ColHpBack  = new Color(0.13f, 0.07f, 0.07f, 0.95f);
    private static readonly Color ColHpDelay = new Color(0.95f, 0.80f, 0.76f, 0.95f);
    private static readonly Color ColHp      = new Color(0.80f, 0.22f, 0.19f, 1f);
    private static readonly Color ColStaBack = new Color(0.09f, 0.13f, 0.07f, 0.95f);
    private static readonly Color ColStaHigh = new Color(0.40f, 0.74f, 0.27f, 1f);
    private static readonly Color ColStaMid  = new Color(0.90f, 0.70f, 0.22f, 1f);
    private static readonly Color ColStaLow  = new Color(0.83f, 0.28f, 0.22f, 1f);
    private static readonly Color ColText    = new Color(0.96f, 0.96f, 0.94f, 1f);
    private static readonly Color ColTextDim = new Color(0.75f, 0.76f, 0.74f, 1f);
    private static readonly Color ColDebuffBack = new Color(0.20f, 0.14f, 0.30f, 0.92f);
    private static readonly Color ColDebuffEdge = new Color(0.66f, 0.55f, 0.95f, 0.55f);
    private static readonly Color ColDebuffText = new Color(0.83f, 0.77f, 1.00f, 1f);

    void Start()
    {
        _status = GetComponent<PlayerStatusSim>();
        _stamina = GetComponent<PlayerStamina>();
        if (_status != null) _hpDelayed = _status.hp;
        if (_stamina != null) _stamina.OnDenied += HandleDenied;
    }

    void OnDestroy()
    {
        if (_stamina != null) _stamina.OnDenied -= HandleDenied;
    }

    private void HandleDenied() { _deniedFlash = 0.30f; }

    // 三个样式**各自独立**初始化：热重载后可能只丢其中一两个，不能只判断 _label
    private void EnsureStyles()
    {
        if (_label == null) _label = MakeStyle(12, TextAnchor.MiddleLeft);
        if (_num == null) _num = MakeStyle(12, TextAnchor.MiddleRight);
        if (_center == null)
        {
            _center = MakeStyle(22, TextAnchor.MiddleCenter);
            _center.normal.textColor = new Color(0.92f, 0.88f, 0.82f, 1f);
        }
    }

    private static GUIStyle MakeStyle(int fontSize, TextAnchor anchor)
    {
        GUIStyle st = GUI.skin != null ? new GUIStyle(GUI.skin.label) : new GUIStyle();
        st.fontSize = fontSize;
        st.alignment = anchor;
        return st;
    }

    void Update()
    {
        if (_deniedFlash > 0f) _deniedFlash -= Time.unscaledDeltaTime;
        if (_status == null) return;

        // 延迟白条：掉血后停 0.35s 再缓降；回血立即跟上
        if (_hpDelayed < 0f) { _hpDelayed = _status.hp; return; }

        if (_status.hp < _hpDelayed)
        {
            _hpHoldTimer += Time.unscaledDeltaTime;
            if (_hpHoldTimer >= 0.35f)
                _hpDelayed = Mathf.MoveTowards(_hpDelayed, _status.hp, _status.maxHp * 0.9f * Time.unscaledDeltaTime);
        }
        else
        {
            _hpDelayed = _status.hp;
            _hpHoldTimer = 0f;
        }
    }

    void OnGUI()
    {
        if (!showHud || _status == null) return;
        EnsureStyles();

        float k = Mathf.Max(0.5f, uiScale);
        float barW = BarW * k, barH = BarH * k;
        float x = PadX * k, y = PadY * k;
        float labelH = 15f * k;
        float panelW = barW + 20f * k;
        float panelH = (labelH + barH + RowGap * 2f) * 2f + 14f * k;

        // ---------- 面板 ----------
        DrawRect(new Rect(x - 10f * k, y - 8f * k, panelW, panelH), ColPanel);
        DrawOutline(new Rect(x - 10f * k, y - 8f * k, panelW, panelH), ColBorder);

        // ---------- 生命 ----------
        DrawText(new Rect(x, y, barW - 70f * k, labelH), "生命", ColText);
        DrawText(new Rect(x + barW - 70f * k, y, 70f * k, labelH),
                 Mathf.CeilToInt(_status.hp) + " / " + Mathf.RoundToInt(_status.maxHp), ColTextDim, true);

        Rect hpRect = new Rect(x, y + labelH, barW, barH);
        DrawRect(hpRect, ColHpBack);
        if (_hpDelayed > 0f)
            DrawRect(new Rect(hpRect.x, hpRect.y, barW * Mathf.Clamp01(_hpDelayed / _status.maxHp), barH), ColHpDelay);

        float hp01 = Mathf.Clamp01(_status.hp / _status.maxHp);
        Color hpCol = ColHp;
        if (hp01 < 0.3f)
        {
            float blink = 0.6f + 0.4f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 6f));
            hpCol = new Color(ColHp.r, ColHp.g * blink, ColHp.b * blink, 1f);
        }
        if (hp01 > 0f) DrawRect(new Rect(hpRect.x, hpRect.y, barW * hp01, barH), hpCol);

        // ---------- 耐力 ----------
        float y2 = y + labelH + barH + RowGap * 2f;
        DrawText(new Rect(x, y2, barW - 70f * k, labelH), "耐力", ColText);

        float sta01 = 1f;
        bool exhausted = false, locked = false;
        if (_stamina != null)
        {
            sta01 = _stamina.Current01;
            exhausted = _stamina.IsExhausted;
            locked = _stamina.IsLocked;
        }

        Color staCol = sta01 >= 0.6f ? ColStaHigh : (sta01 >= 0.3f ? ColStaMid : ColStaLow);
        if (exhausted)
        {
            float blink = 0.40f + 0.60f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 9f));
            staCol = new Color(ColStaLow.r, ColStaLow.g, ColStaLow.b, blink);
        }
        else if (locked)
        {
            staCol = new Color(staCol.r * 0.5f, staCol.g * 0.5f, staCol.b * 0.5f, 1f);   // 回复延迟期压暗
        }

        DrawText(new Rect(x + barW - 70f * k, y2, 70f * k, labelH),
                 _stamina == null ? "--" : Mathf.CeilToInt(_stamina.current).ToString() + " / " + Mathf.RoundToInt(_stamina.max),
                 ColTextDim, true);

        Rect staRect = new Rect(x, y2 + labelH, barW, barH);
        DrawRect(staRect, ColStaBack);
        if (sta01 > 0f) DrawRect(new Rect(staRect.x, staRect.y, barW * sta01, barH), staCol);
        if (_deniedFlash > 0f)
            DrawRect(staRect, new Color(1f, 0.38f, 0.32f, 0.35f * (_deniedFlash / 0.30f)));

        // ---------- 力竭提示 ----------
        if (exhausted)
            DrawText(new Rect(x + barW + 8f * k, y2, 60f * k, labelH), "力竭", ColStaLow);

        // ---------- 减益：悲伤（企鹅哭泣）----------
        if (_status.HasAttackDebuff)
        {
            float cy = y + panelH - 2f * k;
            float cw = barW + 20f * k, ch = 20f * k;
            DrawRect(new Rect(x - 10f * k, cy, cw, ch), ColDebuffBack);
            DrawOutline(new Rect(x - 10f * k, cy, cw, ch), ColDebuffEdge);
            string txt = "悲伤 · 攻击力 -" + Mathf.RoundToInt((1f - _status.AttackDebuffMul) * 100f) + "%"
                         + "   " + _status.AttackDebuffLeft.ToString("0.0") + "s";
            DrawText(new Rect(x, cy + 2f * k, cw - 20f * k, ch - 4f * k), txt, ColDebuffText);
        }

        // ---------- 死亡遮罩 ----------
        if (_status.IsDead)
        {
            DrawRect(new Rect(0f, 0f, Screen.width, Screen.height), new Color(0f, 0f, 0f, 0.55f));
            _center.normal.textColor = new Color(0.88f, 0.84f, 0.78f, 0.95f);
            GUI.Label(new Rect(0f, Screen.height * 0.5f - 24f, Screen.width, 48f), "力尽 · 重生中…", _center);
        }
    }

    private void DrawRect(Rect r, Color c)
    {
        Color old = GUI.color;
        GUI.color = c;
        GUI.DrawTexture(r, Texture2D.whiteTexture);
        GUI.color = old;
    }

    private void DrawOutline(Rect r, Color c)
    {
        DrawRect(new Rect(r.x, r.y, r.width, 1f), c);
        DrawRect(new Rect(r.x, r.yMax - 1f, r.width, 1f), c);
        DrawRect(new Rect(r.x, r.y, 1f, r.height), c);
        DrawRect(new Rect(r.xMax - 1f, r.y, 1f, r.height), c);
    }

    private void DrawText(Rect r, string text, Color c, bool right = false)
    {
        EnsureStyles();
        GUIStyle st = right ? _num : _label;
        Color old = st.normal.textColor;
        // 先画一层黑字做描边，浅色背景上也能看清
        st.normal.textColor = new Color(0f, 0f, 0f, 0.75f);
        GUI.Label(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), text, st);
        st.normal.textColor = c;
        GUI.Label(r, text, st);
        st.normal.textColor = old;
    }
}
