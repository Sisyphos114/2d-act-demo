// WaterReflectionBuilder.cs —— 王国(Kingdom)风格水面倒影一键构建（菜单 Tools → 构建王国水面倒影）
//   1. 建/复用材质 Assets/Art/Water/WaterReflectionMat.mat（Custom/WaterReflection shader）
//   2. 场景生成 WaterReflection/WaterSurface：一个横在地面下方的 Quad
//      水面线默认 y=-11.2（地面顶≈-10.94 略低），宽 320、深 10，sortingOrder=10（最前）
//   3. 挂 WaterReflection.cs：自动建镜像反射相机，编辑/运行模式都实时生效
//   重复执行会先删旧 WaterReflection 再重建。水面位置直接拖 WaterSurface 即可调整。
using UnityEngine;
using UnityEditor;

public static class WaterReflectionBuilder
{
    private const string ShaderPath = "Assets/Shaders/WaterReflection.shader";
    private const string MatPath = "Assets/Art/Water/WaterReflectionMat.mat";

    private const float WaterLineY = -11.2f;  // 水面线（Quad 顶边）
    private const float Width = 320f;         // 横向覆盖
    private const float Depth = 10f;          // 向下深度
    private const float CenterX = 0f;

    [MenuItem("Tools/构建王国水面倒影")]
    public static void Build()
    {
        var shader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
        if (shader == null)
        {
            EditorUtility.DisplayDialog("水面倒影", "找不到 shader：\n" + ShaderPath, "好");
            return;
        }

        // 材质
        var mat = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
        if (mat == null)
        {
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, MatPath);
        }
        mat.shader = shader;
        EditorUtility.SetDirty(mat);

        // 场景层级
        var old = GameObject.Find("WaterReflection");
        if (old != null) Object.DestroyImmediate(old);

        var root = new GameObject("WaterReflection");

        var surface = GameObject.CreatePrimitive(PrimitiveType.Quad);
        surface.name = "WaterSurface";
        var col = surface.GetComponent<Collider>();
        if (col != null) Object.DestroyImmediate(col);
        surface.transform.SetParent(root.transform, false);
        surface.transform.position = new Vector3(CenterX, WaterLineY - Depth * 0.5f, 0f);
        surface.transform.localScale = new Vector3(Width, Depth, 1f);

        var mr = surface.GetComponent<MeshRenderer>();
        mr.sharedMaterial = mat;
        mr.sortingOrder = 10; // 渲染在最前：盖住水面线以下的所有内容

        surface.AddComponent<WaterReflection>();

        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(
            UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene());

        Debug.Log("[水面倒影] 构建完成：WaterReflection/WaterSurface 已创建，水面线 y=" + WaterLineY +
                  "。调整位置：选中 WaterSurface 拖动/改 Scale；调效果：选中 WaterReflectionMat 改参数。");
    }
}
