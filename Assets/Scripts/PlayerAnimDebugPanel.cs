using UnityEngine;

/// <summary>
/// 可视化动画调试面板。游戏运行时按 F2 显示/隐藏，点击按钮切换 Animator 参数。
/// 挂载到 Player 预制体根节点（需有 Animator 组件）。
/// </summary>
[RequireComponent(typeof(Animator))]
public class PlayerAnimDebugPanel : MonoBehaviour
{
    private Animator _anim;
    private GUIStyle _btnStyle;
    private bool _show = true;

    private void Awake()
    {
        _anim = GetComponent<Animator>();
    }

    private void Update()
    {
        if (Input.GetKeyDown(KeyCode.F2)) _show = !_show;
    }

    private void OnGUI()
    {
        if (!_show || _anim == null) return;

        if (_btnStyle == null)
        {
            _btnStyle = new GUIStyle(GUI.skin.button);
            _btnStyle.fontSize = 14;
            _btnStyle.fixedWidth = 120;
            _btnStyle.fixedHeight = 32;
        }

        GUILayout.BeginArea(new Rect(10, 10, 280, 500));
        GUILayout.Label("=== 动画调试面板 (F2 开关) ===", new GUIStyle(GUI.skin.label) { fontSize = 14, fontStyle = FontStyle.Bold });

        // ---- Bool 参数 ----
        GUILayout.Label("— 移动状态 —");
        DrawBoolToggle("IsMove", "移动中");
        DrawBoolToggle("IsRun", "跑步");

        GUILayout.Label("— 空中状态 —");
        DrawBoolToggle("IsJump", "跳跃中");

        GUILayout.Label("— 特殊动作 (点按) —");
        DrawTrigger("AttackLight", "轻攻击 J");
        DrawTrigger("AttackHeavy", "重攻击 K");
        DrawTrigger("HitTrigger", "受击 H");

        GUILayout.Label("— 冲刺 (自动复位) —");
        if (GUILayout.Button("冲刺 Shift (IsDash=true)", _btnStyle))
            _anim.SetBool("IsDash", true);

        GUILayout.Label("— 死亡 (不可逆) —");
        if (GUILayout.Button("死亡 L", _btnStyle))
        {
            _anim.SetBool("IsDeath", true);
            _anim.SetBool("IsMove", false);
            _anim.SetBool("IsJump", false);
        }

        // 当前状态显示
        GUILayout.Space(10);
        var clips = _anim.GetCurrentAnimatorClipInfo(0);
        string curClip = clips.Length > 0 ? clips[0].clip.name : "none";
        GUILayout.Label("当前动画: " + curClip, new GUIStyle(GUI.skin.label) { fontSize = 13, normal = { textColor = Color.green } });

        GUILayout.EndArea();
    }

    private void DrawBoolToggle(string paramName, string label)
    {
        bool val = _anim.GetBool(paramName);
        var col = val ? Color.green : Color.white;
        var style = new GUIStyle(GUI.skin.button) { fontSize = 13, fixedWidth = 120, fixedHeight = 28 };
        style.normal.textColor = col;
        style.hover.textColor = col;
        if (GUILayout.Button(label + (val ? " ✓" : ""), style))
        {
            _anim.SetBool(paramName, !val);
        }
    }

    private void DrawTrigger(string paramName, string label)
    {
        var style = new GUIStyle(GUI.skin.button) { fontSize = 13, fixedWidth = 120, fixedHeight = 28 };
        if (GUILayout.Button(label, style))
        {
            _anim.SetTrigger(paramName);
        }
    }
}
