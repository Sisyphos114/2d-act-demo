// WaterUnderMaskBuilder.cs —— 浸水染色一键构建（菜单 Tools → 构建浸水染色）
//   1. 清理已废弃的高光泡沫带方案：场景里的 WaterTilemap 根（含 WaterSurfaceGrid/
//      WaterSurface Tilemap/旧 WaterUnderMask/失效脚本）与高光带资产一并删除。
//   2. 场景根新建/复用 WaterUnderMask 物体，挂 WaterUnderMask.cs（全场景 Sprite 浸水变色）。
//   3. 水位线自动取 WaterReflection/WaterSurface(Quad) 顶边，取不到用默认 -11.2。
//   不碰 WaterReflection 镜面反射水面及场景里其他任何水物体。
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class WaterUnderMaskBuilder
{
    private const float DefaultWaterY = -11.2f;

    [MenuItem("Tools/构建浸水染色")]
    public static void Build()
    {
        float waterY = DetectWaterLineY();
        CleanupLegacy();

        var go = GameObject.Find("WaterUnderMask");
        if (go == null) go = new GameObject("WaterUnderMask");
        // 旧版若挂在 WaterTilemap 下已被删，这里兜底确保在场景根
        if (go.transform.parent != null) go.transform.SetParent(null, true);

        var mask = go.GetComponent<WaterUnderMask>();
        if (mask == null) mask = go.AddComponent<WaterUnderMask>();
        mask.waterLevelY = waterY;
        mask.Rescan();

        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        AssetDatabase.SaveAssets();
        Debug.Log("[浸水染色] 完成：水位线 y=" + waterY + "。" +
                  "选中 WaterUnderMask 可调 Wet Color/水位线。记得 Ctrl+S 保存场景。");
    }

    // ---- 取 WaterReflection/WaterSurface(Quad) 的顶边 Y 作为水位线 ----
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

    // ---- 清理废弃的高光泡沫带方案残留 ----
    private static void CleanupLegacy()
    {
        // 1. 场景：整个 WaterTilemap 根（高光 Tilemap + 旧控制器 + 旧遮罩物体）
        var root = GameObject.Find("WaterTilemap");
        if (root != null)
        {
            Object.DestroyImmediate(root);
            Debug.Log("[浸水染色] 已删除旧高光带方案：WaterTilemap");
        }
        // Grid 下可能残留旧版 WaterUnderMask(Tilemap)/WaterSurfaceGrid
        var grid = GameObject.Find("Grid");
        if (grid != null)
        {
            foreach (string childName in new[] { "WaterUnderMask", "WaterSurfaceGrid" })
            {
                var child = grid.transform.Find(childName);
                if (child != null)
                {
                    Object.DestroyImmediate(child.gameObject);
                    Debug.Log("[浸水染色] 已删除旧方案残留：Grid/" + childName);
                }
            }
            // 旧 WaterLevelController 脚本已删，清掉 Grid 上的失效脚本组件
            GameObjectUtility.RemoveMonoBehavioursWithMissingScript(grid);
        }

        // 2. 资产：程序化生成的高光带贴图与 Tile（可能已被手动删，删前判存在）
        AssetDatabase.DeleteAsset("Assets/Art/Water/WaterHighlightTile.asset");
        AssetDatabase.DeleteAsset("Assets/Art/Water/WaterHighlightStrip.png");
    }
}
