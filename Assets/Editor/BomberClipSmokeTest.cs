using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 哥布林热气球投弹手：6 条 clip 实机逐条验收（2026-11-14 A 档纯装配用）。
///
/// 菜单：Tools/投弹手/6 条 clip 实机验收
/// 结果逐行落 Library/bomber_clip_smoke.txt（本环境 read_console 取不到 Play 期日志）。
///
/// 验的是「装配是否可用」，不是玩法：逐条 Play(name) → 逐帧确认 CurrentClip 没被抢播、
/// CurrentFrame 推进到末帧、SpriteRenderer.sprite 无空帧，再换下一条。
/// 玩法状态机（BomberAI / 弹药实体）尚未实现，本脚本不碰。
///
/// 坑（沿用 NaiwaSmokeTest / AirAttackSmokeTest 的既定口径）：
///   · 进 Play 会域重载，静态字段全清 → 状态一律存 SessionState，计时用 timeSinceStartup；
///   · EditorApplication.update 在编辑器 Play 下可达 300+fps，绝不能用帧数当秒数；
///   · SeedanceBrain / SeedanceLocomotion 骨架期也会调 Play()，验收期必须禁用，否则
///     CurrentClip 会被抢回 IdleHover；SeedanceActor.SetExternalControl(true) 关掉 special 周期；
///   · 奶蛙新增的「突进路线重击」会打到路线上的 IDamageable，验收期 aggroRadius=0 +
///     DebugForcePatrol() 隔离，并把投弹手 hp 抬到 100000 防误伤致死导致 actor 被销毁。
///   · 组件 enabled / hp 只在运行时改，Finish() 恢复，退出 Play 后场景实例不写回磁盘。
/// </summary>
[InitializeOnLoad]
public static class BomberClipSmokeTest
{
    private const string ScenePath = "Assets/Scenes/World_Demo.unity";
    private const string OutPath = "Library/bomber_clip_smoke.txt";

    private const string K_Armed    = "BomberClip.Armed";
    private const string K_Phase   = "BomberClip.Phase";
    private const string K_Start   = "BomberClip.Start";
    private const string K_T0      = "BomberClip.T0";
    private const string K_Idx     = "BomberClip.Idx";
    private const string K_MaxF    = "BomberClip.MaxFrame";
    private const string K_Nulls   = "BomberClip.NullSprites";
    private const string K_Mis     = "BomberClip.Mismatch";
    private const string K_Errors  = "BomberClip.Errors";

    private static readonly string[] Expected =
    {
        "IdleHover", "Draw", "Rest", "Throw", "Crash", "Hurt"
    };

    private static SeedanceActor s_actor;
    private static SpriteRenderer s_sr;
    private static SeedanceBrain s_brain;
    private static SeedanceLocomotion s_loco;
    private static EnemyHealth s_hp;

    static BomberClipSmokeTest()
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
    private static int Idx { get { return SessionState.GetInt(K_Idx, 0); } set { SessionState.SetInt(K_Idx, value); } }
    private static int MaxF { get { return SessionState.GetInt(K_MaxF, 0); } set { SessionState.SetInt(K_MaxF, value); } }
    private static int Nulls { get { return SessionState.GetInt(K_Nulls, 0); } set { SessionState.SetInt(K_Nulls, value); } }
    private static int Mis { get { return SessionState.GetInt(K_Mis, 0); } set { SessionState.SetInt(K_Mis, value); } }
    private static int Errors { get { return SessionState.GetInt(K_Errors, 0); } set { SessionState.SetInt(K_Errors, value); } }

    [MenuItem("Tools/投弹手/6 条 clip 实机验收")]
    public static void RunFromCLI()
    {
        try { File.WriteAllText(OutPath, ""); }
        catch (Exception e) { Debug.LogError("[BomberClip] 清空结果文件失败: " + e); }

        Armed = true;
        Phase = 0;
        Start = (float)Now;
        T0 = 0f;
        Idx = 0;
        MaxF = 0;
        Nulls = 0;
        Mis = 0;
        Errors = 0;
        s_actor = null; s_sr = null; s_brain = null; s_loco = null; s_hp = null;

        if (SceneManager.GetActiveScene().path != ScenePath)
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        EditorApplication.isPlaying = true;
        Log("RunFromCLI：armed，等待 Play 起跑");
    }

    private static void Log(string msg)
    {
        string line = string.Format("[{0:0.000}] {1}", (float)Now, msg);
        try { File.AppendAllText(OutPath, line + Environment.NewLine); }
        catch (Exception e) { Debug.LogError("[BomberClip] 写日志失败: " + e); }
        Debug.Log("[BomberClip] " + msg);
    }

    private static void OnLog(string cond, string trace, LogType type)
    {
        if (!Armed) return;
        if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
        int n = Errors + 1;
        Errors = n;
        if (n <= 5) Log("ERR[" + type + "] " + cond.Replace("\n", " "));
    }

    private static bool EnsureRefs()
    {
        if (s_actor == null)
        {
            foreach (SeedanceActor a in UnityEngine.Object.FindObjectsOfType<SeedanceActor>())
            {
                if (a.idleClip == "IdleHover") { s_actor = a; break; }
            }
        }
        if (s_actor == null) return false;
        if (s_sr == null) s_sr = s_actor.GetComponent<SpriteRenderer>();
        if (s_brain == null) s_brain = s_actor.GetComponent<SeedanceBrain>();
        if (s_loco == null) s_loco = s_actor.GetComponent<SeedanceLocomotion>();
        if (s_hp == null) s_hp = s_actor.GetComponent<EnemyHealth>();
        return true;
    }

