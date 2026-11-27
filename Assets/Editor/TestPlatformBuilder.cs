using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

/// <summary>
/// 分区分台测试场（World_Demo）。
///
/// 需求（2026-11-27）：每个 / 每几个怪物一块平台，平台之间悬空、只靠一座桥相连，
/// 按地形分组（沙漠 / 森林 / 城市）。
///
/// 桥（2026-11-27 三次定稿，视觉重做）：用 <c>Platforms_19</c> 那张「木桩 + 绳栏 + 木板」
/// 的吊桥 sprite，桥面碰撞是一根水平 BoxCollider2D，**顶面严格等于地面顶面 y = 1.0**，
/// 摆在 <c>Ground</c> 层 —— 主角和所有怪物走的都是同一份地面判定，谁都掉不下去，
/// 怪物也能追着主角过桥。
///
/// 视觉（2026-11-27 16:xx 用户反馈「桥墩悬空」后重做）：
///   · 贴图里两根木桩是「顶天立地」的（从 sprite 最上一行一直到最下一行），
///     桥面木板顶面在 115px（0.898u）处。旧做法把 sprite 底对齐到 0.102 让桥面齐平台面，
///     于是木桩底垂到崖下 0.9u、悬在断崖的虚空里 —— 看起来就是两条腿悬空。
///   · 现在把整座桥**横向拉宽**，木桩随之内缩到台面上（桩内沿压在崖沿内侧），
///     桥面木板多出来的那一段压在台面上。
///   · 再把桥**排到 deco 层**（层序低于 Ground）：压在台面上的木板、埋在台面下的木桩下半段
///     全被地面 tile 盖住，只在断崖开口处露出来 —— 视觉上木桩就是插进地里的，
///     桥面从崖壁里伸出来。同场景的 Rocks 装饰也是这个做法。
///   · 整体再往下压 <see cref="BridgeSink"/>（0.03u），桥面略低于草地，看起来像嵌进去的。
///   · 贴图另外做了一份「去草根」的派生图 <c>Assets/Art/Tiles/Bridge_Rope.png</c>：
///     原图两根木桩根部各有一丛草，木桩内缩后那丛草正好露在断崖外侧的空中（看着像悬空杂草）。
///     由菜单 3 从图集重新生成，把断崖外侧可见的桩根草叶擦透明。
///     注意：sprite 底部 0..45 行整段清空，所以桩底是平口 —— 但它在台面下 0.9u，永远被地面盖住。
///
/// 为什么碰撞是一根「平的」而不是跟着桥面下垂的弧：桥面木板在贴图里中间比两端低 17px(0.13u)，
/// 若用阶梯碰撞，角色会被 0.06u 的竖直台阶边挡住（2D 没有 step-up 逻辑）；
/// 若用斜碰撞，角色会在桥上打滑。所以碰撞取平顶，贴图按「木板顶面中位数 0.898u」对齐，
/// 代价是两端脚陷 0.10u / 中间悬空 0.05u（≈6–13px），肉眼看不出。
///
/// 坐标口径：Grid 原点 (0,0)，cell (x,y) 覆盖 [x,x+1]×[y,y+1]，地面顶面 y = 1.0。
///
/// 菜单：
///   Tools/测试场/1 - 分区平台与桥（World_Demo）  —— 幂等：先删旧 Bridges/TestPlates 再重建
///   Tools/测试场/2 - 校验分区（只读）            —— 打印台面、断崖、桥、怪物归属
///   Tools/测试场/3 - 重建桥精灵图（去桩根草叶）  —— 从图集重新派生 Bridge_Rope.png
/// </summary>
public static class TestPlatformBuilder
{
    public const string ScenePath = "Assets/Scenes/World_Demo.unity";
    private const string BackupPath = "Assets/Scenes/_backup/World_Demo_beforePlatforms.unity";

    // 吊桥（木桩 + 绳栏 + 木板）。预制体引用的是「去草根」的派生图 Bridge_Rope.png，
    // 源图是 Assets/Art/Tiles/06_Platforms.png 的 Platforms_19，由菜单 3 重新派生。
    private const string BridgePrefabPath = "Assets/Prefabs/Environment/ENV_Bridge_Rope.prefab";
    private const string AtlasPath = "Assets/Art/Tiles/06_Platforms.png";
    private const string AtlasSpriteName = "Platforms_19";
    private const string BridgeSpritePath = "Assets/Art/Tiles/Bridge_Rope.png";

