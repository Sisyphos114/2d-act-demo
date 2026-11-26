using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 修「Game 视图显示 Display 1 / No cameras rendering」。
///
/// 症状：Game 视图一片灰、左上角写 "Display 1  No cameras rendering"，
///       Console 没报错、Hierarchy 里 Main Camera 也在、enabled 也勾着。
///
/// 根因：相机的 **Target Texture 被指定成一张 RenderTexture**（`Camera.targetTexture`）。
///       相机一旦有 Target Texture，输出就进了那张离屏纹理，**不再交给屏幕**，
///       Game 视图没相机可显示 → 报这句话。
///       （World_Demo 2026-10-23 踩到：`m_TargetTexture: {fileID: 1339423296}`，
///        而场景里根本没有定义这个 fileID → 是一条**丢失引用**，
///        典型成因是 RT 资产被删了、相机上的引用没清。）
///
/// 处理：把所有相机的 targetTexture 清空（渲染回屏幕）。
///       幂等：已经是 None 的相机不动，重跑不会改坏东西。
///
/// 菜单：Tools/相机/修复渲染目标 - 渲回屏幕（幂等）
/// </summary>
public static class CameraOutputFix
{
    [MenuItem("Tools/相机/修复渲染目标 - 渲回屏幕（幂等）", false, 20)]
    public static void Fix()
    {
        Scene scene = EditorSceneManager.GetActiveScene();
        if (!scene.isLoaded)
        {
            Debug.LogWarning("[CameraOutputFix] 没有已加载的场景");
            return;
        }

        var cams = new System.Collections.Generic.List<Camera>();
        foreach (var root in scene.GetRootGameObjects())
            cams.AddRange(root.GetComponentsInChildren<Camera>(true));

        int fixedCount = 0;
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("=== 相机渲染目标检查（" + scene.name + "）===");

        foreach (var c in cams)
        {
            if (c.targetTexture == null)
            {
                sb.AppendLine("  ✅ " + Path(c) + "  → 已渲染到屏幕（无需处理）");
                continue;
            }

            string rtName = c.targetTexture != null ? c.targetTexture.name : "(null)";
            Undo.RecordObject(c, "CameraOutputFix " + c.name);
            c.targetTexture = null;
            EditorUtility.SetDirty(c);
            fixedCount++;
            sb.AppendLine("  🔧 " + Path(c) + "  Target Texture「" + rtName + "」已清空 → 渲回屏幕");
        }

        if (cams.Count == 0)
            sb.AppendLine("  ⚠️ 场景里一个 Camera 都没有");

        if (fixedCount > 0)
        {
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            sb.AppendLine("  场景已保存：" + scene.path);
        }
        else
        {
            sb.AppendLine("  没有需要修的相机（本次未写场景）");
        }

        Debug.Log(sb.ToString());
    }

    /// <summary>自检（不写场景）：打印每台相机的输出去向。</summary>
    [MenuItem("Tools/相机/检查渲染目标", false, 21)]
    public static void Report()
    {
        Scene scene = EditorSceneManager.GetActiveScene();
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("=== 相机输出自检（" + scene.name + "）===");
        foreach (var root in scene.GetRootGameObjects())
        {
            foreach (var c in root.GetComponentsInChildren<Camera>(true))
                sb.AppendLine("  " + Path(c) + "  targetTexture="
                    + (c.targetTexture != null ? c.targetTexture.name : "None（渲染到屏幕）")
                    + "  enabled=" + c.enabled + "  depth=" + c.depth);
        }
        Debug.Log(sb.ToString());
    }

    private static string Path(Camera c)
    {
        var t = c.transform;
        string p = t.name;
        while (t.parent != null) { t = t.parent; p = t.name + "/" + p; }
        return p;
    }
}
