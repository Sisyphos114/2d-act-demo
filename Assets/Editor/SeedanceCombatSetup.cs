using System.Text;
using UnityEngine;
using UnityEditor;

/// <summary>
/// 给「骨架期」的 Seedance 角色配通用战斗 AI（2026-11-27）。
///
/// 为什么需要这个菜单：
///   这批角色（浣熊 / 骷髅兵 / 骷髅法师 / 狼人 / 兽人弩手 / 石像魔）接进场景后一直挂着
///   `SeedanceBrain`，但那条大脑是武士专用的 —— 它的 fullAI 只在「Heavy + Tsuki + Hurt」
///   三条 clip 同时在时自动打开。这些角色没有那套刀法 clip，于是 fullAI 恒为 false，
///   `Decide()` 永远返回 Hold：**只翻朝向，永远不出招**，前摇星辉也不会亮。
///
/// 本菜单做三件事（幂等，可以反复跑）：
///   1. 摘掉 prefab 上的 SeedanceBrain，换成 SeedanceCombatBrain；
///   2. 按角色写招式参数（伤害 / 够到距离 / 接触帧比例 / 连段 / 射程）；
///   3. 补 AttackTelegraph 组件（运行时基类也会自动挂，这里写进 prefab 便于 Inspector 调）。
///
/// 菜单：
///   Tools/敌人/12 - 新角色战斗 AI（幂等）
///   Tools/敌人/13 - 校验新角色战斗 AI（只读）
/// </summary>
public static class SeedanceCombatSetup
{
    private const string PrefabDir = "Assets/Prefabs/";

    private class Cfg
    {
        public string prefab;
        public bool ranged;
        public bool useBolt;

        public string[] clips = new string[0];
        public float damage = 8f;
        public float reach = 1.2f;
        public float cooldown = 1.6f;
        public float windupHold = 0.10f;
        public float contact = 0.55f;
        public float hitHeightMul = 0.92f;

        public float walkSpeed = 1.8f;
        public float chaseRadius = 9f;
        public float patrolHalf = 2.0f;
        public float keepMin = 3.4f;
        public float keepMax = 7.5f;
        public float projectileSpeed = 13f;

        public string persona = "brute";
        /// <summary>轻招星辉尺寸（身高倍数）</summary>
        public float lightSpan = 1.10f;
        /// <summary>重招星辉尺寸（身高倍数）</summary>
        public float heavySpan = 1.35f;
        /// <summary>星辉绝对尺寸上限（世界单位）</summary>
        public float maxTelegraph = 1.70f;
        public Color lightColor = new Color(0.45f, 0.88f, 1f, 1f);

        public SeedanceCombatBrain.ClipTune[] tunes = new SeedanceCombatBrain.ClipTune[0];
        public SeedanceCombatBrain.ChainRule[] chains = new SeedanceCombatBrain.ChainRule[0];
    }

    [MenuItem("Tools/敌人/12 - 新角色战斗 AI（幂等）")]
    public static void BuildMenu()
    {
        Debug.Log(Build());
    }

    /// <summary>
    /// 只重建一个角色。全量表会把 6 个已验收角色的 prefab 全部重写一遍 ——
    /// 改单个角色的手感参数时不要动别人的序列化数据。
    /// </summary>
    [MenuItem("Tools/敌人/12b - 只重建狼人战斗 AI")]
    public static void BuildWerewolfMenu() { Debug.Log(RebuildOnly("Werewolf")); }

    /// <summary>批处理入口：Unity.exe -executeMethod SeedanceCombatSetup.BuildWerewolfBatch</summary>
    public static void BuildWerewolfBatch() { Debug.Log(RebuildOnly("Werewolf")); }

    public static string RebuildOnly(string key)
    {
        foreach (Cfg c in Configs())
        {
            if (c.prefab != key) continue;
            string r = Apply(c);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            return "[只重建 " + key + "]\n" + r;
        }
        return "[只重建] 找不到配置：" + key;
    }

