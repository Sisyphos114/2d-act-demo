using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// M05 前置：荒漠装饰 + 荒漠视差背景接入工具（幂等，只新增/重建「荒漠派生」资源）。
///
/// 菜单：Tools/接入荒漠装饰与背景
///
///   1) 视差背景四层：把 Assets/Art/Environment/{Sky,Cloud,FarMountain,MidScene}.png
///      的**导入设置整体复制**给 Assets/Art/Environment/Desert/ 同名文件
///      （尺寸逐张实测一致 → 直接沿用原图配置：Single / PPU100 / Bilinear / 无 Mipmap）。
///   2) 装饰图集 4 张：把 Assets/Art/Tiles/{02_Rocks,03_Trees,04_Plants,07_DecorativeProps}.png
///      的 .meta **整体复制**给 Assets/Art/Decor/Desert/ 同名文件，只替换 guid。
///      理由：这套图集是「松散拼贴装饰块」，矩形/pivot 必须与原图集**逐块一致**，
///      不能靠自动网格重切。原图集 sprite 已统一为 **Multiple + 底中 pivot (0.5,0)** → 直接继承。
///   3) 仙人掌（M05 新出）：cactus_00 / cactus_01 单图导入（PPU128 / Point / 无压缩 / 无 Mipmap / 底中 pivot）。
///   4) 生成装饰 Tile 资源 → Assets/Art/Tiles/TileAssets/Desert/{Rocks,Trees,Plants,Props,Cactus}/
///
/// 【不会】改动：原 7 张图集（Assets/Art/Tiles/0*.png）、原四层背景（Assets/Art/Environment/*.png）、
///               既有 TileAssets/{Rocks,Trees,Plants,Props} 与任何场景/脚本。
///
/// 【为什么用「复制 .meta」而不是 TextureImporter.spritesheet】
///   `TextureImporter.spritesheet` 在当前 Unity 版本已标记 [Obsolete]（MCP 反射实测 is_obsolete=true），
///   使用会污染 Console。改为「原样复制 .meta + 换新 GUID」，结果确定、无警告，且矩形/pivot 逐块一致。
/// </summary>
public static class DesertDecorSetup
{
    public const string DecorDir = "Assets/Art/Decor/Desert";
    public const string EnvDir = "Assets/Art/Environment/Desert";
    public const string TileDir = "Assets/Art/Tiles/TileAssets/Desert";
    public const int PPU = 128;

    private class Sheet
    {
        public string Orig;
        public string Desert;
        public string Sub;
        public Tile.ColliderType Collider;
        public Sheet(string orig, string desert, string sub, Tile.ColliderType c)
        {
            Orig = orig; Desert = desert; Sub = sub; Collider = c;
        }
    }

    /// <summary>装饰图集（原图 → 荒漠派生图 → TileAssets 子目录 → 碰撞类型）。
    /// 碰撞沿用 TileAssetGenerator 的口径：Rocks 可站/阻挡 = Sprite，其余纯装饰 = None。</summary>
    private static readonly Sheet[] Sheets =
    {
        new Sheet("Assets/Art/Tiles/02_Rocks.png",            DecorDir + "/02_Rocks.png",            "Rocks",  Tile.ColliderType.Sprite),
        new Sheet("Assets/Art/Tiles/03_Trees.png",            DecorDir + "/03_Trees.png",            "Trees",  Tile.ColliderType.None),
        new Sheet("Assets/Art/Tiles/04_Plants.png",           DecorDir + "/04_Plants.png",           "Plants", Tile.ColliderType.None),
        new Sheet("Assets/Art/Tiles/07_DecorativeProps.png",  DecorDir + "/07_DecorativeProps.png",  "Props",  Tile.ColliderType.None),
    };

    private static readonly string[] EnvNames = { "Sky", "Cloud", "FarMountain", "MidScene" };
    private static readonly string[] Cacti = { "cactus_00", "cactus_01" };

