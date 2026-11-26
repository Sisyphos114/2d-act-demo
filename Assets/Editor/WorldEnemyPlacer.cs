using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 按区域把怪物放进世界场景（幂等）。
///
/// 区域依据 `World_Demo` 的实测地形（Ground 图层射线扫出来的）：
///   沙漠   x   0 ~  85   地面 y≈1（x≈30~55 有一段高台 y=3~7，不放怪）
///   高地   x  85 ~ 135   地面 y≈1（x≈120 有个坑，x≈130 抬到 y=2）
///   城镇   x 135 ~ 285   **杂兵一只都不放**（6 个功能区是基地建设内容）；
///                        唯一的例外是 x≈175 的臭企鹅 Boss（见下方说明）
///   掠夺者放在 x≈134 —— 高地和城镇的交界，是玩家出门/回城的门神
///
/// 设计意图（用户 2026-10-23 拍板「安全城镇 + 野外刷怪」）：
///   沙漠 = 杂兵教学区（哥布林 + 史莱姆，数量多、单个弱）
///   高地 = 压力区（哥布林 + 弓手，远程和近战交替，逼玩家走位）
///   城门口 = 精英门槛（一只掠夺者，打赢了才算"出师"）
///
/// ⚠️ 2026-10-23 例外：**城镇里的臭企鹅 Boss**。用户点名"把臭企鹅接进城镇当 Boss"，
///   所以 x=入城后的主街上放一只 `PenguinBoss`（400 血、顶部血条）。
///   这**不放宽**「城镇不刷杂兵」的规则 —— 城内巡逻杂兵仍然是 0，
///   Boss 是唯一例外，且只有这一只（新增 insideTown=true 标记专门标识）。
///
/// 幂等：所有实例都命名为 `WE_<Kind>_<n>`，重跑时先删同名再重建，
/// **不会**动玩家手动摆的怪（没有 WE_ 前缀的都保留）。
///
/// ⚠️ 这个菜单会**写场景文件**。World_Demo 如果正在被另一个 agent 调整布局，
/// 请在它完工后再跑（跑完会自动保存场景）。
///
/// 菜单：Tools/敌人/9 - 放置世界怪物（幂等）
/// </summary>
public static class WorldEnemyPlacer
{
    private const string ROOT_NAME = "Enemies";

    private class Spawn
    {
        public string kind;
        public string prefabPath;
        public float x;
        public bool insideTown;     // true = 打破「城镇安全区」的 Boss（检查报告里单独标出来）
        public Spawn(string k, string p, float x, bool town = false)
        { kind = k; prefabPath = p; this.x = x; insideTown = town; }
    }

    // ------------------------------------------------------------
    // 配置：要放什么、放哪里（只写 x，y 由地面射线决定）
    // ------------------------------------------------------------
    private static readonly Spawn[] Table =
    {
        // ---- 沙漠（杂兵教学区）----
        new Spawn("Goblin", "Assets/Prefabs/Goblin.prefab",        16f),
        new Spawn("Slime",  "Assets/Prefabs/Slime.prefab",         20f),   // 避开 x≈30~55 的高台
        new Spawn("Slime",  "Assets/Prefabs/Slime.prefab",         62f),
        new Spawn("Goblin", "Assets/Prefabs/Goblin.prefab",        70f),
        new Spawn("Slime",  "Assets/Prefabs/Slime.prefab",         78f),

        // ---- 高地（压力区：近战 + 远程交替）----
        new Spawn("Goblin", "Assets/Prefabs/Goblin.prefab",        96f),
        new Spawn("Archer", "Assets/Prefabs/GoblinArcher.prefab", 110f),
        new Spawn("Archer", "Assets/Prefabs/GoblinArcher.prefab", 128f),

        // ---- 城门口（精英门槛）----
        new Spawn("Raider", "Assets/Prefabs/Raider.prefab",       134f),

        // ---- 城镇里的 Boss（用户指定的唯一例外）----
        // 入城主街 x≈175：过了门神掠夺者、还没到 6 个功能区深处，
        // 玩家一进城就能看见这个大个子，但不会被它堵在门口。
        new Spawn("PenguinBoss", "Assets/Prefabs/PenguinBoss.prefab", 175f, true),
    };

