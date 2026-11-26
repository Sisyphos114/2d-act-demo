using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

/// <summary>
/// 世界拼接 装饰阶段 D1：R1 沙漠野外（cell 0..82）+ R2 沙→高 过渡（83..85）。
///
/// 依据 Plan/World_Decor_Plan.md §3 的 R1/R2 清单，只新增两张 Tilemap：
///   Grid/Decor_R1        deco/0   地表花草木（front）
///   Grid/Decor_R1_Back   deco/-1  高于 2.2u 的树（在其它装饰之后，不挡细节）
///
/// 规则：
///   · 只新增，不动地形 / Zones / 背景 / Hero / 相机；源场景不打开；
///   · 装饰瓦片无碰撞、layer 0，tileAnchor (0.5,0)：放在 cell y = 该列地面顶 + 1，
///     精灵底边正好贴住地表（与既有 Decor_Desert 的摆法一致）；
///   · 已占用列（既有 Decor_Desert 有瓦片的列）整列跳过，不叠在旧装饰上；
///   · 幂等：两张 Tilemap 任一已存在即 ABORT。
///
/// 菜单：
///   Tools/世界拼接/装饰·D1 沙漠与过渡
///   Tools/世界拼接/校验装饰 D1（Edit）
/// </summary>
public static class WorldDecor
{
    public const string WorldScenePath = "Assets/Scenes/World_Demo.unity";

    private const string TileRoot = "Assets/Art/Tiles/TileAssets/";
    private const string FrontName = "Decor_R1";
    private const string BackName = "Decor_R1_Back";
    private const string ExistingDecorName = "Decor_Desert";
    private const string ZonesRootName = "Zones";
    private const string DecorLayer = "deco";

    // 统一下沉量：装饰整体比地表低 0.25u，底部被 Ground 层盖住，
    // 避免石头/草丛的底边正好压在地表线上显得"贴纸/悬空"。
    private const float SinkY = -0.25f;

    private const float PixelsPerUnit = 128f;
    private const int CoverMarginPx = 3;   // 除 sprite 自身底部透明留白外，额外多盖 3px

    private struct Item
    {
        public string Tile;
        public int X;
        public Item(string tile, int x) { Tile = tile; X = x; }
    }

    // ---- R1 地被（黄花/尖草）----
    // 坐标都落在"左右邻列地表同高"的合规列上，避开台地侧壁（避免被墙体切掉一半）。
    private static readonly string[] CoverPool =
        { "Plants_24", "Plants_20", "Plants_32", "Plants_33", "Plants_29" };
    private static readonly int[] CoverX =
        { 9, 12, 16, 17, 18, 23, 25, 26, 31, 41, 48, 70, 72, 74 };

    // ---- R1 树（deco/-1）----
    private static readonly Item[] R1Trees =
    {
        new Item("Trees_09", 13),   // 青苔树桩
        new Item("Trees_05", 55),   // 2 高台正中（54..56），完整落在台面上
        new Item("Trees_05", 79),   // 右段旷野
    };

    // ---- R1 道具 ----
    private static readonly Item[] R1Props =
    {
        new Item("Props_04", 10),   // 三向路牌（出生点旁）
        new Item("Props_04", 73),   // 三向路牌（右段）
        new Item("Props_19", 60),   // 篝火
        new Item("Props_13", 61),   // 木桶 + 麻袋
        new Item("Props_34", 49),   // 干草堆（6 高台顶，与山上帐篷同台）
        new Item("Props_34", 62),   // 干草堆（营地）
    };

    // ---- R1 栅栏 ----
    private static readonly Item[] R1Fences =
    {
        new Item("Fences_10", 14),   // 左侧残木栏
        new Item("Fences_02", 52),   // 2 高台的坡脚（离墙 2 格，不被截面切）
        new Item("Fences_13", 59),   // 营地围栏
        new Item("Fences_13", 66),   // 65..67 台顶正中，完整落在台面上
        new Item("Fences_10", 76),   // 右段残木栏
    };

    // ---- R1 岩石 ----
    private static readonly Item[] R1Rocks =
    {
        new Item("Rocks_03", 22),   // 2 高台顶
        new Item("Rocks_05", 36),   // 4 高台顶（正中，底边不悬在台角）
        new Item("Rocks_14", 46),   // 6 高台顶（与山上帐篷相邻）
        new Item("Rocks_07", 77),   // 小碎石
        new Item("Rocks_08", 80),   // 右侧路缘石堆
    };

    // ---- R2 过渡（沙侧 → 高侧）----
    private static readonly Item[] R2Items =
    {
        new Item("Fences_15", 82),   // 界碑石柱（沙侧最后一格）
        new Item("Props_04", 83),    // 路牌（朝高地）
        new Item("Plants_32", 84),   // 沙侧黄花
        new Item("Plants_00", 85),   // 高侧白雏菊
    };

    private const int ExpectFront = 34;   // 14 地被 + 6 道具 + 5 栅栏 + 5 岩石 + 4 过渡
    private const int ExpectBack = 9;     // 3 棵 D1 树 + 6 棵沙漠后层补树

    // ================================================================ 生成
    [MenuItem("Tools/世界拼接/装饰·D1 沙漠与过渡")]
    public static void D1Menu()
    {
        string report = D1();
        if (report.StartsWith("ABORT")) Debug.LogWarning(report);
        else Debug.Log(report);
    }

    public static string D1()
    {
        if (Application.isPlaying) return "ABORT：请先退出 Play 再跑生成。";

        Scene world = FindWorldScene();
        if (!world.IsValid()) return "ABORT：World_Demo 未加载。";
        GameObject gridRoot = FindRoot(world, "Grid");
        if (gridRoot == null) return "ABORT：World_Demo 缺少 Grid";

        if (gridRoot.transform.Find(DecorRootName) != null)
            return "ABORT：已重构为 Decor 母集，生成器 D1 停用（请直接在 Decor 下调整物体）。";

        if (gridRoot.transform.Find(FrontName) != null || gridRoot.transform.Find(BackName) != null)
            return "ABORT：" + FrontName + " / " + BackName + " 已存在，本工具不重复生成。";

        var desert = GetTilemap(gridRoot, "Ground_Desert");
        var high = GetTilemap(gridRoot, "Ground_Highland");
        var town = GetTilemap(gridRoot, "Ground_Town");
        if (desert == null || high == null || town == null)
            return "ABORT：三张地形 Tilemap 不全，请先跑 A 阶段。";
        var groundMaps = new[] { desert, high, town };

        var oldDecor = GetTilemap(gridRoot, ExistingDecorName);
        var oldColumns = new HashSet<int>();
        if (oldDecor != null)
            foreach (var p in oldDecor.cellBounds.allPositionsWithin)
                if (oldDecor.HasTile(p)) oldColumns.Add(p.x);

        var front = NewDecorTilemap(gridRoot.transform, FrontName, 0);
        var back = NewDecorTilemap(gridRoot.transform, BackName, -1);

        int frontCount, backCount, skipped;
        BuildInto(front, back, groundMaps, oldColumns, out frontCount, out backCount, out skipped);

        var sb = new StringBuilder();
        sb.AppendLine("  " + FrontName + "：" + frontCount + " 格（deco/0，无碰撞）");
        sb.AppendLine("  " + BackName + "：" + backCount + " 格（deco/-1，树在后排）");
        if (skipped > 0) sb.AppendLine("  跳过 " + skipped + " 处（该列已有旧装饰或无地面）");

        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(world);
        UnityEditor.SceneManagement.EditorSceneManager.SaveScene(world);
        AssetDatabase.Refresh();

        return "[装饰 D1] R1 沙漠 + R2 过渡 已铺好 · " + WorldScenePath + "\n" + sb +
               "· 只新增：地形 / Decor_Desert / Zones / 背景 / Hero / 相机 均未改动。";
    }

    /// <summary>把 R1/R2 清单按当前地形铺进两张装饰 Tilemap（调用前应先清空）。</summary>
    private static void BuildInto(Tilemap front, Tilemap back, Tilemap[] groundMaps,
                                  HashSet<int> oldColumns, out int frontCount, out int backCount, out int skipped)
    {
        frontCount = 0; backCount = 0; skipped = 0;
        var used = new HashSet<Vector3Int>();

        // ---- 地被 ----
        for (int i = 0; i < CoverX.Length; i++)
            Place(front, groundMaps, oldColumns, used, CoverPool[i % CoverPool.Length], CoverX[i],
                  RegionMinX, RegionMaxX, ref frontCount, ref skipped);

        // ---- 道具 / 栅栏 / 岩石 ----
        foreach (var it in R1Props) Place(front, groundMaps, oldColumns, used, it.Tile, it.X, RegionMinX, RegionMaxX, ref frontCount, ref skipped);
        foreach (var it in R1Fences) Place(front, groundMaps, oldColumns, used, it.Tile, it.X, RegionMinX, RegionMaxX, ref frontCount, ref skipped);
        foreach (var it in R1Rocks) Place(front, groundMaps, oldColumns, used, it.Tile, it.X, RegionMinX, RegionMaxX, ref frontCount, ref skipped);

        // ---- R2 过渡 ----
        foreach (var it in R2Items) Place(front, groundMaps, oldColumns, used, it.Tile, it.X, RegionMinX, RegionMaxX, ref frontCount, ref skipped);

        // ---- 树（后排）----
        foreach (var it in R1Trees) Place(back, groundMaps, oldColumns, used, it.Tile, it.X, RegionMinX, RegionMaxX, ref backCount, ref skipped);

        front.RefreshAllTiles();
        back.RefreshAllTiles();
    }

    // ================================================================ 贴地微调 / 重铺
    /// <summary>
    /// 重铺 D1 并应用贴地参数：
    ///   · 清空自己建的两张装饰 Tilemap（不动他人的 Decor_Desert）；
    ///   · 按 §3 清单重放（含新坐标：岩石 36、栅栏 34/66 台面、树 55）；
    ///   · 整体下沉 SinkY，底部被 Ground 盖住，去掉"贴纸/悬空"感。
    /// 幂等：每次结果完全一致。
    /// </summary>
    [MenuItem("Tools/世界拼接/装饰·D1 贴地重铺")]
    public static void RefitD1Menu()
    {
        string report = RefitD1();
        if (report.StartsWith("ABORT")) Debug.LogWarning(report);
        else Debug.Log(report);
    }

