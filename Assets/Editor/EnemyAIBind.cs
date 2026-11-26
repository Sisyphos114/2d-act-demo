using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 把战斗 AI 接到已有敌人 prefab 上（幂等，可反复跑）。
///
/// 为什么需要这一步：Raider.prefab 只有 RaiderNPC（外观控制）+ EnemyHealth，
/// **没有行为脚本** —— 所以场景里的兽人站着不动、也不还手。本脚本负责补齐：
///
///   掠夺者：RaiderBrain（三招式）+ EnemyPoise（韧性 100）
///   哥布林：GoblinBrain（突刺 / 包夹 / 胆怯）+ 卸掉旧的 GoblinNPCAI（避免两套 AI 抢刚体）
///
/// 不改动：位置 / 缩放 / 碰撞箱 / 排序层 —— 那些由 Tools/敌人/1~4 各自负责。
/// 菜单：Tools/敌人/5 - 接入战斗AI（幂等）
/// </summary>
public static class EnemyAIBind
{
    private const string RaiderPrefab = "Assets/Prefabs/Raider.prefab";
    private const string GoblinPrefab = "Assets/Prefabs/Goblin.prefab";
    private const string ArcherPrefab = "Assets/Prefabs/GoblinArcher.prefab";

    [MenuItem("Tools/敌人/5 - 接入战斗AI（幂等）", false, 5)]
    public static void BindAll()
    {
        int changed = 0;
        changed += BindRaider();
        changed += BindGoblin();
        changed += BindArcher();

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        // 场景里若还有旧组件的残留实例，一并同步（prefab 改动通常会自动传播，
        // 这里只做校验与提示，避免"prefab 改了但场景里还是旧样子"的错觉）
        VerifyScene();

        Debug.Log("[EnemyAIBind] 完成：" + changed + " 个 prefab 有变更");
    }

    public static void BindAllFromCLI()
    {
        BindAll();
        if (Application.isBatchMode) EditorApplication.Exit(0);
    }

    // ============================================================
    // 掠夺者
    // ============================================================
    private static int BindRaider()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(RaiderPrefab);
        if (prefab == null) { Debug.LogWarning("[EnemyAIBind] 找不到 " + RaiderPrefab); return 0; }

