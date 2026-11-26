using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// M06 城镇道路瓦片接入工具（幂等，只新增/更新本模块资源，不触碰 DeepBlue / Desert 与既有场景）。
///
/// 菜单：Tools/接入城镇道路瓦片集
///   1) 把 Assets/Art/Tiles/Town/*.png（50 张）按工程规范导入
///      （PPU=128 / Sprite Single / Point 过滤 / 无压缩 / 无 Mipmap / alphaIsTransparency / maxSize 2048 / Center pivot）
///   2) 每张图生成 Tile 资源 → Assets/Art/Tiles/TileAssets/Town/Tile_*.asset
///   3) 新建/重建两套 RuleTile：
///        · RT_TownRoad   （石板路，1 格宽道路网络，20 条规则 = 22 张瓦片）
///        · RT_TownGround （城镇地面，12 条规则，结构照搬 RT_GrassSurface）
///
/// 石板路形状语义（conn = 4 邻接掩码；开侧 = 无邻居方向 → 该侧加路沿）：
///   UDLR 十字口 / 空 死胡同 / 单通 端点 / 相对双通 直线 / 相邻双通 内外角 / 三通 T 口
///   四外角 = 相邻双通 + 共同对角【空】(凸角)；四内角 = 相邻双通 + 共同对角【实】(凹角)。
///
/// 【关键引擎语义】RuleTile.RuleMatch 里 Neighbor.This 是 `other == this`（实例引用相等）→
///   【另一套 RuleTile 一律判 NotThis（当作空）】。故：
///   · 道路开侧（挨着 RT_TownGround / RT_GrassSurface / RT_DesertSandSurface）自动判空 → 自动出路沿；
///   · RT_TownGround 与 RT_TownRoad / 其他地形跨套 → 各自按本套规则出边（跨套边角用手动件处理）。
/// </summary>
public static class TownRoadPaletteSetup
{
    public const string SrcDir = "Assets/Art/Tiles/Town";
    public const string TileDir = "Assets/Art/Tiles/TileAssets/Town";
    public const string RoadRuleTilePath = "Assets/Art/Tiles/RT_TownRoad.asset";
    public const string GroundRuleTilePath = "Assets/Art/Tiles/RT_TownGround.asset";
    public const int PPU = 128;

    /// <summary>变体随机 Perlin 密度（沿用既有实测：0.35 → 57/43 且色块 2~4 格）。</summary>
    public const float VariantPerlinScale = 0.35f;

    /// <summary>石板路：22 张（十字口/死胡同/端点×4/直线×2+变体×2/内外角×8/T 口×4）</summary>
    public static readonly string[] RoadNames =
    {
        "TR_Cross", "TR_Dead",
        "TR_E_U", "TR_E_D", "TR_E_L", "TR_E_R",
        "TR_H", "TR_H2", "TR_V", "TR_V2",
        "TR_O_NW", "TR_O_NE", "TR_O_SE", "TR_O_SW",
        "TR_I_NW", "TR_I_NE", "TR_I_SE", "TR_I_SW",
        "TR_T_U", "TR_T_D", "TR_T_L", "TR_T_R",
    };

    /// <summary>手动件：广场×2 / 石阶 / 路沿 / 排水沟 / 草地过渡 / 泥地过渡</summary>
    public static readonly string[] SpecialNames =
    {
        "TR_Plaza", "TR_Plaza_2", "TR_Step", "TR_Curb", "TR_Drain",
        "TG_Trans_Grass", "TG_Trans_Dirt",
    };

    /// <summary>城镇地面：21 张（源自 DeepBlue 草面/泥土族调色板派生）</summary>
    public static readonly string[] GroundNames =
    {
        "TG_Surface_C", "TG_Surface_C2", "TG_Surface_C3",
        "TG_Surface_L", "TG_Surface_R", "TG_Surface_S", "TG_Surface_T",
        "TG_Fill", "TG_Fill_2", "TG_Fill_3",
        "TG_Fill_L", "TG_Fill_R", "TG_Fill_V", "TG_Fill_B", "TG_Fill_BL", "TG_Fill_BR",
        "TG_Bare_TC", "TG_Bare_T", "TG_Bare_TL", "TG_Bare_TR", "TG_Bare_S",
    };

