using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

/// <summary>
/// M05 荒漠边境 Demo（W3）场景生成 + 逐格规则断言 + Play 模式物理/可达性实测。
///
/// 菜单：
///   Tools/生成荒漠边境Demo场景      —— 新建 Assets/Scenes/Desert_Border_Demo.unity
///   Tools/校验荒漠边境规则选择        —— 逐格断言荒漠三套 RuleTile 实际选中的 Sprite（需先打开该场景）
///   Tools/校验荒漠边境可达性（Play）  —— 【必须先进入 Play 模式】射线采样 / 无碰撞漏洞 / 跳跃可达性实测
///
/// 场景内容（KR1 六项硬指标）：
///   · 主路线      —— x=-8..12 与 x=21..74 沙面平地（Grid/Ground，RT_DesertSandSurface）
///   · 高低差/悬崖 —— x=13..20 台地顶面抬升 2 格（左右崖壁 RT_DesertCliff，崖体 7 格厚）
///   · 上层跳跃路线 —— 4 段浮空岩台（RT_DesertRock，1 格厚）：x22..24@y2 / x27..29@y4 / x32..34@y4 / x37..42@y6
///   · 探索点      —— 上层路线终点岩台（顶面世界 y=7.0）上的占位标记
///   · 战斗区      —— x=45..64 平地 + 2 处岩台掩体 + 敌人/物资占位
///   · 撤离点      —— x=66..74 平地 + 占位标记
///   Grid/Decor    —— 荒漠枯树 / 仙人掌 / 岩石 / 道具（底中 pivot，tileAnchor (0.5,0) 贴单元格底）
///   ParallaxBackground —— 由 SampleScene 复制结构、换成荒漠色四层（Sky0.99/Cloud0.95/Far0.90/Mid0.80）
///   Hero          —— 由 TerrainTest.unity 复制一份（不改源场景）
///
/// 【不会】改动既有场景（SampleScene / TerrainTest / Highland_* / GrassRuleTest）与既有 DeepBlue 瓦片、RuleTile。
/// </summary>
public static class DesertBorderDemo
{
    public const string ScenePath = "Assets/Scenes/Desert_Border_Demo.unity";
    private const string HeroSourceScene = "Assets/Scenes/TerrainTest.unity";
    private const string RTSandPath = "Assets/Art/Tiles/RT_DesertSandSurface.asset";
    private const string RTCliffPath = "Assets/Art/Tiles/RT_DesertCliff.asset";
    private const string RTRockPath = "Assets/Art/Tiles/RT_DesertRock.asset";
    private const string TileDir = "Assets/Art/Tiles/TileAssets/Desert/";
    private const string EnvDir = "Assets/Art/Environment/Desert/";

    // ---- 关卡尺寸 ----
    private const int BaseTop = 0;        // 主路线地面顶面所在 cell 行（世界顶面 y = 1.0）
    private const int PlateauTop = 2;     // 高低差台地顶面 cell 行（世界顶面 y = 3.0）
    private const int PitBottom = -6;     // 崖体填充底行

    // ---- 上层跳跃路线（浮空岩台：cell 行 = 台面所在行，1 格厚）----
    private static readonly int[][] UpperRoute =
    {
        new[] { 22, 24, 2 },
        new[] { 27, 29, 4 },
        new[] { 32, 34, 4 },
        new[] { 37, 42, 6 },
    };

    // ---- 战斗区掩体岩台 ----
    private static readonly int[][] CoverPlatforms =
    {
        new[] { 46, 48, 2 },
        new[] { 57, 59, 2 },
    };

    // ---------------------------------------------------------------- 逐格断言用例
    private struct Spec
    {
        public int x, y; public string expect;
        public Spec(int x, int y, string e) { this.x = x; this.y = y; this.expect = e; }
    }