        GameObject root = PrefabUtility.LoadPrefabContents(RaiderPrefab);
        try
        {
            bool dirty = false;

            // 旧的 GoblinNPCAI 之类残留在精英身上是错配，清掉（只清同类 AI，不碰外观/血量组件）
            dirty |= RemoveIfPresent<GoblinNPCAI>(root);

            EnemyPoise poise = root.GetComponent<EnemyPoise>();
            if (poise == null) { poise = root.AddComponent<EnemyPoise>(); dirty = true; }
            // 策划 §4.2：精英 HP 240 / 韧性 100 / 破防 2s
            if (!Mathf.Approximately(poise.maxPoise, 100f)) { poise.maxPoise = 100f; dirty = true; }
            poise.regenDelay = 2.5f;
            poise.regenPerSec = 18f;
            poise.breakRecover = 2.3f;

            RaiderBrain brain = root.GetComponent<RaiderBrain>();
            if (brain == null) { brain = root.AddComponent<RaiderBrain>(); dirty = true; }

            // 招式表：按名字合并 —— 代码里的同名招式【覆盖】prefab 的旧数值，
            // prefab 里手工加的额外招式保留。
            // （2026-10-22 踩到：原来是"为空才填"，于是判定盒改完跑菜单 5 一点变化都没有，
            //   实测还是"原地砸空气打到人"。招式表属于代码资产，Inspector 手调会被覆盖。）
            brain.attacks = MergeAttacks(brain.attacks, RaiderBrain.MakeDefaultAttacks());
            dirty = true;
            // 人格每次重跑都以代码预设为准（prefab 里的旧序列化数值不会自动跟着代码走，
            // 这次就踩过：代码把反应延迟从 0.18 改成 0.12，prefab 里还是 0.18，闪避永远慢半拍）
            brain.personality = EnemyPersonality.Veteran();
            dirty = true;

            // 基础参数（与 GoblinNPCAI 的已验证手感对齐：速度低于玩家、死亡留 1.85s）
            brain.walkSpeed = 2.2f;
            brain.chaseRadius = 9f;
            brain.loseExtra = 2.5f;
            brain.hurtStun = 0.42f;
            brain.dodgeSpeed = 6.5f;
            brain.dodgeDuration = 0.26f;
            brain.dodgeInvincible = 0.18f;
            brain.dodgeCooldown = 4f;
            brain.staggerDuration = 2f;
            brain.deathHold = 1.85f;
            brain.logBrain = false;

            // 组件依赖（Awake 也会补，但显式挂上才能在 Inspector 里调）
            if (root.GetComponent<EnemySense>() == null) { root.AddComponent<EnemySense>(); dirty = true; }
            if (root.GetComponent<EnemyMotor>() == null) { root.AddComponent<EnemyMotor>(); dirty = true; }

            if (dirty)
            {
                PrefabUtility.SaveAsPrefabAsset(root, RaiderPrefab);
                Debug.Log("[EnemyAIBind] 掠夺者：已挂 RaiderBrain + EnemyPoise（韧性 100 / 破防 2s / 三招式）");
            }
            return dirty ? 1 : 0;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    // ============================================================
    // 哥布林
    // ============================================================
    private static int BindGoblin()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(GoblinPrefab);
        if (prefab == null) { Debug.LogWarning("[EnemyAIBind] 找不到 " + GoblinPrefab); return 0; }

        GameObject root = PrefabUtility.LoadPrefabContents(GoblinPrefab);
        try
        {
            bool dirty = false;

            // 旧 AI 必须卸掉：它和 GoblinBrain 会同时写刚体速度，表现为"抖着走"或原地抽搐
            dirty |= RemoveIfPresent<GoblinNPCAI>(root);

            GoblinBrain brain = root.GetComponent<GoblinBrain>();
            if (brain == null) { brain = root.AddComponent<GoblinBrain>(); dirty = true; }

            brain.attacks = MergeAttacks(brain.attacks, GoblinBrain.MakeDefaultAttacks());
            dirty = true;
            brain.personality = EnemyPersonality.Pack();
            dirty = true;

            // 沿用 GoblinNPCAI 的已验证数值，避免手感回退
            brain.walkSpeed = 1.6f;
            brain.chaseRadius = 8f;
            brain.loseExtra = 2.5f;
            brain.hurtStun = 0.33f;
            brain.dodgeSpeed = 6f;
            brain.dodgeDuration = 0.22f;
            brain.dodgeInvincible = 0.15f;
            brain.dodgeCooldown = 3f;
            brain.deathHold = 1.85f;
            brain.cowardlyHits = 3;
            brain.cowardlyWindow = 5f;
            brain.cowardlyRetreat = 1.2f;
            brain.logBrain = false;

            if (root.GetComponent<EnemySense>() == null) { root.AddComponent<EnemySense>(); dirty = true; }
            if (root.GetComponent<EnemyMotor>() == null) { root.AddComponent<EnemyMotor>(); dirty = true; }

            if (dirty)
            {
                PrefabUtility.SaveAsPrefabAsset(root, GoblinPrefab);
                Debug.Log("[EnemyAIBind] 哥布林：已挂 GoblinBrain（突刺 / 包夹 / 怯战），并卸掉旧 GoblinNPCAI");
            }
            return dirty ? 1 : 0;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    // ============================================================
    // 哥布林弓手（远程）
    // ============================================================
    private static int BindArcher()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(ArcherPrefab);
        if (prefab == null) { Debug.LogWarning("[EnemyAIBind] 找不到 " + ArcherPrefab); return 0; }

        GameObject root = PrefabUtility.LoadPrefabContents(ArcherPrefab);
        try
        {
            bool dirty = false;

            // ArcherNPC 是外观控制器，必须保留（ArcherBrain 通过它写 Action/Dir）
            ArcherBrain brain = root.GetComponent<ArcherBrain>();
            if (brain == null) { brain = root.AddComponent<ArcherBrain>(); dirty = true; }

            brain.attacks = MergeAttacks(brain.attacks, ArcherBrain.MakeDefaultAttacks());
            dirty = true;
            // 施法者人格：preferredGap 6.5 / caution 0.75，正是"远程脆皮"该有的样子
            brain.personality = EnemyPersonality.Caster();
            dirty = true;

            // 脆皮远程：血少、跑得慢一点、闪避积极（被近身就完了）
            brain.walkSpeed = 1.8f;
            brain.chaseRadius = 11f;          // 视野要远，不然玩家站着射它它不知道
            brain.loseExtra = 3f;
            brain.hurtStun = 0.33f;
            brain.dodgeSpeed = 6.5f;
            brain.dodgeDuration = 0.22f;
            brain.dodgeInvincible = 0.15f;
            brain.dodgeCooldown = 2.6f;
            brain.deathHold = 1.85f;
            brain.keepMin = 4.2f;
            brain.keepMax = 8.0f;
            brain.arrowSpeed = 15f;
            brain.arrowHitstop = 0.09f;
            brain.logBrain = false;

            if (root.GetComponent<EnemySense>() == null) { root.AddComponent<EnemySense>(); dirty = true; }
            if (root.GetComponent<EnemyMotor>() == null) { root.AddComponent<EnemyMotor>(); dirty = true; }

            // 远程脆皮：血量对齐策划 §「普通敌人 50」
            EnemyHealth hp = root.GetComponent<EnemyHealth>();
            if (hp != null && !Mathf.Approximately(hp.maxHp, 50f)) { hp.maxHp = 50f; dirty = true; }

            if (dirty)
            {
                PrefabUtility.SaveAsPrefabAsset(root, ArcherPrefab);
                Debug.Log("[EnemyAIBind] 弓手：已挂 ArcherBrain（射箭 / 保持 4.2~8m / 被贴身后撤），"
                    + "招式表 = " + brain.attacks.Length + " 条，人格 = " + brain.personality.label);
            }
            return dirty ? 1 : 0;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    // ============================================================
    /// <summary>
    /// 招式表按【名字】合并：代码里的同名招式覆盖 prefab 的旧数值，prefab 里额外加的招式保留。
    ///
    /// 为什么不是"为空才填"：那样改完判定盒 / 距离档位，跑一遍菜单 5 却发现 prefab 里
    /// 还是旧值（实测出现过：判定盒都换成真实碰撞盒了，游戏里还是"原地砸空气打到人"）。
    /// 招式表的真源就是 `XxxBrain.MakeDefaultAttacks()`，要手调就改代码，别改 Inspector。
    /// </summary>
    private static AttackSpec[] MergeAttacks(AttackSpec[] current, AttackSpec[] codeDefaults)
    {
        if (codeDefaults == null || codeDefaults.Length == 0) return current;
        if (current == null || current.Length == 0) return codeDefaults;

        var list = new System.Collections.Generic.List<AttackSpec>(current);
        for (int i = 0; i < codeDefaults.Length; i++)
        {
            AttackSpec d = codeDefaults[i];
            if (d == null) continue;
            int idx = list.FindIndex(x => x != null && x.name == d.name);
            if (idx >= 0) list[idx] = d;      // 同名 → 代码版本覆盖
            else list.Add(d);                 // 新招式 → 追加
        }
        return list.ToArray();
    }

    private static bool RemoveIfPresent<T>(GameObject go) where T : Component
    {
        T c = go.GetComponent<T>();
        if (c == null) return false;
        Object.DestroyImmediate(c, true);
        Debug.Log("[EnemyAIBind] 移除旧组件 " + typeof(T).Name + "（" + go.name + "）");
        return true;
    }

    /// <summary>场景自检：确认实例上真的有 Brain，且没有两套 AI</summary>
    [MenuItem("Tools/敌人/6 - 检查AI接入结果", false, 6)]
    public static void VerifyScene()
    {
        var scene = SceneManager.GetActiveScene();
        if (!scene.isLoaded) return;

        var sb = new System.Text.StringBuilder();
        sb.AppendLine("=== 敌人 AI 接入检查（" + scene.name + "）===");

        foreach (var root in scene.GetRootGameObjects())
            Walk(root.transform, sb);

        Debug.Log(sb.ToString());
    }

    private static void Walk(Transform t, System.Text.StringBuilder sb)
    {
        var agent = t.GetComponent<EnemyAgentBase>();
        if (agent != null)
        {
            var poise = t.GetComponent<EnemyPoise>();
            var legacy = t.GetComponent<GoblinNPCAI>();
            var hp = t.GetComponent<EnemyHealth>();
            sb.Append(t.name).Append("：")
              .Append(agent.GetType().Name)
              .Append("  hp=").Append(hp != null ? hp.maxHp.ToString("0") : "无")
              .Append("  韧性=").Append(poise != null ? poise.maxPoise.ToString("0") : "无")
              .Append("  招式=").Append(agent.attacks != null ? agent.attacks.Length : 0)
              .Append("  人格=").Append(agent.personality != null ? agent.personality.label : "无")
              .Append(legacy != null ? "  ⚠️ 还有旧 GoblinNPCAI（会双写刚体）" : "")
              .AppendLine();
        }
        else if (t.GetComponent<GoblinNPCAI>() != null)
        {
            sb.Append(t.name).AppendLine("：⚠️ 只有旧 GoblinNPCAI（跑的是 Tools/敌人/5 之前的逻辑）");
        }

        for (int i = 0; i < t.childCount; i++) Walk(t.GetChild(i), sb);
    }
}