    /// <summary>桥面木板顶面距 sprite 底部的距离（单位 u）。逐像素统计贴图 70..350 列的最长不透明段得出。</summary>
    private const float BoardTopFromSpriteBottom = 0.898f;

    /// <summary>桥碰撞体厚度（只取一层薄板，够站人不穿模）。</summary>
    private const float BridgeColliderThickness = 0.5f;

    /// <summary>
    /// 桥向两侧各伸进台面多少（u）。桥的**视觉**总宽 = 断崖宽 + 2×这个值。
    /// 贴图里木桩就在 sprite 的最左/最右边缘（桩体 18..59 / 408..448 px，中心 px 234），
    /// 换算后桩内沿距 sprite 中心 1.367u（PPU 128）。要让桩内沿落在断崖口外 0.08u 以上，
    /// 需要 sprite 半宽 ≥ 2.08 → 缩放 ≥ 1.49，取 1.50（= 宽度 5.5u、两侧各 0.75u）。
    /// 多出来的这一段被 Ground 层的 tile 盖住，不会露出「桥板压在草地上」的怪画面。
    /// </summary>
    private const float BridgeOverlap = 0.75f;

    /// <summary>桥整体往下压多少（u）。桥面顶面比地面略低一点，看起来像嵌进台面里。</summary>
    private const float BridgeSink = 0.03f;

    /// <summary>
    /// 桥的渲染排序：<c>deco</c> 层（层序在 Ground 之下）。
    /// 关键点 —— 桥必须在**地面 tile 之下**，埋在台面里的木桩下半段和压在草地上的木板才会被地面吃掉。
    /// 换回 Ground 层会把木桩下半段画在地面上，断崖口两侧就成了两条悬空的腿。
    /// </summary>
    private const string BridgeSortingLayer = "deco";
    private const int BridgeSortingOrder = 20;

    /// <summary>
    /// 碰撞体比视觉额外伸出多少（u）。**必须接近 0**：桥面碰撞一旦伸进台面、
    /// 与地面碰撞体重叠，角色走到重叠区就再也走不动 —— 实测骷髅被推到 133.98（= 重叠区左端）
    /// 就 vx 归零卡死，Box2D 从「盒体侧面」出射、法线水平，等于一堵看不见的墙。
    /// 留 0.02 只是为了避免浮点误差在崖沿留出射线能漏过去的缝（0.02 远小于脚宽，不会踩空）。
    /// </summary>
    private const float BridgeColliderMargin = 0.02f;

    private const float GroundTop = 1f;

    // ============================================================
    // 台面表：X0..X1 是「保留地面的格区间」（含两端），
    // 相邻两块之间自然形成断崖，断崖中央架一座桥。
    // 地形跟着原地图走：0–84 沙漠、85–134 草地/森林、136–283 城镇。
    // 断崖位置刻意避开城镇道具（157/160/163/168/170/174/178/183/188/191/194/199/204/214/217）。
    // ============================================================
    private struct Plate
    {
        public string Id;       // 显示名
        public string Biome;    // 地形
        public string Purpose;  // 放什么怪
        public int X0, X1;
    }

    private static readonly Plate[] Plates =
    {
        new Plate { Id = "P1_出生营地", Biome = "沙漠", Purpose = "主角出生点 · 无怪", X0 = 0,   X1 = 33  },
        new Plate { Id = "P2_哥布林营地", Biome = "沙漠", Purpose = "哥布林 / 哥布林弓手 / 史莱姆 / 石像魔", X0 = 38,  X1 = 83  },
        new Plate { Id = "P3_森林",     Biome = "森林", Purpose = "狼人 / 兽人弩手 / 骷髅兵弓手（远程）", X0 = 88,  X1 = 134 },
        new Plate { Id = "P4_骷髅墓园", Biome = "城市", Purpose = "骷髅兵 / 骷髅法师", X0 = 139, X1 = 151 },
        new Plate { Id = "P5_城镇街区", Biome = "城市", Purpose = "掠夺者 / 企鹅 BOSS / 奶蛙 / 投弹手", X0 = 156, X1 = 219 },
        new Plate { Id = "P6_决斗场",   Biome = "城市", Purpose = "武士 / 浣熊（新作 1v1 单测）", X0 = 224, X1 = 249 },
        new Plate { Id = "P7_东端",     Biome = "城市", Purpose = "预留空场", X0 = 254, X1 = 283 },
    };

