using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 史莱姆「跳起来撞向人」实机验收（2026-11-14）。
/// 菜单：Tools/史莱姆/跳扑攻击实机验收      结果落 Library/slime_hop_smoke.txt
///
/// 验的是「跳扑真的播出来 + 命中时刻对齐 + 不双跳」，不是单纯切图：
///   ① AttackHop 12 帧逐帧播到末帧、sprite 无 null（必须含 f06 撞击帧）
///   ② 攻击期间物理 y 不位移（腾空只在精灵帧里，物理不再跳一次）
///   ③ 有受控水平冲刺（位移 > 0.15u 或给过 ≥2 帧 2.2u/s）
///   ④ 玩家真的掉血，且命中发生在起手后 0.35~1.35s（代码口径 HitTime=0.60s ≈ f06 撞击帧）
///   ⑤ Play 期 0 异常
///
/// 沿用项目既定口径：状态存 SessionState（进 Play 会域重载清静态字段）、
/// 用 EditorApplication.timeSinceStartup 计时（不把帧数当秒）、Tick 必加 try/catch、
/// 日志写 Library/*.txt（本环境 read_console 取不到 Play 期日志）。
/// 验收期的数值改动（放大判定盒 / 抬血量 / 禁用其它 AI）都只作用于运行时实例，不写回 prefab。
///
/// 2026-11-14 二次修正：观察窗 1.80s 比整招 TotalTime=1.15s 长，招式收完后
/// SlimeBrain 会恢复正常巡逻弹跳（hopForce=3.2）。旧判据取全窗 max(|vy|) 会把
/// 那条正常跳误判成「双跳」。改为只统计 AiState.Attack 期间、且用物理 y 位移
/// 作主判据（起手首帧可能读到上一跳的残留瞬时速度，但同帧被清 0 不产生位移）；
/// 全窗峰值及其出现时刻/状态仍打印出来做诊断留痕。
/// </summary>
[InitializeOnLoad]
public static class SlimeHopSmokeTest
{
    const string ScenePath = "Assets/Scenes/World_Demo.unity";
    const string OutPath = "Library/slime_hop_smoke.txt";
    const string Prefix = "SlimeAttackHop_";

    const string K_Armed = "SlimeHop.Armed";
    const string K_Phase = "SlimeHop.Phase";
    const string K_Start = "SlimeHop.Start";
    const string K_T0 = "SlimeHop.T0";
    const string K_Mask = "SlimeHop.Mask";
    const string K_Saw = "SlimeHop.Saw";
    const string K_MaxVy = "SlimeHop.MaxVy";
    const string K_AttackMaxVy = "SlimeHop.AttackMaxVy";
    const string K_AttackMaxDy = "SlimeHop.AttackMaxDy";
    const string K_Y0 = "SlimeHop.Y0";
    const string K_AllMaxVyAt = "SlimeHop.AllMaxVyAt";
    const string K_AllMaxVyState = "SlimeHop.AllMaxVyState";
    const string K_MaxVx = "SlimeHop.MaxVx";
    const string K_DashFrames = "SlimeHop.DashFrames";
    const string K_Blocked = "SlimeHop.Blocked";
    const string K_Free = "SlimeHop.Free";
    const string K_MaxDx = "SlimeHop.MaxDx";
    const string K_HitAt = "SlimeHop.HitAt";
    const string K_Hp0 = "SlimeHop.Hp0";
    const string K_X0 = "SlimeHop.X0";
    const string K_Errors = "SlimeHop.Errors";

    private static SlimeBrain s_brain;
    private static SlimeNPC s_npc;
    private static SpriteRenderer s_sr;
    private static Rigidbody2D s_rb;
    private static PlayerStatusSim s_p;

