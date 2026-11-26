using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 奶蛙移动 / 跳跃 / AI 状态机 实机冒烟验收（2026-11-13）。
///
/// 命令行：
///   Unity.exe -batchmode -projectPath "..." -executeMethod NaiwaSmokeTest.RunFromCLI
/// 或菜单 Tools / 奶蛙 / 实机冒烟验收。
///
/// 序列：静态查 clip → 巡逻真位移 → 真跳跃离地（无 Jump 表时 SKIP）
///   → 玩家靠近触发 Stance/Dash/Laugh/Convert → 受击播 Hurt → 死亡播 Death。
/// 2026-11-14 追加：沿 Dash 路线布 2 个 trigger 靶子，断言「路线上所有目标各挨一下重击」。
/// 结果逐行落 Library/naiwa_smoke.txt（本环境控制台日志读不出来）。
///
/// 进 Play 会域重载，静态字段全清 → 状态一律存 SessionState，计时用 timeSinceStartup。
/// 每帧 Poll 采样状态/最高点，不用 wall-clock 定时去撞一次性状态（一次 Log 的 IO ≈0.05s）。
/// </summary>
[InitializeOnLoad]
public static class NaiwaSmokeTest
{
    private const string ScenePath = "Assets/Scenes/World_Demo.unity";
    private const string OutPath = "Library/naiwa_smoke.txt";
    private const string K_Armed = "NaiwaSmoke.Armed";
    private const string K_Phase = "NaiwaSmoke.Phase";
    private const string K_T0 = "NaiwaSmoke.T0";
    private const string K_Start = "NaiwaSmoke.Start";
    private const string K_StartY = "NaiwaSmoke.StartY";
    private const string K_MaxRise = "NaiwaSmoke.MaxRise";
    private const string K_SawJump = "NaiwaSmoke.SawJump";
    private const string K_SawStance = "NaiwaSmoke.SawStance";
    private const string K_SawDash = "NaiwaSmoke.SawDash";
    private const string K_SawLaugh = "NaiwaSmoke.SawLaugh";
    private const string K_SkipJump = "NaiwaSmoke.SkipJump";
    private const string K_Aggro = "NaiwaSmoke.Aggro";

    private static NaiwaAI s_ai;
    private static SeedanceActor s_actor;
    private static SeedanceLocomotion s_loco;
    private static EnemyHealth s_hp;
    private static PlayerController s_pc;
    private static readonly List<EnemyHealth> s_dummies = new List<EnemyHealth>();