    // ============================================================
    // 怪物归属：只改 x，y 按「该处地形顶面 + 原相对高度」自动重算。
    // **x 必须选在平地（地形顶面 = 1.0）**：原图里有大片高低起伏的沙丘/台地
    // （21–29、30–33 高 3；40–43 高 5；45–51 高 7；105–109 是 -2 的坑），
    // 怪物站在坡上会被悬崖探针判成两侧都踩空而原地不动，这一条是 2026-11-27 实测踩出来的。
    // ============================================================
    private static readonly string[,] EnemyPlacement =
    {
        // 名字, x
        { "WE_Slime_01",      "39" },
        { "WE_Goblin_01",     "44" },
        { "WE_Slime_02",      "52" },
        { "WE_Goblin_02",     "59" },
        { "WE_Slime_03",      "63" },
        { "WE_StoneGolem_01", "70" },
        { "WE_Goblin_03",     "75" },
        { "WE_Archer_01",     "80" },

        { "Werewolf",         "96" },
        { "OrcCrossbow",      "113" },
        { "WE_Archer_02",     "126" },

        { "Skeleton",         "142" },
        { "SkeletonMage",     "148" },

        { "WE_Raider_01",     "158" },
        { "WE_PenguinBoss_01", "190" },
        { "Naiwa",            "197" },
        { "Bomber",           "206" },

        { "Samurai",          "232" },
        { "Raccoon",          "243" },
    };

    // ============================================================
    // 入口
    // ============================================================
    [MenuItem("Tools/测试场/1 - 分区平台与桥（World_Demo）")]
    public static void BuildMenu()
    {
        string report = Build();
        Debug.Log(report);
        ShowNotification("分区平台与桥：已重建完成");
    }

    private static void ShowNotification(string msg)
    {
        var sv = SceneView.lastActiveSceneView;
        if (sv != null) sv.ShowNotification(new GUIContent(msg));
    }

    [MenuItem("Tools/测试场/2 - 校验分区（只读）")]
    public static void ValidateMenu()
    {
        Debug.Log(Validate());
    }

    // ============================================================
    // 桥精灵图派生：擦掉桩根草叶
    // 图集里 Platforms_19 两根木桩的根部各带一丛草。木桩内缩到台面上以后，
    // 那丛草会露在断崖外侧的虚空里（看着像悬空的杂草），所以派生一张干净的图给预制体用。
    // 规则：sprite 局部像素坐标（原点左下）——
    //   · rows 0..45：整段擦掉（这一带只有桩根和草，全部埋在台面下 0.9u，永远看不到）
    //   · rows 46..80：只擦绿色（草叶尖），红色/褐色木纹保留
    //   · 只处理 cols 52..152 与 316..416 两根桩的根部范围
    // ============================================================
    [MenuItem("Tools/测试场/3 - 重建桥精灵图（去掉桩根草叶）")]
    public static void RebuildBridgeSpriteMenu()
    {
        RebuildBridgeSprite();
        Debug.Log("[桥精灵图] 已重建 " + BridgeSpritePath);
    }

