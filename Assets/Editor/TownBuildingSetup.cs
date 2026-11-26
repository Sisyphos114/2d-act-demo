using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// M07 城镇建筑 / 环境 / 道具 Prefab 接入工具（幂等：只【覆盖】本工具自己产出的同名 Prefab，
/// 新建时绝不触碰 DeepBlue / Desert / Town 素材与既有场景、既有 3 个 Prefab）。
///
/// 菜单：Tools/接入城镇建筑Prefab
///   1) 把 Assets/Art/Buildings/*.png（13 张）与 Assets/Art/Interactables/*.png（3 张）按工程规范导入
///      （PPU=128 / Sprite Single / Point 过滤 / 无压缩 / 无 Mipmap / alphaIsTransparency /
///       maxSize 按实际尺寸取 2 的幂 / Pivot = 底中 (0.5,0) / Wrap=Clamp）
///   2) 复用既有已切图集 02_Rocks / 03_Trees / 06_Platforms / 07_DecorativeProps 的 Sprite（不重新导入）
///   3) 生成三类 Prefab：
///        · Assets/Prefabs/Environment/   ENV_*  13 个（树木/树桩/岩石/栅栏/矮墙/梯子/木桥/绳桥）
///        · Assets/Prefabs/Buildings/     BLD_*  16 个（13 个可平铺模块 + 3 栋组装整屋/塔）
///        · Assets/Prefabs/Interactables/ INT_*  10 个（摊位/铁匠铺/修车棚/告示牌/路灯/木桶/木箱/水井/喷泉/帐篷）
///
/// 规范（Plan/Tile_Grid_Convention.md）：
///   · Pivot 底中 (0.5,0) → 预制体根节点的世界位置 = 物件【贴地脚点】，直接摆在 cell y=0 顶面 (y=1.0) 上
///   · 实体碰撞 = BoxCollider2D，Layer = 8 Ground（与角色 GroundCheck 同层）
///   · 排序层 = deco（ENV=0 / BLD=10 / INT=20），角色在 Gameplay 层 → 角色始终在建筑之前
///   · M07-6 交互逻辑与外观分离：INT_* 根节点挂 TownProp（逻辑）+ Art 子节点（外观）+ InteractZone（触发区）
/// </summary>
public static class TownBuildingSetup
{
    public const string ArtBuildings = "Assets/Art/Buildings";
    public const string ArtInteractables = "Assets/Art/Interactables";
    public const string PrefabRoot = "Assets/Prefabs";
    public const string PEnv = PrefabRoot + "/Environment";
    public const string PBld = PrefabRoot + "/Buildings";
    public const string PInt = PrefabRoot + "/Interactables";

    public const int PPU = 128;
    public const string LaneDeco = "deco";
    public const int OrderEnv = 0;
    public const int OrderBld = 10;
    public const int OrderInt = 20;
    public const string GroundLayerName = "Ground";

    // ---------------------------------------------------------------- 碰撞体规格
    enum Col { None, Full, Lower, Top }

    struct ColSpec
    {
        public Col mode; public float h; public float wf;
        public ColSpec(Col m, float hh = 1f, float ww = 1f) { mode = m; h = hh; wf = ww; }
    }

    struct Def
    {
        public string name;   // Prefab 名（也是文件名）
        public string sheet;  // 图集资源路径
        public string sprite; // 图集内 Sprite 名
        public ColSpec col;
        public int order;
        public Def(string n, string sh, string sp, ColSpec c, int o)
        { name = n; sheet = sh; sprite = sp; col = c; order = o; }
    }

    static string SheetRocks { get { return ArtPath("02_Rocks"); } }
    static string SheetTrees { get { return ArtPath("03_Trees"); } }
    static string SheetPlatforms { get { return ArtPath("06_Platforms"); } }
    static string SheetProps { get { return ArtPath("07_DecorativeProps"); } }
    static string ArtPath(string n) { return "Assets/Art/Tiles/" + n + ".png"; }

