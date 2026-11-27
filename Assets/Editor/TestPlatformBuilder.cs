using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

/// <summary>
/// 分区分台测试场（World_Demo）。
///
/// 需求（2026-11-27）：每个 / 每几个怪物一块平台，平台之间悬空、只靠一座桥相连，
/// **桥只有主角能过、怪物过不去**；按地形分组（沙漠 / 森林 / 城市）。
///
/// 机制（不写任何新 AI 代码，靠现成的两份地面探测）：<br/>
///   · 桥的碰撞体放在新层 <c>Bridge</c>（第 11 层）；<br/>
///   · 主角的 <c>groundMask</c> 在 PlayerController.Awake 里 OR 上这一层 → 桥是地面，走得过去；<br/>
///   · 怪物的 <c>EnemyMotor.groundMask</c> 只含 <c>Ground</c>（第 8 层）→ 桥在它眼里不存在，
///     走到桥头「近/远双探针都探不到地面」= 悬崖，悬崖保护清掉水平速度，停在岸边。
/// 所以「能过 / 不能过」是同一套物理探测的两个结果，不是两套特权代码。
///
/// 坐标口径：Grid 原点 (0,0)，cell (x,y) 覆盖 [x,x+1]×[y,y+1]，地面顶面 y = 1.0。
///
/// 菜单：
///   Tools/测试场/1 - 分区平台与桥（World_Demo）  —— 幂等：先删旧 Bridges/TestPlates 再重建
///   Tools/测试场/2 - 校验分区（只读）            —— 打印台面、断崖、桥、怪物归属
/// </summary>
public static class TestPlatformBuilder
{
    public const string ScenePath = "Assets/Scenes/World_Demo.unity";
    private const string BackupPath = "Assets/Scenes/_backup/World_Demo_beforePlatforms.unity";
    private const string BridgePrefabPath = "Assets/Prefabs/Environment/ENV_Bridge_Wood.prefab";
    private const string BridgeLayerName = "Bridge";
    private const float GroundTop = 1f;

    // ============================================================
    // 台面表：X0..X1 是「保留地面的格区间」（含两端），
    // 相邻两块之间自然形成断崖，断崖中央架一座桥。
    // 地形跟着原地图走：0–84 沙漠、85–134 草地/森林、136–283 城镇。
    // 断崖位置刻意避开城镇道具（157/160/163/168/170/174/178/183/188/191/194/199/204/214/217）。
    // ============================================================
    private struct Plate
    {
        public string Id;       // 显示名
        public string Biome;    // 地形
        public string Purpose;  // 放什么怪
        public int X0, X1;
    }

    private static readonly Plate[] Plates =
    {
        new Plate { Id = "P1_出生营地", Biome = "沙漠", Purpose = "主角出生点 · 无怪", X0 = 0,   X1 = 33  },
        new Plate { Id = "P2_哥布林营地", Biome = "沙漠", Purpose = "哥布林 / 哥布林弓手 / 史莱姆 / 石像魔", X0 = 38,  X1 = 83  },
        new Plate { Id = "P3_森林",     Biome = "森林", Purpose = "狼人 / 兽人弩手 / 骷髅兵弓手（远程）", X0 = 88,  X1 = 134 },
        new Plate { Id = "P4_骷髅墓园", Biome = "城市", Purpose = "骷髅兵 / 骷髅法师", X0 = 139, X1 = 151 },
        new Plate { Id = "P5_城镇街区", Biome = "城市", Purpose = "掠夺者 / 企鹅 BOSS / 奶蛙 / 投弹手", X0 = 156, X1 = 218 },
        new Plate { Id = "P6_决斗场",   Biome = "城市", Purpose = "武士 / 浣熊（新作 1v1 单测）", X0 = 224, X1 = 249 },
        new Plate { Id = "P7_东端",     Biome = "城市", Purpose = "预留空场", X0 = 254, X1 = 283 },
    };