    public static void RebuildBridgeSprite()
    {
        Sprite src = null;
        foreach (var a in AssetDatabase.LoadAllAssetsAtPath(AtlasPath))
        {
            var s = a as Sprite;
            if (s != null && s.name == AtlasSpriteName) { src = s; break; }
        }
        if (src == null) throw new System.Exception("图集里找不到 sprite：" + AtlasSpriteName);

        // 图集贴图是不可读的，先 Blit 到 RT 再读回来
        var tex = src.texture;
        var rt = new RenderTexture(tex.width, tex.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        Graphics.Blit(tex, rt);
        var prev = RenderTexture.active;
        RenderTexture.active = rt;
        var atlas = new Texture2D(tex.width, tex.height, TextureFormat.RGBA32, false);
        atlas.ReadPixels(new Rect(0, 0, tex.width, tex.height), 0, 0);
        atlas.Apply();
        RenderTexture.active = prev;
        Object.DestroyImmediate(rt);

        int x0 = (int)src.rect.x, y0 = (int)src.rect.y;
        int w = (int)src.rect.width, h = (int)src.rect.height;
        var px = atlas.GetPixels(x0, y0, w, h);
        Object.DestroyImmediate(atlas);

        for (int y = 0; y <= 80; y++)
        {
            for (int x = 0; x < w; x++)
            {
                bool inBox = (x >= 52 && x <= 152) || (x >= 316 && x <= 416);
                if (!inBox) continue;
                var c = px[y * w + x];
                if (c.a < 0.35f) continue;
                bool kill = y <= 45 || (c.g > c.b * 1.05f && c.g >= c.r * 0.95f && c.g > 0.04f);
                if (!kill) continue;
                c.a = 0f;
                px[y * w + x] = c;
            }
        }

        var outTex = new Texture2D(w, h, TextureFormat.RGBA32, false);
        outTex.SetPixels(px);
        outTex.Apply(true);
        System.IO.File.WriteAllBytes(BridgeSpritePath, outTex.EncodeToPNG());
        Object.DestroyImmediate(outTex);

        AssetDatabase.ImportAsset(BridgeSpritePath, ImportAssetOptions.ForceUpdate);
        var ti = (TextureImporter)AssetImporter.GetAtPath(BridgeSpritePath);
        ti.textureType = TextureImporterType.Sprite;
        ti.spriteImportMode = SpriteImportMode.Single;
        ti.spritePixelsPerUnit = src.pixelsPerUnit;
        ti.filterMode = FilterMode.Point;
        ti.textureCompression = TextureImporterCompression.Uncompressed;
        ti.alphaIsTransparency = true;
        ti.mipmapEnabled = false;
        ti.wrapMode = TextureWrapMode.Clamp;
        var st = new TextureImporterSettings();
        ti.ReadTextureSettings(st);
        st.spriteAlignment = (int)SpriteAlignment.BottomCenter;
        st.spriteMeshType = SpriteMeshType.FullRect;
        ti.SetTextureSettings(st);
        ti.SaveAndReimport();
    }

    public static string Build()
    {
        var sb = new StringBuilder();
        sb.AppendLine("[分区平台] 开始");

        // 0) 打开场景（若当前不是 World_Demo）
        Scene active = EditorSceneManager.GetActiveScene();
        if (active.path != ScenePath)
        {
            // 不用 SaveCurrentModifiedScenesIfUserWantsTo：它会在无头/自动执行时弹模态框把编辑器卡住
            if (active.isDirty) EditorSceneManager.SaveScene(active);
            active = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        }

        // 1) 首次执行前备份场景（只备一次，不覆盖）
        if (!AssetDatabase.LoadAssetAtPath<SceneAsset>(BackupPath))
        {
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(BackupPath));
            if (AssetDatabase.CopyAsset(ScenePath, BackupPath)) sb.AppendLine("  备份 → " + BackupPath);
            AssetDatabase.Refresh();
        }

        // 2) 地面层（桥面碰撞也挂 Ground，主角与怪物共用同一份地面判定）
        int groundLayer = LayerMask.NameToLayer("Ground");
        sb.AppendLine("  桥面碰撞层 = " + groundLayer + " (Ground)");

        // 3) 清掉旧结构（幂等）
        DestroyRoot("Bridges");
        DestroyRoot("TestPlates");

        // 3.5) 历史遗留回填：上一版把 219..223 挖成 5 格断崖，这一版统一 4 格，
        //      所以 219 列必须补回地面（从 218 整列复制），否则 P5 右端会缺一格。
        int restored = RestoreColumn(219, 218);
        if (restored > 0) sb.AppendLine("  回填 x=219 共 " + restored + " 格");

        // 4) 挖断崖：相邻台面之间的空档
        var chasms = new List<Vector2Int>();
        for (int i = 0; i < Plates.Length - 1; i++)
        {
            int a = Plates[i].X1 + 1;
            int b = Plates[i + 1].X0;      // 不含
            if (b > a) chasms.Add(new Vector2Int(a, b));
        }
        int carvedTiles = CarveChasms(chasms);
        sb.AppendLine("  挖断崖 " + chasms.Count + " 处，清除 " + carvedTiles + " 格");

        // 5) 架桥
        var bridgesRoot = new GameObject("Bridges");
        bridgesRoot.transform.SetParent(null);
        int bridgeCount = 0;
        foreach (var c in chasms)
        {
            if (BuildBridge(bridgesRoot.transform, c.x, c.y, groundLayer, sb)) bridgeCount++;
        }
        sb.AppendLine("  架桥 " + bridgeCount + " 座");

        // 6) 台面标记（方便在 Hierarchy 里定位 / 相机对焦）
        var platesRoot = new GameObject("TestPlates");
        foreach (var p in Plates)
        {
            var go = new GameObject(p.Id + "（" + p.Biome + "）");
            go.transform.SetParent(platesRoot.transform, false);
            go.transform.position = new Vector3(p.X0, GroundTop + 2f, 0f);
            var tag = go.AddComponent<PlateMarker>();
            tag.biome = p.Biome;
            tag.purpose = p.Purpose;
            tag.x0 = p.X0;
            tag.x1 = p.X1;
        }

        // 7) 怪物归位
        int moved = 0;
        var missing = new List<string>();
        for (int i = 0; i < EnemyPlacement.GetLength(0); i++)
        {
            string name = EnemyPlacement[i, 0];
            float x = float.Parse(EnemyPlacement[i, 1], System.Globalization.CultureInfo.InvariantCulture);
            var go = FindInScene(name);
            if (go == null) { missing.Add(name); continue; }
            var pos = go.transform.position;
            // 原 y 是「站在 y=1 的地面上」的值，换到别处时按新地形顶面平移同样的相对高度
            float top = TilemapTopAt(x);
            float y = (top > -50f) ? top + (pos.y - GroundTop) : pos.y;
            go.transform.position = new Vector3(x, y, pos.z);
            moved++;
        }
        sb.AppendLine("  怪物归位 " + moved + " 个" + (missing.Count > 0 ? "，未找到：" + string.Join("/", missing.ToArray()) : ""));

        // 8) 掉坑兜底
        int guards = AttachFallGuard();
        sb.AppendLine("  挂 FallGuard " + guards + " 个");

        // 9) 保存
        EditorSceneManager.MarkSceneDirty(active);
        EditorSceneManager.SaveScene(active);
        AssetDatabase.SaveAssets();
        sb.AppendLine("[分区平台] 完成并已保存场景");
        return sb.ToString();
    }

