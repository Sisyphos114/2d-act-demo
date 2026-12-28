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
        /// <summary>
        /// 攻击判定基准切到根节点。碰撞盒只框躯干、比像素视觉中心偏 &gt;0.1u 时必须开，
        /// 否则朝左/朝右的够到距离不对称（武士、哥布林蜥都踩过）。
        /// </summary>
        public bool hitOnPivot = false;

        public float walkSpeed = 1.8f;
        public float chaseRadius = 9f;
        public float patrolHalf = 2.0f;
        public float keepMin = 3.4f;
        public float keepMax = 7.5f;
        public float projectileSpeed = 13f;
        /// <summary>法球内芯色；alpha=0 → EnemyBolt 默认紫黑（骷髅法师）</summary>
        public Color boltCore = new Color(0f, 0f, 0f, 0f);
        /// <summary>法球辉光色；alpha=0 → 跟内芯同色系</summary>
        public Color boltGlow = new Color(0f, 0f, 0f, 0f);
        /// <summary>发射点高度（相对原点）。0 = 按 reach 推（矮个子远程够用），
        /// 大体型远程（飞龙嘴在 1.8u）必须显式给，否则弹从膝盖高度飞出。</summary>
        public float projHeight = 0f;

        /// <summary>发射点前向偏移（相对原点）。0 = 用默认 0.72u。
        /// 头部伸得很前的角色（飞龙的嘴在身前 2.1u、冰霜巨龙抬头时在 1.7u）
        /// 必须显式给，否则弹从胸口/脖子冒出，而不是嘴里。</summary>
        public float projForward = 0f;

        /// <summary>低血狂暴阈值（0 = 关）。BOSS 二阶段用 0.5。</summary>
        public float enrageBelow = 0f;
        public float enrageScoreBonus = 0.45f;
        public float enrageSpeedMul = 1.25f;
        /// <summary>远程连发数（1 = 单发）</summary>
        public int volleyCount = 1;
        public float volleyGap = 0.16f;

        /// <summary>震地波伤害系数（0 = 关）。>0 时每次命中时刻前后各推一圈贴地冲击波。</summary>
        public float quakeDamageMul = 0f;
        public float quakeSpeed = 9.5f;
        public float quakeRange = 4.4f;
        public float quakeHitstop = 0.10f;
        public float quakeBackRatio = 0.55f;
        public Color quakeCore = new Color(0.95f, 0.88f, 0.62f, 1f);
        public Color quakeGlow = new Color(0.72f, 0.92f, 0.55f, 1f);

        /// <summary>元素属性（fire / ice / dark / ghost / arcane / rock / normal / ground）。
        /// 只写这一条，弹体 / 爆点 / 吐息的光带由 VfxLibrary 的元素表决定用哪张图。
        /// 空 = 退回旧版代码特效（Dot 球 + FxBurst）。</summary>
        public string vfxElement = "";
        /// <summary>远程出手时从嘴部喷一条吐息光带（只对 fire/ice/dark 生效）</summary>
        public bool vfxBreath = true;
        /// <summary>近战命中点补一个元素爆点（重击 / 大体型才开）</summary>
        public bool vfxMeleeImpact = false;
        /// <summary>出手时在脚前留一张贴地痕迹（纯视觉、不加判定）。树人拍地 = "Quake"</summary>
        public string groundVfx = "";
        public float groundVfxForward = 0.8f;
        public float groundVfxScale = 1f;

        /// <summary>冲撞扑击距离上限（0 = 关）。复用同一条 Attack clip 冲刺撞人。</summary>
        public float chargeFrom = 0f;
        public float chargeSpeed = 9.5f;
        public float chargeMaxTime = 0.55f;
        public float chargeCooldown = 6f;
        public float chargeDamageMul = 1.35f;
        public float chargeKnockback = 4.6f;
        public float chargeHitstop = 0.20f;
        public float chargeScore = 1.95f;

        /// <summary>藤蔓地刺伤害系数（0 = 关）。二阶段的中距离地面封锁招式。</summary>
        public float thornDamageMul = 0f;
        public float thornRange = 6.0f;
        public float thornSpacing = 0.82f;
        public float thornStart = 0.55f;
        public int thornCount = 6;
        public float thornInterval = 0.09f;
        public float thornWarnTime = 0.32f;
        public float thornHeight = 1.45f;
        public float thornCooldown = 8f;
        public bool thornEnrageOnly = true;
        public float thornScore = 1.85f;
        public Color thornCore = new Color(0.88f, 1f, 0.55f, 1f);
        public Color thornGlow = new Color(0.45f, 0.86f, 0.32f, 1f);

        /// <summary>撞墙硬直时长（0 = 关）。冲撞撞墙后停这么久不追不打。</summary>
        public float wallStunTime = 0f;
        public float wallStunBounce = 2.6f;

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

        /// <summary>BOSS：加 EnemyPoise（不被轻击打断）+ 顶部血条</summary>
        public bool boss = false;
        public float poiseMax = 120f;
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

    [MenuItem("Tools/敌人/12m - 只重建机甲战斗 AI")]
    public static void BuildMechaMenu() { Debug.Log(RebuildOnly("Mecha")); }

    [MenuItem("Tools/敌人/12r - 只重建哥布林蜥战斗 AI")]
    public static void BuildGoblinLizardMenu() { Debug.Log(RebuildOnly("GoblinLizard")); }

    /// <summary>
    /// Wave1 14-17（熊 / 岩石巨人 / 飞龙 / 森林守卫）增量入口。
    /// 只重写这四个 prefab 的战斗参数，不碰已验收角色。
    /// </summary>
    [MenuItem("Tools/敌人/12v - 只重建 Wave1 14-17 战斗 AI", false, 12)]
    public static void BuildWave1bMenu() { Debug.Log(BuildWave1b()); }

    /// <summary>批处理入口：Unity.exe -executeMethod SeedanceCombatSetup.BuildWave1bBatch</summary>
    public static void BuildWave1bBatch() { Debug.Log(BuildWave1b()); }

    public static string BuildWave1b()
    {
        StringBuilder sb = new StringBuilder("[只重建 Wave1 14-17 战斗 AI]\n");
        foreach (string k in new[] { "Bear", "RockGiant", "Wyvern", "ForestGuardian" })
            sb.AppendLine(RebuildOnly(k));
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return sb.ToString();
    }

    public static void BuildMechaBatch() { Debug.Log(RebuildOnly("Mecha")); }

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
        brain.projectileCore = c.boltCore;
        brain.projectileGlow = c.boltGlow;
        brain.projectileHeight = c.projHeight != 0f ? c.projHeight : Mathf.Max(0.35f, c.reach * 0.45f);
        brain.projectileForward = c.projForward != 0f ? c.projForward : 0.72f;
        brain.enrageBelow = c.enrageBelow;
        brain.enrageScoreBonus = c.enrageScoreBonus;
        brain.enrageSpeedMul = c.enrageSpeedMul;
        brain.volleyCount = c.volleyCount;
        brain.volleyGap = c.volleyGap;
        brain.quakeDamageMul = c.quakeDamageMul;
        brain.quakeSpeed = c.quakeSpeed;
        brain.quakeRange = c.quakeRange;
        brain.quakeHitstop = c.quakeHitstop;
        brain.quakeBackRatio = c.quakeBackRatio;
        brain.quakeCore = c.quakeCore;
        brain.quakeGlow = c.quakeGlow;
        brain.vfxElement = c.vfxElement;
        brain.vfxBreath = c.vfxBreath;
        brain.vfxMeleeImpact = c.vfxMeleeImpact;
        brain.groundVfx = c.groundVfx;
        brain.groundVfxForward = c.groundVfxForward;
        brain.groundVfxScale = c.groundVfxScale;
        brain.chargeFrom = c.chargeFrom;
        brain.chargeSpeed = c.chargeSpeed;
        brain.chargeMaxTime = c.chargeMaxTime;
        brain.chargeCooldown = c.chargeCooldown;
        brain.chargeDamageMul = c.chargeDamageMul;
        brain.chargeKnockback = c.chargeKnockback;
        brain.chargeHitstop = c.chargeHitstop;
        brain.chargeScore = c.chargeScore;
        brain.thornDamageMul = c.thornDamageMul;
        brain.thornRange = c.thornRange;
        brain.thornSpacing = c.thornSpacing;
        brain.thornStart = c.thornStart;
        brain.thornCount = c.thornCount;
        brain.thornInterval = c.thornInterval;
        brain.thornWarnTime = c.thornWarnTime;
        brain.thornHeight = c.thornHeight;
        brain.thornCooldown = c.thornCooldown;
        brain.thornEnrageOnly = c.thornEnrageOnly;
        brain.thornScore = c.thornScore;
        brain.thornCore = c.thornCore;
        brain.thornGlow = c.thornGlow;
        brain.wallStunTime = c.wallStunTime;
        brain.wallStunBounce = c.wallStunBounce;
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

        // ③.5 判定基准（2026-12-01）：碰撞盒按躯干拟合，四足横躺构型会比像素 bbox 中心
        // 偏右 0.23 local（哥布林蜥 = 0.19u &gt; 0.1u 阈值）→ 切根节点，否则左咬够不着、右咬超远。
        if (c.hitOnPivot)
        {
            EnemyMotor motor = contents.GetComponent<EnemyMotor>();
            if (motor != null) motor.hitAnchorOnPivot = true;
        }

        // ④ BOSS：韧性 + 顶部血条（轻击打不断出招，玩家能读完一整套读招-闪避循环）
        if (c.boss)
        {
            EnemyPoise poise = contents.GetComponent<EnemyPoise>();
            if (poise == null) poise = contents.AddComponent<EnemyPoise>();
            poise.maxPoise = c.poiseMax;
            poise.regenDelay = 2.2f;
            poise.regenPerSec = 16f;
            poise.breakRecover = 2.0f;

            EnemyHealth hp = contents.GetComponent<EnemyHealth>();
            if (hp != null) hp.showTopBar = true;
        }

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

            // 蝙蝠（Wave1 06，2026-11-30 接入）：飞行远程，Attack 是「张嘴尖啸」——
            // 帧里**没有任何投射物**（prompt 硬禁令压着），所以音波弹必须由代码 spawn：
            // ranged=true + useBolt=true，音波跟着尖啸峰值帧发射。
            // 12 帧 @12fps，尖啸在 f4~f8 张开最大，contact = (6+0.5)/12 = 0.542。
            // 体高 1.00u（小体型），星辉按 1.0 倍算、封顶 1.20u（比贴地怪小一档，飞在天上不糊屏）。
            new Cfg
            {
                prefab = "Bat", ranged = true, useBolt = true,
                clips = new string[] { "Attack" },
                damage = 6f, reach = 1.0f, cooldown = 2.4f, windupHold = 0.14f, contact = 0.542f,
                walkSpeed = 1.3f, chaseRadius = 11f, patrolHalf = 2.0f,
                keepMin = 3.0f, keepMax = 7.0f, projectileSpeed = 9f,
                persona = "caster", lightSpan = 1.00f, heavySpan = 1.15f, maxTelegraph = 1.20f,
                lightColor = new Color(0.86f, 0.74f, 1f, 1f),   // 淡紫：音波/尖啸色系，与紫色蝙蝠本体区分
                // 特效：音波弹 = 幽紫影球（ShadowOrb），命中炸成暗紫爆点（ImpactDark）
                vfxElement = "ghost",
            },

            // 蜥蜴人（Wave1 12，2026-11-30 接入）：持矛突刺，单招 Attack，12 帧 @12fps。
            // 逐帧实测矛尖前伸（躯干轴 x=247px，1px = 1.0616/128 = 0.00829u）：
            //   f0~f5 蓄力 ≤1.24u，f6~f9 峰值 2.14~2.18u，f10~f11 收回。
            //   contact = (峰值帧 6 + 0.5)/12 = 0.542；reach 取 1.90（峰值 87%，与机甲同口径留余量）。
            // 体高 1.75u，星辉 1.1 倍≈1.93u，封顶 1.50u 免得糊屏。
            new Cfg
            {
                prefab = "Lizardman", ranged = false,
                clips = new string[] { "Attack" },
                damage = 10f, reach = 1.90f, cooldown = 2.0f, windupHold = 0.14f, contact = 0.542f,
                hitHeightMul = 0.92f,
                walkSpeed = 1.6f, chaseRadius = 9f, patrolHalf = 1.8f,
                persona = "brute", lightSpan = 1.10f, heavySpan = 1.35f, maxTelegraph = 1.50f,
            },

            // 哥布林蜥（Wave1 13，2026-12-01 接入）：四足扑咬，单招 Attack，12 帧 @12fps。
            // 逐帧实测前缘延伸（相对 Idle 中位前缘 459px）：f0~f6 后收蓄势 -44~-80，
            // f7~f9 峰值 +41~+44（张口扑出），f10 收到 +16，f11 回位 -44。
            //   contact = (峰值中位帧 8 + 0.5)/12 = 0.708；
            //   reach：峰值前缘 503px − 单元格中心 256px = 247px，×0.822（身高 1.85u 档）/128 = 1.59u，
            //   取 1.70（≈7% 余量，咬合点刚过鼻尖）。判定基准切根节点（碰撞盒偏右 0.19u）。
            // 低伏四足，判定高度下压（hitHeightMul 0.85），别让星辉和命中盒悬在头顶。
            new Cfg
            {
                prefab = "GoblinLizard", ranged = false,
                clips = new string[] { "Attack" },
                damage = 12f, reach = 1.70f, cooldown = 1.70f, windupHold = 0.10f, contact = 0.708f,
                hitHeightMul = 0.85f, hitOnPivot = true,
                walkSpeed = 1.4f, chaseRadius = 9f, patrolHalf = 1.8f,
                persona = "pack", lightSpan = 1.10f, heavySpan = 1.35f, maxTelegraph = 1.45f,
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
                // 特效：暗影球（DarkOrb）+ 暗紫爆点（ImpactDark）
                vfxElement = "dark",
            },

            // 机甲 BOSS（2026-11-29）：3.42u 高、刀身伸出去 3u 上下，是这一批里唯一的「大体型近战」。
            // 招式 reach 全部来自逐帧实测（下腿中位 x 当身体轴，1px = 1.8715/128 = 0.01462u）：
            //   SlashDown f5 2.81u / SlashSide f4 3.79u / SpinKick f4 3.99u / Knee f5 2.24u
            //   SpinSlash f8 2.28u / LowSpinSlash f6 2.68u / ComboSlash f12 3.42u
            // ⚠ 别偷懒用全局 reach=1.2 那种杂兵值：手长 3u 的 BOSS 只在 1.2u 处出招，
            //   看起来就是「举着刀站那儿不动」，而且它自己的碰撞盒（宽 1.78u）把玩家挡在
            //   1.24u 外 —— 等于永远够不到。
            // 伤害压在 13 以下（knockdownDamage 默认 14，超了就每招都把玩家打倒，读不出连段节奏）。
            new Cfg
            {
                prefab = "Mecha", ranged = false,
                clips = new string[] { "SlashDown", "SlashSide", "SpinKick", "Knee",
                                       "SpinSlash", "LowSpinSlash", "ComboSlash" },
                damage = 12f, reach = 2.60f, cooldown = 2.2f, windupHold = 0.18f, contact = 0.60f,
                hitHeightMul = 0.95f,
                walkSpeed = 1.10f, chaseRadius = 18f, patrolHalf = 1.2f,
                persona = "brute",
                // 身高 3.42u：轻招 0.62×3.42≈2.1u、重招 0.76×3.42≈2.6u，不再按 1.1 倍算（会糊屏）
                lightSpan = 0.62f, heavySpan = 0.76f, maxTelegraph = 2.60f,
                lightColor = new Color(1f, 0.82f, 0.35f, 1f),   // 琥珀：机甲的刀身本身就是青蓝，蓝光会糊在一起
                boss = true, poiseMax = 140f,
                tunes = new SeedanceCombatBrain.ClipTune[]
                {
                    // contact = 逐帧前伸峰值帧号 + 0.5 / 总帧数
                    new SeedanceCombatBrain.ClipTune { clip = "SlashDown",    contactRatio = 0.611f, damage = 13f, reach = 2.75f, cooldown = 2.2f, weight = 1.00f },
                    new SeedanceCombatBrain.ClipTune { clip = "SlashSide",    contactRatio = 0.750f, damage = 13f, reach = 3.55f, cooldown = 2.6f, weight = 0.90f },
                    new SeedanceCombatBrain.ClipTune { clip = "SpinKick",     contactRatio = 0.500f, damage = 12f, reach = 3.75f, cooldown = 2.8f, weight = 0.80f },
                    new SeedanceCombatBrain.ClipTune { clip = "Knee",         contactRatio = 0.550f, damage = 9f,  reach = 2.10f, cooldown = 1.5f, windupHold = 0.10f, weight = 1.10f },
                    new SeedanceCombatBrain.ClipTune { clip = "SpinSlash",    contactRatio = 0.708f, damage = 12f, reach = 2.20f, cooldown = 2.2f, weight = 1.00f },
                    new SeedanceCombatBrain.ClipTune { clip = "LowSpinSlash", contactRatio = 0.406f, damage = 11f, reach = 2.55f, cooldown = 2.6f, weight = 0.90f },
                    // 拼合连招 24 帧 @8fps = 3.0s，一刀 clip 里三次挥砍（f6.5 / f12.5 / f19）：
                    // 按比例给 3 段命中，最后一段才够狠。冷却 6s，当收尾大招。
                    new SeedanceCombatBrain.ClipTune { clip = "ComboSlash", contactRatio = 0.270f, damage = 8f, reach = 3.30f,
                                                       cooldown = 6.0f, windupHold = 0.24f, weight = 0.55f,
                                                       hitCount = 3, extraHitAt = new float[] { 0.521f, 0.792f }, hitstop = 0.13f },
                },
                // 连段：三连直线（下劈→横斩→回旋踢）与「低扫逼跳 → 落地劈」两条，接在刀还没收回来的时候
                chains = new SeedanceCombatBrain.ChainRule[]
                {
                    new SeedanceCombatBrain.ChainRule { from = "SlashDown", to = "SlashSide", linkAt = 0.90f },
                    new SeedanceCombatBrain.ChainRule { from = "SlashSide", to = "SpinKick",  linkAt = 0.92f },
                    new SeedanceCombatBrain.ChainRule { from = "LowSpinSlash", to = "SlashDown", linkAt = 0.90f },
                    new SeedanceCombatBrain.ChainRule { from = "SpinSlash", to = "SpinKick",  linkAt = 0.90f },
                },
            },

            // ==================== Wave1 14-17（2026-12-05 接入）====================
            // 四条 reach / contact 都来自 Tools/pipeline/_probe_wave1b_contact.py 的逐帧实测
            // （前缘相对 Idle 中位的像素偏移 × 体高 scale / 128），不是拍脑袋的杂兵值。

            // 熊：f1~3 四足、f4 立起、f5~7 双臂后收（前缘 -164px，身体后仰蓄力）、**f9 双掌前挥 +52px**。
            // 峰值 449+52=501px → (501-256)=245px × 1.1644/128 = 2.23u → reach 2.20（几乎全额）。
            // contact 0.708 = (f9-0.5)/12。命中不在 f8，前缘最大值确实在 f9。
            new Cfg
            {
                prefab = "Bear", ranged = false,
                clips = new string[] { "Attack" },
                damage = 12f, reach = 2.20f, cooldown = 2.4f, windupHold = 0.18f, contact = 0.708f,
                hitHeightMul = 1.0f,
                walkSpeed = 1.0f, chaseRadius = 10f, patrolHalf = 1.6f,
                persona = "brute", lightSpan = 1.10f, heavySpan = 1.35f, maxTelegraph = 2.20f,
                lightColor = new Color(1f, 0.62f, 0.34f, 1f),   // 棕熊：暖橙，和毛发同一色系
                // 残血（35% 以下）进入「负伤野兽」：出手更勤、推进更快，读起来是困兽而非新怪
                enrageBelow = 0.35f, enrageScoreBonus = 0.40f, enrageSpeedMul = 1.20f,
                // 冲撞扑击：判定盒（reach 2.20 → 够到 2.65）到 5.2u 之间，熊直接四足冲过来撞。
                // 素材里只有一条 Attack clip（f1~3 四足 → f4 立起 → f9 双掌前挥），
                // 正好天然读作「压低身子冲 → 立起来扑」。冲刺不超过 0.7s（5.2u 约 0.65s @ 8u/s）。
                // 9.5u/s × 0.55s ≈ 5.2u：在 clip 回正之前正好把「判定盒外 3.9u」冲完，
                // 不会出现"动画回正了人还在滑"。
                chargeFrom = 5.2f, chargeSpeed = 9.5f, chargeMaxTime = 0.55f,
                chargeCooldown = 6.0f, chargeDamageMul = 1.35f,
                chargeKnockback = 4.6f, chargeHitstop = 0.20f, chargeScore = 1.95f,
                // 撞墙硬直（2026-12-05）：冲撞一头撞进废墟墙 / 场地边界 → 反弹一下、原地撞懵 1.15s。
                // 这是"躲到侧面让熊自己撞墙"的奖励，也是它唯一的破绽窗口（平砍只能磨血）。
                wallStunTime = 1.15f, wallStunBounce = 2.6f,
                // 特效：棕熊没有元素 —— 掌击用「钝击爆点」（ImpactNormal：白光 + 尘土团），
                // 冲撞撞墙则统一换成 DustBurst 大团扬尘（见 OnLungeWallHit）。
                vfxElement = "normal", vfxMeleeImpact = true,
            },

            // 岩石巨人：f2~4 双臂抬过顶（bbox 右缘 f3 就顶到 +33，是举拳不是出手）、
            // **f8 前压落砸 +23px**、f9 起回正。落砸那一瞬才是命中，contact 取 0.708（f8.5）。
            // reach：(403+23-256)=170px × 1.6393/128 = 2.18u → 2.20。重型：冷却 3.0s、前摇 0.24s。
            new Cfg
            {
                prefab = "RockGiant", ranged = false,
                clips = new string[] { "Attack" },
                damage = 13f, reach = 2.20f, cooldown = 3.0f, windupHold = 0.24f, contact = 0.708f,
                hitHeightMul = 1.0f,
                walkSpeed = 0.85f, chaseRadius = 9f, patrolHalf = 1.4f,
                persona = "brute", lightSpan = 1.0f, heavySpan = 1.2f, maxTelegraph = 2.40f,
                lightColor = new Color(0.72f, 0.92f, 0.55f, 1f),  // 岩苔绿
                // 岩体崩裂（40% 以下）后加速落砸；重型怪倍率给低一点，别让它变得比狼人还快
                enrageBelow = 0.40f, enrageScoreBonus = 0.35f, enrageSpeedMul = 1.15f,
                // 落砸震地波：这套素材是「双臂抬过顶 → f8 前压落砸 → 回正」，砸地那一下本来就该
                // 把地面砸开。判定盒只到 2.30u，靠波把真实威胁推到 4.4u（贴地走 0.45s，能看见、能跳过）。
                // 伤害 0.55×13 ≈ 7.2：单发不疼，但它会和后续近身落砸叠，压走位用。
                quakeDamageMul = 0.55f, quakeSpeed = 9.5f, quakeRange = 4.4f,
                quakeHitstop = 0.10f, quakeBackRatio = 0.55f,
                quakeCore = new Color(0.95f, 0.88f, 0.62f, 1f),   // 岩屑暖白
                quakeGlow = new Color(0.72f, 0.92f, 0.55f, 1f),   // 与星辉同族岩苔绿
                // 特效：震地波换成 Quake（地面裂纹 + 岩屑一路推出去），
                // 落地那一下补 DustBurst；掌击命中点补 ImpactRock（碎石崩开）
                vfxElement = "rock", vfxMeleeImpact = true,
            },

            // 飞龙（远程吐息）：**不是飞行单位**，四足踩地。Attack 是「收翼→前倾→f6 张口（+39px）→
            // 持续吐息（f7~10 +26px）→回正」，contact 取 0.500（f6 张口瞬间，火球立刻 spawn）。
            // 火球走 EnemyBolt（球形能量，双层球+正弦浮动，已有实现），不另写弹道。
            new Cfg
            {
                prefab = "Wyvern", ranged = true, useBolt = true,
                clips = new string[] { "Attack" },
                damage = 9f, reach = 1.0f, cooldown = 2.6f, windupHold = 0.20f, contact = 0.500f,
                walkSpeed = 1.1f, chaseRadius = 11f, patrolHalf = 1.8f,
                keepMin = 3.4f, keepMax = 7.0f, projectileSpeed = 12f,
                // 嘴在 0.55×2.62 ≈ 1.44u 高，默认的 reach*0.45=0.45 会让火球从膝盖飞出，
                // 视觉上像"地上冒火"。显式给 1.35（略低于嘴，读作吐息）。
                // 2026-12-06 实测更正：本工程 prefab 的 root 在 **sprite 中心**（地面在 y≈1.01），
                // Attack 第 7 帧嘴在画布 (487,287) → 世界 y 1.876，比 brain 低 0.283u。
                // 原 1.35 让火球在嘴上方 1.63u（用户报"不从嘴里出"）。改 -0.283 + 前向 2.109。
                projHeight = -0.283f,
                projForward = 2.109f,
                // 一次 Attack clip 连吐 3 发（间隔 0.16s）：吐息段本来就持续到 f8，
                // 单发读起来像"喷了一下就没了"，三发才有龙息压迫感。冷却未改，不会变刷屏。
                volleyCount = 3, volleyGap = 0.16f,
                enrageBelow = 0.35f, enrageScoreBonus = 0.40f, enrageSpeedMul = 1.20f,
                persona = "caster", lightSpan = 1.0f, heavySpan = 1.2f, maxTelegraph = 2.00f,
                lightColor = new Color(0.60f, 0.78f, 1f, 1f),    // 冰蓝，和鳞翼同色系
                // 吐息弹：橙红火焰，区别于骷髅法师的紫黑暗影弹（同一套 EnemyBolt 实现）
                boltCore = new Color(1f, 0.62f, 0.18f, 1f),
                boltGlow = new Color(0.95f, 0.30f, 0.08f, 1f),
                // 特效：火球（Fireball）+ 嘴前火焰喷流（BreathFire）+ 火焰爆点（ImpactFire）
                vfxElement = "fire",
            },

            // 森林守卫（区域 BOSS，近战范围）：f2~6 张臂、**f7~8 前推 +124px（枝蔓扫出）**、f9 起回正。
            // 峰值 386+124=510px → (510-256)=254px × 1.8667/128 = 3.70u 是藤蔓全长；
            // BOSS 的范围攻击不能按全额给（玩家永远够不到），取 87% → reach 3.20。
            // 体高 4.20u：星辉按 0.62/0.72 倍（2.6/3.0u）再封顶 2.60，别用 1.1 倍（4.6u 会糊屏）。
            new Cfg
            {
                prefab = "ForestGuardian", ranged = false,
                clips = new string[] { "Attack" },
                damage = 13f, reach = 3.20f, cooldown = 2.8f, windupHold = 0.26f, contact = 0.625f,
                hitHeightMul = 0.95f,
                walkSpeed = 0.9f, chaseRadius = 12f, patrolHalf = 1.2f,
                persona = "brute", lightSpan = 0.62f, heavySpan = 0.72f, maxTelegraph = 2.60f,
                lightColor = new Color(0.62f, 1f, 0.48f, 1f),    // 林地亮绿
                // BOSS 二阶段：50% 血以下进入「林地暴怒」—— 出手更密、走位更快，
                // 但伤害与范围不变（不靠加数值堆难度，只靠节奏变化）
                enrageBelow = 0.50f, enrageScoreBonus = 0.50f, enrageSpeedMul = 1.30f,
                boss = true, poiseMax = 160f,

                // 藤蔓地刺（2026-12-05，二阶段专属）：50% 血以下才会用的中距离封锁。
                // 身板定位是"区域 BOSS"：横扫 3.2u 之外原本是玩家的安全区，二阶段用一条
                // 6.2u 的地刺把这个舒服区吃掉 —— 不加伤害数值，只改"能不能站在原地打"。
                // 8 根 × 0.72 间距从脚下 0.75u 起一路扎出去（末根落在 5.79u），0.075s/根 → 整条
                // 波在 0.5s 内铺完；单根预警 0.34s，玩家侧走/跳过都能躲。
                // 伤害 0.60×13 ≈ 7.8（单根），整排最多结算 2 次（EnemyThorns.maxHits），
                // 不会出现"站在刺阵里被连打八下"。
                thornDamageMul = 0.60f, thornRange = 6.2f, thornSpacing = 0.72f, thornStart = 0.75f,
                thornCount = 8, thornInterval = 0.075f, thornWarnTime = 0.34f, thornHeight = 1.85f,
                thornCooldown = 8.0f, thornEnrageOnly = true, thornScore = 1.85f,
                thornCore = new Color(0.82f, 1f, 0.56f, 1f),
                thornGlow = new Color(0.42f, 0.86f, 0.30f, 1f),
                // 特效：树人拍地 —— 出手时在脚前留一张**会停住的**地面裂纹（Quake），
                // 命中点撒一团尘土（ImpactNormal→DustBurst 走 ground 表）。
                // ⚠ 贴地裂纹纯视觉，不加判定：真实威胁仍是判定盒 3.2u + 二阶段地刺 6.2u，
                //   别让玩家看到裂纹就以为"站到裂纹尽头也挨打"。
                vfxElement = "ground", groundVfx = "Quake",
                groundVfxForward = 1.1f, groundVfxScale = 1.7f, vfxMeleeImpact = true,
            },

            // ==================== Wave1 18-20（2026-12-06 接入）====================

            // 亡灵骑士（近战/召唤）：Attack 逐帧实测（体高 288px、scale 1.1333）：
            //   f1~3 举斧过头（左界伸到 x=3）、f7 右界 470、**f8 的 496 是前伸峰值**、f9 起回正。
            //   前伸 = 496 − 260(Idle 重心) = 236px → 236×1.1333/128 = 2.09u。
            //   判定取 1.95（93%）：斧刃比像素轮廓窄，给全额会出现"看着没碰到却掉血"。
            //   contact = (8+0.5)/12 = 0.708（f8 劈到最低点那半帧）。
            // ⚠ 「召唤」没做：工程里没有 minion/召唤系统（EnemyHealth 与 Brain 都不管这块），
            //   先只做近战。要加召唤得另写 SummonRule，别在 Cfg 里塞一个不生效的字段。
            new Cfg
            {
                prefab = "UndeadKnight", ranged = false,
                clips = new string[] { "Attack" },
                damage = 12f, reach = 1.95f, cooldown = 2.4f, windupHold = 0.22f, contact = 0.708f,
                hitHeightMul = 0.90f,
                // 碰撞盒按躯干拟合后中心比根节点偏右 0.25u（> 0.1u 阈值）：
                // 判定基准留在碰撞盒上会让「朝左够不着、朝右够得着」差出 0.5u，切根节点。
                hitOnPivot = true,
                walkSpeed = 1.2f, chaseRadius = 12f, patrolHalf = 1.6f,
                persona = "veteran", lightSpan = 1.05f, heavySpan = 1.32f, maxTelegraph = 2.20f,
                lightColor = new Color(0.58f, 0.86f, 1f, 1f),    // 亡灵冷蓝，和甲胄高光同族
            },

            // 冰霜巨龙（远程吐息）：Attack f2~6 抬头立起（身高 258→377px）、f6 前伸到 411px 再回正。
            //   弹体是代码 spawn 的 EnemyBolt（帧里不许有吐息光带，出片已核）。
            //   projHeight 2.75u：Idle 姿态吻部距脚 255px × 1.6061/128 = 3.20u（那是头顶/角），
            //   取 86% ≈ 2.75u 让冰息从嘴正前方飞出，不从头顶下坠。
            //   一次 Attack 连吐 3 发（0.18s 间隔）：冰息段本来就持续到 f6，单发读作"喷一下"。
            //   体高 3.3u → 星辉 0.66/0.80 倍（2.18/2.64u）再封顶 2.20，别用 1.1 倍（3.6u 糊屏）。
            new Cfg
            {
                prefab = "FrostDragon", ranged = true, useBolt = true,
                clips = new string[] { "Attack" },
                damage = 11f, reach = 1.2f, cooldown = 2.8f, windupHold = 0.20f, contact = 0.542f,
                walkSpeed = 1.0f, chaseRadius = 11f, patrolHalf = 1.8f,
                keepMin = 3.6f, keepMax = 7.4f, projectileSpeed = 11f,
                // 2026-12-06 实测：root 在 sprite 中心、地面 y≈1.01。Attack 第 7 帧（contact 0.542）
                // 抬头张嘴的口腔在画布 (388,122) → 世界 y 4.275，比 brain 高 1.681u、前向 1.656u。
                // 原值 2.75 让冰息从嘴上方 1.07u 冒出（用户报"不从嘴里出"）。
                // ⚠ 弹体在 4.27 世界高、玩家顶只有约 2.6 → 靠 EnemyBolt 的「高位斜射」
                // 向下收敛到玩家胸口，否则平飞会从头顶掠过（永远不命中）。
                projHeight = 1.681f,
                projForward = 1.656f,
                volleyCount = 3, volleyGap = 0.18f,
                enrageBelow = 0.40f, enrageScoreBonus = 0.40f, enrageSpeedMul = 1.20f,
                persona = "caster", lightSpan = 0.66f, heavySpan = 0.80f, maxTelegraph = 2.20f,
                lightColor = new Color(0.60f, 0.85f, 1f, 1f),     // 冰蓝
                boltCore = new Color(0.80f, 0.96f, 1f, 1f),       // 冰白内芯
                boltGlow = new Color(0.32f, 0.70f, 1f, 1f),
                // 特效：冰棱弹（IceShards）+ 冰霜喷流（BreathFrost = 火舌几何换冰色，
                // 原 BreathIce 是一根规整纯色长条，读起来像激光块，弃用）+ 碎冰爆点（ImpactIce）
                vfxElement = "ice",
            },

            // 魔女（远程/召唤）：**Attack 判废待重拍**（帧内画了青色光束，与代码法球穿帮）。
            //   clips 仍写 Attack —— BuildAttackList 用 HasClip 过滤，clip 不在就只留一条警告，
            //   不会播空 clip；Attack 出片后只需重跑菜单 12w，参数不用再改。
            //   projHeight 1.80u：法杖顶端距脚 273px × 0.9175/128 = 1.96u，取 92% 让法球从宝石处飞出。
            //   contact 0.55 是暂定值，出片后按"杖头推到最前那一帧"实测重给。
            new Cfg
            {
                prefab = "Witch", ranged = true, useBolt = true,
                clips = new string[] { "Attack" },
                damage = 10f, reach = 1.1f, cooldown = 2.5f, windupHold = 0.18f, contact = 0.55f,
                walkSpeed = 0.95f, chaseRadius = 10f, patrolHalf = 1.5f,
                keepMin = 3.4f, keepMax = 7.2f, projectileSpeed = 10f,
                projHeight = 1.80f,
                enrageBelow = 0.40f, enrageScoreBonus = 0.35f, enrageSpeedMul = 1.15f,
                persona = "caster", lightSpan = 1.10f, heavySpan = 1.30f, maxTelegraph = 1.70f,
                lightColor = new Color(0.74f, 0.52f, 1f, 1f),     // 施法紫，和法球同色系
                boltCore = new Color(0.86f, 0.70f, 1f, 1f),
                boltGlow = new Color(0.52f, 0.30f, 1f, 1f),
                // 特效：法球走紫影球（ShadowOrb），命中暗紫爆点（ImpactDark）。
                // ⚠ Attack 判废重拍时，帧里**绝对不能有青色光束**（代码已经放了 DarkPulse，
                //   帧里再画一遍就是两条，穿帮）。
                vfxElement = "arcane",
            },
        };
    }

    /// <summary>
    /// Wave1 18-20 增量入口（2026-12-06）：只重写这三个 prefab 的战斗参数。
    /// 魔女目前没有 Attack clip（判废待重拍）→ attackClips 传了也会被 BuildAttackList 的
    /// HasClip 过滤掉，只留一条「没有任何攻击 clip」的警告，不会播空 clip。
    /// </summary>
    [MenuItem("Tools/敌人/12w - 只重建 Wave1 18-20 战斗 AI", false, 12)]
    public static void BuildWave1cMenu() { Debug.Log(BuildWave1c()); }

    public static string BuildWave1c()
    {
        StringBuilder sb = new StringBuilder("[Wave1 18-20 战斗 AI]\n");
        foreach (string k in new[] { "UndeadKnight", "FrostDragon", "Witch" })
            sb.Append(RebuildOnly(k));
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        return sb.ToString();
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

            if (brain.HasThorns || brain.HasWallStun)
                sb.AppendLine("    技能：地刺=" + (brain.HasThorns
                                  ? "开 " + brain.thornCount + "根/" + brain.thornRange.ToString("0.0") + "u"
                                    + (brain.thornEnrageOnly ? "(仅二阶段)" : "")
                                  : "关")
                          + "  撞墙硬直=" + (brain.HasWallStun ? brain.wallStunTime.ToString("0.00") + "s" : "关")
                          + "  震地=" + (brain.HasQuake ? brain.quakeRange.ToString("0.0") + "u" : "关")
                          + "  冲撞=" + (brain.HasCharge ? brain.chargeFrom.ToString("0.0") + "u" : "关"));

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
            string[] names = { "Raccoon", "Skeleton", "SkeletonMage", "Werewolf", "OrcCrossbow", "StoneGolem", "Mecha", "Lizardman", "Bat" };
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