    [MenuItem("Tools/敌人/9 - 放置世界怪物（幂等）", false, 9)]
    public static void PlaceAll()
    {
        Scene scene = SceneManager.GetActiveScene();
        int groundMask = LayerMask.GetMask("Ground");
        if (groundMask == 0)
        {
            Debug.LogError("[WorldEnemyPlacer] 工程里没有 Ground 图层，无法吸附地面");
            return;
        }

        // 1) 清掉上一轮生成的（只认 WE_ 前缀）
        Transform root = FindOrCreateRoot(scene);
        var stale = new System.Collections.Generic.List<GameObject>();
        for (int i = 0; i < root.childCount; i++)
        {
            Transform c = root.GetChild(i);
            if (c != null && c.name.StartsWith("WE_")) stale.Add(c.gameObject);
        }
        for (int i = 0; i < stale.Count; i++) Object.DestroyImmediate(stale[i]);

        // 2) 逐个放
        var counter = new System.Collections.Generic.Dictionary<string, int>();
        int placed = 0, failed = 0;

        for (int i = 0; i < Table.Length; i++)
        {
            Spawn s = Table[i];
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(s.prefabPath);
            if (prefab == null)
            {
                Debug.LogWarning("[WorldEnemyPlacer] 找不到 prefab：" + s.prefabPath + "（该区域这个怪跳过）");
                failed++;
                continue;
            }

            // 地面高度
            // ⚠️ 2026-10-23 修复：不能用 Physics2D.Raycast 直接取第一个命中。
            // 工程设置 m_QueriesHitTriggers = 1（射线会命中触发器），而城镇里的
            // `InteractZone` 是一批半径 1~1.7 的圆形**触发器**、且挂在 Ground 层。
            // 结果：x=175 的 Boss 被放在触发器圆顶 y=3.203 上，离真实地面 y=1.0 有 2.2m，
            // 悬空 → IsGrounded() 恒 false → 不追击也不飞踢（表现成「不会跑过来打我」）。
            // 所以要 RaycastAll 后手动跳过 isTrigger，只认实体地面。
            string groundName;
            float groundY = FindGroundY(s.x, 20f, 40f, groundMask, out groundName);
            if (float.IsNaN(groundY))
            {
                Debug.LogWarning("[WorldEnemyPlacer] x=" + s.x + " 找不到实体地面，跳过 " + s.kind);
                failed++;
                continue;
            }

            int n = counter.ContainsKey(s.kind) ? counter[s.kind] + 1 : 1;
            counter[s.kind] = n;

            // 城镇例外要有声台账：`Tools/敌人/10` 的报告里会单独标出来，
            // 免得哪天有人顺着「安全城镇」的旧约定把它当 bug 删掉。
            if (s.insideTown)
                Debug.Log("[WorldEnemyPlacer] ⚠️ " + s.kind + " 放在城镇内 x=" + s.x
                    + "（用户指定的例外：城内唯一一只 Boss，杂兵仍然为 0）");

            GameObject inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            // ⚠️ 顺序很重要：ActorScale 是按**物体名**去体型表里查的。
            // 如果先改名成 WE_xxx，表里查不到 → scale 会退回 1（实测：哥布林变成 1.43 倍大）。
            // 所以先用 prefab 原名（Goblin / Raider / Slime）应用体型，最后再改成幂等名。
            inst.name = prefab.name;
            inst.transform.SetParent(root, true);
            inst.transform.position = new Vector3(s.x, groundY, 0f);
            inst.transform.rotation = Quaternion.identity;

            ActorSorting.Apply(inst);                                    // Gameplay 层，order 1
            string info;
            ActorRig.Fit(inst, out info);                                // 碰撞箱按像素拟合
            float sc = ActorScale.ApplyForMount(inst, groundY);          // 体型统一（保持脚底）
            AlignFeet(inst, groundY);                                    // 碰撞盒底边贴地

            inst.name = "WE_" + s.kind + "_" + n.ToString("00");

            Undo.RegisterCreatedObjectUndo(inst, "WorldEnemy " + inst.name);
            placed++;

            Debug.Log("[WorldEnemyPlacer] " + inst.name + "  x=" + s.x.ToString("0.0")
                + " 地面y=" + groundY.ToString("0.00") + "（踩在「" + groundName + "」上）"
                + " 碰撞箱=" + info
                + " scale=" + sc.ToString("0.000"));
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);

        Debug.Log("[WorldEnemyPlacer] 完成：" + placed + " 只已放置，"
            + failed + " 只跳过。场景已保存（" + scene.path + "）");
        Report();
    }

