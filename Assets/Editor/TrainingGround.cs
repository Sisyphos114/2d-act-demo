using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

/// <summary>
/// 城镇 Demo 训练场扩展（M09-A，只新增，不删改既有内容）。
///
/// 菜单：
///   Tools/训练场/生成训练场（新增到城镇Demo）  —— 幂等：已存在 TrainingGround 时直接中止，绝不覆盖/删除
///   Tools/训练场/补深沟背板（只新增）          —— 单独补 Grid/TrainingBackdrop（已存在则中止）
///   Tools/训练场/校验训练场布局（Edit）        —— Edit 模式只读断言 L1–L11
///   Tools/训练场/校验训练场可通行（Play）      —— 必须先进入 Play，物理实测 P1–P7
///   Tools/训练场/相机 - 概览 / 跑动滑铲 / 跳跃 / 深沟 / 攻击靶场
///
/// 设计依据（角色实际参数，见 PlayerController.cs）：
///   走路 7u/s、奔跑 11u/s；蓄力跳顶点 0.6–3.4u，二段跳另加 2.29u；
///   长滑铲 ≈10.2u（奔跑中 Shift+方向 → LeftControl），**不缩小碰撞体** → 不做实体低矮通道，
///   滑铲区用 23u 平直助跑道 + 纯视觉拱门表现。
///
/// 坐标系：Grid 原点 (0,0)，cell (x,y) 覆盖 [x,x+1]×[y,y+1]，地面顶面 y = 1.0（cell y=0）。
/// </summary>
public static class TrainingGround
{
    public const string ScenePath = "Assets/Scenes/Town_Demo.unity";
    public const string RootName = "TrainingGround";
    private const float GroundTop = 1.0f;

    // ---- 地面延伸区间（新增格）----
    private const int GroundXMin = 87;
    private const int GroundXMax = 133;
    private const int GroundYMin = -10;
    private const int GroundYMax = 0;

    // ---- 深沟：x 114..118，只保留 y ≤ -2（顶面 -1.0，深 2）----
    private const int TrenchMin = 114;
    private const int TrenchMax = 118;

    // ---- 跳跃岩台（含端点，cell 区间）----
    private struct Block
    {
        public string Name;
        public int X0, X1, Y0, Y1;
        public float TopY { get { return Y1 + 1f; } }
    }

    private static readonly Block[] Blocks =
    {
        new Block { Name = "TRN_Step_S1", X0 = 98, X1 = 99, Y0 = 1, Y1 = 1 },   // 顶 2.0
        new Block { Name = "TRN_Step_S2", X0 = 101, X1 = 102, Y0 = 1, Y1 = 2 }, // 顶 3.0
        new Block { Name = "TRN_Step_S3", X0 = 104, X1 = 105, Y0 = 1, Y1 = 3 }, // 顶 4.0
        new Block { Name = "TRN_Step_S4", X0 = 108, X1 = 109, Y0 = 5, Y1 = 5 }, // 顶 6.0（浮空）
        new Block { Name = "TRN_Step_S5", X0 = 111, X1 = 112, Y0 = 6, Y1 = 6 }, // 顶 7.0（浮空）
    };

    private const string GroundTilePath = "Assets/Art/Tiles/RT_TownGround.asset";
    private const string PlatformTilePath = "Assets/Art/Tiles/RT_RockTerrain.asset";

    // ---- 深沟背板（纯视觉，无碰撞；压在 Ground 之下，补掉「能看穿到天空」的空洞）----
    public const string BackdropName = "TrainingBackdrop";
    private static readonly string[] BackdropTilePaths =
    {
        "Assets/Art/Tiles/TileAssets/Town/Tile_TG_Fill.asset",
        "Assets/Art/Tiles/TileAssets/Town/Tile_TG_Fill_2.asset",
        "Assets/Art/Tiles/TileAssets/Town/Tile_TG_Fill_3.asset",
    };
    private const int BackdropRowMin = -1;   // 深沟空缺格 y=-1..0
    private const int BackdropRowMax = 0;
    private static readonly Color BackdropTint = new Color(0.34f, 0.29f, 0.25f, 1f);

    // ================================================================ 生成
    [MenuItem("Tools/训练场/生成训练场（新增到城镇Demo）")]
    public static void GenerateMenu()
    {
        string report = Generate();
        if (report.StartsWith("ABORT")) Debug.LogWarning(report);
        else Debug.Log(report);
    }

