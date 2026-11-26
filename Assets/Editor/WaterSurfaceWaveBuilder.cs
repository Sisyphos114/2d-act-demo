// WaterSurfaceWaveBuilder.cs —— 动态水面波纹 Mesh 一键构建（菜单 Tools → 构建水面波纹Mesh）
//   1. 建/复用材质 Assets/Art/Water/WaterSurfaceWave.mat（Custom/WaveLine，吃顶点色）。
//   2. 场景根创建 WaterSurface（MeshFilter + MeshRenderer + WaterSurfaceWave），
//      SortingLayer=WaterSurface（在 Water/WaterReflection 之上、Foreground 之下）。
//   3. Y 自动对齐 WaterReflection/WaterSurface(Quad) 顶边（水位线）。
//   4. 清理已废弃的 Tile 高光带方案残留（WaterTilemap 根 / Grid 下旧子物体）。
//   镜面倒影 WaterReflection 完全不动。
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class WaterSurfaceWaveBuilder
{
    private const string ShaderPath = "Assets/Shaders/WaveLine.shader";
    private const string MatPath = "Assets/Art/Water/WaterSurfaceWave.mat";
    private const float DefaultWaterY = -11.2f;

    [MenuItem("Tools/构建水面波纹Mesh")]
    public static void Build()
    {
        var shader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
        if (shader == null)
        {
            EditorUtility.DisplayDialog("水面波纹", "找不到 shader：\n" + ShaderPath, "好");
            return;
        }

        var mat = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
        if (mat == null)
        {
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, MatPath);
        }
        mat.shader = shader;
        EditorUtility.SetDirty(mat);

        CleanupLegacy();

        float waterY = DetectWaterLineY();

        var go = GameObject.Find("WaterSurface");
        // 同名只认场景根上的独立物体（WaterReflection 下的 Quad 同名但有父物体，不能动）
        if (go != null && go.transform.parent != null) go = null;
        if (go == null) go = new GameObject("WaterSurface");
        go.transform.SetPositionAndRotation(new Vector3(0f, waterY, 0f), Quaternion.identity);

        var mf = go.GetComponent<MeshFilter>();
        if (mf == null) mf = go.AddComponent<MeshFilter>();
        var mr = go.GetComponent<MeshRenderer>();
        if (mr == null) mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.sortingLayerName = "WaterSurface";
        mr.sortingOrder = 0;

        if (go.GetComponent<WaterSurfaceWave>() == null)
            go.AddComponent<WaterSurfaceWave>();

        // 浸水染色的水位线保持与波纹一致
        var mask = Object.FindObjectOfType<WaterUnderMask>();
        if (mask != null) mask.waterLevelY = waterY;

        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        AssetDatabase.SaveAssets();
        Debug.Log("[水面波纹] 完成：WaterSurface 动态波纹 Mesh 已对齐水位线 y=" + waterY +
                  "。幅度/波长/速度/颜色在该物体的 WaterSurfaceWave 组件上调。记得 Ctrl+S 保存场景。");
    }

    private static float DetectWaterLineY()
    {
        var refl = GameObject.Find("WaterReflection");
        if (refl != null)
        {
            var quad = refl.transform.Find("WaterSurface");
            if (quad != null)
                return quad.position.y + quad.lossyScale.y * 0.5f;
        }
        return DefaultWaterY;
    }

    // ---- 清理废弃的 Tile 高光泡沫带残留（镜面倒影不受影响）----
    private static void CleanupLegacy()
    {
        var root = GameObject.Find("WaterTilemap");
        if (root != null)
        {
            Object.DestroyImmediate(root);
            Debug.Log("[水面波纹] 已删除旧 Tile 高光带：WaterTilemap");
        }
        var grid = GameObject.Find("Grid");
        if (grid != null)
        {
            foreach (string childName in new[] { "WaterSurfaceGrid" })
            {
                var child = grid.transform.Find(childName);
                if (child != null)
                {
                    Object.DestroyImmediate(child.gameObject);
                    Debug.Log("[水面波纹] 已删除旧方案残留：Grid/" + childName);
                }
            }
        }
        AssetDatabase.DeleteAsset("Assets/Art/Water/WaterHighlightTile.asset");
        AssetDatabase.DeleteAsset("Assets/Art/Water/WaterHighlightStrip.png");
    }
}
