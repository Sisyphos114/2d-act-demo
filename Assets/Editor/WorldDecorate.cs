using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

/// <summary>
/// 世界拼接 B 阶段：在 A 阶段生成的 World_Demo 上叠加装饰/建筑与一套背景（只新增）。
///
/// 叠加内容（全部从源场景只读复制，源场景不保存）：
///   · 沙漠 Decor 瓦片 → Grid/Decor_Desert（deco 排序层，无碰撞；源 x -7..73 → 目标 1..81）
///   · 城镇 Zones 整棵树（6 个分区 / 35 个建筑与摆设 Prefab，x 偏移 +150，与城镇地面同位）
///   · 城镇 Road / TrainingBackdrop 两张辅助 Tilemap（x +150）：前者铺石板路，后者填深沟背板
///   · 城镇 ParallaxBackground 一套 4 层（Sky 0.99 / Cloud 0.95 / FarMountain 0.90 / MidScene 0.80），
///     沿 x 每 66 复制一份共 5 份，覆盖 0..283 全程（单份最宽 82，跑满全程会露底）。
///
/// 菜单：
///   Tools/世界拼接/叠加装饰与背景（B）
///   Tools/世界拼接/校验装饰与背景（Edit）
///   Tools/世界拼接/校验世界可跑通（Play，含 A 阶段 6 项）
/// </summary>
public static class WorldDecorate
{
    public const string WorldScenePath = "Assets/Scenes/World_Demo.unity";
    private const string TownScenePath = "Assets/Scenes/Town_Demo.unity";
    private const string DesertScenePath = "Assets/Scenes/Desert_Border_Demo.unity";

    private const string DecorTilemapName = "Decor_Desert";
    private const string RoadTilemapName = "Road_Town";
    private const string BackdropTilemapName = "Backdrop_Town";
    private const string ZonesRootName = "Zones";
    private const string BgRootName = "ParallaxBackground";

    private const int TownDx = 150;       // Town 地面源 x -14 → 目标 136
    private const int DesertDx = 8;       // Desert 地面源 x -8  → 目标 0
    private const int BgCopies = 5;       // 背景横铺份数
    private const float BgSpacing = 66f;  // 份间距（各层宽 67~82）
    private const int ExpectZoneCount = 6;
    private const int ExpectPropCount = 35;
    private static readonly string[] BgLayers = { "Sky", "Cloud", "FarMountain", "MidScene" };

    // ================================================================ 生成
    [MenuItem("Tools/世界拼接/叠加装饰与背景（B）")]
    public static void DecorateMenu()
    {
        string report = Decorate();
        if (report.StartsWith("ABORT")) Debug.LogWarning(report);
        else Debug.Log(report);
    }

