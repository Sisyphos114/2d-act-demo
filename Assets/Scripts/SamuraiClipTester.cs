using UnityEngine;

/// <summary>
/// 武士动作调试器（临时件，只挂在场景实例上，不进 prefab）。
///
/// 为什么需要：SeedanceLocomotion 是按 6 秒一轮的巡逻演示，要看完 9 条 clip 得等两分钟，
/// 而且不能定点重看某一条。验收动作（前摇够不够、后摇切得干不干净、连招衔接顺不顺）
/// 必须能反复单条回放，所以单独给一个只影响本地 Play 的按键壳。
///
/// 按键（刻意避开 CombatSimDebug 已占用的 1~5）：
///   6  上一条        7  下一条       8  重播当前
///   9  播下一组连招（ParryGuard+ParryCounter → LightB+LightC → Heavy → Jump）
///   0  退出调试、恢复巡逻
///
/// 接管方式：数字键单条播放时把 SeedanceLocomotion 关掉，避免它每帧把 clip 抢回 Walk/Run；
/// 连招键恢复它并把序列交给 SeedanceLocomotion.PlayCombo()，所以测到的时序就是实机时序。
///
/// 正式战斗系统接入后：删掉这个脚本与场景里的实例即可，prefab 不受影响。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(SeedanceActor))]
public class SamuraiClipTester : MonoBehaviour
{
    [Header("按键（避开 CombatSimDebug 的 1~5）")]
    public KeyCode prevKey = KeyCode.Alpha6;
    public KeyCode nextKey = KeyCode.Alpha7;
    public KeyCode replayKey = KeyCode.Alpha8;
    public KeyCode comboKey = KeyCode.Alpha9;
    public KeyCode resumeKey = KeyCode.Alpha0;

    [Header("显示")]
    public bool showHud = true;

    [Header("新三条自动轮播（2026-11-12）")]
    [Tooltip("一进 Play 就循环演示 Hurt / Tsuki / Death，按 0 恢复原来的巡逻连招演示。\n" +
             "⚠️ 2026-11-12 武士完整 AI 接入后默认关闭：轮播会禁用 Locomotion 并锁死 clip，AI 出不了招。要看单条 clip 用 6/7/8")]
    public bool autoDemoNew = false;
    public string[] demoClips = { "Hurt", "Tsuki", "Death" };
    [Tooltip("每条播完后多留的定格时间，方便看清 Death 的单膝跪地")]
    public float holdAfter = 0.45f;

    private SeedanceActor _actor;
    private SeedanceLocomotion _loco;
    private SeedanceBrain _brain;
    private int _index = -1;
    private bool _manual;
    private int _comboIndex;
    private bool _auto;
    private int _autoIndex;
    private float _autoT;
    private GUIStyle _label, _title;

    private void Awake()
    {
        _actor = GetComponent<SeedanceActor>();
        _loco = GetComponent<SeedanceLocomotion>();
        _brain = GetComponent<SeedanceBrain>();
    }

    private void Start()
    {
        if (autoDemoNew && demoClips != null && demoClips.Length > 0)
        {
            _auto = true;
            _autoIndex = 0;
            if (_loco != null) _loco.enabled = false;
            PlayAuto();
        }
    }

    private void Update()
    {
        if (_actor == null) return;
        // 任何手动按键都打断自动轮播，交回 6/7/8/9 的老逻辑
        if (Input.GetKeyDown(prevKey)) { StopAuto(); Step(-1); }
        if (Input.GetKeyDown(nextKey)) { StopAuto(); Step(1); }
        if (Input.GetKeyDown(replayKey))
        {
            StopAuto();
            if (_manual) PlayIndex(_index);
            else Step(0);
        }
        if (Input.GetKeyDown(comboKey)) { StopAuto(); PlayNextCombo(); }
        if (Input.GetKeyDown(resumeKey)) { StopAuto(); ResumePatrol(); }
        if (_auto) TickAuto(Time.deltaTime);
    }

    private void StopAuto() { _auto = false; }

    private void PlayAuto()
    {
        if (_actor == null || demoClips == null || demoClips.Length == 0) return;
        string name = demoClips[((_autoIndex % demoClips.Length) + demoClips.Length) % demoClips.Length];
        if (!_actor.HasClip(name)) { _auto = false; return; }
        // 关掉 Locomotion 与完整 AI，否则它们会抢回 clip / 写速度
        if (_loco != null) _loco.enabled = false;
        if (_brain != null && _brain.FullAI) _brain.enabled = false;
        _actor.Play(name, true);
        _autoT = 0f;
    }

    private void TickAuto(float dt)
    {
        string name = demoClips[((_autoIndex % demoClips.Length) + demoClips.Length) % demoClips.Length];
        _autoT += dt;
        float dur = _actor.DurationOf(name);
        if (dur <= 0f) { _auto = false; return; }
        if (_autoT >= dur + Mathf.Max(0f, holdAfter))
        {
            _autoIndex = (_autoIndex + 1) % demoClips.Length;
            PlayAuto();
        }
    }

