using System.Text;
using UnityEngine;

/// <summary>
/// 敌人 AI 调试面板（IMGUI，按 F2 开关）。
///
/// 阶段一的验收需要"看得见 AI 在想什么"：每个怪当前在哪一步、想干什么、分数多少、
/// 有没有拿到群体令牌、韧性还剩多少。没有这个面板，调 AI 只能靠猜。
///
/// 挂在场景里任意一个常驻物体上即可（例如 Debug 节点）；不挂也不影响 AI 运行。
/// </summary>
public class EnemyAiDebugOverlay : MonoBehaviour
{
    [Header("显示")]
    public KeyCode toggleKey = KeyCode.F2;
    public bool visible = true;
    public int fontSize = 13;

    [Header("刷新")]
    public float refreshInterval = 0.3f;

    private EnemyAgentBase[] _agents = new EnemyAgentBase[0];
    private float _refreshTimer;
    private GUIStyle _style;
    private Texture2D _bg;

    private void Update()
    {
        if (Input.GetKeyDown(toggleKey)) visible = !visible;

        _refreshTimer -= Time.deltaTime;
        if (_refreshTimer <= 0f)
        {
            _refreshTimer = Mathf.Max(0.1f, refreshInterval);
#if UNITY_2023_1_OR_NEWER
            _agents = Object.FindObjectsByType<EnemyAgentBase>(FindObjectsSortMode.None);
#else
            _agents = Object.FindObjectsOfType<EnemyAgentBase>();
#endif
        }
    }

    private void OnGUI()
    {
        if (!visible) return;

        if (_style == null)
        {
            _style = new GUIStyle(GUI.skin.label);
            _style.fontSize = fontSize;
            _style.richText = true;
            _style.wordWrap = false;

            _bg = new Texture2D(1, 1);
            _bg.SetPixel(0, 0, new Color(0f, 0f, 0f, 0.72f));
            _bg.Apply();
        }

        var sb = new StringBuilder(512);
        sb.AppendLine("<b>敌人 AI</b>   [F2] 开关   群体令牌 " +
                      EnemyGroup.maxConcurrentAttackers + "   存活 " + EnemyGroup.AliveCount);

        int shown = 0;
        for (int i = 0; i < _agents.Length; i++)
        {
            EnemyAgentBase a = _agents[i];
            if (a == null || !a.IsAlive) continue;

            EnemyHealth hp = a.Health;
            EnemyPoise poise = a.GetComponent<EnemyPoise>();
            EnemyIntent it = a.LastIntent;
            bool committed = a.IsCommitted;

            sb.Append(a.name).Append("  ")
              .Append(committed ? "<color=#ffb02e>" + a.StateName + "</color>" : a.StateName)
              .Append("  HP ").Append(hp != null ? (hp.Hp01 * 100f).ToString("0") + "%" : "--");

            if (poise != null)
                sb.Append("  韧 ").Append((poise.Poise01 * 100f).ToString("0") + "%");

            sb.Append("  → <color=#5ad2ff>").Append(it.kind.ToString()).Append("</color>")
              .Append(" <color=#9fe870>").Append(it.score.ToString("0.00")).Append("</color>")
              .Append("  ").Append(it.reason)
              .Append("  <color=#c9c9c9>d=").Append(a.LastDx.ToString("0.0")).Append("</color>")
              .Append("  令牌 ").Append(EnemyGroup.HasToken(a) ? "有" : "无")
              .AppendLine();

            shown++;
            if (shown >= 8) break;
        }

        if (shown == 0) sb.AppendLine("（场景里没有活着的敌人）");

        Vector2 size = _style.CalcSize(new GUIContent(sb.ToString()));
        Rect box = new Rect(12f, 12f, Mathf.Min(Screen.width - 24f, size.x + 20f), size.y + 16f);
        GUI.DrawTexture(box, _bg);
        GUI.Label(new Rect(box.x + 10f, box.y + 8f, box.width - 20f, box.height - 16f), sb.ToString(), _style);
    }
}
