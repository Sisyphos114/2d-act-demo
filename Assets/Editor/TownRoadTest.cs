using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

/// <summary>
/// M06 城镇道路 RuleTile 测试场景生成 + 逐格规则断言 + 规则隔离校验 + Play 模式物理实测。
///
/// 菜单：
///   Tools/生成城镇道路测试场景        —— 新建 Assets/Scenes/Town_Road_Test.unity
///   Tools/校验城镇道路规则            —— 逐格断言 RT_TownRoad / RT_TownGround 实际选中的 Sprite（需先打开该场景）
///   Tools/校验城镇道路可达性（Play）    —— 【必须先进入 Play 模式】顶面射线 / 无空洞 / Hero 落地
///
/// 场景内容：
///   Grid/Ground（RT_TownGround）—— 主台地 x0..15 顶 y=3 + 抬升台地 x16..23 顶 y=5
///                                   + 悬空 1 格台 x5..7@y8 + 独立窄柱 x20@y8..10
///   Grid/Road  （RT_TownRoad）   —— 横向直线 / 纵向直线 / 四外角×4 / 四内角×4 / T 口×4 / 十字口 / 死胡同
///   Grid/Road  手动件             —— 广场 2×2 / 石阶 / 路沿 / 排水沟（Tiles，非 RuleTile）
///   Grid/Ground 隔离样本          —— 草面 / 荒漠沙面 / 岩石各 1 格，紧邻道路或压在对角上
///   Hero / Main Camera
///
/// 【不会】改动既有场景（SampleScene / TerrainTest / Highland_* / GrassRuleTest / Desert_Border_Demo）
///         与既有 DeepBlue / Desert 瓦片、RuleTile。
/// </summary>
public static class TownRoadTest
{
    public const string ScenePath = "Assets/Scenes/Town_Road_Test.unity";
    private const string HeroSourceScene = "Assets/Scenes/TerrainTest.unity";
    private const string RTRoadPath = "Assets/Art/Tiles/RT_TownRoad.asset";
    private const string RTGroundPath = "Assets/Art/Tiles/RT_TownGround.asset";
    private const string RTGrassPath = "Assets/Art/Tiles/RT_GrassSurface.asset";
    private const string RTDesertPath = "Assets/Art/Tiles/RT_DesertSandSurface.asset";
    private const string RTRockPath = "Assets/Art/Tiles/RT_RockTerrain.asset";
    private const string TileDir = "Assets/Art/Tiles/TileAssets/Town/";

    // ---------------------------------------------------------------- 道路格子集（决定 RuleTile 掩码）
    private static List<Vector2Int> RoadCells()
    {
        var L = new List<Vector2Int>();
        System.Action<int, int> a = delegate (int x, int y) { L.Add(new Vector2Int(x, y)); };

        // C1 横向直线：y=12, x=1..10
        for (int x = 1; x <= 10; x++) a(x, 12);
        // C2 纵向直线：x=13, y=9..13
        for (int y = 9; y <= 13; y++) a(13, y);

        // C3 四外角（相邻双通 + 共同对角为空）
        a(1, 7); a(1, 8); a(2, 7);            // O_SW  拐角@(1,7) conn U,R
        a(5, 7); a(5, 8); a(4, 7);            // O_SE  拐角@(5,7) conn U,L
        a(1, 4); a(1, 3); a(2, 4);            // O_NW  拐角@(1,4) conn D,R
        a(5, 4); a(5, 3); a(4, 4);            // O_NE  拐角@(5,4) conn D,L

        // C4 四内角（相邻双通 + 共同对角为实）
        a(8, 4); a(8, 3); a(9, 4); a(7, 5); a(7, 6);   // I_NW 拐角@(8,4) conn D,R，对角 (7,5)
        a(12, 4); a(12, 3); a(11, 4); a(13, 5); a(13, 6); // I_NE 拐角@(12,4) conn D,L，对角 (13,5)
        a(8, 8); a(8, 9); a(7, 8); a(9, 7); a(9, 6);   // I_SE 拐角@(8,8) conn U,L，对角 (9,7)
        a(12, 8); a(12, 9); a(13, 8); a(11, 7); a(11, 6); // I_SW 拐角@(12,8) conn U,R，对角 (11,7)

        // C5 十字口：中心 (17,12) + 4 臂
        a(17, 12); a(17, 11); a(17, 13); a(16, 12); a(18, 12);

        // C6 T 口 ×4
        a(21, 12); a(21, 11); a(20, 12); a(22, 12);   // 开口朝上
        a(17, 6); a(17, 7); a(16, 6); a(18, 6);       // 开口朝下
        a(21, 6); a(21, 7); a(21, 5); a(22, 6);       // 开口朝左
        a(21, 9); a(21, 10); a(21, 8); a(20, 9);      // 开口朝右

        // C7 死胡同（孤立单格）
        a(3, 9); a(3, 6);

        // 统一上移 4 格：使道路网络(y7..17)与地面(y0..5)完全不重叠，避免 Play 射线互相遮挡
        for (int i = 0; i < L.Count; i++) L[i] = new Vector2Int(L[i].x, L[i].y + 4);
        return L;
    }

