using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 把场景里现有的每个角色都配成「可被玩家操控」，并建好角色切换中枢与 UI。
///
/// 幂等：重复执行只更新参数与名单，不会重复挂组件、不会生成第二套 UI。
/// 角色顺序 = Hero 第 1 个，Enemies 下按层级顺序 2..N（UI 上就是 1、2、3…）。
///
/// 参数按角色分档（体型/重量感），改完重跑本菜单即可。主角不在这里调 ——
/// 它的手感在 PlayerController 上，本菜单只负责登记与开关。
/// </summary>
public static class PlayableSetup
{
    private const string ScenePath = "Assets/Scenes/World_Demo.unity";
    private const string SwitchRootName = "CharacterSwitch";

    [MenuItem("Tools/测试场/4 - 配置可玩角色（幂等）")]
    public static void SetupMenu()
    {
        Debug.Log(Build());
    }

    public static string Build()
    {
        var sb = new StringBuilder();

        Scene scene = SceneManager.GetActiveScene();
        if (scene.path != ScenePath)
        {
            scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            sb.AppendLine("opened scene: " + scene.path);
        }

        // 清掉之前截图留下的临时相机
        var shotCam = GameObject.Find("__shotcam");
        if (shotCam != null) Object.DestroyImmediate(shotCam);

        // ---- 1. 收集角色：Hero 优先，然后 Enemies 下的所有子物体 ----
        var list = new System.Collections.Generic.List<PlayableCharacter>();
        int index = 0;

        GameObject hero = null;
        foreach (var go in scene.GetRootGameObjects())
        {
            if (go.CompareTag("Player")) { hero = go; break; }
        }
        if (hero != null)
        {
            var pc = EnsureComponent<PlayableCharacter>(hero);
            pc.displayName = "武士 · 主角";
            pc.rosterIndex = ++index;
            list.Add(pc);
            sb.AppendLine("1. " + hero.name + " → " + pc.displayName);
        }
        else sb.AppendLine("!! 找不到 tag=Player 的主角");

        var enemies = GameObject.Find("Enemies");
        if (enemies != null)
        {
            foreach (Transform child in enemies.transform)
            {
                var go = child.gameObject;
                if (!go.activeInHierarchy) continue;

                var pc = EnsureComponent<PlayableCharacter>(go);
                pc.displayName = NameFor(go);
                pc.rosterIndex = ++index;
                TuneFor(pc, go.name);
                list.Add(pc);
                sb.AppendLine(index + ". " + go.name + " → " + pc.displayName);
            }
        }

        // ---- 2. 切换中枢 + UI ----
        GameObject root = GameObject.Find(SwitchRootName);
        if (root == null)
        {
            root = new GameObject(SwitchRootName);
            sb.AppendLine("created " + SwitchRootName);
        }
        var roster = EnsureComponent<CharacterRoster>(root);
        roster.characters.Clear();
        roster.characters.AddRange(list);
        roster.startIndex = 0;
        roster.releaseResumesAI = true;

        EnsureComponent<CharacterSwitchUI>(root);

        EditorUtility.SetDirty(roster);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);

