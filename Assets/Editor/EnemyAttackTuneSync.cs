using System.Reflection;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 把各 Brain 里 <c>MakeDefaultAttacks()</c> 的招式参数**写回 prefab**。
///
/// 为什么需要这个菜单：prefab 上序列化的 <c>attacks</c> 数组会盖掉代码里的默认值 ——
/// <c>EnsureDefaultAttacks()</c> 只要发现 attacks 不为空就直接返回，所以**改了代码默认值不等于改了线上数值**。
/// 2026-11-06 就踩过一次：代码里 windup 改成 0.7，prefab 里还是 0.5，实际跑的一直是旧值。
///
/// 用法：改完 Brain 里的默认招式参数，跑一次本菜单；然后进 Play 验收。
/// 反过来，如果你想在 Inspector 里逐只微调，就别跑这个菜单（会被覆盖回代码值）。
///
/// 菜单：Tools/敌人/11 - 同步招式参数（代码 → prefab）
/// </summary>
public static class EnemyAttackTuneSync
{
    private static readonly string[] Prefabs =
    {
        "Assets/Prefabs/Goblin.prefab",
        "Assets/Prefabs/GoblinArcher.prefab",
        "Assets/Prefabs/Raider.prefab",
        "Assets/Prefabs/Slime.prefab",
        "Assets/Prefabs/Samurai.prefab",   // 2026-11-12 武士完整 AI 接入
    };

    [MenuItem("Tools/敌人/11 - 同步招式参数（代码 → prefab）", false, 11)]
    public static void SyncAll()
    {
        int ok = 0, fail = 0;
        foreach (string path in Prefabs)
        {
            if (Sync(path)) ok++; else fail++;
        }
        AssetDatabase.SaveAssets();
        Debug.Log("[招式同步] 完成：成功 " + ok + " 个，失败 " + fail + " 个。" +
                  "（prefab 上的 attacks 会覆盖代码默认值，改完默认参数务必跑一次这个菜单）");
    }

    private static bool Sync(string path)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(path);
        if (root == null) { Debug.LogWarning("[招式同步] 找不到 prefab：" + path); return false; }

        try
        {
            // 找出挂在根节点上的 *Brain（EnemyAgentBase 的子类）
            MonoBehaviour brain = null;
            foreach (MonoBehaviour mb in root.GetComponents<MonoBehaviour>())
            {
                if (mb != null && mb is EnemyAgentBase) { brain = mb; break; }
            }
            if (brain == null)
            {
                Debug.LogWarning("[招式同步] " + path + " 上没有 EnemyAgentBase 子类，跳过");
                return false;
            }

            MethodInfo make = brain.GetType().GetMethod(
                "MakeDefaultAttacks", BindingFlags.Public | BindingFlags.Static);
            if (make == null)
            {
                Debug.LogWarning("[招式同步] " + brain.GetType().Name + " 没有 public static MakeDefaultAttacks()，跳过");
                return false;
            }

            AttackSpec[] def = make.Invoke(null, null) as AttackSpec[];
            if (def == null || def.Length == 0)
            {
                Debug.LogWarning("[招式同步] " + brain.GetType().Name + " 默认招式为空，跳过");
                return false;
            }

            var agent = brain as EnemyAgentBase;
            agent.attacks = def;
            EditorUtility.SetDirty(brain);
            PrefabUtility.SaveAsPrefabAsset(root, path);

            var sb = new System.Text.StringBuilder();
            sb.Append("[招式同步] ").Append(brain.GetType().Name).Append("：");
            foreach (AttackSpec s in def)
            {
                if (s == null) continue;
                sb.Append("\n  · ").Append(s.name)
                  .Append("  定格 ").Append(s.windupHold.ToString("0.00"))
                  .Append("s + 前摇 ").Append(s.windup.ToString("0.00"))
                  .Append("s → 命中 ").Append(s.HitTime.ToString("0.00")).Append("s");
            }
            Debug.Log(sb.ToString());
            return true;
        }
        catch (System.Exception e)
        {
            Debug.LogError("[招式同步] " + path + " 失败：" + e.Message);
            return false;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }
}
