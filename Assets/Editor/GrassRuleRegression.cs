using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Tilemaps;

/// <summary>
/// M02-5：草地 RuleTile 8 形状回归矩阵 —— 生成独立验证场景。
///
/// 菜单：Tools/生成草地8形状回归场景
///   → 新建 Assets/Scenes/GrassRuleTest.unity
///     Grid(Cell 1,1,0) / Ground(Tilemap + Renderer + Collider2D, Ground 层) / 正交相机
///     以 RT_GrassSurface 铺 8 种形状：单格 / 直线 / 凸台 / 凹槽 / 平台边缘 / 内角 / T 口 / 十字口
///
/// 【不会】改动 TerrainTest.unity（生成前会先保存它）。
/// </summary>
public static class GrassRuleRegression
{
    public const string RuleTilePath = "Assets/Art/Tiles/RT_GrassSurface.asset";
    public const string ScenePath = "Assets/Scenes/GrassRuleTest.unity";

    private const int BoxW = 10;      // 每个形状的包围盒宽
    private const int BoxH = 8;       // 每个形状的包围盒高
    private const int Cols = 4;       // 每行放几个形状
    private const int GapX = 12;      // 形状盒横向间距（cell）
    private const int GapY = 10;      // 形状盒纵向间距（cell）

    // '#' = 铺瓦片   '.' = 空。每行自上而下。
    private static readonly string[][] Shapes =
    {
        // 0 单格
        new[] { "..........",
                "..........",
                ".....#....",
                "..........",
                "..........",
                ".........." },
        // 1 直线（5×3 实心条）
        new[] { "..........",
                "..#####...",
                "..#####...",
                "..#####...",
                "..........",
                ".........." },
        // 2 凸台（高台接平地）
        new[] { "..........",
                "..###.....",
                "..###.....",
                "##########",
                "##########",
                "##########" },
        // 3 凹槽（顶面开 1 格缺口）
        new[] { "..........",
                "..........",
                "####.#####",
                "##########",
                "##########",
                "##########" },
        // 4 平台边缘（悬空板 + 底边收口）
        new[] { "..........",
                ".########.",
                ".########.",
                "...####...",
                "..........",
                ".........." },
        // 5 内角（台阶：竖面一刀下去）
        new[] { "..........",
                "....######",
                "....######",
                "....######",
                "##########",
                "##########" },
        // 6 T 口（竖柱接横梁）
        new[] { "..........",
                "....##....",
                "....##....",
                "..######..",
                "..######..",
                ".........." },
        // 7 十字口
        new[] { "..........",
                "....##....",
                "....##....",
                "..######..",
                "..######..",
                "....##...." },
    };

    [MenuItem("Tools/生成草地8形状回归场景")]
    public static void Build()
    {
        var rule = AssetDatabase.LoadAssetAtPath<RuleTile>(RuleTilePath);
        if (rule == null)
        {
            Debug.LogError("[GrassReg] 缺少 " + RuleTilePath + "，请先执行 Tools/接入DeepBlue地形瓦片集");
            return;
        }

        EditorSceneManager.SaveOpenScenes();   // 先保存 TerrainTest，避免 NewScene 弹窗
        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

        // ---------- Grid ----------
        var gridGo = new GameObject("Grid");
        var grid = gridGo.AddComponent<Grid>();
        grid.cellSize = new Vector3(1f, 1f, 0f);
        grid.cellLayout = GridLayout.CellLayout.Rectangle;

        // ---------- Ground Tilemap ----------
        var groundGo = new GameObject("Ground");
        groundGo.transform.SetParent(gridGo.transform, false);
        int groundLayer = LayerMask.NameToLayer("Ground");
        if (groundLayer >= 0) groundGo.layer = groundLayer;
        else Debug.LogWarning("[GrassReg] 场景缺少 Ground 层（Layer 8），碰撞检测会失准");

        var tm = groundGo.AddComponent<Tilemap>();
        var tr = groundGo.AddComponent<TilemapRenderer>();
        int sortLayer = SortingLayer.NameToID("Ground");
        if (sortLayer != 0) tr.sortingLayerID = sortLayer;
        tr.sortingOrder = 0;
        groundGo.AddComponent<TilemapCollider2D>();

        // ---------- 铺 8 形状 ----------
        int maxCols = 0;
        int minY = int.MaxValue, maxY = int.MinValue;
        int minX = 0;

        for (int i = 0; i < Shapes.Length; i++)
        {
            int bx = (i % Cols) * GapX;
            int by = -(i / Cols) * GapY;          // 第二行整体下移
            var rows = Shapes[i];
            for (int r = 0; r < rows.Length; r++)
            {
                string line = rows[r];
                for (int c = 0; c < line.Length; c++)
                {
                    if (line[c] != '#') continue;
                    int cx = bx + c;
                    int cy = by - r;
                    tm.SetTile(new Vector3Int(cx, cy, 0), rule);
                    if (cx > maxCols) maxCols = cx;
                    if (cy < minY) minY = cy;
                    if (cy > maxY) maxY = cy;
                }
            }
        }
        tm.CompressBounds();

        // ---------- 相机 ----------
        var cam = Object.FindObjectOfType<Camera>();
        if (cam != null)
        {
            cam.orthographic = true;
            cam.orthographicSize = 14f;
            cam.transform.position = new Vector3(maxCols * 0.5f, (minY + maxY) * 0.5f, -10f);
            cam.transform.rotation = Quaternion.identity;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.10f, 0.11f, 0.14f, 1f);
        }

        if (maxCols == 0 && minY == int.MaxValue)
        {
            Debug.LogError("[GrassReg] 没铺出任何瓦片，请检查 Shapes 定义");
            return;
        }

        EditorSceneManager.SaveScene(scene, ScenePath);
        AssetDatabase.Refresh();
        Debug.Log("[GrassReg] 完成：8 形状已铺入 " + ScenePath +
                  "（地形范围 x∈[0," + maxCols + "] y∈[" + minY + "," + maxY + "]，相机 ortho=14）。");
    }
}