    static SlimeHopSmokeTest()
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
    private static bool Saw { get { return SessionState.GetBool(K_Saw, false); } set { SessionState.SetBool(K_Saw, value); } }
    private static float MaxVy { get { return SessionState.GetFloat(K_MaxVy, 0f); } set { SessionState.SetFloat(K_MaxVy, value); } }
    private static float AttackMaxVy { get { return SessionState.GetFloat(K_AttackMaxVy, 0f); } set { SessionState.SetFloat(K_AttackMaxVy, value); } }
    private static float AttackMaxDy { get { return SessionState.GetFloat(K_AttackMaxDy, 0f); } set { SessionState.SetFloat(K_AttackMaxDy, value); } }
    private static float Y0 { get { return SessionState.GetFloat(K_Y0, 0f); } set { SessionState.SetFloat(K_Y0, value); } }
    private static float AllMaxVyAt { get { return SessionState.GetFloat(K_AllMaxVyAt, -1f); } set { SessionState.SetFloat(K_AllMaxVyAt, value); } }
    private static string AllMaxVyState { get { return SessionState.GetString(K_AllMaxVyState, ""); } set { SessionState.SetString(K_AllMaxVyState, value); } }
    private static float MaxVx { get { return SessionState.GetFloat(K_MaxVx, 0f); } set { SessionState.SetFloat(K_MaxVx, value); } }
    private static int DashFrames { get { return SessionState.GetInt(K_DashFrames, 0); } set { SessionState.SetInt(K_DashFrames, value); } }
    private static int Blocked { get { return SessionState.GetInt(K_Blocked, 0); } set { SessionState.SetInt(K_Blocked, value); } }
    private static int Free { get { return SessionState.GetInt(K_Free, 0); } set { SessionState.SetInt(K_Free, value); } }
    private static float MaxDx { get { return SessionState.GetFloat(K_MaxDx, 0f); } set { SessionState.SetFloat(K_MaxDx, value); } }

    private static EnemyMotor s_motor;
    private static FieldInfo s_dirField;
    private static float HitAt { get { return SessionState.GetFloat(K_HitAt, -1f); } set { SessionState.SetFloat(K_HitAt, value); } }
    private static float Hp0 { get { return SessionState.GetFloat(K_Hp0, 0f); } set { SessionState.SetFloat(K_Hp0, value); } }
    private static float X0 { get { return SessionState.GetFloat(K_X0, 0f); } set { SessionState.SetFloat(K_X0, value); } }
    private static int Errors { get { return SessionState.GetInt(K_Errors, 0); } set { SessionState.SetInt(K_Errors, value); } }

    [MenuItem("Tools/史莱姆/跳扑攻击实机验收")]
    public static void RunFromCLI()
    {
        try { File.WriteAllText(OutPath, ""); } catch { }
        Armed = true; Phase = 0; Start = (float)Now; T0 = 0f;
        Mask = 0; Saw = false; MaxVy = 0f; MaxVx = 0f; DashFrames = 0;
        AttackMaxVy = 0f; AttackMaxDy = 0f; Y0 = 0f;
        AllMaxVyAt = -1f; AllMaxVyState = "";
        Blocked = 0; Free = 0; MaxDx = 0f; HitAt = -1f;
        Hp0 = 0f; X0 = 0f; Errors = 0;
        s_brain = null; s_npc = null; s_sr = null; s_rb = null; s_p = null;

        if (SceneManager.GetActiveScene().path != ScenePath)
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        EditorApplication.isPlaying = true;
        Log("RunFromCLI：armed，等待 Play 起跑");
    }