    // ============================================================
    // 实现
    // ============================================================
    // 本地坐标里「桥面碰撞顶面」的位置 —— 校验与建模共用同一个数
    private static float ColliderTopLocal(GameObject bridge)
    {
        var bc = bridge.GetComponent<BoxCollider2D>();
        return (bc != null) ? bc.offset.y + bc.size.y * 0.5f : -999f;
    }

    private static void DestroyRoot(string name)
    {
        var scene = EditorSceneManager.GetActiveScene();
        var list = new List<GameObject>();
        foreach (var r in scene.GetRootGameObjects()) if (r.name == name) list.Add(r);
        foreach (var go in list) Object.DestroyImmediate(go);
    }

    private static int CarveChasms(List<Vector2Int> chasms)
    {
        var grid = GameObject.Find("Grid");
        if (grid == null) return 0;
        var tms = grid.GetComponentsInChildren<Tilemap>(true);
        int cleared = 0;

        foreach (var tm in tms)
        {
            bool touched = false;
            var b = tm.cellBounds;
            foreach (var c in chasms)
            {
                for (int x = c.x; x < c.y; x++)
                {
                    for (int y = b.yMin; y <= b.yMax; y++)
                    {
                        var cell = new Vector3Int(x, y, 0);
                        if (tm.GetTile(cell) == null) continue;
                        tm.SetTile(cell, null);
                        cleared++;
                        touched = true;
                    }
                }
            }
            if (touched) tm.RefreshAllTiles();
        }
        return cleared;
    }

    private static bool BuildBridge(Transform parent, int x0, int x1, int layer, StringBuilder sb)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(BridgePrefabPath);
        if (prefab == null) { sb.AppendLine("  ! 找不到桥预制体 " + BridgePrefabPath); return false; }

        var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
        go.name = "Bridge_" + x0 + "_" + x1;
        go.layer = layer;

