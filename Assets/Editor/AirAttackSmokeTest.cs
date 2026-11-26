using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 空中攻击 S / M / D 档实机冒烟测试（临时验收件，不影响正常游戏）。
///
/// 命令行启动：
///   Unity.exe -batchmode -projectPath "..." -executeMethod AirAttackSmokeTest.RunFromCLI
/// 也可在编辑器菜单 Tools / Air Attack / Smoke Test 手动跑。
///
/// 验收序列（D 档）：
///   一段跳 → 真·二段跳（次数应刷新）→ 空中起手 AirSlash
///   → 起手 / 判定段采样 → 取消窗口内接第二刀 AirSlash2 → 收招退出
///   → 落地归还 → 地面三段回归（不能误进 AirSlash）
///   → 传送到 flying=true 的投弹手旁，第一刀 / 第二刀都要真实打掉血。
/// 结果逐行写 Library/air_attack_smoke.txt（本环境控制台日志读不出来，一律落盘）。
///
/// 注意：进入 Play 会域重载，静态字段全清。所以状态一律存 SessionState，
/// 计时用 EditorApplication.timeSinceStartup（域重载不重置），日志逐行 append。
/// </summary>
[InitializeOnLoad]
public static class AirAttackSmokeTest
{
    private const string ScenePath = "Assets/Scenes/World_Demo.unity";
    private const string OutPath = "Library/air_attack_smoke.txt";
    private const string K_Armed = "AirSmoke.Armed";
    private const string K_Phase = "AirSmoke.Phase";
    private const string K_T0 = "AirSmoke.T0";
    private const string K_Start = "AirSmoke.Start";
    private const string K_ChainTry = "AirSmoke.ChainTry";
    private const string K_Wait2 = "AirSmoke.Wait2";
    private const string K_Wait7 = "AirSmoke.Wait7";
    private const string K_T7 = "AirSmoke.T7";
    private const string K_SawAirSlash = "AirSmoke.SawAirSlash";
    private const string K_JcWait = "AirSmoke.JcWait";
    private const string K_Hp0 = "AirSmoke.Hp0";
    private const string K_Hp1 = "AirSmoke.Hp1";
    private const string K_NaiwaAggro = "AirSmoke.NaiwaAggro";

    private static PlayerController s_pc;
    private static LightAttackCombo s_light;
    private static Animator s_anim;
    private static EnemyHealth s_bomberHp;
    private static SeedanceBrain s_bomber;
    private static NaiwaAI s_naiwa;

