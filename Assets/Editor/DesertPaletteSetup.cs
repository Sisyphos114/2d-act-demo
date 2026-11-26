using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// M05 前置 P0-4：荒漠地形调色板接入工具（幂等，只新增不覆盖既有资源）。
///
/// 菜单：Tools/接入荒漠地形瓦片集
///   1) 把 Assets/Art/Tiles/Desert/DR_*.png（38 张）按工程规范导入
///      （PPU=128 / Sprite Single / Point 过滤 / 无压缩 / 无 Mipmap / alphaIsTransparency / maxSize 2048 / Center pivot）
///   2) 为每张图生成 Tile 资源 → Assets/Art/Tiles/TileAssets/Desert/Tile_DR_*.asset
///   3) 新建/重建三套荒漠 RuleTile：
///        · RT_DesertSandSurface（沙面地面，12 条规则，结构照搬 RT_GrassSurface）
///        · RT_DesertCliff（荒漠崖体，8 条规则，结构照搬 RT_DirtCliff）
///        · RT_DesertRock（荒漠岩石，15 条规则，结构照搬 RT_RockTerrain）
///
/// 【宗旨】R3 已定调「地形系统做工具，内容按主题换调色板/Tile，不做第二套规则体系」——
///          本脚本只换 Sprite 引用，**规则表与邻接语义逐条照搬**，因此荒漠地形与 DeepBlue 地形行为完全一致。
///
/// 【不会】改动：DeepBlue 全部 38 张瓦片、RT_GrassSurface / RT_DirtCliff / RT_RockTerrain、
///               Ground Rule Tile.asset、任何场景与角色控制器。
///
/// 【关键引擎语义】RuleTile.RuleMatch 里 Neighbor.This 是 `other == this`（实例引用相等），
///   所以【另一套 RuleTile 会被判为 NotThis（当作空）】——荒漠沙面下方的荒漠崖体同样被判为「空」，
///   与 DeepBlue 里草面/泥土的关系完全同构。故 RT_DesertCliff 亦【不写 U 约束】。
/// </summary>
public static class DesertPaletteSetup
{
    public const string SrcDir = "Assets/Art/Tiles/Desert";
    public const string TileDir = "Assets/Art/Tiles/TileAssets/Desert";
    public const string SandRuleTilePath = "Assets/Art/Tiles/RT_DesertSandSurface.asset";
    public const string CliffRuleTilePath = "Assets/Art/Tiles/RT_DesertCliff.asset";
    public const string RockRuleTilePath = "Assets/Art/Tiles/RT_DesertRock.asset";
    public const int PPU = 128;

    /// <summary>变体随机的 Perlin 密度。沿用既有实测结论：0.35 → 57/43 且色块 2~4 格；scale≥1 会全部落到中间索引。</summary>
    public const float VariantPerlinScale = 0.35f;

    /// <summary>沙面族 7 张（源自草面）</summary>
    public static readonly string[] SandNames =
    {
        "DR_Sand_C", "DR_Sand_C2", "DR_Sand_C3", "DR_Sand_L", "DR_Sand_R", "DR_Sand_S", "DR_Sand_T",
    };

    /// <summary>崖体族 14 张（源自泥土）</summary>
    public static readonly string[] CliffNames =
    {
        "DR_Cliff", "DR_Cliff_2", "DR_Cliff_3", "DR_Cliff_L", "DR_Cliff_R", "DR_Cliff_V",
        "DR_Cliff_B", "DR_Cliff_BL", "DR_Cliff_BR",
        "DR_Cliff_TC", "DR_Cliff_T", "DR_Cliff_TL", "DR_Cliff_TR", "DR_Cliff_S",
    };

    /// <summary>岩石族 17 张（源自岩石）</summary>
    public static readonly string[] RockNames =
    {
        "DR_Rock", "DR_Rock_2", "DR_Rock_L", "DR_Rock_R", "DR_Rock_V",
        "DR_Rock_B", "DR_Rock_BL", "DR_Rock_BR",
        "DR_Rock_TC", "DR_Rock_TC2", "DR_Rock_TL", "DR_Rock_TR", "DR_Rock_T", "DR_Rock_S",
        "DR_Rock_TB", "DR_Rock_TBL", "DR_Rock_TBR",
    };