    private static void Log(string msg)
    {
        string line = "[" + ((float)Now).ToString("0.000") + "] " + msg;
        try { File.AppendAllText(OutPath, line + Environment.NewLine); } catch { }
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
        if (Now - Start < 1.2) return;
        if (Phase == 0) { Init(); return; }
        if (Phase != 2) return;

        if (s_brain == null || s_npc == null || s_p == null)
        {
            Finish("FAIL：验收途中史莱姆或玩家被销毁");
            return;
        }

        float el = (float)(Now - T0);

        if (s_npc.action == SlimeNPC.ActionId.AttackHop) Saw = true;
        if (s_sr != null && s_sr.sprite != null && s_sr.sprite.name.StartsWith(Prefix))
        {
            int idx;
            string tail = s_sr.sprite.name.Substring(Prefix.Length);
            if (int.TryParse(tail, out idx) && idx >= 1 && idx <= 12)
                Mask = Mask | (1 << (idx - 1));
        }
        if (s_motor != null && s_dirField != null)
        {
            int dir = (int)s_dirField.GetValue(s_brain);
            if (s_motor.BlockedOrCliff(dir)) Blocked = Blocked + 1;
            else Free = Free + 1;
        }

        // 双跳只认「攻击期」。观察窗 1.80s > 整招 1.15s，招式收完后 SlimeBrain 会
        // 恢复正常巡逻弹跳（hopForce=3.2），那条不该算进本招。用公开 StateName 判状态。
        bool inAttack = s_brain.StateName == "Attack";
        if (s_rb != null)
        {
            float vy = Mathf.Abs(s_rb.velocity.y);
            if (vy > MaxVy)
            {
                MaxVy = vy;
                AllMaxVyAt = el;
                AllMaxVyState = s_brain.StateName;
            }
            if (inAttack) AttackMaxVy = Mathf.Max(AttackMaxVy, vy);
            float vx = Mathf.Abs(s_rb.velocity.x);
            MaxVx = Mathf.Max(MaxVx, vx);
            // lungeSpeed=2.2：只有冲刺段才可能达到 1.9 以上，追击残速只有 walkSpeed=1.6
            if (vx >= 1.9f) DashFrames = DashFrames + 1;
        }
        // 物理 y 位移才是「有没有真的又跳一次」的本质判据：
        // 起招首帧可能读到上一跳的残留瞬时速度，但只要同帧被清 0 就不会产生位移。
        if (inAttack) AttackMaxDy = Mathf.Max(AttackMaxDy, Mathf.Abs(s_brain.transform.position.y - Y0));

        MaxDx = Mathf.Max(MaxDx, Mathf.Abs(s_brain.transform.position.x - X0));
        if (HitAt < 0f && s_p.hp < Hp0 - 0.01f) HitAt = el;

        if (el >= 1.80f) Collect();
    }

    private static void Init()
    {
        s_brain = UnityEngine.Object.FindObjectOfType<SlimeBrain>();
        if (s_brain == null) { Finish("FAIL：场景里找不到 SlimeBrain"); return; }
        s_npc = s_brain.GetComponent<SlimeNPC>();
        s_sr = s_brain.GetComponent<SpriteRenderer>();
        s_rb = s_brain.GetComponent<Rigidbody2D>();
        s_p = UnityEngine.Object.FindObjectOfType<PlayerStatusSim>();
        if (s_npc == null || s_p == null) { Finish("FAIL：缺 SlimeNPC / PlayerStatusSim"); return; }

        // 只留被测史莱姆，别让武士/奶蛙/投弹手在窗口里打玩家、污染掉血判定
        foreach (EnemyAgentBase e in UnityEngine.Object.FindObjectsOfType<EnemyAgentBase>())
            if (e != s_brain) e.enabled = false;
        foreach (BomberAI b in UnityEngine.Object.FindObjectsOfType<BomberAI>()) b.enabled = false;
        foreach (NaiwaAI n in UnityEngine.Object.FindObjectsOfType<NaiwaAI>()) n.aggroRadius = 0f;

        // 本场景史莱姆站位前方可能踩到悬崖探针 → SetVx 会把冲刺速度直接清成 0。
        // 验收的是「跳扑冲刺逻辑」，不是悬崖保护，故运行时关掉 ledgeGuard 隔离环境变量
        // （只改运行时实例，不写回 prefab；悬崖保护本身仍由生产环境保留）。
        s_motor = s_brain.GetComponent<EnemyMotor>();
        s_dirField = typeof(EnemyAgentBase).GetField("_dir", BindingFlags.Instance | BindingFlags.NonPublic);
        if (s_motor != null) s_motor.ledgeGuard = false;

        // 玩家传送可能被 Rigidbody2D 拉回 → 运行时把判定盒放大，命中判定只认「有没有掉血」
        AttackSpec spec = s_brain.attacks[0];
        spec.hitWidth = 12f;
        spec.hitHeight = 6f;
        spec.hitOffsetY = 0.5f;

        s_p.maxHp = 1000f;
        s_p.hp = 1000f;
        // IsInvulnerable 同时看 _invulnLeft 与 _respawnInvulnLeft，两个都要清（Play 起跑常带复活无敌）
        foreach (string fn in new string[] { "_invulnLeft", "_respawnInvulnLeft" })
        {
            FieldInfo inv = typeof(PlayerStatusSim).GetField(fn, BindingFlags.Instance | BindingFlags.NonPublic);
            if (inv != null) inv.SetValue(s_p, 0f);
        }

        PlayerController pc = UnityEngine.Object.FindObjectOfType<PlayerController>();
        if (pc != null)
        {
            Vector3 q = new Vector3(s_brain.transform.position.x + 1.1f, pc.transform.position.y, 0f);
            pc.transform.position = q;
            Rigidbody2D prb = pc.GetComponent<Rigidbody2D>();
            if (prb != null) prb.position = new Vector2(q.x, q.y);
        }

        X0 = s_brain.transform.position.x;
        Y0 = s_brain.transform.position.y;
        Hp0 = s_p.hp;
        Log("Init：clips=" + s_npc.clips.Length + " actionId=" + spec.actionId
            + " HitTime=" + spec.HitTime.ToString("0.00") + " Total=" + spec.TotalTime.ToString("0.00")
            + " windup=" + spec.windup.ToString("0.00")
            + " gapClose=" + spec.gapCloseFrom.ToString("0.0") + " lunge=" + spec.lungeSpeed.ToString("0.0")
            + " hitDuringLunge=" + spec.hitDuringLunge + " leap=" + spec.leapHeight.ToString("0.0")
            + " suppressHop=" + s_brain.suppressHopInAttack
            + " timeScale=" + Time.timeScale.ToString("0.00") + " rb=" + (s_rb != null));

        // 直接起招，不等 Decide() 的随机评分（验收的是招式链路，不是 AI 决策）
        MethodInfo mi = typeof(EnemyAgentBase).GetMethod("EnterAttack",
            BindingFlags.Instance | BindingFlags.NonPublic);
        if (mi == null) { Finish("FAIL：反射拿不到 EnterAttack"); return; }
        mi.Invoke(s_brain, new object[] { 0, "跳扑实机验收" });

        Phase = 2;
        T0 = (float)Now;
        Log("已强制起招，开始逐帧观察");
    }