    // ---------------------------------------------------------------- Environment（13）
    static readonly Def[] Envs =
    {
        new Def("ENV_Tree_Large",  null, "Trees_00",     new ColSpec(Col.Lower, 0.90f, 0.16f), OrderEnv),
        new Def("ENV_Tree_Pine",   null, "Trees_01",     new ColSpec(Col.Lower, 0.90f, 0.16f), OrderEnv),
        new Def("ENV_Tree_Medium", null, "Trees_03",     new ColSpec(Col.Lower, 0.80f, 0.16f), OrderEnv),
        new Def("ENV_Tree_Small",  null, "Trees_08",     new ColSpec(Col.Lower, 0.60f, 0.18f), OrderEnv),
        new Def("ENV_Stump",       null, "Trees_09",     new ColSpec(Col.Lower, 0.55f, 0.55f), OrderEnv),
        new Def("ENV_Rock_Large",  null, "Rocks_00",     new ColSpec(Col.Lower, 1.60f, 0.80f), OrderEnv),
        new Def("ENV_Rock_Medium", null, "Rocks_10",     new ColSpec(Col.Lower, 0.70f, 0.85f), OrderEnv),
        new Def("ENV_Rock_Small",  null, "Rocks_11",     new ColSpec(Col.Full),                OrderEnv),
        new Def("ENV_Fence_Wood",  null, "Platforms_16", new ColSpec(Col.Full),                OrderEnv),
        new Def("ENV_Wall_Low",    null, "Platforms_15", new ColSpec(Col.Full),                OrderEnv),
        new Def("ENV_Ladder",      null, "Platforms_17", new ColSpec(Col.None),                OrderEnv),
        new Def("ENV_Bridge_Wood", null, "Platforms_13", new ColSpec(Col.Top, 0.25f),          OrderEnv),
        new Def("ENV_Bridge_Rope", null, "Platforms_19", new ColSpec(Col.Top, 0.25f),          OrderEnv),
    };

    // ---------------------------------------------------------------- Buildings 模块（13）
    static readonly Def[] Blds =
    {
        new Def("BLD_Foundation",  null, "BLD_Foundation",  new ColSpec(Col.Full), OrderBld),
        new Def("BLD_StoneWall",   null, "BLD_StoneWall",   new ColSpec(Col.Full), OrderBld),
        new Def("BLD_WoodWall",    null, "BLD_WoodWall",    new ColSpec(Col.Full), OrderBld),
        new Def("BLD_CornerPost",  null, "BLD_CornerPost",  new ColSpec(Col.Full), OrderBld),
        new Def("BLD_Door",        null, "BLD_Door",        new ColSpec(Col.Full), OrderBld),
        new Def("BLD_Window",      null, "BLD_Window",      new ColSpec(Col.Full), OrderBld),
        new Def("BLD_Eaves",       null, "BLD_Eaves",       new ColSpec(Col.Full), OrderBld),
        new Def("BLD_RoofTile",    null, "BLD_RoofTile",    new ColSpec(Col.Full), OrderBld),
        new Def("BLD_RoofCap",     null, "BLD_RoofCap",     new ColSpec(Col.Full), OrderBld),
        new Def("BLD_Step",        null, "BLD_Step",        new ColSpec(Col.Full), OrderBld),
        new Def("BLD_CityWall",    null, "BLD_CityWall",    new ColSpec(Col.Full), OrderBld),
        new Def("BLD_CityWallTop", null, "BLD_CityWallTop", new ColSpec(Col.Full), OrderBld),
        new Def("BLD_Gate",        null, "BLD_Gate",        new ColSpec(Col.Full), OrderBld),
    };

    // ---------------------------------------------------------------- Interactables（10）
    struct IntDef
    {
        public string name, sheet, sprite, kind; public ColSpec col; public float radius;
        public IntDef(string n, string sh, string sp, string k, ColSpec c, float r)
        { name = n; sheet = sh; sprite = sp; kind = k; col = c; radius = r; }
    }

