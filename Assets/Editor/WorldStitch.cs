using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

/// <summary>
/// 世界拼接 A 阶段：新建 World_Demo.unity，只复制三段地形瓦片（不做建筑/背景）。
///
/// 布局（cell x 从 0 起，地表基准 cell y=0）：
///   沙漠  x   0.. 82   ← Desert_Border_Demo 的 Ground（源 x -8..74，83 列）
///   过渡  x  83.. 84   沙漠材质 2 列（收边搭接）
///   高地  x  85..133   ← Highland_Terrain_Test 的 Ground（源 x 0..48，49 列，右端收边压回 y=0）
///   过渡  x 134..135   高地材质 2 列
///   城镇  x 136..283   ← Town_Demo 的 Ground（源 x -14..133，148 列）
///
/// 规则：
///   · 只复制，源场景从不保存、不修改；
///   · 交界列（每段最外侧 3 列）把 y>0 的起伏压回 0，保证两端对齐；
///   · 源里整列为空的洞（会漏出世界）用该段 body 瓦片补到 y=0，保证能跑通；
///   · 每个 biome 一张 Tilemap（Grid 下 Ground_Desert / Ground_Highland / Ground_Town）。
///
/// 菜单：
///   Tools/世界拼接/生成 World_Demo（只复制地形）
///   Tools/世界拼接/校验布局（Edit）
///   Tools/世界拼接/校验可跑通（Play）
/// </summary>
public static class WorldStitch
{
    public const string WorldScenePath = "Assets/Scenes/World_Demo.unity";

    private class Biome
    {
        public string ScenePath;   // 源场景
        public string TilemapName; // 新场景里的 Tilemap 名
        public string BodyPath;    // 补洞 + 过渡列下方用的 body 瓦片
        public string SurfacePath; // 过渡列顶部用的 surface 瓦片
        public int TargetX0;       // 目标起始 cell x
        public int ClampColsEnd;   // 右端收边列数（压回 y=0）
    }

    private static readonly Biome[] Biomes =
    {
        new Biome {
            ScenePath = "Assets/Scenes/Desert_Border_Demo.unity", TilemapName = "Ground_Desert",
            BodyPath = "Assets/Art/Tiles/RT_DesertCliff.asset",
            SurfacePath = "Assets/Art/Tiles/RT_DesertSandSurface.asset",
            TargetX0 = 0, ClampColsEnd = 3,
        },
        new Biome {
            ScenePath = "Assets/Scenes/Highland_Terrain_Test.unity", TilemapName = "Ground_Highland",
            BodyPath = "Assets/Art/Tiles/RT_DirtCliff.asset",
            SurfacePath = "Assets/Art/Tiles/RT_GrassSurface.asset",
            TargetX0 = 85, ClampColsEnd = 3,
        },
        new Biome {
            ScenePath = "Assets/Scenes/Town_Demo.unity", TilemapName = "Ground_Town",
            BodyPath = "Assets/Art/Tiles/RT_TownGround.asset",
            SurfacePath = "Assets/Art/Tiles/RT_TownGround.asset",
            TargetX0 = 136, ClampColsEnd = 3,
        },
    };

    private const int TransitionWidth = 2;   // 交界过渡列数
    private const int FillBottomY = -6;      // 补洞时的下沿（cell）
    private const int GroundLayer = 8;
    private const int MaxX = 283;            // 世界最后一个 cell x
    private static readonly int[] TransitionCols = { 83, 84, 134, 135 };

    // ================================================================ 生成
    [MenuItem("Tools/世界拼接/生成 World_Demo（只复制地形）")]
    public static void CreateMenu()
    {
        string report = Create();
        if (report.StartsWith("ABORT")) Debug.LogWarning(report);
        else Debug.Log(report);
    }

    public static string Create()
    {
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(WorldScenePath) != null)
            return "ABORT：" + WorldScenePath + " 已存在，本工具不覆盖。";

        // 记录原始场景状态，结束后恢复
        var before = new List<Scene>();
        for (int i = 0; i < SceneManager.sceneCount; i++) before.Add(SceneManager.GetSceneAt(i));
        Scene prevActive = SceneManager.GetActiveScene();

