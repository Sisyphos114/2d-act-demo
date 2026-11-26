using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

/// <summary>
/// M03-3 / M03-4 / M03-6：高地地形测试场景生成 + 规则选择断言。
///
/// 菜单：
///   Tools/生成高地地形测试场景  —— 新建 Assets/Scenes/Highland_Terrain_Test.unity
///                                （5 个用例：基础地表 / 高原深土体 / 两层台阶落差 / 窄柱 + 孤立块 / 裸泥顶面手动特例）
///   Tools/校验高地地形规则选择  —— 对当前打开的场景逐格断言 RuleTile 实际选中的 Sprite 是否与预期一致
///
/// 【不会】改动既有场景与贴图；本场景是新建的独立验证场景，Hero 由 TerrainTest.unity 复制一份进来（不改源场景）。
/// </summary>
public static class HighlandTerrainTest
{
    public const string ScenePath = "Assets/Scenes/Highland_Terrain_Test.unity";
    private const string HeroSourceScene = "Assets/Scenes/TerrainTest.unity";
    private const string GrassRTPath = "Assets/Art/Tiles/RT_GrassSurface.asset";
    private const string DirtRTPath = "Assets/Art/Tiles/RT_DirtCliff.asset";
    private const string TileDir = "Assets/Art/Tiles/TileAssets/DeepBlue/";

    private const int R_GRASS = 0;   // 用 RT_GrassSurface 绘制
    private const int R_DIRT = 1;    // 用 RT_DirtCliff 绘制
    private const int R_MANUAL = 2;  // 手动平铺具体 Tile 资源（裸露泥土顶面等特例）

    /// <summary>用例：期望的 Sprite 名。"|" 分隔表示多选一（Random 变体）。</summary>
    private struct Spec
    {
        public int x, y, rule; public string expect;
        public Spec(int x, int y, int rule, string expect) { this.x = x; this.y = y; this.rule = rule; this.expect = expect; }
    }

