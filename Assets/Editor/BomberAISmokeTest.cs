using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 投弹手 B 阶段实机验收（2026-11-14）。
/// 菜单：Tools/投弹手/B 阶段实机验收       结果落 Library/bomber_ai_smoke.txt
///
/// 验的是「玩法链路」而不是 clip：
///   ① 素材引用齐（4 弹药 sprite / 4 张四色光 / 核弹语音）
///   ② 状态机跑完一整轮 IdleHover→Draw→Reveal→Throw→Recover→Descend→Rest，投满 3 发
///   ③ 飞行期受伤 ×0.5、Rest 全额 ×1.0（用户 11-14 拍板口径）
///   ④ 强制 roll 核弹 → 金光/警示圈 → 爆炸 → ForceCrash → Crash/Dead
///
/// 沿用项目既定验收口径：状态存 SessionState（Play 域重载会清静态字段）、
/// 用 EditorApplication.timeSinceStartup 计时（Play 下 update 可达 300+fps，帧数≠秒）、
/// Tick 必加 try/catch（EditorApplication.update 里抛异常会每帧刷屏拖死主线程）、
/// 日志写 Library/*.txt（本环境 read_console 取不到 Play 期日志）。
///
/// 验收期临时把所有 IDamageable 血量抬到 100000、奶蛙 aggroRadius=0、缩短各阶段时长，
/// 避免 5u 核弹 AOE 把场景打空；这些改动只在运行时，退出 Play 不写回磁盘。
/// </summary>
[InitializeOnLoad]
public static class BomberAISmokeTest
{
    const string ScenePath = "Assets/Scenes/World_Demo.unity";
    const string OutPath = "Library/bomber_ai_smoke.txt";

    const string K_Armed = "BomberAI.Armed";
    const string K_Phase = "BomberAI.Phase";
    const string K_Start = "BomberAI.Start";
    const string K_T0 = "BomberAI.T0";
    const string K_Mask = "BomberAI.Mask";
    const string K_FlyMul = "BomberAI.FlyMul";
    const string K_RestMul = "BomberAI.RestMul";
    const string K_Warn = "BomberAI.Warning";
    const string K_Crash = "BomberAI.Crash";
    const string K_Errors = "BomberAI.Errors";

    private static BomberAI s_ai;
    private static EnemyHealth s_hp;

    static BomberAISmokeTest()
    {
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
        Application.logMessageReceived -= OnLog;
        Application.logMessageReceived += OnLog;
    }

    private static double Now { get { return EditorApplication.timeSinceStartup; } }
    private static bool Armed { get { return SessionState.GetBool(K_Armed, false); } set { SessionState.SetBool(K_Armed, value); } }
    private static int Phase { get { return SessionState.GetInt(K_Phase, 0); } set { SessionState.SetInt(K_Phase, value); } }
    private static float Start { get { return SessionState.GetFloat(K_Start, 0f); } set { SessionState.SetFloat(K_Start, value); } }
    private static float T0 { get { return SessionState.GetFloat(K_T0, 0f); } set { SessionState.SetFloat(K_T0, value); } }
    private static int Mask { get { return SessionState.GetInt(K_Mask, 0); } set { SessionState.SetInt(K_Mask, value); } }
    private static float FlyMul { get { return SessionState.GetFloat(K_FlyMul, -1f); } set { SessionState.SetFloat(K_FlyMul, value); } }
    private static float RestMul { get { return SessionState.GetFloat(K_RestMul, -1f); } set { SessionState.SetFloat(K_RestMul, value); } }
    private static bool Warn { get { return SessionState.GetBool(K_Warn, false); } set { SessionState.SetBool(K_Warn, value); } }
    private static bool Crash { get { return SessionState.GetBool(K_Crash, false); } set { SessionState.SetBool(K_Crash, value); } }
    private static int Errors { get { return SessionState.GetInt(K_Errors, 0); } set { SessionState.SetInt(K_Errors, value); } }

    private static int Bit(BomberAI.State s) { return 1 << (int)s; }

    [MenuItem("Tools/投弹手/B 阶段实机验收")]
    public static void RunFromCLI()
    {
        try { File.WriteAllText(OutPath, ""); }
        catch (Exception e) { Debug.LogError("[BomberAI] 清空结果文件失败: " + e); }

        Armed = true; Phase = 0; Start = (float)Now; T0 = 0f;
        Mask = 0; FlyMul = -1f; RestMul = -1f; Warn = false; Crash = false; Errors = 0;
        s_ai = null; s_hp = null;

        if (SceneManager.GetActiveScene().path != ScenePath)
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        EditorApplication.isPlaying = true;
        Log("RunFromCLI：armed，等待 Play 起跑");
    }

    private static void Log(string msg)
    {
        string line = string.Format("[{0:0.000}] {1}", (float)Now, msg);
        try { File.AppendAllText(OutPath, line + Environment.NewLine); }
        catch (Exception e) { Debug.LogError("[BomberAI] 写日志失败: " + e); }
        Debug.Log("[BomberAI] " + msg);
    }

    private static void OnLog(string cond, string trace, LogType type)
    {
        if (!Armed) return;
        if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
        int n = Errors + 1;
        Errors = n;
        if (n <= 5) Log("ERR[" + type + "] " + cond.Replace("\n", " "));
    }

    private static void Tick()
    {
        if (!Armed) return;
        try { TickInner(); }
        catch (Exception e)
        {
            try { Log("EXCEPTION in Tick: " + e.Message); } catch { }
            Armed = false; Phase = -1;
        }
    }

