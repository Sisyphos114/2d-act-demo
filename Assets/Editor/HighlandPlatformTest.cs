using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

/// <summary>
/// M04-2 / M04-3 / M04-5：岩石平台测试场景生成 + 规则选择断言 + Play 模式物理实测。
///
/// 菜单：
///   Tools/生成岩石平台测试场景   —— 新建 Assets/Scenes/Highland_Platform_Test.unity
///   Tools/校验岩石平台规则选择   —— 逐格断言 RT_RockTerrain 实际选中的 Sprite（需先打开该场景）
///   Tools/校验岩石平台碰撞（Play）—— 【必须先进入 Play 模式】射线采样 + 单向平台穿透/承托实测
///
/// 场景内容：
///   Grid/Ground          —— RT_RockTerrain 的 8 形状回归（单格 / 直线 / 岩柱 / 凸台 / 崖壁 / 凹槽内角 / T 口 / 十字口）
///                           + 岩石上叠草地（跨 RuleTile 语义验证）
///                           + 短 / 中 / 长三档平台 + 三级石阶（M04-2）
///   Grid/OneWayPlatform  —— 单向平台（PlatformEffector2D + CompositeCollider2D，M04-3）
///   Interactables/       —— 可破坏岩石 / 洞口 / 藤蔓锚点占位（TerrainFeature 接口预留，M04-4）
///   Hero                 —— 由 TerrainTest.unity 复制一份（不改源场景），站在长平台上
///
/// 【不会】改动既有场景与贴图。
/// </summary>
public static class HighlandPlatformTest
{
    public const string ScenePath = "Assets/Scenes/Highland_Platform_Test.unity";
    private const string HeroSourceScene = "Assets/Scenes/TerrainTest.unity";
    private const string RockRTPath = "Assets/Art/Tiles/RT_RockTerrain.asset";
    private const string GrassRTPath = "Assets/Art/Tiles/RT_GrassSurface.asset";
    private const string TileDir = "Assets/Art/Tiles/TileAssets/DeepBlue/";

    private const int TM_ROCK = 0;    // Grid/Ground 上，用 RT_RockTerrain 绘制
    private const int TM_GRASS = 1;   // Grid/Ground 上，用 RT_GrassSurface 绘制
    private const int TM_ONEWAY = 2;  // Grid/OneWayPlatform 上，用 RT_RockTerrain 绘制

    private const string FILL = "DB_Rock|DB_Rock_2";
    private const string RTC = "DB_Rock_TC|DB_Rock_TC2";
    private const string GC = "DB_Grass_C|DB_Grass_C2";

    private struct Spec
    {
        public int x, y, tm; public string expect;
        public Spec(int x, int y, int tm, string e) { this.x = x; this.y = y; this.tm = tm; this.expect = e; }
    }