    static NaiwaSmokeTest()
    {
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    private static double Now { get { return EditorApplication.timeSinceStartup; } }
    private static bool Armed { get { return SessionState.GetBool(K_Armed, false); } set { SessionState.SetBool(K_Armed, value); } }
    private static int Phase { get { return SessionState.GetInt(K_Phase, 0); } set { SessionState.SetInt(K_Phase, value); } }
    private static float T0 { get { return SessionState.GetFloat(K_T0, 0f); } set { SessionState.SetFloat(K_T0, value); } }
    private static float Start { get { return SessionState.GetFloat(K_Start, 0f); } set { SessionState.SetFloat(K_Start, value); } }

    [MenuItem("Tools/奶蛙/实机冒烟验收")]
    public static void RunFromCLI()
    {
        try { File.WriteAllText(OutPath, ""); }
        catch (Exception e) { Debug.LogError("[NaiwaSmoke] 清空结果文件失败: " + e); }
        Armed = true;
        Phase = 0;
        T0 = 0f;
        s_dummies.Clear();
        Start = (float)Now;
        SessionState.SetFloat(K_MaxRise, 0f);
        SessionState.SetBool(K_SawJump, false);
        SessionState.SetBool(K_SawStance, false);
        SessionState.SetBool(K_SawDash, false);
        SessionState.SetBool(K_SawLaugh, false);
        SessionState.SetBool(K_SkipJump, false);
        Log("RunFromCLI：armed");
        if (SceneManager.GetActiveScene().path != ScenePath)
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        EditorApplication.isPlaying = true;
    }

    private static void Log(string msg)
    {
        string line = string.Format("[{0:0.000}] {1}", (float)Now, msg);
        try { File.AppendAllText(OutPath, line + Environment.NewLine); }
        catch (Exception e) { Debug.LogError("[NaiwaSmoke] 写日志失败: " + e); }
        Debug.Log("[NaiwaSmoke] " + msg);
    }

    /// <summary>突进路线上的验证靶子：trigger（不产生物理阻挡）+ EnemyHealth（吃 IDamageable 伤害）。</summary>
    private static EnemyHealth MakeDummy(string name, Vector3 pos)
    {
        GameObject go = new GameObject(name);
        go.layer = s_ai.gameObject.layer;      // EnemyLayer，和真实敌人同一层
        go.transform.position = pos;
        CircleCollider2D col = go.AddComponent<CircleCollider2D>();
        col.radius = 0.6f;
        col.isTrigger = true;
        EnemyHealth hp = go.AddComponent<EnemyHealth>();
        hp.maxHp = 100f;
        hp.hp = 100f;
        hp.showWorldBar = false;
        hp.showTopBar = false;
        hp.sendDeathMessage = false;
        return hp;
    }

    private static bool EnsureRefs()
    {
        if (s_ai == null) s_ai = UnityEngine.Object.FindObjectOfType<NaiwaAI>();
        if (s_ai == null) return false;
        if (s_actor == null) s_actor = s_ai.GetComponent<SeedanceActor>();
        if (s_loco == null) s_loco = s_ai.GetComponent<SeedanceLocomotion>();
        if (s_hp == null) s_hp = s_ai.GetComponent<EnemyHealth>();
        if (s_pc == null) s_pc = UnityEngine.Object.FindObjectOfType<PlayerController>();
        return s_actor != null && s_loco != null && s_hp != null;
    }

    /// <summary>每帧采样：一次性状态很容易被 phase 定时错过，必须逐帧记。</summary>
    private static void Poll()
    {
        if (s_ai == null) return;
        NaiwaAI.State st = s_ai.CurState;
        if (st == NaiwaAI.State.Stance) SessionState.SetBool(K_SawStance, true);
        if (st == NaiwaAI.State.Dash) SessionState.SetBool(K_SawDash, true);
        if (st == NaiwaAI.State.Laugh) SessionState.SetBool(K_SawLaugh, true);
        if (s_loco != null && s_loco.LastClip == "Jump") SessionState.SetBool(K_SawJump, true);
        float rise = s_ai.transform.position.y - SessionState.GetFloat(K_StartY, s_ai.transform.position.y);
        if (rise > SessionState.GetFloat(K_MaxRise, 0f)) SessionState.SetFloat(K_MaxRise, rise);
    }

    private static void Tick()
    {
        if (!Armed || Phase < 0) return;
        if (Now - Start > 90.0) { Finish("TIMEOUT — 90 秒内没跑完"); return; }
        if (!EditorApplication.isPlaying) return;
        if (!EnsureRefs()) return;
        Poll();
        if ((float)Now < T0) return;

        switch (Phase)
        {
            case 0:
                // 玩家出生点就在 aggroRadius 内，Play 一跑 AI 就会起手并禁用巡逻。
                // 单独验巡逻 / 跳跃期间必须把索敌半径临时置 0 并强制回 Patrol；
                // 传送玩家不可靠（Rigidbody2D 会把 transform 拉回），关 aggro 才稳。
                SessionState.SetFloat(K_Aggro, s_ai.aggroRadius);
                s_ai.aggroRadius = 0f;
                s_ai.DebugForcePatrol();
                if (s_pc != null)
                    s_pc.transform.position = new Vector3(s_ai.transform.position.x - 30f,
                                                          s_pc.transform.position.y, 0f);
                SessionState.SetFloat(K_StartY, s_ai.transform.position.y);
                // 跳跃周期 7s 太长，验收期临时缩短（只改运行时实例，不动 prefab）
                if (s_loco != null) s_loco.jumpInterval = 1.2f;
                Log("初始化完成：aggro 临时 0 / 强制 Patrol / 跳跃周期 1.2s，起始 y="
                    + s_ai.transform.position.y.ToString("0.000"));
                T0 = (float)Now + 1.20f;
                Phase = 1;
                break;

            case 1:
            {
                string[] need = { "Idle", "Walk", "Run", "Stance", "Laugh", "Hurt", "Death" };
                string missing = "";
                foreach (string n in need) if (!s_actor.HasClip(n)) missing += n + " ";
                bool hasJump = s_actor.HasClip("Jump");
                Log("clips=" + s_actor.clips.Length + " 缺失(必需)=" + (missing == "" ? "无" : missing)
                    + " Jump=" + hasJump + " locomotion=" + (s_loco != null));
                if (missing != "") { Finish("FAIL — 缺必需 clip：" + missing); return; }
                if (s_loco == null) { Finish("FAIL — 没挂 SeedanceLocomotion，移动逻辑不存在"); return; }
                // 11-14 晚：用户反馈「突然又悬空」= 每 7s 一次的 realJump 自动跳（离地 0.657u），
                // 已把 Naiwa.prefab 的 realJump 关掉。Jump clip 仍保留，所以这里不能再按
                // 「有没有 Jump 素材」判 SKIP，必须看 realJump 开关；关闭时改为断言「无自动跳」。
                bool jumpEnabled = hasJump && s_loco != null && s_loco.realJump;
                SessionState.SetBool(K_SkipJump, !jumpEnabled);
                if (!jumpEnabled) Log("自动跳已关闭（realJump=false）或 Jump 素材未到位 → 跳跃项改验「无自动跳」");
                T0 = (float)Now + 1.60f;
                Phase = 2;
                break;
            }

            case 2:
                Log("巡逻累计行程=" + s_loco.TravelledDistance.ToString("0.000")
                    + " 折返=" + s_loco.TurnCount + " 当前clip=" + s_actor.CurrentClip);
                if (s_loco.TravelledDistance < 0.30f)
                { Finish("FAIL — 巡逻没有真实位移（移动逻辑没跑起来）"); return; }
                // 两种情况都给足 2.6s 观察窗口：开跳要抓到离地峰值，关跳要确认全程不弹起。
                T0 = (float)Now + 2.60f;
                Phase = 3;
                break;

            case 3:
                if (SessionState.GetBool(K_SkipJump, false))
                {
                    float noRise = SessionState.GetFloat(K_MaxRise, 0f);
                    bool sawAnyJump = SessionState.GetBool(K_SawJump, false);
                    // 判据只认「有没有播过 Jump clip」：realJump 一旦起跳必定 Play("Jump")。
                    // 相对起始 y 的峰值不能当判据 —— 巡逻走过地形台阶也会上升（11-14 实测 0.516u
                    // 但仍 Jump=False），拿它卡会测出「关掉自动跳却仍跳起来」的假 FAIL。
                    Log("真跳跃：自动跳已关闭 → 断言无自动跳  播过 Jump=" + sawAnyJump
                        + "  相对起始 y 峰值=" + noRise.ToString("0.000")
                        + "u（含巡逻地形高差，不作判据）");
                    if (sawAnyJump)
                    { Finish("FAIL — 关掉自动跳后仍播了 Jump clip（悬空回归）"); return; }
                }
                else
                {
                    float rise = SessionState.GetFloat(K_MaxRise, 0f);
                    bool sawJump = SessionState.GetBool(K_SawJump, false);
                    Log("真跳跃：最高离地=" + rise.ToString("0.000") + "u  播过 Jump=" + sawJump);
                    if (rise < 0.25f || !sawJump)
                    { Finish("FAIL — 没真正跳起来（rise / Jump clip 不满足）"); return; }
                }
                // 恢复索敌半径，触发 aggro → Stance → Dash → Laugh → Convert。
                // 玩家仍在附近（EnemySense.sightRadius=9），不用真的传送。
                s_ai.aggroRadius = SessionState.GetFloat(K_Aggro, 4.5f);
                // 传染是机会性的（依赖半径内恰好有别的单位），验收期临时放大到覆盖全场景，
                // 让 Convert 成为确定性断言；只改运行时实例，不动 prefab。
                s_ai.contagionRadius = 20f;
                s_ai.DebugForcePatrol();
                if (s_pc != null)
                    s_pc.transform.position = new Vector3(s_ai.transform.position.x + 2f,
                                                          s_pc.transform.position.y, 0f);
                // 左右对称布 4 个靶子：玩家传送会被 Rigidbody2D 拉回，突进方向不可预判，
                // 固定布一侧会测出「0 命中」的假失败（11-14 实测踩过）。
                // 断言时按 DashStartX→当前 x 的真实方向判断哪一侧在路线上。
                // queriesHitTriggers 显式打开，保证 trigger collider 会被 OverlapBoxAll 扫到。
                Physics2D.queriesHitTriggers = true;
                s_dummies.Clear();
                Vector3 p = s_ai.transform.position;
                s_dummies.Add(MakeDummy("NaiwaDashDummy_L2", new Vector3(p.x - 3.4f, p.y, 0f)));
                s_dummies.Add(MakeDummy("NaiwaDashDummy_L1", new Vector3(p.x - 1.6f, p.y, 0f)));
                s_dummies.Add(MakeDummy("NaiwaDashDummy_R1", new Vector3(p.x + 1.6f, p.y, 0f)));
                s_dummies.Add(MakeDummy("NaiwaDashDummy_R2", new Vector3(p.x + 3.4f, p.y, 0f)));
                Log("恢复 aggro=" + s_ai.aggroRadius.ToString("0.0")
                    + "，路线靶子 4 个（±1.6u / ±3.4u），等待状态机链路");
                // 11-14 放慢后 Stance 1.5s + Dash 0.55s + Laugh 3s ≈ 5.05s；
                // 窗口 5.8s 够跑完一次链路，又不会让第二次起手把「路线外」判断搅乱。
                T0 = (float)Now + 5.80f;
                Phase = 4;
                break;

            case 4:
            {
                bool st = SessionState.GetBool(K_SawStance, false);
                bool da = SessionState.GetBool(K_SawDash, false);
                bool la = SessionState.GetBool(K_SawLaugh, false);
                Log("状态机：Stance=" + st + " Dash=" + da + " Laugh=" + la
                    + " 切换次数=" + s_ai.Transitions + " 同化次数=" + s_ai.Conversions
                    + " 当前态=" + s_ai.CurState);
                if (!st || !la) { Finish("FAIL — 没走完 Stance→…→Laugh 链路"); return; }
                if (s_ai.Transitions < 3) { Finish("FAIL — 状态切换次数不足，可能卡在单一状态"); return; }
                if (s_ai.Conversions <= 0)
                { Finish("FAIL — Convert 传染没命中任何目标（半径已临时放大到 20u）"); return; }

                float dx = s_ai.transform.position.x - s_ai.DashStartX;
                bool toRight = dx >= 0f;
                int onRoute = 0, offRoute = 0;
                string names = "";
                for (int i = 0; i < s_dummies.Count; i++)
                {
                    EnemyHealth d = s_dummies[i];
                    if (d == null || d.hp >= d.maxHp - 0.01f) continue;
                    bool left = d.name.Contains("_L");
                    if (left != toRight) onRoute++; else offRoute++;
                    names += d.name.Replace("NaiwaDashDummy_", "") + " ";
                }
                Log("突进重击：方向=" + (toRight ? "右" : "左")
                    + " 位移=" + Mathf.Abs(dx).ToString("0.00") + "u"
                    + " 累计命中=" + s_ai.DashHits
                    + " 路线内靶子=" + onRoute + "/2 路线外误伤=" + offRoute
                    + " 掉血=[" + names.Trim() + "]");
                if (s_ai.DashHits < 2)
                { Finish("FAIL — 突进重击没打到路线上的多个目标（DashHits < 2）"); return; }
                if (onRoute < 2)
                { Finish("FAIL — 突进路线上的靶子没有全部掉血（不是「路线上所有」）"); return; }
                T0 = (float)Now + 0.10f;
                Phase = 5;
                break;
            }

            case 5:
                s_hp.ApplyDamage(1f);
                Log("受击后 clip=" + s_actor.CurrentClip + "（应为 Hurt）");
                if (s_actor.CurrentClip != "Hurt")
                { Finish("FAIL — 受击没播 Hurt（被巡逻组件抢走或缺表）"); return; }
                T0 = (float)Now + 0.60f;
                Phase = 6;
                break;

            case 6:
                s_hp.Die();
                Log("死亡后 clip=" + s_actor.CurrentClip + "（应为 Death）");
                if (s_actor.CurrentClip != "Death")
                { Finish("FAIL — 死亡没播 Death"); return; }
                bool skipped = SessionState.GetBool(K_SkipJump, false);
                Finish("PASS（" + s_actor.clips.Length + " 条 clip / 巡逻真位移 / "
                       + (skipped ? "无自动跳 / " : "真跳跃 / ")
                       + "状态机链路 / 突进路线重击 / 受击 / 死亡）"
                       + (skipped ? " ※realJump=false，按「无自动跳」验收" : ""));
                break;
        }
    }

    private static void Finish(string verdict)
    {
        Log(verdict);
        Log("VERDICT: " + verdict);
        Armed = false;
        Phase = -1;
        if (Application.isBatchMode) EditorApplication.Exit(verdict.StartsWith("PASS") ? 0 : 1);
    }
}
