using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// M04-1：岩石地形瓦片集接入工具（幂等，只新增不覆盖既有资源）。
///
/// 菜单：Tools/接入岩石地形瓦片集
///   1) 把 Assets/Art/Tiles/DeepBlue/DB_Rock*.png（17 张）按工程规范导入
///      （PPU=128 / Sprite Single / Point 过滤 / 无压缩 / 无 Mipmap / alphaIsTransparency / maxSize 2048 / Center pivot）
///   2) 为每张图生成 Tile 资源 → Assets/Art/Tiles/TileAssets/DeepBlue/Tile_DB_Rock*.asset
///   3) 新建/重建 Assets/Art/Tiles/RT_RockTerrain.asset（岩石地形 RuleTile，15 条规则）
///
/// 【不会】改动：Assets/Art/Tiles/DeepBlue/DB_Grass*/DB_Dirt*.png（21 张）、
///               RT_GrassSurface.asset、RT_DirtCliff.asset、Ground Rule Tile.asset、任何场景。
///
/// 【关键引擎语义】RuleTile.RuleMatch 里 Neighbor.This 是 `other == this`（实例引用相等），
/// 所以【另一套 RuleTile 会被判为 NotThis（当作空）】—— 岩石上方的草地/泥土、或岩石下方的草地/泥土都会读作「空」。
/// 因此：
///   · 顶面族规则用 U2（上方为空）自动出「裸露岩石顶 + 受光亮棱」。岩石通常就是裸露顶（岩台 / 岩柱 / 平台），
///     这是常见用法；但【岩石上方直接叠草地或泥土时，最上一排岩石也会被照亮棱】，属已知取舍。
///     若需要那一段不出现亮棱，把该排改为手动放置 DB_Rock / DB_Rock_L / DB_Rock_R（同 M03-5「特殊边角用独立 Tile」）。
///   · 底收边族用 U1（上方仍是岩石，同一实例）→ 只有悬空岩体的最下一排才收边。
/// </summary>
public static class RockTerrainSetup
{
    public const string SrcDir = "Assets/Art/Tiles/DeepBlue";
    public const string TileDir = "Assets/Art/Tiles/TileAssets/DeepBlue";
    public const string RuleTilePath = "Assets/Art/Tiles/RT_RockTerrain.asset";
    public const int PPU = 128;

    /// <summary>变体随机的 Perlin 密度。沿用 DeepBlueTilesetSetup 的实测结论：0.35 → 57/43 且色块 2~4 格。
    /// 3 变体 @0.5 实测 2/9/1、scale≥1 实测 100% 落中间索引，均禁用 —— 故随机规则只挂 2 个变体。</summary>
    public const float VariantPerlinScale = 0.35f;

    /// <summary>17 张岩石瓦片（文件名 = 逻辑名）
    /// 体块 5 + 底收边 3 + 裸露顶 6 + 「顶亮棱+底收边」3</summary>
    public static readonly string[] TileNames =
    {
        "DB_Rock",     "DB_Rock_2",   "DB_Rock_L",  "DB_Rock_R",  "DB_Rock_V",
        "DB_Rock_B",   "DB_Rock_BL",  "DB_Rock_BR",
        "DB_Rock_TC",  "DB_Rock_TC2", "DB_Rock_TL", "DB_Rock_TR", "DB_Rock_T", "DB_Rock_S",
        "DB_Rock_TB",  "DB_Rock_TBL", "DB_Rock_TBR",
    };

    private static readonly Vector3Int U = new Vector3Int(0, 1, 0);
    private static readonly Vector3Int D = new Vector3Int(0, -1, 0);
    private static readonly Vector3Int L = new Vector3Int(-1, 0, 0);
    private static readonly Vector3Int R = new Vector3Int(1, 0, 0);