        var sr = go.GetComponent<SpriteRenderer>();
        if (sr == null || sr.sprite == null) { sb.AppendLine("  ! 桥预制体没有 sprite"); return false; }

        float gap = x1 - x0;                    // 断崖宽度（格 = u）
        float spriteW = sr.sprite.bounds.size.x;
        // 水平拉伸到「断崖 + 两侧各 BridgeOverlap」，保证两端搭在台面上、落脚点不落缝里
        float scaleX = (gap + BridgeOverlap * 2f) / spriteW;
        go.transform.localScale = new Vector3(scaleX, 1f, 1f);

        sr.sortingLayerName = BridgeSortingLayer;   // deco：在地面 tile 之下，木桩下半段被地面盖住
        sr.sortingOrder = BridgeSortingOrder;

        // 竖直：让「木板顶面」落在世界 y = GroundTop 略下一点的位置
        go.transform.position = new Vector3((x0 + x1) * 0.5f, GroundTop - BoardTopFromSpriteBottom - BridgeSink, 0f);

        // 碰撞：一根平顶薄板，顶面 = GroundTop（与两侧地面齐平，走过去不绊脚、不掉缝）
        SetBridgeCollider(go, gap, scaleX);
        return true;
    }

    /// <summary>
    /// 桥面碰撞体：全部删掉重建，只留一根水平 BoxCollider2D。
    ///
    /// 规格：顶面恒等于世界 <see cref="GroundTop"/>；宽度 = 断崖宽度 + 2×BridgeColliderMargin
    /// （几乎正好卡在两侧崖沿，**不伸进台面** —— 一旦与地面碰撞体重叠就会卡人，见常量注释）。
    /// 木桩（贴图里左右两根立柱）刻意**不给碰撞**：它们是扶手柱，加碰撞会把路挡住。
    /// </summary>
    private static void SetBridgeCollider(GameObject go, float gap, float scaleX)
    {
        foreach (var col in go.GetComponents<Collider2D>()) Object.DestroyImmediate(col, true);

        float worldW = gap + BridgeColliderMargin * 2f;

        var bc = go.AddComponent<BoxCollider2D>();
        bc.size = new Vector2(worldW / scaleX, BridgeColliderThickness);   // size 是本地坐标，要除以水平缩放
        // 桥整体下压了 BridgeSink，碰撞体要补回来，保证顶面仍然是世界 y = GroundTop
        bc.offset = new Vector2(0f, BoardTopFromSpriteBottom + BridgeSink - BridgeColliderThickness * 0.5f);
        bc.sharedMaterial = null;               // 无摩擦材质，避免贴墙/贴边卡住
    }

    /// <summary>
    /// 把 <paramref name="fromX"/> 整列里「有 tile 而 <paramref name="x"/> 没有」的格子复制过去。
    /// 用于修正上一个版本挖多出来的断崖列（地形在断崖附近都是平地，邻列剖面一致）。
    /// 返回补上的格数。
    /// </summary>
    private static int RestoreColumn(int x, int fromX)
    {
        var grid = GameObject.Find("Grid");
        if (grid == null) return 0;
        int copied = 0;
        foreach (var tm in grid.GetComponentsInChildren<Tilemap>(true))
        {
            var b = tm.cellBounds;
            var pending = new List<Vector3Int>();
            var tiles = new List<UnityEngine.Tilemaps.TileBase>();
            for (int y = b.yMin; y < b.yMax; y++)
            {
                var src = new Vector3Int(fromX, y, 0);
                var dst = new Vector3Int(x, y, 0);
                var t = tm.GetTile(src);
                if (t == null) continue;
                if (tm.GetTile(dst) != null) continue;
                pending.Add(dst); tiles.Add(t);
            }
            for (int i = 0; i < pending.Count; i++) tm.SetTile(pending[i], tiles[i]);
            if (pending.Count > 0) { tm.RefreshAllTiles(); copied += pending.Count; }
        }
        return copied;
    }

    /// <summary>
    /// 取 x 处「地形」（TilemapCollider2D）的顶面高度。找不到返回 -99。
    ///
    /// 必须只认 TilemapCollider2D：城镇里的酒桶 / 货箱 / 触发区（InteractZone）也在 Ground 层，
    /// 普通 Raycast 会打在桶盖上，怪物就会被摆到桶顶。
    /// </summary>
    private static float TilemapTopAt(float x)
    {
        int mask = LayerMask.GetMask("Ground");
        var hits = Physics2D.RaycastAll(new Vector2(x, 14f), Vector2.down, 40f, mask);
        float best = -99f;
        foreach (var h in hits)
        {
            if (h.collider == null) continue;
            if (h.collider.GetComponent<TilemapCollider2D>() == null) continue;
            if (h.point.y > best) best = h.point.y;
        }
        return best;
    }

    private static GameObject FindInScene(string name)
    {
        foreach (var r in EditorSceneManager.GetActiveScene().GetRootGameObjects())
        {
            var found = FindRecursive(r.transform, name);
            if (found != null) return found;
        }
        return null;
    }

    private static GameObject FindRecursive(Transform t, string name)
    {
        if (t.name == name) return t.gameObject;
        foreach (Transform c in t)
        {
            var found = FindRecursive(c, name);
            if (found != null) return found;
        }
        return null;
    }

    private static int AttachFallGuard()
    {
        int n = 0;
        foreach (var mb in Object.FindObjectsOfType<MonoBehaviour>())
        {
            if (mb == null) continue;
            string tn = mb.GetType().Name;
            bool isActor = tn == "PlayerController" || tn == "EnemyHealth";
            if (!isActor) continue;
            var go = mb.gameObject;
            if (go.GetComponent<FallGuard>() == null) { go.AddComponent<FallGuard>(); n++; }
        }
        return n;
    }

    // ============================================================
    // 只读校验
    // ============================================================
    public static string Validate()
    {
        var sb = new StringBuilder();
        sb.AppendLine("[校验] 台面 / 断崖 / 桥 / 怪物");
        var grid = GameObject.Find("Grid");
        var ground = new Dictionary<string, Tilemap>();
        if (grid != null)
            foreach (var tm in grid.GetComponentsInChildren<Tilemap>(true))
                ground[tm.name + "@" + (tm.transform.parent != null ? tm.transform.parent.name : "-")] = tm;

        foreach (var p in Plates)
        {
            sb.AppendLine(string.Format("  {0}（{1}）x {2}..{3}  {4}", p.Id, p.Biome, p.X0, p.X1, p.Purpose));
        }

        var bridges = GameObject.Find("Bridges");
        sb.AppendLine("  Bridges 根=" + (bridges != null) + " 子物体=" + (bridges != null ? bridges.transform.childCount : 0));
        if (bridges != null)
        {
            foreach (Transform c in bridges.transform)
            {
                var bc = c.GetComponent<BoxCollider2D>();
                var sr = c.GetComponent<SpriteRenderer>();
                float topY = c.position.y + ColliderTopLocal(c.gameObject) * Mathf.Abs(c.localScale.y);
                float halfW = (bc != null ? bc.size.x * Mathf.Abs(c.localScale.x) * 0.5f : 0f);
                string layerName = LayerMask.LayerToName(c.gameObject.layer);
                string flag = Mathf.Abs(topY - GroundTop) < 0.01f ? "齐平" : "!!不齐平";
                sb.AppendLine(string.Format("    {0} x={1:F2} 覆盖[{2:F2},{3:F2}] 顶面y={4:F3}({5}) layer={6} 排序={7} 碰撞体={8}",
                    c.name, c.position.x, c.position.x - halfW, c.position.x + halfW, topY, flag, layerName,
                    sr != null ? sr.sortingLayerName + "/" + sr.sortingOrder : "-",
                    bc != null ? "Box" : "无"));
            }
        }

        // 每块台面上实际有几个怪
        foreach (var p in Plates)
        {
            var names = new List<string>();
            foreach (var mb in Object.FindObjectsOfType<MonoBehaviour>())
            {
                if (mb == null || mb.GetType().Name != "EnemyHealth") continue;
                float x = mb.transform.position.x;
                if (x >= p.X0 && x <= p.X1 + 1) names.Add(mb.name);
            }
            sb.AppendLine(string.Format("  {0}: {1}", p.Id, names.Count == 0 ? "（空）" : string.Join(", ", names.ToArray())));
        }
        return sb.ToString();
    }
}