    static readonly IntDef[] Ints =
    {
        new IntDef("INT_MarketStall", null, "Props_01",     "MarketStall", new ColSpec(Col.Lower, 1.00f, 0.85f), 1.60f),
        new IntDef("INT_Blacksmith",  null, "Props_18",     "Blacksmith",  new ColSpec(Col.Lower, 0.80f, 0.60f), 1.40f),
        new IntDef("INT_RepairCart",  null, "Props_11",     "RepairShop",  new ColSpec(Col.Lower, 0.90f, 0.85f), 1.50f),
        new IntDef("INT_NoticeBoard", null, "Props_14",     "NoticeBoard", new ColSpec(Col.Lower, 1.40f, 0.60f), 1.30f),
        new IntDef("INT_Lamp",        null, "Props_06",     "StreetLamp",  new ColSpec(Col.Lower, 0.25f, 0.30f), 0.00f),
        new IntDef("INT_Barrel",      null, "INT_Barrel",   "Storage",     new ColSpec(Col.Full),                1.00f),
        new IntDef("INT_Crate",       null, "Props_12",     "Storage",     new ColSpec(Col.Full),                1.00f),
        new IntDef("INT_Well",        null, "INT_Well",     "Well",        new ColSpec(Col.Lower, 0.55f, 0.90f), 1.30f),
        new IntDef("INT_Fountain",    null, "Props_03",     "Fountain",    new ColSpec(Col.Lower, 0.60f, 0.85f), 1.50f),
        new IntDef("INT_Tent",        null, "Props_00",     "Tent",        new ColSpec(Col.Lower, 1.20f, 0.75f), 1.70f),
    };

    // ================================================================ 菜单
    [MenuItem("Tools/接入城镇建筑Prefab")]
    public static void Run()
    {
        var log = new System.Text.StringBuilder();
        log.AppendLine("=== M07 接入城镇建筑 Prefab ===");

        AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
        EnsureFolders();
        int imported = ImportArtPngs(log);
        AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);

