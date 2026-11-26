using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 哥布林「卡住」逐帧诊断（2026-11-14）。
/// 菜单：Tools/哥布林/卡住逐帧诊断       结果：Library/goblin_stuck_probe.txt
///
/// 复现用户截图布局：把玩家放到两只哥布林**中间**，逐帧记录场上所有 WE 哥布林的
/// 状态 / 位置 / 速度 / 精灵帧 / 令牌归属，用来区分
/// 「速度被清」「物理被顶」「拿不到令牌原地待机」「攻击状态不退出」四类真因。
///
/// 沿用项目口径：SessionState 存状态（进 Play 域重载会清静态字段）、
/// EditorApplication.timeSinceStartup 计时、Tick 必加 try/catch、
/// 日志写 Library/*.txt（本环境 read_console 取不到 Play 期日志）。
/// 运行时的传送 / 抬血量都不写回 prefab。
/// </summary>
[InitializeOnLoad]
public static class GoblinStuckProbe
{
    const string ScenePath = "Assets/Scenes/World_Demo.unity";
    const string OutPath = "Library/goblin_stuck_probe.txt";
    const double Window = 8.0;

    const string K_Armed = "GoblinProbe.Armed";
    const string K_Phase = "GoblinProbe.Phase";
    const string K_Start = "GoblinProbe.Start";
    const string K_T0 = "GoblinProbe.T0";

    private static GoblinBrain[] s_all;
    private static Rigidbody2D[] s_rbs;
    private static SpriteRenderer[] s_srs;
    private static string[] s_names;
    private static PlayerController s_pc;

    private static float[] s_x0, s_xLast, s_minX, s_maxX, s_maxVx;
    private static int[] s_fChase, s_fIdle, s_fAttack, s_fOther, s_fZeroMove, s_fVxZero, s_fToken;

    private static StringBuilder s_buf = new StringBuilder();
    private static int s_lines;