    /// <summary>
    /// 从高处向下打射线找**实体**地面（自动跳过触发器），返回命中点的 y；找不到返回 NaN。
    ///
    /// 为什么不能用 Physics2D.Raycast：工程里 m_QueriesHitTriggers = 1，
    /// 而城镇的 `InteractZone`（圆形触发器，半径 1~1.7）挂在 Ground 层，
    /// 直接取第一个命中会把怪放到触发器顶上，离地 2m 悬空。
    /// </summary>
    private static float FindGroundY(float x, float fromY, float maxDist, int mask, out string hitName)
    {
        hitName = "";
        RaycastHit2D[] hits = Physics2D.RaycastAll(new Vector2(x, fromY), Vector2.down, maxDist, mask);
        if (hits == null || hits.Length == 0) return float.NaN;

        // RaycastAll 不保证按距离排序，自己排一遍
        System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

        string skipped = "";
        for (int i = 0; i < hits.Length; i++)
        {
            RaycastHit2D h = hits[i];
            if (h.collider == null) continue;
            if (h.collider.isTrigger)
            {
                skipped += (skipped.Length == 0 ? "" : "、") + h.collider.name;
                continue;
            }
            hitName = h.collider.name;
            if (skipped.Length > 0)
                Debug.Log("[WorldEnemyPlacer] x=" + x.ToString("0.0") + " 已跳过触发器「" + skipped
                    + "」，真正的地面是「" + hitName + "」 y=" + h.point.y.ToString("0.00"));
            return h.point.y;
        }

        // 全是触发器 → 宁可报错也不要把怪悬在半空
        Debug.LogWarning("[WorldEnemyPlacer] x=" + x.ToString("0.0") + " 下方只有触发器（"
            + skipped + "），没有实体地面");
        return float.NaN;
    }

    [MenuItem("Tools/敌人/10 - 检查世界怪物分布", false, 10)]
    public static void Report()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("=== 世界怪物分布（World_Demo）===");

        Transform root = FindRoot();
        if (root == null) { sb.AppendLine("  没有 Enemies 节点 —— 还没放置过"); Debug.Log(sb.ToString()); return; }

        int goblin = 0, archer = 0, raider = 0, slime = 0, boss = 0;
        for (int i = 0; i < root.childCount; i++)
        {
            Transform c = root.GetChild(i);
            string n = c.name;
            bool isBoss = n.Contains("Boss");
            if (isBoss) boss++;
            else if (n.Contains("Goblin")) goblin++;
            else if (n.Contains("Archer")) archer++;
            else if (n.Contains("Raider")) raider++;
            else if (n.Contains("Slime")) slime++;

            string zone = ZoneOf(c.position.x, isBoss);
            sb.AppendLine("  " + n.PadRight(16) + " x=" + c.position.x.ToString("0.0").PadLeft(7)
                + " y=" + c.position.y.ToString("0.00").PadLeft(7) + "  " + zone);
        }
        sb.AppendLine("  小计：哥布林 " + goblin + " · 弓手 " + archer
            + " · 掠夺者 " + raider + " · 史莱姆 " + slime
            + " · Boss " + boss + "（共 " + root.childCount + "）");
        Debug.Log(sb.ToString());
    }

    private static string ZoneOf(float x, bool isBoss = false)
    {
        if (x < 85f) return "沙漠";
        if (x < 135f) return "高地";
        if (x < 150f) return "城门外";
        if (isBoss) return "城镇·Boss（用户指定的唯一例外）";
        return "城镇（应是安全区！）";
    }

    private static Transform FindRoot()
    {
        GameObject go = GameObject.Find(ROOT_NAME);
        return go != null ? go.transform : null;
    }

    private static Transform FindOrCreateRoot(Scene scene)
    {
        GameObject go = GameObject.Find(ROOT_NAME);
        if (go != null) return go.transform;

        go = new GameObject(ROOT_NAME);
        SceneManager.MoveGameObjectToScene(go, scene);
        go.transform.position = Vector3.zero;
        Undo.RegisterCreatedObjectUndo(go, "Create Enemies root");
        return go.transform;
    }

    /// <summary>碰撞盒底边对齐地面。同 EnemyMount.AlignFeet 的手算逻辑（bounds 在编辑模式不可信）</summary>
    private static void AlignFeet(GameObject go, float groundY)
    {
        BoxCollider2D col = go.GetComponent<BoxCollider2D>();
        if (col == null) return;
        float scaleY = go.transform.localScale.y;
        float feet = go.transform.position.y + (col.offset.y - col.size.y * 0.5f) * scaleY;
        float dy = groundY - feet;
        if (Mathf.Abs(dy) < 0.001f) return;
        go.transform.position += new Vector3(0f, dy, 0f);
    }
}