    public static string RefitD1()
    {
        if (Application.isPlaying) return "ABORT：请先退出 Play 再跑重铺。";

        Scene world = FindWorldScene();
        if (!world.IsValid()) return "ABORT：World_Demo 未加载。";
        GameObject gridRoot = FindRoot(world, "Grid");
        if (gridRoot == null) return "ABORT：缺少 Grid";
        if (gridRoot.transform.Find(DecorRootName) != null)
            return "ABORT：已重构为 Decor 母集，D1 重铺工具停用。";

        var front = GetTilemap(gridRoot, FrontName);
        var back = GetTilemap(gridRoot, BackName);
        if (front == null || back == null) return "ABORT：找不到 " + FrontName + " / " + BackName + "，请先跑 D1。";

        var groundMaps = new[]
        {
            GetTilemap(gridRoot, "Ground_Desert"),
            GetTilemap(gridRoot, "Ground_Highland"),
            GetTilemap(gridRoot, "Ground_Town"),
        };

        var oldDecor = GetTilemap(gridRoot, ExistingDecorName);
        var oldColumns = new HashSet<int>();
        if (oldDecor != null)
            foreach (var p in oldDecor.cellBounds.allPositionsWithin)
                if (oldDecor.HasTile(p)) oldColumns.Add(p.x);

        int cleared = Clear(front) + Clear(back);

        int frontCount, backCount, skipped;
        BuildInto(front, back, groundMaps, oldColumns, out frontCount, out backCount, out skipped);

        ApplySink(front);
        ApplySink(back);

        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(world);
        UnityEditor.SceneManagement.EditorSceneManager.SaveScene(world);
        AssetDatabase.Refresh();

        return "[装饰 D1] 贴地重铺完成 · 清掉旧格 " + cleared + "，重放 " + frontCount + " + " + backCount +
               " 格，整体下沉 " + Mathf.Abs(SinkY).ToString("F2") + "u。";
    }

    private static int Clear(Tilemap tm)
    {
        var cells = new List<Vector3Int>();
        foreach (var p in tm.cellBounds.allPositionsWithin)
            if (tm.HasTile(p)) cells.Add(p);
        foreach (var c in cells) tm.SetTile(c, null);
        return cells.Count;
    }


    private static bool ApplySink(Tilemap tm)
    {
        var p = tm.transform.localPosition;
        if (Mathf.Approximately(p.y, SinkY)) return false;
        tm.transform.localPosition = new Vector3(p.x, SinkY, p.z);
        return true;
    }

    // ================================================================ D2 高地植被（三层景深）
    private const string R3Front = "Decor_R3";
    private const string R3Trees = "Decor_R3_Trees";
    private const string R3Canopy = "Decor_R3_Canopy";
    private const int R3MinX = 86;
    private const int R3MaxX = 133;
    private const int ExpectR3 = 30;        // 24 地被 + 6 岩石
    private const int ExpectR3Trees = 8;
    private const int ExpectR3Canopy = 5;

    /// <summary>远景林线的冷调材质（模拟空气透视）：整个图层乘一个偏冷的颜色。</summary>
    private const string CanopyMatPath = "Assets/Art/Tiles/Materials/M_DecoCanopy.mat";
    private static readonly Color CanopyTint = new Color(0.86f, 0.90f, 1f, 1f);

    // 远景林线（deco/-2）：大树冠探出画面上沿，和前景拉开纵深
    private static readonly Item[] R3CanopyItems =
    {
        new Item("Trees_00", 93),
        new Item("Trees_02", 100),
        new Item("Trees_01", 112),
        new Item("Trees_00", 124),
        new Item("Trees_01", 133),
    };

    // 中景树（deco/-1）
    private static readonly Item[] R3TreeItems =
    {
        new Item("Trees_09", 86),    // 入口树桩
        new Item("Trees_03", 88),    // 第一簇主树
        new Item("Trees_07", 90),    // 前层小树
        new Item("Trees_06", 96),    // 细高针叶，竖向变化
        new Item("Trees_05", 103),   // 凹地前高台
        new Item("Trees_04", 110),   // 白桦，浅色冠
        new Item("Trees_08", 115),   // 树苗
        new Item("Trees_03", 119),   // 第二段
    };

    // 地被 + 岩石（deco/0），按 4 个生态群落分区
    private static readonly Item[] R3GroundItems =
    {
        // 白雏菊草甸
        new Item("Plants_10", 88), new Item("Plants_03", 89), new Item("Plants_21", 91),
        // 蘑菇林（树荫下）
        new Item("Plants_36", 94), new Item("Plants_18", 95), new Item("Plants_37", 97),
        new Item("Plants_24", 98),
        // 蓝铃谷
        new Item("Plants_27", 106), new Item("Plants_08", 110), new Item("Plants_20", 111),
        new Item("Plants_29", 112), new Item("Plants_12", 113),
        // 粉花与鲁冰
        new Item("Plants_13", 118), new Item("Plants_39", 120), new Item("Plants_07", 123),
        new Item("Plants_31", 126), new Item("Plants_40", 127), new Item("Plants_35", 128),
        // 收尾
        new Item("Plants_22", 132), new Item("Plants_05", 133),
        // 树根点缀
        new Item("Plants_02", 101), new Item("Plants_06", 102), new Item("Plants_05", 103),
        new Item("Plants_17", 119),
        // 岩石
        new Item("Rocks_14", 87), new Item("Rocks_10", 92), new Item("Rocks_09", 99),
        new Item("Rocks_13", 107), new Item("Rocks_08", 114), new Item("Rocks_12", 125),
    };

    [MenuItem("Tools/世界拼接/装饰·D2 高地植被")]
    public static void D2Menu()
    {
        string report = D2();
        if (report.StartsWith("ABORT")) Debug.LogWarning(report);
        else Debug.Log(report);
    }

    public static string D2()
    {
        if (Application.isPlaying) return "ABORT：请先退出 Play 再跑 D2。";

        Scene world = FindWorldScene();
        if (!world.IsValid()) return "ABORT：World_Demo 未加载。";
        GameObject gridRoot = FindRoot(world, "Grid");
        if (gridRoot == null) return "ABORT：缺少 Grid";
        if (gridRoot.transform.Find(DecorRootName) != null)
            return "ABORT：已重构为 Decor 母集，生成器 D2 停用（请直接在 Decor 下调整物体）。";

        var groundMaps = new[]
        {
            GetTilemap(gridRoot, "Ground_Desert"),
            GetTilemap(gridRoot, "Ground_Highland"),
            GetTilemap(gridRoot, "Ground_Town"),
        };
        if (groundMaps[0] == null || groundMaps[1] == null || groundMaps[2] == null)
            return "ABORT：三张地形 Tilemap 不全，请先跑 A 阶段。";

        // R1 / R2 / 旧沙漠已占用的列，R3 不重复使用
        var occupied = new HashSet<int>();
        foreach (var nm in new[] { ExistingDecorName, FrontName, BackName })
        {
            var tm = GetTilemap(gridRoot, nm);
            if (tm == null) continue;
            foreach (var p in tm.cellBounds.allPositionsWithin)
                if (tm.HasTile(p)) occupied.Add(p.x);
        }

        var canopy = EnsureDecorTilemap(gridRoot, R3Canopy, -2);
        var trees = EnsureDecorTilemap(gridRoot, R3Trees, -1);
        var front = EnsureDecorTilemap(gridRoot, R3Front, 0);

        int cleared = Clear(canopy) + Clear(trees) + Clear(front);

        int nc = 0, nt = 0, nf = 0, skipped = 0;
        var usedC = new HashSet<Vector3Int>();
        var usedT = new HashSet<Vector3Int>();
        var usedF = new HashSet<Vector3Int>();

        foreach (var it in R3CanopyItems)
            Place(canopy, groundMaps, occupied, usedC, it.Tile, it.X, R3MinX, R3MaxX, ref nc, ref skipped);
        foreach (var it in R3TreeItems)
            Place(trees, groundMaps, occupied, usedT, it.Tile, it.X, R3MinX, R3MaxX, ref nt, ref skipped);
        foreach (var it in R3GroundItems)
            Place(front, groundMaps, occupied, usedF, it.Tile, it.X, R3MinX, R3MaxX, ref nf, ref skipped);

        // 远景林线轻微冷调：用材质整体染色（per-cell color 一存盘就回白，不可靠）
        canopy.RefreshAllTiles();
        trees.RefreshAllTiles();
        front.RefreshAllTiles();

        var canopyMat = AssetDatabase.LoadAssetAtPath<Material>(CanopyMatPath);
        if (canopyMat != null)
        {
            canopyMat.SetColor("_Color", CanopyTint);
            EditorUtility.SetDirty(canopyMat);
            var rd = canopy.GetComponent<TilemapRenderer>();
            if (rd != null) rd.sharedMaterial = canopyMat;
        }

        ApplySink(canopy);
        ApplySink(trees);
        ApplySink(front);

        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(world);
        UnityEditor.SceneManagement.EditorSceneManager.SaveScene(world);
        AssetDatabase.Refresh();

        var sb = new StringBuilder();
        sb.AppendLine("  清空旧格 " + cleared + "（幂等重铺）");
        sb.AppendLine("  " + R3Canopy + "：" + nc + " 格（deco/-2，冷调林线）");
        sb.AppendLine("  " + R3Trees + "：" + nt + " 格（deco/-1，中景树）");
        sb.AppendLine("  " + R3Front + "：" + nf + " 格（deco/0，地被 + 岩石）");
        if (skipped > 0) sb.AppendLine("  跳过 " + skipped + " 处（该列不合规或已被占用）");

        return "[装饰 D2] R3 高地植被已铺好 · " + WorldScenePath + "\n" + sb +
               "· 只新增；地形 / Decor_Desert / Decor_R1 / Zones / 背景 / Hero / 相机 均未改动。";
    }