    // ============================================================
    // 怪物归属：只改 x，y 按「该处地形顶面 + 原相对高度」自动重算。
    // **x 必须选在平地（地形顶面 = 1.0）**：原图里有大片高低起伏的沙丘/台地
    // （21–29、30–33 高 3；40–43 高 5；45–51 高 7；105–109 是 -2 的坑），
    // 怪物站在坡上会被悬崖探针判成两侧都踩空而原地不动，这一条是 2026-11-27 实测踩出来的。
    // ============================================================
    private static readonly string[,] EnemyPlacement =
    {
        // 名字, x
        { "WE_Slime_01",      "39" },
        { "WE_Goblin_01",     "44" },
        { "WE_Slime_02",      "52" },
        { "WE_Goblin_02",     "59" },
        { "WE_Slime_03",      "63" },
        { "WE_StoneGolem_01", "70" },
        { "WE_Goblin_03",     "75" },
        { "WE_Archer_01",     "80" },

        { "Werewolf",         "96" },
        { "OrcCrossbow",      "113" },
        { "WE_Archer_02",     "126" },

        { "Skeleton",         "142" },
        { "SkeletonMage",     "148" },

        { "WE_Raider_01",     "158" },
        { "WE_PenguinBoss_01", "190" },
        { "Naiwa",            "197" },
        { "Bomber",           "206" },

        { "Samurai",          "232" },
        { "Raccoon",          "243" },
    };

    // ============================================================
    // 入口
    // ============================================================
    [MenuItem("Tools/测试场/1 - 分区平台与桥（World_Demo）")]
    public static void BuildMenu()
    {
        string report = Build();
        Debug.Log(report);
        ShowNotification("分区平台与桥：已重建完成");
    }

    private static void ShowNotification(string msg)
    {
        var sv = SceneView.lastActiveSceneView;
        if (sv != null) sv.ShowNotification(new GUIContent(msg));
    }

    [MenuItem("Tools/测试场/2 - 校验分区（只读）")]
    public static void ValidateMenu()
    {
        Debug.Log(Validate());
    }