    // ---- 8 邻域偏移 ----
    private static readonly Vector3Int U = new Vector3Int(0, 1, 0);
    private static readonly Vector3Int D = new Vector3Int(0, -1, 0);
    private static readonly Vector3Int L = new Vector3Int(-1, 0, 0);
    private static readonly Vector3Int R = new Vector3Int(1, 0, 0);
    private static readonly Vector3Int NE = new Vector3Int(1, 1, 0);
    private static readonly Vector3Int NW = new Vector3Int(-1, 1, 0);
    private static readonly Vector3Int SE = new Vector3Int(1, -1, 0);
    private static readonly Vector3Int SW = new Vector3Int(-1, -1, 0);

    [MenuItem("Tools/接入城镇道路瓦片集")]
    public static void Setup()
    {
        EnsureFolder("Assets/Art/Tiles/TileAssets", "Town");

        var all = new List<string>();
        all.AddRange(RoadNames);
        all.AddRange(SpecialNames);
        all.AddRange(GroundNames);

        // ---------- 1. 导入设置 ----------
        var sprites = new Dictionary<string, Sprite>();
        foreach (var n in all)
        {
            string path = SrcDir + "/" + n + ".png";
            if (AssetDatabase.LoadAssetAtPath<Texture2D>(path) == null)
            {
                Debug.LogError("[TownRoad] 缺少 " + path + "，请先运行 E:\\sprite_scripts\\_m06_build_town_tiles.py 生成。");
                return;
            }
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);

            var ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti == null) { Debug.LogError("[TownRoad] 取不到 TextureImporter: " + path); return; }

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
            if (sp == null) { Debug.LogError("[TownRoad] 导入后取不到 Sprite: " + path); return; }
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