    private static void TickInner()
    {
        if (!Application.isPlaying) return;
        if (Now - Start < 1.2) return;              // 等 Play 起跑稳定
        if (Phase == 0) { Init(); return; }
        if (Phase != 2 && Phase != 3) return;

        if (s_ai == null || s_hp == null)
        {
            Finish("FAIL：验收途中投弹手被销毁或组件丢失");
            return;
        }

        Mask = Mask | Bit(s_ai.CurState);
        if (s_ai.CurState == BomberAI.State.Rest) RestMul = s_hp.incomingDamageMul;
        else if (s_hp.incomingDamageMul > 0f) FlyMul = s_hp.incomingDamageMul;

        if (Phase == 2)
        {
            if (s_ai.Rests >= 1 && s_ai.Throws >= 3)
            {
                Log("常规一轮完成 Throws=" + s_ai.Throws + " Spawns=" + s_ai.Spawns
                    + " Rests=" + s_ai.Rests + " Transitions=" + s_ai.Transitions);
                Phase = 3; T0 = (float)Now;
                s_ai.ForceNextKind = true;
                s_ai.ForcedKind = BomberAI.AmmoKind.Nuke;
                Log("强制下一发为核弹，等待 Reveal/警示圈/爆炸 → Crash");
                return;
            }
            if (Now - T0 > 30.0) Finish("FAIL：30s 内没跑完一轮（Throws=" + s_ai.Throws
                                          + " Rests=" + s_ai.Rests + " state=" + s_ai.CurState + "）");
            return;
        }

        // Phase 3：核弹链路
        if (GameObject.Find("BomberNukeWarning") != null) Warn = true;
        if (s_ai.CurState == BomberAI.State.Crash || s_ai.CurState == BomberAI.State.Dead || s_hp.IsDead)
        {
            Crash = true;
            Phase = 4;
            Collect();
            return;
        }
        if (Now - T0 > 20.0) Finish("FAIL：核弹 20s 内没触发 Crash（state=" + s_ai.CurState
                                     + " LastKind=" + s_ai.LastKind + "）");
    }

    private static void Init()
    {
        s_ai = UnityEngine.Object.FindObjectOfType<BomberAI>();
        if (s_ai == null) { Finish("FAIL：场景里找不到 BomberAI（先跑 B 阶段装配菜单）"); return; }
        s_hp = s_ai.GetComponent<EnemyHealth>();

        bool refs = s_ai.ammoStone != null && s_ai.ammoBomb != null
                 && s_ai.ammoMolotov != null && s_ai.ammoNuke != null
                 && s_ai.revealRays != null && s_ai.revealRays.Length >= 4
                 && s_ai.revealRays[0] != null && s_ai.revealRays[1] != null
                 && s_ai.revealRays[2] != null && s_ai.revealRays[3] != null
                 && s_ai.nukeVoice != null;
        if (!refs) { Finish("FAIL：素材引用缺失（4 弹药 / 4 光 / 语音）"); return; }
        Log("素材引用 4+4+1 全 OK；groundMask=" + s_ai.groundMask.value);

        // 核弹 5u AOE 验收期不能把场景打空：全部血量抬高 + 奶蛙不参战
        foreach (EnemyHealth e in UnityEngine.Object.FindObjectsOfType<EnemyHealth>())
        { e.maxHp = 100000f; e.hp = 100000f; }
        PlayerStatusSim p = UnityEngine.Object.FindObjectOfType<PlayerStatusSim>();
        if (p != null) { p.maxHp = 100000f; p.hp = 100000f; }
        foreach (NaiwaAI n in UnityEngine.Object.FindObjectsOfType<NaiwaAI>()) n.aggroRadius = 0f;

        // 缩短各阶段，让一整轮在 ~10s 内跑完（只在运行时改，不写回 prefab）
        s_ai.attackInterval = 0.30f;
        s_ai.revealStone = 0.15f; s_ai.revealBomb = 0.15f;
        s_ai.revealMolotov = 0.18f; s_ai.revealNuke = 0.40f;
        s_ai.recoverDuration = 0.15f;
        s_ai.descendDuration = 0.20f;
        s_ai.restDuration = 0.60f;
        s_ai.crashHold = 0.60f;

        Phase = 2; T0 = (float)Now;
        Log("Init 完成，开始观察状态机");
    }

    private static void Collect()
    {
        int need = Bit(BomberAI.State.IdleHover) | Bit(BomberAI.State.Draw)
                 | Bit(BomberAI.State.Reveal) | Bit(BomberAI.State.Throw)
                 | Bit(BomberAI.State.Recover) | Bit(BomberAI.State.Descend)
                 | Bit(BomberAI.State.Rest);
        bool states = (Mask & need) == need;
        bool mul = Mathf.Abs(FlyMul - 0.5f) < 0.01f && Mathf.Abs(RestMul - 1f) < 0.01f;
        bool shots = s_ai.Throws >= 3 && s_ai.Spawns >= 3;
        string detail = string.Format(
            "states={0}(mask={1}) mul={2}(fly={3:0.00}/rest={4:0.00}) "
            + "shots={5}(Throws={6}/Spawns={7}) nukeCrash={8} warnCircle={9} errors={10}",
            states, Mask, mul, FlyMul, RestMul, shots, s_ai.Throws, s_ai.Spawns,
            Crash, Warn, Errors);
        bool pass = states && mul && shots && Crash && Errors == 0;
        Finish((pass ? "PASS" : "FAIL") + "  " + detail);
    }

    private static void Finish(string result)
    {
        Log(result);
        Armed = false;
        Phase = -1;
        EditorApplication.isPlaying = false;
    }
}