        var opened = new List<Scene>();
        Scene world = default(Scene);
        try
        {
            // ---------- 1. 新建空场景 ----------
            world = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            SceneManager.SetActiveScene(world);

            var gridGo = new GameObject("Grid");
            var grid = gridGo.AddComponent<Grid>();
            grid.cellSize = new Vector3(1f, 1f, 0f);

            var sb = new StringBuilder();
            int lastX1 = 0;
            var placed = new List<string>();

            // ---------- 2. 逐段复制 ----------
            for (int bi = 0; bi < Biomes.Length; bi++)
            {
                var b = Biomes[bi];
                var body = AssetDatabase.LoadAssetAtPath<TileBase>(b.BodyPath);
                var surface = AssetDatabase.LoadAssetAtPath<TileBase>(b.SurfacePath);
                if (body == null || surface == null)
                    return "ABORT：瓦片缺失 " + b.BodyPath + " / " + b.SurfacePath;

                Scene src = EditorSceneManager.OpenScene(b.ScenePath, OpenSceneMode.Additive);
                if (!src.IsValid()) return "ABORT：打不开源场景 " + b.ScenePath;
                opened.Add(src);

                Tilemap srcGround = FindGround(src);
                if (srcGround == null)
                    return "ABORT：" + b.ScenePath + " 里找不到 Grid/Ground";

                Tilemap dst = NewTilemap(gridGo.transform, b.TilemapName);
                BoundsInt bounds = srcGround.cellBounds;
                int dx = b.TargetX0 - bounds.xMin;
                int copied = 0, clamped = 0, filled = 0, hollow = 0;
                int clampFrom = b.TargetX0 + bounds.size.x - b.ClampColsEnd;

                for (int x = bounds.xMin; x < bounds.xMax; x++)
                {
                    int tx = x + dx;
                    bool any = false;
                    for (int y = bounds.yMin; y < bounds.yMax; y++)
                    {
                        var tile = srcGround.GetTile(new Vector3Int(x, y, 0));
                        if (tile == null) continue;
                        any = true;
                        if (y > 0 && tx >= clampFrom) { clamped++; continue; }   // 右端压回 y=0
                        dst.SetTile(new Vector3Int(tx, y, 0), tile);
                        copied++;
                    }
                    // 整列为空（深洞）→ 用 body 补到地表，顶层补 surface，保证不断路且表层连续
                    if (!any)
                    {
                        for (int y = FillBottomY; y < 0; y++) dst.SetTile(new Vector3Int(tx, y, 0), body);
                        dst.SetTile(new Vector3Int(tx, 0, 0), surface);
                        filled++;
                    }
                    else if (tx >= clampFrom)
                    {
                        // 收边列：确保 y=0 有格（原来只有 y>0 的列被压掉后会断）
                        if (!dst.HasTile(new Vector3Int(tx, 0, 0)) && !HasAtOrBelow(dst, tx, -1))
                        {
                            for (int y = FillBottomY; y <= 0; y++) dst.SetTile(new Vector3Int(tx, y, 0), body);
                            dst.SetTile(new Vector3Int(tx, 0, 0), surface);
                        }
                    }
                }

                // 地表下方悬空：源场景里部分地表只有 1~2 层薄壳（高地尤甚），
                // 拼进没有背景的世界里会露出黑洞 → 用同套 body 瓦片从下沿补实到地表为止。
                for (int x = b.TargetX0; x < b.TargetX0 + bounds.size.x; x++)
                {
                    int top = TopOfColumn(dst, x);
                    for (int y = FillBottomY; y < top; y++)
                    {
                        if (dst.HasTile(new Vector3Int(x, y, 0))) continue;
                        dst.SetTile(new Vector3Int(x, y, 0), body);
                        hollow++;
                    }
                }
                // ---------- 3. 过渡列（本段右侧，同材质，向下一段搭接）----------
                int transitionStart = b.TargetX0 + bounds.size.x;
                int transCols = 0;
                if (bi < Biomes.Length - 1)
                {
                    for (int cx = transitionStart; cx < transitionStart + TransitionWidth; cx++)
                    {
                        for (int y = FillBottomY; y < 0; y++) dst.SetTile(new Vector3Int(cx, y, 0), body);
                        dst.SetTile(new Vector3Int(cx, 0, 0), surface);
                        transCols++;
                    }
                }

                placed.Add(b.TilemapName + "（cell " + b.TargetX0 + ".." + (transitionStart + transCols - 1) + "）");
                sb.AppendLine("  " + b.TilemapName + "：复制 " + copied + " 格，压回 " + clamped +
                              " 格，补洞 " + filled + " 列，补底 " + hollow + " 格，过渡 " + transCols + " 列");
                lastX1 = b.TargetX0 + bounds.size.x - 1;   // 本段最后一个 cell x（不含过渡列已被过渡覆盖前）

                // RuleTile 是按写入当时的邻居关系选立绘的，逐格 SetTile 会让补底/过渡列留在
                // "孤立格"边缘图（表现为竖向黑缝）→ 全部写完后整体重算一次。
                dst.RefreshAllTiles();

                EditorSceneManager.CloseScene(src, true);
                opened.Remove(src);
            }

            // ---------- 4. 复制 Hero 与相机（从 Town_Demo）----------
            // Town_Demo 在复制循环末尾已关闭，这里重新只读打开一次
            string heroInfo = "未复制 Hero";
            Scene townScene = EditorSceneManager.OpenScene(Biomes[2].ScenePath, OpenSceneMode.Additive);
            if (townScene.IsValid()) opened.Add(townScene);
            if (townScene.IsValid())
            {
                GameObject heroSrc = FindRoot(townScene, "Hero");
                GameObject camSrc = FindRoot(townScene, "Main Camera");
                if (heroSrc != null)
                {
                    var hero = Object.Instantiate(heroSrc);
                    hero.name = "Hero";
                    SceneManager.MoveGameObjectToScene(hero, world);
                    hero.transform.position = new Vector3(6f, 1.05f, 0f);
                    heroInfo = "Hero 已复制（x=6, y=1.05）";

                    if (camSrc != null)
                    {
                        var cam = Object.Instantiate(camSrc);
                        cam.name = "Main Camera";
                        SceneManager.MoveGameObjectToScene(cam, world);
                        cam.transform.position = new Vector3(6f, 4f, -10f);
                        var camComp = cam.GetComponent<Camera>();
                        if (camComp != null) { camComp.orthographic = true; camComp.orthographicSize = 6f; }
                        var follow = cam.GetComponent<CameraFollowPlayer>();
                        if (follow != null) follow.player = hero.transform;   // 改写指向复制出来的 Hero
                        heroInfo += "；相机已复制并改绑跟随";
                    }
                }
                EditorSceneManager.CloseScene(townScene, true);
            }

            EditorSceneManager.SaveScene(world, WorldScenePath);
            AssetDatabase.Refresh();

            return "[世界拼接] World_Demo 已生成 · " + WorldScenePath +
                   "\n" + sb +
                   "· 总宽 cell 0.." + lastX1 + "（≈" + lastX1 + " 世界单位）" +
                   "\n· " + heroInfo +
                   "\n· 源场景一律只读：未保存、未改动（本次打开后又原样关闭）。";
        }
        finally
        {
            foreach (var s in opened)
                if (s.IsValid()) EditorSceneManager.CloseScene(s, true);
            if (prevActive.IsValid() && world.IsValid() && prevActive != world)
                SceneManager.SetActiveScene(prevActive);
        }
    }

    // ================================================================ Edit 校验
    [MenuItem("Tools/世界拼接/校验布局（Edit）")]
    public static void ValidateLayoutMenu() { Debug.Log(ValidateLayout()); }

    public static string ValidateLayout()
    {
        Scene scene = FindWorldScene();
        if (!scene.IsValid()) return "[世界拼接] 布局：World_Demo 未加载";
        var fails = new List<string>();
        int pass = 0;
        void A(bool ok, string msg) { if (ok) pass++; else fails.Add(msg); }

        var gridRoot = FindRoot(scene, "Grid");
        A(gridRoot != null, "缺少 Grid");
        if (gridRoot == null) return Summarize(pass, fails);

        var grid = gridRoot.GetComponent<Grid>();
        A(grid != null && grid.cellSize == new Vector3(1f, 1f, 0f), "Grid cellSize 不是 1×1");

        var maps = new List<Tilemap>();
        foreach (var b in Biomes)
        {
            Transform t = gridRoot.transform.Find(b.TilemapName);
            A(t != null, "缺少 Tilemap " + b.TilemapName);
            var tm = t != null ? t.GetComponent<Tilemap>() : null;
            A(tm != null, b.TilemapName + " 上没有 Tilemap");
            if (tm == null) continue;
            maps.Add(tm);
            var rd = t.GetComponent<TilemapRenderer>();
            A(rd != null && rd.sortingLayerName == "Ground", b.TilemapName + " 排序层不是 Ground");
            A(t.gameObject.layer == GroundLayer, b.TilemapName + " 不在 Ground 层");
            var col = t.GetComponent<TilemapCollider2D>();
            A(col != null && col.enabled, b.TilemapName + " 缺少启用中的碰撞体");
            A(tm.tileAnchor == new Vector3(0.5f, 0.5f, 0f), b.TilemapName + " tileAnchor 不是 (0.5,0.5)");
        }

        // 连续性：cell x 0..283 每列在 y<=0 必须有格
        int holes = 0, firstHole = -1;
        for (int x = 0; x <= MaxX; x++)
        {
            bool any = false;
            foreach (var tm in maps)
                for (int y = -10; y <= 0; y++)
                    if (tm.HasTile(new Vector3Int(x, y, 0))) { any = true; break; }
            if (!any) { holes++; if (firstHole < 0) firstHole = x; }
        }
        A(holes == 0, "地面有 " + holes + " 个空列（首个 x=" + firstHole + "）");

        // 交界列可走：过渡列 x=83,84,134,135 的顶面必须是 y=0
        foreach (int x in TransitionCols)
        {
            int top = TopCell(maps, x);
            A(top == 0, "交界列 x=" + x + " 顶面 cell y=" + top + "（应为 0）");
        }

        // 两端收边：高地右端 x=133 顶面回到 0
        A(TopCell(maps, 133) == 0, "高地右端 x=133 未压回 y=0（实际 " + TopCell(maps, 133) + "）");

        var hero = FindRoot(scene, "Hero");
        var cam = FindRoot(scene, "Main Camera");
        A(hero != null, "缺少 Hero");
        A(cam != null, "缺少 Main Camera");
        if (hero != null && cam != null)
        {
            var follow = cam.GetComponent<CameraFollowPlayer>();
            A(follow != null && follow.player == hero.transform, "相机未跟随复制出来的 Hero");
        }

        return Summarize(pass, fails);
    }

    // ================================================================ Play 校验
    [MenuItem("Tools/世界拼接/校验可跑通（Play）")]
    public static void ValidatePlayMenu() { Debug.Log(ValidatePlay()); }

    public static string ValidatePlay()
    {
        if (!Application.isPlaying) return "[世界拼接] 请先进入 Play 再跑这个校验。";
        var fails = new List<string>();
        int pass = 0;
        void A(bool ok, string msg) { if (ok) pass++; else fails.Add(msg); }

        int groundMask = 1 << GroundLayer;
        int miss = 0, firstMiss = -1;
        for (int x = 1; x <= MaxX; x += 2)
        {
            var hit = Physics2D.Raycast(new Vector2(x, 4f), Vector2.down, 16f, groundMask);
            if (hit.collider == null) { miss++; if (firstMiss < 0) firstMiss = x; }
        }
        A(miss == 0, "射线打空 " + miss + " 处（首个 x=" + firstMiss + "）");

        GameObject hero = null;
        foreach (var go in Object.FindObjectsOfType<GameObject>())
            if (go.name == "Hero" && go.scene.name == "World_Demo") hero = go;
        A(hero != null, "World_Demo 里没有 Hero");
        if (hero != null)
        {
            var pc = hero.GetComponent<PlayerController>();
            A(pc != null, "Hero 没有 PlayerController");
            var rb = hero.GetComponent<Rigidbody2D>();
            A(rb != null, "Hero 没有 Rigidbody2D");
            var below = Physics2D.Raycast(hero.transform.position, Vector2.down, 1.5f, groundMask);
            A(below.collider != null, "Hero 脚下 1.5u 内没有地面");
            A(hero.transform.position.y > -2f && hero.transform.position.y < 4f,
              "Hero 高空/掉出世界，y=" + hero.transform.position.y.ToString("F2"));
        }
        return Summarize(pass, fails);
    }

    // ================================================================ 工具
    private static string Summarize(int pass, List<string> fails)
    {
        var sb = new StringBuilder();
        sb.AppendLine("[世界拼接] 校验：" + pass + "/" + (pass + fails.Count) +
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

    private static Tilemap FindGround(Scene scene)
    {
        var gridGo = FindRoot(scene, "Grid");
        if (gridGo == null) return null;
        Transform t = gridGo.transform.Find("Ground");
        return t != null ? t.GetComponent<Tilemap>() : null;
    }

    private static Tilemap NewTilemap(Transform parent, string name)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        var tm = go.AddComponent<Tilemap>();
        var rd = go.AddComponent<TilemapRenderer>();
        go.AddComponent<TilemapCollider2D>();
        go.layer = GroundLayer;
        rd.sortingLayerName = "Ground";
        rd.sortingOrder = 0;
        rd.mode = TilemapRenderer.Mode.Chunk;
        tm.tileAnchor = new Vector3(0.5f, 0.5f, 0f);
        return tm;
    }

    private static bool HasAtOrBelow(Tilemap tm, int x, int yTop)
    {
        for (int y = -10; y <= yTop; y++)
            if (tm.HasTile(new Vector3Int(x, y, 0))) return true;
        return false;
    }

    /// <summary>该列最高的瓦片 cell y（从世界下沿往上找，找不到返回 FillBottomY）。</summary>
    private static int TopOfColumn(Tilemap tm, int x)
    {
        for (int y = 8; y >= FillBottomY; y--)
            if (tm.HasTile(new Vector3Int(x, y, 0))) return y;
        return FillBottomY;
    }

    private static int TopCell(List<Tilemap> maps, int x)
    {
        for (int y = 8; y >= -10; y--)
            foreach (var tm in maps)
                if (tm.HasTile(new Vector3Int(x, y, 0))) return y;
        return -999;
    }
}