    /// <summary>取已有装饰 Tilemap（并校正排序/锚点/下沉），没有就新建。</summary>
    private static Tilemap EnsureDecorTilemap(GameObject gridRoot, string name, int order)
    {
        var tm = GetTilemap(gridRoot, name);
        if (tm == null) return NewDecorTilemap(gridRoot.transform, name, order);

        var rd = tm.GetComponent<TilemapRenderer>();
        if (rd != null)
        {
            rd.sortingLayerName = DecorLayer;
            rd.sortingOrder = order;
        }
        tm.tileAnchor = new Vector3(0.5f, 0f, 0f);
        tm.transform.localPosition = new Vector3(0f, SinkY, 0f);
        return tm;
    }

    // ================================================================ R1 沙漠后层补树
    /// <summary>
    /// 沙漠的 55 个合法列已被 Decor_Desert（17）+ Decor_R1（34）占满 51 列（93%），
    /// 地面没有空位。改为在 deco/-1 后层补 6 棵树：与地面装饰分层叠加，
    /// 视觉上是"远处林子"，不抢地被，也不占新列。
    /// 幂等：该格已有瓦片就跳过。
    /// </summary>
    [MenuItem("Tools/世界拼接/装饰·D1 沙漠后层补树")]
    public static void PadR1Menu()
    {
        string report = PadR1();
        if (report.StartsWith("ABORT")) Debug.LogWarning(report);
        else Debug.Log(report);
    }

    public static string PadR1()
    {
        if (Application.isPlaying) return "ABORT：请先退出 Play 再跑增补。";

        Scene world = FindWorldScene();
        if (!world.IsValid()) return "ABORT：World_Demo 未加载。";
        GameObject gridRoot = FindRoot(world, "Grid");
        if (gridRoot == null) return "ABORT：缺少 Grid";
        if (gridRoot.transform.Find(DecorRootName) != null)
            return "ABORT：已重构为 Decor 母集，沙漠补树工具停用。";

        var back = GetTilemap(gridRoot, BackName);
        if (back == null) return "ABORT：找不到 " + BackName + "，请先跑 D1。";

        var groundMaps = new[]
        {
            GetTilemap(gridRoot, "Ground_Desert"),
            GetTilemap(gridRoot, "Ground_Highland"),
            GetTilemap(gridRoot, "Ground_Town"),
        };

        var used = new HashSet<Vector3Int>();
        foreach (var p in back.cellBounds.allPositionsWithin)
            if (back.HasTile(p)) used.Add(p);

        // 后层允许与地面装饰同列（这正是分层叠加的目的），只避开本层已有格
        var noSkip = new HashSet<int>();

        int added = 0, skipped = 0;
        foreach (var it in R1BackPadItems)
            Place(back, groundMaps, noSkip, used, it.Tile, it.X, RegionMinX, RegionMaxX, ref added, ref skipped);

        if (added > 0)
        {
            back.RefreshAllTiles();
            ApplySink(back);
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(world);
            UnityEditor.SceneManagement.EditorSceneManager.SaveScene(world);
            AssetDatabase.Refresh();
        }

        int total = Count(back, out _, out _);
        return "[装饰 D1] 沙漠后层：" + (added > 0 ? "新增 " + added + " 棵" : "已全部存在，无需调整") +
               "，当前 " + BackName + " 共 " + total + " 棵" +
               (skipped > 0 ? "（跳过 " + skipped + " 处不合规列）" : "");
    }

    private static readonly Item[] R1BackPadItems =
    {
        new Item("Trees_09", 22),   // 树桩，配 2 高台的 Rocks_03
        new Item("Trees_05", 46),   // 小树，6 高台顶（与 Rocks_14 分层）
        new Item("Trees_08", 58),   // 树苗，营地外
        new Item("Trees_09", 70),   // 树桩，长平地起点
        new Item("Trees_05", 78),   // 小树，右段旷野
        new Item("Trees_08", 81),   // 树苗，界碑旁
    };


    // ================================================================ 全部 deco 自动补缝
    /// <summary>
    /// 遍历 Grid 下所有 sortingLayer = deco 的 Tilemap，按各自 sprite 的底部透明留白
    /// 把整个图层往下沉 (最大留白 + 3px)/128，让 Ground 盖住底边，消除细缝。
    /// 只加大不减小：已比需求更深的图层保持原样。
    /// </summary>
    [MenuItem("Tools/世界拼接/装饰·全部贴地补缝")]
    public static void SinkAllMenu()
    {
        string report = SinkAll();
        if (report.StartsWith("ABORT")) Debug.LogWarning(report);
        else Debug.Log(report);
    }

    public static string SinkAll()
    {
        if (Application.isPlaying) return "ABORT：请先退出 Play 再跑补缝。";

        Scene world = FindWorldScene();
        if (!world.IsValid()) return "ABORT：World_Demo 未加载。";
        GameObject gridRoot = FindRoot(world, "Grid");
        if (gridRoot == null) return "ABORT：缺少 Grid";

        var readable = new Dictionary<int, Texture2D>();
        var modeled = new Dictionary<string, int>();
        var sb = new StringBuilder();
        int changed = 0;

        foreach (var tm in gridRoot.GetComponentsInChildren<Tilemap>(true))
        {
            var child = tm.transform;
            var rd = tm.GetComponent<TilemapRenderer>();
            if (rd == null || rd.sortingLayerName != DecorLayer) continue;

            int cells = 0, maxPad = 0;
            foreach (var p in tm.cellBounds.allPositionsWithin)
            {
                if (!tm.HasTile(p)) continue;
                cells++;
                var sprite = tm.GetSprite(p);
                if (sprite == null) continue;
                int pad = BottomPad(sprite, readable, modeled);
                if (pad > maxPad) maxPad = pad;
            }

            float need = (maxPad + CoverMarginPx) / PixelsPerUnit;
            float current = -child.localPosition.y;
            float target = Mathf.Max(current, need);

            bool moved = !Mathf.Approximately(current, target);
            if (moved)
            {
                child.localPosition = new Vector3(child.localPosition.x, -target, child.localPosition.z);
                changed++;
            }

            sb.AppendLine("  " + child.name + "：" + cells + " 格，sprite 底部留白 " + maxPad +
                          "px，下沉 " + current.ToString("F3") + "u → " + target.ToString("F3") +
                          "u" + (moved ? "（已调整）" : "（不变）"));
        }

        foreach (var kv in readable) Object.DestroyImmediate(kv.Value);

        if (changed > 0)
        {
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(world);
            UnityEditor.SceneManagement.EditorSceneManager.SaveScene(world);
            AssetDatabase.Refresh();
        }

        return "[装饰·贴地补缝] " + (changed > 0 ? "已调整 " + changed + " 个 deco 图层" : "全部已满足，无需调整") +
               "\n" + sb + "判定：下沉量 >= (sprite 底部透明留白 + " + CoverMarginPx + "px)，底边由 Ground 盖住。";
    }