    public static string Build()
    {
        StringBuilder sb = new StringBuilder("[新角色战斗 AI] 写入 prefab\n");

        foreach (Cfg c in Configs())
            sb.AppendLine(Apply(c));

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return sb.ToString();
    }

    private static string Apply(Cfg c)
    {
        string path = PrefabDir + c.prefab + ".prefab";
        GameObject contents = PrefabUtility.LoadPrefabContents(path);
        if (contents == null) return "  ✗ " + c.prefab + "：找不到 prefab";

        // ① 摘掉武士专用大脑（一个对象只能有一个 EnemyAgentBase）
        SeedanceBrain old = contents.GetComponent<SeedanceBrain>();
        if (old != null) Object.DestroyImmediate(old, true);

        // ② 通用战斗大脑
        SeedanceCombatBrain brain = contents.GetComponent<SeedanceCombatBrain>();
        if (brain == null) brain = contents.AddComponent<SeedanceCombatBrain>();

        brain.style = c.ranged ? SeedanceCombatBrain.CombatStyle.Ranged : SeedanceCombatBrain.CombatStyle.Melee;
        brain.useBolt = c.useBolt;
        brain.attackClips = c.clips;
        brain.attackDamage = c.damage;
        brain.attackReach = c.reach;
        brain.attackCooldown = c.cooldown;
        brain.windupHold = c.windupHold;
        brain.contactRatio = c.contact;
        brain.hitHeightMul = c.hitHeightMul;
        brain.keepMin = c.keepMin;
        brain.keepMax = c.keepMax;
        brain.projectileSpeed = c.projectileSpeed;
        brain.projectileHeight = Mathf.Max(0.35f, c.reach * 0.45f);
        brain.projectileForward = 0.72f;
        brain.telegraphLightColor = c.lightColor;
        brain.telegraphLightSpan = c.lightSpan;
        brain.telegraphHeavySpan = c.heavySpan;
        brain.telegraphMaxWorld = c.maxTelegraph;
        brain.tunes = c.tunes;
        brain.chains = c.chains;

        // 移动 / 索敌
        brain.walkSpeed = c.walkSpeed;
        brain.chaseRadius = c.chaseRadius;
        brain.patrolHalfRange = c.patrolHalf;
        brain.hurtStun = c.ranged ? 0.45f : 0.38f;
        brain.hurtKnockback = c.ranged ? 3.0f : 2.4f;

        switch (c.persona)
        {
            case "veteran": brain.personality = EnemyPersonality.Veteran(); break;
            case "pack": brain.personality = EnemyPersonality.Pack(); break;
            case "caster": brain.personality = EnemyPersonality.Caster(); break;
            default: brain.personality = EnemyPersonality.Brute(); break;
        }
        // 人格里的理想间距必须落在「真实够得到」的范围内，否则会站在刀尖外干等
        brain.personality.preferredGap = c.ranged
            ? Mathf.Clamp(c.keepMin + 0.6f, 2.4f, 6f)
            : Mathf.Max(1.25f, c.reach + 0.15f);

        // ③ 预警星辉组件（运行时也会自动挂，这里落盘方便调锚点/颜色）
        if (contents.GetComponent<AttackTelegraph>() == null)
            contents.AddComponent<AttackTelegraph>();

        PrefabUtility.SaveAsPrefabAsset(contents, path);
        PrefabUtility.UnloadPrefabContents(contents);

        return "  ✓ " + c.prefab.PadRight(14) + " " + (c.ranged ? "远程" + (c.useBolt ? "(法球)" : "(弩箭)") : "近战")
               + "  招数=" + c.clips.Length + "  伤害=" + c.damage.ToString("0") + "  reach=" + c.reach.ToString("0.00")
               + (c.ranged ? "  射程=" + c.keepMin.ToString("0.0") + "~" + c.keepMax.ToString("0.0") : "");
    }