    private static List<Spec> Cases()
    {
        var L = new List<Spec>();
        System.Action<int, int, string> add = delegate (int x, int y, string e) { L.Add(new Spec(x, y, e)); };

        // === A. 主路线沙面（x=-8..12，顶面行 0）===
        add(-8, 0, "DR_Sand_L");
        add(-7, 0, "DR_Sand_C|DR_Sand_C2");
        add(0, 0, "DR_Sand_C|DR_Sand_C2");
        add(12, 0, "DR_Sand_R");

        // === B. 起始块崖体（x=-8..12，y=-6..-1）===
        add(-8, -1, "DR_Cliff_L");
        add(-8, -6, "DR_Cliff_BL");
        add(2, -1, "DR_Cliff|DR_Cliff_2");
        add(2, -6, "DR_Cliff_B");
        add(12, -1, "DR_Cliff|DR_Cliff_2");
        // 崖体底行 x=-8..74 是**连续一整条**（台地崖体与两侧崖体同在 y=-6），
        // 故 y=-6 只在整个关卡两端出现底角 —— 中间一律是「底边」。
        add(12, -6, "DR_Cliff_B");
        add(13, -6, "DR_Cliff_B");
        add(20, -6, "DR_Cliff_B");

        // === C. 高低差台地（x=13..20，顶面行 2）===
        add(13, 2, "DR_Sand_L");
        add(16, 2, "DR_Sand_C|DR_Sand_C2");
        add(20, 2, "DR_Sand_R");
        add(13, 1, "DR_Cliff_L");      // 崖壁朝左（左邻为空）
        add(13, 0, "DR_Cliff_L");      // 左邻是沙面（跨套 NotThis → 仍判空）
        add(20, 1, "DR_Cliff_R");      // 崖壁朝右（右邻为空）
        add(20, 0, "DR_Cliff_R");      // 右邻是沙面（跨套 NotThis → 仍判空）
        add(16, 1, "DR_Cliff|DR_Cliff_2");
        add(13, -6, "DR_Cliff_B");
        add(20, -6, "DR_Cliff_B");

        // === D. 主路线右段沙面（x=21..74，顶面行 0）===
        add(21, 0, "DR_Sand_L");
        add(50, 0, "DR_Sand_C|DR_Sand_C2");
        add(74, 0, "DR_Sand_R");
        add(74, -1, "DR_Cliff_R");
        add(74, -6, "DR_Cliff_BR");

        // === E. 上层跳跃路线：浮空岩台（1 格高平台族）===
        add(22, 2, "DR_Rock_TBL");
        add(23, 2, "DR_Rock_TB");
        add(24, 2, "DR_Rock_TBR");
        add(27, 4, "DR_Rock_TBL");
        add(28, 4, "DR_Rock_TB");
        add(29, 4, "DR_Rock_TBR");
        add(32, 4, "DR_Rock_TBL");
        add(33, 4, "DR_Rock_TB");
        add(34, 4, "DR_Rock_TBR");
        add(37, 6, "DR_Rock_TBL");
        add(40, 6, "DR_Rock_TB");
        add(42, 6, "DR_Rock_TBR");

        // === F. 战斗区掩体岩台 ===
        add(46, 2, "DR_Rock_TBL");
        add(47, 2, "DR_Rock_TB");
        add(48, 2, "DR_Rock_TBR");
        add(57, 2, "DR_Rock_TBL");
        add(58, 2, "DR_Rock_TB");
        add(59, 2, "DR_Rock_TBR");

        return L;
    }

    // ---------------------------------------------------------------- 装饰摆放表
    private class Deco
    {
        public string Sub, Name; public int x, y;
        public Deco(string sub, string name, int x, int y) { Sub = sub; Name = name; this.x = x; this.y = y; }
    }

    /// <summary>装饰一律放在「地表顶面行 + 1」的单元格里（底中 pivot + tileAnchor(0.5,0) → 底边正好贴地表）。
    /// 尺寸按各装饰块实际像素（已实测）挑选，同一区段左右错开，避免互相压盖。</summary>
    private static List<Deco> Decos()
    {
        var L = new List<Deco>();
        // 起始区（地表行 0 → 装饰行 1）
        L.Add(new Deco("Plants", "Plants_00", -7, 1));    // 0.8u
        L.Add(new Deco("Rocks", "Rocks_08", -4, 1));      // 2.1u
        L.Add(new Deco("Cactus", "cactus_00", -1, 1));    // 1.0u
        L.Add(new Deco("Props", "Props_00", 3, 1));       // 2.0u
        L.Add(new Deco("Trees", "Trees_07", 7, 1));       // 1.4u × 2.3u
        L.Add(new Deco("Plants", "Plants_13", 11, 1));    // 1.2u
        // 高低差台地（地表行 2 → 装饰行 3）
        L.Add(new Deco("Plants", "Plants_22", 13, 3));    // 1.6u
        L.Add(new Deco("Cactus", "cactus_01", 16, 3));    // 1.0u
        L.Add(new Deco("Trees", "Trees_05", 19, 3));      // 1.7u × 2.4u
        // 上层路线终点岩台（岩台行 6 → 装饰行 7）＝ 探索点
        L.Add(new Deco("Props", "Props_03", 39, 7));      // 1.5u
        // 战斗区（地表行 0 → 装饰行 1；避开 x45..48 / x57..59 掩体岩台上方）
        L.Add(new Deco("Rocks", "Rocks_01", 50, 1));      // 3.8u
        L.Add(new Deco("Props", "Props_05", 55, 1));      // 0.8u
        L.Add(new Deco("Cactus", "cactus_00", 61, 1));    // 1.0u
        L.Add(new Deco("Plants", "Plants_26", 63, 1));    // 1.5u
        // 撤离区（地表行 0 → 装饰行 1）
        L.Add(new Deco("Props", "Props_04", 67, 1));      // 1.2u
        L.Add(new Deco("Trees", "Trees_06", 70, 1));      // 0.8u × 2.5u
        L.Add(new Deco("Plants", "Plants_40", 73, 1));    // 1.0u
        return L;
    }