    [MenuItem("Tools/接入荒漠装饰与背景")]
    public static void Setup()
    {
        EnsureFolder(TileDir, "Rocks");
        EnsureFolder(TileDir, "Trees");
        EnsureFolder(TileDir, "Plants");
        EnsureFolder(TileDir, "Props");
        EnsureFolder(TileDir, "Cactus");

        int metaCopied = 0;

        // ---------- 1. 荒漠视差背景四层：整份复制原图导入设置 ----------
        foreach (var n in EnvNames)
        {
            string orig = "Assets/Art/Environment/" + n + ".png";
            string desert = EnvDir + "/" + n + ".png";
            if (!File.Exists(orig) || !File.Exists(desert))
            {
                Debug.LogError("[DesertDecor] 缺少 " + orig + " 或 " + desert + "，请先运行 E:\\sprite_scripts\\_m05_derive_bg.py。");
                return;
            }
            CopyMetaWithNewGuid(orig, desert);
            metaCopied++;
        }

        // ---------- 2. 荒漠装饰图集四张：整份复制原图集 .meta（含每块 sprite 矩形 + 底中 pivot）----------
        foreach (var s in Sheets)
        {
            if (!File.Exists(s.Orig) || !File.Exists(s.Desert))
            {
                Debug.LogError("[DesertDecor] 缺少 " + s.Orig + " 或 " + s.Desert + "，请先运行 E:\\sprite_scripts\\_m05_derive_decor.py。");
                return;
            }
            CopyMetaWithNewGuid(s.Orig, s.Desert);
            metaCopied++;
        }

        AssetDatabase.Refresh();

        // ---------- 3. 仙人掌（新出图单图导入）----------
        foreach (var c in Cacti)
        {
            string p = DecorDir + "/" + c + ".png";
            if (!File.Exists(p)) { Debug.LogError("[DesertDecor] 缺少 " + p); return; }

            AssetDatabase.ImportAsset(p, ImportAssetOptions.ForceUpdate);
            var ti = AssetImporter.GetAtPath(p) as TextureImporter;
            if (ti == null) { Debug.LogError("[DesertDecor] 取不到 TextureImporter: " + p); return; }

            ti.textureType = TextureImporterType.Sprite;
            ti.spriteImportMode = SpriteImportMode.Single;
            ti.spritePixelsPerUnit = PPU;
            ti.filterMode = FilterMode.Point;
            ti.textureCompression = TextureImporterCompression.Uncompressed;
            ti.mipmapEnabled = false;
            ti.alphaIsTransparency = true;
            ti.maxTextureSize = 512;          // 实际 128×256 → 取 ≥ 实际尺寸的 2 的幂
            ti.wrapMode = TextureWrapMode.Clamp;
            ti.npotScale = TextureImporterNPOTScale.None;
            ti.sRGBTexture = true;

            var ps = new TextureImporterSettings();
            ti.ReadTextureSettings(ps);
            ps.spriteMeshType = SpriteMeshType.Tight;
            ps.spriteAlignment = (int)SpriteAlignment.Custom;
            ps.spritePivot = new Vector2(0.5f, 0f);   // 装饰块约定：底中
            ps.spriteExtrude = 1;
            ti.SetTextureSettings(ps);

            ti.SaveAndReimport();
        }

        AssetDatabase.Refresh();

        // ---------- 4. 生成装饰 Tile 资源 ----------
        int tiles = 0;
        foreach (var s in Sheets) tiles += MakeTiles(s.Desert, s.Sub, s.Collider);
        foreach (var c in Cacti) tiles += MakeTiles(DecorDir + "/" + c + ".png", "Cactus", Tile.ColliderType.Sprite);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[DesertDecor] 完成：复制 " + metaCopied + " 份导入设置（4 背景 + 4 装饰图集），" +
                  "导入 " + Cacti.Length + " 张仙人掌，生成 " + tiles + " 个荒漠装饰 Tile 到 " + TileDir + "。原资源未改动。");
    }

    /// <summary>读原 .meta 全文，只把顶部 guid 换成新的唯一 GUID，写到目标 .png.meta。
    /// 因两侧贴图尺寸逐张实测一致，矩形/pivot/导入设置可**整体继承**。</summary>
    private static void CopyMetaWithNewGuid(string origAssetPath, string dstAssetPath)
    {
        string origMeta = origAssetPath + ".meta";
        string dstMeta = dstAssetPath + ".meta";
        string text = File.ReadAllText(origMeta);

        string newGuid = System.Guid.NewGuid().ToString("N");
        text = Regex.Replace(text, @"^guid: [0-9a-f]{32}$", "guid: " + newGuid, RegexOptions.Multiline);

        File.WriteAllText(dstMeta, text);
    }

    /// <summary>把某张贴图里的全部 Sprite 生成为 Tile 资源（已存在则只更新 sprite，不重建）。</summary>
    private static int MakeTiles(string sheetPath, string subFolder, Tile.ColliderType collider)
    {
        string subDir = TileDir + "/" + subFolder;
        if (!AssetDatabase.IsValidFolder(subDir)) AssetDatabase.CreateFolder(TileDir, subFolder);

        int n = 0;
        foreach (var o in AssetDatabase.LoadAllAssetsAtPath(sheetPath))
        {
            var sp = o as Sprite;
            if (sp == null) continue;

            string tilePath = subDir + "/" + sp.name + ".asset";
            var tile = AssetDatabase.LoadAssetAtPath<Tile>(tilePath);
            if (tile == null)
            {
                tile = ScriptableObject.CreateInstance<Tile>();
                AssetDatabase.CreateAsset(tile, tilePath);
            }
            tile.sprite = sp;
            tile.colliderType = collider;
            tile.color = Color.white;
            EditorUtility.SetDirty(tile);
            n++;
        }
        return n;
    }

    private static void EnsureFolder(string parent, string child)
    {
        if (!AssetDatabase.IsValidFolder(parent + "/" + child))
            AssetDatabase.CreateFolder(parent, child);
    }
}
