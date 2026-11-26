using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// M02-2 / M02-4 / M03-1：DeepBlue 地形瓦片集接入工具（幂等，只新增不覆盖既有资源）。
///
/// 菜单：Tools/接入DeepBlue地形瓦片集
///   1) 把 Assets/Art/Tiles/DeepBlue/*.png 按工程规范导入
///      （PPU=128 / Sprite Single / Point 过滤 / 无压缩 / 无 Mipmap / alphaIsTransparency / maxSize 2048）
///   2) 为每张图生成 Tile 资源 → Assets/Art/Tiles/TileAssets/DeepBlue/
///   3) 新建/重建 Assets/Art/Tiles/RT_GrassSurface.asset（草地地面 RuleTile，12 条规则）
///   4) 新建/重建 Assets/Art/Tiles/RT_DirtCliff.asset（泥土/悬崖 RuleTile，8 条规则）
///
/// 【不会】改动既有的 Assets/Art/Tiles/Ground Rule Tile.asset 与 5 张源贴图。
///
/// 【关键引擎语义】RuleTile.RuleMatch 里 Neighbor.This 是 `other == this`（实例引用相等），
/// 所以【另一套 RuleTile 会被判为 NotThis（当作空）】：
///   · 草皮（RT_GrassSurface）铺在泥土（RT_DirtCliff）之上时，草块的 D 邻居 = 另一实例 → D2 成立；
///   · 反过来泥块上方的草块也是 NotThis → RT_DirtCliff 因此【不写 U 约束】，
///     否则「草皮下方的第一层泥土」会被误判成裸露顶面，在每排草下画出一条多余的断面线。
/// </summary>
public static class DeepBlueTilesetSetup
{
    public const string SrcDir = "Assets/Art/Tiles/DeepBlue";
    public const string TileDir = "Assets/Art/Tiles/TileAssets/DeepBlue";
    public const string RuleTilePath = "Assets/Art/Tiles/RT_GrassSurface.asset";
    public const string DirtRuleTilePath = "Assets/Art/Tiles/RT_DirtCliff.asset";
    public const int PPU = 128;

    /// <summary>变体随机的 Perlin 密度。实测（2 变体 / 60×20 格采样）：
    /// 0.15→63/37 大色块；0.25→61/39；**0.35→57/43 且色块 2~4 格**；0.5→74/26；0.7→58/42 但近乎逐格椒盐。
    /// 取 0.35 兼顾「分布接近均衡」与「成片而非椒盐」。1.0 及以上会全部落到中间索引（实测 100%/0%），不可用。</summary>
    public const float VariantPerlinScale = 0.35f;

    /// <summary>全部 21 张瓦片（文件名 = 逻辑名）
    /// 草面 7 + 泥土 9 + 泥土裸露顶面 5（顶面族只手动放置，不进自动规则，见 M03-5）。
    /// 注：DB_Grass_C3 / DB_Dirt_3 是备用变体——Perlin 3 选 1 会 75% 落在中间索引（实测 2/9/1），
    /// 故随机规则只挂 2 个变体；C3/Dirt_3 留作手动点缀或后续换随机算法时启用。</summary>
    public static readonly string[] TileNames =
    {
        "DB_Grass_C",  "DB_Grass_C2", "DB_Grass_C3", "DB_Grass_L", "DB_Grass_R",
        "DB_Grass_S",  "DB_Grass_T",
        "DB_Dirt",     "DB_Dirt_2",   "DB_Dirt_3",   "DB_Dirt_L",  "DB_Dirt_R",
        "DB_Dirt_V",   "DB_Dirt_B",   "DB_Dirt_BL",  "DB_Dirt_BR",
        "DB_Dirt_TC",  "DB_Dirt_T",   "DB_Dirt_TL",  "DB_Dirt_TR", "DB_Dirt_S",
    };

    // 4 邻域方向
    private static readonly Vector3Int U = new Vector3Int(0, 1, 0);
    private static readonly Vector3Int D = new Vector3Int(0, -1, 0);
    private static readonly Vector3Int L = new Vector3Int(-1, 0, 0);
    private static readonly Vector3Int R = new Vector3Int(1, 0, 0);

    [MenuItem("Tools/接入DeepBlue地形瓦片集")]
    public static void Setup()
    {
        EnsureFolder("Assets/Art/Tiles/TileAssets", "DeepBlue");

        // ---------- 1. 导入设置 ----------
        var sprites = new Dictionary<string, Sprite>();
        foreach (var n in TileNames)
        {
            string path = SrcDir + "/" + n + ".png";
            if (AssetDatabase.LoadAssetAtPath<Texture2D>(path) == null)
            {
                Debug.LogError("[DeepBlueSetup] 缺少 " + path + "，请先运行 _m02_build_tiles.py 生成。");
                return;
            }
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);

            var ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti == null) { Debug.LogError("[DeepBlueSetup] 取不到 TextureImporter: " + path); return; }

