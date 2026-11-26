using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 「二段跳后不能斜下斩」只读复现探针（临时验收件，不改游戏逻辑）。
///
/// 命令行：Unity.exe -batchmode -projectPath "..." -executeMethod AirDoubleJumpRepro.RunFromCLI
/// 菜单：Tools / Air Attack / Double Jump Repro
///
/// 序列：DebugLaunch（模拟一段跳）→ DebugAirJump（真·二段跳）→ DebugStartAttack
///   → 起手 0.10s / 0.25s 两次采样，看 Animator 有没有真的停在 AirSlash_*。
/// 结果逐行写 Library/air_doublejump_repro.txt（本环境控制台日志读不出来，一律落盘）。
///
/// 进 Play 会域重载，静态字段全清，所以状态一律存 SessionState。
/// </summary>
[InitializeOnLoad]
public static class AirDoubleJumpRepro
{
    private const string ScenePath = "Assets/Scenes/World_Demo.unity";
    private const string OutPath = "Library/air_doublejump_repro.txt";
    private const string K_Armed = "AirRepro.Armed";
    private const string K_Phase = "AirRepro.Phase";
    private const string K_T0 = "AirRepro.T0";
    private const string K_Start = "AirRepro.Start";

    private static PlayerController s_pc;
    private static LightAttackCombo s_light;
    private static Animator s_anim;

    static AirDoubleJumpRepro()
    {
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    private static double Now { get { return EditorApplication.timeSinceStartup; } }
    private static bool Armed { get { return SessionState.GetBool(K_Armed, false); } set { SessionState.SetBool(K_Armed, value); } }
    private static int Phase { get { return SessionState.GetInt(K_Phase, 0); } set { SessionState.SetInt(K_Phase, value); } }
    private static float T0 { get { return SessionState.GetFloat(K_T0, 0f); } set { SessionState.SetFloat(K_T0, value); } }
    private static float Start { get { return SessionState.GetFloat(K_Start, 0f); } set { SessionState.SetFloat(K_Start, value); } }

    [MenuItem("Tools/Air Attack/Double Jump Repro")]
    public static void RunFromCLI()
    {
        try { File.WriteAllText(OutPath, ""); }
        catch (Exception e) { Debug.LogError("[AirRepro] 清空结果文件失败: " + e); }
        Armed = true;
        Phase = 0;
        T0 = 0f;
        Start = (float)Now;
        Log("RunFromCLI：armed");
        if (SceneManager.GetActiveScene().path != ScenePath)
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        EditorApplication.isPlaying = true;
    }

    private static void Log(string msg)
    {
        string line = string.Format("[{0:0.000}] {1}", (float)Now, msg);
        try { File.AppendAllText(OutPath, line + Environment.NewLine); }
        catch (Exception e) { Debug.LogError("[AirRepro] 写日志失败: " + e); }
        Debug.Log("[AirRepro] " + msg);
    }

    private static bool EnsureRefs()
    {
        if (s_pc == null) s_pc = UnityEngine.Object.FindObjectOfType<PlayerController>();
        if (s_pc == null) return false;
        if (s_light == null) s_light = s_pc.GetComponent<LightAttackCombo>();
        if (s_anim == null) s_anim = s_pc.GetComponent<Animator>();
        return s_light != null && s_anim != null;
    }

    private static void Tick()
    {
        if (!Armed || Phase < 0) return;
        if (Now - Start > 30.0) { Finish("TIMEOUT"); return; }
        if (!EditorApplication.isPlaying) return;
        if (!EnsureRefs()) return;

        int phase = Phase;
        if (phase == 0)
        {
            Log("主角就绪，等 1.2s 让场景稳定");
            T0 = (float)Now + 1.2f;
            Phase = 1;
            return;
        }
        if (Now < T0) return;

        switch (phase)
        {
            case 1:
                s_pc.DebugLaunch(16f);
                Log("DebugLaunch(16) 已发（模拟一段跳）");
                // 等 0.25s：CheckGrounded 真正离地后再按二段跳，否则 DebugAirJump 会被地面判定挡掉
                T0 = (float)Now + 0.25f;
                Phase = 2;
                break;

            case 2:
                Log("一段跳采样 " + SampleText());
                s_pc.DebugAirJump();
                Log("DebugAirJump() 已发（真·二段跳）");
                T0 = (float)Now + 0.10f;
                Phase = 3;
                break;

            case 3:
                Log("二段跳后采样 " + SampleText() + " airSlot=" + s_light.DebugAirSlotAvailable());
                bool started = s_light.DebugStartAttack();
                Log("二段跳后 DebugStartAttack -> " + started + "（IsAirStep=" + s_light.IsAirStep + "）");
                SessionState.SetInt("AirRepro.Frames", 0);
                Phase = 4;
                break;

            case 4:
                int n = SessionState.GetInt("AirRepro.Frames", 0) + 1;
                SessionState.SetInt("AirRepro.Frames", n);
                Log("  f" + n.ToString("00") + " " + SampleText());
                if (n >= 14) { Phase = 5; T0 = (float)Now + 0.15f; }
                break;

            case 5:
                Log("起手后 0.3s " + SampleText());
                bool inSlash = IsState("AirSlash_Right") || IsState("AirSlash_Left")
                            || IsState("AirSlash2_Right") || IsState("AirSlash2_Left");
                Finish(inSlash && s_light.IsAttacking
                    ? "REPRO-NEGATIVE — 二段跳后斜下斩正常（当前代码没有复现问题）"
                    : "REPRO-POSITIVE — 二段跳后斜下斩失效（起手被抢 / 次数锁未刷新）");
                break;
        }
    }

    private static bool IsState(string name)
    {
        return s_anim.GetCurrentAnimatorStateInfo(0).IsName(name);
    }

    private static string SampleText()
    {
        var st = s_anim.GetCurrentAnimatorStateInfo(0);
        var clips = s_anim.GetCurrentAnimatorClipInfo(0);
        string clip = clips != null && clips.Length > 0 && clips[0].clip != null ? clips[0].clip.name : "no-clip";
        var rb = s_pc.GetComponent<Rigidbody2D>();
        return string.Format("state={0} speed={1:0.00} norm={2:0.000} vy={3} grounded={4} attacking={5} airUsed={6}",
            clip, s_anim.speed, st.normalizedTime, rb == null ? "n/a" : rb.velocity.y.ToString("0.00"),
            s_pc.IsGrounded, s_light.IsAttacking, s_light.AirAttackUsed);
    }

    private static void Finish(string verdict)
    {
        Log(verdict);
        Log("VERDICT: " + verdict);
        Armed = false;
        Phase = -1;
        if (Application.isBatchMode) EditorApplication.Exit(0);
    }
}