    // ---------------------------------------------------------------- 用例表
    private static List<Spec> Cases()
    {
        var L = new List<Spec>();
        const string GC = "DB_Grass_C|DB_Grass_C2";
        const string DF = "DB_Dirt|DB_Dirt_2";

        // ---- A 基础地表：6 格草面 + 1 层泥土（底边 / 底左角 / 底右角）x=0..5
        L.Add(new Spec(0, 0, R_GRASS, "DB_Grass_L")); L.Add(new Spec(1, 0, R_GRASS, GC));
        L.Add(new Spec(2, 0, R_GRASS, GC));            L.Add(new Spec(3, 0, R_GRASS, GC));
        L.Add(new Spec(4, 0, R_GRASS, GC));            L.Add(new Spec(5, 0, R_GRASS, "DB_Grass_R"));
        L.Add(new Spec(0, -1, R_DIRT, "DB_Dirt_BL"));
        for (int x = 1; x <= 4; x++) L.Add(new Spec(x, -1, R_DIRT, "DB_Dirt_B"));
        L.Add(new Spec(5, -1, R_DIRT, "DB_Dirt_BR"));

        // ---- B 高原：草面 + 2 层泥土（崖壁朝左/朝右侧边）x=8..13
        L.Add(new Spec(8, 0, R_GRASS, "DB_Grass_L")); L.Add(new Spec(9, 0, R_GRASS, GC));
        L.Add(new Spec(10, 0, R_GRASS, GC));          L.Add(new Spec(11, 0, R_GRASS, GC));
        L.Add(new Spec(12, 0, R_GRASS, GC));          L.Add(new Spec(13, 0, R_GRASS, "DB_Grass_R"));
        L.Add(new Spec(8, -1, R_DIRT, "DB_Dirt_L"));
        for (int x = 9; x <= 12; x++) L.Add(new Spec(x, -1, R_DIRT, DF));
        L.Add(new Spec(13, -1, R_DIRT, "DB_Dirt_R"));
        L.Add(new Spec(8, -2, R_DIRT, "DB_Dirt_BL"));
        for (int x = 9; x <= 12; x++) L.Add(new Spec(x, -2, R_DIRT, "DB_Dirt_B"));
        L.Add(new Spec(13, -2, R_DIRT, "DB_Dirt_BR"));

        // ---- C 两层台阶落差（上层台地 + 下层台地，含内角与草↔泥横向衔接）x=16..23
        L.Add(new Spec(16, 0, R_GRASS, "DB_Grass_L")); L.Add(new Spec(17, 0, R_GRASS, GC));
        L.Add(new Spec(18, 0, R_GRASS, GC));            L.Add(new Spec(19, 0, R_GRASS, "DB_Grass_R"));
        for (int y = -1; y >= -4; y--)
        {
            L.Add(new Spec(16, y, R_DIRT, y == -4 ? "DB_Dirt_BL" : "DB_Dirt_L"));
            L.Add(new Spec(17, y, R_DIRT, y == -4 ? "DB_Dirt_B" : DF));
            L.Add(new Spec(18, y, R_DIRT, y == -4 ? "DB_Dirt_B" : DF));
            L.Add(new Spec(19, y, R_DIRT, y == -4 ? "DB_Dirt_B" : "DB_Dirt_R"));
        }
        L.Add(new Spec(20, -3, R_GRASS, "DB_Grass_L")); L.Add(new Spec(21, -3, R_GRASS, GC));
        L.Add(new Spec(22, -3, R_GRASS, GC));            L.Add(new Spec(23, -3, R_GRASS, "DB_Grass_R"));
        for (int x = 20; x <= 23; x++)
            L.Add(new Spec(x, -4, R_DIRT, x == 20 ? "DB_Dirt_B" : x == 23 ? "DB_Dirt_BR" : "DB_Dirt_B"));

        // ---- D 窄柱（1 格宽 3 格高）+ 孤立草格  x=26 / x=28
        // 注意：(26,0) 期望 S 而非 T——柱下是【另一套 RuleTile】(RT_DirtCliff)，
        // RuleTile.RuleMatch 把非本实例一律当作 NotThis，于是 D 邻居被判定为「空」，
        // 先命中的 S(U2 D2 L2 R2) 胜出。T 规则（U2 L2 R2，无 D 约束）只在
        // 【下方也是 RT_GrassSurface 草皮】时命中（两格高草皮），当前地形模型用不到。
        L.Add(new Spec(26, 0, R_GRASS, "DB_Grass_S"));
        L.Add(new Spec(26, -1, R_DIRT, "DB_Dirt_V"));
        L.Add(new Spec(26, -2, R_DIRT, "DB_Dirt_S"));
        L.Add(new Spec(28, 0, R_GRASS, "DB_Grass_S"));

        // ---- E 裸露泥土顶面（手动特例，M03-5：不进自动规则）x=32..36
        L.Add(new Spec(32, -2, R_MANUAL, "DB_Dirt_TL"));
        L.Add(new Spec(33, -2, R_MANUAL, "DB_Dirt_TC"));
        L.Add(new Spec(34, -2, R_MANUAL, "DB_Dirt_TC"));
        L.Add(new Spec(35, -2, R_MANUAL, "DB_Dirt_TC"));
        L.Add(new Spec(36, -2, R_MANUAL, "DB_Dirt_TR"));
        L.Add(new Spec(32, -3, R_DIRT, "DB_Dirt_L"));
        for (int x = 33; x <= 35; x++) L.Add(new Spec(x, -3, R_DIRT, DF));
        L.Add(new Spec(36, -3, R_DIRT, "DB_Dirt_R"));
        L.Add(new Spec(32, -4, R_DIRT, "DB_Dirt_BL"));
        for (int x = 33; x <= 35; x++) L.Add(new Spec(x, -4, R_DIRT, "DB_Dirt_B"));
        L.Add(new Spec(36, -4, R_DIRT, "DB_Dirt_BR"));

        // ---- F 一格台阶落差（下层台地 + 上层台地共用同一底边，含台阶竖直断面的草↔泥衔接）x=40..48
        // 上层台地草面在 y=1，其下 y=0 是【泥土】，与下层台地 x=44 的草面横向相邻（跨 RuleTile → 判 NotThis）
        L.Add(new Spec(45, 1, R_GRASS, "DB_Grass_L")); L.Add(new Spec(46, 1, R_GRASS, GC));
        L.Add(new Spec(47, 1, R_GRASS, GC));            L.Add(new Spec(48, 1, R_GRASS, "DB_Grass_R"));
        L.Add(new Spec(40, 0, R_GRASS, "DB_Grass_L")); L.Add(new Spec(41, 0, R_GRASS, GC));
        L.Add(new Spec(42, 0, R_GRASS, GC));            L.Add(new Spec(43, 0, R_GRASS, GC));
        L.Add(new Spec(44, 0, R_GRASS, "DB_Grass_R"));
        L.Add(new Spec(45, 0, R_DIRT, "DB_Dirt_L"));
        for (int x = 46; x <= 47; x++) L.Add(new Spec(x, 0, R_DIRT, DF));
        L.Add(new Spec(48, 0, R_DIRT, "DB_Dirt_R"));
        L.Add(new Spec(40, -1, R_DIRT, "DB_Dirt_BL"));
        for (int x = 41; x <= 47; x++) L.Add(new Spec(x, -1, R_DIRT, "DB_Dirt_B"));
        L.Add(new Spec(48, -1, R_DIRT, "DB_Dirt_BR"));

        return L;
    }