    private static HashSet<Vector2Int> RoadSet()
    {
        var s = new HashSet<Vector2Int>();
        foreach (var c in RoadCells()) s.Add(c);
        return s;
    }

    // ---------------------------------------------------------------- 地面格子集（RT_TownGround）
    private static List<Vector2Int> GroundCells()
    {
        var L = new List<Vector2Int>();
        for (int x = 0; x <= 15; x++) for (int y = 0; y <= 3; y++) L.Add(new Vector2Int(x, y));   // 主台地
        for (int x = 16; x <= 23; x++) for (int y = 0; y <= 5; y++) L.Add(new Vector2Int(x, y));  // 抬升台地
        for (int x = 14; x <= 16; x++) L.Add(new Vector2Int(x, 8));                                // 悬空 1 格台
        for (int y = 8; y <= 10; y++) L.Add(new Vector2Int(20, y));                                // 独立窄柱
        L.Add(new Vector2Int(22, 8));                                                              // 孤立单格（TG_Surface_S）
        return L;
    }

    private static HashSet<Vector2Int> GroundSet()
    {
        var s = new HashSet<Vector2Int>();
        foreach (var c in GroundCells()) s.Add(c);
        return s;
    }

    /// <summary>手动件：广场 2×2 / 石阶 / 路沿 / 排水沟 / 草地过渡 / 泥地过渡（Tiles，非 RuleTile）</summary>
    private static Dictionary<Vector3Int, string> ManualTiles()
    {
        return new Dictionary<Vector3Int, string>
        {
            { new Vector3Int(14, 20, 0), "TR_Plaza" }, { new Vector3Int(15, 20, 0), "TR_Plaza" },
            { new Vector3Int(14, 21, 0), "TR_Plaza_2" }, { new Vector3Int(15, 21, 0), "TR_Plaza_2" },
            { new Vector3Int(12, 20, 0), "TR_Step" },
            { new Vector3Int(13, 20, 0), "TR_Curb" },
            { new Vector3Int(11, 20, 0), "TR_Drain" },
            { new Vector3Int(9, 20, 0), "TG_Trans_Grass" },
            { new Vector3Int(10, 20, 0), "TG_Trans_Dirt" },
        };
    }

    // ---------------------------------------------------------------- 期望 Sprite（复刻规则表顺序）
    private static string ExpRoad(bool u, bool d, bool l, bool r, bool nw, bool ne, bool se, bool sw)
    {
        if (u && d && l && r) return "TR_Cross";
        if (!u && !d && !l && !r) return "TR_Dead";
        if (u && !d && !l && !r) return "TR_E_U";
        if (!u && d && !l && !r) return "TR_E_D";
        if (!u && !d && l && !r) return "TR_E_L";
        if (!u && !d && !l && r) return "TR_E_R";
        if (!u && !d && l && r) return "TR_H|TR_H2";
        if (u && d && !l && !r) return "TR_V|TR_V2";
        if (!u && d && !l && r && nw) return "TR_I_NW";
        if (!u && d && l && !r && ne) return "TR_I_NE";
        if (u && !d && l && !r && se) return "TR_I_SE";
        if (u && !d && !l && r && sw) return "TR_I_SW";
        if (!u && d && !l && r && !nw) return "TR_O_NW";
        if (!u && d && l && !r && !ne) return "TR_O_NE";
        if (u && !d && l && !r && !se) return "TR_O_SE";
        if (u && !d && !l && r && !sw) return "TR_O_SW";
        if (!u && d && l && r) return "TR_T_U";
        if (u && !d && l && r) return "TR_T_D";
        if (u && d && !l && r) return "TR_T_L";
        if (u && d && l && !r) return "TR_T_R";
        return "TR_Cross";
    }

