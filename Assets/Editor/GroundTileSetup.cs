using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// 地面块布置工具：按 2D Tilemap 标准流程自动搭建一条测试地面。
/// 菜单：Tools/布置测试地面块
///
/// 完成：
///   1. 确保 Ground layer
///   2. 创建 Grid（Cell Size 1,1,0）→ 子物体 Ground（Tilemap + TilemapRenderer + TilemapCollider2D），Layer=Ground
///   3. 用切好的纯草地块（GrassTiles_09 / GrassTiles_10）生成 Tile 资源
///   4. 在 cell y=0 画一排 24 格
///   5. 把 Hero 放到地面上（碰撞顶 y=0.5，Hero 脚底对齐）
/// 重复执行会先清掉旧地面再重建，不会叠加。
/// </summary>
public static class GroundTileSetup
{
    private const string SheetPath = "Assets/Art/Tiles/01_GrassTiles.png";
    private const string TileAssetDir = "Assets/Art/Tiles/TileAssets";
    private const int GroundRowY = 0;       // 地面所在 cell 行
    private const int Length = 24;          // 地面格数

    // 纯草地块（无悬崖/水边）：index 9、10
    private static readonly int[] GroundSpriteIndexes = { 9, 10 };

    [MenuItem("Tools/布置测试地面块")]
    public static void Setup()
    {
        EnsureGroundLayer();

        // ---- Grid ----
        var gridGo = GameObject.Find("Grid");
        if (gridGo == null) gridGo = new GameObject("Grid");
        var grid = gridGo.GetComponent<Grid>();
        if (grid == null) grid = gridGo.AddComponent<Grid>();
        grid.cellSize = new Vector3(1f, 1f, 0f);
        grid.cellLayout = GridLayout.CellLayout.Rectangle;
        grid.cellSwizzle = GridLayout.CellSwizzle.XYZ;

        // ---- Ground Tilemap（先删旧的防叠加）----
        var oldGround = gridGo.transform.Find("Ground");
        if (oldGround != null) Object.DestroyImmediate(oldGround.gameObject);

        var groundGo = new GameObject("Ground");
        groundGo.transform.SetParent(gridGo.transform, false);
        groundGo.layer = LayerMask.NameToLayer("Ground");

        var tm = groundGo.AddComponent<Tilemap>();
        var tr = groundGo.AddComponent<TilemapRenderer>();
        tr.sortingOrder = 0;
        var col = groundGo.AddComponent<TilemapCollider2D>();

        // ---- 取切好的 Sprite ----
        var all = AssetDatabase.LoadAllAssetsAtPath(SheetPath);
        Sprite[] groundSprites = new Sprite[GroundSpriteIndexes.Length];
        for (int i = 0; i < GroundSpriteIndexes.Length; i++)
        {
            string want = string.Format("GrassTiles_{0:00}", GroundSpriteIndexes[i]);
            foreach (var o in all)
            {
                var s = o as Sprite;
                if (s != null && s.name == want) { groundSprites[i] = s; break; }
            }
            if (groundSprites[i] == null)
            {
                Debug.LogError("[GroundSetup] 缺少 Sprite " + want + "，请先执行 Tools/切片GrassTiles图集");
                return;
            }
        }

        // ---- 生成 Tile 资源（.asset）----
        if (!AssetDatabase.IsValidFolder(TileAssetDir))
            AssetDatabase.CreateFolder("Assets/Art/Tiles", "TileAssets");

        var tiles = new TileBase[groundSprites.Length];
        for (int i = 0; i < groundSprites.Length; i++)
        {
            string path = TileAssetDir + "/Tile_Grass_" + i + ".asset";
            var tile = AssetDatabase.LoadAssetAtPath<Tile>(path);
            if (tile == null)
            {
                tile = ScriptableObject.CreateInstance<Tile>();
                AssetDatabase.CreateAsset(tile, path);
            }
            tile.sprite = groundSprites[i];
            tile.colliderType = Tile.ColliderType.Sprite;  // 按 Sprite 轮廓生成碰撞
            EditorUtility.SetDirty(tile);
            tiles[i] = tile;
        }
        AssetDatabase.SaveAssets();

        // ---- 画一排（两块纯草地交替，草叶溢出相邻格形成无缝草顶）----
        int startX = -Length / 2;
        for (int i = 0; i < Length; i++)
        {
            var cellPos = new Vector3Int(startX + i, GroundRowY, 0);
            tm.SetTile(cellPos, tiles[i % tiles.Length]);
        }
        tm.CompressBounds();

        // ---- Hero 放到地面上 ----
        // cell y=0 → tile 中心世界 y=0；块高 1u → 碰撞顶 y=0.5
        // Hero CapsuleCollider 半高 0.875，中心 = 0.5 + 0.875 = 1.375
        var hero = GameObject.Find("Hero");
        if (hero != null)
        {
            hero.transform.position = new Vector3(0f, 1.375f, 0f);
        }

        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        EditorSceneManager.SaveOpenScenes();
        Debug.Log("[GroundSetup] 地面已布置：Grid/Ground（Ground层+TilemapCollider2D），24格，Hero 已放到地面。按 Play 测试 A/D 与 Space。");
    }

    private static void EnsureGroundLayer()
    {
        if (LayerMask.NameToLayer("Ground") >= 0) return;
        var tagManager = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
        var layers = tagManager.FindProperty("layers");
        for (int i = 8; i < layers.arraySize; i++)
        {
            var el = layers.GetArrayElementAtIndex(i);
            if (string.IsNullOrEmpty(el.stringValue))
            {
                el.stringValue = "Ground";
                tagManager.ApplyModifiedProperties();
                return;
            }
        }
    }
}
