// SceneGrassTilesCleaner.cs —— 删除场景中所有手动放置的 GrassTiles 方块（菜单 Tools → 删除场景中GrassTiles方块）
//   只删场景里名字以 "GrassTiles_" 开头的 GameObject（含 "GrassTiles_02 (3)" 这类复制体）。
//   不影响：Tilemap 里画的格子（不是 GameObject）、Assets 里的图集/切片/Tile 资源。
using UnityEngine;
using UnityEditor;
using System.Collections.Generic;

public static class SceneGrassTilesCleaner
{
    [MenuItem("Tools/删除场景中GrassTiles方块")]
    public static void Clean()
    {
        var all = Object.FindObjectsOfType<GameObject>(true); // 含未激活
        var targets = new List<GameObject>();
        foreach (var go in all)
            if (go.name.StartsWith("GrassTiles_"))
                targets.Add(go);

        if (targets.Count == 0)
        {
            EditorUtility.DisplayDialog("清理GrassTiles", "场景中没有找到 GrassTiles_ 开头的物体。", "好");
            return;
        }

        foreach (var go in targets)
            Object.DestroyImmediate(go);

        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(
            UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene());

        Debug.Log("[清理GrassTiles] 已删除 " + targets.Count + " 个场景方块（Assets 资源未动）。");
    }
}