    /// <summary>sprite 底部连续透明行数（px）。</summary>
    private static int BottomPad(Sprite sp, Dictionary<int, Texture2D> readable, Dictionary<string, int> cache)
    {
        if (cache.ContainsKey(sp.name)) return cache[sp.name];

        Texture2D src = sp.texture;
        int id = src.GetInstanceID();
        Texture2D tex;
        if (!readable.TryGetValue(id, out tex))
        {
            var rt = RenderTexture.GetTemporary(src.width, src.height, 0,
                RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            Graphics.Blit(src, rt);
            var prev = RenderTexture.active;
            RenderTexture.active = rt;
            tex = new Texture2D(src.width, src.height, TextureFormat.RGBA32, false);
            tex.ReadPixels(new Rect(0, 0, src.width, src.height), 0, 0);
            tex.Apply();
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            readable[id] = tex;
        }

        var rc = sp.rect;
        int pad = (int)rc.height;
        for (int y = (int)rc.yMin; y < (int)rc.yMax; y++)
        {
            bool opaque = false;
            for (int x = (int)rc.xMin; x < (int)rc.xMax; x++)
                if (tex.GetPixel(x, y).a > 0.06f) { opaque = true; break; }
            if (opaque) { pad = y - (int)rc.yMin; break; }
        }
        cache[sp.name] = pad;
        return pad;
    }

    // ================================================================ 城镇道具关碰撞
    /// <summary>
    /// 关闭 Zones 下所有仍启用的「实体」碰撞体（非 Trigger）：木箱/木桶等装饰道具不该挡路。
    /// InteractZone 这类 Trigger 不挡人，保持不动；只关 enabled、不删组件（以后做交互可再打开）。
    /// </summary>
    [MenuItem("Tools/世界拼接/装饰·城镇道具关碰撞")]
    public static void DisablePropCollidersMenu()
    {
        string report = DisablePropColliders();
        if (report.StartsWith("ABORT")) Debug.LogWarning(report);
        else Debug.Log(report);
    }

    public static string DisablePropColliders()
    {
        if (Application.isPlaying) return "ABORT：请先退出 Play 再改碰撞。";

        Scene world = FindWorldScene();
        if (!world.IsValid()) return "ABORT：World_Demo 未加载。";
        GameObject zones = FindRoot(world, ZonesRootName);
        if (zones == null) return "ABORT：缺少 " + ZonesRootName;

        var sb = new StringBuilder();
        int off = 0;
        foreach (var col in zones.GetComponentsInChildren<Collider2D>(true))
        {
            if (!col.enabled || col.isTrigger) continue;
            col.enabled = false;
            off++;
            sb.AppendLine("  关闭 " + col.name + "（" + col.GetType().Name + "）@ " +
                          col.transform.position.x.ToString("F1"));
        }

        if (off == 0) return "[城镇道具] 实体碰撞体已全部关闭，无需调整。";

        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(world);
        UnityEditor.SceneManagement.EditorSceneManager.SaveScene(world);
        AssetDatabase.Refresh();

        return "[城镇道具] 已关闭 " + off + " 个实体碰撞体（装饰不挡路，组件保留可再打开；Trigger 未动）\n" + sb;
    }

    // ================================================================ 母集重构（Tilemap → 独立物体）
    // 装饰不再全部塞在 Tilemap 里：大件（树/岩/帐篷/喷泉/栅栏…）各自是一个 GameObject，
    // 可单独移动、缩放、改排序、挂脚本；地被小花小草仍留 Tilemap（纹理层，不需要逐个调）。
    //
    //   Grid/Decor                      ← 母集
    //   ├── Desert
    //   │   ├── Cover_Old (Tilemap, deco/0)   原 Decor_Desert 的地被（位置/下沉原样）
    //   │   ├── Cover     (Tilemap, deco/0)   原 Decor_R1 的地被
    //   │   ├── Props     (物体 ×30, deco/0)  岩石/仙人掌/道具/栅栏/旧树
    //   │   └── Trees     (物体 ×9,  deco/-1)
    //   └── Highland
    //       ├── Cover     (Tilemap, deco/0)   24 格
    //       ├── Props     (物体 ×6,  deco/0)  岩石
    //       ├── Trees     (物体 ×8,  deco/-1)
    //       └── Canopy    (物体 ×5,  deco/-2, 冷调 sr.color)
    private const string DecorRootName = "Decor";
    private const string RegionDesert = "Desert";
    private const string RegionHighland = "Highland";
    private const string GroupCoverOld = "Cover_Old";
    private const string GroupCover = "Cover";
    private const string GroupProps = "Props";
    private const string GroupTrees = "Trees";
    private const string GroupCanopy = "Canopy";

    private const int DesertCoverOld = 5;    // Decor_Desert 的 5 株地被
    private const int DesertCover = 16;      // Decor_R1 的 14 株 + R2 过渡 2 株
    private const int DesertProps = 30;      // 旧沙漠 12 + Decor_R1 18
    private const int DesertTrees = 9;       // Decor_R1_Back 全部
    private const int HighlandCover = 24;
    private const int HighlandProps = 6;
    private const int HighlandTrees = 8;
    private const int HighlandCanopy = 5;

    [MenuItem("Tools/世界拼接/装饰·重构母集（Tilemap→物体）")]
    public static void MigrateMenu()
    {
        string report = Migrate();
        if (report.StartsWith("ABORT")) Debug.LogWarning(report);
        else Debug.Log(report);
    }

    /// <summary>
    /// 一次性把 6 张装饰 Tilemap 拆成「母集 + 独立物体」：
    ///   · 地被（Plants_*）留在原 Tilemap，只改名/重父级，位置与下沉分毫不差；
    ///   · 其余瓦片各生成一个 SpriteRenderer 物体（同一 sprite、同一排序值、同一世界坐标）；
    ///   · 抽空的后层 Tilemap 直接删除。
    /// 幂等：Grid/Decor 已存在即 ABORT，不重复执行。
    /// </summary>
    public static string Migrate()
    {
        if (Application.isPlaying) return "ABORT：请先退出 Play 再重构。";

        Scene world = FindWorldScene();
        if (!world.IsValid()) return "ABORT：World_Demo 未加载。";
        GameObject gridRoot = FindRoot(world, "Grid");
        if (gridRoot == null) return "ABORT：缺少 Grid";
        if (gridRoot.transform.Find(DecorRootName) != null)
            return "ABORT：Grid/" + DecorRootName + " 已存在（已重构过），本工具不重复执行。";

        var oldTm = GetTilemap(gridRoot, ExistingDecorName);
        var r1 = GetTilemap(gridRoot, FrontName);
        var back = GetTilemap(gridRoot, BackName);
        var r3 = GetTilemap(gridRoot, R3Front);
        var r3t = GetTilemap(gridRoot, R3Trees);
        var r3c = GetTilemap(gridRoot, R3Canopy);
        if (oldTm == null || r1 == null || back == null || r3 == null || r3t == null || r3c == null)
            return "ABORT：6 张装饰 Tilemap 不全，请先跑 D1 / D2。";

        var decor = NewChild(gridRoot.transform, DecorRootName);
        var desertRegion = NewChild(decor.transform, RegionDesert);
        var highRegion = NewChild(decor.transform, RegionHighland);

        // 地被层：改名 + 重父级，保留原下沉量
        ReparentAs(oldTm, GroupCoverOld, desertRegion.transform);
        ReparentAs(r1, GroupCover, desertRegion.transform);
        ReparentAs(r3, GroupCover, highRegion.transform);

        // 物体组
        var desertProps = NewChild(desertRegion.transform, GroupProps);
        var desertTrees = NewChild(desertRegion.transform, GroupTrees);
        var highProps = NewChild(highRegion.transform, GroupProps);
        var highTrees = NewChild(highRegion.transform, GroupTrees);
        var highCanopy = NewChild(highRegion.transform, GroupCanopy);

        int pOld = Extract(oldTm, desertProps.transform, false, Color.white);
        int pR1 = Extract(r1, desertProps.transform, false, Color.white);
        int tR1 = Extract(back, desertTrees.transform, false, Color.white);
        int pHi = Extract(r3, highProps.transform, false, Color.white);
        int tHi = Extract(r3t, highTrees.transform, false, Color.white);
        int cHi = Extract(r3c, highCanopy.transform, true, CanopyTint);

        // 抽空的后层 Tilemap 已没有内容，删掉空壳
        Object.DestroyImmediate(back.gameObject);
        Object.DestroyImmediate(r3t.gameObject);
        Object.DestroyImmediate(r3c.gameObject);

        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(world);
        UnityEditor.SceneManagement.EditorSceneManager.SaveScene(world);
        AssetDatabase.Refresh();

        var stD = Stat(desertRegion.transform);
        var stH = Stat(highRegion.transform);
        var sb = new StringBuilder();
        sb.AppendLine("  结构：Grid/" + DecorRootName + "（母集）→ " + RegionDesert + " / " + RegionHighland);
        sb.AppendLine("  Desert   Cover_Old " + stD.CoverOld + " 格 · Cover " + stD.Cover + " 格 · Props " +
                      stD.Props + " 物体 · Trees " + stD.Trees + " 物体　（本次抽出 " + pOld + " + " + pR1 + " + " + tR1 + "）");
        sb.AppendLine("  Highland Cover " + stH.Cover + " 格 · Props " + stH.Props + " 物体 · Trees " +
                      stH.Trees + " 物体 · Canopy " + stH.Canopy + " 物体　（本次抽出 " + pHi + " + " + tHi + " + " + cHi + "）");
        sb.AppendLine("  已删除空 Tilemap：" + BackName + " / " + R3Trees + " / " + R3Canopy);

        return "[装饰·母集重构] 完成 · " + WorldScenePath + "\n" + sb +
               "· 每个物体保持原世界坐标与排序值，视觉应与重构前一致；地被仍为 Tilemap。";
    }

    /// <summary>新建一个空 GameObject 作为分组（不带任何渲染组件）。</summary>
    private static GameObject NewChild(Transform parent, string name)
    {
        var go = new GameObject(name);
        go.layer = 0;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = Vector3.zero;
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale = Vector3.one;
        return go;
    }

    /// <summary>Tilemap 改名并重父级（保留世界坐标，下沉量不变）。</summary>
    private static void ReparentAs(Tilemap tm, string name, Transform parent)
    {
        tm.gameObject.name = name;
        tm.transform.SetParent(parent, true);
    }

    /// <summary>Plants_* 是地被纹理，留 Tilemap；其余（树/岩/道具/栅栏/仙人掌）转独立物体。</summary>
    private static bool IsObjectTile(string tileName)
    {
        return !tileName.StartsWith("Plants_");
    }

    /// <summary>
    /// 把一张装饰 Tilemap 里除地被以外的瓦片，各生成一个 SpriteRenderer 物体，并从 Tilemap 移除。
    /// 世界坐标 = CellToWorld(cell) + tileAnchor × cellSize（已含 Tilemap 自身的下沉偏移）。
    /// </summary>
    private static int Extract(Tilemap src, Transform grp, bool tintOn, Color tint)
    {
        if (src == null || grp == null) return 0;

        var rd = src.GetComponent<TilemapRenderer>();
        int order = rd != null ? rd.sortingOrder : 0;

        var cells = new List<Vector3Int>();
        foreach (var c in src.cellBounds.allPositionsWithin)
            if (src.HasTile(c)) cells.Add(c);
        cells.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));

        int moved = 0;
        foreach (var c in cells)
        {
            var tile = src.GetTile(c);
            if (tile == null || !IsObjectTile(tile.name)) continue;
            var sprite = src.GetSprite(c);
            if (sprite == null) continue;

            Vector3 world = src.CellToWorld(c) +
                            new Vector3(src.tileAnchor.x * src.cellSize.x,
                                        src.tileAnchor.y * src.cellSize.y, 0f);

            var go = new GameObject(tile.name + "@x" + c.x);
            go.layer = 0;
            go.transform.SetParent(grp, false);
            go.transform.position = world;

            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.sortingLayerName = DecorLayer;
            sr.sortingOrder = order;
            if (tintOn) sr.color = tint;

            src.SetTile(c, null);
            moved++;
        }