    static GoblinStuckProbe()
    {
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    private static double Now { get { return EditorApplication.timeSinceStartup; } }
    private static bool Armed { get { return SessionState.GetBool(K_Armed, false); } set { SessionState.SetBool(K_Armed, value); } }
    private static int Phase { get { return SessionState.GetInt(K_Phase, 0); } set { SessionState.SetInt(K_Phase, value); } }
    private static float Start { get { return SessionState.GetFloat(K_Start, 0f); } set { SessionState.SetFloat(K_Start, value); } }
    private static float T0 { get { return SessionState.GetFloat(K_T0, 0f); } set { SessionState.SetFloat(K_T0, value); } }

    [MenuItem("Tools/哥布林/卡住逐帧诊断")]
    public static void RunFromCLI()
    {
        try { File.WriteAllText(OutPath, ""); } catch { }
        Armed = true; Phase = 0; Start = (float)Now; T0 = 0f;
        s_buf = new StringBuilder(); s_lines = 0;
        s_all = null; s_pc = null;

        if (SceneManager.GetActiveScene().path != ScenePath)
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        EditorApplication.isPlaying = true;
        Log("armed，等待 Play 起跑");
    }

    private static void Log(string s)
    {
        s_buf.Append("[").Append(((float)Now).ToString("0.000")).Append("] ").Append(s).Append("\n");
    }

    private static void Flush()
    {
        try { File.WriteAllText(OutPath, s_buf.ToString()); } catch { }
    }

    private static void Tick()
    {
        if (!Armed) return;
        try { TickInner(); }
        catch (Exception e)
        {
            Log("EXCEPTION " + e.Message);
            Flush();
            Armed = false; Phase = -1;
            EditorApplication.isPlaying = false;
        }
    }

    private static void TickInner()
    {
        if (!Application.isPlaying) return;
        if (Now - Start < 1.2) return;
        if (Phase == 0) { Init(); return; }
        if (Phase != 2) return;

        double el = Now - T0;

        string holders = "";
        for (int i = 0; i < s_all.Length; i++)
            if (EnemyGroup.HasToken(s_all[i])) holders += s_names[i] + " ";
        if (holders == "") holders = "none";

        var line = new StringBuilder();
        line.Append("gT=").Append(Time.time.ToString("0.00"))
            .Append(" pl=").Append(s_pc != null ? s_pc.transform.position.x.ToString("0.00") : "na")
            .Append(" TOK=").Append(holders.Trim());

        for (int i = 0; i < s_all.Length; i++)
        {
            GoblinBrain g = s_all[i];
            float x = g.transform.position.x;
            float vx = s_rbs[i] != null ? s_rbs[i].velocity.x : 0f;
            string sp = s_srs[i] != null && s_srs[i].sprite != null ? s_srs[i].sprite.name : "null";
            string state = g.StateName;

            if (s_lines == 0) { s_x0[i] = x; s_minX[i] = x; s_maxX[i] = x; }
            s_minX[i] = Mathf.Min(s_minX[i], x);
            s_maxX[i] = Mathf.Max(s_maxX[i], x);
            s_maxVx[i] = Mathf.Max(s_maxVx[i], Mathf.Abs(vx));
            if (state == "Chase") s_fChase[i]++;
            else if (state == "Idle") s_fIdle[i]++;
            else if (state == "Attack") s_fAttack[i]++;
            else s_fOther[i]++;
            if (Mathf.Abs(x - s_xLast[i]) < 0.0005f) s_fZeroMove[i]++;
            if (Mathf.Abs(vx) < 0.01f) s_fVxZero[i]++;
            if (EnemyGroup.HasToken(g)) s_fToken[i]++;

            line.Append(" | ").Append(s_names[i])
                .Append(":").Append(state)
                .Append("/x=").Append(x.ToString("0.000"))
                .Append("/y=").Append(g.transform.position.y.ToString("0.00"))
                .Append("/vx=").Append(vx.ToString("0.00"))
                .Append("/").Append(sp);
            s_xLast[i] = x;
        }
        Log(line.ToString());
        s_lines++;

        if (el >= Window) Finish();
    }

    private static void Init()
    {
        s_all = UnityEngine.Object.FindObjectsOfType<GoblinBrain>(true);
        // 只保留 WE 区三只，按名字排序保证列顺序稳定
        var list = new System.Collections.Generic.List<GoblinBrain>();
        foreach (GoblinBrain g in s_all) if (g.name.StartsWith("WE_Goblin_")) list.Add(g);
        list.Sort((a, b) => string.Compare(a.name, b.name, StringComparison.Ordinal));
        s_all = list.ToArray();
        if (s_all.Length == 0) { Finish("FAIL：找不到 WE 哥布林"); return; }

        int n = s_all.Length;
        s_rbs = new Rigidbody2D[n];
        s_srs = new SpriteRenderer[n];
        s_names = new string[n];
        s_x0 = new float[n]; s_xLast = new float[n]; s_minX = new float[n]; s_maxX = new float[n]; s_maxVx = new float[n];
        s_fChase = new int[n]; s_fIdle = new int[n]; s_fAttack = new int[n]; s_fOther = new int[n];
        s_fZeroMove = new int[n]; s_fVxZero = new int[n]; s_fToken = new int[n];

        float left = float.MaxValue, right = float.MinValue;
        for (int i = 0; i < n; i++)
        {
            s_names[i] = s_all[i].name.Replace("WE_Goblin_", "G");
            s_rbs[i] = s_all[i].GetComponent<Rigidbody2D>();
            s_srs[i] = s_all[i].GetComponent<SpriteRenderer>();
            float x = s_all[i].transform.position.x;
            s_x0[i] = x; s_xLast[i] = x; s_minX[i] = x; s_maxX[i] = x;
            left = Mathf.Min(left, x); right = Mathf.Max(right, x);
        }

        s_pc = UnityEngine.Object.FindObjectOfType<PlayerController>();
        // 复现截图：玩家夹在两只哥布林中间（取 G01 与 G02 的中点，不用全场极值）
        float a = right, b = left;
        for (int i = 0; i < n; i++)
        {
            if (s_all[i].name == "WE_Goblin_01") a = s_all[i].transform.position.x;
            if (s_all[i].name == "WE_Goblin_02") b = s_all[i].transform.position.x;
        }
        float midX = (a + b) * 0.5f;
        if (s_pc != null)
        {
            Vector3 p = new Vector3(midX, s_all[0].transform.position.y, 0f);
            s_pc.transform.position = p;
            Rigidbody2D prb = s_pc.GetComponent<Rigidbody2D>();
            if (prb != null) prb.position = new Vector2(p.x, p.y);
        }
        PlayerStatusSim ps = UnityEngine.Object.FindObjectOfType<PlayerStatusSim>();
        if (ps != null) { ps.maxHp = 100000f; ps.hp = 100000f; }

        Log("Init n=" + n + " playerX=" + midX.ToString("0.00")
            + " ignore10x10=" + Physics2D.GetIgnoreLayerCollision(10, 10)
            + " ignore10x9=" + Physics2D.GetIgnoreLayerCollision(10, 9)
            + " positions=" + string.Join(",", Array.ConvertAll(s_all, q => q.name + "@" + q.transform.position.x.ToString("0.00"))));

        Phase = 2;
        T0 = (float)Now;
    }

    private static void Finish(string extra = "")
    {
        var sb = new StringBuilder();
        sb.Append("SUMMARY ").Append(extra).Append(" frames=").Append(s_lines).Append("\n");
        for (int i = 0; i < s_all.Length; i++)
        {
            sb.Append("  ").Append(s_names[i])
              .Append(" dx=").Append((s_xLast[i] - s_x0[i]).ToString("0.000"))
              .Append(" span=").Append((s_maxX[i] - s_minX[i]).ToString("0.000"))
              .Append(" maxVx=").Append(s_maxVx[i].ToString("0.000"))
              .Append(" zeroMove=").Append(s_fZeroMove[i]).Append("/").Append(s_lines)
              .Append(" vxZero=").Append(s_fVxZero[i])
              .Append(" Chase=").Append(s_fChase[i])
              .Append(" Idle=").Append(s_fIdle[i])
              .Append(" Attack=").Append(s_fAttack[i])
              .Append(" Other=").Append(s_fOther[i])
              .Append(" tokenFrames=").Append(s_fToken[i])
              .Append("\n");
        }
        Log(sb.ToString().TrimEnd());
        Flush();
        Armed = false;
        Phase = -1;
        EditorApplication.isPlaying = false;
    }
}
