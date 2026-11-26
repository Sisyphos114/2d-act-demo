using UnityEditor;
using UnityEngine;

/// <summary>
/// 卡肉（hitstop）参数同步（幂等）。
///
/// **为什么需要这个菜单**：`LightAttackCombo.steps` / `AttackSpec[]` / 各类 `public float`
/// 一旦被场景或 prefab 序列化，就是一份**副本**——改代码里的默认值 Inspector 不会跟着变。
/// 本项目已经踩过同样的坑（`EnemyAIBind` 招式表「为空才填」导致改完判定盒游戏里毫无变化）。
///
/// 所以调卡肉参数的流程固定为：
///   ① 改这个文件里的基准值（以及 RaiderBrain / GoblinBrain 里的 AttackSpec.hitstop）
///   ② 跑 `Tools/战斗/同步卡肉参数（幂等）`
///   ③ 跑 `Tools/敌人/5 - 接入战斗AI（幂等）` 同步敌人招式表
///
/// 菜单：Tools/战斗/同步卡肉参数（幂等） / Tools/战斗/检查卡肉配置
/// </summary>
public static class CombatTuning
{
    // ---------- 基准值（真源写在这里，改完跑菜单） ----------
    // 用户口径：玩家打中怪物 1/10 秒；被精英怪特殊技能命中 1/10 ~ 1/4 秒。
    private const float LightL1 = 0.10f;   // 上挑
    private const float LightL2 = 0.10f;   // 下劈
    private const float LightL3 = 0.16f;   // 横斩（终结技，比普攻更重）
    private const float StrikeHeavy = 0.15f;   // 蓄力重击

    private const float HurtMin = 0.08f;   // 玩家挨小伤害的保底
    private const float HurtMax = 0.25f;   // 玩家挨大伤害的上限
    private const float HurtDmgLow = 10f;
    private const float HurtDmgHigh = 30f;

    [MenuItem("Tools/战斗/同步卡肉参数（幂等）", false, 20)]
    public static void Sync()
    {
        GameObject hero = GameObject.Find("Hero");
        if (hero == null) hero = GameObject.FindGameObjectWithTag("Player");
        if (hero == null) { Debug.LogError("[CombatTuning] 场景里找不到 Hero"); return; }

        int changed = 0;

        LightAttackCombo lac = hero.GetComponent<LightAttackCombo>();
        if (lac != null && lac.steps != null && lac.steps.Length >= 3)
        {
            changed += SetStep(lac.steps[0], LightL1);
            changed += SetStep(lac.steps[1], LightL2);
            changed += SetStep(lac.steps[2], LightL3);
            EditorUtility.SetDirty(lac);
        }

        PlayerController pc = hero.GetComponent<PlayerController>();
        if (pc != null && !Mathf.Approximately(pc.strikeHitstop, StrikeHeavy))
        {
            pc.strikeHitstop = StrikeHeavy;
            EditorUtility.SetDirty(pc);
            changed++;
        }

        PlayerStatusSim st = hero.GetComponent<PlayerStatusSim>();
        if (st != null)
        {
            st.hurtHitstop = HurtMin;
            st.hurtHitstopMax = HurtMax;
            st.hurtHitstopDamageLow = HurtDmgLow;
            st.hurtHitstopDamageHigh = HurtDmgHigh;
            EditorUtility.SetDirty(st);
        }

        PenguinNPCAI pg = Object.FindObjectOfType<PenguinNPCAI>();
        if (pg != null)
        {
            pg.kickHitstop = 0.18f;
            EditorUtility.SetDirty(pg);
        }

        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(hero.scene);
        Debug.Log("[CombatTuning] 卡肉同步完成：改动 " + changed + " 处。"
            + " 轻攻击 L1/L2/L3 = " + LightL1 + "/" + LightL2 + "/" + LightL3
            + "，蓄力重击 = " + StrikeHeavy
            + "，受伤分级 " + HurtMin + "~" + HurtMax
            + "（" + HurtDmgLow + "~" + HurtDmgHigh + " 伤害线性插值）"
            + "，企鹅飞踢 = 0.18。"
            + "⚠️ 敌人招式（横扫/冲撞/跳砸/突刺）走 AttackSpec.hitstop，"
            + "改完要再跑 Tools/敌人/5 - 接入战斗AI（幂等）");
    }

    private static int SetStep(LightAttackCombo.Step s, float v)
    {
        if (s == null) return 0;
        if (Mathf.Approximately(s.hitstop, v)) return 0;
        s.hitstop = v;
        return 1;
    }

    [MenuItem("Tools/战斗/检查卡肉配置", false, 21)]
    public static void Verify()
    {
        System.Text.StringBuilder sb = new System.Text.StringBuilder();
        sb.AppendLine("=== 卡肉（hitstop）配置检查 ===");

        GameObject hero = GameObject.Find("Hero");
        if (hero == null) { Debug.LogError("[CombatTuning] 找不到 Hero"); return; }

        LightAttackCombo lac = hero.GetComponent<LightAttackCombo>();
        if (lac != null)
        {
            for (int i = 0; i < lac.steps.Length; i++)
                sb.AppendLine("  轻攻击 L" + (i + 1) + " " + lac.steps[i].name
                    + "：伤害 " + lac.steps[i].damage + "  卡肉 " + lac.steps[i].hitstop.ToString("0.000") + "s");
        }

        PlayerController pc = hero.GetComponent<PlayerController>();
        if (pc != null) sb.AppendLine("  蓄力重击：" + pc.strikeHitstop.ToString("0.000") + "s");

        PlayerStatusSim st = hero.GetComponent<PlayerStatusSim>();
        if (st != null)
            sb.AppendLine("  玩家受伤：兜底 " + st.hurtHitstop.ToString("0.000")
                + "s → 上限 " + st.hurtHitstopMax.ToString("0.000")
                + "s（伤害 " + st.hurtHitstopDamageLow + "~" + st.hurtHitstopDamageHigh + " 插值）");

        PenguinNPCAI pg = Object.FindObjectOfType<PenguinNPCAI>();
        sb.AppendLine("  企鹅飞踢：" + (pg != null ? pg.kickHitstop.ToString("0.000") + "s" : "场景中无企鹅"));

        // 敌人招式
        RaiderBrain rb = Object.FindObjectOfType<RaiderBrain>();
        if (rb != null)
            for (int i = 0; i < rb.attacks.Length; i++)
                sb.AppendLine("  掠夺者 " + rb.attacks[i].name + "：伤害 " + rb.attacks[i].damage
                    + "  卡肉 " + rb.attacks[i].hitstop.ToString("0.000") + "s");
        GoblinBrain gb = Object.FindObjectOfType<GoblinBrain>();
        if (gb != null)
            for (int i = 0; i < gb.attacks.Length; i++)
                sb.AppendLine("  哥布林 " + gb.attacks[i].name + "：伤害 " + gb.attacks[i].damage
                    + "  卡肉 " + gb.attacks[i].hitstop.ToString("0.000") + "s");

        sb.AppendLine("  Time.timeScale = " + Time.timeScale.ToString("0.00")
            + (Mathf.Approximately(Time.timeScale, 1f) ? "" : "  ⚠️ 不是 1，检查是否残留冻结"));
        Debug.Log(sb.ToString());
    }
}
