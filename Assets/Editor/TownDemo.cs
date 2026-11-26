using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

/// <summary>
/// M08 城镇 Demo 生成 + 布局断言 + Play 可通行实测。
///
/// 菜单：
///   Tools/生成城镇Demo场景           —— 新建 Assets/Scenes/Town_Demo.unity
///   Tools/校验城镇Demo布局           —— 6 功能区 / 碰撞 / 排序 / 贴地断言（Edit 模式）
///   Tools/校验城镇Demo可通行（Play）  —— 【必须先进入 Play】地面连续性 / 阻挡高度 / 交互触发区
///   Tools/城镇Demo相机 - 概览 | 市场 | 广场 | 铁匠 | 修车 | 基地 | 出口
///
/// 场景内容：
///   Grid/Ground  （RT_TownGround）—— 整条街道地台，顶面 y = 1
///   Grid/Road    （RT_TownRoad）  —— 主街 y=0；广场段换 TR_Plaza / TR_Plaza_2 铺装
///   Zone_*       （6 个功能区）    —— 城镇出口 / 商人区 / 广场 / 铁匠铺 / 修车棚 / 基地设施区
///   BlockersOverlay                —— 基地区升级入口占位 + NPC 占位标记
///   ParallaxBackground             —— 四层视差（复用 Assets/Art/Environment 通用背景）
///   Hero / Main Camera
///
/// 【设计取舍】2D 侧视小镇：建筑与摊位是「背景立面」，实例化后关闭实体碰撞（避免堵死主街），
///             只保留 Interactables 的 InteractZone 触发区；木桶 / 木箱保留实体碰撞作为小型可跳障碍。
///             城门 / 城墙同样作为背景（不阻挡出口）。
///
/// 【不会】改动既有场景（SampleScene / TerrainTest / Highland_* / GrassRuleTest / Desert_* / Town_*）
///         与既有 Prefab / 瓦片。所有 Prefab 以实例形式放入本场景，不覆盖 Prefab 资产。
/// </summary>
public static class TownDemo
{
    public const string ScenePath = "Assets/Scenes/Town_Demo.unity";
    private const string HeroSourceScene = "Assets/Scenes/TerrainTest.unity";
    private const string RTRoadPath = "Assets/Art/Tiles/RT_TownRoad.asset";
    private const string RTGroundPath = "Assets/Art/Tiles/RT_TownGround.asset";
    private const string TileDir = "Assets/Art/Tiles/TileAssets/Town/";
    private const string EnvArtDir = "Assets/Art/Environment/";
    private const string PEnv = "Assets/Prefabs/Environment/";
    private const string PBld = "Assets/Prefabs/Buildings/";
    private const string PInt = "Assets/Prefabs/Interactables/";

    /// <summary>街道地面顶面世界 y（地台格 y=-10..0 → 顶面 y=1）。</summary>
    public const float StreetTop = 1f;

    // 地面横向略超出主街两端：Game 视图较宽（约 2.4:1），相机跟随到街道首尾时不露出空洞
    private const int GroundX0 = -14, GroundX1 = 86;
    private const int RoadX0 = -4, RoadX1 = 72;

    // ---------------------------------------------------------------- 6 功能区
    private static readonly string[] ZoneNames =
    {
        "Zone_城镇出口", "Zone_商人区", "Zone_广场",
        "Zone_铁匠铺", "Zone_修车棚", "Zone_基地设施区",
    };

    /// <summary>相机取景锚点（功能区中心 x 与建议 ortho）。</summary>
    private static readonly Dictionary<string, Vector3> FocusPoints =
        new Dictionary<string, Vector3>
        {
            { "概览", new Vector3(33f, 6f, -10f) },
            { "出口", new Vector3(4f,  4f, -10f) },
            { "市场", new Vector3(14f, 4f, -10f) },
            { "广场", new Vector3(26f, 4f, -10f) },
            { "铁匠", new Vector3(38f, 4f, -10f) },
            { "修车", new Vector3(48f, 4f, -10f) },
            { "基地", new Vector3(60f, 5f, -10f) },
        };

    // ---------------------------------------------------------------- 单个摆放记录
    private class Placed
    {
        public string Name, PrefabPath;
        public GameObject Go;
        public bool BodyColliderDisabled;
        public Placed(string name, string path, GameObject go, bool bodyOff)
        { Name = name; PrefabPath = path; Go = go; BodyColliderDisabled = bodyOff; }
    }

    private static readonly List<Placed> Records = new List<Placed>();
    private static readonly List<string> Warn = new List<string>();