    private static string ExpGround(bool u, bool d, bool l, bool r)
    {
        if (!u && !d && !l && !r) return "TG_Surface_S";
        if (!u && !l && !r) return "TG_Surface_T";
        if (!u && !l && r) return "TG_Surface_L";
        if (!u && l && !r) return "TG_Surface_R";
        if (!u && l && r) return "TG_Surface_C|TG_Surface_C2";
        if (u && !d && !l && r) return "TG_Fill_BL";
        if (u && !d && l && !r) return "TG_Fill_BR";
        if (u && !d && l && r) return "TG_Fill_B";
        if (u && d && !l && !r) return "TG_Fill_V";
        if (u && !l && r) return "TG_Fill_L";
        if (u && l && !r) return "TG_Fill_R";
        if (u && d && l && r) return "TG_Fill|TG_Fill_2";
        return "TG_Fill";
    }

    // ---------------------------------------------------------------- 生成场景
    [MenuItem("Tools/生成城镇道路测试场景")]
    public static void Build()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            Debug.LogWarning("[TownRoadTest] 用户取消，未执行。");
            return;
        }

        var roadRT = AssetDatabase.LoadAssetAtPath<RuleTile>(RTRoadPath);
        var groundRT = AssetDatabase.LoadAssetAtPath<RuleTile>(RTGroundPath);
        var grassRT = AssetDatabase.LoadAssetAtPath<RuleTile>(RTGrassPath);
        var desertRT = AssetDatabase.LoadAssetAtPath<RuleTile>(RTDesertPath);
        var rockRT = AssetDatabase.LoadAssetAtPath<RuleTile>(RTRockPath);
        if (roadRT == null || groundRT == null)
        {
            Debug.LogError("[TownRoadTest] 城镇 RuleTile 缺失，请先跑 Tools/接入城镇道路瓦片集。");
            return;
        }
        if (AssetDatabase.LoadAssetAtPath<Tile>(TileDir + "Tile_TR_Plaza.asset") == null)
        {
            Debug.LogError("[TownRoadTest] 城镇 Tile 资源缺失，请先跑 Tools/接入城镇道路瓦片集。");
            return;
        }
        if (grassRT == null || desertRT == null || rockRT == null)
            Debug.LogWarning("[TownRoadTest] 草地/荒漠/岩石 RuleTile 缺失 → 隔离校验样本跳过。");

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        int groundLayer = LayerMask.NameToLayer("Ground");
        if (groundLayer < 0) { Debug.LogWarning("[TownRoadTest] 找不到 Ground 层，回退 Default。"); groundLayer = 0; }
        bool hasGroundSort = HasSortingLayer("Ground");
        if (!hasGroundSort) Debug.LogWarning("[TownRoadTest] 缺少 Ground 排序层，回退 Default。");

        // ---------- Grid ----------
        var gridGo = new GameObject("Grid");
        var grid = gridGo.AddComponent<Grid>();
        grid.cellSize = new Vector3(1f, 1f, 0f);
        grid.cellLayout = GridLayout.CellLayout.Rectangle;

        // ---------- Grid/Ground（城镇地面 + 隔离样本）----------
        var groundGo = new GameObject("Ground");
        groundGo.transform.SetParent(gridGo.transform, false);
        groundGo.layer = groundLayer;
        var gm = groundGo.AddComponent<Tilemap>();
        var gr = groundGo.AddComponent<TilemapRenderer>();
        if (hasGroundSort) gr.sortingLayerName = "Ground";
        gr.sortingOrder = 0;
        groundGo.AddComponent<TilemapCollider2D>();

        foreach (var c in GroundCells()) gm.SetTile(new Vector3Int(c.x, c.y, 0), groundRT);
        // 隔离样本：紧邻/压对角 —— 道路一侧仍须判「空」
        if (grassRT != null) gm.SetTile(new Vector3Int(0, 16, 0), grassRT);     // (1,16) 道路左端左侧
        if (desertRT != null) gm.SetTile(new Vector3Int(0, 10, 0), desertRT);   // (1,11) 外角 SW 对角
        if (rockRT != null) gm.SetTile(new Vector3Int(11, 16, 0), rockRT);      // (10,16) 道路右端右侧
        gm.RefreshAllTiles();

        // ---------- Grid/Road（道路 + 手动件）----------
        var roadGo = new GameObject("Road");
        roadGo.transform.SetParent(gridGo.transform, false);
        roadGo.layer = groundLayer;
        var rm = roadGo.AddComponent<Tilemap>();
        var rr = roadGo.AddComponent<TilemapRenderer>();
        if (hasGroundSort) rr.sortingLayerName = "Ground";
        rr.sortingOrder = 1;                       // 画在地面之上
        roadGo.AddComponent<TilemapCollider2D>();

        foreach (var c in RoadCells()) rm.SetTile(new Vector3Int(c.x, c.y, 0), roadRT);

        // 手动件（广场 / 石阶 / 路沿 / 排水沟 / 过渡块）——放在道路网络之外的 y=20..21
        foreach (var kv in ManualTiles())
        {
            var t = AssetDatabase.LoadAssetAtPath<Tile>(TileDir + "Tile_" + kv.Value + ".asset");
            if (t == null) { Debug.LogError("[TownRoadTest] 缺少手动件 Tile：" + kv.Value); continue; }
            rm.SetTile(kv.Key, t);
        }
        rm.RefreshAllTiles();

        // ---------- Hero（自 TerrainTest 复制，站主台地顶面）----------
        var hero = ImportHero();
        if (hero != null) hero.transform.position = new Vector3(3f, 4.0f + HeroHalfHeight(hero), 0f);

        // ---------- 相机 ----------
        var camGo = new GameObject("Main Camera");
        var cam = camGo.AddComponent<Camera>();
        camGo.tag = "MainCamera";
        cam.orthographic = true;
        cam.orthographicSize = 7f;
        cam.backgroundColor = new Color(0.13f, 0.12f, 0.14f, 1f);
        cam.clearFlags = CameraClearFlags.SolidColor;
        camGo.transform.position = new Vector3(11f, 7f, -10f);
        var follow = camGo.AddComponent<CameraFollowPlayer>();
        follow.smoothSpeed = 0.08f;
        if (hero != null) follow.player = hero.transform;

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, ScenePath);
        Debug.Log("[TownRoadTest] 已生成 " + ScenePath + "（地面 " + gm.GetUsedTilesCount() + " 格 + 道路 " +
                  rm.GetUsedTilesCount() + " 格，含手动件）。");
    }

    // ---------------------------------------------------------------- 逐格规则断言 + 隔离校验
    [MenuItem("Tools/校验城镇道路规则")]
    public static void VerifyMenu() { Debug.Log(Report()); }

    public static string Report()
    {
        var roadGo = GameObject.Find("Grid/Road");
        var groundGo = GameObject.Find("Grid/Ground");
        if (roadGo == null || groundGo == null)
            return "[TownRoadTest] 当前场景没有 Grid/Road 与 Grid/Ground。请先打开 " + ScenePath + "。";

        var rm = roadGo.GetComponent<Tilemap>();
        var gm = groundGo.GetComponent<Tilemap>();
        var rs = RoadSet();
        var gs = GroundSet();

        int pass = 0, fail = 0;
        var sb = new StringBuilder();

        // ---- 道路逐格 ----
        foreach (var c in RoadCells())
        {
            bool u = rs.Contains(c + Vector2Int.up), d = rs.Contains(c + Vector2Int.down);
            bool l = rs.Contains(c + Vector2Int.left), r = rs.Contains(c + Vector2Int.right);
            bool nw = rs.Contains(c + new Vector2Int(-1, 1)), ne = rs.Contains(c + new Vector2Int(1, 1));
            bool se = rs.Contains(c + new Vector2Int(1, -1)), sw = rs.Contains(c + new Vector2Int(-1, -1));
            string exp = ExpRoad(u, d, l, r, nw, ne, se, sw);
            var sp = rm.GetSprite(new Vector3Int(c.x, c.y, 0));
            string got = sp != null ? sp.name : "<null>";
            if (Match(exp, got)) pass++;
            else { fail++; if (fail <= 12) sb.Append("\n  ROAD FAIL (" + c.x + "," + c.y + ") 期望 " + exp + " 实得 " + got); }
        }

        // ---- 地面逐格 ----
        foreach (var c in GroundCells())
        {
            bool u = gs.Contains(c + Vector2Int.up), d = gs.Contains(c + Vector2Int.down);
            bool l = gs.Contains(c + Vector2Int.left), r = gs.Contains(c + Vector2Int.right);
            string exp = ExpGround(u, d, l, r);
            var sp = gm.GetSprite(new Vector3Int(c.x, c.y, 0));
            string got = sp != null ? sp.name : "<null>";
            if (Match(exp, got)) pass++;
            else { fail++; sb.Append("\n  GROUND FAIL (" + c.x + "," + c.y + ") 期望 " + exp + " 实得 " + got); }
        }

        // ---- 规则隔离校验 ----
        sb.Append("\n---- 规则隔离（跨套一律 NotThis）----");
        sb.Append(Isolation(rm, rs, "草面", 1, 16, "TR_E_R"));
        sb.Append(Isolation(rm, rs, "荒漠", 1, 11, "TR_O_SW"));
        sb.Append(Isolation(rm, rs, "岩石", 10, 16, "TR_E_L"));

        // ---- 手动件（Tiles，非 RuleTile）----
        sb.Append("\n---- 手动件（广场/石阶/路沿/排水沟/过渡块）----");
        foreach (var kv in ManualTiles())
        {
            var sp = rm.GetSprite(kv.Key);
            string got = sp != null ? sp.name : "<null>";
            if (got == kv.Value) pass++;
            else { fail++; sb.Append("\n  MANUAL FAIL (" + kv.Key.x + "," + kv.Key.y + ") 期望 " + kv.Value + " 实得 " + got); }
        }
        sb.Append("  （共 " + ManualTiles().Count + " 格）");

        // ---- 形状覆盖 ----
        var manualSet = new HashSet<Vector3Int>();
        foreach (var kv in ManualTiles()) manualSet.Add(kv.Key);
        var covered = new HashSet<string>();
        foreach (var c in RoadCells())
        {
            var cell = new Vector3Int(c.x, c.y, 0);
            if (manualSet.Contains(cell)) continue;
            var sp = rm.GetSprite(cell);
            if (sp != null) covered.Add(sp.name);
        }
        sb.Append("\n---- 道路形状覆盖（" + covered.Count + " 种）----\n  " + string.Join(" ", new List<string>(covered).ToArray()));

        var rc = roadGo.GetComponent<TilemapCollider2D>();
        var gc = groundGo.GetComponent<TilemapCollider2D>();
        return "[TownRoadTest] 逐格断言：通过 " + pass + " / 失败 " + fail + "（共 " + (pass + fail) + " 格）" + sb +
               "\nRoad collider bounds(Edit=0 属正常)=" + (rc != null ? rc.bounds.ToString() : "无") +
               "；Ground collider bounds=" + (gc != null ? gc.bounds.ToString() : "无");
    }

    /// <summary>隔离校验：某方向邻居是「另一套 RuleTile」时，道路格子仍须按【道路集合】判空。
    /// 判定法 = 用「仅道路集合」推期望，与实际比对；若一致即证明跨套未串联。</summary>
    private static string Isolation(Tilemap rm, HashSet<Vector2Int> rs, string label, int x, int y, string expectSelf)
    {
        var c = new Vector2Int(x, y);
        bool u = rs.Contains(c + Vector2Int.up), d = rs.Contains(c + Vector2Int.down);
        bool l = rs.Contains(c + Vector2Int.left), r = rs.Contains(c + Vector2Int.right);
        bool nw = rs.Contains(c + new Vector2Int(-1, 1)), ne = rs.Contains(c + new Vector2Int(1, 1));
        bool se = rs.Contains(c + new Vector2Int(1, -1)), sw = rs.Contains(c + new Vector2Int(-1, -1));
        string exp = ExpRoad(u, d, l, r, nw, ne, se, sw);
        var sp = rm.GetSprite(new Vector3Int(x, y, 0));
        string got = sp != null ? sp.name : "<null>";
        bool ok = Match(exp, got) && Match(expectSelf, got);
        return "\n  " + label + "邻居@(" + x + "," + y + ") 期望 " + expectSelf + " 实得 " + got + (ok ? "  OK(未串联)" : "  ✗");
    }

    private static bool Match(string expect, string got)
    {
        foreach (var e in expect.Split('|')) if (e == got) return true;
        return false;
    }

    // ---------------------------------------------------------------- Play 模式实测
    [MenuItem("Tools/校验城镇道路可达性（Play）")]
    public static void PlayProbeMenu() { Debug.Log(PlayProbe()); }

    public static string PlayProbe()
    {
        if (!Application.isPlaying)
            return "[TownRoadTest] 未进入 Play 模式，物理未生效 —— 请先点 Play 再执行本校验。";

        var sb = new StringBuilder();
        int gl = LayerMask.NameToLayer("Ground");
        if (gl < 0) Debug.LogWarning("[TownRoadTest] 找不到 Ground 层 —— 回退全层掩码。");
        int mask = gl >= 0 ? (1 << gl) : ~0;

        sb.Append("\n---- 1. 顶面点采样（自上向下；Road/Ground 合并碰撞体已按对象名过滤）----");
        sb.Append(Pt("地面主台地顶 x=0 ", 0f, 4f, mask, "Ground"));
        sb.Append(Pt("悬空台顶     x=15", 15f, 9f, mask, "Ground"));
        sb.Append(Pt("窄柱顶       x=20", 20f, 11f, mask, "Ground"));
        sb.Append(Pt("抬升台地顶   x=19", 19f, 6f, mask, "Ground"));
        sb.Append(Pt("道路横线顶   x=5 ", 5f, 17f, mask, "Road"));
        sb.Append(Pt("十字口顶     x=17", 17f, 18f, mask, "Road"));

        sb.Append("\n---- 2. 无碰撞空洞（自上向下扫描 x=0.05..23.95）----");
        int miss = 0, total = 0; float minTop = float.MaxValue;
        for (float x = 0.05f; x <= 23.95f; x += 0.25f)
        {
            total++;
            var h = Physics2D.Raycast(new Vector2(x, 30f), Vector2.down, 60f, mask);
            if (h.collider == null) { miss++; if (miss <= 5) sb.Append("\n  HOLE @x=" + x.ToString("F2")); }
            else if (h.point.y < minTop) minTop = h.point.y;
        }
        sb.Append("\n扫描 " + total + " 条  miss=" + miss + "（最低命中 y=" + minTop.ToString("F3") + "）" +
                  (miss == 0 ? "  OK" : "  ✗"));

        sb.Append("\n---- 3. Hero / 相机 ----");
        var hero = GameObject.Find("Hero");
        if (hero != null)
        {
            var rb = hero.GetComponent<Rigidbody2D>();
            var gc = hero.transform.Find("GroundCheck");
            bool grounded = gc != null && Physics2D.OverlapCircle(gc.position, 0.15f, mask) != null;
            sb.Append("\nHero pos=" + hero.transform.position.ToString("F3") +
                      " vy=" + (rb != null ? rb.velocity.y.ToString("F3") : "-") + " grounded=" + grounded);
        }
        else sb.Append("\nHero 未找到");
        var cam = Camera.main;
        sb.Append("\nCamera=" + (cam != null ? cam.transform.position.ToString("F3") + " ortho=" + cam.orthographicSize : "无"));

        return "[TownRoadTest Play] " + sb;
    }

    /// <summary>点采样：自 y=30 向下射线，只在 name==target 的对象命中中取「最高」（第一个）那一个。
    /// （TilemapCollider2D 在本工程会合并为整块碰撞体 → 若不按对象名过滤会互相遮挡）</summary>
    private static string Pt(string name, float x, float expect, int mask, string target)
    {
        var hits = Physics2D.RaycastAll(new Vector2(x, 30f), Vector2.down, 60f, mask);
        RaycastHit2D best = default(RaycastHit2D);
        bool found = false;
        foreach (var h in hits)
        {
            if (h.collider == null || h.collider.name != target) continue;
            if (!found || h.point.y > best.point.y) { best = h; found = true; }
        }
        if (!found) return "\n" + name + " 期望 y=" + expect.ToString("F2") + " 实得 <无 " + target + " 命中>  ✗";
        bool ok = Mathf.Abs(best.point.y - expect) < 0.05f;
        return "\n" + name + " 期望 y=" + expect.ToString("F2") + " 实得 " + best.point.y.ToString("F3") + "  " +
               (ok ? "OK" : "✗ ") + "(" + best.collider.name + ")";
    }

    // ---------------------------------------------------------------- 工具
    private static bool HasSortingLayer(string name)
    {
        foreach (var l in SortingLayer.layers) if (l.name == name) return true;
        return false;
    }

    private static float HeroHalfHeight(GameObject hero)
    {
        var cap = hero.GetComponent<CapsuleCollider2D>();
        return cap != null ? cap.size.y * hero.transform.localScale.y * 0.5f : 1.04f;
    }

    private static GameObject ImportHero()
    {
        if (!System.IO.File.Exists(HeroSourceScene)) { Debug.LogWarning("[TownRoadTest] 找不到 " + HeroSourceScene + "，场景将没有 Hero。"); return null; }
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
        else Debug.LogWarning("[TownRoadTest] " + HeroSourceScene + " 里没有 Hero。");
        EditorSceneManager.CloseScene(src, true);
        return hero;
    }
}