    public static string Build()
    {
        var sb = new StringBuilder();
        sb.AppendLine("[分区平台] 开始");

        // 0) 打开场景（若当前不是 World_Demo）
        Scene active = EditorSceneManager.GetActiveScene();
        if (active.path != ScenePath)
        {
            // 不用 SaveCurrentModifiedScenesIfUserWantsTo：它会在无头/自动执行时弹模态框把编辑器卡住
            if (active.isDirty) EditorSceneManager.SaveScene(active);
            active = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        }

        // 1) 首次执行前备份场景（只备一次，不覆盖）
        if (!AssetDatabase.LoadAssetAtPath<SceneAsset>(BackupPath))
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(BackupPath));
            if (AssetDatabase.CopyAsset(ScenePath, BackupPath)) sb.AppendLine("  备份 → " + BackupPath);
            AssetDatabase.Refresh();
        }

        // 2) 桥层
        int bridgeLayer = EnsureLayer(BridgeLayerName, 11);
        sb.AppendLine("  桥层 = " + bridgeLayer + " (" + BridgeLayerName + ")");

        // 3) 清掉旧结构（幂等）
        DestroyRoot("Bridges");
        DestroyRoot("TestPlates");

        // 4) 挖断崖：相邻台面之间的空档
        var chasms = new List<Vector2Int>();
        for (int i = 0; i < Plates.Length - 1; i++)
        {
            int a = Plates[i].X1 + 1;
            int b = Plates[i + 1].X0;      // 不含
            if (b > a) chasms.Add(new Vector2Int(a, b));
        }
        int carvedTiles = CarveChasms(chasms);
        sb.AppendLine("  挖断崖 " + chasms.Count + " 处，清除 " + carvedTiles + " 格");

        // 5) 架桥
        var bridgesRoot = new GameObject("Bridges");
        bridgesRoot.transform.SetParent(null);
        int bridgeCount = 0;
        foreach (var c in chasms)
        {
            if (BuildBridge(bridgesRoot.transform, c.x, c.y, bridgeLayer, sb)) bridgeCount++;
        }
        sb.AppendLine("  架桥 " + bridgeCount + " 座");

        // 6) 台面标记（方便在 Hierarchy 里定位 / 相机对焦）
        var platesRoot = new GameObject("TestPlates");
        foreach (var p in Plates)
        {
            var go = new GameObject(p.Id + "（" + p.Biome + "）");
            go.transform.SetParent(platesRoot.transform, false);
            go.transform.position = new Vector3(p.X0, GroundTop + 2f, 0f);
            var tag = go.AddComponent<PlateMarker>();
            tag.biome = p.Biome;
            tag.purpose = p.Purpose;
            tag.x0 = p.X0;
            tag.x1 = p.X1;
        }

        // 7) 怪物归位
        int moved = 0;
        var missing = new List<string>();
        for (int i = 0; i < EnemyPlacement.GetLength(0); i++)
        {
            string name = EnemyPlacement[i, 0];
            float x = float.Parse(EnemyPlacement[i, 1], System.Globalization.CultureInfo.InvariantCulture);
            var go = FindInScene(name);
            if (go == null) { missing.Add(name); continue; }
            var pos = go.transform.position;
            // 原 y 是「站在 y=1 的地面上」的值，换到别处时按新地形顶面平移同样的相对高度
            float top = TilemapTopAt(x);
            float y = (top > -50f) ? top + (pos.y - GroundTop) : pos.y;
            go.transform.position = new Vector3(x, y, pos.z);
            moved++;
        }
        sb.AppendLine("  怪物归位 " + moved + " 个" + (missing.Count > 0 ? "，未找到：" + string.Join("/", missing.ToArray()) : ""));

        // 8) 掉坑兜底
        int guards = AttachFallGuard();
        sb.AppendLine("  挂 FallGuard " + guards + " 个");

        // 9) 保存
        EditorSceneManager.MarkSceneDirty(active);
        EditorSceneManager.SaveScene(active);
        AssetDatabase.SaveAssets();
        sb.AppendLine("[分区平台] 完成并已保存场景");
        return sb.ToString();
    }

    // ============================================================
    // 实现
    // ============================================================
    private static int EnsureLayer(string name, int preferredIndex)
    {
        int existing = LayerMask.NameToLayer(name);
        if (existing >= 0) return existing;

        var assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset");
        if (assets == null || assets.Length == 0) return 0;
        var so = new SerializedObject(assets[0]);
        var layers = so.FindProperty("layers");
        for (int i = 0; i < layers.arraySize; i++)
        {
            if (layers.GetArrayElementAtIndex(i).stringValue == name) return i;
        }
        if (preferredIndex >= 0 && preferredIndex < layers.arraySize &&
            string.IsNullOrEmpty(layers.GetArrayElementAtIndex(preferredIndex).stringValue))
        {
            layers.GetArrayElementAtIndex(preferredIndex).stringValue = name;
            so.ApplyModifiedProperties();
            AssetDatabase.SaveAssets();
            return preferredIndex;
        }
        return 0;
    }

    private static void DestroyRoot(string name)
    {
        var scene = EditorSceneManager.GetActiveScene();
        var list = new List<GameObject>();
        foreach (var r in scene.GetRootGameObjects()) if (r.name == name) list.Add(r);
        foreach (var go in list) Object.DestroyImmediate(go);
    }

    private static int CarveChasms(List<Vector2Int> chasms)
    {
        var grid = GameObject.Find("Grid");
        if (grid == null) return 0;
        var tms = grid.GetComponentsInChildren<Tilemap>(true);
        int cleared = 0;

        foreach (var tm in tms)
        {
            bool touched = false;
            var b = tm.cellBounds;
            foreach (var c in chasms)
            {
                for (int x = c.x; x < c.y; x++)
                {
                    for (int y = b.yMin; y <= b.yMax; y++)
                    {
                        var cell = new Vector3Int(x, y, 0);
                        if (tm.GetTile(cell) == null) continue;
                        tm.SetTile(cell, null);
                        cleared++;
                        touched = true;
                    }
                }
            }
            if (touched) tm.RefreshAllTiles();
        }
        return cleared;
    }

    private static bool BuildBridge(Transform parent, int x0, int x1, int layer, StringBuilder sb)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(BridgePrefabPath);
        if (prefab == null) { sb.AppendLine("  ! 找不到桥预制体 " + BridgePrefabPath); return false; }

        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
        go.name = "Bridge_" + x0 + "_" + x1;
        go.layer = layer;

        var sr = go.GetComponent<SpriteRenderer>();
        var bc = go.GetComponent<BoxCollider2D>();
        float gap = x1 - x0;

        // 宽度：桥面盖住断崖 + 两侧各留 0.35 的搭接，避免落脚点在缝上
        if (sr != null && sr.sprite != null)
        {
            float spriteW = sr.sprite.bounds.size.x;
            float scaleX = (gap + 0.7f) / spriteW;
            go.transform.localScale = new Vector3(scaleX, 1f, 1f);
            sr.sortingLayerName = "Ground";
            sr.sortingOrder = 20;              // 高于 GroundShade(2)/GroundStrata(3)，低于 Gameplay 里的角色
        }

        // 高度：让碰撞体顶面正对地面顶面 y = 1.0（桥与台面齐平，走过去不绊脚）
        float top = (bc != null) ? (bc.offset.y + bc.size.y * 0.5f) : 0f;
        go.transform.position = new Vector3((x0 + x1) * 0.5f, GroundTop - top, 0f);
        return true;
    }

    /// <summary>
    /// 取 x 处「地形」（TilemapCollider2D）的顶面高度。找不到返回 -99。
    ///
    /// 必须只认 TilemapCollider2D：城镇里的酒桶 / 货箱 / 触发区（InteractZone）也在 Ground 层，
    /// 普通 Raycast 会打在桶盖上，怪物就会被摆到桶顶。
    /// </summary>
    private static float TilemapTopAt(float x)
    {
        int mask = LayerMask.GetMask("Ground");
        var hits = Physics2D.RaycastAll(new Vector2(x, 14f), Vector2.down, 40f, mask);
        float best = -99f;
        foreach (var h in hits)
        {
            if (h.collider == null) continue;
            if (h.collider.GetComponent<TilemapCollider2D>() == null) continue;
            if (h.point.y > best) best = h.point.y;
        }
        return best;
    }

    private static GameObject FindInScene(string name)
    {
        foreach (var r in EditorSceneManager.GetActiveScene().GetRootGameObjects())
        {
            var found = FindRecursive(r.transform, name);
            if (found != null) return found;
        }
        return null;
    }

    private static GameObject FindRecursive(Transform t, string name)
    {
        if (t.name == name) return t.gameObject;
        foreach (Transform c in t)
        {
            var found = FindRecursive(c, name);
            if (found != null) return found;
        }
        return null;
    }

    private static int AttachFallGuard()
    {
        int n = 0;
        foreach (var mb in Object.FindObjectsOfType<MonoBehaviour>())
        {
            if (mb == null) continue;
            string tn = mb.GetType().Name;
            bool isActor = tn == "PlayerController" || tn == "EnemyHealth";
            if (!isActor) continue;
            var go = mb.gameObject;
            if (go.GetComponent<FallGuard>() == null) { go.AddComponent<FallGuard>(); n++; }
        }
        return n;
    }

    // ============================================================
    // 只读校验
    // ============================================================
    public static string Validate()
    {
        var sb = new StringBuilder();
        sb.AppendLine("[校验] 台面 / 断崖 / 桥 / 怪物");
        var grid = GameObject.Find("Grid");
        var ground = new Dictionary<string, Tilemap>();
        if (grid != null)
            foreach (var tm in grid.GetComponentsInChildren<Tilemap>(true))
                ground[tm.name + "@" + (tm.transform.parent != null ? tm.transform.parent.name : "-")] = tm;

        foreach (var p in Plates)
        {
            sb.AppendLine(string.Format("  {0}（{1}）x {2}..{3}  {4}", p.Id, p.Biome, p.X0, p.X1, p.Purpose));
        }

        var bridges = GameObject.Find("Bridges");
        sb.AppendLine("  Bridges 根=" + (bridges != null) + " 子物体=" + (bridges != null ? bridges.transform.childCount : 0));
        if (bridges != null)
        {
            foreach (Transform c in bridges.transform)
            {
                var bc = c.GetComponent<BoxCollider2D>();
                var sr = c.GetComponent<SpriteRenderer>();
                float topY = c.position.y + (bc != null ? bc.offset.y + bc.size.y * 0.5f : 0f);
                sb.AppendLine(string.Format("    {0} x={1:F2} 顶面y={2:F3} layer={3} 排序={4}",
                    c.name, c.position.x, topY, c.gameObject.layer,
                    sr != null ? sr.sortingLayerName + "/" + sr.sortingOrder : "-"));
            }
        }

        // 每块台面上实际有几个怪
        foreach (var p in Plates)
        {
            var names = new List<string>();
            foreach (var mb in Object.FindObjectsOfType<MonoBehaviour>())
            {
                if (mb == null || mb.GetType().Name != "EnemyHealth") continue;
                float x = mb.transform.position.x;
                if (x >= p.X0 && x <= p.X1 + 1) names.Add(mb.name);
            }
            sb.AppendLine(string.Format("  {0}: {1}", p.Id, names.Count == 0 ? "（空）" : string.Join(", ", names.ToArray())));
        }
        return sb.ToString();
    }
}
