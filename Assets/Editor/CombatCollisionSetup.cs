using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 战斗碰撞分层配置（幂等）。
///
/// 为什么要分层（用户 2026-11-06 的两个需求）：
///   ① 「闪避时切成无碰撞体积」→ 需要能单独开关玩家×敌人的碰撞，不分层做不到；
///   ② 「怪物可以重叠」→ 需要单独关掉敌人×敌人，同样要分层。
///
/// 层分配：
///   9  = Player   玩家（Player.prefab）
///   10 = Enemy    所有敌人（Goblin / GoblinArcher / Raider / Slime / PenguinBoss）
///   8  = Ground   地形（已存在，不动）
/// 其余保持 Default，地形/道具/水都在 Default，玩家与敌人照样被地形挡住。
///
/// 碰撞规则（运行时由 PhysicsLayers 兜底，这里只负责"资产上的静态部分"）：
///   Player × Enemy : **保持开启** —— 平时有体积，闪避期间临时忽略；
///   Enemy  × Enemy : **关闭**     —— 敌人可以重叠，不再互相顶开、不再把队友挤下平台。
///
/// 菜单：Tools/物理/1 - 碰撞分层（玩家 / 敌人 / 闪避穿透）
/// </summary>
public static class CombatCollisionSetup
{
    public const int PlayerLayer = 9;
    public const int EnemyLayer = 10;

    private static readonly string[] EnemyPrefabs =
    {
        "Assets/Prefabs/Goblin.prefab",
        "Assets/Prefabs/GoblinArcher.prefab",
        "Assets/Prefabs/Raider.prefab",
        "Assets/Prefabs/Slime.prefab",
        "Assets/Prefabs/PenguinBoss.prefab",
    };

    private const string PlayerPrefab = "Assets/Prefabs/Player.prefab";
    private const string TagManagerPath = "ProjectSettings/TagManager.asset";

    [MenuItem("Tools/物理/1 - 碰撞分层（玩家 / 敌人 / 闪避穿透）", false, 1)]
    public static void Apply()
    {
        EnsureLayerNames();
        AssetDatabase.Refresh();

        int pf = SetPrefabLayers();
        int sc = SetSceneLayers();

        EditorSceneManager.MarkAllScenesDirty();
        EditorSceneManager.SaveOpenScenes();
        AssetDatabase.SaveAssets();

        Debug.Log(string.Format(
            "[物理] 碰撞分层完成：层 {0}=Player / {1}=Enemy；prefab 改了 {2} 个，场景实例改了 {3} 个。" +
            "敌人×敌人碰撞由 PhysicsLayers 在运行时关闭（可重叠）；玩家×敌人平时开启、闪避期间临时忽略。",
            PlayerLayer, EnemyLayer, pf, sc));
    }

    // ------------------------------------------------------------
    // ① 层名（写 ProjectSettings/TagManager.asset）
    // ------------------------------------------------------------
    private static void EnsureLayerNames()
    {
        var assets = AssetDatabase.LoadAllAssetsAtPath(TagManagerPath);
        if (assets == null || assets.Length == 0) { Debug.LogError("[物理] 读不到 " + TagManagerPath); return; }

        var so = new SerializedObject(assets[0]);
        SerializedProperty layers = so.FindProperty("layers");
        if (layers == null || !layers.isArray) { Debug.LogError("[物理] TagManager.layers 结构异常"); return; }

        SetLayerName(layers, PlayerLayer, "Player");
        SetLayerName(layers, EnemyLayer, "Enemy");
        so.ApplyModifiedProperties();
        AssetDatabase.SaveAssets();
    }

    private static void SetLayerName(SerializedProperty layers, int index, string name)
    {
        if (index >= layers.arraySize) return;
        SerializedProperty e = layers.GetArrayElementAtIndex(index);
        if (e.stringValue == name) return;
        if (!string.IsNullOrEmpty(e.stringValue))
            Debug.LogWarning("[物理] 层 " + index + " 原本是 \"" + e.stringValue + "\"，被改成 \"" + name + "\"");
        e.stringValue = name;
    }

    // ------------------------------------------------------------
    // ② Prefab 层
    // ------------------------------------------------------------
    private static int SetPrefabLayers()
    {
        int n = 0;
        if (SetPrefabLayer(PlayerPrefab, PlayerLayer)) n++;
        foreach (string p in EnemyPrefabs)
            if (SetPrefabLayer(p, EnemyLayer)) n++;
        return n;
    }

    private static bool SetPrefabLayer(string path, int layer)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(path);
        if (root == null) { Debug.LogWarning("[物理] 跳过（不存在）：" + path); return false; }

        bool dirty = false;
        try
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t.gameObject.layer == layer) continue;
                t.gameObject.layer = layer;
                dirty = true;
            }
            if (dirty) PrefabUtility.SaveAsPrefabAsset(root, path);
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
        return dirty;
    }

    // ------------------------------------------------------------
    // ③ 场景里已放置的实例（prefab 层被 override 过的实例不会跟随 prefab）
    // ------------------------------------------------------------
    private static int SetSceneLayers()
    {
        int n = 0;
        Scene scene = SceneManager.GetActiveScene();
        if (!scene.IsValid()) return 0;

        var roots = new List<GameObject>();
        scene.GetRootGameObjects(roots);
        foreach (var r in roots)
        {
            foreach (var pc in r.GetComponentsInChildren<PlayerController>(true))
                n += SetGoLayer(pc.gameObject, PlayerLayer);
            foreach (var eh in r.GetComponentsInChildren<EnemyHealth>(true))
                n += SetGoLayer(eh.gameObject, EnemyLayer);
            foreach (var npc in r.GetComponentsInChildren<GoblinNPC>(true))
                n += SetGoLayer(npc.gameObject, EnemyLayer);
            foreach (var npc in r.GetComponentsInChildren<SlimeNPC>(true))
                n += SetGoLayer(npc.gameObject, EnemyLayer);
            foreach (var npc in r.GetComponentsInChildren<RaiderNPC>(true))
                n += SetGoLayer(npc.gameObject, EnemyLayer);
            foreach (var npc in r.GetComponentsInChildren<ArcherNPC>(true))
                n += SetGoLayer(npc.gameObject, EnemyLayer);
        }
        return n;
    }

    private static int SetGoLayer(GameObject go, int layer)
    {
        if (go == null || go.layer == layer) return 0;
        foreach (var t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
        return 1;
    }
}