    [MenuItem("Tools/接入岩石地形瓦片集")]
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
                Debug.LogError("[RockTerrain] 缺少 " + path + "，请先运行 E:\\sprite_scripts\\_m04_build_rock_tiles.py 生成。");
                return;
            }
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);

            var ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti == null) { Debug.LogError("[RockTerrain] 取不到 TextureImporter: " + path); return; }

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
            ps.spriteMeshType = SpriteMeshType.Tight;
            ps.spritePivot = new Vector2(0.5f, 0.5f);   // 地形块 = Center pivot
            ps.spriteAlignment = (int)SpriteAlignment.Center;
            ps.spriteExtrude = 1;
            ti.SetTextureSettings(ps);
            ti.SaveAndReimport();

            var sp = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (sp == null) { Debug.LogError("[RockTerrain] 导入后取不到 Sprite: " + path); return; }
            sprites[n] = sp;
        }

        // ---------- 2. Tile 资源 ----------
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
        }
        AssetDatabase.SaveAssets();

        // ---------- 3. RT_RockTerrain ----------
        BuildRockTerrain(sprites);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[RockTerrain] 完成：导入 " + TileNames.Length + " 张岩石瓦片 + Tile 资源 + RT_RockTerrain。" +
                  "既有草地/泥土地形与 RT_GrassSurface / RT_DirtCliff 未改动。");
    }

    /// <summary>RT_RockTerrain：岩石地形（裸露岩顶 / 岩体 / 悬空岩底 / 1 格高平台）。
    /// 规则顺序 = 优先级（先匹配者胜），自上而下添加。语义见 Plan/Highland_Platform_Setup.md。
    /// 说明：规则 1 不约束 U（照搬 RT_DirtCliff 的写法）—— 使「1 格宽岩柱的最下一格」也能命中孤立单格收边，
    ///       否则它无规则可匹配、退化成纯填充块、底部缺收边。
    /// 规则 2-4（U2 D2 = 上下皆空）专治【1 格高的浮空岩石平台】与【凹槽底面】：需要「顶亮棱 + 底收边」同时存在；
    ///       若把它们排在顶面族之后，这两类格子会命中无底收边的顶面瓦片。</summary>
    private static void BuildRockTerrain(Dictionary<string, Sprite> sprites)
    {
        var rt = AssetDatabase.LoadAssetAtPath<RuleTile>(RuleTilePath);
        if (rt == null)
        {
            rt = ScriptableObject.CreateInstance<RuleTile>();
            AssetDatabase.CreateAsset(rt, RuleTilePath);
        }
        rt.m_TilingRules.Clear();
        rt.m_DefaultSprite = sprites["DB_Rock"];
        rt.m_DefaultGameObject = null;
        rt.m_DefaultColliderType = Tile.ColliderType.Sprite;

        AddRule(rt, sprites["DB_Rock_S"],   "L2 D2 R2");            // 1  孤立单格 / 1 格宽岩柱底格（顶+底+两侧全裸露）
        AddRule(rt, sprites["DB_Rock_TBL"], "U2 D2 L2 R1");         // 2  1 格高浮空平台左端（顶亮棱 + 底收边 + 左描边）
        AddRule(rt, sprites["DB_Rock_TBR"], "U2 D2 L1 R2");         // 3  1 格高浮空平台右端
        AddRule(rt, sprites["DB_Rock_TB"],  "U2 D2 L1 R1");         // 4  1 格高浮空平台中段 / 凹槽底面（顶亮棱 + 底收边）
        AddRule(rt, sprites["DB_Rock_T"],   "U2 L2 R2");            // 5  裸露岩顶（1 格宽，下方仍是岩石）
        AddRule(rt, sprites["DB_Rock_TL"],  "U2 L2 R1");            // 6  裸露岩顶左端
        AddRule(rt, sprites["DB_Rock_TR"],  "U2 L1 R2");            // 7  裸露岩顶右端
        AddRule(rt, new[] { sprites["DB_Rock_TC"], sprites["DB_Rock_TC2"] },
                "U2 L1 R1", true);                                  // 8  裸露岩顶中段（2 变体随机）
        AddRule(rt, sprites["DB_Rock_BL"],  "U1 D2 L2 R1");         // 9  悬空岩体底左角（= 凹形内角）
        AddRule(rt, sprites["DB_Rock_BR"],  "U1 D2 L1 R2");         // 10 悬空岩体底右角（= 凹形内角）
        AddRule(rt, sprites["DB_Rock_B"],   "U1 D2 L1 R1");         // 11 悬空岩体底边
        AddRule(rt, sprites["DB_Rock_V"],   "U1 D1 L2 R2");         // 12 窄岩柱中段
        AddRule(rt, sprites["DB_Rock_L"],   "U1 L2 R1");            // 13 岩体左侧壁
        AddRule(rt, sprites["DB_Rock_R"],   "U1 L1 R2");            // 14 岩体右侧壁
        AddRule(rt, new[] { sprites["DB_Rock"], sprites["DB_Rock_2"] },
                "U1 D1 L1 R1", true);                               // 15 内部填充（2 变体随机，兜底）

        rt.UpdateNeighborPositions();
        EditorUtility.SetDirty(rt);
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
        rule.m_PerlinScale = random ? VariantPerlinScale : 0.5f;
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
            val.Add(tok[1] - '0');   // 1=This(岩石)  2=NotThis(空/另一套 RuleTile)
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
