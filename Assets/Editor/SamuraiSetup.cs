using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// ============================================================
// 武士循环素材接入（幂等）
//
// 2026-11-11：用户自制绿幕精灵表 → 统一 Idle 基准出片 → 循环剪辑，
// 9 条 clip（Idle / Walk / Run / Jump / ParryGuard / ParryCounter / LightB / LightC / Heavy）
// 全部量化首尾可衔接；本入口把精灵表切成网格、生成 prefab、放进 World_Demo，
// 并按体型表落地 scale，最后给场景实例挂一个按键调试器方便逐条验收。
//
// 用法：
//   菜单 Tools/敌人/14 - 武士循环接入（幂等）
//   或 Unity -batchmode -quit -executeMethod SamuraiSetup.RunFromCLI
//
// 为什么单独包一层：EnemyMount.MountNewActors() 要求「已有打开的场景」，
// batchmode 启动时没有活动场景，必须先显式 OpenScene。
// ============================================================
public static class SamuraiSetup
{
    private const string ScenePath = "Assets/Scenes/World_Demo.unity";

    [MenuItem("Tools/敌人/14 - 武士循环接入（幂等）", false, 14)]
    public static void RunFromMenu()
    {
        Run();
    }

    public static void RunFromCLI()
    {
        bool ok = Run();
        if (Application.isBatchMode && !ok)
            EditorApplication.Exit(1);
    }

    public static bool Run()
    {
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        if (!scene.isLoaded)
        {
            Debug.LogError("[SamuraiSetup] 打不开场景 " + ScenePath);
            return false;
        }

        AssetDatabase.Refresh();
        // 全链：切图 → prefab → 只放新角色 → 排序层 → 碰撞箱 → 体型 → 自检
        NewActorSetup.RunAll();
        AttachClipTester();
        EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();
        Debug.Log("[SamuraiSetup] 武士循环接入完成；场景已保存 " + ScenePath);
        Debug.Log(NewActorSetup.Report());
        return true;
    }

    /// <summary>
    /// 给场景里的武士实例挂按键调试器（幂等）。只挂实例、不改 prefab：
    /// 调试器是临时件，正式战斗接入后删实例上的组件即可。
    /// </summary>
    private static void AttachClipTester()
    {
        GameObject go = GameObject.Find("Samurai");
        if (go == null)
        {
            Debug.LogWarning("[SamuraiSetup] 场景里没找到 Samurai，跳过动作调试器挂载");
            return;
        }
        SamuraiClipTester tester = go.GetComponent<SamuraiClipTester>();
        if (tester == null) tester = go.AddComponent<SamuraiClipTester>();
        // 正式 AI 接入后不再自动轮播：轮播会关掉 Locomotion 并锁死 clip，武士将永远不出招。
        // 手动逐条验收仍走 6/7/8/9，按 0 恢复巡逻。
        tester.autoDemoNew = false;
        EditorUtility.SetDirty(tester);
        Debug.Log("[SamuraiSetup] 动作调试器已挂到场景实例 Samurai（按键 6/7/8/9/0，自动轮播已关）");
    }
}