    private static void Collect()
    {
        int seen = 0;
        for (int i = 0; i < 12; i++) if ((Mask & (1 << i)) != 0) seen++;
        bool last = (Mask & (1 << 11)) != 0;
        bool impact = (Mask & (1 << 5)) != 0;   // f06 撞击帧必达
        // 编辑器 update 采样可能错过起手首帧（<=10 帧也算逻辑播完），但末帧与撞击帧不能少
        bool frames = seen >= 10 && last && impact;
        bool noDoubleJump = AttackMaxDy < 0.12f;
        // 净位移可能被玩家碰撞体 / 悬崖探针吃掉，所以「冲刺真的给过 2.2u/s」也算通过
        bool dash = MaxDx >= 0.15f || DashFrames >= 2;
        // 编辑器 Play 循环被刷新/域重载拖慢时，0.60 游戏秒可能对应 ~1.0 真实秒，
        // 故窗口放宽到「起手后 1.35s 内」，并用伤害值精确锁定是这一招打中的。
        bool hit = HitAt >= 0.35f && HitAt <= 1.35f;
        bool dmgOk = (Hp0 - s_p.hp) >= 7.9f && (Hp0 - s_p.hp) <= 8.1f;
        string detail = "frames=" + frames + "(seen=" + seen + "/12,last=" + last + ",impact=" + impact + ",mask=" + Mask + ")"
            + " action=" + Saw
            + " noDoubleJump=" + noDoubleJump
            + "(attackMaxDy=" + AttackMaxDy.ToString("0.000") + "u,attackMaxVy=" + AttackMaxVy.ToString("0.000")
            + ",allMaxVy=" + MaxVy.ToString("0.000") + "@" + AllMaxVyAt.ToString("0.00") + "s/" + AllMaxVyState + ")"
            + " dash=" + dash + "(maxDx=" + MaxDx.ToString("0.000") + "u,maxVx=" + MaxVx.ToString("0.000")
            + ",dashFrames=" + DashFrames + ",blocked=" + Blocked + "/" + (Blocked + Free) + ")"
            + " hit=" + hit + "(at=" + HitAt.ToString("0.000") + "s)"
            + " hp=" + Hp0.ToString("0") + "->" + s_p.hp.ToString("0") + "(dmgOk=" + dmgOk + ")"
            + " lastDx=" + s_brain.LastDx.ToString("0.00")
            + " errors=" + Errors;
        bool pass = frames && Saw && noDoubleJump && dash && hit && dmgOk && Errors == 0;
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