    // ---------------------------------------------------------------- 用例表
    private static List<Spec> Cases()
    {
        var L = new List<Spec>();
        System.Action<int, int, int, string> add = delegate (int x, int y, int tm, string e) { L.Add(new Spec(x, y, tm, e)); };

        // ================= A. 岩石 8 形状回归 =================
        // S1 孤立单格
        add(0, 0, TM_ROCK, "DB_Rock_S");

        // S2 1 格高直线 6 宽（顶亮棱 + 底收边）
        add(3, 0, TM_ROCK, "DB_Rock_TBL"); add(8, 0, TM_ROCK, "DB_Rock_TBR");
        for (int x = 4; x <= 7; x++) add(x, 0, TM_ROCK, "DB_Rock_TB");

        // S3 1 格宽岩柱 3 格高（x=12，避开 E 段单向平台所在的 x=0..11）
        add(12, 0, TM_ROCK, "DB_Rock_S");    // 柱底格（规则 1 不约束 U → 命中孤立单格收边）
        add(12, 1, TM_ROCK, "DB_Rock_V");
        add(12, 2, TM_ROCK, "DB_Rock_T");

        // S4 2 格高凸台 3 宽
        add(14, 1, TM_ROCK, "DB_Rock_TL"); add(15, 1, TM_ROCK, RTC); add(16, 1, TM_ROCK, "DB_Rock_TR");
        add(14, 0, TM_ROCK, "DB_Rock_BL"); add(15, 0, TM_ROCK, "DB_Rock_B"); add(16, 0, TM_ROCK, "DB_Rock_BR");

        // S5 3 格高崖壁 3 宽（左右侧壁 + 内部填充）
        add(19, 2, TM_ROCK, "DB_Rock_TL"); add(20, 2, TM_ROCK, RTC); add(21, 2, TM_ROCK, "DB_Rock_TR");
        add(19, 1, TM_ROCK, "DB_Rock_L"); add(20, 1, TM_ROCK, FILL); add(21, 1, TM_ROCK, "DB_Rock_R");
        add(19, 0, TM_ROCK, "DB_Rock_BL"); add(20, 0, TM_ROCK, "DB_Rock_B"); add(21, 0, TM_ROCK, "DB_Rock_BR");

        // S6 凹槽 / 内角：2 格高台面挖掉 1 格凹口 (26,0)
        add(24, 1, TM_ROCK, "DB_Rock_TL"); add(25, 1, TM_ROCK, RTC);
        add(26, 1, TM_ROCK, "DB_Rock_TB");   // 凹口底面：上下皆空 → 顶亮棱 + 底收边
        add(27, 1, TM_ROCK, RTC); add(28, 1, TM_ROCK, "DB_Rock_TR");
        add(24, 0, TM_ROCK, "DB_Rock_BL"); add(25, 0, TM_ROCK, "DB_Rock_BR");   // 25,0 的右邻 = 凹口(26,0) 空缺 → 是底右角而非底边
        add(27, 0, TM_ROCK, "DB_Rock_BL"); add(28, 0, TM_ROCK, "DB_Rock_BR");

        // S7 T 口：横条 x=32..36 y=0 + 竖柱 x=34 y=1..2
        add(34, 2, TM_ROCK, "DB_Rock_T"); add(34, 1, TM_ROCK, "DB_Rock_V"); add(34, 0, TM_ROCK, "DB_Rock_B");
        add(32, 0, TM_ROCK, "DB_Rock_TBL"); add(33, 0, TM_ROCK, "DB_Rock_TB");
        add(35, 0, TM_ROCK, "DB_Rock_TB"); add(36, 0, TM_ROCK, "DB_Rock_TBR");

        // S8 十字口：横条 x=40..44 y=1 + 竖柱 x=42 y=0..2
        add(42, 2, TM_ROCK, "DB_Rock_T"); add(42, 1, TM_ROCK, FILL); add(42, 0, TM_ROCK, "DB_Rock_S");
        add(40, 1, TM_ROCK, "DB_Rock_TBL"); add(41, 1, TM_ROCK, "DB_Rock_TB");
        add(43, 1, TM_ROCK, "DB_Rock_TB"); add(44, 1, TM_ROCK, "DB_Rock_TBR");

        // ================= B. 岩石上叠草地（跨 RuleTile 语义 + 已知取舍） =================
        add(48, 0, TM_GRASS, "DB_Grass_L"); add(49, 0, TM_GRASS, GC); add(50, 0, TM_GRASS, GC); add(51, 0, TM_GRASS, "DB_Grass_R");
        add(48, -1, TM_ROCK, "DB_Rock_TL"); add(49, -1, TM_ROCK, RTC); add(50, -1, TM_ROCK, RTC); add(51, -1, TM_ROCK, "DB_Rock_TR");
        add(48, -2, TM_ROCK, "DB_Rock_L"); add(49, -2, TM_ROCK, FILL); add(50, -2, TM_ROCK, FILL); add(51, -2, TM_ROCK, "DB_Rock_R");
        add(48, -3, TM_ROCK, "DB_Rock_BL"); add(49, -3, TM_ROCK, "DB_Rock_B"); add(50, -3, TM_ROCK, "DB_Rock_B"); add(51, -3, TM_ROCK, "DB_Rock_BR");

        // ================= C. 短 / 中 / 长平台（M04-2） =================
        // 短平台 2×2 @ y=4..5
        add(54, 5, TM_ROCK, "DB_Rock_TL"); add(55, 5, TM_ROCK, "DB_Rock_TR");
        add(54, 4, TM_ROCK, "DB_Rock_BL"); add(55, 4, TM_ROCK, "DB_Rock_BR");
        // 中平台 5×2 @ y=2..3
        add(58, 3, TM_ROCK, "DB_Rock_TL"); for (int x = 59; x <= 61; x++) add(x, 3, TM_ROCK, RTC); add(62, 3, TM_ROCK, "DB_Rock_TR");
        add(58, 2, TM_ROCK, "DB_Rock_BL"); for (int x = 59; x <= 61; x++) add(x, 2, TM_ROCK, "DB_Rock_B"); add(62, 2, TM_ROCK, "DB_Rock_BR");
        // 长平台 10×3 @ y=-1..1
        add(65, 1, TM_ROCK, "DB_Rock_TL"); for (int x = 66; x <= 73; x++) add(x, 1, TM_ROCK, RTC); add(74, 1, TM_ROCK, "DB_Rock_TR");
        add(65, 0, TM_ROCK, "DB_Rock_L"); for (int x = 66; x <= 73; x++) add(x, 0, TM_ROCK, FILL); add(74, 0, TM_ROCK, "DB_Rock_R");
        add(65, -1, TM_ROCK, "DB_Rock_BL"); for (int x = 66; x <= 73; x++) add(x, -1, TM_ROCK, "DB_Rock_B"); add(74, -1, TM_ROCK, "DB_Rock_BR");

        // ================= D. 三级石阶（M04-2）x=77..82，实心台阶自左向右升 =================
        // 台阶面 y=0 x=77..78 → y=1 x=79..80 → y=2 x=81..82，下方实心填到 y=-2
        add(81, 2, TM_ROCK, "DB_Rock_TL"); add(82, 2, TM_ROCK, "DB_Rock_TR");
        add(79, 1, TM_ROCK, "DB_Rock_TL"); add(80, 1, TM_ROCK, RTC);
        add(81, 1, TM_ROCK, FILL);          add(82, 1, TM_ROCK, "DB_Rock_R");
        add(77, 0, TM_ROCK, "DB_Rock_TL"); add(78, 0, TM_ROCK, RTC);
        add(79, 0, TM_ROCK, FILL); add(80, 0, TM_ROCK, FILL); add(81, 0, TM_ROCK, FILL); add(82, 0, TM_ROCK, "DB_Rock_R");
        add(77, -1, TM_ROCK, "DB_Rock_L");
        for (int x = 78; x <= 81; x++) add(x, -1, TM_ROCK, FILL);
        add(82, -1, TM_ROCK, "DB_Rock_R");
        add(77, -2, TM_ROCK, "DB_Rock_BL");
        for (int x = 78; x <= 81; x++) add(x, -2, TM_ROCK, "DB_Rock_B");
        add(82, -2, TM_ROCK, "DB_Rock_BR");

        // ================= E. 单向平台（独立 Tilemap，1 格高 12 宽 @ y=3） =================
        add(0, 3, TM_ONEWAY, "DB_Rock_TBL"); for (int x = 1; x <= 10; x++) add(x, 3, TM_ONEWAY, "DB_Rock_TB"); add(11, 3, TM_ONEWAY, "DB_Rock_TBR");

        return L;
    }