    private static readonly Vector3Int U = new Vector3Int(0, 1, 0);
    private static readonly Vector3Int D = new Vector3Int(0, -1, 0);
    private static readonly Vector3Int L = new Vector3Int(-1, 0, 0);
    private static readonly Vector3Int R = new Vector3Int(1, 0, 0);

    [MenuItem("Tools/接入荒漠地形瓦片集")]
    public static void Setup()
    {
        EnsureFolder("Assets/Art/Tiles/TileAssets", "Desert");

        var all = new List<string>();
        all.AddRange(SandNames);
        all.AddRange(CliffNames);
        all.AddRange(RockNames);

        // ---------- 1. 导入设置 ----------
        var sprites = new Dictionary<string, Sprite>();
        foreach (var n in all)
        {
            string path = SrcDir + "/" + n + ".png";
            if (AssetDatabase.LoadAssetAtPath<Texture2D>(path) == null)
            {
                Debug.LogError("[DesertPalette] 缺少 " + path + "，请先运行 E:\\sprite_scripts\\_m05_derive_desert.py 生成。");
                return;
            }
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);

            var ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti == null) { Debug.LogError("[DesertPalette] 取不到 TextureImporter: " + path); return; }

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
            ps.spritePivot = new Vector2(0.5f, 0.5f);
            ps.spriteAlignment = (int)SpriteAlignment.Center;
            ps.spriteExtrude = 1;
            ti.SetTextureSettings(ps);

            ti.SaveAndReimport();