        sb.AppendLine("---");
        sb.AppendLine("角色总数: " + list.Count + "，场景已保存");
        return sb.ToString();
    }

    [MenuItem("Tools/测试场/5 - 校验可玩角色（只读）")]
    public static void ValidateMenu()
    {
        Debug.Log(Validate());
    }

    /// <summary>只读校验：名单完整性、受控状态、镜头目标</summary>
    public static string Validate()
    {
        var sb = new StringBuilder();
        var roster = Object.FindObjectOfType<CharacterRoster>();
        if (roster == null) return "!! 场景里没有 CharacterRoster";

        sb.AppendLine("roster 数量=" + roster.Count + " 当前=" + roster.CurrentIndex + " (" + roster.CurrentName + ")");
        for (int i = 0; i < roster.Count; i++)
        {
            var c = roster.characters[i];
            if (c == null) { sb.AppendLine("  " + (i + 1) + " : null"); continue; }
            string kind = c.GetComponent<SeedanceActor>() != null ? "seedance"
                        : c.GetComponent<PlayerController>() != null ? "hero"
                        : c.GetComponent<Animator>() != null ? "animator"
                        : c.GetComponent<SlimeNPC>() != null ? "slime" : "none";
            sb.AppendLine(string.Format("  {0,2}. {1,-22} {2,-9} controlled={3} pos={4}",
                i + 1, c.Name, kind, c.Controlled, c.transform.position));
        }

        var cam = Object.FindObjectOfType<CameraFollowPlayer>();
        sb.AppendLine("相机目标=" + (cam != null && cam.player != null ? cam.player.name : "null"));
        return sb.ToString();
    }

    // ============================================================
    // 名字
    // ============================================================
    private static string NameFor(GameObject go)
    {
        string n = go.name;
        switch (n)
        {
            case "Naiwa": return "奶蛙";
            case "Bomber": return "热气球投弹手";
            case "Samurai": return "武士 · 敌";
            case "Skeleton": return "骷髅兵";
            case "Raccoon": return "浣熊浪人";
            case "Werewolf": return "狼人";
            case "OrcCrossbow": return "兽人弩手";
            case "SkeletonMage": return "骷髅法师";
            case "WE_Raider_01": return "掠袭者";
            case "WE_PenguinBoss_01": return "企鹅首领";
            case "WE_StoneGolem_01": return "石像魔";
        }
        if (n.StartsWith("WE_Goblin_")) return "哥布林 " + Tail(n);
        if (n.StartsWith("WE_Slime_")) return "史莱姆 " + Tail(n);
        if (n.StartsWith("WE_Archer_")) return "哥布林弓手 " + Tail(n);
        return n;
    }

    /// <summary>取实例名末尾两位（01 → 1）</summary>
    private static string Tail(string n)
    {
        int i = n.LastIndexOf('_');
        if (i < 0 || i >= n.Length - 1) return "";
        string s = n.Substring(i + 1);
        int v;
        return int.TryParse(s, out v) ? v.ToString() : s;
    }

    // ============================================================
    // 参数分档
    // ============================================================
    private static void TuneFor(PlayableCharacter pc, string key)
    {
        // 默认值（中速中量级）
        pc.flying = false;
        pc.walkSpeed = 3.4f;
        pc.runSpeed = 6.2f;
        pc.jumpVelocity = 8.6f;
        pc.gravityScale = 3.2f;
        pc.maxAirJumps = 1;
        pc.ledgeGuard = true;

        switch (key)
        {
            // 飞行单位：不落地，空格上升 / S 下降
            case "Bomber":
                pc.flying = true;
                pc.flySpeed = 3.4f;
                pc.walkSpeed = 2.8f;
                pc.runSpeed = 4.2f;
                pc.ledgeGuard = false;
                break;

            // 重型：慢、跳得低
            case "WE_StoneGolem_01":
                pc.walkSpeed = 2.0f;
                pc.runSpeed = 3.4f;
                pc.jumpVelocity = 7.2f;
                pc.gravityScale = 4.0f;
                pc.maxAirJumps = 0;
                break;

            // 快速突进型
            case "Werewolf":
                pc.walkSpeed = 3.8f;
                pc.runSpeed = 7.0f;
                pc.jumpVelocity = 9.0f;
                break;
            case "Raccoon":
                pc.walkSpeed = 3.6f;
                pc.runSpeed = 6.6f;
                break;

            // 小型
            case "WE_Slime_01":
            case "WE_Slime_02":
            case "WE_Slime_03":
                pc.walkSpeed = 2.4f;
                pc.runSpeed = 3.6f;
                pc.jumpVelocity = 7.0f;
                pc.maxAirJumps = 0;
                break;

            // 中速
            case "Samurai":
            case "Skeleton":
                pc.walkSpeed = 3.3f;
                pc.runSpeed = 6.0f;
                break;
            case "OrcCrossbow":
                pc.walkSpeed = 3.0f;
                pc.runSpeed = 5.4f;
                break;
            case "SkeletonMage":
                pc.walkSpeed = 2.9f;
                pc.runSpeed = 5.2f;
                break;
            case "Naiwa":
                pc.walkSpeed = 3.2f;
                pc.runSpeed = 5.6f;
                break;
        }
    }

    private static T EnsureComponent<T>(GameObject go) where T : Component
    {
        var c = go.GetComponent<T>();
        if (c == null) c = go.AddComponent<T>();
        return c;
    }
}
