using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// 把 7 张已切片图集里的全部 Sprite 批量生成为 Tile 资源，输出到 TileAssets。
/// 菜单：Tools/生成全部Tile资源
///
/// 输出结构：
///   Assets/Art/Tiles/TileAssets/
///       Grass/     GrassTiles_00..33.asset   （碰撞 = Sprite，地面）
///       Rocks/     Rocks_00..14.asset        （碰撞 = Sprite，阻挡）
///       Trees/     Trees_00..09.asset        （碰撞 = None，纯装饰）
///       Plants/    Plants_00..40.asset       （碰撞 = None）
///       Fences/    Fences_00..17.asset       （碰撞 = Sprite）
///       Platforms/ Platforms_00..21.asset    （碰撞 = Sprite，可站立）
///       Props/     Props_00..37.asset        （碰撞 = None）
///
/// 已存在的同名 Tile 会更新 sprite，不重复创建。根目录旧的 Tile_Grass_0/1 保留
/// （现有 Ground Tilemap 正在引用）。
/// </summary>
public static class TileAssetGenerator
{
    private const string TileDir = "Assets/Art/Tiles/TileAssets";

    private class Sheet
    {
        public string File;
        public string SubFolder;
        public Tile.ColliderType Collider;
        public Sheet(string file, string sub, Tile.ColliderType c) { File = file; SubFolder = sub; Collider = c; }
    }

    private static readonly Sheet[] Sheets =
    {
        new Sheet("01_GrassTiles.png",          "Grass",     Tile.ColliderType.Sprite),
        new Sheet("01_GrassTiles_SideView_DeepBlue.png", "DeepBlue", Tile.ColliderType.Sprite),
        new Sheet("02_Rocks.png",               "Rocks",     Tile.ColliderType.Sprite),
        new Sheet("03_Trees.png",               "Trees",     Tile.ColliderType.None),
        new Sheet("04_Plants.png",              "Plants",    Tile.ColliderType.None),
        new Sheet("05_FencesWalls.png",         "Fences",    Tile.ColliderType.Sprite),
        new Sheet("06_Platforms.png",           "Platforms", Tile.ColliderType.Sprite),
        new Sheet("07_DecorativeProps.png",     "Props",     Tile.ColliderType.None),
    };

    [MenuItem("Tools/生成全部Tile资源")]
    public static void Generate()
    {
        int total = 0;

        foreach (var sheet in Sheets)
        {
            string sheetPath = "Assets/Art/Tiles/" + sheet.File;
            var subAssets = AssetDatabase.LoadAllAssetsAtPath(sheetPath);

            string subDir = TileDir + "/" + sheet.SubFolder;
            if (!AssetDatabase.IsValidFolder(subDir))
                AssetDatabase.CreateFolder(TileDir, sheet.SubFolder);

            foreach (var o in subAssets)
            {
                var sprite = o as Sprite;
                if (sprite == null) continue;

                string tilePath = subDir + "/" + sprite.name + ".asset";
                var tile = AssetDatabase.LoadAssetAtPath<Tile>(tilePath);
                if (tile == null)
                {
                    tile = ScriptableObject.CreateInstance<Tile>();
                    AssetDatabase.CreateAsset(tile, tilePath);
                }
                tile.sprite = sprite;
                tile.colliderType = sheet.Collider;
                EditorUtility.SetDirty(tile);
                total++;
            }
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[TileGenerator] 完成：共 " + total + " 个 Tile 资源已生成到 " + TileDir + "（按 7 个类别分子文件夹）。");
    }
}