    static AirAttackSmokeTest()
    {
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    private static double Now { get { return EditorApplication.timeSinceStartup; } }
    private static bool Armed { get { return SessionState.GetBool(K_Armed, false); } set { SessionState.SetBool(K_Armed, value); } }
    private static int Phase { get { return SessionState.GetInt(K_Phase, 0); } set { SessionState.SetInt(K_Phase, value); } }
    private static float T0 { get { return SessionState.GetFloat(K_T0, 0f); } set { SessionState.SetFloat(K_T0, value); } }
    private static float Start { get { return SessionState.GetFloat(K_Start, 0f); } set { SessionState.SetFloat(K_Start, value); } }

    [MenuItem("Tools/Air Attack/Smoke Test")]
    public static void RunFromCLI()
    {
        try { File.WriteAllText(OutPath, ""); }
        catch (Exception e) { Debug.LogError("[AirSmoke] 清空结果文件失败: " + e); }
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
        catch (Exception e) { Debug.LogError("[AirSmoke] 写日志失败: " + e); }
        Debug.Log("[AirSmoke] " + msg);
    }

    private static bool EnsureRefs()
    {
        if (s_pc == null) s_pc = UnityEngine.Object.FindObjectOfType<PlayerController>();
        if (s_pc == null) return false;
        if (s_light == null) s_light = s_pc.GetComponent<LightAttackCombo>();
        if (s_anim == null) s_anim = s_pc.GetComponent<Animator>();
        if (s_naiwa == null) s_naiwa = UnityEngine.Object.FindObjectOfType<NaiwaAI>();
        return s_light != null && s_anim != null;
    }

    private static void Tick()
    {
        if (!Armed || Phase < 0) return;
        if (Now - Start > 60.0) { Finish("TIMEOUT — 60 秒内没跑完"); return; }
        if (!EditorApplication.isPlaying) return;
        if (!EnsureRefs()) return;

        int phase = Phase;
        if (phase == 0)
        {
            Log("主角就绪（PlayerController + LightAttackCombo + Animator），等 1.2s 让场景稳定");
            T0 = (float)Now + 1.2f;
            Phase = 1;
            return;
        }
        if (Now < T0) return;

        switch (phase)
        {
            case 1:
                Log(string.Format("配置：useAirSlash={0} enableAirCombo={1} airSlash.Total={2:0.000} airSlash2.Total={3:0.000} "
                    + "maxAirJumps={4} useFallAnimation={5} allowAirJumpCancel={6}",
                    s_light.useAirSlash, s_light.enableAirCombo, s_light.airSlash.Total, s_light.airSlash2.Total,
                    s_pc.maxAirJumps, s_pc.useFallAnimation, s_pc.allowAirJumpCancel));
                if (!s_light.useAirSlash || !s_light.enableAirCombo)
                { Finish("FAIL — D 档开关没生效（场景实例默认值丢失）"); return; }
                if (Mathf.Abs(s_light.airSlash2.Total - 0.516f) > 0.02f)
                { Finish("FAIL — airSlash2 数值与 Clip 时长不对齐"); return; }
                // 11-14：奶蛙新增「突进路线重击」后，玩家出生点(x≈22.26)就在
                // 奶蛙(x≈25.99) 的 aggro 4.5u 内，起手会把主角打进 HeavyHit，
                // 让 Phase 9 地面起手被拒。与 NaiwaSmokeTest 同款隔离：只压运行时
                // aggro + 强制巡逻，不动 prefab，Finish 时恢复（手动体验照常能被打）。
                if (s_naiwa != null)
                {
                    SessionState.SetFloat(K_NaiwaAggro, s_naiwa.aggroRadius);
                    s_naiwa.aggroRadius = 0f;
                    s_naiwa.DebugForcePatrol();
                    Log("隔离奶蛙 AI（aggro 临时 0 + 强制巡逻），避免突进重击打断主角空战");
                }
                s_pc.DebugLaunch(16f);
                Log("DebugLaunch(16) 已发（一段跳）");
                // 等 0.25s：CheckGrounded 真正离地后再按二段跳
                T0 = (float)Now + 0.25f;
                Phase = 2;
                break;

            case 2:
                Sample("一段跳");
                if (s_pc.IsGrounded) { Finish("FAIL — 弹起后仍在地面，测不到空中"); return; }
                s_pc.DebugAirJump();
                Log("DebugAirJump() 已发（真·二段跳）");
                T0 = (float)Now + 0.10f;
                Phase = 3;
                break;

            case 3:
                Sample("二段跳后");
                if (s_pc.IsGrounded) { Finish("FAIL — 二段跳后掉回地面"); return; }
                if (!s_light.DebugAirSlotAvailable())
                { Finish("FAIL — 二段跳没刷新空中起手次数（OnAirJump 缺失）"); return; }
                if (InAirSlash()) { Finish("FAIL — 二段跳的 TriggerJump 残留抢进了 AirSlash"); return; }
                bool started = s_light.DebugStartAttack();
                Log("二段跳后 DebugStartAttack -> " + started + "（IsAirStep=" + s_light.IsAirStep + "）");
                if (!started) { Finish("FAIL — 二段跳后空中起手被拒"); return; }
                if (s_light.DebugAirSlotAvailable())
                { Finish("FAIL — 空中起手没占用次数锁"); return; }
                SessionState.SetInt(K_ChainTry, 0);
                SessionState.SetBool(K_SawAirSlash, false);
                T0 = 0f;      // 不按 wall-clock 等：批处理下一次 Log 就要 ~0.05s，会错过取消窗口
                Phase = 4;
                break;

            case 4:
                // 逐帧轮询第一刀的取消窗口（0.167~0.250s）。这里**不能**每次都写日志，
                // 也不能用 Now + 固定延时：批处理里 Log 的 IO 一帧就吃掉大半个窗口。
                int tries = SessionState.GetInt(K_ChainTry, 0) + 1;
                SessionState.SetInt(K_ChainTry, tries);
                // AnyState 转换有 1~3 帧延迟，不能在起手第 4 帧就判「没进 AirSlash」，
                // 改记录「曾经真进过」，到第二刀阶段再回过头验收。
                if (InAirSlash()) SessionState.SetBool(K_SawAirSlash, true);
                bool chained = s_light.DebugChainNext();
                if (chained)
                {
                    Log("取消窗口内接上第二刀（第 " + tries + " 次轮询，progress="
                        + s_light.StepProgress01.ToString("0.000") + "）");
                    SessionState.SetInt(K_Wait2, 0);
                    T0 = 0f;
                    Phase = 6;
                    return;
                }
                if (tries > 120 || !s_light.IsAttacking)
                { Finish("FAIL — 空中二连斩接不上（取消窗口没命中，tries=" + tries
                    + " sawAirSlash=" + SessionState.GetBool(K_SawAirSlash, false) + "）"); return; }
                T0 = 0f;
                break;

            case 6:
                // 等 StartStep(1) 真正执行（缓冲在第一刀 CancelPoint 才交棒）+ AnyState 转换落地
                if (s_light.CurrentStep == 1 && InAirSlash2() && s_light.IsAttacking)
                {
                    Sample("第二刀");
                    Log("CurrentStep=" + s_light.CurrentStep + " inAirSlash2=" + InAirSlash2());
                    if (!SessionState.GetBool(K_SawAirSlash, false) && !InAirSlash())
                    { Finish("FAIL — 二段跳后 AirSlash 从未真正进入（TriggerJump 残留抢状态）"); return; }
                    Log("二段跳后 AirSlash 确实播过（sawAirSlash=True）");
                    // 旧版 wall-clock 0.5s 定时：airSlash2 clip Total≈0.516s，
                    // 批处理侥幸 PASS、编辑器通道稳定卡在边界 → 交给 Phase 7 逐帧轮询。
                    SessionState.SetInt(K_Wait7, 0);
                    SessionState.SetFloat(K_T7, (float)Now);
                    T0 = 0f;
                    Phase = 7;
                    return;
                }
                int w2 = SessionState.GetInt(K_Wait2, 0) + 1;
                SessionState.SetInt(K_Wait2, w2);
                if (w2 > 120 || !s_light.IsAttacking)
                { Finish("FAIL — 没切进 AirSlash2（Trigger / 状态白名单 / StartStep(1)，等待帧=" + w2 + "）"); return; }
                T0 = 0f;
                break;

            case 7:
            {
                // 逐帧等「逻辑收招 + Animator 退出 AirSlash*」，不用 wall-clock 定时撞
                // clip 边界（一次 Log 的 IO 就能把 0.5s 窗口吃穿）。
                bool done = !s_light.IsAttacking && !InAirSlash() && !InAirSlash2();
                int w = SessionState.GetInt(K_Wait7, 0) + 1;
                SessionState.SetInt(K_Wait7, w);
                if (done)
                {
                    Sample("收招后");
                    Log("收招等待帧=" + w + "（逐帧轮询，非定时）");
                    T0 = (float)Now + 0.80f;
                    Phase = 8;
                    return;
                }
                // 超时用真实时间兜底：EditorApplication.update 在编辑器 Play 下可达 300+fps，
                // 「180 帧」其实只有 ~0.55s，比 airSlash2 clip 还短，会误判成没收招。
                float elapsed = (float)Now - SessionState.GetFloat(K_T7, 0f);
                if (elapsed > 3.0f)
                {
                    Sample("收招超时");
                    Finish("FAIL — 空中二连斩 3.0s 内没收招 / 没退出 AirSlash 状态（elapsed="
                           + elapsed.ToString("0.00") + "s, 帧=" + w + "）");
                    return;
                }
                T0 = 0f;
                break;
            }

            case 8:
                Sample("落地后");
                if (!s_pc.IsGrounded || !s_light.DebugAirSlotAvailable() || s_light.AirAttackUsed)
                { Finish("FAIL — 落地后空中次数未归还"); return; }
                T0 = (float)Now + 0.10f;
                Phase = 9;
                break;

            // 回归：D 档改了共用的 StartStep / Trigger 分流，确认地面三段没被串线
            case 9:
                bool groundStarted = s_light.DebugStartAttack();
                Log("地面 DebugStartAttack -> " + groundStarted + "（应为 True）");
                if (!groundStarted) { Finish("FAIL — 地面轻攻击起手被 D 档改动误伤"); return; }
                T0 = (float)Now + 0.12f;
                Phase = 10;
                break;

            case 10:
                Sample("地面起手后");
                var stGround = s_anim.GetCurrentAnimatorStateInfo(0);
                bool isL1 = stGround.IsName("LightAttack1_Right") || stGround.IsName("LightAttack1_Left")
                         || stGround.IsName("Light1_Right") || stGround.IsName("Light1_Left");
                Log("地面状态 Light1_*=" + isL1 + " 误进 AirSlash=" + InAirSlash());
                if (!isL1 || InAirSlash())
                { Finish("FAIL — 地面起手没进 Light1（Trigger 串线）"); return; }
                T0 = (float)Now + 0.90f;
                Phase = 11;
                break;

            // ---- 打飞行单位：传送到 flying=true 的投弹手旁，真打掉血 ----
            case 11:
                if (s_light.IsAttacking) { Finish("FAIL — 地面攻击没结束，无法进入飞行单位验收"); return; }
                FindBomber();
                if (s_bomberHp == null) { Finish("FAIL — 场景里找不到 flying=true 的投弹手"); return; }
                float hp0 = s_bomberHp.hp;
                SessionState.SetFloat(K_Hp0, hp0);
                TeleportNearBomber(2f);
                Log("传送到投弹手旁，HP=" + hp0.ToString("0.#") + "（第一刀斜下斩）");
                T0 = (float)Now + 0.12f;
                Phase = 12;
                break;

            case 12:
                Sample("飞行单位起手前");
                if (s_pc.IsGrounded) { Finish("FAIL — 传送后仍在地面，测不到空中斩"); return; }
                bool flyStart = s_light.DebugStartAttack();
                Log("对飞行单位 DebugStartAttack -> " + flyStart);
                if (!flyStart) { Finish("FAIL — 对飞行单位起手被拒"); return; }
                T0 = (float)Now + 0.28f;
                Phase = 13;
                break;

            case 13:
                float hp1 = s_bomberHp.hp;
                SessionState.SetFloat(K_Hp1, hp1);
                Sample("第一刀判定后");
                Log("投弹手 HP " + SessionState.GetFloat(K_Hp0, 0f).ToString("0.#") + " -> " + hp1.ToString("0.#"));
                if (hp1 >= SessionState.GetFloat(K_Hp0, 0f) - 0.01f)
                { Finish("FAIL — 空中斜下斩判定盒够不到飞行单位"); return; }
                T0 = (float)Now + 0.55f;
                Phase = 14;
                break;

            case 14:
                if (s_light.IsAttacking) { T0 = (float)Now + 0.20f; return; }
                TeleportNearBomber(2f);
                Log("再次传送，准备单独验收第二刀横扫（飞行单位判定盒上抬）");
                T0 = (float)Now + 0.12f;
                Phase = 15;
                break;

            case 15:
                if (s_pc.IsGrounded) { Finish("FAIL — 第二次传送后仍在地面"); return; }
                bool flyStart2 = s_light.DebugStartAirSlash2();
                Log("对飞行单位 DebugStartAirSlash2 -> " + flyStart2 + "（CurrentStep=" + s_light.CurrentStep + "）");
                if (!flyStart2) { Finish("FAIL — 第二刀单独起手被拒"); return; }
                T0 = (float)Now + 0.25f;
                Phase = 16;
                break;

            case 16:
                float hp2 = s_bomberHp.hp;
                Sample("第二刀判定后");
                Log("投弹手 HP " + SessionState.GetFloat(K_Hp1, 0f).ToString("0.#") + " -> " + hp2.ToString("0.#"));
                if (hp2 >= SessionState.GetFloat(K_Hp1, 0f) - 0.01f)
                { Finish("FAIL — 空中横扫判定盒够不到飞行单位"); return; }
                T0 = (float)Now + 0.10f;
                Phase = 17;
                break;

            // ---- jump-cancel：空中斩进行中按二段跳，应立刻收招并归还次数 ----
            case 17:
                if (s_light.IsAttacking) { T0 = (float)Now + 0.12f; return; }
                TeleportNearBomber(10f);
                SessionState.SetInt(K_JcWait, 0);
                Log("准备 jump-cancel 验收（重新弹起）");
                T0 = (float)Now + 0.12f;
                Phase = 18;
                break;

            case 18:
                if (s_pc.IsGrounded) { Finish("FAIL — jump-cancel 前掉回地面"); return; }
                bool jcStart = s_light.DebugStartAttack();
                Log("jump-cancel 前置起手 -> " + jcStart);
                if (!jcStart) { Finish("FAIL — jump-cancel 前置起手被拒"); return; }
                T0 = (float)Now + 0.05f;
                Phase = 19;
                break;

            case 19:
                Log("jump-cancel 前：attacking=" + s_light.IsAttacking + " airSlot=" + s_light.DebugAirSlotAvailable());
                bool cancelled = s_pc.DebugJumpCancel();
                Log("DebugJumpCancel -> " + cancelled + "；收招后 attacking=" + s_light.IsAttacking
                    + " airSlot=" + s_light.DebugAirSlotAvailable()
                    + " grounded=" + s_pc.IsGrounded);
                if (!cancelled) { Finish("FAIL — jump-cancel 分支没触发（次数用尽 / 开关关闭）"); return; }
                if (s_light.IsAttacking) { Finish("FAIL — jump-cancel 后仍在攻击中"); return; }
                if (!s_light.DebugAirSlotAvailable())
                { Finish("FAIL — jump-cancel 后没归还空中起手次数"); return; }
                Finish("PASS（二段跳空中斩 + 空中二连斩 + 飞行单位命中 + jump-cancel + 地面三段回归）");
                break;
        }
    }

    private static void FindBomber()
    {
        foreach (var b in UnityEngine.Object.FindObjectsOfType<SeedanceBrain>())
        {
            if (b == null || !b.flying) continue;
            var hp = b.GetComponent<EnemyHealth>();
            if (hp == null) continue;
            s_bomber = b;
            s_bomberHp = hp;
            return;
        }
    }

    private static void TeleportNearBomber(float vy)
    {
        if (s_bomber == null) return;
        Vector3 p = s_bomber.transform.position;
        s_pc.transform.position = new Vector3(p.x - 1.0f, p.y - 0.35f, 0f);
        var rb = s_pc.GetComponent<Rigidbody2D>();
        if (rb != null) rb.velocity = Vector2.zero;
        s_light.DebugResetAirSlot();
        s_pc.DebugLaunch(vy);
    }

    private static string Vy()
    {
        var rb = s_pc != null ? s_pc.GetComponent<Rigidbody2D>() : null;
        return rb == null ? "n/a" : rb.velocity.y.ToString("0.00");
    }

    private static bool InAirSlash()
    {
        int h = s_anim.GetCurrentAnimatorStateInfo(0).shortNameHash;
        return h == Animator.StringToHash("AirSlash_Right") || h == Animator.StringToHash("AirSlash_Left");
    }

    private static bool InAirSlash2()
    {
        int h = s_anim.GetCurrentAnimatorStateInfo(0).shortNameHash;
        return h == Animator.StringToHash("AirSlash2_Right") || h == Animator.StringToHash("AirSlash2_Left");
    }

    private static void Sample(string tag)
    {
        var st = s_anim.GetCurrentAnimatorStateInfo(0);
        int h = st.shortNameHash;
        bool inLight = h == Animator.StringToHash("LightAttack1_Right") || h == Animator.StringToHash("LightAttack1_Left")
                    || h == Animator.StringToHash("LightAttack2_Right") || h == Animator.StringToHash("LightAttack2_Left")
                    || h == Animator.StringToHash("LightAttack3_Right") || h == Animator.StringToHash("LightAttack3_Left")
                    || h == Animator.StringToHash("Light1_Right") || h == Animator.StringToHash("Light1_Left")
                    || h == Animator.StringToHash("Light2_Right") || h == Animator.StringToHash("Light2_Left")
                    || h == Animator.StringToHash("Light3_Right") || h == Animator.StringToHash("Light3_Left")
                    || InAirSlash() || InAirSlash2();
        var clips = s_anim.GetCurrentAnimatorClipInfo(0);
        string clipName = clips != null && clips.Length > 0 && clips[0].clip != null ? clips[0].clip.name : "no-clip";
        Log(string.Format("{0}: state={1}({2}) inLight={3} speed={4:0.00} norm={5:0.000} vy={6} grounded={7} attacking={8} airUsed={9} step={10}",
            tag, clipName, h, inLight, s_anim.speed, st.normalizedTime, Vy(),
            s_pc.IsGrounded, s_light.IsAttacking, s_light.AirAttackUsed, s_light.CurrentStep));
    }

    private static void Finish(string verdict)
    {
        Log(verdict);
        Log("VERDICT: " + verdict);
        Armed = false;
        Phase = -1;
        // 恢复奶蛙索敌：手动体验手感时，突进重击照常生效。
        if (s_naiwa != null)
            s_naiwa.aggroRadius = SessionState.GetFloat(K_NaiwaAggro, 4.5f);
        // 保持 Play 不退出：验收完可以直接按 空格 + J 手动体验手感
        if (Application.isBatchMode) EditorApplication.Exit(verdict.StartsWith("PASS") ? 0 : 1);
    }
}
