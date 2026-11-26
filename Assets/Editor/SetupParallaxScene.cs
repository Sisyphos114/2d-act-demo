using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 视差场景配置工具（2026-09-21 基础视差版，无循环无克隆）。
/// 菜单：Tools/配置视差与相机跟随
///
/// 四层因子：Sky 0.99 / Cloud 0.95 / FarMountain 0.90 / MidScene 0.80
/// 清理：删除场景里所有残留的 (Clone) 副本（旧版 Start 克隆的运行时残留）。
/// 不改 Sorting Order / Hero / CameraFollowPlayer / Tile 结构。
/// </summary>
public static class SetupParallaxScene
{
    private static readonly (string layer, float factor)[] Layers =
    {
        ("Sky",         0.99f),
        ("Cloud",       0.95f),
        ("FarMountain", 0.90f),
        ("MidScene",    0.80f),
    };

    [MenuItem("Tools/配置视差与相机跟随")]
    public static void Setup()
    {
        var root = GameObject.Find("ParallaxBackground");

        // ---- 清理：删除所有 (Clone) 副本（旧版 Start 克隆残留）----
        if (root != null) CleanClones(root.transform);

        // ---- 四层视差：设因子，确保挂了 Parallax2D ----
        foreach (var (layer, factor) in Layers)
        {
            Transform layerT = root != null ? root.transform.Find(layer) : null;
            if (layerT == null)
            {
                var layerGo = GameObject.Find(layer);
                layerT = layerGo != null ? layerGo.transform : null;
            }
            if (layerT == null) { Debug.LogWarning("[SetupParallax] 未找到层 " + layer); continue; }

            // 在层物体及其子物体（Tile0）上找/挂 Parallax2D
            var p = layerT.GetComponent<Parallax2D>();
            if (p == null)
            {
                var tile0 = layerT.Find("Tile0");
                if (tile0 != null) p = tile0.GetComponent<Parallax2D>();
                if (p == null && tile0 != null) p = tile0.gameObject.AddComponent<Parallax2D>();
                else if (p == null) p = layerT.gameObject.AddComponent<Parallax2D>();
            }
            p.parallaxFactor = factor;
        }

        // ---- 相机：tag + CameraFollowPlayer + Hero ----
        var cam = Camera.main != null ? Camera.main : Object.FindObjectOfType<Camera>();
        if (cam == null) { Debug.LogWarning("[SetupParallax] 场景中无相机"); }
        else
        {
            if (cam.tag != "MainCamera") cam.tag = "MainCamera";
            var oldDriver = cam.GetComponent<ParallaxCameraDriver>();
            if (oldDriver != null) Object.DestroyImmediate(oldDriver);
            var cfp = cam.GetComponent<CameraFollowPlayer>();
            if (cfp == null) cfp = cam.gameObject.AddComponent<CameraFollowPlayer>();
            cfp.smoothSpeed = 0.08f;

            var hero = GameObject.Find("Hero");
            if (hero != null)
            {
                var so = new SerializedObject(cfp);
                so.FindProperty("player").objectReferenceValue = hero.transform;
                so.ApplyModifiedProperties();
            }
            else Debug.LogWarning("[SetupParallax] 未找到 Hero，请手动拖入 player");
        }

        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        EditorSceneManager.SaveOpenScenes();
        Debug.Log("[SetupParallax] 配置完成。基础视差（无循环无克隆），Sky0.99/Cloud0.95/Far0.90/Mid0.80。");
    }

    private static void CleanClones(Transform parent)
    {
        for (int i = parent.childCount - 1; i >= 0; i--)
        {
            var child = parent.GetChild(i);
            if (child.name.Contains("(Clone)")) { Object.DestroyImmediate(child.gameObject); continue; }
            CleanClones(child);
        }
    }
}