    public static string Decorate()
    {
        Scene world = FindWorldScene();
        if (!world.IsValid())
            return "ABORT：World_Demo 未加载，请先打开或运行 A 阶段生成。";

        GameObject gridRoot = FindRoot(world, "Grid");
        if (gridRoot == null) return "ABORT：World_Demo 缺少 Grid";

        bool hasDecor = gridRoot.transform.Find(DecorTilemapName) != null;
        bool hasRoad = gridRoot.transform.Find(RoadTilemapName) != null;
        bool hasZones = FindRoot(world, ZonesRootName) != null;
        bool hasBg = FindRoot(world, BgRootName) != null;
        if (hasDecor || hasRoad || hasZones || hasBg)
            return "ABORT：World_Demo 已叠加过装饰/背景（Decor=" + hasDecor + " Road=" + hasRoad +
                   " Zones=" + hasZones + " BG=" + hasBg + "），本工具不重复叠加。";

        var opened = new List<Scene>();
        var sb = new StringBuilder();
        try
        {
            // ---------- 1. 沙漠 Decor 瓦片 ----------
            Scene desert = EditorSceneManager.OpenScene(DesertScenePath, OpenSceneMode.Additive);
            if (!desert.IsValid()) return "ABORT：打不开 " + DesertScenePath;
            opened.Add(desert);

            GameObject desertGrid = FindRoot(desert, "Grid");
            Transform srcDecor = desertGrid != null ? desertGrid.transform.Find("Decor") : null;
            if (srcDecor == null) return "ABORT：Desert_Border_Demo 缺少 Grid/Decor";

            var srcTm = srcDecor.GetComponent<Tilemap>();
            var srcRd = srcDecor.GetComponent<TilemapRenderer>();
            BoundsInt decorBounds = srcTm.cellBounds;

            GameObject decorGo = new GameObject(DecorTilemapName);
            decorGo.transform.SetParent(gridRoot.transform, false);
            decorGo.layer = srcDecor.gameObject.layer;
            var decorTm = decorGo.AddComponent<Tilemap>();
            var decorRd = decorGo.AddComponent<TilemapRenderer>();
            decorTm.tileAnchor = srcTm.tileAnchor;
            decorRd.sortingLayerName = srcRd.sortingLayerName;
            decorRd.sortingOrder = srcRd.sortingOrder;
            decorRd.mode = srcRd.mode;

            int decorCopied = 0;
            for (int x = decorBounds.xMin; x < decorBounds.xMax; x++)
                for (int y = decorBounds.yMin; y < decorBounds.yMax; y++)
                {
                    var tile = srcTm.GetTile(new Vector3Int(x, y, 0));
                    if (tile == null) continue;
                    decorTm.SetTile(new Vector3Int(x + DesertDx, y, 0), tile);
                    decorCopied++;
                }
            decorTm.RefreshAllTiles();

            sb.AppendLine("  Decor_Desert：复制 " + decorCopied + " 格（deco/" + srcRd.sortingOrder + "，无碰撞）");
            EditorSceneManager.CloseScene(desert, true);
            opened.Remove(desert);

            // ---------- 2. 城镇 Zones（建筑 + 摆设）----------
            Scene town = EditorSceneManager.OpenScene(TownScenePath, OpenSceneMode.Additive);
            if (!town.IsValid()) return "ABORT：打不开 " + TownScenePath;
            opened.Add(town);

            GameObject srcZones = FindRoot(town, ZonesRootName);
            if (srcZones == null) return "ABORT：Town_Demo 缺少 Zones 根节点";

            GameObject townGrid = FindRoot(town, "Grid");
            if (townGrid == null) return "ABORT：Town_Demo 缺少 Grid";

            var zones = Object.Instantiate(srcZones);
            zones.name = ZonesRootName;
            SceneManager.MoveGameObjectToScene(zones, world);
            zones.transform.position = srcZones.transform.position + new Vector3(TownDx, 0f, 0f);

            int zoneCount = zones.transform.childCount;
            int propCount = 0;
            foreach (Transform zone in zones.transform) propCount += zone.childCount;
            sb.AppendLine("  Zones：复制 " + zoneCount + " 个分区 / " + propCount + " 个建筑与摆设（x +" + TownDx + "）");

            // ---------- 2b. 城镇石板路 + 深沟背板 ----------
            int roadTiles = CopyTilemap(townGrid.transform.Find("Road"), gridRoot.transform, RoadTilemapName, TownDx);
            int backTiles = CopyTilemap(townGrid.transform.Find("TrainingBackdrop"), gridRoot.transform, BackdropTilemapName, TownDx);
            sb.AppendLine("  " + RoadTilemapName + "：" + roadTiles + " 格（Ground/1，带碰撞）；" +
                          BackdropTilemapName + "：" + backTiles + " 格（Ground/-1，无碰撞，填深沟）");

            // ---------- 3. 一套背景（4 层 × 5 份）----------
            GameObject srcBg = FindRoot(town, BgRootName);
            if (srcBg == null) return "ABORT：Town_Demo 缺少 ParallaxBackground";

            int bgMade = 0;
            for (int k = 0; k < BgCopies; k++)
            {
                var bg = Object.Instantiate(srcBg);
                bg.name = k == 0 ? BgRootName : BgRootName + "_" + (k + 1);
                SceneManager.MoveGameObjectToScene(bg, world);
                bg.transform.position = srcBg.transform.position + new Vector3(k * BgSpacing, 0f, 0f);
                bgMade++;
            }
            sb.AppendLine("  背景：Town 一套 4 层（Sky/Cloud/FarMountain/MidScene）× " + bgMade +
                          " 份，间距 " + BgSpacing + "，覆盖约 " + (BgSpacing * (BgCopies - 1) + 82f).ToString("F0") + " 宽");

            EditorSceneManager.CloseScene(town, true);
            opened.Remove(town);

            EditorSceneManager.MarkSceneDirty(world);
            EditorSceneManager.SaveScene(world);
            AssetDatabase.Refresh();

            return "[世界拼接 B] 装饰与背景已叠加 · " + WorldScenePath +
                   "\n" + sb +
                   "· 只新增：A 阶段的 3 张地形 Tilemap、Hero、Main Camera 未改动；源场景未保存。";
        }
        finally
        {
            foreach (var s in opened)
                if (s.IsValid()) EditorSceneManager.CloseScene(s, true);
        }
    }

    // ================================================================ Edit 校验
    [MenuItem("Tools/世界拼接/校验装饰与背景（Edit）")]
    public static void ValidateDecorateMenu() { Debug.Log(ValidateDecorate()); }