    // ============================================================
    // 角色参数（接触帧比例来自 Tools/pipeline/attack_contact_probe.py 的逐帧前缘测量）
    // ============================================================
    private static Cfg[] Configs()
    {
        return new Cfg[]
        {
            // 浣熊浪人：6 条攻击素材，靠连段串起来（Attack1 → Combo2 → Combo3）
            new Cfg
            {
                prefab = "Raccoon", ranged = false,
                clips = new string[] { "Attack1", "Attack2", "Attack3", "IaiSlash", "Combo2", "Combo3" },
                damage = 9f, reach = 1.05f, cooldown = 1.5f, windupHold = 0.08f, contact = 0.53f,
                hitHeightMul = 0.95f,
                walkSpeed = 2.3f, chaseRadius = 10f, patrolHalf = 2.4f,
                persona = "veteran", lightSpan = 1.12f, heavySpan = 1.45f, maxTelegraph = 2.00f,
                tunes = new SeedanceCombatBrain.ClipTune[]
                {
                    // 实测前缘峰值帧：Attack1 f3.5 / Attack2 f8.5 / Attack3 f12.5 / Iai f7.5 / Combo2 f9.5 / Combo3 f11.5
                    new SeedanceCombatBrain.ClipTune { clip = "Attack1",  contactRatio = 0.292f, damage = 8f,  reach = 0.95f, cooldown = 1.3f, weight = 1.15f },
                    new SeedanceCombatBrain.ClipTune { clip = "Attack2",  contactRatio = 0.531f, damage = 10f, reach = 1.10f, cooldown = 1.5f, weight = 1.00f },
                    new SeedanceCombatBrain.ClipTune { clip = "Attack3",  contactRatio = 0.781f, damage = 12f, reach = 1.10f, cooldown = 2.0f, weight = 1.05f },
                    new SeedanceCombatBrain.ClipTune { clip = "IaiSlash", contactRatio = 0.469f, damage = 16f, reach = 1.75f, cooldown = 3.4f, windupHold = 0.14f, weight = 0.85f },
                    new SeedanceCombatBrain.ClipTune { clip = "Combo2",   contactRatio = 0.594f, damage = 10f, reach = 1.10f, cooldown = 1.4f, weight = 0.70f },
                    new SeedanceCombatBrain.ClipTune { clip = "Combo3",   contactRatio = 0.719f, damage = 12f, reach = 1.15f, cooldown = 1.8f, weight = 0.70f },
                },
                chains = new SeedanceCombatBrain.ChainRule[]
                {
                    new SeedanceCombatBrain.ChainRule { from = "Attack1", to = "Combo2",  linkAt = 0.92f },
                    new SeedanceCombatBrain.ChainRule { from = "Combo2",  to = "Combo3",  linkAt = 0.95f },
                    new SeedanceCombatBrain.ChainRule { from = "Attack2", to = "Attack3", linkAt = 0.95f },
                },
            },

            // 骷髅兵：单段直刺，刀（枪）尖伸到 +62px → 接触 f7.5/12
            new Cfg
            {
                prefab = "Skeleton", ranged = false,
                clips = new string[] { "Attack" },
                damage = 7f, reach = 1.28f, cooldown = 1.6f, windupHold = 0.10f, contact = 0.625f,
                walkSpeed = 1.8f, chaseRadius = 9f, patrolHalf = 2.0f,
                persona = "brute", lightSpan = 1.10f, heavySpan = 1.30f, maxTelegraph = 1.60f,
            },

            // 狼人：双爪连抓 —— **一条 clip 里三爪**，所以是一条招式结算 3 次命中（hitCount=3），
            // 不是三条 clip 串连段。三爪的爪尖峰值帧实测 f5.5 / f7.5 / f9.5 of 12（12fps → 1.000s）：
            // 首段 contact = 5.5/12 = 0.458，后两拍 7.5/12 = 0.625、9.5/12 = 0.792。
            // reach 1.05 → 1.20：逐帧量爪尖到身体轴 130px，1u = 106.9px → 1.217u，旧值 1.05 短了 0.17u；
            // 再叠加「在 reach+0.4 处就出招」，判定盒最远 1.05 而人要 1.10 才碰得到 → 全是空刀。
            new Cfg
            {
                prefab = "Werewolf", ranged = false,
                clips = new string[] { "Attack" },
                damage = 9f, reach = 1.20f, cooldown = 1.25f, windupHold = 0.06f, contact = 0.458f,
                walkSpeed = 3.0f, chaseRadius = 11f, patrolHalf = 2.8f,
                persona = "pack", lightSpan = 1.10f, heavySpan = 1.30f, maxTelegraph = 1.60f,
                tunes = new SeedanceCombatBrain.ClipTune[]
                {
                    // 伤害按爪拆分：9 是整招总量，每爪 3（不然三爪全中就变成 27，比石头人还高）
                    new SeedanceCombatBrain.ClipTune
                    {
                        clip = "Attack", contactRatio = 0.458f, damage = 3f, reach = 1.20f,
                        cooldown = 1.25f, weight = 1.0f, maxRange = 1.46f,
                        hitCount = 3, extraHitAt = new float[] { 0.625f, 0.792f }, hitstop = 0.10f,
                    },
                },
            },

            // 石像魔：10fps 重砸，f7.5/12 帧 → 0.625；伤害高、冷却长、走得慢
            new Cfg
            {
                prefab = "StoneGolem", ranged = false,
                clips = new string[] { "Attack" },
                damage = 15f, reach = 1.50f, cooldown = 2.6f, windupHold = 0.22f, contact = 0.625f,
                hitHeightMul = 1.0f,
                walkSpeed = 1.2f, chaseRadius = 8f, patrolHalf = 1.6f,
                persona = "brute", lightSpan = 1.16f, heavySpan = 1.50f, maxTelegraph = 2.20f,
            },

            // 兽人弩手：远程弩箭。素材本身几乎没有前伸（箭是独立实体），取 f6.5/12
            new Cfg
            {
                prefab = "OrcCrossbow", ranged = true, useBolt = false,
                clips = new string[] { "Attack" },
                damage = 10f, reach = 1.0f, cooldown = 2.2f, windupHold = 0.16f, contact = 0.542f,
                walkSpeed = 1.5f, chaseRadius = 10f, patrolHalf = 1.8f,
                keepMin = 3.2f, keepMax = 7.5f, projectileSpeed = 15f,
                persona = "caster", lightSpan = 1.10f, heavySpan = 1.30f, maxTelegraph = 1.60f,
            },

            // 骷髅法师：暗影弹（EnemyBolt），f6.5/12 手上凝聚到峰值
            new Cfg
            {
                prefab = "SkeletonMage", ranged = true, useBolt = true,
                clips = new string[] { "Attack" },
                damage = 9f, reach = 1.0f, cooldown = 2.6f, windupHold = 0.20f, contact = 0.542f,
                walkSpeed = 1.2f, chaseRadius = 10f, patrolHalf = 1.8f,
                keepMin = 3.6f, keepMax = 7.5f, projectileSpeed = 8.5f,
                persona = "caster", lightSpan = 1.10f, heavySpan = 1.35f, maxTelegraph = 1.60f,
                lightColor = new Color(0.72f, 0.48f, 1f, 1f),   // 施法紫，和暗影弹同色系
            },
        };
    }