    // ---------------------------------------------------------------- 生成场景
    [MenuItem("Tools/生成岩石平台测试场景")]
    public static void Build()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            Debug.LogWarning("[PlatformTest] 用户取消，未执行。");
            return;
        }

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        var rockRT = AssetDatabase.LoadAssetAtPath<RuleTile>(RockRTPath);
        var grassRT = AssetDatabase.LoadAssetAtPath<RuleTile>(GrassRTPath);
        if (rockRT == null || grassRT == null)
        {
            Debug.LogError("[PlatformTest] RuleTile 缺失，请先跑 Tools/接入岩石地形瓦片集 与 Tools/接入DeepBlue地形瓦片集。");
            return;
        }

        var gridGo = new GameObject("Grid");
        var grid = gridGo.AddComponent<Grid>();
        grid.cellSize = new Vector3(1f, 1f, 0f);
        grid.cellLayout = GridLayout.CellLayout.Rectangle;

        int groundLayer = LayerMask.NameToLayer("Ground");
        if (groundLayer < 0) { Debug.LogWarning("[PlatformTest] 找不到 Ground 层，回退 Default。"); groundLayer = 0; }
        bool hasGroundSort = HasSortingLayer("Ground");
        if (!hasGroundSort) Debug.LogWarning("[PlatformTest] 找不到 Ground 排序层，回退 Default。");

        // ---------- Grid/Ground ----------
        var groundGo = new GameObject("Ground");
        groundGo.transform.SetParent(gridGo.transform, false);
        groundGo.layer = groundLayer;
        var gm = groundGo.AddComponent<Tilemap>();
        var gr = groundGo.AddComponent<TilemapRenderer>();
        if (hasGroundSort) gr.sortingLayerName = "Ground";
        gr.sortingOrder = 0;
        groundGo.AddComponent<TilemapCollider2D>();

        // ---------- Grid/OneWayPlatform（单向平台）----------
        // 注：碰撞组件延后到【绘制之后】再加，且顺序必须是 Rigidbody2D → CompositeCollider2D → TilemapCollider2D。
        // 反序（先加 TilemapCollider2D 再加 CompositeCollider2D）时 CompositeCollider2D 在场景加载后
        // 不会注册 TilemapCollider2D 的形状 → pathCount=0 → 单向平台完全没有碰撞体（实测 Play 模式复现）。
        var owGo = new GameObject("OneWayPlatform");
        owGo.transform.SetParent(gridGo.transform, false);
        owGo.layer = groundLayer;
        var owm = owGo.AddComponent<Tilemap>();
        var owr = owGo.AddComponent<TilemapRenderer>();
        if (hasGroundSort) owr.sortingLayerName = "Ground";
        owr.sortingOrder = 0;

        // ---------- 绘制 ----------
        foreach (var s in Cases())
        {
            TileBase t;
            if (s.tm == TM_ROCK) t = rockRT;
            else if (s.tm == TM_GRASS) t = grassRT;
            else
            {
                string sp = s.expect.Split('|')[0];
                t = AssetDatabase.LoadAssetAtPath<Tile>(TileDir + "Tile_" + sp + ".asset");
                if (t == null) { Debug.LogError("[PlatformTest] 缺少 Tile 资源 " + sp); return; }
            }
            if (s.tm == TM_ONEWAY) owm.SetTile(new Vector3Int(s.x, s.y, 0), t);
            else gm.SetTile(new Vector3Int(s.x, s.y, 0), t);
        }
        gm.RefreshAllTiles();
        owm.RefreshAllTiles();

        // ---------- 单向平台碰撞组件（顺序敏感，见上）----------
        var owRb = owGo.AddComponent<Rigidbody2D>();
        owRb.bodyType = RigidbodyType2D.Static;
        var owComp = owGo.AddComponent<CompositeCollider2D>();
        owComp.geometryType = CompositeCollider2D.GeometryType.Outlines;
        owComp.generationType = CompositeCollider2D.GenerationType.Synchronous;
        owComp.usedByEffector = true;
        var owTc = owGo.AddComponent<TilemapCollider2D>();
        owTc.usedByComposite = true;
        var owEff = owGo.AddComponent<PlatformEffector2D>();
        owEff.useOneWay = true;
        owEff.useOneWayGrouping = true;
        owEff.surfaceArc = 170f;
        owEff.rotationalOffset = 0f;
        owEff.useColliderMask = true;
        owEff.colliderMask = ~0;
        var owFeat = owGo.AddComponent<TerrainFeature>();
        owFeat.kind = TerrainFeatureKind.OneWayPlatform;

        // ---------- Interactables（M04-4 接口预留占位：只有 trigger 碰撞体，无渲染、无逻辑）----------
        var ip = new GameObject("Interactables");
        MakeFeature(ip.transform, "可破坏岩石_A", TerrainFeatureKind.BreakableRock, new Vector3(54.5f, 6.5f, 0f), new Vector2(1.5f, 1f));   // 短平台顶
        MakeFeature(ip.transform, "洞口_A", TerrainFeatureKind.CaveMouth, new Vector3(59.5f, 5f, 0f), new Vector2(1f, 2f));                  // 中平台顶
        MakeFeature(ip.transform, "藤蔓锚点_A", TerrainFeatureKind.VineAnchor, new Vector3(67f, 2.2f, 0f), new Vector2(0.4f, 0.4f));          // 长平台顶

        // ---------- Hero（站在长平台顶：cell y=1 → 世界顶面 2.0）----------
        var hero = ImportHero(2.0f);
        if (hero != null) hero.transform.position = new Vector3(69f, 2.0f + HeroHalfHeight(hero), 0f);

        // ---------- 相机 ----------
        var camGo = new GameObject("Main Camera");
        var cam = camGo.AddComponent<Camera>();
        camGo.tag = "MainCamera";
        cam.orthographic = true;
        cam.orthographicSize = 5f;
        cam.backgroundColor = new Color(0.09f, 0.11f, 0.15f, 1f);
        cam.clearFlags = CameraClearFlags.SolidColor;
        camGo.transform.position = new Vector3(69f, 4f, -10f);
        var follow = camGo.AddComponent<CameraFollowPlayer>();
        if (hero != null) follow.player = hero.transform;

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, ScenePath);
        Debug.Log("[PlatformTest] 已生成 " + ScenePath + "（" + Cases().Count + " 格用例 + 单向平台 + 3 个交互占位）。");
    }

    private static float HeroHalfHeight(GameObject hero)
    {
        var cap = hero.GetComponent<CapsuleCollider2D>();
        return cap != null ? cap.size.y * hero.transform.localScale.y * 0.5f : 1.04f;
    }

    private static void MakeFeature(Transform parent, string name, TerrainFeatureKind kind, Vector3 pos, Vector2 size)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.position = pos;
        var f = go.AddComponent<TerrainFeature>();   // 禁止用 ?? —— Unity 伪 null
        f.kind = kind;
        var bc = go.AddComponent<BoxCollider2D>();
        bc.size = size;
        bc.isTrigger = true;
    }

    private static GameObject ImportHero(float groundTopY)
    {
        if (!System.IO.File.Exists(HeroSourceScene)) { Debug.LogWarning("[PlatformTest] 找不到 " + HeroSourceScene + "，场景将没有 Hero。"); return null; }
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
            hero.transform.position = new Vector3(2f, groundTopY + HeroHalfHeight(hero), 0f);
            hero.transform.rotation = Quaternion.identity;
        }
        else Debug.LogWarning("[PlatformTest] " + HeroSourceScene + " 里没有 Hero。");
        EditorSceneManager.CloseScene(src, true);
        return hero;
    }

    private static bool HasSortingLayer(string name)
    {
        foreach (var l in SortingLayer.layers) if (l.name == name) return true;
        return false;
    }

    // ---------------------------------------------------------------- 规则选择断言
    [MenuItem("Tools/校验岩石平台规则选择")]
    public static void VerifySpriteSelection() { Debug.Log(Report()); }

    public static string Report()
    {
        var maps = new Dictionary<int, Tilemap>();
        var g = GameObject.Find("Grid/Ground"); if (g != null) maps[TM_ROCK] = maps[TM_GRASS] = g.GetComponent<Tilemap>();
        var o = GameObject.Find("Grid/OneWayPlatform"); if (o != null) maps[TM_ONEWAY] = o.GetComponent<Tilemap>();
        if (maps.Count == 0) return "[PlatformTest] 当前场景没有 Grid/Ground Tilemap。";

        int pass = 0, fail = 0;
        var sb = new StringBuilder();
        var hist = new Dictionary<string, int>();
        foreach (var s in Cases())
        {
            Tilemap tm;
            if (!maps.TryGetValue(s.tm, out tm) || tm == null) { fail++; sb.Append("\n  FAIL (" + s.x + "," + s.y + ") 找不到 Tilemap"); continue; }
            var sp = tm.GetSprite(new Vector3Int(s.x, s.y, 0));
            string got = sp != null ? sp.name : "<null>";
            bool ok = false;
            foreach (var e in s.expect.Split('|')) if (e == got) { ok = true; break; }
            if (ok) pass++;
            else { fail++; sb.Append("\n  FAIL " + (s.tm == TM_ONEWAY ? "[单向]" : "[地面]") + " (" + s.x + "," + s.y + ") 期望 " + s.expect + " 实得 " + got); }
            int c; hist[got] = hist.TryGetValue(got, out c) ? c + 1 : 1;
        }
        var hb = new StringBuilder();
        foreach (var kv in hist) hb.Append(kv.Key + "×" + kv.Value + " ");
        string extra = "";
        var groundGo = GameObject.Find("Grid/Ground");
        if (groundGo != null)
        {
            var tc = groundGo.GetComponent<TilemapCollider2D>();
            extra += "\nGround collider bounds=" + (tc != null ? tc.bounds.ToString() : "无");
        }
        return "[PlatformTest] 规则选择断言：通过 " + pass + " / 失败 " + fail + "（共 " + (pass + fail) + " 格）" + sb +
               "\n变体统计：" + hb + extra;
    }

    // ---------------------------------------------------------------- Play 模式物理实测
    [MenuItem("Tools/校验岩石平台碰撞（Play）")]
    public static void PlayProbeMenu() { Debug.Log(PlayProbe()); }

    /// <summary>【必须在 Play 模式执行】射线采样 + 单向平台穿透/承托实测 + Hero 状态。</summary>
    public static string PlayProbe()
    {
        if (!Application.isPlaying) return "[PlatformTest] 未进入 Play 模式，物理未生效 —— 请先点 Play 再执行本校验。";

        var sb = new StringBuilder();
        int gl = LayerMask.NameToLayer("Ground");
        if (gl < 0) { Debug.LogWarning("[PlatformTest] 找不到 Ground 层 —— 回退全层掩码。"); }
        int groundMask = gl >= 0 ? (1 << gl) : ~0;

        // ---- 1. 各平台顶面：自平台顶面【之上】向下射线采样（fromY 必须高于顶面，否则起射点落在方块内部）----
        sb.Append(RayRow("短平台(x54..55)", 54, 55, 7.0f, 6f, groundMask));   // 短平台 y=4..5 → 世界顶面 6.0
        sb.Append(RayRow("中平台(x58..62)", 58, 62, 5.0f, 4f, groundMask));   // 中平台 y=2..3 → 世界顶面 4.0
        sb.Append(RayRow("长平台(x65..74)", 65, 74, 3.0f, 2f, groundMask));   // 长平台 y=-1..1 → 世界顶面 2.0
        sb.Append(RayRow("1格高直线(x4..7)", 4, 7, 2.0f, 1f, groundMask));    // 直线 y=0 → 世界顶面 1.0
        sb.Append(RayRow("单向平台(x1..10)", 1, 10, 5.0f, 4f, groundMask));   // 单向平台 y=3 → 世界顶面 4.0

        // ---- 2. 单向平台穿透 / 承托实测（手动步进物理，不依赖自动模拟）----
        sb.Append(OneWayProbe(6f, 2.0f, 4.0f, 8f, 60, 1f / 120f));   // 自下向上穿（起点在平台【下方】y=2.0）
        sb.Append(OneWayProbe(6f, 6.0f, 4.0f, 0f, 120, 1f / 60f));  // 自上落停（起点在平台【上方】y=6.0）

        // ---- 3. Hero 状态 ----
        var hero = GameObject.Find("Hero");
        if (hero != null)
        {
            var rb = hero.GetComponent<Rigidbody2D>();
            var gc = hero.transform.Find("GroundCheck");
            bool grounded = false;
            if (gc != null) grounded = Physics2D.OverlapCircle(gc.position, 0.15f, groundMask) != null;
            sb.Append("\nHero pos=" + hero.transform.position.ToString("F4") + " vy=" + (rb != null ? rb.velocity.y.ToString("F3") : "-") + " grounded=" + grounded);
        }
        else sb.Append("\nHero 未找到");

        var ow = GameObject.Find("Grid/OneWayPlatform");
        if (ow != null)
        {
            var e = ow.GetComponent<PlatformEffector2D>();
            var t = ow.GetComponent<TilemapCollider2D>();
            var c = ow.GetComponent<CompositeCollider2D>();
            sb.Append("\n单向平台配置：effector.useOneWay=" + (e != null && e.useOneWay) + " surfaceArc=" + (e != null ? e.surfaceArc : -1) +
                      " usedByEffector=" + (c != null && c.usedByEffector) + " compositePathCount=" + (c != null ? c.pathCount : -1) +
                      " tilemapCollider.usedByComposite=" + (t != null && t.usedByComposite));
        }
        return "[PlatformTest Play] " + sb;
    }

    private static string RayRow(string name, int x0, int x1, float fromY, float expectTop, int mask)
    {
        int hit = 0, miss = 0; float minY = float.MaxValue, maxY = float.MinValue;
        var pts = new List<float>();
        int n = 30;
        for (int i = 0; i < n; i++)
        {
            float x = Mathf.Lerp(x0 + 0.06f, x1 + 0.94f, n == 1 ? 0.5f : i / (float)(n - 1));
            pts.Add(x);
        }
        // 每格中点多采一次，覆盖整格
        for (int c = x0; c <= x1; c++) pts.Add(c + 0.5f);
        foreach (var x in pts)
        {
            var h = Physics2D.Raycast(new Vector2(x, fromY), Vector2.down, 40f, mask);
            if (h.collider == null) { miss++; continue; }
            hit++; if (h.point.y < minY) minY = h.point.y; if (h.point.y > maxY) maxY = h.point.y;
        }
        return "\n" + name + " raycast hit=" + hit + " miss=" + miss +
               " topY[" + (hit > 0 ? minY.ToString("F3") : "-") + "," + (hit > 0 ? maxY.ToString("F3") : "-") +
               "] 期望=" + expectTop.ToString("F3") + (miss == 0 && Mathf.Abs(maxY - expectTop) < 0.02f ? "  OK" : "  ✗");
    }

    /// <summary>单向平台行为实测：造一个不受 PlayerController 影响的测试刚体，手动步进物理观察结果。
    /// startY &gt; topY → 自上落下应被承托；startY &lt; topY 且向上 → 应穿透。</summary>
    private static string OneWayProbe(float x, float startY, float topY, float vy, int steps, float dt)
    {
        var oldMode = Physics2D.simulationMode;
        GameObject go = null;
        try
        {
            Physics2D.simulationMode = SimulationMode2D.Script;

            go = new GameObject("__OneWayProbe");
            go.transform.position = new Vector3(x, startY, 0f);
            var rb = go.AddComponent<Rigidbody2D>();
            rb.bodyType = RigidbodyType2D.Dynamic;
            rb.gravityScale = 1f;
            rb.interpolation = RigidbodyInterpolation2D.None;
            rb.freezeRotation = true;
            rb.collisionDetectionMode = CollisionDetectionMode2D.Continuous;   // 快速上行探针不能漏检
            var bc = go.AddComponent<BoxCollider2D>();
            bc.size = new Vector2(0.4f, 0.4f);
            rb.velocity = new Vector2(0f, vy);

            for (int i = 0; i < steps; i++) Physics2D.Simulate(dt);

            float endY = go.transform.position.y;
            bool startedAbove = startY > topY;   // 起点在平台上方 → 应被承托
            string verdict = startedAbove
                ? (endY > topY + 0.19f && endY < topY + 0.45f ? "  OK(被承托)" : "  ✗(未停住 endY=" + endY.ToString("F3") + ")")
                : (endY > topY + 0.19f ? "  OK(已穿透)" : "  ✗(被挡住 endY=" + endY.ToString("F3") + ")");
            return "\n单向探针 start_y=" + startY.ToString("F2") + " vy=" + vy.ToString("F1") + " → end_y=" + endY.ToString("F3") +
                   " 顶面=" + topY.ToString("F2") + verdict;
        }
        finally
        {
            if (go != null) Object.Destroy(go);   // Play 模式用 Destroy（DestroyImmediate 在 Play 会告警）
            Physics2D.simulationMode = oldMode;
        }
    }
}