    public static string ValidateDecorate()
    {
        Scene world = FindWorldScene();
        if (!world.IsValid()) return "[世界拼接 B] 校验：World_Demo 未加载";

        var fails = new List<string>();
        int pass = 0;
        void A(bool ok, string msg) { if (ok) pass++; else fails.Add(msg); }

        GameObject gridRoot = FindRoot(world, "Grid");
        A(gridRoot != null, "缺少 Grid");
        if (gridRoot == null) return Summarize(pass, fails);

        // ---- 地形（A 阶段）仍在 ----
        foreach (var nm in new[] { "Ground_Desert", "Ground_Highland", "Ground_Town" })
            A(gridRoot.transform.Find(nm) != null, "地形 Tilemap 丢失：" + nm);

        // ---- 沙漠装饰 ----
        Transform decor = gridRoot.transform.Find(DecorTilemapName);
        A(decor != null, "缺少 " + DecorTilemapName);
        if (decor != null)
        {
            var tm = decor.GetComponent<Tilemap>();
            var rd = decor.GetComponent<TilemapRenderer>();
            int n = 0, minX = int.MaxValue;
            foreach (var p in tm.cellBounds.allPositionsWithin)
                if (tm.HasTile(p)) { n++; if (p.x < minX) minX = p.x; }
            A(n == 17, DecorTilemapName + " 瓦片数 " + n + "（应为 17）");
            A(rd != null && rd.sortingLayerName == "deco", DecorTilemapName + " 排序层不是 deco");
            A(decor.GetComponent<TilemapCollider2D>() == null, DecorTilemapName + " 不应带碰撞体");
            A(minX == 1, DecorTilemapName + " 起点 x=" + minX + "（应为 1）");
        }

        // ---- 城镇石板路 / 深沟背板 ----
        Transform road = gridRoot.transform.Find(RoadTilemapName);
        A(road != null, "缺少 " + RoadTilemapName);
        if (road != null)
        {
            var tm = road.GetComponent<Tilemap>();
            var rd = road.GetComponent<TilemapRenderer>();
            int n = 0, minX = int.MaxValue;
            foreach (var p in tm.cellBounds.allPositionsWithin)
                if (tm.HasTile(p)) { n++; if (p.x < minX) minX = p.x; }
            A(n == 77, RoadTilemapName + " 瓦片数 " + n + "（应为 77）");
            A(rd != null && rd.sortingLayerName == "Ground" && rd.sortingOrder == 1,
              RoadTilemapName + " 排序应为 Ground/1");
            A(road.GetComponent<TilemapCollider2D>() != null, RoadTilemapName + " 应保留碰撞");
            A(minX == 146, RoadTilemapName + " 起点 x=" + minX + "（应为 146）");
        }

        Transform back = gridRoot.transform.Find(BackdropTilemapName);
        A(back != null, "缺少 " + BackdropTilemapName);
        if (back != null)
        {
            var tm = back.GetComponent<Tilemap>();
            var rd = back.GetComponent<TilemapRenderer>();
            int n = 0, minX = int.MaxValue;
            foreach (var p in tm.cellBounds.allPositionsWithin)
                if (tm.HasTile(p)) { n++; if (p.x < minX) minX = p.x; }
            A(n == 10, BackdropTilemapName + " 瓦片数 " + n + "（应为 10）");
            A(rd != null && rd.sortingLayerName == "Ground" && rd.sortingOrder == -1,
              BackdropTilemapName + " 排序应为 Ground/-1");
            A(back.GetComponent<TilemapCollider2D>() == null, BackdropTilemapName + " 不应带碰撞体");
            A(minX == 264, BackdropTilemapName + " 起点 x=" + minX + "（应为 264，正好填 264..268 深沟）");
        }

        // ---- 城镇建筑 ----
        GameObject zones = FindRoot(world, ZonesRootName);
        A(zones != null, "缺少 Zones");
        if (zones != null)
        {
            A(zones.transform.childCount == ExpectZoneCount,
              "Zones 分区数 " + zones.transform.childCount + "（应为 " + ExpectZoneCount + "）");
            int props = 0, withCollider = 0;
            foreach (Transform zone in zones.transform)
            {
                props += zone.childCount;
                foreach (Transform c in zone)
                    if (c.GetComponent<BoxCollider2D>() != null) withCollider++;
            }
            A(props == ExpectPropCount, "建筑/摆设数 " + props + "（应为 " + ExpectPropCount + "）");
            A(withCollider == ExpectPropCount, "带碰撞的建筑/摆设 " + withCollider + "（应为 " + ExpectPropCount + "）");
            A(zones.transform.position.x == TownDx, "Zones x=" + zones.transform.position.x + "（应为 " + TownDx + "）");
        }

        // ---- 背景 ----
        int bgFound = 0, bgLayerOk = 0;
        foreach (var root in world.GetRootGameObjects())
        {
            if (!root.name.StartsWith(BgRootName)) continue;
            bgFound++;
            foreach (var layerName in BgLayers)
            {
                Transform layer = root.transform.Find(layerName);
                if (layer == null) continue;
                var p = layer.GetComponent<Parallax2D>();
                var sr = layer.GetComponentInChildren<SpriteRenderer>();
                if (p != null && sr != null && sr.sprite != null) bgLayerOk++;
            }
        }
        A(bgFound == BgCopies, "背景份数 " + bgFound + "（应为 " + BgCopies + "）");
        A(bgLayerOk == BgCopies * BgLayers.Length,
          "背景层完整数 " + bgLayerOk + "（应为 " + (BgCopies * BgLayers.Length) + "，每份 4 层带视差与精灵）");

        // ---- Hero / 相机仍在 ----
        A(FindRoot(world, "Hero") != null, "缺少 Hero");
        A(FindRoot(world, "Main Camera") != null, "缺少 Main Camera");

        return Summarize(pass, fails);
    }