    // ================================================================ 生成场景
    [MenuItem("Tools/生成城镇Demo场景")]
    public static void Build()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            Debug.LogWarning("[TownDemo] 用户取消，未执行。");
            return;
        }

        var groundRT = AssetDatabase.LoadAssetAtPath<RuleTile>(RTGroundPath);
        var roadRT = AssetDatabase.LoadAssetAtPath<RuleTile>(RTRoadPath);
        if (groundRT == null || roadRT == null)
        {
            Debug.LogError("[TownDemo] 城镇 RuleTile 缺失，请先跑 M06 的 Tools/接入城镇道路瓦片集。");
            return;
        }
        if (AssetDatabase.LoadAssetAtPath<Tile>(TileDir + "Tile_TR_Plaza.asset") == null)
        {
            Debug.LogError("[TownDemo] 广场瓦片缺失：" + TileDir + "Tile_TR_Plaza.asset");
            return;
        }

        Records.Clear();
        Warn.Clear();

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        int groundLayer = LayerMask.NameToLayer("Ground");
        if (groundLayer < 0) { Debug.LogWarning("[TownDemo] 找不到 Ground 层，回退 Default。"); groundLayer = 0; }
        bool hasGroundSort = HasSortingLayer("Ground");
        bool hasDecoSort = HasSortingLayer("deco");
        if (!hasGroundSort || !hasDecoSort) Debug.LogWarning("[TownDemo] 缺少 Ground / deco 排序层，回退 Default。");

        // ---------- Grid ----------
        var gridGo = new GameObject("Grid");
        var grid = gridGo.AddComponent<Grid>();
        grid.cellSize = new Vector3(1f, 1f, 0f);
        grid.cellLayout = GridLayout.CellLayout.Rectangle;

        // ---------- Grid/Ground ----------
        var groundGo = new GameObject("Ground");
        groundGo.transform.SetParent(gridGo.transform, false);
        groundGo.layer = groundLayer;
        var gm = groundGo.AddComponent<Tilemap>();
        var gr = groundGo.AddComponent<TilemapRenderer>();
        if (hasGroundSort) gr.sortingLayerName = "Ground";
        gr.sortingOrder = 0;
        groundGo.AddComponent<TilemapCollider2D>();

        // ---------- Grid/Road ----------
        var roadGo = new GameObject("Road");
        roadGo.transform.SetParent(gridGo.transform, false);
        roadGo.layer = groundLayer;
        var rm = roadGo.AddComponent<Tilemap>();
        var rr = roadGo.AddComponent<TilemapRenderer>();
        if (hasGroundSort) rr.sortingLayerName = "Ground";
        rr.sortingOrder = 1;
        roadGo.AddComponent<TilemapCollider2D>();

        // ---------- 地形 ----------
        // 地台 11 行深（y=-10..0）：概览取景（ortho 13）俯视时下方不露出背景空洞
        for (int x = GroundX0; x <= GroundX1; x++)
            for (int y = -10; y <= 0; y++)
                gm.SetTile(new Vector3Int(x, y, 0), groundRT);

        for (int x = RoadX0; x <= RoadX1; x++)
            rm.SetTile(new Vector3Int(x, 0, 0), roadRT);

        // 广场铺装：M07 之前产出的 TR_Plaza / TR_Plaza_2 交替成方砖
        var plazaA = AssetDatabase.LoadAssetAtPath<Tile>(TileDir + "Tile_TR_Plaza.asset");
        var plazaB = AssetDatabase.LoadAssetAtPath<Tile>(TileDir + "Tile_TR_Plaza_2.asset");
        if (plazaA != null && plazaB != null)
        {
            int k = 0;
            for (int x = 20; x <= 32; x++, k++)
            {
                int cx = (x - 20) % 4;
                bool second = (cx == 1 || cx == 2);
                rm.SetTile(new Vector3Int(x, 0, 0), (second ? plazaB : plazaA));
            }
        }
        else Warn.Add("广场瓦片缺失，广场段用普通道路代替");

        gm.RefreshAllTiles();
        rm.RefreshAllTiles();

        // ---------- 6 功能区 ----------
        var zoneRoot = new GameObject("Zones");
        var zones = new Dictionary<string, Transform>();
        foreach (var zn in ZoneNames)
        {
            var go = new GameObject(zn);
            go.transform.SetParent(zoneRoot.transform, false);
            zones[zn] = go.transform;
        }

        // 1) 城镇出口 —— 城门（2×3）+ 两侧城墙（1×2 + 1×1 压顶）连成连续立面
        var zExit = zones["Zone_城镇出口"];
        Place("BLD_CityWall", PBld + "BLD_CityWall", zExit, new Vector3(0.5f, StreetTop, 0f), true);
        Place("BLD_CityWallTop", PBld + "BLD_CityWallTop", zExit, new Vector3(0.5f, StreetTop + 2f, 0f), true);
        Place("BLD_CityWall", PBld + "BLD_CityWall", zExit, new Vector3(1.5f, StreetTop, 0f), true);
        Place("BLD_CityWallTop", PBld + "BLD_CityWallTop", zExit, new Vector3(1.5f, StreetTop + 2f, 0f), true);
        Place("BLD_Gate", PBld + "BLD_Gate", zExit, new Vector3(3.0f, StreetTop, 0f), true);
        Place("BLD_CityWall", PBld + "BLD_CityWall", zExit, new Vector3(4.5f, StreetTop, 0f), true);
        Place("BLD_CityWallTop", PBld + "BLD_CityWallTop", zExit, new Vector3(4.5f, StreetTop + 2f, 0f), true);
        Place("BLD_CityWall", PBld + "BLD_CityWall", zExit, new Vector3(5.5f, StreetTop, 0f), true);
        Place("BLD_CityWallTop", PBld + "BLD_CityWallTop", zExit, new Vector3(5.5f, StreetTop + 2f, 0f), true);
        Place("ENV_Tree_Large", PEnv + "ENV_Tree_Large", zExit, new Vector3(8.5f, StreetTop, 0f), true);

        // 2) 商人区 —— 木屋 + 石屋作立面；摊位 / 帐篷 / 货箱
        var zMarket = zones["Zone_商人区"];
        Place("BLD_House_Small", PBld + "BLD_House_Small", zMarket, new Vector3(11.5f, StreetTop, 0f), true);
        Place("BLD_House_Stone", PBld + "BLD_House_Stone", zMarket, new Vector3(16.0f, StreetTop, 0f), true);
        Place("INT_MarketStall", PInt + "INT_MarketStall", zMarket, new Vector3(13.5f, StreetTop, 0f), true);
        Place("INT_Tent", PInt + "INT_Tent", zMarket, new Vector3(18.5f, StreetTop, 0f), true);
        Place("INT_Crate", PInt + "INT_Crate", zMarket, new Vector3(10.2f, StreetTop, 0f), false);
        Place("INT_Barrel", PInt + "INT_Barrel", zMarket, new Vector3(19.4f, StreetTop, 0f), false);

        // 3) 广场 —— 喷泉 / 水井 / 告示牌 / 路灯×2
        var zPlaza = zones["Zone_广场"];
        Place("INT_NoticeBoard", PInt + "INT_NoticeBoard", zPlaza, new Vector3(21.0f, StreetTop, 0f), true);
        Place("INT_Fountain", PInt + "INT_Fountain", zPlaza, new Vector3(24.5f, StreetTop, 0f), true);
        Place("INT_Well", PInt + "INT_Well", zPlaza, new Vector3(28.0f, StreetTop, 0f), true);
        Place("INT_Lamp", PInt + "INT_Lamp", zPlaza, new Vector3(20.4f, StreetTop, 0f), true);
        Place("INT_Lamp", PInt + "INT_Lamp", zPlaza, new Vector3(31.6f, StreetTop, 0f), true);

        // 4) 铁匠铺
        var zSmith = zones["Zone_铁匠铺"];
        Place("BLD_House_Stone", PBld + "BLD_House_Stone", zSmith, new Vector3(35.0f, StreetTop, 0f), true);
        Place("INT_Blacksmith", PInt + "INT_Blacksmith", zSmith, new Vector3(38.0f, StreetTop, 0f), true);
        Place("INT_Barrel", PInt + "INT_Barrel", zSmith, new Vector3(33.4f, StreetTop, 0f), false);
        Place("INT_Crate", PInt + "INT_Crate", zSmith, new Vector3(41.6f, StreetTop, 0f), false);

        // 5) 修车棚
        var zRepair = zones["Zone_修车棚"];
        Place("BLD_House_Small", PBld + "BLD_House_Small", zRepair, new Vector3(46.0f, StreetTop, 0f), true);
        Place("INT_RepairCart", PInt + "INT_RepairCart", zRepair, new Vector3(49.5f, StreetTop, 0f), true);
        Place("INT_Crate", PInt + "INT_Crate", zRepair, new Vector3(44.6f, StreetTop, 0f), false);
        Place("INT_Barrel", PInt + "INT_Barrel", zRepair, new Vector3(52.4f, StreetTop, 0f), false);

        // 6) 基地设施区 —— 塔楼 + 帐篷 + 物资
        var zBase = zones["Zone_基地设施区"];
        Place("BLD_TownTower", PBld + "BLD_TownTower", zBase, new Vector3(56.5f, StreetTop, 0f), true);
        Place("BLD_House_Stone", PBld + "BLD_House_Stone", zBase, new Vector3(60.5f, StreetTop, 0f), true);
        Place("INT_Tent", PInt + "INT_Tent", zBase, new Vector3(64.0f, StreetTop, 0f), true);
        Place("INT_Crate", PInt + "INT_Crate", zBase, new Vector3(54.6f, StreetTop, 0f), false);
        Place("INT_Barrel", PInt + "INT_Barrel", zBase, new Vector3(67.0f, StreetTop, 0f), false);

        // ---------- 前景遮挡示范（树冠绘制在角色之前）----------
        var fg = Place("ENV_Tree_Large_FG", PEnv + "ENV_Tree_Large", zones["Zone_商人区"],
                       new Vector3(7.4f, StreetTop, 0f), true);
        foreach (var sr in fg.GetComponentsInChildren<SpriteRenderer>())
        {
            sr.sortingLayerName = HasSortingLayer("Foreground") ? "Foreground" : sr.sortingLayerName;
            sr.sortingOrder = 0;
        }

        // ---------- 占位标记（NPC / 基地升级入口）----------
        var markerRoot = new GameObject("Placeholders");
        var white = MarkerSprite();
        MakeMarker(markerRoot.transform, white, "NPC_商人占位", new Vector3(13.5f, StreetTop + 1.3f, 0f),
                   new Vector2(0.9f, 2.2f), new Color(0.35f, 0.75f, 1f, 0.35f));
        MakeMarker(markerRoot.transform, white, "NPC_铁匠占位", new Vector3(38.0f, StreetTop + 1.3f, 0f),
                   new Vector2(0.9f, 2.2f), new Color(1f, 0.55f, 0.25f, 0.35f));
        MakeMarker(markerRoot.transform, white, "NPC_车匠占位", new Vector3(49.5f, StreetTop + 1.3f, 0f),
                   new Vector2(0.9f, 2.2f), new Color(0.45f, 1f, 0.55f, 0.35f));
        MakeMarker(markerRoot.transform, white, "NPC_基地管理员占位", new Vector3(60.0f, StreetTop + 1.3f, 0f),
                   new Vector2(0.9f, 2.2f), new Color(0.9f, 0.7f, 1f, 0.35f));
        MakeMarker(markerRoot.transform, white, "基地升级入口占位", new Vector3(57.2f, StreetTop + 1.5f, 0f),
                   new Vector2(1.6f, 3f), new Color(1f, 0.9f, 0.25f, 0.28f));

        // ---------- 四层视差背景 ----------
        string parallaxMsg = BuildParallaxBackground();

        // ---------- Hero ----------
        var hero = ImportHero();
        float startX = 6.5f;   // 城门内侧出生点
        if (hero != null)
            hero.transform.position = new Vector3(startX, StreetTop + HeroHalfHeight(hero), 0f);

        // ---------- 相机 ----------
        var camGo = new GameObject("Main Camera");
        var cam = camGo.AddComponent<Camera>();
        camGo.tag = "MainCamera";
        cam.orthographic = true;
        cam.orthographicSize = 6f;
        cam.backgroundColor = new Color(0.20f, 0.23f, 0.28f, 1f);
        cam.clearFlags = CameraClearFlags.SolidColor;
        camGo.transform.position = new Vector3(10f, StreetTop + 3.5f, -10f);
        var follow = camGo.AddComponent<CameraFollowPlayer>();
        follow.smoothSpeed = 0.08f;
        if (hero != null) follow.player = hero.transform;

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, ScenePath);

        Debug.Log("[TownDemo] 已生成 " + ScenePath + "\n" + BuildSummary() + parallaxMsg);
    }

    private static GameObject Place(string name, string prefabPath, Transform parent, Vector3 pos, bool bodyOff)
    {
        if (!prefabPath.EndsWith(".prefab")) prefabPath += ".prefab";
        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (asset == null)
        {
            Warn.Add("缺少 Prefab：" + prefabPath);
            Debug.LogWarning("[TownDemo] 缺少 Prefab：" + prefabPath);
            return new GameObject(name + "_MISSING");
        }
        var inst = (GameObject)PrefabUtility.InstantiatePrefab(asset);
        inst.transform.SetParent(parent, false);
        inst.name = UniqueName(parent, name);
        inst.transform.position = pos;
        if (bodyOff)
        {
            foreach (var c in inst.GetComponentsInChildren<Collider2D>(true))
                if (!c.isTrigger) c.enabled = false;
        }
        Records.Add(new Placed(name, prefabPath, inst, bodyOff));
        return inst;
    }

    /// <summary>同一父节点下避免重名：第二个同名实例起追加 _2 / _3…（M09 场景卫生）。</summary>
    private static string UniqueName(Transform parent, string baseName)
    {
        if (parent == null) return baseName;
        bool exists = false;
        foreach (Transform c in parent) if (c.name == baseName) { exists = true; break; }
        if (!exists) return baseName;
        for (int i = 2; i < 1000; i++)
        {
            string n = baseName + "_" + i;
            bool used = false;
            foreach (Transform c in parent) if (c.name == n) { used = true; break; }
            if (!used) return n;
        }
        return baseName;
    }

    private static string BuildSummary()
    {
        var sb = new StringBuilder();
        sb.AppendLine("· 功能区 " + ZoneNames.Length + " 个：" + string.Join(" / ", ZoneNames));
        sb.AppendLine("· 摆放 Prefab " + Records.Count + " 件（关闭实体碰撞 = 背景立面 " +
                      CountBodyOff() + " 件，保留实体 = 小障碍 " + (Records.Count - CountBodyOff()) + " 件）");
        if (Warn.Count > 0) sb.AppendLine("· 告警：" + string.Join("；", Warn));
        return sb.ToString();
    }

    private static int CountBodyOff()
    {
        int n = 0;
        foreach (var r in Records) if (r.BodyColliderDisabled) n++;
        return n;
    }

    // ================================================================ 视差背景
    private class BgLayer
    {
        public string Name, Sprite, SortLayer; public int SortOrder;
        public float Factor, CenterY;
        public BgLayer(string name, string sprite, string sortLayer, int sortOrder, float factor, float cy)
        { Name = name; Sprite = sprite; SortLayer = sortLayer; SortOrder = sortOrder; Factor = factor; CenterY = cy; }
    }

    private static readonly BgLayer[] BgLayers =
    {
        new BgLayer("Sky",         "Sky",         "BG_Sky",   -3, 0.99f, 5.0f),
        new BgLayer("Cloud",       "Cloud",       "BG_Cloud", -2, 0.95f, 8.0f),
        new BgLayer("FarMountain", "FarMountain", "BG_Far",   -1, 0.90f, 5.0f),
        new BgLayer("MidScene",    "MidScene",    "BG_Mid",    0, 0.80f, 3.0f),
    };

    private static string BuildParallaxBackground()
    {
        float Z = -3.3f;
        // 覆盖按最宽取景算：Game 视图约 2.4:1、概览 ortho 13 → 半宽约 31，留余量取 32
        // 相机 x ∈ [-4, 72]；要求 a + f*X0 ≤ X0-halfW 且 a + W + f*X1 ≥ X1+halfW
        const float halfW = 32f, camX0 = -4f, camX1 = 72f;
        var root = new GameObject("ParallaxBackground");
        root.transform.position = new Vector3(0f, 0f, Z);

        var sb = new StringBuilder();
        foreach (var L in BgLayers)
        {
            var sp = AssetDatabase.LoadAssetAtPath<Sprite>(EnvArtDir + L.Sprite + ".png");
            if (sp == null) { Warn.Add("背景贴图缺失：" + L.Sprite); sb.Append("\n⚠ 背景缺失：" + L.Sprite); continue; }

            float w0 = sp.rect.width / sp.pixelsPerUnit;
            // 覆盖要求：a + f*X0 ≤ X0-halfW 且 a + W + f*X1 ≥ X1+halfW
            float need = (1f - L.Factor) * (camX1 - camX0) + 2f * halfW;
            float scale = Mathf.Max(1f, need / Mathf.Max(w0, 0.01f) * 1.04f);
            float W = w0 * scale;
            float a = camX0 - halfW - L.Factor * camX0;
            float cx = a + W * 0.5f;

            var layerGo = new GameObject(L.Name);
            layerGo.transform.SetParent(root.transform, false);
            layerGo.transform.position = new Vector3(cx, L.CenterY, Z);
            var p = layerGo.AddComponent<Parallax2D>();
            p.parallaxFactor = L.Factor;

            var tileGo = new GameObject("Tile0");
            tileGo.transform.SetParent(layerGo.transform, false);
            tileGo.transform.localPosition = Vector3.zero;
            tileGo.transform.localScale = new Vector3(scale, scale, 1f);
            var sr = tileGo.AddComponent<SpriteRenderer>();
            sr.sprite = sp;
            sr.sortingLayerName = HasSortingLayer(L.SortLayer) ? L.SortLayer : "Default";
            sr.sortingOrder = L.SortOrder;

            sb.Append("\n· " + L.Name.PadRight(12) + " f=" + L.Factor.ToString("F2") +
                      " scale=" + scale.ToString("F2") + " 宽=" + W.ToString("F1"));
        }
        return "\n视差背景：" + sb;
    }

    private static bool HasSortingLayer(string name)
    {
        foreach (var l in SortingLayer.layers) if (l.name == name) return true;
        return false;
    }

    // ================================================================ Hero
    private static float HeroHalfHeight(GameObject hero)
    {
        var cap = hero.GetComponent<CapsuleCollider2D>();
        return cap != null ? cap.size.y * hero.transform.localScale.y * 0.5f : 1.04f;
    }

    private static GameObject ImportHero()
    {
        if (!System.IO.File.Exists(HeroSourceScene))
        { Warn.Add("找不到 " + HeroSourceScene); Debug.LogWarning("[TownDemo] 找不到 " + HeroSourceScene); return null; }
        var target = SceneManager.GetActiveScene();
        var src = EditorSceneManager.OpenScene(HeroSourceScene, OpenSceneMode.Additive);
        GameObject heroSrc = null;
        foreach (var go in src.GetRootGameObjects()) if (go.name == "Hero") heroSrc = go;
        GameObject hero = null;
        if (heroSrc != null)
        {
            SceneManager.SetActiveScene(target);
            hero = UnityEngine.Object.Instantiate(heroSrc);
            hero.name = "Hero";
            SceneManager.MoveGameObjectToScene(hero, target);
            hero.transform.rotation = Quaternion.identity;
        }
        else Warn.Add(HeroSourceScene + " 里没有 Hero");
        EditorSceneManager.CloseScene(src, true);
        return hero;
    }

    // ================================================================ 标记方块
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
        go.transform.localScale = new Vector3(size.x, size.y, 1f);
        if (sp == null) return;
        var sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = sp;
        sr.color = color;
        sr.sortingLayerName = HasSortingLayer("deco") ? "deco" : "Default";
        sr.sortingOrder = 100;
    }

    // ================================================================ 布局断言
    [MenuItem("Tools/校验城镇Demo布局")]
    public static void ReportMenu() { Debug.Log(Report()); }

    public static string Report()
    {
        var scene = SceneManager.GetActiveScene();
        var sb = new StringBuilder();
        int pass = 0, fail = 0;
        Action<bool, string> A = delegate (bool ok, string msg)
        {
            if (ok) pass++; else { fail++; sb.AppendLine("  ✗ " + msg); }
        };

        sb.AppendLine("[M08] 城镇 Demo 布局断言（" + scene.path + "）");

        // Z1 六个功能区齐备
        var zoneRoot = GameObject.Find("Zones");
        A(zoneRoot != null, "缺少 Zones 根节点");
        int zoneCount = 0;
        foreach (var zn in ZoneNames)
        {
            var go = GameObject.Find("Zones/" + zn);
            int child = go != null ? go.transform.childCount : 0;
            A(go != null && child > 0, zn + " 缺失或为空");
            if (go != null && child > 0) zoneCount++;
        }
        sb.AppendLine("Z1 功能区：" + zoneCount + "/" + ZoneNames.Length);

        // Z2 地形与道路
        var gm = FindTilemap("Grid/Ground");
        var rm = FindTilemap("Grid/Road");
        A(gm != null && gm.GetUsedTilesCount() > 0, "Grid/Ground 为空");
        A(rm != null && rm.GetUsedTilesCount() > 0, "Grid/Road 为空");
        if (gm != null) sb.AppendLine("Z2 地面 " + gm.GetUsedTilesCount() + " 格；道路 " +
                                     (rm != null ? rm.GetUsedTilesCount() : 0) + " 格");

        // Z3 每件 Prefab：贴地 + 排序层
        int placed = 0, grounded = 0, sortingOk = 0, stacked = 0;
        var prefabs = UnityEngine.Object.FindObjectsOfType<Transform>();
        foreach (var t in prefabs)
        {
            if (t.parent == null || !t.parent.name.StartsWith("Zone_")) continue;
            placed++;
            var sr = t.GetComponentsInChildren<SpriteRenderer>();
            if (sr.Length == 0) continue;

            // 叠放件（城垛顶压在城墙段上）不参与贴地判定；同名多件可能带 _2/_3 后缀
            if (t.name.StartsWith("BLD_CityWallTop")) { stacked++; continue; }

            // 贴地：最低点 ≈ StreetTop（允许 ±0.06）
            float minY = float.MaxValue;
            foreach (var s in sr)
                if (s.sprite != null) minY = Mathf.Min(minY, s.bounds.min.y);
            if (Mathf.Abs(minY - StreetTop) <= 0.06f) grounded++;

            // 排序：除前景示范外均为 deco
            bool deco = true;
            foreach (var s in sr)
                if (s.sortingLayerName != "deco" && s.sortingLayerName != "Foreground") deco = false;
            if (deco) sortingOk++;
        }
        A(placed > 0, "功能区内没有任何 Prefab");
        A(grounded == placed - stacked, "贴地失败 " + (placed - stacked - grounded) + " 件（最低点应为 StreetTop=" + StreetTop + "）");
        A(sortingOk == placed - stacked, "排序层异常 " + (placed - stacked - sortingOk) + " 件");
        sb.AppendLine("Z3 摆放 " + placed + " 件：贴地 " + grounded + "，叠放 " + stacked + "，排序 " + sortingOk);

        // Z4 交互件：TownProp + 触发区
        int intCount = 0, intOk = 0;
        foreach (var t in prefabs)
        {
            if (!t.name.StartsWith("INT_")) continue;
            intCount++;
            var prop = t.GetComponent<TownProp>();
            Transform zone = t.Find("InteractZone");
            bool ok = prop != null && prop.kind != TownPropKind.None &&
                      prop.artRoot != null && prop.artRoot.name == "Art" &&
                      zone != null && zone.GetComponent<CircleCollider2D>() != null &&
                      zone.GetComponent<CircleCollider2D>().isTrigger;
            if (ok) intOk++;
            else sb.AppendLine("  ✗ " + t.name + " 缺 TownProp / Art / InteractZone");
        }
        A(intCount >= 10, "交互件不足 10 件（当前 " + intCount + "）");
        A(intOk == intCount, "交互件规范异常 " + (intCount - intOk) + " 件");
        sb.AppendLine("Z4 交互件 " + intCount + " 件，规范 " + intOk);

        // Z5 主街通畅：所有启用实体碰撞的顶面 ≤ StreetTop + 1.05
        int blockers = 0, highBlockers = 0;
        foreach (var c in UnityEngine.Object.FindObjectsOfType<Collider2D>())
        {
            if (!c.enabled || c.isTrigger) continue;
            if (c.gameObject.layer != LayerMask.NameToLayer("Ground")) continue;
            if (c.GetComponent<TilemapCollider2D>() != null) continue;
            if (c.GetComponentInParent<Tilemap>() != null) continue;
            blockers++;
            if (c.bounds.max.y > StreetTop + 1.05f) { highBlockers++; sb.AppendLine("  ✗ 阻挡过高：" + c.name + " 顶=" + c.bounds.max.y.ToString("F2")); }
        }
        A(highBlockers == 0, "有 " + highBlockers + " 个阻挡高于可跨越高度 1.05");
        sb.AppendLine("Z5 街道实体障碍 " + blockers + " 个（全部 ≤ " + (StreetTop + 1.05f).ToString("F2") + "）");

        // Z6 排序层序
        int iDeco = SortingLayerIndex("deco"), iGame = SortingLayerIndex("Gameplay"), iFg = SortingLayerIndex("Foreground");
        A(iDeco >= 0 && iGame > iDeco, "deco 必须早于 Gameplay");
        A(iFg > iGame, "Foreground 必须晚于 Gameplay");
        sb.AppendLine("Z6 层序 deco=" + iDeco + " < Gameplay=" + iGame + " < Foreground=" + iFg);

        // Z7 Hero 与相机
        var hero = GameObject.Find("Hero");
        A(hero != null, "缺少 Hero");
        A(GameObject.Find("Main Camera") != null && GameObject.Find("Main Camera").GetComponent<CameraFollowPlayer>() != null,
          "相机缺少 CameraFollowPlayer");
        if (hero != null && Mathf.Abs(hero.transform.position.y - (StreetTop + HeroHalfHeight(hero))) < 0.2f)
            sb.AppendLine("Z7 Hero 站位于地台顶面");
        else if (hero != null) { fail++; sb.AppendLine("  ✗ Hero 未站在地台顶面 y=" + hero.transform.position.y.ToString("F2")); }

        // Z8 前景遮挡示范存在
        bool fgFound = false;
        foreach (var s in UnityEngine.Object.FindObjectsOfType<SpriteRenderer>())
            if (s.sortingLayerName == "Foreground") { fgFound = true; break; }
        A(fgFound, "缺少 Foreground 遮挡示范物件");
        sb.AppendLine("Z8 前景遮挡示范 " + (fgFound ? "已放置" : "缺失"));

        sb.AppendLine();
        sb.AppendLine(fail == 0 ? "[M08] 布局断言：" + pass + "/" + (pass + fail) + " 全部通过"
                                : "[M08] 布局断言：" + pass + "/" + (pass + fail) + " 通过，" + fail + " 项失败");
        return sb.ToString();
    }

    private static Tilemap FindTilemap(string path)
    {
        var go = GameObject.Find(path);
        if (go == null) return null;
        var tm = go.GetComponent<Tilemap>();
        return tm != null ? tm : null;
    }

    private static int SortingLayerIndex(string name)
    {
        var layers = SortingLayer.layers;
        for (int i = 0; i < layers.Length; i++) if (layers[i].name == name) return i;
        return -1;
    }

    // ================================================================ Play 探针
    [MenuItem("Tools/校验城镇Demo可通行（Play）")]
    public static void PlayProbeMenu() { Debug.Log(PlayProbe()); }

    public static string PlayProbe()
    {
        var sb = new StringBuilder();
        int pass = 0, fail = 0;
        Action<bool, string> A = delegate (bool ok, string msg)
        {
            if (ok) pass++; else { fail++; sb.AppendLine("  ✗ " + msg); }
        };

        sb.AppendLine("[M08] Play 可通行探针（playing=" + Application.isPlaying + "）");
        if (!Application.isPlaying) return "[M08] 请先进入 Play 模式再运行本校验。";

        int groundLayer = LayerMask.NameToLayer("Ground");
        int mask = 1 << groundLayer;

        // P1 地面连续性：x=-3..71 每隔 1 格向下射线必须命中地面
        int miss = 0;
        for (float x = -3f; x <= 71f; x += 1f)
        {
            var hit = Physics2D.Raycast(new Vector2(x, StreetTop + 4f), Vector2.down, 8f, mask);
            if (hit.collider == null) { miss++; if (miss <= 5) sb.AppendLine("  ✗ 地面缺口 x=" + x); }
        }
        A(miss == 0, "地面射线缺口 " + miss + " 处");
        sb.AppendLine("P1 地面连续性 x=-3..71：缺失 " + miss + " 处");

        // P2 阻挡高度：可穿越（无高墙）
        int high = 0;
        foreach (var c in UnityEngine.Object.FindObjectsOfType<Collider2D>())
        {
            if (!c.enabled || c.isTrigger) continue;
            if (c.gameObject.layer != groundLayer) continue;
            if (c.GetComponentInParent<Tilemap>() != null) continue;
            if (c.bounds.max.y > StreetTop + 1.05f) { high++; sb.AppendLine("  ✗ 高墙：" + c.name + " 顶=" + c.bounds.max.y.ToString("F2")); }
        }
        A(high == 0, "可穿越性：存在 " + high + " 个高于 1.05 的障碍");
        sb.AppendLine("P2 街道障碍高度检查：超高 " + high + " 个");

        // P3 交互触发区：每件 INT_ 的 InteractZone 可被 OverlapCircle 检出
        int tested = 0, okZone = 0;
        foreach (var p in UnityEngine.Object.FindObjectsOfType<TownProp>())
        {
            tested++;
            var zone = p.transform.Find("InteractZone");
            if (zone == null) { sb.AppendLine("  ✗ " + p.name + " 无 InteractZone"); continue; }
            var cc = zone.GetComponent<CircleCollider2D>();
            if (cc == null || !cc.isTrigger) { sb.AppendLine("  ✗ " + p.name + " InteractZone 不是 trigger"); continue; }
            Vector2 c = cc.bounds.center;
            float r = Mathf.Max(0.05f, Mathf.Min(cc.radius * 0.9f, cc.bounds.extents.x));
            var hits = Physics2D.OverlapCircleAll(c, r, mask);
            bool found = false;
            foreach (var h in hits) if (h == cc) { found = true; break; }
            if (found) okZone++; else sb.AppendLine("  ✗ " + p.name + " 触发区未被检出（r=" + r.ToString("F2") + "）");
        }
        A(tested >= 10, "TownProp 实例不足（" + tested + "）");
        A(okZone == tested, "触发区检出失败 " + (tested - okZone) + " 件");
        sb.AppendLine("P3 交互触发区 " + tested + " 件，检出 " + okZone);

        // P4 Hero 物理可用
        var hero = GameObject.Find("Hero");
        var rb = hero != null ? hero.GetComponent<Rigidbody2D>() : null;
        A(rb != null && rb.bodyType == RigidbodyType2D.Dynamic, "Hero 缺少 Dynamic Rigidbody2D");
        if (rb != null)
        {
            A(rb.gravityScale > 0f, "Hero 重力为 0");
            A((rb.constraints & (RigidbodyConstraints2D.FreezePositionX | RigidbodyConstraints2D.FreezePositionY)) == 0,
              "Hero 位置被冻结");
        }
        sb.AppendLine("P4 Hero 物理：" + (rb != null ? "Dynamic，重力 " + rb.gravityScale : "缺失"));

        // P5 层序
        int iDeco = SortingLayerIndex("deco"), iGame = SortingLayerIndex("Gameplay"), iFg = SortingLayerIndex("Foreground");
        A(iDeco >= 0 && iGame > iDeco && iFg > iGame, "排序层序不正确");
        sb.AppendLine("P5 层序 deco=" + iDeco + " < Gameplay=" + iGame + " < Foreground=" + iFg);

        sb.AppendLine();
        sb.AppendLine(fail == 0 ? "[M08] Play 探针：" + pass + "/" + (pass + fail) + " 全部通过"
                                : "[M08] Play 探针：" + pass + "/" + (pass + fail) + " 通过，" + fail + " 项失败");
        return sb.ToString();
    }

    // ================================================================ 相机取景
    [MenuItem("Tools/城镇Demo相机 - 概览")] private static void FocusOverview() { ApplyFocus("概览", 13f); }
    [MenuItem("Tools/城镇Demo相机 - 出口")] private static void FocusExit() { ApplyFocus("出口", 6f); }
    [MenuItem("Tools/城镇Demo相机 - 市场")] private static void FocusMarket() { ApplyFocus("市场", 6.5f); }
    [MenuItem("Tools/城镇Demo相机 - 广场")] private static void FocusPlaza() { ApplyFocus("广场", 6.5f); }
    [MenuItem("Tools/城镇Demo相机 - 铁匠")] private static void FocusBlacksmith() { ApplyFocus("铁匠", 6.5f); }
    [MenuItem("Tools/城镇Demo相机 - 修车")] private static void FocusRepair() { ApplyFocus("修车", 6.5f); }
    [MenuItem("Tools/城镇Demo相机 - 基地")] private static void FocusBase() { ApplyFocus("基地", 7f); }

    /// <summary>把主相机移到功能区中心（仅用于截图；会关闭跟随以免回弹）。</summary>
    public static void ApplyFocus(string key, float ortho)
    {
        var camGo = GameObject.Find("Main Camera");
        if (camGo == null) { Debug.LogWarning("[TownDemo] 场景里没有 Main Camera。"); return; }
        var cam = camGo.GetComponent<Camera>();
        var follow = camGo.GetComponent<CameraFollowPlayer>();
        if (follow != null) follow.enabled = false;
        var p = FocusPoints.ContainsKey(key) ? FocusPoints[key] : new Vector3(33f, 6f, -10f);
        cam.orthographic = true;
        cam.orthographicSize = ortho;
        camGo.transform.position = p;
    }

    /// <summary>供 execute_code 调用：返回取景后的相机状态。</summary>
    public static string FocusState()
    {
        var camGo = GameObject.Find("Main Camera");
        if (camGo == null) return "no camera";
        var cam = camGo.GetComponent<Camera>();
        return "pos=" + camGo.transform.position + " ortho=" + cam.orthographicSize;
    }
}