        src.RefreshAllTiles();
        return moved;
    }

    private struct RegionStat
    {
        public int CoverOld, Cover, Props, Trees, Canopy;
    }

    private static RegionStat Stat(Transform region)
    {
        var st = new RegionStat();
        if (region == null) return st;
        st.CoverOld = TileCount(region, GroupCoverOld);
        st.Cover = TileCount(region, GroupCover);
        st.Props = ObjCount(region, GroupProps);
        st.Trees = ObjCount(region, GroupTrees);
        st.Canopy = ObjCount(region, GroupCanopy);
        return st;
    }

    private static int TileCount(Transform region, string group)
    {
        var t = region.Find(group);
        var tm = t != null ? t.GetComponent<Tilemap>() : null;
        return tm == null ? 0 : Count(tm, out _, out _);
    }

    private static int ObjCount(Transform region, string group)
    {
        var t = region.Find(group);
        return t != null ? t.childCount : 0;
    }

    /// <summary>收集一个区域里所有装饰（瓦片格 + 物体）的 cell x，用于分区边界校验。</summary>
    private static void CollectX(Transform region, List<int> xs)
    {
        if (region == null) return;
        foreach (var tm in region.GetComponentsInChildren<Tilemap>(true))
            foreach (var p in tm.cellBounds.allPositionsWithin)
                if (tm.HasTile(p)) xs.Add(p.x);
        foreach (var sr in region.GetComponentsInChildren<SpriteRenderer>(true))
            xs.Add(Mathf.FloorToInt(sr.transform.position.x));
    }

    /// <summary>物体校验：排序层/排序值/sprite/无碰撞/Default 层/脚下有地面（可选冷调）。</summary>
    private static void CheckObjects(Transform grp, int order, Tilemap[] groundMaps,
                                     bool tintOn, Color tint, List<string> fails, ref int pass)
    {
        if (grp == null) return;
        for (int i = 0; i < grp.childCount; i++)
        {
            Transform go = grp.GetChild(i);
            var sr = go.GetComponent<SpriteRenderer>();
            if (sr == null) { fails.Add(grp.name + "/" + go.name + " 没有 SpriteRenderer"); continue; }

            bool ok = true;
            if (sr.sortingLayerName != DecorLayer) { fails.Add(go.name + " 排序层不是 " + DecorLayer); ok = false; }
            if (sr.sortingOrder != order) { fails.Add(go.name + " 排序值不是 " + order); ok = false; }
            if (sr.sprite == null) { fails.Add(go.name + " sprite 为空"); ok = false; }
            if (go.GetComponent<Collider2D>() != null) { fails.Add(go.name + " 不应带碰撞体"); ok = false; }
            if (go.gameObject.layer != 0) { fails.Add(go.name + " 不在 Default 层"); ok = false; }
            if (tintOn && !SameColor(sr.color, tint)) { fails.Add(go.name + " 未应用冷调"); ok = false; }

            int cx = Mathf.FloorToInt(go.position.x);
            if (TopOf(groundMaps, cx) == int.MinValue) { fails.Add(go.name + " 脚下无地面（x=" + cx + "）"); ok = false; }

            if (ok) pass++;
        }
    }

    private static bool SameColor(Color a, Color b)
    {
        return Mathf.Abs(a.r - b.r) < 0.02f && Mathf.Abs(a.g - b.g) < 0.02f &&
               Mathf.Abs(a.b - b.b) < 0.02f;
    }

    private static string SummarizeAs(string tag, string layout, int pass, List<string> fails)
    {
        var sb = new StringBuilder();
        if (!string.IsNullOrEmpty(layout)) sb.AppendLine(layout.TrimEnd());
        sb.AppendLine(tag + " 校验：" + pass + "/" + (pass + fails.Count) +
                      (fails.Count == 0 ? " 全部通过" : " 失败 " + fails.Count));
        foreach (var f in fails) sb.AppendLine("  ✗ " + f);
        return sb.ToString();
    }

    // ================================================================ Edit 校验
    [MenuItem("Tools/世界拼接/校验装饰 D1（Edit）")]
    public static void ValidateD1Menu() { Debug.Log(ValidateD1()); }

    public static string ValidateD1()
    {
        Scene world = FindWorldScene();
        if (!world.IsValid()) return "[装饰 D1] 校验：World_Demo 未加载";

        var fails = new List<string>();
        int pass = 0;
        void A(bool ok, string msg) { if (ok) pass++; else fails.Add(msg); }

        GameObject gridRoot = FindRoot(world, "Grid");
        A(gridRoot != null, "缺少 Grid");
        if (gridRoot == null) return Summarize(pass, fails);

        string layout = WorldStitch.ValidateLayout();

        foreach (var nm in new[] { "Ground_Desert", "Ground_Highland", "Ground_Town" })
            A(gridRoot.transform.Find(nm) != null, "地形 Tilemap 丢失：" + nm);

        var groundMaps = new[]
        {
            GetTilemap(gridRoot, "Ground_Desert"),
            GetTilemap(gridRoot, "Ground_Highland"),
            GetTilemap(gridRoot, "Ground_Town"),
        };

        // ---- 母集结构 ----
        var decorRoot = gridRoot.transform.Find(DecorRootName);
        A(decorRoot != null, "缺少 Grid/" + DecorRootName + " 母集（先跑「装饰·重构母集」）");
        var desert = decorRoot != null ? decorRoot.Find(RegionDesert) : null;
        A(desert != null, "缺少 Decor/" + RegionDesert);
        if (desert == null) return SummarizeAs("[装饰 D1]", layout, pass, fails);

        A(decorRoot.Find(RegionHighland) != null, "缺少 Decor/" + RegionHighland);

        var coverOld = desert.Find(GroupCoverOld);
        var cover = desert.Find(GroupCover);
        var props = desert.Find(GroupProps);
        var trees = desert.Find(GroupTrees);
        A(coverOld != null, "缺少 Desert/" + GroupCoverOld);
        A(cover != null, "缺少 Desert/" + GroupCover);
        A(props != null, "缺少 Desert/" + GroupProps);
        A(trees != null, "缺少 Desert/" + GroupTrees);
        A(desert.Find(GroupCanopy) == null, "Desert 不应有 " + GroupCanopy + " 组");

        var st = Stat(desert);
        A(st.CoverOld == DesertCoverOld, "Desert/Cover_Old 瓦片 " + st.CoverOld + "（应为 " + DesertCoverOld + "）");
        A(st.Cover == DesertCover, "Desert/Cover 瓦片 " + st.Cover + "（应为 " + DesertCover + "）");
        A(st.Props == DesertProps, "Desert/Props 物体 " + st.Props + "（应为 " + DesertProps + "）");
        A(st.Trees == DesertTrees, "Desert/Trees 物体 " + st.Trees + "（应为 " + DesertTrees + "）");

        // ---- 物体：排序 / sprite / 无碰撞 / 踩地 ----
        CheckObjects(props, 0, groundMaps, false, Color.white, fails, ref pass);
        CheckObjects(trees, -1, groundMaps, false, Color.white, fails, ref pass);

        // ---- 地被 Tilemap ----
        var oldTm = coverOld != null ? coverOld.GetComponent<Tilemap>() : null;
        var coverTm = cover != null ? cover.GetComponent<Tilemap>() : null;
        CheckTilemap(oldTm, DecorLayer, 0, fails, ref pass);
        CheckTilemap(coverTm, DecorLayer, 0, fails, ref pass);
        A(AllOnGround(oldTm, groundMaps), GroupCoverOld + " 有瓦片悬空（下方无地面）");
        A(AllOnGround(coverTm, groundMaps), GroupCover + " 有瓦片悬空（下方无地面）");
        // 旧沙漠是既有内容，按原样保留，只校验新铺的那层不贴台地侧壁
        A(AllClearOfWalls(coverTm, groundMaps), GroupCover + " 有装饰紧贴台地侧壁");
        A(AllSunk(gridRoot), "有 deco 图层底部仍露缝（sprite 底部留白大于下沉量）");

        // ---- 母集/区域只做分组，不挂渲染组件 ----
        A(decorRoot.gameObject.GetComponent<Tilemap>() == null &&
          decorRoot.gameObject.GetComponent<SpriteRenderer>() == null, DecorRootName + " 母集不应挂渲染组件");
        A(desert.gameObject.GetComponent<Tilemap>() == null &&
          desert.gameObject.GetComponent<SpriteRenderer>() == null, RegionDesert + " 只是分组，不应挂渲染组件");

        // ---- 分区边界：Desert 全部 ≤ 85 ----
        var xsD = new List<int>();
        CollectX(desert, xsD);
        int maxD = int.MinValue;
        foreach (var x in xsD) if (x > maxD) maxD = x;
        A(xsD.Count > 0 && maxD <= RegionMaxX, "Desert 越界 max x=" + maxD + "（应 ≤ " + RegionMaxX + "）");

        // ---- 城镇装饰不挡路 ----
        var zones = FindRoot(world, ZonesRootName);
        A(zones != null, "缺少 " + ZonesRootName);
        if (zones != null)
        {
            int on = 0;
            foreach (var col in zones.GetComponentsInChildren<Collider2D>(true))
                if (col.enabled && !col.isTrigger) on++;
            A(on == 0, ZonesRootName + " 内仍有 " + on + " 个启用中的实体碰撞体（会挡路）");
        }

        // ---- Hero / 相机 ----
        var hero = FindRoot(world, "Hero");
        A(hero != null, "缺少 Hero");
        A(hero != null && Mathf.Approximately(hero.transform.position.x, 6f), "Hero 出生点不再是 x=6");
        A(FindRoot(world, "Main Camera") != null, "缺少 Main Camera");

        return SummarizeAs("[装饰 D1]", layout, pass, fails);
    }

    // ================================================================ D2 Edit 校验
    [MenuItem("Tools/世界拼接/校验装饰 D2（Edit）")]
    public static void ValidateD2Menu() { Debug.Log(ValidateD2()); }

    public static string ValidateD2()
    {
        Scene world = FindWorldScene();
        if (!world.IsValid()) return "[装饰 D2] 校验：World_Demo 未加载";

        var fails = new List<string>();
        int pass = 0;
        void A(bool ok, string msg) { if (ok) pass++; else fails.Add(msg); }

        GameObject gridRoot = FindRoot(world, "Grid");
        A(gridRoot != null, "缺少 Grid");
        if (gridRoot == null) return SummarizeAs("[装饰 D2]", "", pass, fails);

        string layout = WorldStitch.ValidateLayout();

        var groundMaps = new[]
        {
            GetTilemap(gridRoot, "Ground_Desert"),
            GetTilemap(gridRoot, "Ground_Highland"),
            GetTilemap(gridRoot, "Ground_Town"),
        };

        var decorRoot = gridRoot.transform.Find(DecorRootName);
        A(decorRoot != null, "缺少 Grid/" + DecorRootName);
        if (decorRoot == null) return SummarizeAs("[装饰 D2]", layout, pass, fails);

        var high = decorRoot.Find(RegionHighland);
        A(high != null, "缺少 Decor/" + RegionHighland);
        if (high == null) return SummarizeAs("[装饰 D2]", layout, pass, fails);

        var cover = high.Find(GroupCover);
        var props = high.Find(GroupProps);
        var trees = high.Find(GroupTrees);
        var canopy = high.Find(GroupCanopy);
        A(cover != null, "缺少 Highland/" + GroupCover);
        A(props != null, "缺少 Highland/" + GroupProps);
        A(trees != null, "缺少 Highland/" + GroupTrees);
        A(canopy != null, "缺少 Highland/" + GroupCanopy);
        A(high.Find(GroupCoverOld) == null, "Highland 不应有 " + GroupCoverOld);

        var st = Stat(high);
        A(st.Cover == HighlandCover, "Highland/Cover 瓦片 " + st.Cover + "（应为 " + HighlandCover + "）");
        A(st.Props == HighlandProps, "Highland/Props 物体 " + st.Props + "（应为 " + HighlandProps + "）");
        A(st.Trees == HighlandTrees, "Highland/Trees 物体 " + st.Trees + "（应为 " + HighlandTrees + "）");
        A(st.Canopy == HighlandCanopy, "Highland/Canopy 物体 " + st.Canopy + "（应为 " + HighlandCanopy + "）");

        var coverTm = cover != null ? cover.GetComponent<Tilemap>() : null;
        A(coverTm != null, "Highland/" + GroupCover + " 上没有 Tilemap");
        CheckTilemap(coverTm, DecorLayer, 0, fails, ref pass);
        A(AllOnGround(coverTm, groundMaps), GroupCover + " 有瓦片悬空");
        A(AllClearOfWalls(coverTm, groundMaps), GroupCover + " 有装饰紧贴台地侧壁");

        CheckObjects(props, 0, groundMaps, false, Color.white, fails, ref pass);
        CheckObjects(trees, -1, groundMaps, false, Color.white, fails, ref pass);
        CheckObjects(canopy, -2, groundMaps, true, CanopyTint, fails, ref pass);

        A(AllSunk(gridRoot), "有 deco 图层底部仍露缝");

        // ---- 分区边界：Highland 86..133，Desert ≤ 85 ----
        var xsH = new List<int>();
        CollectX(high, xsH);
        int minH = int.MaxValue, maxH = int.MinValue;
        foreach (var x in xsH) { if (x < minH) minH = x; if (x > maxH) maxH = x; }
        A(xsH.Count > 0 && minH >= R3MinX && maxH <= R3MaxX,
          "Highland 越界 x=" + minH + ".." + maxH + "（应为 " + R3MinX + ".." + R3MaxX + "）");

        var desert = decorRoot.Find(RegionDesert);
        if (desert != null)
        {
            var xsD = new List<int>();
            CollectX(desert, xsD);
            int maxD = int.MinValue;
            foreach (var x in xsD) if (x > maxD) maxD = x;
            A(maxD <= RegionMaxX, "Desert 越界 max x=" + maxD + "（应 ≤ " + RegionMaxX + "）");
        }

        // Zones 不挡路（沿用 D1 结论）
        var zones = FindRoot(world, ZonesRootName);
        if (zones != null)
        {
            int on = 0;
            foreach (var col in zones.GetComponentsInChildren<Collider2D>(true))
                if (col.enabled && !col.isTrigger) on++;
            A(on == 0, ZonesRootName + " 内仍有 " + on + " 个启用中的实体碰撞体");
        }

        var hero = FindRoot(world, "Hero");
        A(hero != null && Mathf.Approximately(hero.transform.position.x, 6f), "Hero 出生点不在 x=6");
        A(FindRoot(world, "Main Camera") != null, "缺少 Main Camera");

        return SummarizeAs("[装饰 D2]", layout, pass, fails);
    }

    // ================================================================ 工具
    private const int RegionMinX = 9;
    private const int RegionMaxX = 85;

    /// <summary>
    /// 放一格装饰。落点必须"左右邻列地表同高"——否则精灵会被相邻台地的侧壁切掉
    /// 一半（看起来像悬空/插在石头里）。不合规就跳过，不做就近滑动（滑动会连锁挤乱整排）。
    /// </summary>
    private static void Place(Tilemap tm, Tilemap[] groundMaps, HashSet<int> oldColumns,
                              HashSet<Vector3Int> used, string tileName, int x,
                              int minX, int maxX, ref int count, ref int skipped)
    {
        var tile = AssetDatabase.LoadAssetAtPath<Tile>(TilePath(tileName));
        if (tm == null || tile == null) { skipped++; return; }
        if (x < minX || x > maxX) { skipped++; return; }
        if (oldColumns.Contains(x)) { skipped++; return; }

        int top = TopOf(groundMaps, x);
        if (top == int.MinValue) { skipped++; return; }
        if (TopOf(groundMaps, x - 1) != top || TopOf(groundMaps, x + 1) != top) { skipped++; return; }

        var cell = new Vector3Int(x, top + 1, 0);
        if (!used.Add(cell)) { skipped++; return; }

        tm.SetTile(cell, tile);
        count++;
    }

    private static int TopOf(Tilemap[] maps, int x)
    {
        for (int y = 12; y >= -8; y--)
            foreach (var tm in maps)
                if (tm != null && tm.HasTile(new Vector3Int(x, y, 0))) return y;
        return int.MinValue;
    }

    private static bool AllOnGround(Tilemap tm, Tilemap[] groundMaps)
    {
        if (tm == null) return false;
        foreach (var p in tm.cellBounds.allPositionsWithin)
        {
            if (!tm.HasTile(p)) continue;
            bool ok = false;
            foreach (var g in groundMaps)
                if (g != null && g.HasTile(new Vector3Int(p.x, p.y - 1, 0))) { ok = true; break; }
            if (!ok) return false;
        }
        return true;
    }

    private static bool AllClearOfWalls(Tilemap tm, Tilemap[] groundMaps)
    {
        if (tm == null) return false;
        foreach (var p in tm.cellBounds.allPositionsWithin)
        {
            if (!tm.HasTile(p)) continue;
            int top = TopOf(groundMaps, p.x);
            if (TopOf(groundMaps, p.x - 1) != top || TopOf(groundMaps, p.x + 1) != top) return false;
        }
        return true;
    }

    /// <summary>所有 deco 图层是否都已下沉到能盖住 sprite 底部留白（不露缝）。</summary>
    private static bool AllSunk(GameObject gridRoot)
    {
        var readable = new Dictionary<int, Texture2D>();
        var cache = new Dictionary<string, int>();
        bool ok = true;

        foreach (var tm in gridRoot.GetComponentsInChildren<Tilemap>(true))
        {
            var rd = tm.GetComponent<TilemapRenderer>();
            if (rd == null || rd.sortingLayerName != DecorLayer) continue;

            float sinkPx = -tm.transform.localPosition.y * PixelsPerUnit;
            foreach (var p in tm.cellBounds.allPositionsWithin)
            {
                if (!tm.HasTile(p)) continue;
                var sprite = tm.GetSprite(p);
                if (sprite == null) continue;
                if (BottomPad(sprite, readable, cache) + 1 > sinkPx) { ok = false; break; }
            }
            if (!ok) break;
        }

        foreach (var kv in readable) Object.DestroyImmediate(kv.Value);
        return ok;
    }

    private static void CheckTilemap(Tilemap tm, string layer, int order,
                                     List<string> fails, ref int pass)
    {
        if (tm == null) return;
        var rd = tm.GetComponent<TilemapRenderer>();

        if (rd != null && rd.sortingLayerName == layer) pass++;
        else fails.Add(tm.name + " 排序层不是 " + layer);

        if (rd != null && rd.sortingOrder == order) pass++;
        else fails.Add(tm.name + " 排序值不是 " + order);

        if (tm.GetComponent<TilemapCollider2D>() == null) pass++;
        else fails.Add(tm.name + " 不应带碰撞体");

        if (tm.gameObject.layer == 0) pass++;
        else fails.Add(tm.name + " 不在 Default 层（layer=" + tm.gameObject.layer + "）");

        if (tm.tileAnchor == new Vector3(0.5f, 0f, 0f)) pass++;
        else fails.Add(tm.name + " tileAnchor 不是 (0.5,0)");
    }

    private static int Count(Tilemap tm, out int minX, out int maxX)
    {
        minX = int.MaxValue; maxX = int.MinValue;
        if (tm == null) return 0;
        int n = 0;
        foreach (var p in tm.cellBounds.allPositionsWithin)
            if (tm.HasTile(p)) { n++; if (p.x < minX) minX = p.x; if (p.x > maxX) maxX = p.x; }
        return n;
    }

    private static Tilemap NewDecorTilemap(Transform gridRoot, string name, int order)
    {
        var go = new GameObject(name);
        go.transform.SetParent(gridRoot, false);
        go.transform.localPosition = new Vector3(0f, SinkY, 0f);
        go.layer = 0;

        var tm = go.AddComponent<Tilemap>();
        var rd = go.AddComponent<TilemapRenderer>();
        tm.tileAnchor = new Vector3(0.5f, 0f, 0f);
        rd.sortingLayerName = DecorLayer;
        rd.sortingOrder = order;
        rd.mode = TilemapRenderer.Mode.Chunk;
        return tm;
    }

    private static string TilePath(string tileName)
    {
        int i = tileName.IndexOf('_');
        string fam = i > 0 ? tileName.Substring(0, i) : tileName;
        return TileRoot + fam + "/" + tileName + ".asset";
    }

    private static Tilemap GetTilemap(GameObject gridRoot, string name)
    {
        Transform t = gridRoot.transform.Find(name);
        return t != null ? t.GetComponent<Tilemap>() : null;
    }

    private static string Summarize(int pass, List<string> fails)
    {
        var sb = new StringBuilder();
        sb.AppendLine("[装饰 D1] 校验：" + pass + "/" + (pass + fails.Count) +
                      (fails.Count == 0 ? " 全部通过" : " 失败 " + fails.Count));
        foreach (var f in fails) sb.AppendLine("  ✗ " + f);
        return sb.ToString();
    }

    private static Scene FindWorldScene()
    {
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            var s = SceneManager.GetSceneAt(i);
            if (s.path == WorldScenePath) return s;
        }
        return default(Scene);
    }

    private static GameObject FindRoot(Scene scene, string name)
    {
        foreach (var root in scene.GetRootGameObjects())
            if (root.name == name) return root;
        return null;
    }

    // ================================================================
    // R5 城镇：用 Art/Atlas 新素材替换 Zones 里的旧拼装建筑
    // ================================================================

    private const string AtlasRoot = "Assets/Art/Atlas/";
    private const string TownName = "Town";
    private const string GroupBuildings = "Buildings";
    private const string GroupWalls = "Walls";
    private const float TownScale = 2f;   // 新图集按 2x 落地（原图集 2~4px/u 偏小，旧素材 128px/u）
    private const float TownBaseY = 1f;   // 城镇地表顶面世界 y

    private struct TownItem
    {
        public string File;
        public string Group;
        public float X;
        public int Order;
        public TownItem(string file, string group, float x, int order)
        {
            File = file; Group = group; X = x; Order = order;
        }
    }

    private static readonly TownItem[] TownItems =
    {
        // 城门（Zone_城镇出口 149.1..157.0，取代原 4 段 CityWall + CityWallTop + Gate）
        new TownItem("WALL_TowerBanner_A", GroupWalls, 150.2f, 10),
        new TownItem("WALL_Gateway",       GroupWalls, 153.0f, 11),
        new TownItem("WALL_TowerBanner_A", GroupWalls, 155.9f, 10),

        // 六栋房屋（对应原 House_Small ×2 / House_Stone ×3 / TownTower ×1）
        new TownItem("BLD_Tavern",        GroupBuildings, 161.5f, 10),
        new TownItem("BLD_Townhouse",     GroupBuildings, 166.0f, 10),
        new TownItem("BLD_TowerCottage",  GroupBuildings, 185.0f, 10),
        new TownItem("BLD_WindmillHouse", GroupBuildings, 196.0f, 10),
        new TownItem("BLD_Watchtower",    GroupBuildings, 206.5f, 10),
        new TownItem("BLD_Castle",        GroupBuildings, 210.5f, 10),
    };

    private static readonly string[] TownObsolete =
    {
        "Zone_城镇出口/BLD_CityWall",   "Zone_城镇出口/BLD_CityWallTop",
        "Zone_城镇出口/BLD_CityWall_2", "Zone_城镇出口/BLD_CityWallTop_2",
        "Zone_城镇出口/BLD_CityWall_3", "Zone_城镇出口/BLD_CityWallTop_3",
        "Zone_城镇出口/BLD_CityWall_4", "Zone_城镇出口/BLD_CityWallTop_4",
        "Zone_城镇出口/BLD_Gate",
        "Zone_商人区/BLD_House_Small",  "Zone_商人区/BLD_House_Stone",
        "Zone_铁匠铺/BLD_House_Stone",  "Zone_修车棚/BLD_House_Small",
        "Zone_基地设施区/BLD_TownTower", "Zone_基地设施区/BLD_House_Stone",
    };

    [MenuItem("Tools/世界拼接/装饰·R5 城镇建筑替换")]
    public static void TownRebuildMenu()
    {
        string r = TownRebuild();
        if (r.StartsWith("ABORT")) Debug.LogWarning(r);
        else Debug.Log(r);
    }

    /// <summary>
    /// 删除 Zones 里 15 个旧拼装建筑/城墙块，改为在 Grid/Decor/Town 下生成单张新素材：
    ///   Buildings 6 · Walls 3；pivot BottomCenter、底边 y=1.0、localScale 2、deco 层；
    ///   每个物体挂一个 enabled=false 的 BoxCollider2D（与旧建筑一致，纯视觉不阻挡）。
    /// INT_* 交互道具与 InteractZone 全部不动。
    /// 幂等：Grid/Decor/Town 已存在即 ABORT。
    /// </summary>
    public static string TownRebuild()
    {
        if (Application.isPlaying) return "ABORT：请先退出 Play 再替换。";

        Scene world = FindWorldScene();
        if (!world.IsValid()) return "ABORT：World_Demo 未加载。";
        GameObject gridRoot = FindRoot(world, "Grid");
        if (gridRoot == null) return "ABORT：缺少 Grid";
        Transform decor = gridRoot.transform.Find(DecorRootName);
        if (decor == null) return "ABORT：缺少 Grid/" + DecorRootName + "，请先跑母集重构。";
        if (decor.Find(TownName) != null)
            return "ABORT：Grid/" + DecorRootName + "/" + TownName + " 已存在（已替换过），本工具不重复执行。";

        GameObject zonesGo = FindRoot(world, ZonesRootName);
        if (zonesGo == null) return "ABORT：缺少 Zones";

        int removed = 0;
        foreach (string path in TownObsolete)
        {
            Transform t = zonesGo.transform.Find(path);
            if (t == null) continue;
            Object.DestroyImmediate(t.gameObject);
            removed++;
        }

        GameObject town = NewChild(decor, TownName);
        GameObject gBuildings = NewChild(town.transform, GroupBuildings);
        GameObject gWalls = NewChild(town.transform, GroupWalls);

        var fails = new List<string>();
        int made = 0;
        foreach (var it in TownItems)
        {
            string folder = it.Group == GroupWalls ? "Walls" : "Buildings";
            string path = AtlasRoot + folder + "/" + it.File + ".png";
            var sp = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (sp == null) { fails.Add("缺素材 " + path); continue; }

            GameObject go = NewChild(it.Group == GroupWalls ? gWalls.transform : gBuildings.transform,
                                     it.File + "@" + it.X.ToString("0.0"));
            go.transform.position = new Vector3(it.X, TownBaseY, 0f);
            go.transform.localScale = new Vector3(TownScale, TownScale, 1f);

            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sp;
            sr.sortingLayerName = DecorLayer;
            sr.sortingOrder = it.Order;

            var bc = go.AddComponent<BoxCollider2D>();
            bc.size = new Vector2(sp.bounds.size.x * TownScale, sp.bounds.size.y * TownScale);
            bc.offset = new Vector2(0f, bc.size.y * 0.5f);
            bc.enabled = false;
            made++;
        }

        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(world);
        UnityEditor.SceneManagement.EditorSceneManager.SaveScene(world);
        AssetDatabase.Refresh();

        var sb = new StringBuilder();
        sb.AppendLine("  已删除旧拼装建筑 " + removed + " / " + TownObsolete.Length + " 个");
        sb.AppendLine("  新建 Grid/" + DecorRootName + "/" + TownName + "：" + made + " 个物体（" +
                      GroupBuildings + " 6 · " + GroupWalls + " 3）");
        sb.AppendLine("  统一：scale " + TownScale + "x · 底边 y=" + TownBaseY + " · " + DecorLayer +
                      " 层 · collider enabled=false");
        foreach (var f in fails) sb.AppendLine("  ✗ " + f);

        return "[装饰·R5 城镇建筑替换] 完成 · " + WorldScenePath + "\n" + sb;
    }

    private struct TownProp
    {
        public string File;
        public float X;
        public float Y;
        public TownProp(string file, float x, float y) { File = file; X = x; Y = y; }
    }

    // 街景小件：只填空档（不压 INT_* 交互道具、不占跑动直线）
    private static readonly TownProp[] TownProps =
    {
        new TownProp("PROP_Fence_Picket", 148.4f, 1f),    // 城门左侧空地
        new TownProp("PROP_Bunting",      164.0f, 4.00f), // 酒馆与民居之间的巷口，屋顶间拉彩旗
        new TownProp("PROP_StreetLamp",   186.9f, 1f),    // 工匠屋与铁匠铺之间
        new TownProp("PROP_WagonWheel",   193.3f, 1f),    // 风车屋墙根
        new TownProp("PROP_StreetLamp",   201.0f, 1f),    // 修车棚与基地之间（避开 204.6 的箱堆）
        new TownProp("PROP_Fence_Picket", 218.9f, 1f),    // 街区东端收口
    };

    [MenuItem("Tools/世界拼接/装饰·R5 城镇道具细化")]
    public static void TownPropsMenu()
    {
        string r = TownPropsBuild();
        if (r.StartsWith("ABORT")) Debug.LogWarning(r);
        else Debug.Log(r);
    }

    /// <summary>
    /// 在 Grid/Decor/Town/Props 下补 6 件街景小件（路灯 / 彩旗 / 围栏 / 车轮）。
    /// 统一 scale 2、deco 层 order 15（压在建筑之前、交互道具之后）。
    /// 幂等：Props 组已存在即 ABORT。
    /// </summary>
    public static string TownPropsBuild()
    {
        if (Application.isPlaying) return "ABORT：请先退出 Play。";

        Scene world = FindWorldScene();
        if (!world.IsValid()) return "ABORT：World_Demo 未加载。";
        GameObject gridRoot = FindRoot(world, "Grid");
        if (gridRoot == null) return "ABORT：缺少 Grid";
        Transform town = gridRoot.transform.Find(DecorRootName + "/" + TownName);
        if (town == null) return "ABORT：缺少 Grid/Decor/Town，请先跑建筑替换。";
        if (town.Find(GroupProps) != null) return "ABORT：Town/Props 已存在（已细化过），本工具不重复执行。";

        GameObject gProps = NewChild(town, GroupProps);
        var fails = new List<string>();
        int made = 0;
        foreach (var it in TownProps)
        {
            string path = AtlasRoot + "Props/" + it.File + ".png";
            var sp = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (sp == null) { fails.Add("缺素材 " + path); continue; }

            GameObject go = NewChild(gProps.transform, it.File + "@" + it.X.ToString("0.0"));
            go.transform.position = new Vector3(it.X, it.Y, 0f);
            go.transform.localScale = new Vector3(TownScale, TownScale, 1f);

            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sp;
            sr.sortingLayerName = DecorLayer;
            sr.sortingOrder = 15;

            var bc = go.AddComponent<BoxCollider2D>();
            bc.size = new Vector2(sp.bounds.size.x * TownScale, sp.bounds.size.y * TownScale);
            bc.offset = new Vector2(0f, bc.size.y * 0.5f);
            bc.enabled = false;
            made++;
        }

        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(world);
        UnityEditor.SceneManagement.EditorSceneManager.SaveScene(world);
        AssetDatabase.Refresh();

        var sb = new StringBuilder();
        sb.AppendLine("  新建 Grid/" + DecorRootName + "/" + TownName + "/" + GroupProps + "：" + made + " 件");
        sb.AppendLine("  统一：scale " + TownScale + "x · deco 层 order 15 · collider enabled=false");
        foreach (var f in fails) sb.AppendLine("  ✗ " + f);
        return "[装饰·R5 城镇道具细化] 完成 · " + WorldScenePath + "\n" + sb;
    }

    // 第二批：街景加密（旗、招牌、广场石、脚手架、马车、花草）
    // 名字里的 @ 后缀是幂等哨兵：只要 Props 下已有 PROP_Monument@176.6 就整体跳过。
    private static readonly TownProp[] TownPropsDense =
    {
        // 城门（塔身自带旗帜，这里只把蓝旗挂在城门左侧墩、马车停在城外）
        new TownProp("PROP_Banner_Blue",   151.5f, 1.90f),   // 挂在城门左墩墙面
        new TownProp("PROP_Wagon_Loaded",  145.0f, 1.00f),   // 城外入城马车

        // 商人区
        new TownProp("PROP_HangingSign",   163.9f, 2.60f),   // 酒馆右缘挂招牌（压在彩旗下方）
        new TownProp("PROP_Signpost_Arrows", 170.0f, 1.00f), // 帐篷与告示柜之间的路牌
        new TownProp("ENV_Bush_Green",     161.3f, 1.00f),   // 酒馆墙根（避开 160.2 的箱堆）
        new TownProp("ENV_Flowers_Mixed_A", 158.6f, 1.00f),  // 城门大树树根

        // 广场
        new TownProp("PROP_Pillar_Stone",  173.0f, 1.00f),   // 喷泉左侧石柱
        new TownProp("PROP_Monument",      176.6f, 1.00f),   // 喷泉与水井之间
        new TownProp("PROP_MarketStall",   179.6f, 1.00f),   // 广场东侧摊位

        // 铁匠铺
        new TownProp("PROP_Banner_Blue",   185.6f, 2.60f),   // 塔屋墙面挂旗（檐下）
        new TownProp("PROP_RockPile",      189.7f, 1.00f),   // 铁匠铺与箱堆之间
        new TownProp("ENV_Bush_Green",     185.2f, 1.00f),   // 塔屋墙根

        // 修车棚
        new TownProp("PROP_Scaffold",      198.2f, 1.00f),   // 靠风车屋右侧
        new TownProp("ENV_Rocks_Low",      203.1f, 1.00f),   // 路灯与箱堆之间

        // 基地设施区
        new TownProp("PROP_Banner_Blue",   211.0f, 2.90f),   // 城堡正面挂旗（檐下）
        new TownProp("PROP_Fence_Wood_A",  215.9f, 1.00f),   // 帐篷与木桶之间
    };

    [MenuItem("Tools/世界拼接/装饰·R5 城镇街景加密")]
    public static void TownDenseMenu()
    {
        string r = TownDenseBuild();
        if (r.StartsWith("ABORT")) Debug.LogWarning(r);
        else Debug.Log(r);
    }

    /// <summary>
    /// 在已建好的 Town/Props 下追加 17 件街景（旗/招牌/石柱/纪念碑/摊位/脚手架/马车/花草）。
    /// 幂等哨兵 PROP_Monument@176.6 已存在即 ABORT。
    /// </summary>
    public static string TownDenseBuild()
    {
        if (Application.isPlaying) return "ABORT：请先退出 Play。";

        Scene world = FindWorldScene();
        if (!world.IsValid()) return "ABORT：World_Demo 未加载。";
        GameObject gridRoot = FindRoot(world, "Grid");
        if (gridRoot == null) return "ABORT：缺少 Grid";
        Transform town = gridRoot.transform.Find(DecorRootName + "/" + TownName);
        if (town == null) return "ABORT：缺少 Grid/Decor/Town，请先跑建筑替换。";
        Transform gProps = town.Find(GroupProps);
        if (gProps == null) return "ABORT：缺少 Town/Props，请先跑城镇道具细化。";
        if (gProps.Find("PROP_Monument@176.6") != null)
            return "ABORT：街景加密已执行过（哨兵 PROP_Monument@176.6 存在）。";

        var fails = new List<string>();
        int made = 0;
        foreach (var it in TownPropsDense)
        {
            string path = AtlasRoot + (it.File.StartsWith("ENV_") ? "Nature/" : "Props/") + it.File + ".png";
            var sp = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (sp == null) { fails.Add("缺素材 " + path); continue; }

            GameObject go = NewChild(gProps, it.File + "@" + it.X.ToString("0.0"));
            go.transform.position = new Vector3(it.X, it.Y, 0f);
            go.transform.localScale = new Vector3(TownScale, TownScale, 1f);

            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sp;
            sr.sortingLayerName = DecorLayer;
            sr.sortingOrder = 15;

            var bc = go.AddComponent<BoxCollider2D>();
            bc.size = new Vector2(sp.bounds.size.x * TownScale, sp.bounds.size.y * TownScale);
            bc.offset = new Vector2(0f, bc.size.y * 0.5f);
            bc.enabled = false;
            made++;
        }

        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(world);
        UnityEditor.SceneManagement.EditorSceneManager.SaveScene(world);
        AssetDatabase.Refresh();

        var sb = new StringBuilder();
        sb.AppendLine("  追加 Town/" + GroupProps + "：" + made + " 件（合计 " + gProps.childCount + "）");
        sb.AppendLine("  统一：scale " + TownScale + "x · deco/15 · collider enabled=false");
        foreach (var f in fails) sb.AppendLine("  ✗ " + f);
        return "[装饰·R5 城镇街景加密] 完成 · " + WorldScenePath + "\n" + sb;
    }

    [MenuItem("Tools/世界拼接/校验装饰 R5（Edit）")]
    public static void ValidateTownMenu() { Debug.Log(ValidateTown()); }

    public static string ValidateTown()
    {
        Scene world = FindWorldScene();
        if (!world.IsValid()) return "ABORT：World_Demo 未加载。";
        GameObject gridRoot = FindRoot(world, "Grid");
        if (gridRoot == null) return "ABORT：缺少 Grid";

        var fails = new List<string>();
        int pass = 0;

        Transform town = gridRoot.transform.Find(DecorRootName + "/" + TownName);
        Check(town != null, "缺少 Grid/Decor/Town", fails, ref pass);
        if (town == null) return SummarizeTown(pass, fails);

        var gBuild = town.Find(GroupBuildings);
        var gWalls = town.Find(GroupWalls);
        Check(gBuild != null && gBuild.childCount == 6, "Buildings 应为 6，实际 " + (gBuild != null ? gBuild.childCount : -1), fails, ref pass);
        Check(gWalls != null && gWalls.childCount == 3, "Walls 应为 3，实际 " + (gWalls != null ? gWalls.childCount : -1), fails, ref pass);

        foreach (var grp in new[] { gBuild, gWalls })
        {
            if (grp == null) continue;
            for (int i = 0; i < grp.childCount; i++)
            {
                Transform c = grp.GetChild(i);
                var sr = c.GetComponent<SpriteRenderer>();
                Check(sr != null && sr.sprite != null, c.name + " 缺 SpriteRenderer/sprite", fails, ref pass);
                if (sr != null) Check(sr.sortingLayerName == DecorLayer, c.name + " 排序层非 " + DecorLayer, fails, ref pass);
                Check(Mathf.Abs(c.position.y - TownBaseY) < 0.001f, c.name + " 底边 y≠" + TownBaseY, fails, ref pass);
                Check(Mathf.Abs(c.localScale.x - TownScale) < 0.001f && Mathf.Abs(c.localScale.y - TownScale) < 0.001f,
                      c.name + " scale≠" + TownScale + "x", fails, ref pass);
                var bc = c.GetComponent<BoxCollider2D>();
                Check(bc != null && !bc.enabled, c.name + " 应为 enabled=false 的 BoxCollider2D", fails, ref pass);
            }
        }

        // 街景小件（6 件基础 + 16 件加密）
        var gProps = town.Find(GroupProps);
        Check(gProps != null && gProps.childCount == 22, "Props 应为 22，实际 " + (gProps != null ? gProps.childCount : -1), fails, ref pass);
        if (gProps != null)
            for (int i = 0; i < gProps.childCount; i++)
            {
                Transform c = gProps.GetChild(i);
                var sr = c.GetComponent<SpriteRenderer>();
                Check(sr != null && sr.sprite != null && sr.sortingOrder == 15 && sr.sortingLayerName == DecorLayer,
                      c.name + " 应为 deco/15 的 SpriteRenderer", fails, ref pass);
                Check(Mathf.Abs(c.localScale.x - TownScale) < 0.001f, c.name + " scale≠" + TownScale + "x", fails, ref pass);
            }

        // 旧建筑必须全部消失
        GameObject zonesGo = FindRoot(world, ZonesRootName);
        int left = 0;
        foreach (string p in TownObsolete)
            if (zonesGo != null && zonesGo.transform.Find(p) != null) left++;
        Check(left == 0, "仍有 " + left + " 个旧拼装建筑未删", fails, ref pass);

        // 交互道具保持 18 个
        int intCount = 0;
        if (zonesGo != null)
            foreach (var z in zonesGo.GetComponentsInChildren<Transform>(true))
                if (z.name.StartsWith("INT_")) intCount++;
        Check(intCount == 18, "INT_* 交互道具应为 18，实际 " + intCount, fails, ref pass);

        // 城门树保留
        Check(zonesGo != null && zonesGo.transform.Find("Zone_城镇出口/ENV_Tree_Large") != null,
              "城门大树被误删", fails, ref pass);

        return SummarizeTown(pass, fails);
    }

    private static void Check(bool ok, string msg, List<string> fails, ref int pass)
    {
        if (ok) pass++; else fails.Add(msg);
    }

    private static string SummarizeTown(int pass, List<string> fails)
    {
        var sb = new StringBuilder();
        sb.AppendLine("[装饰 R5] 校验：" + pass + "/" + (pass + fails.Count) +
                      (fails.Count == 0 ? " 全部通过" : " 失败 " + fails.Count));
        foreach (var f in fails) sb.AppendLine("  ✗ " + f);
        return sb.ToString();
    }
}