    // ================================================================ Play 校验
    [MenuItem("Tools/世界拼接/校验世界可跑通（Play）")]
    public static void ValidatePlayMenu() { Debug.Log(ValidatePlay()); }

    public static string ValidatePlay()
    {
        if (!Application.isPlaying) return "[世界拼接 B] 请先进入 Play 再跑这个校验。";

        // A 阶段的射线/落地/角色检查原样复用
        string baseReport = WorldStitch.ValidatePlay();

        var sb = new StringBuilder();
        sb.AppendLine(baseReport.TrimEnd());

        var fails = new List<string>();
        int pass = 0;
        void A(bool ok, string msg) { if (ok) pass++; else fails.Add(msg); }

        // 背景确实挂在世界相机下工作（Parallax2D 用 Camera.main）
        Camera main = Camera.main;
        A(main != null && main.gameObject.scene.name == "World_Demo", "Camera.main 不是 World_Demo 的相机");

        int bg = 0;
        foreach (var root in Object.FindObjectsOfType<GameObject>())
        {
            if (!root.name.StartsWith(BgRootName) || root.scene.name != "World_Demo") continue;
            bg++;
            foreach (var layerName in BgLayers)
            {
                Transform layer = root.transform.Find(layerName);
                A(layer != null && layer.GetComponent<Parallax2D>() != null, root.name + " 缺 " + layerName + " 视差层");
            }
        }
        A(bg == BgCopies, "运行时背景份数 " + bg + "（应为 " + BgCopies + "）");

        if (fails.Count > 0)
        {
            sb.AppendLine("[世界拼接 B] 附加校验失败 " + fails.Count + "：");
            foreach (var f in fails) sb.AppendLine("  ✗ " + f);
        }
        else sb.AppendLine("[世界拼接 B] 背景附加校验：" + (pass + fails.Count) + "/" + (pass + fails.Count) + " 全部通过");
        return sb.ToString();
    }

    // ================================================================ 工具
    /// <summary>把源 Tilemap 的瓦片平移到目标 Grid 下的新 Tilemap（保留排序层/锚点/碰撞体配置）。</summary>
    private static int CopyTilemap(Transform src, Transform gridRoot, string dstName, int dx)
    {
        if (src == null) return -1;
        var srcTm = src.GetComponent<Tilemap>();
        var srcRd = src.GetComponent<TilemapRenderer>();
        var srcCol = src.GetComponent<TilemapCollider2D>();

        var go = new GameObject(dstName);
        go.transform.SetParent(gridRoot, false);
        go.layer = src.gameObject.layer;

        var tm = go.AddComponent<Tilemap>();
        var rd = go.AddComponent<TilemapRenderer>();
        tm.tileAnchor = srcTm.tileAnchor;
        rd.sortingLayerName = srcRd.sortingLayerName;
        rd.sortingOrder = srcRd.sortingOrder;
        rd.mode = srcRd.mode;
        rd.material = srcRd.sharedMaterial;

        int n = 0;
        BoundsInt b = srcTm.cellBounds;
        for (int x = b.xMin; x < b.xMax; x++)
            for (int y = b.yMin; y < b.yMax; y++)
            {
                var tile = srcTm.GetTile(new Vector3Int(x, y, 0));
                if (tile == null) continue;
                tm.SetTile(new Vector3Int(x + dx, y, 0), tile);
                n++;
            }
        tm.RefreshAllTiles();

        if (srcCol != null)
        {
            var col = go.AddComponent<TilemapCollider2D>();
            col.usedByComposite = srcCol.usedByComposite;
        }
        return n;
    }

    private static string Summarize(int pass, List<string> fails)
    {
        var sb = new StringBuilder();
        sb.AppendLine("[世界拼接 B] 校验：" + pass + "/" + (pass + fails.Count) +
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
}