    // ---------------------------------------------------------------- 生成场景
    [MenuItem("Tools/生成荒漠边境Demo场景")]
    public static void Build()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            Debug.LogWarning("[DesertDemo] 用户取消，未执行。");
            return;
        }

        var sandRT = AssetDatabase.LoadAssetAtPath<RuleTile>(RTSandPath);
        var cliffRT = AssetDatabase.LoadAssetAtPath<RuleTile>(RTCliffPath);
        var rockRT = AssetDatabase.LoadAssetAtPath<RuleTile>(RTRockPath);
        if (sandRT == null || cliffRT == null || rockRT == null)
        {
            Debug.LogError("[DesertDemo] 荒漠 RuleTile 缺失，请先跑 Tools/接入荒漠地形瓦片集。");
            return;
        }
        if (AssetDatabase.LoadAssetAtPath<Tile>(TileDir + "Trees/Trees_00.asset") == null)
        {
            Debug.LogError("[DesertDemo] 荒漠装饰 Tile 缺失，请先跑 Tools/接入荒漠装饰与背景。");
            return;
        }

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        int groundLayer = LayerMask.NameToLayer("Ground");
        if (groundLayer < 0) { Debug.LogWarning("[DesertDemo] 找不到 Ground 层，回退 Default。"); groundLayer = 0; }
        bool hasGroundSort = HasSortingLayer("Ground");
        bool hasDecoSort = HasSortingLayer("deco");
        if (!hasGroundSort || !hasDecoSort) Debug.LogWarning("[DesertDemo] 缺少 Ground / deco 排序层，回退 Default。");

        // ---------- Grid ----------
        var gridGo = new GameObject("Grid");
        var grid = gridGo.AddComponent<Grid>();
        grid.cellSize = new Vector3(1f, 1f, 0f);
        grid.cellLayout = GridLayout.CellLayout.Rectangle;

        // ---------- Grid/Ground（地形：沙面 / 崖体 / 岩石同属一个 Tilemap，跨套语义按 NotThis）----------
        var groundGo = new GameObject("Ground");
        groundGo.transform.SetParent(gridGo.transform, false);
        groundGo.layer = groundLayer;
        var gm = groundGo.AddComponent<Tilemap>();
        var gr = groundGo.AddComponent<TilemapRenderer>();
        if (hasGroundSort) gr.sortingLayerName = "Ground";
        gr.sortingOrder = 0;
        groundGo.AddComponent<TilemapCollider2D>();

        // ---------- Grid/Decor（装饰：tileAnchor(0.5,0) 让底中 pivot 贴单元格底；无碰撞体）----------
        var decoGo = new GameObject("Decor");
        decoGo.transform.SetParent(gridGo.transform, false);
        var dm = decoGo.AddComponent<Tilemap>();
        var dr = decoGo.AddComponent<TilemapRenderer>();
        if (hasDecoSort) dr.sortingLayerName = "deco";
        dr.sortingOrder = 0;

        // ---------- 绘制地形 ----------
        // 主路线左段 x=-8..12：沙面顶 y=0，崖体 y=-6..-1
        Fill(gm, sandRT, -8, 12, BaseTop, BaseTop);
        Fill(gm, cliffRT, -8, 12, PitBottom, BaseTop - 1);
        // 高低差台地 x=13..20：沙面顶 y=2（抬升 2 格 = 悬崖），崖体 y=-6..1
        Fill(gm, sandRT, 13, 20, PlateauTop, PlateauTop);
        Fill(gm, cliffRT, 13, 20, PitBottom, PlateauTop - 1);
        // 主路线右段 x=21..74：沙面顶 y=0，崖体 y=-6..-1
        Fill(gm, sandRT, 21, 74, BaseTop, BaseTop);
        Fill(gm, cliffRT, 21, 74, PitBottom, BaseTop - 1);
        // 上层跳跃路线：4 段浮空岩台（1 格厚，脚下净空 → 1 格高平台族）
        foreach (var p in UpperRoute) Fill(gm, rockRT, p[0], p[1], p[2], p[2]);
        // 战斗区掩体岩台
        foreach (var p in CoverPlatforms) Fill(gm, rockRT, p[0], p[1], p[2], p[2]);
        gm.RefreshAllTiles();

        // ---------- 绘制装饰 ----------
        bool decoOk = true;
        foreach (var d in Decos())
        {
            string path = TileDir + d.Sub + "/" + d.Name + ".asset";
            var t = AssetDatabase.LoadAssetAtPath<Tile>(path);
            if (t == null) { Debug.LogError("[DesertDemo] 缺少装饰 Tile：" + path); decoOk = false; continue; }
            dm.SetTile(new Vector3Int(d.x, d.y, 0), t);
        }
        dm.RefreshAllTiles();
        if (decoOk) dm.tileAnchor = new Vector3(0.5f, 0f, 0f);
        dm.GetComponent<TilemapRenderer>().mode = TilemapRenderer.Mode.Chunk;

        // ---------- KR1 占位标记（战斗区 / 探索点 / 撤离点 / 敌人 / 物资）----------
        var markerRoot = new GameObject("ZoneMarkers");
        var white = MarkerSprite();
        if (white == null) Debug.LogWarning("[DesertDemo] 取不到内置白底 Sprite，占位标记将不可见（不影响地形与路线）。");
        MakeMarker(markerRoot.transform, white, "战斗区_A", new Vector3(55f, 3f, 0f), new Vector2(18f, 5f), new Color(0.90f, 0.22f, 0.18f, 0.18f));
        MakeMarker(markerRoot.transform, white, "探索点_A", new Vector3(40f, 7.6f, 0f), new Vector2(3f, 1.5f), new Color(1f, 0.84f, 0.20f, 0.55f));
        MakeMarker(markerRoot.transform, white, "撤离点_A", new Vector3(70f, 3f, 0f), new Vector2(5f, 4f), new Color(0.20f, 0.90f, 0.42f, 0.35f));
        MakeMarker(markerRoot.transform, white, "敌人占位_A", new Vector3(48f, 2f, 0f), new Vector2(1f, 2f), new Color(1f, 0.30f, 0.30f, 0.75f));
        MakeMarker(markerRoot.transform, white, "敌人占位_B", new Vector3(55f, 2f, 0f), new Vector2(1f, 2f), new Color(1f, 0.30f, 0.30f, 0.75f));
        MakeMarker(markerRoot.transform, white, "敌人占位_C", new Vector3(62f, 2f, 0f), new Vector2(1f, 2f), new Color(1f, 0.30f, 0.30f, 0.75f));
        MakeMarker(markerRoot.transform, white, "物资占位_A", new Vector3(52f, 1.9f, 0f), new Vector2(1f, 1f), new Color(0.30f, 0.80f, 1f, 0.75f));
        MakeMarker(markerRoot.transform, white, "物资占位_B", new Vector3(58f, 1.9f, 0f), new Vector2(1f, 1f), new Color(0.30f, 0.80f, 1f, 0.75f));

        // ---------- 四层荒漠视差背景（按「任意相机位都铺满」推导 tile 位置，不依赖任何既有场景）----------
        string parallaxMsg = BuildParallaxBackground();

        // ---------- Hero（自 TerrainTest 复制，站起始平台）----------
        var hero = ImportHero();
        float startX = -6f;
        if (hero != null) hero.transform.position = new Vector3(startX, 1.0f + HeroHalfHeight(hero), 0f);

        // ---------- 相机 ----------
        var camGo = new GameObject("Main Camera");
        var cam = camGo.AddComponent<Camera>();
        camGo.tag = "MainCamera";
        cam.orthographic = true;
        cam.orthographicSize = 5f;
        cam.backgroundColor = new Color(0.16f, 0.13f, 0.11f, 1f);
        cam.clearFlags = CameraClearFlags.SolidColor;
        camGo.transform.position = new Vector3(startX, 4f, -10f);
        var follow = camGo.AddComponent<CameraFollowPlayer>();
        follow.smoothSpeed = 0.08f;
        if (hero != null) follow.player = hero.transform;

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, ScenePath);
        Debug.Log("[DesertDemo] 已生成 " + ScenePath + "（地形 " + gm.GetUsedTilesCount() + " 格 + 装饰 " +
                  Decos().Count + " 处 + 8 个占位标记）。" + parallaxMsg);
    }

    private static void Fill(Tilemap tm, RuleTile rt, int x0, int x1, int y0, int y1)
    {
        for (int x = x0; x <= x1; x++)
            for (int y = y0; y <= y1; y++)
                tm.SetTile(new Vector3Int(x, y, 0), rt);
    }

    private static Sprite MarkerSprite()
    {
        var sp = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Background.psd");
        if (sp == null) sp = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
        return sp;
    }

    private static void MakeMarker(Transform parent, Sprite sp, string name, Vector3 pos, Vector2 size, Color color)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.position = pos;

        if (sp != null)
        {
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sp;
            sr.color = color;
            sr.sortingLayerName = HasSortingLayer("Gameplay") ? "Gameplay" : "Default";
            sr.sortingOrder = -10;                       // 在 Hero(order 10) 之后、Ground 之前
            Vector2 b = sp.bounds.size;
            go.transform.localScale = new Vector3(size.x / Mathf.Max(b.x, 0.0001f), size.y / Mathf.Max(b.y, 0.0001f), 1f);
        }

        var bc = go.AddComponent<BoxCollider2D>();
        bc.size = new Vector2(1f, 1f);                   // 随 localScale 缩放 → 得到 size 大小
        bc.isTrigger = true;
    }

    private static bool HasSortingLayer(string name)
    {
        foreach (var l in SortingLayer.layers) if (l.name == name) return true;
        return false;
    }

    // ---------------------------------------------------------------- 视差背景
    /// <summary>一层视差的参数。位置由「相机窗口 [6f-15-2, 87-78f] 必须被铺满」反推得到（见 BuildParallaxBackground 注释）。</summary>
    private class BgLayer
    {
        public string Name, Sprite, SortLayer; public int SortOrder;
        public float Factor, Scale, CenterX, CenterY;
        public BgLayer(string name, string sprite, string sortLayer, int sortOrder,
                       float factor, float scale, float cx, float cy)
        { Name = name; Sprite = sprite; SortLayer = sortLayer; SortOrder = sortOrder; Factor = factor; Scale = scale; CenterX = cx; CenterY = cy; }
    }

    /// <summary>
    /// 推导依据（相机：ortho=5 → 半高 5；16:9 → 半宽 9；地面顶面世界 y=1，故相机 y 恒为 4）。
    /// 相机 X ∈ [-6, 78]（关卡 x=-8..74，两侧各留 2 格）。
    /// 视差后一层的可见世界区间 = [a + fX, a + W + fX]，a 为该层最左 tile 左边缘的**编辑态**世界 x、W 为层总宽。
    /// 要求任意 X 都覆盖 [X-9, X+9] →  a ≤ 6f - 15（左端最严）且 a + W ≥ 87 - 78f（右端最严）。
    /// 本表在两侧各再留 2 格余量，单 tile 即可铺满（Sky 用 scale 2.2 放大，正好填满竖向窗口）。
    /// </summary>
    private static readonly BgLayer[] BgLayers =
    {
        // Sky: 1920x1080 → W=42.24 H=23.76, a=-11.06, cx=a+W/2=10.06；H 覆盖 -7.9..15.9 ⊃ 相机竖向窗口 -1..9
        new BgLayer("Sky",         "Sky",         "BG_Sky",  -3, 0.99f, 2.2f, 10.06f,  4.00f),
        // Cloud: 5024x880 → 50.24x8.8, a=-11.3, cx=13.82；云带落在 y 4~9
        new BgLayer("Cloud",       "Cloud",       "BG_Cloud",-2, 0.95f, 1.0f, 13.82f,  6.90f),
        // FarMountain: 5024x880, a=-11.6, cx=13.52；山体底 y=0（被地形遮住 y<1），山顶 ~5.7
        new BgLayer("FarMountain", "FarMountain", "BG_Far",  -1, 0.90f, 1.0f, 13.52f,  4.40f),
        // MidScene: 5104x768 → 51.04x7.68, a=-12.2, cx=13.32；中景城镇天际线占 y 1~3
        new BgLayer("MidScene",    "MidScene",    "BG_Mid",   0, 0.80f, 1.0f, 13.32f, -0.84f),
    };

    private static string BuildParallaxBackground()
    {
        float Z = -3.3f;
        var root = new GameObject("ParallaxBackground");
        root.transform.position = new Vector3(0f, 0f, Z);

        var sb = new StringBuilder();
        foreach (var L in BgLayers)
        {
            var sp = AssetDatabase.LoadAssetAtPath<Sprite>(EnvDir + L.Sprite + ".png");
            if (sp == null) { sb.Append("\n⚠ 荒漠背景贴图缺失：" + EnvDir + L.Sprite + ".png"); continue; }

            var layerGo = new GameObject(L.Name);
            layerGo.transform.SetParent(root.transform, false);
            layerGo.transform.position = new Vector3(L.CenterX, L.CenterY, Z);

            var p = layerGo.AddComponent<Parallax2D>();
            p.parallaxFactor = L.Factor;                       // Parallax2D.Start 会把当前 x 记为起始 x

            var tileGo = new GameObject("Tile0");
            tileGo.transform.SetParent(layerGo.transform, false);
            tileGo.transform.localPosition = Vector3.zero;
            tileGo.transform.localScale = new Vector3(L.Scale, L.Scale, 1f);
            var sr = tileGo.AddComponent<SpriteRenderer>();
            sr.sprite = sp;
            sr.sortingLayerName = HasSortingLayer(L.SortLayer) ? L.SortLayer : "Default";
            sr.sortingOrder = L.SortOrder;

            float w = sp.rect.width / sp.pixelsPerUnit * L.Scale;
            sb.Append("\n· " + L.Name.PadRight(12) + " f=" + L.Factor.ToString("F2") + " 覆盖x[" +
                      (L.CenterX - w * 0.5f).ToString("F2") + "," + (L.CenterX + w * 0.5f).ToString("F2") + "] 宽" + w.ToString("F1"));
        }
        return "\n视差背景（自建 4 层）：" + sb;
    }

    // ---------------------------------------------------------------- Hero
    private static float HeroHalfHeight(GameObject hero)
    {
        var cap = hero.GetComponent<CapsuleCollider2D>();
        return cap != null ? cap.size.y * hero.transform.localScale.y * 0.5f : 1.04f;
    }

    private static GameObject ImportHero()
    {
        if (!System.IO.File.Exists(HeroSourceScene)) { Debug.LogWarning("[DesertDemo] 找不到 " + HeroSourceScene + "，场景将没有 Hero。"); return null; }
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
            hero.transform.rotation = Quaternion.identity;
        }
        else Debug.LogWarning("[DesertDemo] " + HeroSourceScene + " 里没有 Hero。");
        EditorSceneManager.CloseScene(src, true);
        return hero;
    }

    // ---------------------------------------------------------------- 规则选择断言
    [MenuItem("Tools/校验荒漠边境规则选择")]
    public static void VerifySpriteSelection() { Debug.Log(Report()); }

    public static string Report()
    {
        var g = GameObject.Find("Grid/Ground");
        if (g == null) return "[DesertDemo] 当前场景没有 Grid/Ground。请先打开 " + ScenePath + "。";
        var tm = g.GetComponent<Tilemap>();

        int pass = 0, fail = 0;
        var sb = new StringBuilder();
        var hist = new Dictionary<string, int>();
        foreach (var s in Cases())
        {
            var sp = tm.GetSprite(new Vector3Int(s.x, s.y, 0));
            string got = sp != null ? sp.name : "<null>";
            bool ok = false;
            foreach (var e in s.expect.Split('|')) if (e == got) { ok = true; break; }
            if (ok) pass++;
            else { fail++; sb.Append("\n  FAIL (" + s.x + "," + s.y + ") 期望 " + s.expect + " 实得 " + got); }
            int c; hist[got] = hist.TryGetValue(got, out c) ? c + 1 : 1;
        }
        var hb = new StringBuilder();
        foreach (var kv in hist) hb.Append(kv.Key + "×" + kv.Value + " ");
        var tc = g.GetComponent<TilemapCollider2D>();
        return "[DesertDemo] 规则选择断言：通过 " + pass + " / 失败 " + fail + "（共 " + (pass + fail) + " 格）" + sb +
               "\n变体统计：" + hb + "\nGround collider bounds(Edit 模式为 0 属正常，需 Play 验证)=" + (tc != null ? tc.bounds.ToString() : "无") +
               "\n装饰 Tilemap=" + (GameObject.Find("Grid/Decor") != null ? "存在" : "缺失");
    }

    // ---------------------------------------------------------------- Play 模式实测
    [MenuItem("Tools/校验荒漠边境可达性（Play）")]
    public static void PlayProbeMenu() { Debug.Log(PlayProbe()); }

    public static string PlayProbe()
    {
        if (!Application.isPlaying) return "[DesertDemo] 未进入 Play 模式，物理未生效 —— 请先点 Play 再执行本校验。";

        var sb = new StringBuilder();
        int gl = LayerMask.NameToLayer("Ground");
        if (gl < 0) Debug.LogWarning("[DesertDemo] 找不到 Ground 层 —— 回退全层掩码。");
        int mask = gl >= 0 ? (1 << gl) : ~0;

        sb.Append("\n---- 1. 顶面射线采样 ----");
        sb.Append(RayRow("主路线左段(x-7..11)", -7, 11, 3.0f, 1.0f, mask));
        sb.Append(RayRow("高低差台地(x14..19)", 14, 19, 4.0f, 3.0f, mask));
        sb.Append(RayRow("上层P1(x22..24)", 22, 24, 5.0f, 3.0f, mask));
        sb.Append(RayRow("上层P2(x27..29)", 27, 29, 7.0f, 5.0f, mask));
        sb.Append(RayRow("上层P3(x32..34)", 32, 34, 7.0f, 5.0f, mask));
        sb.Append(RayRow("上层P4·探索点(x37..42)", 37, 42, 9.0f, 7.0f, mask));
        sb.Append(RayRow("战斗区地面(x50..56)", 50, 56, 3.0f, 1.0f, mask));
        sb.Append(RayRow("撤离区地面(x66..73)", 66, 73, 3.0f, 1.0f, mask));

        sb.Append("\n---- 2. 无碰撞漏洞（全关卡自上向下扫描）----");
        int miss = 0, total = 0; float minTop = float.MaxValue;
        for (float x = -7.5f; x <= 74.5f; x += 0.25f)
        {
            total++;
            var h = Physics2D.Raycast(new Vector2(x, 12f), Vector2.down, 40f, mask);
            if (h.collider == null) { miss++; if (miss <= 5) sb.Append("\n  HOLE @x=" + x.ToString("F2")); }
            else if (h.point.y < minTop) minTop = h.point.y;
        }
        sb.Append("\n扫描 " + total + " 条射线 miss=" + miss + "（最低命中 y=" + minTop.ToString("F3") + "）" +
                  (miss == 0 ? "  OK(全程无空洞)" : "  ✗"));

        sb.Append("\n---- 3. 跳跃能力实测（模拟 Hero 物理：上升 gravityScale 1.8 / 下落 ×2.5）----");
        float apex1 = SimApex(11f, false);
        float apex2 = SimApex(11f, true);
        sb.Append("\n满蓄力单跳顶点 = " + apex1.ToString("F3") + " 格（minJumpForce 6 → " + SimApex(6f, false).ToString("F3") +
                  " 格）；加空中二段跳 = " + apex2.ToString("F3") + " 格");

        sb.Append("\n---- 4. 可达性断言（逐跳：上升高度 / 水平跨距 vs 实测能力）----");
        sb.Append(Hop("主路线地面 → 上层P1", 2.0f, 1.0f));
        sb.Append(Hop("上层P1 → 上层P2", 2.0f, 2.0f));
        sb.Append(Hop("上层P2 → 上层P3", 0.0f, 2.0f));
        sb.Append(Hop("上层P3 → 上层P4(探索点)", 2.0f, 2.0f));
        sb.Append(Hop("主路线地面 → 高低差台地", 2.0f, 0.5f));

        sb.Append("\n---- 5. Hero / 相机 ----");
        var hero = GameObject.Find("Hero");
        if (hero != null)
        {
            var rb = hero.GetComponent<Rigidbody2D>();
            var gc = hero.transform.Find("GroundCheck");
            bool grounded = gc != null && Physics2D.OverlapCircle(gc.position, 0.15f, mask) != null;
            sb.Append("\nHero pos=" + hero.transform.position.ToString("F3") + " vy=" + (rb != null ? rb.velocity.y.ToString("F3") : "-") + " grounded=" + grounded);
        }
        else sb.Append("\nHero 未找到");
        var cam = Camera.main;
        sb.Append("\nCamera=" + (cam != null ? cam.transform.position.ToString("F3") + " ortho=" + cam.orthographicSize : "无"));

        sb.Append("\n---- 6. 视差背景铺满断言（相机 X∈[-6,78]，视窗 [X-9,X+9]）----");
        sb.Append(ParallaxCoverage(cam));

        sb.Append("\n---- 7. 占位标记 ----");
        var mr = GameObject.Find("ZoneMarkers");
        if (mr == null) sb.Append("\n未找到 ZoneMarkers");
        else
        {
            sb.Append("\n" + mr.transform.childCount + " 个：");
            foreach (Transform c in mr.transform)
                sb.Append(c.name + "(" + (c.GetComponent<Collider2D>() != null ? "trigger OK" : "无碰撞") + ") ");
        }

        return "[DesertDemo Play] " + sb;
    }

    /// <summary>从运行态反推每一层的「编辑态」左右边缘（Parallax2D：层 x = cx + 相机X·f），
    /// 再对相机 X 采样，断言视窗 [X-9, X+9] 始终被该层覆盖。</summary>
    private static string ParallaxCoverage(Camera cam)
    {
        var root = GameObject.Find("ParallaxBackground");
        if (root == null) return "\n未找到 ParallaxBackground";
        float camX = cam != null ? cam.transform.position.x : 0f;
        const float halfW = 9f;

        var sb = new StringBuilder();
        for (int i = 0; i < root.transform.childCount; i++)
        {
            var layer = root.transform.GetChild(i);
            var p = layer.GetComponent<Parallax2D>();
            var sr = layer.GetComponentInChildren<SpriteRenderer>();
            if (p == null || sr == null) { sb.Append("\n  " + layer.name + " 缺 Parallax2D/SpriteRenderer"); continue; }

            float f = p.parallaxFactor;
            float a = sr.bounds.min.x - camX * f;      // 编辑态左边缘
            float b = sr.bounds.max.x - camX * f;      // 编辑态右边缘
            bool ok = true;
            float worst = 0f;
            for (float X = -6f; X <= 78f; X += 2f)
            {
                // 覆盖条件：层左缘 ≤ 视窗左缘 且 层右缘 ≥ 视窗右缘。
                // 「伸出视窗之外」是允许的（不算缺口），故缺口 = 两侧的正向不足量。
                float gapL = (a + f * X) - (X - halfW);
                float gapR = (X + halfW) - (b + f * X);
                float gap = Mathf.Max(gapL, gapR);
                if (gap > 0f) { ok = false; if (gap > worst) worst = gap; }
            }
            sb.Append("\n  " + layer.name.PadRight(12) + " f=" + f.ToString("F2") + " 编辑态[" +
                      a.ToString("F2") + "," + b.ToString("F2") + "] 宽" + (b - a).ToString("F1") +
                      (ok ? "  全程铺满 OK" : "  ✗ 最大缺口 " + worst.ToString("F2")));
        }
        return sb.ToString();
    }

    private static string RayRow(string name, int x0, int x1, float fromY, float expectTop, int mask)
    {
        int hit = 0, miss = 0; float minY = float.MaxValue, maxY = float.MinValue;
        var pts = new List<float>();
        for (int c = x0; c <= x1; c++) { pts.Add(c + 0.02f); pts.Add(c + 0.5f); pts.Add(c + 0.98f); }
        foreach (var x in pts)
        {
            var h = Physics2D.Raycast(new Vector2(x, fromY), Vector2.down, 40f, mask);
            if (h.collider == null) { miss++; continue; }
            hit++; if (h.point.y < minY) minY = h.point.y; if (h.point.y > maxY) maxY = h.point.y;
        }
        bool ok = miss == 0 && Mathf.Abs(maxY - expectTop) < 0.03f;
        return "\n" + name + " hit=" + hit + " miss=" + miss + " topY[" + (hit > 0 ? minY.ToString("F3") : "-") + "," +
               (hit > 0 ? maxY.ToString("F3") : "-") + "] 期望=" + expectTop.ToString("F3") + (ok ? "  OK" : "  ✗");
    }

    /// <summary>模拟 Hero 的跳跃：上升 gravityScale 1.8、下落 ×2.5；airJump=true 时在顶点追加 airJumpForce 9。</summary>
    private static float SimApex(float v0, bool airJump)
    {
        var old = Physics2D.simulationMode;
        GameObject go = null;
        try
        {
            Physics2D.simulationMode = SimulationMode2D.Script;
            go = new GameObject("__JumpProbe");
            go.transform.position = Vector3.zero;
            var rb = go.AddComponent<Rigidbody2D>();
            rb.bodyType = RigidbodyType2D.Dynamic;
            rb.gravityScale = 1.8f;
            rb.freezeRotation = true;
            rb.velocity = new Vector2(0f, v0);

            float maxY = 0f, dt = 1f / 120f;
            bool airDone = false;
            for (int i = 0; i < 900; i++)
            {
                Physics2D.Simulate(dt);
                if (go.transform.position.y > maxY) maxY = go.transform.position.y;
                if (airJump && !airDone && rb.velocity.y <= 0f) { airDone = true; rb.velocity = new Vector2(0f, 9f); rb.gravityScale = 1.8f; continue; }
                rb.gravityScale = rb.velocity.y > 0f ? 1.8f : 1.8f * 2.5f;
                if ((airDone || !airJump) && rb.velocity.y <= 0f && rb.gravityScale > 1.8f && i > 4) break;
            }
            return maxY;
        }
        finally
        {
            if (go != null) Object.Destroy(go);
            Physics2D.simulationMode = old;
        }
    }

    /// <summary>单跳水平可达性：以 walkSpeed 起跳、上升 1.8 / 下落 ×2.5，统计「高于 rise 期间」能达到的最大水平位移。</summary>
    private static float SimHorizontalReach(float vx, float rise)
    {
        var old = Physics2D.simulationMode;
        GameObject go = null;
        try
        {
            Physics2D.simulationMode = SimulationMode2D.Script;
            go = new GameObject("__HopProbe");
            go.transform.position = Vector3.zero;
            var rb = go.AddComponent<Rigidbody2D>();
            rb.bodyType = RigidbodyType2D.Dynamic;
            rb.gravityScale = 1.8f;
            rb.freezeRotation = true;
            rb.velocity = new Vector2(vx, 11f);

            float maxX = 0f, dt = 1f / 120f;
            for (int i = 0; i < 900; i++)
            {
                Physics2D.Simulate(dt);
                var p = go.transform.position;
                rb.gravityScale = rb.velocity.y > 0f ? 1.8f : 1.8f * 2.5f;
                if (p.y >= rise && p.x > maxX) maxX = p.x;
                if (rb.velocity.y <= 0f && p.y < rise) break;
            }
            return maxX;
        }
        finally
        {
            if (go != null) Object.Destroy(go);
            Physics2D.simulationMode = old;
        }
    }

    private static string Hop(string name, float rise, float gap)
    {
        float apex = SimApex(11f, false);
        float reach = SimHorizontalReach(7f, rise);      // 用走速 7 保守评估（跑速 11 只会更远）
        bool ok = rise <= apex - 0.15f && reach >= gap;
        return "\n" + name + " 上升=" + rise.ToString("F1") + " 跨距=" + gap.ToString("F1") +
               " → 实测顶点=" + apex.ToString("F2") + " 跨距能力=" + reach.ToString("F2") + (ok ? "  OK" : "  ✗");
    }
}