        var cache = new Dictionary<string, Dictionary<string, Sprite>>();
        int n = 0;
        n += BuildGroup(Envs, cache, PEnv, log);
        n += BuildGroup(Blds, cache, PBld, log);
        n += BuildInteractables(cache, log);
        n += BuildAssembled(cache, log);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        log.AppendLine("导入贴图 " + imported + " 张；生成 Prefab " + n + " 个");
        log.AppendLine("  Environment   : " + Envs.Length);
        log.AppendLine("  Buildings(模块): " + Blds.Length + " + 组装 3");
        log.AppendLine("  Interactables : " + Ints.Length);
        Debug.Log(log.ToString());
    }

    /// <summary>供 execute_code 直接调用取回统计（菜单失败时的替代入口）。</summary>
    public static string Report()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("[M07] Prefab 清单：");
        foreach (var d in Envs) sb.AppendLine("  ENV  " + d.name + "  layer=" + LaneDeco + " order=" + d.order);
        foreach (var d in Blds) sb.AppendLine("  BLD  " + d.name);
        foreach (var d in Ints) sb.AppendLine("  INT  " + d.name + "  kind=" + d.kind);
        sb.AppendLine("  BLD_House_Small / BLD_House_Stone / BLD_TownTower（组装）");
        return sb.ToString();
    }

    // ================================================================ 目录 / 导入
    static void EnsureFolders()
    {
        foreach (var p in new[] { PrefabRoot, PEnv, PBld, PInt })
            if (!AssetDatabase.IsValidFolder(p)) AssetDatabase.CreateFolder(Parent(p), Base(p));
    }

    static string Parent(string p) { int i = p.LastIndexOf('/'); return i < 0 ? "Assets" : p.Substring(0, i); }
    static string Base(string p) { int i = p.LastIndexOf('/'); return i < 0 ? p : p.Substring(i + 1); }

    static int ImportArtPngs(System.Text.StringBuilder log)
    {
        int k = 0;
        foreach (var dir in new[] { ArtBuildings, ArtInteractables })
        {
            foreach (var f in Directory.GetFiles(dir, "*.png"))
            {
                string ap = f.Replace('\\', '/');
                if (!ap.StartsWith("Assets/")) continue;
                ApplyImport(ap, log);
                k++;
            }
        }
        return k;
    }

    /// <summary>按工程规范设置导入参数（Pivot = 底中 0.5,0 / Single / PPU128 / Point / 无压缩 / 无 Mipmap）。</summary>
    static void ApplyImport(string path, System.Text.StringBuilder log)
    {
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti == null) { log.AppendLine("  [warn] 无法读取导入器: " + path); return; }
        var sz = PngSize(path);
        int max = 128;
        while (max < Mathf.Max(sz[0], sz[1])) max *= 2;
        max = Mathf.Min(max, 4096);

        ti.textureType = TextureImporterType.Sprite;
        ti.spriteImportMode = SpriteImportMode.Single;
        ti.spritePixelsPerUnit = PPU;
        ti.filterMode = FilterMode.Point;
        ti.mipmapEnabled = false;
        ti.alphaIsTransparency = true;
        ti.wrapMode = TextureWrapMode.Clamp;
        ti.npotScale = TextureImporterNPOTScale.None;
        ti.maxTextureSize = max;
        ti.textureCompression = TextureImporterCompression.Uncompressed;

        var ts = new TextureImporterSettings();
        ti.ReadTextureSettings(ts);
        ts.spriteAlignment = (int)SpriteAlignment.BottomCenter;
        ts.spriteMeshType = SpriteMeshType.FullRect;
        ts.spriteExtrude = 0;
        ti.SetTextureSettings(ts);

        foreach (var p in new[] { "Standalone", "WebGL" })
        {
            var s = ti.GetPlatformTextureSettings(p);
            s.overridden = true;
            s.maxTextureSize = max;
            s.format = TextureImporterFormat.RGBA32;
            s.textureCompression = TextureImporterCompression.Uncompressed;
            ti.SetPlatformTextureSettings(s);
        }
        ti.SaveAndReimport();
        log.AppendLine("  [import] " + Base(path) + "  " + sz[0] + "x" + sz[1] + "  max=" + max);
    }

    /// <summary>直接读 PNG 头取尺寸（避免依赖已导入的 Texture2D）。</summary>
    static int[] PngSize(string assetPath)
    {
        var b = File.ReadAllBytes(assetPath);
        if (b.Length < 24) return new[] { 128, 128 };
        int w = (b[16] << 24) | (b[17] << 16) | (b[18] << 8) | b[19];
        int h = (b[20] << 24) | (b[21] << 16) | (b[22] << 8) | b[23];
        return new[] { w, h };
    }

    // ================================================================ Sprite 取用
    static Sprite Get(Dictionary<string, Dictionary<string, Sprite>> cache, string sheetRes, string spriteName)
    {
        string path = sheetRes;
        if (path == null)
        {
            if (spriteName.StartsWith("BLD_")) path = ArtBuildings + "/" + spriteName + ".png";
            else if (spriteName.StartsWith("INT_")) path = ArtInteractables + "/" + spriteName + ".png";
            else if (spriteName.StartsWith("Trees_")) path = SheetTrees;
            else if (spriteName.StartsWith("Rocks_")) path = SheetRocks;
            else if (spriteName.StartsWith("Platforms_")) path = SheetPlatforms;
            else if (spriteName.StartsWith("Props_")) path = SheetProps;
        }
        if (path == null) { Debug.LogError("[M07] 找不到图集: " + spriteName); return null; }
        if (!cache.ContainsKey(path))
        {
            var map = new Dictionary<string, Sprite>();
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                var s = o as Sprite;
                if (s != null) map[s.name] = s;
            }
            cache[path] = map;
        }
        Sprite sp;
        if (!cache[path].TryGetValue(spriteName, out sp))
            Debug.LogError("[M07] 图集 " + path + " 中找不到 Sprite: " + spriteName);
        return sp;
    }

    // ================================================================ Prefab 生成
    static int BuildGroup(Def[] defs, Dictionary<string, Dictionary<string, Sprite>> cache,
                          string folder, System.Text.StringBuilder log)
    {
        int k = 0;
        foreach (var d in defs)
        {
            var sp = Get(cache, d.sheet, d.sprite);
            if (sp == null) continue;
            var root = NewProp(d.name, sp, d.col, LaneDeco, d.order);
            SavePrefab(root, folder + "/" + d.name + ".prefab");
            k++;
        }
        return k;
    }

    /// <summary>建一个「外观 + 碰撞」的简单预制体根（无交互逻辑；SpriteRenderer 直接挂在根上）。</summary>
    static GameObject NewProp(string name, Sprite sp, ColSpec c, string layer, int order)
    {
        var root = new GameObject(name);
        root.layer = GroundLayer();

        var sr = root.AddComponent<SpriteRenderer>();
        sr.sprite = sp;
        sr.sortingLayerName = layer;
        sr.sortingOrder = order;

        AddCollider(root, sp, c);
        return root;
    }

    static int groundLayerValue = -1;
    static int GroundLayer()
    {
        if (groundLayerValue < 0)
        {
            groundLayerValue = LayerMask.NameToLayer(GroundLayerName);
            if (groundLayerValue < 0)
            {
                Debug.LogError("[M07] 找不到 Layer「" + GroundLayerName + "」，碰撞体回落到 Default");
                groundLayerValue = 0;
            }
        }
        return groundLayerValue;
    }

    static void AddCollider(GameObject root, Sprite sp, ColSpec c)
    {
        if (c.mode == Col.None) return;
        Vector2 size = sp.bounds.size;
        var bc = root.AddComponent<BoxCollider2D>();
        switch (c.mode)
        {
            case Col.Full:
                bc.size = new Vector2(size.x, size.y);
                bc.offset = new Vector2(0f, size.y * 0.5f);
                break;
            case Col.Lower:
                bc.size = new Vector2(size.x * Mathf.Clamp01(c.wf), Mathf.Min(c.h, size.y));
                bc.offset = new Vector2(0f, bc.size.y * 0.5f);
                break;
            case Col.Top:
                bc.size = new Vector2(size.x * Mathf.Clamp01(c.wf), Mathf.Min(c.h, size.y));
                bc.offset = new Vector2(0f, size.y - bc.size.y * 0.5f);
                break;
        }
    }

    static int BuildInteractables(Dictionary<string, Dictionary<string, Sprite>> cache, System.Text.StringBuilder log)
    {
        int k = 0;
        foreach (var d in Ints)
        {
            var sp = Get(cache, d.sheet, d.sprite);
            if (sp == null) continue;

            var root = new GameObject(d.name);
            root.layer = GroundLayer();
            AddCollider(root, sp, d.col);

            // 外观子节点（换皮只动这一层）
            var art = new GameObject("Art");
            art.transform.SetParent(root.transform, false);
            art.layer = groundLayerValue;
            var sr = art.AddComponent<SpriteRenderer>();
            sr.sprite = sp;
            sr.sortingLayerName = LaneDeco;
            sr.sortingOrder = OrderInt;

            // 逻辑组件
            var tp = root.AddComponent<TownProp>();
            tp.kind = ParseKind(d.kind);
            tp.artRoot = art.transform;
            tp.promptText = PromptOf(tp.kind);
            tp.interactRadius = d.radius;

            // 交互触发区（isTrigger 圆，中心在物件中部高度）
            float h = sp.bounds.size.y;
            var zone = new GameObject("InteractZone");
            zone.transform.SetParent(root.transform, false);
            zone.transform.localPosition = new Vector3(0f, h * 0.5f, 0f);
            zone.layer = groundLayerValue;
            var cc = zone.AddComponent<CircleCollider2D>();
            cc.isTrigger = true;
            cc.radius = Mathf.Max(0.01f, d.radius);
            tp.interactionAnchor = zone.transform;

            SavePrefab(root, PInt + "/" + d.name + ".prefab");
            k++;
        }
        return k;
    }

    static TownPropKind ParseKind(string s)
    {
        return (TownPropKind)System.Enum.Parse(typeof(TownPropKind), s);
    }

    static string PromptOf(TownPropKind k)
    {
        switch (k)
        {
            case TownPropKind.MarketStall: return "查看摊位";
            case TownPropKind.Blacksmith: return "锻造 / 强化";
            case TownPropKind.RepairShop: return "修理载具";
            case TownPropKind.NoticeBoard: return "阅读告示";
            case TownPropKind.Well: return "打水";
            case TownPropKind.Fountain: return "许愿";
            case TownPropKind.Tent: return "休息";
            case TownPropKind.Storage: return "翻找物资";
            default: return "交互";
        }
    }

    // ================================================================ 组装整栋（3）
    static int BuildAssembled(Dictionary<string, Dictionary<string, Sprite>> cache, System.Text.StringBuilder log)
    {
        var S = new System.Func<string, Sprite>(n => Get(cache, null, n));
        int k = 0;

        // ---- BLD_House_Small：木屋 3 格宽 × 3 格墙高 + 屋面 + 压顶
        {
            var root = new GameObject("BLD_House_Small");
            root.layer = GroundLayer();
            string[] cols = { "BLD_WoodWall", "BLD_Door", "BLD_WoodWall" };
            AddRow(root, S, 0f, new[] { "BLD_Foundation", "BLD_Foundation", "BLD_Foundation" });
            AddRow(root, S, 1f, cols);
            AddRow(root, S, 2f, new[] { "BLD_Window", null, "BLD_WoodWall" });
            AddRow(root, S, 3f, new[] { "BLD_WoodWall", "BLD_WoodWall", "BLD_WoodWall" });
            AddRow(root, S, 4f, new[] { "BLD_RoofTile", "BLD_RoofTile", "BLD_RoofTile" });
            AddRow(root, S, 5f, new[] { "BLD_RoofCap", "BLD_RoofCap", "BLD_RoofCap" });
            Box(root, 3f, 4f);
            SavePrefab(root, PBld + "/BLD_House_Small.prefab");
            k++;
        }
        // ---- BLD_House_Stone：石屋 4 格宽 × 3 格墙高 + 檐口 + 屋面 + 压顶
        {
            var root = new GameObject("BLD_House_Stone");
            root.layer = GroundLayer();
            AddRow(root, S, 0f, new[] { "BLD_Foundation", "BLD_Foundation", "BLD_Foundation", "BLD_Foundation" });
            AddRow(root, S, 1f, new[] { "BLD_StoneWall", "BLD_Door", "BLD_StoneWall", "BLD_StoneWall" });
            AddRow(root, S, 2f, new[] { "BLD_Window", null, "BLD_StoneWall", "BLD_Window" });
            AddRow(root, S, 3f, new[] { "BLD_StoneWall", "BLD_StoneWall", "BLD_StoneWall", "BLD_StoneWall" });
            AddRow(root, S, 4f, new[] { "BLD_Eaves", "BLD_Eaves", "BLD_Eaves", "BLD_Eaves" });
            AddRow(root, S, 5f, new[] { "BLD_RoofTile", "BLD_RoofTile", "BLD_RoofTile", "BLD_RoofTile" });
            AddRow(root, S, 6f, new[] { "BLD_RoofCap", "BLD_RoofCap", "BLD_RoofCap", "BLD_RoofCap" });
            Box(root, 4f, 4f);
            SavePrefab(root, PBld + "/BLD_House_Stone.prefab");
            k++;
        }
        // ---- BLD_TownTower：城墙段 ×1（2 格高）+ 城垛顶
        {
            var root = new GameObject("BLD_TownTower");
            root.layer = GroundLayer();
            AddRow(root, S, 0f, new[] { "BLD_CityWall" });
            AddRow(root, S, 2f, new[] { "BLD_CityWallTop" });
            Box(root, 1f, 3f);
            SavePrefab(root, PBld + "/BLD_TownTower.prefab");
            k++;
        }
        return k;
    }

    /// <summary>按「行」摆放一组 1 格宽模块：idx 从 0 起向左对齐，整体水平居中于根节点。</summary>
    static void AddRow(GameObject root, System.Func<string, Sprite> S, float y, string[] names)
    {
        float x0 = -(names.Length - 1) * 0.5f;
        for (int i = 0; i < names.Length; i++)
        {
            if (names[i] == null) continue;
            var sp = S(names[i]);
            if (sp == null) continue;
            var go = new GameObject(names[i] + "_" + i);
            go.transform.SetParent(root.transform, false);
            go.transform.localPosition = new Vector3(x0 + i, y, 0f);
            go.layer = GroundLayer();
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sp;
            sr.sortingLayerName = LaneDeco;
            sr.sortingOrder = OrderBld;
        }
    }

    /// <summary>整屋根节点的实体碰撞盒（宽 w、高 h，底部对齐根节点）。</summary>
    static void Box(GameObject root, float w, float h)
    {
        var bc = root.AddComponent<BoxCollider2D>();
        bc.size = new Vector2(w, h);
        bc.offset = new Vector2(0f, h * 0.5f);
    }

    static void SavePrefab(GameObject root, string path)
    {
        PrefabUtility.SaveAsPrefabAsset(root, path);
        Object.DestroyImmediate(root);
    }
}