    public static string Generate()
    {
        Scene scene = FindOrOpenTownScene(out bool opened);
        if (!scene.IsValid()) return "ABORT：找不到 " + ScenePath;

        Scene prevActive = SceneManager.GetActiveScene();
        SceneManager.SetActiveScene(scene);

        try
        {
            // ---------- 幂等护栏 ----------
            foreach (var existing in scene.GetRootGameObjects())
                if (existing.name == RootName)
                    return "ABORT：已存在 " + RootName + "，本工具只做新增，不覆盖。" +
                           "如需重建请手动删除该根节点后重跑（不会自动删除）。";

            var groundTile = AssetDatabase.LoadAssetAtPath<TileBase>(GroundTilePath);
            var platformTile = AssetDatabase.LoadAssetAtPath<TileBase>(PlatformTilePath);
            if (groundTile == null) return "ABORT：缺少 " + GroundTilePath;
            if (platformTile == null) return "ABORT：缺少 " + PlatformTilePath;

            Transform grid = FindInScene(scene, "Grid");
            if (grid == null) return "ABORT：场景缺少 Grid";
            Tilemap ground = FindTilemap(grid, "Ground");
            if (ground == null) return "ABORT：Grid 下缺少 Ground Tilemap";

            int added = 0, skipped = 0;

            // ---------- 1. 延伸地面（只填空格）----------
            for (int x = GroundXMin; x <= GroundXMax; x++)
            {
                for (int y = GroundYMin; y <= GroundYMax; y++)
                {
                    if (x >= TrenchMin && x <= TrenchMax && y >= -1) continue; // 深沟
                    var pos = new Vector3Int(x, y, 0);
                    if (ground.HasTile(pos)) { skipped++; continue; }
                    ground.SetTile(pos, groundTile);
                    added++;
                }
            }

            // ---------- 2. 岩台 Tilemap（新建，不动既有）----------
            var platformGo = new GameObject("TrainingPlatforms");
            platformGo.transform.SetParent(grid, false);
            var platTm = platformGo.AddComponent<Tilemap>();
            var platRd = platformGo.AddComponent<TilemapRenderer>();
            var platCol = platformGo.AddComponent<TilemapCollider2D>();
            platformGo.layer = LayerMask.NameToLayer("Ground");
            platRd.sortingLayerName = "Ground";
            platRd.sortingOrder = 2;
            platRd.mode = TilemapRenderer.Mode.Chunk;
            platTm.tileAnchor = new Vector3(0.5f, 0.5f, 0f);
            platCol.enabled = true;

            int platCells = 0;
            foreach (var b in Blocks)
                for (int x = b.X0; x <= b.X1; x++)
                    for (int y = b.Y0; y <= b.Y1; y++)
                    {
                        platTm.SetTile(new Vector3Int(x, y, 0), platformTile);
                        platCells++;
                    }

            // ---------- 2.5 深沟背板（纯视觉，无碰撞）----------
            int backCells = BuildBackdrop(grid);

            // ---------- 3. 训练场根节点与分区 ----------
            var root = new GameObject(RootName);
            var cRun = Child(root, "Course_跑动滑铲");
            var cJump = Child(root, "Course_跳跃");
            var cGap = Child(root, "Course_深沟");
            var cAtk = Child(root, "Course_攻击靶场");

            // ---------- 4. 指路牌（INT_NoticeBoard，背景立面 = 关闭实体碰撞）----------
            Place("Assets/Prefabs/Interactables/INT_NoticeBoard.prefab", "TRN_Sign_Run", cRun, 74.6f, GroundTop, true);
            Place("Assets/Prefabs/Interactables/INT_NoticeBoard.prefab", "TRN_Sign_Slide", cRun, 88.6f, GroundTop, true);
            Place("Assets/Prefabs/Interactables/INT_NoticeBoard.prefab", "TRN_Sign_Jump", cJump, 96.6f, GroundTop, true);
            Place("Assets/Prefabs/Interactables/INT_NoticeBoard.prefab", "TRN_Sign_Gap", cGap, 113.0f, GroundTop, true);
            Place("Assets/Prefabs/Interactables/INT_NoticeBoard.prefab", "TRN_Sign_Attack", cAtk, 120.4f, GroundTop, true);

            // ---------- 5. 滑铲拱门（纯视觉，无碰撞：滑铲不缩碰撞体）----------
            // 两根石柱（1×1 叠 3 层）+ 木桥横梁；梁底 3.2 > 站立头顶 3.08
            for (int i = 0; i < 3; i++)
            {
                Place("Assets/Prefabs/Buildings/BLD_StoneWall.prefab", "TRN_Arch_L" + (i + 1), cRun, 82.6f, GroundTop + i, true);
                Place("Assets/Prefabs/Buildings/BLD_StoneWall.prefab", "TRN_Arch_R" + (i + 1), cRun, 86.4f, GroundTop + i, true);
            }
            Place("Assets/Prefabs/Environment/ENV_Bridge_Wood.prefab", "TRN_Arch_Beam", cRun, 84.5f, GroundTop + 2.2f, true);

            // ---------- 6. 跳跃区岩台顶装饰（纯视觉）----------
            Place("Assets/Prefabs/Environment/ENV_Rock_Small.prefab", "TRN_Rock_S1", cJump, 98.5f, 2.0f, true);
            Place("Assets/Prefabs/Environment/ENV_Rock_Small.prefab", "TRN_Rock_S3", cJump, 105.0f, 4.0f, true);
            Place("Assets/Prefabs/Environment/ENV_Rock_Small.prefab", "TRN_Rock_S4", cJump, 109.0f, 6.0f, true);

            // ---------- 7. 深沟两侧与靶场环境 ----------
            Place("Assets/Prefabs/Environment/ENV_Tree_Small.prefab", "TRN_Tree_GapL", cGap, 112.4f, GroundTop, true);
            Place("Assets/Prefabs/Environment/ENV_Tree_Small.prefab", "TRN_Tree_GapR", cGap, 119.6f, GroundTop, true);
            Place("Assets/Prefabs/Environment/ENV_Tree_Small.prefab", "TRN_Tree_End", cAtk, 131.0f, GroundTop, true);

            // ---------- 8. 靶场后挡墙（纯视觉）----------
            for (int row = 0; row < 4; row++)
            {
                Place("Assets/Prefabs/Buildings/BLD_StoneWall.prefab", "TRN_BackWall_A" + row, cAtk, 132.5f, GroundTop + row, true);
                Place("Assets/Prefabs/Buildings/BLD_StoneWall.prefab", "TRN_BackWall_B" + row, cAtk, 133.5f, GroundTop + row, true);
            }

            // ---------- 9. 训练木桩（可被轻攻击 / Strike 命中）----------
            float[] dummyX = { 122.5f, 126.0f, 129.5f };
            for (int i = 0; i < dummyX.Length; i++)
                MakeDummy(cAtk, i + 1, dummyX[i]);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);

            return "[训练场] 生成完成 · 场景 " + ScenePath +
                   "\n· 地面新增格 " + added + "（跳过已占用 " + skipped + "）" +
                   "\n· 岩台 Tilemap 新建，瓦片 " + platCells + " 格（RT_RockTerrain）" +
                   "\n· 深沟背板 Tilemap 新建，瓦片 " + backCells + " 格（无碰撞，压在 Ground 之下）" +
                   "\n· 分区 4 个 / 指路牌 5 / 滑铲拱门 7 件 / 岩台装饰 3 / 环境 3 / 后挡墙 8 / 训练木桩 3" +
                   "\n· 只新增：未改动既有 Tile、Prefab、Zone、Hero、相机。";
        }
        finally
        {
            if (prevActive.IsValid() && prevActive != scene) SceneManager.SetActiveScene(prevActive);
            if (opened) EditorSceneManager.CloseScene(scene, true);
        }
    }

    // ================================================================ 深沟背板（只新增）
    [MenuItem("Tools/训练场/补深沟背板（只新增）")]
    public static void AddBackdropMenu() { Debug.Log(AddBackdrop()); }

    /// <summary>只补一条深沟背板；已存在则中止，绝不覆盖。</summary>
    public static string AddBackdrop()
    {
        Scene scene = FindOrOpenTownScene(out bool opened);
        if (!scene.IsValid()) return "ABORT：找不到 " + ScenePath;

        Scene prevActive = SceneManager.GetActiveScene();
        SceneManager.SetActiveScene(scene);

        try
        {
            Transform grid = FindInScene(scene, "Grid");
            if (grid == null) return "ABORT：场景缺少 Grid";

            for (int i = 0; i < grid.childCount; i++)
                if (grid.GetChild(i).name == BackdropName)
                    return "ABORT：已存在 " + BackdropName + "，本工具只做新增，不覆盖。";

            int cells = BuildBackdrop(grid);
            if (cells <= 0) return "ABORT：背板瓦片缺失（" + string.Join(" / ", BackdropTilePaths) + "）";

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);

            return "[训练场] 深沟背板已新增 · 瓦片 " + cells + " 格（x " + TrenchMin + ".." + TrenchMax +
                   "，y " + BackdropRowMin + ".." + BackdropRowMax + "，无碰撞，排序 Ground/-1）";
        }
        finally
        {
            if (prevActive.IsValid() && prevActive != scene) SceneManager.SetActiveScene(prevActive);
            if (opened) EditorSceneManager.CloseScene(scene, true);
        }
    }

    /// <summary>在 Grid 下新建背板 Tilemap 并铺满深沟空缺格，返回格数（瓦片缺失返回 0）。</summary>
    private static int BuildBackdrop(Transform grid)
    {
        var tiles = new TileBase[BackdropTilePaths.Length];
        for (int i = 0; i < tiles.Length; i++)
        {
            tiles[i] = AssetDatabase.LoadAssetAtPath<TileBase>(BackdropTilePaths[i]);
            if (tiles[i] == null) return 0;
        }

        var go = new GameObject(BackdropName);
        go.transform.SetParent(grid, false);
        var tm = go.AddComponent<Tilemap>();
        var rd = go.AddComponent<TilemapRenderer>();
        go.layer = LayerMask.NameToLayer("Ground");
        rd.sortingLayerName = "Ground";
        rd.sortingOrder = -1;                       // Ground = 0 → 背板压在其下，只从坑里露出来
        rd.mode = TilemapRenderer.Mode.Chunk;
        tm.tileAnchor = new Vector3(0.5f, 0.5f, 0f);
        tm.color = BackdropTint;                    // 调暗，读作「坑内阴影」

        int cells = 0;
        for (int x = TrenchMin; x <= TrenchMax; x++)
            for (int y = BackdropRowMin; y <= BackdropRowMax; y++)
            {
                tm.SetTile(new Vector3Int(x, y, 0), tiles[Mathf.Abs(x + y) % tiles.Length]);
                cells++;
            }
        return cells;
    }

    // ================================================================ Edit 校验
    [MenuItem("Tools/训练场/校验训练场布局（Edit）")]
    public static void ValidateLayoutMenu() { Debug.Log(ValidateLayout()); }

    public static string ValidateLayout()
    {
        Scene scene = FindLoadedScene();
        if (!scene.IsValid()) return "[训练场] 布局断言：Town_Demo 未加载";

        var sb = new StringBuilder();
        int pass = 0, fail = 0;
        Action<bool, string> A = (ok, msg) =>
        {
            if (ok) pass++;
            else { fail++; sb.AppendLine("  ✗ " + msg); }
        };

        var root = FindInScene(scene, RootName);
        A(root != null, "缺少 " + RootName + " 根节点（请先生成训练场）");
        if (root == null) return "[训练场] 布局断言：0/1（缺少根节点）";

        // L1 分区齐备
        int courses = 0;
        foreach (Transform ch in root)
            if (ch.name.StartsWith("Course_")) courses++;
        A(courses == 4, "分区应为 4 个，实际 " + courses);
        A(FindInScene(scene, "Course_跑动滑铲") != null, "缺少 跑动滑铲 分区");
        A(FindInScene(scene, "Course_跳跃") != null, "缺少 跳跃 分区");
        A(FindInScene(scene, "Course_深沟") != null, "缺少 深沟 分区");
        A(FindInScene(scene, "Course_攻击靶场") != null, "缺少 攻击靶场 分区");

        // L2 地面连续性（x 74..133，深沟除外）
        Tilemap ground = GroundTilemap(scene);
        A(ground != null, "缺少 Ground Tilemap");
        int holes = 0;
        if (ground != null)
            for (int x = 74; x <= GroundXMax; x++)
            {
                if (IsTrench(x)) continue;
                if (!ground.HasTile(new Vector3Int(x, 0, 0))) { holes++; if (holes <= 5) sb.AppendLine("    · 地面缺格 x=" + x); }
            }
        A(holes == 0, "地面缺格 " + holes + " 处（x 74..133）");

        // L3 深沟：无 y=-1/0，y=-2 有格（顶面 -1.0，深 2）
        int trenchTop = 0, trenchBottom = 0;
        if (ground != null)
            for (int x = TrenchMin; x <= TrenchMax; x++)
            {
                if (ground.HasTile(new Vector3Int(x, 0, 0)) || ground.HasTile(new Vector3Int(x, -1, 0))) trenchTop++;
                if (ground.HasTile(new Vector3Int(x, -2, 0))) trenchBottom++;
            }
        A(trenchTop == 0, "深沟上方仍有地面格 " + trenchTop + " 处");
        A(trenchBottom == (TrenchMax - TrenchMin + 1), "深沟底格不全（" + trenchBottom + "/" + (TrenchMax - TrenchMin + 1) + "）");

        // L4 岩台：逐格存在 + 顶面高度
        Tilemap plat = PlatformTilemap(scene);
        A(plat != null, "缺少 TrainingPlatforms Tilemap");
        if (plat != null)
        {
            foreach (var b in Blocks)
            {
                int missing = 0;
                for (int x = b.X0; x <= b.X1; x++)
                    for (int y = b.Y0; y <= b.Y1; y++)
                        if (!plat.HasTile(new Vector3Int(x, y, 0))) missing++;
                A(missing == 0, b.Name + " 缺瓦片 " + missing + " 格");
                bool topOk = plat.HasTile(new Vector3Int(b.X0, b.Y1, 0))
                             && !plat.HasTile(new Vector3Int(b.X0, b.Y1 + 1, 0));
                A(topOk, b.Name + " 顶面不在 y=" + b.TopY);
            }
        }

        // L5 Tilemap 规范
        if (plat != null)
        {
            var rd = plat.GetComponent<TilemapRenderer>();
            A(plat.gameObject.layer == LayerMask.NameToLayer("Ground"), "TrainingPlatforms 层不是 Ground");
            A(plat.GetComponent<TilemapCollider2D>() != null, "TrainingPlatforms 缺 TilemapCollider2D");
            A(rd != null && rd.sortingLayerName == "Ground", "TrainingPlatforms 排序层不是 Ground");
            A(Mathf.Abs(plat.tileAnchor.x - 0.5f) < 0.001f && Mathf.Abs(plat.tileAnchor.y - 0.5f) < 0.001f,
                "TrainingPlatforms tileAnchor 不是 (0.5,0.5)");
        }

        // L6 训练木桩：3 个 + EnemyHealth + Trigger
        int dummies = 0, dummyOk = 0;
        foreach (var t in AllTransforms(scene))
        {
            if (!t.name.StartsWith("TRN_Dummy_")) continue;
            dummies++;
            bool ok = t.GetComponent<EnemyHealth>() != null;
            var bc = t.GetComponent<BoxCollider2D>();
            ok = ok && bc != null && bc.isTrigger;
            if (ok) dummyOk++;
        }
        A(dummies == 3, "训练木桩应为 3 个，实际 " + dummies);
        A(dummyOk == dummies, "木桩规范异常 " + (dummies - dummyOk) + " 个");

        // L7 指路牌
        int signs = 0;
        foreach (var t in AllTransforms(scene))
            if (t.name.StartsWith("TRN_Sign_")) signs++;
        A(signs >= 4, "指路牌不足 4 个（" + signs + "）");

        // L8 滑铲拱门：无启用实体碰撞 + 梁底高于头顶
        int archSolid = 0;
        Transform beam = null;
        foreach (var t in AllTransforms(scene))
        {
            if (!t.name.StartsWith("TRN_Arch_")) continue;
            foreach (var c in t.GetComponentsInChildren<Collider2D>(true))
                if (c.enabled && !c.isTrigger) archSolid++;
            if (t.name == "TRN_Arch_Beam") beam = t;
        }
        A(archSolid == 0, "滑铲拱门仍有 " + archSolid + " 个启用实体碰撞");
        if (beam != null)
        {
            float minY = float.MaxValue;
            foreach (var sr in beam.GetComponentsInChildren<SpriteRenderer>())
                if (sr.sprite != null) minY = Mathf.Min(minY, sr.bounds.min.y);
            A(minY >= GroundTop + 2.05f, "拱门梁底 " + minY.ToString("F2") + " 低于站立头顶（应 ≥ 3.05）");
        }

        // L9 不污染既有 Zone 结构
        int zoneInside = 0;
        foreach (var t in AllTransforms(scene))
            if (t.name.StartsWith("Zone_") && IsUnder(t, root)) zoneInside++;
        A(zoneInside == 0, "训练场根节点下出现 Zone_ 命名的对象（会干扰 M08 布置断言）");

        // L10 渲染层合法
        int badLayer = 0;
        foreach (var sr in root.GetComponentsInChildren<SpriteRenderer>(true))
            if (sr.sortingLayerName != "deco" && sr.sortingLayerName != "Foreground") badLayer++;
        A(badLayer == 0, "训练场有 " + badLayer + " 个渲染器不在 deco/Foreground 层");

        // L11 深沟背板：存在 / 无碰撞 / 压在 Ground 之下 / 补满坑内空缺格
        Tilemap back = BackdropTilemap(scene);
        A(back != null, "缺少 " + BackdropName + " 深沟背板（坑内会看穿到天空）");
        if (back != null)
        {
            var backRd = back.GetComponent<TilemapRenderer>();
            var groundRd = ground != null ? ground.GetComponent<TilemapRenderer>() : null;
            A(back.GetComponent<Collider2D>() == null, "深沟背板不应带碰撞体");
            A(backRd != null && backRd.sortingLayerName == "Ground", "深沟背板排序层不是 Ground");
            if (backRd != null && groundRd != null)
                A(backRd.sortingOrder < groundRd.sortingOrder,
                    "深沟背板排序 " + backRd.sortingOrder + " 未压在 Ground " + groundRd.sortingOrder + " 之下");

            int backCells = 0;
            int needCells = (TrenchMax - TrenchMin + 1) * (BackdropRowMax - BackdropRowMin + 1);
            for (int x = TrenchMin; x <= TrenchMax; x++)
                for (int y = BackdropRowMin; y <= BackdropRowMax; y++)
                    if (back.HasTile(new Vector3Int(x, y, 0))) backCells++;
            A(backCells == needCells, "深沟背板格数 " + backCells + "/" + needCells);
        }

        sb.AppendLine("[训练场] 布局断言：" + (fail == 0 ? pass + "/" + (pass + fail) + " 全部通过"
                                                         : pass + "/" + (pass + fail) + " 通过，" + fail + " 项失败"));
        return sb.ToString();
    }

    // ================================================================ Play 探针
    [MenuItem("Tools/训练场/校验训练场可通行（Play）")]
    public static void ValidatePlayMenu() { Debug.Log(ValidatePlay()); }

    public static string ValidatePlay()
    {
        var sb = new StringBuilder();
        int pass = 0, fail = 0;
        Action<bool, string> A = (ok, msg) =>
        {
            if (ok) pass++;
            else { fail++; sb.AppendLine("  ✗ " + msg); }
        };

        if (!Application.isPlaying)
            return "[训练场] Play 探针：未进入 Play 模式，无法测物理（Edit 下 TilemapCollider2D.bounds = 0）";

        Scene scene = FindLoadedScene();
        if (!scene.IsValid()) return "[训练场] Play 探针：Town_Demo 未加载";

        int groundLayer = LayerMask.NameToLayer("Ground");
        int mask = 1 << groundLayer;

        // P1 地面连续（深沟除外）
        int missing = 0;
        for (int x = 74; x <= GroundXMax; x++)
        {
            if (IsTrench(x)) continue;
            var hit = Physics2D.Raycast(new Vector2(x + 0.5f, 3f), Vector2.down, 6f, mask);
            if (hit.collider == null) { missing++; if (missing <= 5) sb.AppendLine("    · 打不到地面 x=" + x); }
        }
        A(missing == 0, "地面射线缺失 " + missing + " 处（x 74..133，深沟除外）");

        // P2 深沟深度
        int wrongDepth = 0;
        for (int x = TrenchMin; x <= TrenchMax; x++)
        {
            var hit = Physics2D.Raycast(new Vector2(x + 0.5f, 3f), Vector2.down, 8f, mask);
            if (hit.collider == null || Mathf.Abs(hit.point.y - (GroundTop - 2f)) > 0.15f) wrongDepth++;
        }
        A(wrongDepth == 0, "深沟底高度异常 " + wrongDepth + " 格（应为 -1.0）");

        // P3 岩台顶面高度
        int badTop = 0;
        foreach (var b in Blocks)
        {
            float cx = (b.X0 + b.X1) * 0.5f + 0.5f;
            var hit = Physics2D.Raycast(new Vector2(cx, b.TopY + 4f), Vector2.down, 8f, mask);
            if (hit.collider == null || Mathf.Abs(hit.point.y - b.TopY) > 0.2f)
            {
                badTop++;
                sb.AppendLine("    · " + b.Name + " 顶面实测 " + (hit.collider != null ? hit.point.y.ToString("F2") : "无碰撞")
                              + "，期望 " + b.TopY.ToString("F2"));
            }
        }
        A(badTop == 0, "岩台顶面异常 " + badTop + " 个");

        // P4 跳跃可达性（纯数值：最大蓄力跳 3.4u + 二段 2.29u）
        float maxSingle = 3.4f, maxAir = 2.29f;
        int unreachable = 0;
        var ordered = new List<Block>(Blocks);
        ordered.Sort((a, b) => a.X0.CompareTo(b.X0));
        float prevTop = GroundTop;
        foreach (var b in ordered)
        {
            float need = b.TopY - prevTop;
            if (need > maxSingle + maxAir) { unreachable++; sb.AppendLine("    · " + b.Name + " 需上升 " + need.ToString("F2") + "u，超出上限"); }
            prevTop = b.TopY;
        }
        A(unreachable == 0, "有 " + unreachable + " 个岩台超出跳跃上限");

        // P5 木桩可被攻击判定命中（复刻 LightAttackCombo 的 OverlapBox）
        int dummyHit = 0, dummyTotal = 0;
        foreach (var t in AllTransforms(scene))
        {
            if (!t.name.StartsWith("TRN_Dummy_")) continue;
            dummyTotal++;
            var center = new Vector2(t.position.x + 0.8f, t.position.y + 1.0f);
            var cols = Physics2D.OverlapBoxAll(center, new Vector2(1.6f, 1.9f), 0f, ~0);
            bool found = false;
            foreach (var c in cols)
                if (c != null && c.GetComponentInParent<IDamageable>() == t.GetComponent<EnemyHealth>()) { found = true; break; }
            if (found) dummyHit++;
        }
        A(dummyTotal == 3, "训练木桩应为 3 个，实际 " + dummyTotal);
        A(dummyHit == dummyTotal, "攻击判定打不到的木桩 " + (dummyTotal - dummyHit) + " 个");

        // P6 Hero 状态
        Transform hero = null;
        foreach (var t in AllTransforms(scene)) if (t.name == "Hero") { hero = t; break; }
        A(hero != null, "Town_Demo 缺少 Hero");
        if (hero != null)
        {
            var pc = hero.GetComponent<PlayerController>();
            var rb = hero.GetComponent<Rigidbody2D>();
            A(pc != null && pc.enabled, "Hero 的 PlayerController 未启用");
            A(rb != null && rb.bodyType == RigidbodyType2D.Dynamic, "Hero 刚体不是 Dynamic");
        }

        // P7 滑铲区净空（跑道长度 ≥ 滑铲距离 10.2u）
        A((TrenchMin - 74) >= 10.2f, "跑动助跑道不足 10.2u（当前 " + (TrenchMin - 74) + "u）");

        sb.AppendLine("[训练场] Play 探针：" + (fail == 0 ? pass + "/" + (pass + fail) + " 全部通过"
                                                          : pass + "/" + (pass + fail) + " 通过，" + fail + " 项失败"));
        return sb.ToString();
    }

    // ================================================================ 相机取景（Play 下截图用）
    [MenuItem("Tools/训练场/相机 - 概览")]
    private static void CamOverview() { Frame("概览", 104f, 6.0f, 13f); }

    [MenuItem("Tools/训练场/相机 - 跑动滑铲")]
    private static void CamRun() { Frame("跑动滑铲", 85f, 4.0f, 6.5f); }

    [MenuItem("Tools/训练场/相机 - 跳跃")]
    private static void CamJump() { Frame("跳跃", 105f, 6.0f, 6.0f); }

    [MenuItem("Tools/训练场/相机 - 深沟")]
    private static void CamGap() { Frame("深沟", 116f, 3.0f, 6.0f); }

    [MenuItem("Tools/训练场/相机 - 攻击靶场")]
    private static void CamAttack() { Frame("攻击靶场", 125.5f, 3.5f, 6.0f); }

    public static string Frame(string label, float x, float y, float size)
    {
        Scene scene = FindLoadedScene();
        if (!scene.IsValid()) return "[训练场] 相机：Town_Demo 未加载";

        Camera cam = null;
        foreach (var r in scene.GetRootGameObjects())
        {
            var c = r.GetComponentInChildren<Camera>(true);
            if (c != null && r.name == "Main Camera") { cam = c; break; }
        }
        if (cam == null) foreach (var r in scene.GetRootGameObjects()) { var c = r.GetComponentInChildren<Camera>(true); if (c != null) { cam = c; break; } }
        if (cam == null) return "[训练场] 相机：Town_Demo 内找不到相机";

        var follow = cam.GetComponent<CameraFollowPlayer>();
        if (follow != null) follow.enabled = false;
        cam.transform.position = new Vector3(x, y, -10f);
        cam.orthographic = true;
        cam.orthographicSize = size;

        // 其它已加载场景的相机（例如用户同时打开的副本场景）在 Play 中临时关闭，避免叠加渲染
        int muted = 0;
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            var s = SceneManager.GetSceneAt(i);
            if (!s.isLoaded || s == scene) continue;
            foreach (var r in s.GetRootGameObjects())
                foreach (var c in r.GetComponentsInChildren<Camera>(true))
                    if (c.enabled) { c.enabled = false; muted++; }
        }

        return "[训练场] 相机已切到「" + label + "」x=" + x + " y=" + y + " size=" + size +
               (muted > 0 ? "（临时关闭其它场景相机 " + muted + " 个）" : "");
    }

    // ================================================================ 工具
    private static bool IsTrench(int x) { return x >= TrenchMin && x <= TrenchMax; }

    private static Transform Child(GameObject parent, string name)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent.transform, false);
        return go.transform;
    }

    private static void Place(string prefabPath, string name, Transform parent, float x, float y, bool disableBody)
    {
        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (asset == null) { Debug.LogWarning("[训练场] 缺少 Prefab：" + prefabPath); return; }
        var inst = (GameObject)PrefabUtility.InstantiatePrefab(asset);
        inst.name = name;
        inst.transform.SetParent(parent, false);
        inst.transform.position = new Vector3(x, y, 0f);
        if (disableBody)
            foreach (var c in inst.GetComponentsInChildren<Collider2D>(true))
                if (!c.isTrigger) c.enabled = false;
    }

    private static void MakeDummy(Transform parent, int index, float x)
    {
        var asset = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Environment/ENV_Stump.prefab");
        if (asset == null) { Debug.LogWarning("[训练场] 缺少 ENV_Stump.prefab"); return; }

        var inst = (GameObject)PrefabUtility.InstantiatePrefab(asset);
        inst.name = "TRN_Dummy_" + index;
        inst.transform.SetParent(parent, false);
        inst.transform.position = new Vector3(x, GroundTop, 0f);

        // 原木桩的实体碰撞关闭，改为攻击用 Trigger（不挡路，可被 OverlapBox 命中）
        foreach (var c in inst.GetComponentsInChildren<Collider2D>(true)) c.enabled = false;
        var bc = inst.GetComponent<BoxCollider2D>();
        if (bc == null) bc = inst.AddComponent<BoxCollider2D>();   // 复用 Prefab 自带碰撞，避免同一物体挂两个
        bc.enabled = true;
        bc.isTrigger = true;
        bc.size = new Vector2(0.95f, 1.25f);
        bc.offset = new Vector2(0f, 0.62f);

        var hp = inst.AddComponent<EnemyHealth>();
        hp.displayName = "训练木桩 " + index;
        hp.maxHp = 9999f;
        hp.hp = 9999f;
        hp.showWorldBar = true;
        hp.showTopBar = false;
        hp.destroyDelay = -1f;          // 留桩，便于反复测连段
        hp.fadeOutTime = 0f;
        hp.sendDeathMessage = false;
        hp.disableCollidersOnDeath = false;
        hp.freezeRigidbodyOnDeath = false;
    }

    private static Scene FindLoadedScene()
    {
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            var s = SceneManager.GetSceneAt(i);
            if (s.isLoaded && s.path == ScenePath) return s;
        }
        return default(Scene);
    }

    private static Scene FindOrOpenTownScene(out bool opened)
    {
        var s = FindLoadedScene();
        if (s.IsValid()) { opened = false; return s; }
        opened = true;
        return EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
    }

    private static Transform FindInScene(Scene scene, string name)
    {
        foreach (var r in scene.GetRootGameObjects())
        {
            if (r.name == name) return r.transform;
            var t = FindDeep(r.transform, name);
            if (t != null) return t;
        }
        return null;
    }

    private static Transform FindDeep(Transform t, string name)
    {
        if (t.name == name) return t;
        for (int i = 0; i < t.childCount; i++)
        {
            var r = FindDeep(t.GetChild(i), name);
            if (r != null) return r;
        }
        return null;
    }

    private static List<Transform> AllTransforms(Scene scene)
    {
        var list = new List<Transform>();
        foreach (var r in scene.GetRootGameObjects())
            list.AddRange(r.GetComponentsInChildren<Transform>(true));
        return list;
    }

    private static bool IsUnder(Transform t, Transform root)
    {
        var p = t;
        while (p != null) { if ((object)p == (object)root) return true; p = p.parent; }
        return false;
    }

    private static Tilemap GroundTilemap(Scene scene)
    {
        var t = FindInScene(scene, "Grid");
        return t != null ? FindTilemap(t, "Ground") : null;
    }

    private static Tilemap PlatformTilemap(Scene scene)
    {
        var t = FindInScene(scene, "Grid");
        return t != null ? FindTilemap(t, "TrainingPlatforms") : null;
    }

    private static Tilemap BackdropTilemap(Scene scene)
    {
        var t = FindInScene(scene, "Grid");
        return t != null ? FindTilemap(t, BackdropName) : null;
    }

    private static Tilemap FindTilemap(Transform grid, string name)
    {
        for (int i = 0; i < grid.childCount; i++)
        {
            var c = grid.GetChild(i);
            if (c.name != name) continue;
            var tm = c.GetComponent<Tilemap>();
            if (tm != null) return tm;
        }
        return null;
    }
}