    // ============================================================
    // 校验（只读）
    // ============================================================
    [MenuItem("Tools/敌人/13 - 校验新角色战斗 AI（只读）")]
    public static void ValidateMenu()
    {
        Debug.Log(Validate());
    }

    public static string Validate()
    {
        StringBuilder sb = new StringBuilder("[新角色战斗 AI] 校验\n");
        foreach (Cfg c in Configs())
        {
            string path = PrefabDir + c.prefab + ".prefab";
            GameObject go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (go == null) { sb.AppendLine("  ✗ " + c.prefab + " 不存在"); continue; }

            SeedanceCombatBrain brain = go.GetComponent<SeedanceCombatBrain>();
            SeedanceBrain old = go.GetComponent<SeedanceBrain>();
            SeedanceActor actor = go.GetComponent<SeedanceActor>();
            EnemyHealth hp = go.GetComponent<EnemyHealth>();
            AttackTelegraph tg = go.GetComponent<AttackTelegraph>();
            EnemyMotor motor = go.GetComponent<EnemyMotor>();

            sb.AppendLine("  " + c.prefab + "  brain=" + (brain != null ? "Combat" : "缺失")
                          + "  旧Brain=" + (old != null ? "仍在!" : "已摘")
                          + "  星辉=" + (tg != null ? "有" : "无")
                          + "  motor=" + (motor != null ? "有" : "无")
                          + "  hp=" + (hp != null ? hp.maxHp.ToString("0") : "无"));

            if (actor == null) { sb.AppendLine("    ✗ 没有 SeedanceActor"); continue; }
            if (brain == null) continue;

            // 招式 clip 是否都在
            string[] clips = brain.attackClips;
            for (int i = 0; i < clips.Length; i++)
                if (!actor.HasClip(clips[i])) sb.AppendLine("    ✗ clip 缺失：" + clips[i]);

            sb.AppendLine("    风格=" + brain.style + "  移动=" + brain.walkSpeed.ToString("0.0")
                          + "  追击=" + brain.chaseRadius.ToString("0")
                          + (brain.style == SeedanceCombatBrain.CombatStyle.Ranged
                              ? "  射程=" + brain.keepMin.ToString("0.0") + "~" + brain.keepMax.ToString("0.0")
                                + "  弹速=" + brain.projectileSpeed.ToString("0.0")
                              : "  reach=" + brain.attackReach.ToString("0.00")));
            sb.AppendLine("    Hurt=" + (actor.HasClip("Hurt") ? "有" : "无")
                          + "  Death=" + (actor.HasClip("Death") ? "有" : "无")
                          + "  Walk=" + (actor.HasClip("Walk") ? "有" : "无"));

            // 招式表（prefab 里的序列化值，不跑运行时）
            if (brain.attacks != null && brain.attacks.Length > 0)
            {
                StringBuilder a = new StringBuilder("    招式：");
                for (int i = 0; i < brain.attacks.Length; i++)
                {
                    AttackSpec s = brain.attacks[i];
                    if (s == null) continue;
                    a.Append(s.name).Append("(dmg ").Append(s.damage.ToString("0"))
                     .Append(", hit@").Append(s.HitTime.ToString("0.00")).Append("s) ");
                }
                sb.AppendLine(a.ToString());
            }
            else sb.AppendLine("    招式：运行时自动生成（prefab 里为空，属正常）");
        }

        // 场景实例检查
        sb.AppendLine("-- 场景实例 --");
        GameObject enemies = GameObject.Find("Enemies");
        if (enemies == null) sb.AppendLine("  找不到 Enemies 根节点（当前场景不是 World_Demo？）");
        else
        {
            string[] names = { "Raccoon", "Skeleton", "SkeletonMage", "Werewolf", "OrcCrossbow", "StoneGolem" };
            for (int i = 0; i < names.Length; i++)
            {
                Transform t = enemies.transform.Find(names[i]);
                if (t == null) { continue; }
                SeedanceCombatBrain b = t.GetComponent<SeedanceCombatBrain>();
                SeedanceBrain ob = t.GetComponent<SeedanceBrain>();
                sb.AppendLine("  " + names[i] + "  实例brain=" + (b != null ? "Combat" : "缺失")
                              + "  实例旧Brain=" + (ob != null ? "仍在!" : "已摘"));
            }
        }
        return sb.ToString();
    }
}