            var sp = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (sp == null) { Debug.LogError("[DesertPalette] 导入后取不到 Sprite: " + path); return; }
            sprites[n] = sp;
        }

        // ---------- 2. Tile 资源 ----------
        foreach (var n in all)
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

        // ---------- 3. 三套 RuleTile ----------
        BuildSandSurface(sprites);
        BuildCliff(sprites);
        BuildRock(sprites);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[DesertPalette] 完成：导入 " + all.Count + " 张荒漠瓦片 + Tile 资源 + " +
                  "RT_DesertSandSurface / RT_DesertCliff / RT_DesertRock。既有 DeepBlue 资源未改动。");
    }

    /// <summary>RT_DesertSandSurface：沙面地面（含荒漠崖体规则）。规则顺序 = 优先级，语义照搬 RT_GrassSurface。</summary>
    private static void BuildSandSurface(Dictionary<string, Sprite> sprites)
    {
        var rt = LoadOrCreate(SandRuleTilePath);
        rt.m_TilingRules.Clear();
        rt.m_DefaultSprite = sprites["DR_Cliff"];
        rt.m_DefaultGameObject = null;
        rt.m_DefaultColliderType = Tile.ColliderType.Sprite;

        AddRule(rt, sprites["DR_Sand_S"],  "U2 D2 L2 R2"); // 孤立单格 / 1 格宽沙顶
        AddRule(rt, sprites["DR_Sand_T"],  "U2 L2 R2");    // 1 格宽沙顶（下接本套沙面）
        AddRule(rt, sprites["DR_Sand_L"],  "U2 L2 R1");    // 地面左端
        AddRule(rt, sprites["DR_Sand_R"],  "U2 L1 R2");    // 地面右端
        AddRule(rt, new[] { sprites["DR_Sand_C"], sprites["DR_Sand_C2"] },
                "U2 L1 R1", true);                          // 地面中段（2 变体随机）
        AddRule(rt, sprites["DR_Cliff_BL"], "U1 D2 L2 R1"); // 平台底左角
        AddRule(rt, sprites["DR_Cliff_BR"], "U1 D2 L1 R2"); // 平台底右角
        AddRule(rt, sprites["DR_Cliff_B"],  "U1 D2 L1 R1"); // 平台底边
        AddRule(rt, sprites["DR_Cliff_V"],  "U1 D1 L2 R2"); // 窄柱中段
        AddRule(rt, sprites["DR_Cliff_L"],  "U1 L2 R1");    // 崖壁朝左
        AddRule(rt, sprites["DR_Cliff_R"],  "U1 L1 R2");    // 崖壁朝右
        AddRule(rt, new[] { sprites["DR_Cliff"], sprites["DR_Cliff_2"] },
                "U1 D1 L1 R1", true);                       // 内部填充（2 变体随机）

        rt.UpdateNeighborPositions();
        EditorUtility.SetDirty(rt);
    }

    /// <summary>RT_DesertCliff：荒漠崖体（【不写 U 约束】，语义照搬 RT_DirtCliff）。</summary>
    private static void BuildCliff(Dictionary<string, Sprite> sprites)
    {
        var rt = LoadOrCreate(CliffRuleTilePath);
        rt.m_TilingRules.Clear();
        rt.m_DefaultSprite = sprites["DR_Cliff"];
        rt.m_DefaultGameObject = null;
        rt.m_DefaultColliderType = Tile.ColliderType.Sprite;

        AddRule(rt, sprites["DR_Cliff_S"],  "L2 D2 R2"); // 孤立单格
        AddRule(rt, sprites["DR_Cliff_BL"], "L2 D2 R1"); // 底左角
        AddRule(rt, sprites["DR_Cliff_BR"], "L1 D2 R2"); // 底右角
        AddRule(rt, sprites["DR_Cliff_B"],  "L1 D2 R1"); // 底边
        AddRule(rt, sprites["DR_Cliff_V"],  "L2 D1 R2"); // 窄柱中段
        AddRule(rt, sprites["DR_Cliff_L"],  "L2 D1 R1"); // 左侧壁
        AddRule(rt, sprites["DR_Cliff_R"],  "L1 D1 R2"); // 右侧壁
        AddRule(rt, new[] { sprites["DR_Cliff"], sprites["DR_Cliff_2"] },
                "L1 D1 R1", true);                       // 内部填充（2 变体随机）

        rt.UpdateNeighborPositions();
        EditorUtility.SetDirty(rt);
    }

    /// <summary>RT_DesertRock：荒漠岩石（裸露岩顶 / 岩体 / 悬空岩底 / 1 格高平台）。语义照搬 RT_RockTerrain。</summary>
    private static void BuildRock(Dictionary<string, Sprite> sprites)
    {
        var rt = LoadOrCreate(RockRuleTilePath);
        rt.m_TilingRules.Clear();
        rt.m_DefaultSprite = sprites["DR_Rock"];
        rt.m_DefaultGameObject = null;
        rt.m_DefaultColliderType = Tile.ColliderType.Sprite;

        AddRule(rt, sprites["DR_Rock_S"],   "L2 D2 R2");            // 1  孤立单格 / 1 格宽岩柱底格
        AddRule(rt, sprites["DR_Rock_TBL"], "U2 D2 L2 R1");         // 2  1 格高浮空平台左端
        AddRule(rt, sprites["DR_Rock_TBR"], "U2 D2 L1 R2");         // 3  1 格高浮空平台右端
        AddRule(rt, sprites["DR_Rock_TB"],  "U2 D2 L1 R1");         // 4  1 格高浮空平台中段 / 凹槽底面
        AddRule(rt, sprites["DR_Rock_T"],   "U2 L2 R2");            // 5  裸露岩顶（1 格宽）
        AddRule(rt, sprites["DR_Rock_TL"],  "U2 L2 R1");            // 6  裸露岩顶左端
        AddRule(rt, sprites["DR_Rock_TR"],  "U2 L1 R2");            // 7  裸露岩顶右端
        AddRule(rt, new[] { sprites["DR_Rock_TC"], sprites["DR_Rock_TC2"] },
                "U2 L1 R1", true);                                  // 8  裸露岩顶中段（2 变体随机）
        AddRule(rt, sprites["DR_Rock_BL"],  "U1 D2 L2 R1");         // 9  悬空岩体底左角
        AddRule(rt, sprites["DR_Rock_BR"],  "U1 D2 L1 R2");         // 10 悬空岩体底右角
        AddRule(rt, sprites["DR_Rock_B"],   "U1 D2 L1 R1");         // 11 悬空岩体底边
        AddRule(rt, sprites["DR_Rock_V"],   "U1 D1 L2 R2");         // 12 窄岩柱中段
        AddRule(rt, sprites["DR_Rock_L"],   "U1 L2 R1");            // 13 岩体左侧壁
        AddRule(rt, sprites["DR_Rock_R"],   "U1 L1 R2");            // 14 岩体右侧壁
        AddRule(rt, new[] { sprites["DR_Rock"], sprites["DR_Rock_2"] },
                "U1 D1 L1 R1", true);                               // 15 内部填充（2 变体随机，兜底）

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
            val.Add(tok[1] - '0');   // 1=This  2=NotThis(空/另一套 RuleTile)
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
