using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// ============================================================
// 角色渲染排序统一器
// 解决的问题：新敌人 prefab 只设了 SortingOrder、没设 SortingLayer，
//             默认落在 Default 层；而 Hero / PenguinNPC / 场景装饰都在 Gameplay 层，
//             结果新敌人被插在错误的排序上下文里（2026-10-19 哥布林踩过）。
// 约定：**所有游戏内角色一律 SortingLayer = Gameplay**，前后关系只用 Order in Layer 调。
//       当前基准：Hero=10、PenguinNPC=5、敌人=1（高于装饰 0）。
// 用法：菜单 Tools/敌人/0 - 统一排序层（Gameplay）   幂等，可随时重跑
//       EnemyMount 放进场景时也会自动调用 Apply，新增敌人不用记得手动设。
// ============================================================
public static class ActorSorting
{
    public const string LayerName = "Gameplay";
    public const int DefaultOrder = 1;

    /// <summary>把一个角色（含其子物体）的 SpriteRenderer 统一到 Gameplay 层。</summary>
    public static void Apply(GameObject go, int order = DefaultOrder)
    {
        if (go == null) return;
        foreach (var sr in go.GetComponentsInChildren<SpriteRenderer>(true))
        {
            sr.sortingLayerName = LayerName;
            if (order >= 0) sr.sortingOrder = order;
        }
    }

    /// <summary>改 prefab 资产本身（新实例才会继承）。</summary>
    public static bool ApplyToPrefab(string prefabPath, int order = DefaultOrder)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
        if (prefab == null) return false;
        var root = PrefabUtility.LoadPrefabContents(prefabPath);
        try
        {
            Apply(root, order);
            PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            return true;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    [MenuItem("Tools/敌人/0 - 统一排序层（Gameplay）", false, 0)]
    public static void ApplyAll()
    {
        int nPrefab = 0, nScene = 0;

        foreach (var path in EnemyMount.PrefabPaths)
        {
            if (!System.IO.File.Exists(path)) continue;
            if (ApplyToPrefab(path)) nPrefab++;
        }

        var scene = EditorSceneManager.GetActiveScene();
        if (scene.isLoaded)
        {
            foreach (var name in EnemyMount.ActorNames)
            {
                var go = FindInScene(name);
                if (go == null) continue;
                Apply(go);
                nScene++;
            }
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log($"[ActorSorting] 已统一到 {LayerName} 层：prefab={nPrefab} 场景实例={nScene}（order={DefaultOrder}）");
    }

    /// <summary>自检：返回不符合约定的角色名列表。</summary>
    public static string Report()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("=== 排序层自检（期望 " + LayerName + "）===");
        foreach (var name in EnemyMount.ActorNames)
        {
            var go = FindInScene(name);
            if (go == null) { sb.AppendLine(name + "：不在场景"); continue; }
            var sr = go.GetComponent<SpriteRenderer>();
            if (sr == null) { sb.AppendLine(name + "：无 SpriteRenderer"); continue; }
            bool ok = sr.sortingLayerName == LayerName;
            sb.AppendLine($"{name}：{(ok ? "✅" : "❌")} layer={sr.sortingLayerName} order={sr.sortingOrder}");
        }
        return sb.ToString();
    }

    private static GameObject FindInScene(string name)
    {
        var scene = SceneManager.GetActiveScene();
        foreach (var root in scene.GetRootGameObjects())
        {
            var t = FindRecursive(root.transform, name);
            if (t != null) return t.gameObject;
        }
        return null;
    }

    private static Transform FindRecursive(Transform t, string name)
    {
        if (t.name == name) return t;
        for (int i = 0; i < t.childCount; i++)
        {
            var r = FindRecursive(t.GetChild(i), name);
            if (r != null) return r;
        }
        return null;
    }
}