            ti.textureType = TextureImporterType.Sprite;
            ti.spriteImportMode = SpriteImportMode.Single;
            ti.spritePixelsPerUnit = PPU;
            ti.filterMode = FilterMode.Point;
            ti.textureCompression = TextureImporterCompression.Uncompressed;
            ti.mipmapEnabled = false;
            ti.alphaIsTransparency = true;
            ti.maxTextureSize = 2048;
            ti.wrapMode = TextureWrapMode.Clamp;
            ti.npotScale = TextureImporterNPOTScale.None;
            ti.sRGBTexture = true;

            var ps = new TextureImporterSettings();
            ti.ReadTextureSettings(ps);
            ps.spriteMeshType = SpriteMeshType.Tight;   // 地形块用 Tight 足够，省内存
            ps.spritePivot = new Vector2(0.5f, 0.5f);   // 地形块 = Center pivot
            ps.spriteAlignment = (int)SpriteAlignment.Center;
            ps.spriteExtrude = 1;
            ti.SetTextureSettings(ps);

            ti.SaveAndReimport();

            var sp = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (sp == null) { Debug.LogError("[DeepBlueSetup] 导入后取不到 Sprite: " + path); return; }
            sprites[n] = sp;
        }

        // ---------- 2. Tile 资源 ----------
        var tiles = new Dictionary<string, Tile>();
        foreach (var n in TileNames)
        {
            string path = TileDir + "/Tile_" + n + ".asset";
            var tile = AssetDatabase.LoadAssetAtPath<Tile>(path);
            if (tile == null)
            {
                tile = ScriptableObject.CreateInstance<Tile>();
                AssetDatabase.CreateAsset(tile, path);
            }
            tile.sprite = sprites[n];
            tile.colliderType = Tile.ColliderType.Sprite;
            tile.color = Color.white;
            EditorUtility.SetDirty(tile);
            tiles[n] = tile;
        }
        AssetDatabase.SaveAssets();

        // ---------- 3. RuleTile ----------
        BuildGrassSurface(sprites);
        BuildDirtCliff(sprites);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[DeepBlueSetup] 完成：导入 " + TileNames.Length + " 张瓦片 + 生成 Tile 资源 + " +
                  "RT_GrassSurface / RT_DirtCliff。原 Ground Rule Tile 未改动。");
    }

    /// <summary>RT_GrassSurface：草地地面（含泥土规则，单张 RuleTile 即可铺满整个地形层叠）。
    /// 规则顺序 = 优先级（先匹配者胜）。语义见 Plan/Tile_Grid_Convention.md §9</summary>
    private static void BuildGrassSurface(System.Collections.Generic.Dictionary<string, Sprite> sprites)
    {
        var rt = LoadOrCreate(RuleTilePath);
        rt.m_TilingRules.Clear();
        rt.m_DefaultSprite = sprites["DB_Dirt"];
        rt.m_DefaultGameObject = null;
        rt.m_DefaultColliderType = Tile.ColliderType.Sprite;

        AddRule(rt, sprites["DB_Grass_S"],  "U2 D2 L2 R2"); // 孤立单格 / 1 格宽草顶（下接另一套 RuleTile → 判为 NotThis → 命中此条）
        AddRule(rt, sprites["DB_Grass_T"],  "U2 L2 R2");    // 1 格宽草顶【下接本套草皮】时命中（无底带，避免草中横线）
        AddRule(rt, sprites["DB_Grass_L"],  "U2 L2 R1");    // 地面左端
        AddRule(rt, sprites["DB_Grass_R"],  "U2 L1 R2");    // 地面右端
        AddRule(rt, new[] { sprites["DB_Grass_C"], sprites["DB_Grass_C2"] },
                "U2 L1 R1", true);                          // 地面中段（2 变体随机，降逐格重复感）
        AddRule(rt, sprites["DB_Dirt_BL"],  "U1 D2 L2 R1"); // 平台底左角
        AddRule(rt, sprites["DB_Dirt_BR"],  "U1 D2 L1 R2"); // 平台底右角
        AddRule(rt, sprites["DB_Dirt_B"],   "U1 D2 L1 R1"); // 平台底边
        AddRule(rt, sprites["DB_Dirt_V"],   "U1 D1 L2 R2"); // 窄柱中段
        AddRule(rt, sprites["DB_Dirt_L"],   "U1 L2 R1");    // 崖壁朝左
        AddRule(rt, sprites["DB_Dirt_R"],   "U1 L1 R2");    // 崖壁朝右
        AddRule(rt, new[] { sprites["DB_Dirt"], sprites["DB_Dirt_2"] },
                "U1 D1 L1 R1", true);                       // 内部填充（2 变体随机）

        rt.UpdateNeighborPositions();
        EditorUtility.SetDirty(rt);
    }

    /// <summary>RT_DirtCliff：泥土 / 悬崖（只铺草皮以下的泥土层；也可单独用）。
    /// 【不写 U 约束】——草皮是另一套 RuleTile，会被判为 NotThis，
    /// 若写 U 规则则「草下第一层泥土」会误判为裸露顶面。裸露泥土顶面用 DB_Dirt_T* 手动放置。</summary>
    private static void BuildDirtCliff(System.Collections.Generic.Dictionary<string, Sprite> sprites)
    {
        var rt = LoadOrCreate(DirtRuleTilePath);
        rt.m_TilingRules.Clear();
        rt.m_DefaultSprite = sprites["DB_Dirt"];
        rt.m_DefaultGameObject = null;
        rt.m_DefaultColliderType = Tile.ColliderType.Sprite;

        AddRule(rt, sprites["DB_Dirt_S"],   "L2 D2 R2"); // 孤立单格（顶+底+两侧全裸露）
        AddRule(rt, sprites["DB_Dirt_BL"],  "L2 D2 R1"); // 底左角
        AddRule(rt, sprites["DB_Dirt_BR"],  "L1 D2 R2"); // 底右角
        AddRule(rt, sprites["DB_Dirt_B"],   "L1 D2 R1"); // 底边
        AddRule(rt, sprites["DB_Dirt_V"],   "L2 D1 R2"); // 窄柱中段
        AddRule(rt, sprites["DB_Dirt_L"],   "L2 D1 R1"); // 左侧壁
        AddRule(rt, sprites["DB_Dirt_R"],   "L1 D1 R2"); // 右侧壁
        AddRule(rt, new[] { sprites["DB_Dirt"], sprites["DB_Dirt_2"] },
                "L1 D1 R1", true);                       // 内部填充（2 变体随机）

        rt.UpdateNeighborPositions();
        EditorUtility.SetDirty(rt);
    }

    private static RuleTile LoadOrCreate(string path)
    {
        var rt = AssetDatabase.LoadAssetAtPath<RuleTile>(path);
        if (rt == null)
        {
            rt = ScriptableObject.CreateInstance<RuleTile>();
            AssetDatabase.CreateAsset(rt, path);
        }
        return rt;
    }

    private static void AddRule(RuleTile rt, Sprite sprite, string spec)
    {
        AddRule(rt, new[] { sprite }, spec, false);
    }

    private static void AddRule(RuleTile rt, Sprite[] sprites, string spec, bool random)
    {
        var rule = new RuleTile.TilingRule();
        rule.m_Id = rt.m_TilingRules.Count;
        rule.m_Sprites = sprites;
        rule.m_GameObject = null;
        rule.m_Output = random
            ? RuleTile.TilingRuleOutput.OutputSprite.Random
            : RuleTile.TilingRuleOutput.OutputSprite.Single;
        rule.m_ColliderType = Tile.ColliderType.Sprite;
        rule.m_RuleTransform = RuleTile.TilingRuleOutput.Transform.Fixed;
        rule.m_RandomTransform = RuleTile.TilingRuleOutput.Transform.Fixed;
        rule.m_PerlinScale = random ? VariantPerlinScale : 0.5f;   // Random 输出用 Perlin 按格坐标选变体 → 成片而非椒盐
        rule.m_MinAnimationSpeed = 1f;
        rule.m_MaxAnimationSpeed = 1f;

        var pos = new List<Vector3Int>();
        var val = new List<int>();
        foreach (var tok in spec.Split(' '))
        {
            if (tok.Length < 2) continue;
            Vector3Int p;
            switch (tok[0])
            {
                case 'U': p = U; break;
                case 'D': p = D; break;
                case 'L': p = L; break;
                case 'R': p = R; break;
                default: continue;
            }
            pos.Add(p);
            val.Add(tok[1] - '0');   // 1=This(实体)  2=NotThis(空)
        }
        rule.m_NeighborPositions = pos;
        rule.m_Neighbors = val;
        rt.m_TilingRules.Add(rule);
    }

    private static void EnsureFolder(string parent, string child)
    {
        if (!AssetDatabase.IsValidFolder(parent + "/" + child))
            AssetDatabase.CreateFolder(parent, child);
    }
}