    // ---------------------------------------------------------------- 生成场景
    [MenuItem("Tools/生成高地地形测试场景")]
    public static void Build()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            Debug.LogWarning("[HighlandTest] 用户取消，未执行。");
            return;
        }

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        // Grid（Cell 1×1×0 / Rectangle / 默认 tileAnchor(0.5,0.5,0)）
        var gridGo = new GameObject("Grid");
        var grid = gridGo.AddComponent<Grid>();
        grid.cellSize = new Vector3(1f, 1f, 0f);
        grid.cellLayout = GridLayout.CellLayout.Rectangle;

        // Ground Tilemap（Ground 层 + Ground 排序层 + TilemapCollider2D）
        var tmGo = new GameObject("Ground");
        tmGo.transform.SetParent(gridGo.transform, false);
        int groundLayer = LayerMask.NameToLayer("Ground");
        if (groundLayer < 0) { Debug.LogWarning("[HighlandTest] 找不到 Ground 层，回退 Default。"); groundLayer = 0; }
        tmGo.layer = groundLayer;
        var tm = tmGo.AddComponent<Tilemap>();
        var tr = tmGo.AddComponent<TilemapRenderer>();
        if (HasSortingLayer("Ground")) tr.sortingLayerName = "Ground"; else Debug.LogWarning("[HighlandTest] 找不到 Ground 排序层，回退 Default。");
        tr.sortingOrder = 0;
        tmGo.AddComponent<TilemapCollider2D>();

        // 绘制
        var grassRT = AssetDatabase.LoadAssetAtPath<RuleTile>(GrassRTPath);
        var dirtRT = AssetDatabase.LoadAssetAtPath<RuleTile>(DirtRTPath);
        if (grassRT == null || dirtRT == null) { Debug.LogError("[HighlandTest] RuleTile 缺失，请先跑 Tools/接入DeepBlue地形瓦片集。"); return; }

        foreach (var s in Cases())
        {
            TileBase t;
            if (s.rule == R_GRASS) t = grassRT;
            else if (s.rule == R_DIRT) t = dirtRT;
            else
            {
                string sp = s.expect.Split('|')[0];
                t = AssetDatabase.LoadAssetAtPath<Tile>(TileDir + "Tile_" + sp + ".asset");
                if (t == null) { Debug.LogError("[HighlandTest] 缺少 Tile 资源 " + sp); return; }
            }
            tm.SetTile(new Vector3Int(s.x, s.y, 0), t);
        }
        tm.RefreshAllTiles();

        // Hero：从 TerrainTest.unity 复制一份（源场景不被修改）
        var hero = ImportHero();

        // 相机
        var camGo = new GameObject("Main Camera");
        var cam = camGo.AddComponent<Camera>();
        camGo.tag = "MainCamera";
        cam.orthographic = true;
        cam.orthographicSize = 5f;
        cam.backgroundColor = new Color(0.09f, 0.11f, 0.15f, 1f);
        cam.clearFlags = CameraClearFlags.SolidColor;
        camGo.transform.position = new Vector3(hero != null ? hero.transform.position.x : 2f, 2.5f, -10f);
        var follow = camGo.AddComponent<CameraFollowPlayer>();
        if (hero != null) follow.player = hero.transform;

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, ScenePath);
        Debug.Log("[HighlandTest] 已生成 " + ScenePath + "（" + Cases().Count + " 格用例）。");
    }

    private static GameObject ImportHero()
    {
        if (!System.IO.File.Exists(HeroSourceScene)) { Debug.LogWarning("[HighlandTest] 找不到 " + HeroSourceScene + "，场景将没有 Hero。"); return null; }
        var target = SceneManager.GetActiveScene();
        var src = EditorSceneManager.OpenScene(HeroSourceScene, OpenSceneMode.Additive);
        GameObject heroSrc = null;
        foreach (var go in src.GetRootGameObjects()) if (go.name == "Hero") heroSrc = go;
        GameObject hero = null;
        if (heroSrc != null)
        {
            SceneManager.SetActiveScene(target);
            hero = Object.Instantiate(heroSrc);
            hero.name = "Hero";
            SceneManager.MoveGameObjectToScene(hero, target);
            // 站到用例 A 的地表上：地表线 = 单元格 y=0 的顶边 = 1.0
            // 胶囊在【局部单位】+ 角色 scale=1.19 → 世界半高 = size.y × scale / 2（实测落位 2.043 = 1.0 + 1.041）
            var cap = hero.GetComponent<CapsuleCollider2D>();
            float half = cap != null ? cap.size.y * hero.transform.localScale.y * 0.5f : 1.041f;
            hero.transform.position = new Vector3(2f, 1f + half, 0f);
            hero.transform.rotation = Quaternion.identity;
        }
        else Debug.LogWarning("[HighlandTest] " + HeroSourceScene + " 里没有 Hero。");
        EditorSceneManager.CloseScene(src, true);
        return hero;
    }

    private static bool HasSortingLayer(string name)
    {
        foreach (var l in SortingLayer.layers) if (l.name == name) return true;
        return false;
    }

    // ---------------------------------------------------------------- 规则选择断言
    [MenuItem("Tools/校验高地地形规则选择")]
    public static void VerifySpriteSelection()
    {
        Debug.Log(Report());
    }

    /// <summary>逐格断言 RuleTile 实际选中的 Sprite，返回可读报告（供工具菜单与 MCP 直接取用）。</summary>
    public static string Report()
    {
        var tm = Object.FindObjectOfType<Tilemap>();
        if (tm == null) return "[HighlandTest] 当前场景没有 Tilemap。";

        int pass = 0, fail = 0;
        var sb = new StringBuilder();
        var hist = new Dictionary<string, int>();
        foreach (var s in Cases())
        {
            var cell = new Vector3Int(s.x, s.y, 0);
            var sp = tm.GetSprite(cell);
            string got = sp != null ? sp.name : "<null>";
            bool ok = false;
            foreach (var e in s.expect.Split('|')) if (e == got) { ok = true; break; }
            if (ok) pass++;
            else { fail++; sb.Append("\n  FAIL (" + s.x + "," + s.y + ") 期望 " + s.expect + " 实得 " + got); }
            if (hist.ContainsKey(got)) hist[got]++; else hist[got] = 1;
        }
        var hb = new StringBuilder();
        foreach (var kv in hist) hb.Append(kv.Key + "×" + kv.Value + " ");
        return "[HighlandTest] 规则选择断言：通过 " + pass + " / 失败 " + fail + "（共 " + (pass + fail) + " 格）" + sb +
               "\n变体统计：" + hb +
               "\nCollider bounds=" + tm.GetComponent<TilemapCollider2D>().bounds;
    }
}