    private void Step(int delta)
    {
        if (_actor.clips == null || _actor.clips.Length == 0) return;
        int n = _actor.clips.Length;
        _index = _index < 0 ? 0 : ((_index + delta) % n + n) % n;
        PlayIndex(_index);
    }

    private void PlayIndex(int i)
    {
        if (_actor.clips == null || i < 0 || i >= _actor.clips.Length) return;
        SeedanceActor.Clip c = _actor.clips[i];
        if (c == null || string.IsNullOrEmpty(c.name)) return;
        TakeOver();
        _actor.Play(c.name, true);
    }

    private void PlayNextCombo()
    {
        if (_loco == null) return;
        _manual = false;
        // 完整 AI 期间先停 Brain，否则它的 ApplyPose 会把连招片段抢成 Idle / 攻击
        if (_brain != null && _brain.FullAI) _brain.enabled = false;
        _loco.enabled = true;                 // 连招时序由 Locomotion 的 LateUpdate 推进
        if (!_loco.PlayCombo(_comboIndex)) { _comboIndex = 0; return; }
        _comboIndex++;
    }

    /// <summary>让 Locomotion 与完整 AI 都停手，clip 才不会被抢回 Walk/Run/攻击。</summary>
    private void TakeOver()
    {
        _manual = true;
        if (_loco != null) _loco.enabled = false;
        if (_brain != null && _brain.FullAI) _brain.enabled = false;
        Rigidbody2D rb = GetComponent<Rigidbody2D>();
        if (rb != null) rb.velocity = new Vector2(0f, rb.velocity.y);
    }

    private void ResumePatrol()
    {
        _manual = false;
        _index = -1;
        // 完整 AI 已接管：0 键交回 AI，不再启用骨架期的 Locomotion 巡逻演示。
        // 只挂场景实例，prefab 不受影响。
        if (_brain != null && _brain.FullAI)
        {
            _brain.enabled = true;
            if (_loco != null) _loco.enabled = false;
        }
        else if (_loco != null) _loco.enabled = true;
        if (_actor != null) _actor.Play(_actor.idleClip, true);
    }

    private SeedanceActor.Clip FindClip(string name)
    {
        if (_actor == null || _actor.clips == null) return null;
        for (int i = 0; i < _actor.clips.Length; i++)
        {
            SeedanceActor.Clip c = _actor.clips[i];
            if (c != null && c.name == name) return c;
        }
        return null;
    }

    private void OnGUI()
    {
        if (!showHud || _actor == null) return;
        if (_label == null)
        {
            _label = new GUIStyle(GUI.skin.label) { fontSize = 13, richText = true };
            _title = new GUIStyle(GUI.skin.label) { fontSize = 14, fontStyle = FontStyle.Bold, richText = true };
        }

        const float w = 330f, h = 166f;
        GUILayout.BeginArea(new Rect(Screen.width - w - 10f, Screen.height - h - 10f, w, h), GUI.skin.box);
        GUILayout.Label("=== 武士动作调试 (6~0) ===", _title);

        int total = _actor.clips != null ? _actor.clips.Length : 0;
        if (_auto)
        {
            string name = demoClips[((_autoIndex % demoClips.Length) + demoClips.Length) % demoClips.Length];
            float dur = _actor.DurationOf(name);
            SeedanceActor.Clip c = FindClip(name);
            int n = (c != null && c.frames != null) ? c.frames.Length : 0;
            GUILayout.Label(string.Format("[新三条轮播 {0}/{1}] <b>{2}</b>  {3}帧  {4:0.00}s  {5:0.0}fps",
                _autoIndex + 1, demoClips.Length, name, n, dur, dur > 0f ? n / dur : 0f), _label);
        }
        else if (_manual && _index >= 0 && _index < total)
        {
            SeedanceActor.Clip c = _actor.clips[_index];
            float dur = c.frames != null ? c.frames.Length / Mathf.Max(0.01f, c.fps) : 0f;
            GUILayout.Label(string.Format("[{0}/{1}] <b>{2}</b>  {3}帧  {4:0.00}s  {5}",
                _index + 1, total, c.name,
                c.frames != null ? c.frames.Length : 0, dur,
                c.loop ? "循环" : "一次性"), _label);
        }
        else if (_brain != null && _brain.FullAI && _brain.CombatEngaged)
        {
            // 2026-11-12 完整 AI 接入：索敌/出招时 HUD 要显示真实状态，别再写「巡逻中」
            GUILayout.Label("AI 战斗中 · <b>" + _brain.StateName + "</b>  clip=<b>"
                + _actor.CurrentClip + "</b>", _label);
        }
        else
        {
            GUILayout.Label("巡逻中（自动演示连招）  clip=<b>" + _actor.CurrentClip + "</b>", _label);
        }

        if (_auto) GUILayout.Label("自动轮播中 · 按 0 恢复巡逻", _label);
        GUILayout.Label("6 上一条   7 下一条   8 重播", _label);
        GUILayout.Label("9 下一组连招   0 恢复巡逻", _label);
        GUILayout.EndArea();
    }
}
