// DeepBlueTilesSlicer.cs —— 01_GrassTiles_SideView_DeepBlue.png 一键切片（菜单 Tools → 切片DeepBlue图集）
//   图集 1536×1024，共 33 块（alpha 连通域 bbox，与旧 GrassTiles 同管线）。
//   导入：Multiple / PPU128 / Point / 无压缩 / 无mipmap / Center pivot（地面块约定）。
//   命名：DeepBlue_00 .. DeepBlue_32
using UnityEngine;
using UnityEditor;

public static class DeepBlueTilesSlicer
{
    private const string SheetPath = "Assets/Art/Tiles/01_GrassTiles_SideView_DeepBlue.png";

    // rect 坐标为 Unity 纹理空间（原点左下），由 scipy 连通域分析生成
    private static readonly Rect[] Rects =
    {
        new Rect( 162, 683, 140, 134), new Rect( 162, 534, 140, 135),
        new Rect( 315, 683, 139, 135), new Rect( 316, 534, 138, 134),
        new Rect( 471, 683, 146, 135), new Rect( 471, 534, 145, 134),
        new Rect( 633, 683, 139, 135), new Rect( 633, 534, 139, 134),
        new Rect( 787, 683, 140, 135), new Rect( 787, 534, 140, 135),
        new Rect( 943, 683, 136, 135), new Rect( 943, 533, 136, 135),
        new Rect(1092, 683, 137, 137), new Rect(1092, 533, 137, 135),
        new Rect(1242, 533, 135, 135), new Rect(1243, 683, 134, 135),
        new Rect(1392, 683, 127, 135), new Rect(1392, 533, 127, 136),
        new Rect(  23, 370, 125, 143), new Rect( 163, 370, 139, 144),
        new Rect( 315, 370, 140, 143), new Rect( 471, 370, 146, 143),
        new Rect( 633, 370, 139, 143), new Rect( 788, 370, 140, 143),
        new Rect( 943, 369, 136, 144), new Rect(1093, 370, 204, 143),
        new Rect(1316, 369,  55, 144), new Rect(1391, 370, 128, 143),
        new Rect(  23, 157, 308, 185), new Rect( 348, 157, 333, 185),
        new Rect( 696, 153, 328, 189), new Rect(1042, 157, 336, 185),
        new Rect(1395, 157, 119, 183),
    };

    [MenuItem("Tools/切片DeepBlue图集")]
    public static void Slice()
    {
        var ti = AssetImporter.GetAtPath(SheetPath) as TextureImporter;
        if (ti == null)
        {
            EditorUtility.DisplayDialog("切片DeepBlue图集", "找不到贴图：\n" + SheetPath, "好");
            return;
        }

        ti.textureType = TextureImporterType.Sprite;
        ti.spriteImportMode = SpriteImportMode.Multiple;
        ti.spritePixelsPerUnit = 128;
        ti.filterMode = FilterMode.Point;
        ti.textureCompression = TextureImporterCompression.Uncompressed;
        ti.mipmapEnabled = false;
        ti.maxTextureSize = 2048;
        ti.alphaIsTransparency = true;

        var metas = new SpriteMetaData[Rects.Length];
        for (int i = 0; i < Rects.Length; i++)
        {
            var smd = new SpriteMetaData();
            smd.name = "DeepBlue_" + i.ToString("00");
            smd.rect = Rects[i];
            smd.alignment = (int)SpriteAlignment.Center;
            smd.pivot = new Vector2(0.5f, 0.5f);
            metas[i] = smd;
        }
        ti.spritesheet = metas;
        ti.SaveAndReimport();

        Debug.Log("[DeepBlueSlicer] 完成：33 块已切片（DeepBlue_00..32）。可再执行 Tools/生成全部Tile资源 生成 Tile。");
    }
}