        // ---------- 3. 两套 RuleTile ----------
        BuildTownRoad(sprites);
        BuildTownGround(sprites);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[TownRoad] 完成：导入 " + all.Count + " 张城镇瓦片 + Tile 资源 + RT_TownRoad（20 规则/22 瓦片）+ " +
                  "RT_TownGround（12 规则）。既有 DeepBlue / Desert 资源未改动。");
    }

    /// <summary>RT_TownRoad：石板路网络。规则顺序 = 优先级（先匹配者胜），从最具体到最兜底。</summary>
    private static void BuildTownRoad(Dictionary<string, Sprite> s)
    {
        var rt = LoadOrCreate(RoadRuleTilePath);
        rt.m_TilingRules.Clear();
        rt.m_DefaultSprite = s["TR_Cross"];
        rt.m_DefaultGameObject = null;
        rt.m_DefaultColliderType = Tile.ColliderType.Sprite;

        // 1. 十字口（4 通）
        AddRule(rt, s["TR_Cross"], "U1 D1 L1 R1");
        // 2. 死胡同 / 孤立单格（0 通）
        AddRule(rt, s["TR_Dead"], "U2 D2 L2 R2");
        // 3. 端点（1 通，开口即该单通方向的反面 → 3 面路沿）
        AddRule(rt, s["TR_E_U"], "U1 D2 L2 R2");
        AddRule(rt, s["TR_E_D"], "U2 D1 L2 R2");
        AddRule(rt, s["TR_E_L"], "U2 D2 L1 R2");
        AddRule(rt, s["TR_E_R"], "U2 D2 L2 R1");
        // 4. 直线（相对双通；2 变体随机降重复感）
        AddRule(rt, new[] { s["TR_H"], s["TR_H2"] }, "U2 D2 L1 R1", true);
        AddRule(rt, new[] { s["TR_V"], s["TR_V2"] }, "U1 D1 L2 R2", true);
        // 5. 四内角（相邻双通 + 共同对角【实】→ 凹角）
        AddRule(rt, s["TR_I_NW"], "U2 D1 L2 R1 NW1");
        AddRule(rt, s["TR_I_NE"], "U2 D1 L1 R2 NE1");
        AddRule(rt, s["TR_I_SE"], "U1 D2 L1 R2 SE1");
        AddRule(rt, s["TR_I_SW"], "U1 D2 L2 R1 SW1");
        // 6. 四外角（相邻双通 + 共同对角【空】→ 凸角）
        AddRule(rt, s["TR_O_NW"], "U2 D1 L2 R1 NW2");
        AddRule(rt, s["TR_O_NE"], "U2 D1 L1 R2 NE2");
        AddRule(rt, s["TR_O_SE"], "U1 D2 L1 R2 SE2");
        AddRule(rt, s["TR_O_SW"], "U1 D2 L2 R1 SW2");
        // 7. T 口（3 通；TR_T_U = 开口朝上）
        AddRule(rt, s["TR_T_U"], "U2 D1 L1 R1");
        AddRule(rt, s["TR_T_D"], "U1 D2 L1 R1");
        AddRule(rt, s["TR_T_L"], "U1 D1 L2 R1");
        AddRule(rt, s["TR_T_R"], "U1 D1 L1 R2");

        rt.UpdateNeighborPositions();
        EditorUtility.SetDirty(rt);
    }

    /// <summary>RT_TownGround：城镇地面（结构照搬 RT_GrassSurface，12 规则）。</summary>
    private static void BuildTownGround(Dictionary<string, Sprite> s)
    {
        var rt = LoadOrCreate(GroundRuleTilePath);
        rt.m_TilingRules.Clear();
        rt.m_DefaultSprite = s["TG_Fill"];
        rt.m_DefaultGameObject = null;
        rt.m_DefaultColliderType = Tile.ColliderType.Sprite;

        AddRule(rt, s["TG_Surface_S"], "U2 D2 L2 R2");                        // 孤立单格
        AddRule(rt, s["TG_Surface_T"], "U2 L2 R2");                           // 桩顶
        AddRule(rt, s["TG_Surface_L"], "U2 L2 R1");                           // 地面左端
        AddRule(rt, s["TG_Surface_R"], "U2 L1 R2");                           // 地面右端
        AddRule(rt, new[] { s["TG_Surface_C"], s["TG_Surface_C2"] }, "U2 L1 R1", true); // 地面中段（2 变体）
        AddRule(rt, s["TG_Fill_BL"], "U1 D2 L2 R1");                          // 平台底左角
        AddRule(rt, s["TG_Fill_BR"], "U1 D2 L1 R2");                          // 平台底右角
        AddRule(rt, s["TG_Fill_B"], "U1 D2 L1 R1");                           // 平台底边
        AddRule(rt, s["TG_Fill_V"], "U1 D1 L2 R2");                           // 窄柱中段
        AddRule(rt, s["TG_Fill_L"], "U1 L2 R1");                              // 崖壁朝左
        AddRule(rt, s["TG_Fill_R"], "U1 L1 R2");                              // 崖壁朝右
        AddRule(rt, new[] { s["TG_Fill"], s["TG_Fill_2"] }, "U1 D1 L1 R1", true); // 内部填充（2 变体）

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
            int dirLen;
            string u = tok.ToUpperInvariant();
            // 先判 2 字符对角，再判 1 字符正交
            if (u.StartsWith("NE")) { p = NE; dirLen = 2; }
            else if (u.StartsWith("NW")) { p = NW; dirLen = 2; }
            else if (u.StartsWith("SE")) { p = SE; dirLen = 2; }
            else if (u.StartsWith("SW")) { p = SW; dirLen = 2; }
            else
            {
                switch (u[0])
                {
                    case 'U': p = U; dirLen = 1; break;
                    case 'D': p = D; dirLen = 1; break;
                    case 'L': p = L; dirLen = 1; break;
                    case 'R': p = R; dirLen = 1; break;
                    default: continue;
                }
            }
            pos.Add(p);
            val.Add(u[dirLen] - '0');   // 1=This  2=NotThis(空/另一套 RuleTile)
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