    private static SeedanceActor.Clip FindClip(string name)
    {
        if (s_actor == null || s_actor.clips == null) return null;
        foreach (SeedanceActor.Clip c in s_actor.clips)
            if (c != null && c.name == name) return c;
        return null;
    }

    private static void Tick()
    {
        if (!Armed) return;
        // EditorApplication.update 回调里抛异常会每帧刷屏并卡住验收，必须兜底收口
        try { TickInner(); }
        catch (Exception e)
        {
            try { Log("EXCEPTION in Tick: " + e.Message); } catch { }
            Armed = false;
            Phase = -1;
        }
    }

    private static void TickInner()
    {
        if (!Application.isPlaying) return;
        if (Now - Start < 1.2) return;          // 等 Play 起跑稳定，日志 IO 也别撞首帧
        if (Phase == 0) { Init(); return; }
        if (Phase != 1) return;

        if (!EnsureRefs() || s_actor == null)
        {
            Finish("FAIL：验收途中投弹手 actor 丢失（可能被误伤销毁）");
            return;
        }

        int i = Idx;
        if (i >= Expected.Length) { Collect(); return; }

        string name = Expected[i];
        SeedanceActor.Clip c = FindClip(name);
        if (c == null || c.frames == null || c.frames.Length == 0)
        {
            Finish("FAIL：clip 缺失或空帧 " + name);
            return;
        }

        if (T0 <= 0f)
        {
            s_actor.Play(name, true);
            T0 = (float)Now;
            MaxF = 0; Nulls = 0; Mis = 0;
            Log("起播 " + name + "  frames=" + c.frames.Length
                + " fps=" + c.fps.ToString("0.##") + " loop=" + c.loop);
            return;
        }

        // 逐帧采样：一次性状态/抢播很容易被 wall-clock 定时错过
        if (s_actor.CurrentClip != name) Mis = Mis + 1;
        if (s_actor.CurrentFrame > MaxF) MaxF = s_actor.CurrentFrame;
        if (s_sr != null && s_sr.sprite == null) Nulls = Nulls + 1;

        float wait = s_actor.DurationOf(name) + 0.15f;
        if (Now - T0 < wait) return;

        bool ok = (Mis == 0) && (Nulls == 0) && (MaxF >= c.frames.Length - 1)
                  && (s_actor.CurrentClip == name);
        // 注意对齐格式是 {0,-10}，不能写 {0,-10s} / {1,2d}：string.Format 会把 s/d 当成
        // 自定义格式串直接抛 FormatException（2026-11-14 首跑就栽在这里，卡死在第一条）。
        Log(string.Format("{0,-10} maxFrame={1,2}/{2,2}  nullSprite={3}  clipMismatch={4}  finished={5}  {6}",
                          name, MaxF, c.frames.Length - 1, Nulls, Mis, s_actor.Finished, ok ? "OK" : "FAIL"));

        Idx = i + 1;
        T0 = 0f;
    }

    private static void Init()
    {
        if (!EnsureRefs())
        {
            if (Now - Start > 8.0) Finish("FAIL：场景里找不到投弹手 SeedanceActor(idleClip=IdleHover)");
            return;
        }

        // 静态校验：6 条齐全、帧数、帧数组无 null
        string missing = "";
        string nullFrames = "";
        foreach (string n in Expected)
        {
            SeedanceActor.Clip c = FindClip(n);
            if (c == null || c.frames == null || c.frames.Length == 0) { missing += n + " "; continue; }
            int bad = 0;
            foreach (Sprite sp in c.frames) if (sp == null) bad++;
            if (bad > 0) nullFrames += n + "(" + bad + ") ";
        }
        Log("clips=" + (s_actor.clips == null ? 0 : s_actor.clips.Length)
            + " 缺失=" + (missing == "" ? "无" : missing)
            + " 空帧=" + (nullFrames == "" ? "无" : nullFrames));
        if (missing != "" || nullFrames != "")
        {
            Finish("FAIL：clip 未接齐或存在空 sprite");
            return;
        }

        // 隔离抢播与误伤
        if (s_brain != null) s_brain.enabled = false;
        if (s_loco != null) s_loco.enabled = false;
        s_actor.SetExternalControl(true);
        if (s_hp != null) s_hp.hp = 100000f;
        foreach (NaiwaAI n in UnityEngine.Object.FindObjectsOfType<NaiwaAI>())
        {
            n.aggroRadius = 0f;
            n.DebugForcePatrol();
        }
        Log("隔离完成：Brain/Locomotion 禁用、奶蛙 aggro=0、投弹手 hp=100000");

        Phase = 1;
        Idx = 0;
        T0 = 0f;
    }

    private static void Collect()
    {
        int errors = Errors;
        string verdict = errors == 0
            ? "PASS（6 条 clip 逐条起播 / 帧推进到末帧 / 无空 sprite / 无抢播 / 无异常）"
            : "FAIL（Play 期出现 " + errors + " 条 Error/Exception）";
        Log("Play 期 Error/Exception = " + errors);
        Finish(verdict);
    }

    private static void Finish(string verdict)
    {
        if (s_brain != null) s_brain.enabled = true;
        if (s_loco != null) s_loco.enabled = true;
        if (s_actor != null) s_actor.SetExternalControl(false);
        if (s_hp != null) s_hp.hp = s_hp.maxHp;
        foreach (NaiwaAI n in UnityEngine.Object.FindObjectsOfType<NaiwaAI>())
            n.aggroRadius = 4.5f;

        Log(verdict);
        Log("VERDICT: " + verdict);
        Armed = false;
        Phase = -1;
        // 不自退 Play：交给 MCP/编辑器手动退出，避免域重载打断日志落盘
    }
}
