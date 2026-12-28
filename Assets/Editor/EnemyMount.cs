using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// ============================================================
// 敌人「放进场景」装配器（幂等）
// 解决的问题：GoblinSetup 只生成了 prefab，没有实例化进场景，
//             导致 Hierarchy 里看不到敌人、游戏里也打不到。
// 用法：菜单 Tools/敌人/1 - 放进场景（幂等）
//       或命令行 -executeMethod EnemyMount.MountAllFromCLI
// 幂等：场景里已有同名实例 → 只校正位置/父子/激活，不重复创建。
// 扩展：新敌人在 Entries 里加一行即可（如掠夺者 Raider）。
// ============================================================
public static class EnemyMount
{
    private class MountEntry
    {
        public string prefabPath;
        public string parentName;
        public Vector3 position;
        /// <summary>是否把 y 吸附到该 x 处的地面（地形改过之后不必再手改坐标）</summary>
        public bool snapToGround = true;
    }

    // ------------------------------------------------------------
    // 配置：要放进场景的敌人
    // 位置只写 x，y 由 snapToGround 从 Ground 图层射线求出（pivot 在脚底）。
    // 2026-10-22 修正：地形换成 SampleScene 的新 Tilemap 后，地面在 y≈-8.98，
    // 而旧配置写的是 y≈-3.01 —— 敌人一进 Play 就悬空下坠，哥布林/弓手直接掉出地图被销毁，
    // 表现就是"敌人没有 AI、站着不动"。
    // 另外地面只覆盖 x ∈ [-23, -3.5]，原来把哥布林放在 x=1.5、弓手放在 x=10 都在虚空里。
    // ------------------------------------------------------------
    private static readonly MountEntry[] Entries =
    {
        new MountEntry
        {
            prefabPath = "Assets/Prefabs/Goblin.prefab",
            parentName = "NPCs",
            position   = new Vector3(-7.8f, -8.98f, 0f),
        },
        // 掠夺者（精英）：Assets/Editor/RaiderSetup.cs 建好 prefab 后即可放进场景
        new MountEntry
        {
            prefabPath = "Assets/Prefabs/Raider.prefab",
            parentName = "NPCs",
            position   = new Vector3(-11.5f, -8.98f, 0f),
        },
        // 哥布林弓手（远程）：Assets/Editor/ArcherSetup.cs 建好 prefab 后即可放进场景
        new MountEntry
        {
            prefabPath = "Assets/Prefabs/GoblinArcher.prefab",
            parentName = "NPCs",
            position   = new Vector3(-16f, -8.98f, 0f),
        },
        // ---- 2026-11-09 新角色 ----
        // 注意：当前 World_Demo 的地形是 Ground_Desert（x∈[0,85]，顶面 y=1.0），
        // 上面三条 x<0 / y=-8.98 是旧地形的坐标，玩家（Hero x=6）根本走不到那边。
        // 新角色一律放在玩家右侧的实地上，且只通过 MountNewActors() 放置，
        // 避免全量 MountAll 把老敌人重新挪回虚空。
        new MountEntry
        {
            prefabPath = "Assets/Prefabs/Naiwa.prefab",
            parentName = "Enemies",
            // 相机 ortho=4.22、中心 x=6 → 可见约 x∈[-1.5,13.5]，
            // 放 x=9 才稳稳落在画面中部（x=13 会贴到右边缘几乎看不见）。
            position   = new Vector3(9f, 1.0f, 0f),
        },
        // 飞行单位：吊篮底缘离地 2.0u（= 脚底 y=3.0，地面顶面 y=1.0）。
        // 2026-11-09 升到 boss 2.50x 后角色高 3.53u，若仍放 3.5 则气球顶到 y≈7.01，
        // 而相机 visible 顶只有 7.22（ortho 4.22 / 中心 y=3），会贴住画面上边缘。
        // snapToGround 会把盒底吸到地面，必须关掉。
        new MountEntry
        {
            prefabPath = "Assets/Prefabs/Bomber.prefab",
            parentName = "Enemies",
            position   = new Vector3(11f, 3.0f, 0f),
            snapToGround = false,
        },
        // 2026-11-11 武士：地面单位，放在投弹手右侧实地上（相机可见 x∈[-1.5,13.5]），
        // 与奶蛙 x=9 / 投弹手 x=11 拉开距离，避免重叠。y 由 snapToGround 吸到地面顶面。
        new MountEntry
        {
            prefabPath = "Assets/Prefabs/Samurai.prefab",
            parentName = "Enemies",
            position   = new Vector3(12.5f, 1.0f, 0f),
        },
        // 2026-11-15 骷髅兵（Wave1 03）：地面单位，巡逻区 [6.2,7.8]，左侧紧邻玩家出生点 x=6.0，
        // 右侧接奶蛙 [8,10]，四只怪在相机可见区 x∈[-1.5,13.5] 内互不叠精灵。
        new MountEntry
        {
            prefabPath = "Assets/Prefabs/Skeleton.prefab",
            parentName = "Enemies",
            position   = new Vector3(7f, 1.0f, 0f),
        },
        // 2026-11-17 浣熊浪人（Wave1 09）：地面单位，摆在玩家出生点 x=14.64 **右侧** x=17。
        // 探针实测（Wave1SceneProbe）：相机在 Play 时跟玩家 X → 可见 x∈[9.02,20.27]；
        // 地面 y=1.0 一直铺到 x≈20.6，x≥21 抬到 y=3.0（老敌人 23~26 在那层台地上）。
        // 所以 x=17 既在实机画面内、又和 x≥23 的奶蛙/投弹手/武士、x=7 的骷髅兵都不叠精灵。
        // （旧注释里「玩家出生 x=6、可见 [-1.5,13.5]」已过期，地形改过，别再照抄。）
        new MountEntry
        {
            prefabPath = "Assets/Prefabs/Raccoon.prefab",
            parentName = "Enemies",
            position   = new Vector3(17f, 1.0f, 0f),
        },
        // ---- 2026-11-26 本批三个新角色（08 兽人弩手 / 09 狼人 / 10 骷髅法师）----
        // 都摆在地面 y=1.0 的实地上，按既有五只怪的巡逻区间找空隙：
        //   奶蛙 [8,10] / 投弹手 [9.8,12.2] / 武士 [11.3,13.7] / 浣熊 [16.2,17.8]
        // → 本批填 [14.3,15.7] 与 [18.3,20.5] 两段空隙，互相不叠精灵。
        // 骷髅法师最矮（约 1.55u）放最右贴近地面边缘 x≈20.6 也没问题。
        new MountEntry
        {
            prefabPath = "Assets/Prefabs/Werewolf.prefab",
            parentName = "Enemies",
            position   = new Vector3(15f, 1.0f, 0f),
        },
        new MountEntry
        {
            prefabPath = "Assets/Prefabs/OrcCrossbow.prefab",
            parentName = "Enemies",
            position   = new Vector3(18.7f, 1.0f, 0f),
        },
        new MountEntry
        {
            prefabPath = "Assets/Prefabs/SkeletonMage.prefab",
            parentName = "Enemies",
            position   = new Vector3(20.2f, 1.0f, 0f),
        },
        // 2026-11-28 机甲（BOSS）：地面单位，体高 3.42u（boss 档手调到 1.6x）、宽约 4u，
        // 玩家出生点右侧 x∈[7,20.5] 已被 8 只怪排满、塞不下，放到撑到 x≈20.6 之后的台地上。
        // y 交给 snapToGround 吸地（台地顶面 y=3.0），不手填 —— 免得改地形后悬空/陷地。
        // 若实机里和 x≥23 的老敌人实例叠精灵，先挪老实例，别动机甲（它要留出挥刀半径）。
        new MountEntry
        {
            prefabPath = "Assets/Prefabs/Mecha.prefab",
            parentName = "Enemies",
            // 2026-11-29 实测：x=23.6 正好落在石拱门下的高草丛里，Foreground 层的灌木/仙人掌
            // 会把机甲下半身整个盖住（角色在 Gameplay 层，压不过 Foreground）。右移到 25.2 的空地，
            // 那里是台地边缘、没有前景植被。y 仍交给 snapToGround。
            position   = new Vector3(31.0f, 3.0f, 0f),
        },
        // 2026-11-30 蜥蜴人（Wave1 12）：地面段 x∈[7,20.5] 已被 8 只怪排满，放到台地上。
        // 机甲占 29~33，取 27 与它拉开；y 交给 snapToGround（台地顶面 y=3.0）。
        // 若实机被 Foreground 草丛盖住（机甲在 23.6 中过这个坑），往右挪到空地，别动其他角色。
        new MountEntry
        {
            prefabPath = "Assets/Prefabs/Lizardman.prefab",
            parentName = "Enemies",
            position   = new Vector3(27f, 3.0f, 0f),
        },
        // 2026-11-30 蝙蝠（Wave1 06）：飞行远程，吊在地面段上空。
        // 地面段 x∈[7,20.5] 已被 8 只怪排满，放到台地上空 x=24（机甲 29~33 左侧、蜥蜴人 27 左侧）。
        // 离地 1.6u：贴地怪身高都在 1.1~1.9u，蝙蝠悬在 1.6+ 不会被前景植被盖住，也高不过相机顶。
        new MountEntry
        {
            prefabPath = "Assets/Prefabs/Bat.prefab",
            parentName = "Enemies",
            position   = new Vector3(24f, 2.6f, 0f),
            snapToGround = false,
        },
        // 2026-12-01 哥布林蜥（Wave1 13）：四足大型，体高 1.85u、身长 ~2.8u，比蜥蜴人占地方。
        // 台地上 蜥蜴人 27 / 机甲 31 / 蝙蝠 24（悬空 2.6）。放到台地左缘 x=21.5 ——
        // 与蝙蝠（24）拉开 2.5u，不会被它的悬空高度压住，也不挤机甲的挥刀半径。
        new MountEntry
        {
            prefabPath = "Assets/Prefabs/GoblinLizard.prefab",
            parentName = "Enemies",
            position   = new Vector3(21.5f, 3.0f, 0f),
        },
        // ---- 2026-12-05 Wave1 14-17（熊 / 岩石巨人 / 飞龙 / 森林守卫）----
        // 地面段 x∈[7,20.5] 已被 8 只怪排满；台地 21.5(哥布林蜥) / 24(蝙蝠悬空) / 27(蜥蜴人) /
        // 31(机甲 29~33) 也只剩零碎空隙。四个大体积角色（熊身长 ~3u、岩巨/森林守卫更高）
        // 依次往右排到 35.5 ~ 46，间距 ≥3u 不叠精灵。y 一律交给 snapToGround：
        // 台地顶面 y=3.0，改地形后自动跟随。若某条告警「14 单位内没有地面」，说明台地没铺到那里，
        // 把它往左挪到空隙里，别动机甲和森林守卫的挥击半径。
        new MountEntry
        {
            prefabPath = "Assets/Prefabs/Bear.prefab",
            parentName = "Enemies",
            position   = new Vector3(36.5f, 1.0f, 0f),
        },
        new MountEntry
        {
            prefabPath = "Assets/Prefabs/RockGiant.prefab",
            parentName = "Enemies",
            position   = new Vector3(42f, 1.0f, 0f),
        },
        new MountEntry
        {
            prefabPath = "Assets/Prefabs/Wyvern.prefab",
            parentName = "Enemies",
            position   = new Vector3(48f, 1.0f, 0f),
        },
        new MountEntry
        {
            prefabPath = "Assets/Prefabs/ForestGuardian.prefab",
            parentName = "Enemies",
            position   = new Vector3(55f, 1.0f, 0f),
        },
        // Wave1 18-20（2026-12-06）：沿用 14-17 的间距节奏（36.5 → 42 → 48 → 55，每档 5.5~7u）
        new MountEntry
        {
            prefabPath = "Assets/Prefabs/UndeadKnight.prefab",
            parentName = "Enemies",
            position   = new Vector3(61f, 1.0f, 0f),
        },
        new MountEntry
        {
            prefabPath = "Assets/Prefabs/FrostDragon.prefab",
            parentName = "Enemies",
            position   = new Vector3(68f, 1.0f, 0f),
        },
        new MountEntry
        {
            prefabPath = "Assets/Prefabs/Witch.prefab",
            parentName = "Enemies",
            position   = new Vector3(74f, 1.0f, 0f),
        },
    };

    /// <summary>只给「新角色接入」用：放这些，绝不重放老敌人。</summary>
    private static readonly string[] NewActorPrefabs =
    {
        "Assets/Prefabs/Naiwa.prefab",
        "Assets/Prefabs/Bomber.prefab",
        "Assets/Prefabs/Samurai.prefab",
        "Assets/Prefabs/Skeleton.prefab",
        "Assets/Prefabs/Raccoon.prefab",
        "Assets/Prefabs/Werewolf.prefab",
        "Assets/Prefabs/OrcCrossbow.prefab",
        "Assets/Prefabs/SkeletonMage.prefab",
        "Assets/Prefabs/Mecha.prefab",
        "Assets/Prefabs/Lizardman.prefab",
        "Assets/Prefabs/Bat.prefab",
        "Assets/Prefabs/GoblinLizard.prefab",   // 2026-12-01 Wave1 13
        "Assets/Prefabs/Bear.prefab",           // 2026-12-05 Wave1 14
        "Assets/Prefabs/RockGiant.prefab",      // Wave1 15
        "Assets/Prefabs/Wyvern.prefab",         // Wave1 16
        "Assets/Prefabs/ForestGuardian.prefab", // Wave1 17
    };

    // 将来会有的角色 prefab（现在可能还不存在）。只给排序层统一器/ActorSorting 用，
    // 放场景时仍然只认 Entries —— 免得 prefab 没做好就把整批装配判失败。
    private static readonly string[] PlannedPrefabs =
    {
        "Assets/Prefabs/Raider.prefab",
        "Assets/Prefabs/GoblinArcher.prefab",
        "Assets/Prefabs/Slime.prefab",
        "Assets/Prefabs/PenguinBoss.prefab",
        "Assets/Prefabs/Naiwa.prefab",
        "Assets/Prefabs/Bomber.prefab",
        "Assets/Prefabs/Samurai.prefab",
        "Assets/Prefabs/Skeleton.prefab",
        "Assets/Prefabs/Raccoon.prefab",
        "Assets/Prefabs/Werewolf.prefab",
        "Assets/Prefabs/OrcCrossbow.prefab",
        "Assets/Prefabs/SkeletonMage.prefab",
        "Assets/Prefabs/Mecha.prefab",
        "Assets/Prefabs/Lizardman.prefab",
        "Assets/Prefabs/Bat.prefab",
        "Assets/Prefabs/GoblinLizard.prefab",   // 2026-12-01 Wave1 13
    };

    // 对外暴露：排序层统一 / 自检要遍历的角色
    public static string[] PrefabPaths
    {
        get
        {
            var list = new System.Collections.Generic.List<string>();
            foreach (var e in Entries) list.Add(e.prefabPath);
            foreach (var p in PlannedPrefabs) if (!list.Contains(p)) list.Add(p);
            return list.ToArray();
        }
    }

    public static string[] ActorNames
    {
        get
        {
            var list = new System.Collections.Generic.List<string>();
            foreach (var p in PrefabPaths)
                list.Add(System.IO.Path.GetFileNameWithoutExtension(p));
            return list.ToArray();
        }
    }

    [MenuItem("Tools/敌人/1 - 放进场景（幂等）", false, 1)]
    public static void MountAll()
    {
        MountAllInternal(true);
    }

    /// <summary>
    /// 只放 2026-11-09 新加的两个角色，不碰现有 Goblin / Raider / Archer 的位置。
    /// 旧 Entries 基于旧地形坐标，全量 MountAll 会把老敌人挪回虚空 —— 新角色接入一律走这里。
    /// </summary>
    public static void MountNewActors()
    {
        MountAllInternal(true, NewActorPrefabs);
    }

    /// <summary>Wave1 增量入口：只放骷髅兵，不动奶蛙/投弹手/武士的场景实例。</summary>
    public static void MountSkeleton()
    {
        MountAllInternal(true, new[] { "Assets/Prefabs/Skeleton.prefab" });
    }

    [MenuItem("Tools/敌人/12c - 只放骷髅兵进场景", false, 12)]
    public static void MountSkeletonMenu() { MountSkeleton(); }

    /// <summary>Wave1 增量入口：只放浣熊浪人，不动其他角色的场景实例。</summary>
    public static void MountRaccoon()
    {
        MountAllInternal(true, new[] { "Assets/Prefabs/Raccoon.prefab" });
    }

    [MenuItem("Tools/敌人/12e - 只放浣熊浪人进场景", false, 12)]
    public static void MountRaccoonMenu() { MountRaccoon(); }

    /// <summary>增量入口：只放机甲，不动其他角色的场景实例。</summary>
    public static void MountMecha()
    {
        MountAllInternal(true, new[] { "Assets/Prefabs/Mecha.prefab" });
    }

    [MenuItem("Tools/敌人/12i - 只放机甲进场景", false, 12)]
    public static void MountMechaMenu() { MountMecha(); }

    /// <summary>2026-12-01 Wave1 13 哥布林蜥：只放它一个，不动其他实例。</summary>
    public static void MountGoblinLizard()
    {
        MountAllInternal(true, new[] { "Assets/Prefabs/GoblinLizard.prefab" });
    }

    [MenuItem("Tools/敌人/12s - 只放哥布林蜥进场景", false, 12)]
    public static void MountGoblinLizardMenu() { MountGoblinLizard(); }

    /// <summary>2026-12-05 Wave1 14-17：只放熊/岩石巨人/飞龙/森林守卫，不动其他实例。</summary>
    public static void MountWave1b()
    {
        MountAllInternal(true, new[]
        {
            "Assets/Prefabs/Bear.prefab",
            "Assets/Prefabs/RockGiant.prefab",
            "Assets/Prefabs/Wyvern.prefab",
            "Assets/Prefabs/ForestGuardian.prefab",
        });
    }

    /// <summary>
    /// 批处理入口（-executeMethod EnemyMount.MountWave1bInWorldDemo）：
    /// 只重摆这四只并存场景，不重切图 / 不重跑体型（调间距时用，秒级完成）。
    /// batchmode 必须先显式打开 World_Demo。
    /// </summary>
    public static void MountWave1bInWorldDemo()
    {
        const string path = "Assets/Scenes/World_Demo.unity";
        if (EditorSceneManager.GetActiveScene().path != path)
            EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
        MountWave1b();
    }

    /// <summary>2026-12-06 Wave1 18-20（亡灵骑士 / 冰霜巨龙 / 魔女）：只摆这三只，不动已验收角色。</summary>
    public static void MountWave1c()
    {
        MountAllInternal(true, new[]
        {
            "Assets/Prefabs/UndeadKnight.prefab",
            "Assets/Prefabs/FrostDragon.prefab",
            "Assets/Prefabs/Witch.prefab",
        });
    }

    /// <summary>增量入口：只放蜥蜴人，不动其他角色的场景实例。</summary>
    public static void MountLizardman()
    {        MountAllInternal(true, new[] { "Assets/Prefabs/Lizardman.prefab" });
    }

    [MenuItem("Tools/敌人/12n - 只放蜥蜴人进场景", false, 12)]
    public static void MountLizardmanMenu() { MountLizardman(); }

    /// <summary>增量入口：只放蝙蝠，不动其他角色的场景实例。</summary>
    public static void MountBat()
    {
        MountAllInternal(true, new[] { "Assets/Prefabs/Bat.prefab" });
    }

    [MenuItem("Tools/敌人/12q - 只放蝙蝠进场景", false, 12)]
    public static void MountBatMenu() { MountBat(); }

    /// <summary>
    /// 批处理入口（-executeMethod）：batchmode **不会**恢复上次打开的场景，
    /// 直接调 MountSkeletonMenu 会把实例放进一个无标题空场景，SaveScene 保存到空路径 → 白做。
    /// 所以这里先显式打开 World_Demo，再放。
    /// </summary>
    public static void MountSkeletonInWorldDemo()
    {
        const string path = "Assets/Scenes/World_Demo.unity";
        if (EditorSceneManager.GetActiveScene().path != path)
            EditorSceneManager.OpenScene(path, OpenSceneMode.Single);
        MountAllInternal(true, new[] { "Assets/Prefabs/Skeleton.prefab" });
    }

    // 命令行 / 自动化入口（Unity -executeMethod EnemyMount.MountAllFromCLI）
    public static void MountAllFromCLI()
    {
        bool ok = MountAllInternal(true);
        if (Application.isBatchMode && !ok) EditorApplication.Exit(1);
    }

    /// <summary>only=null 表示全部；传路径数组时只处理指定角色（新角色接入用）。</summary>
    private static bool MountAllInternal(bool save, string[] only = null)
    {
        var scene = EditorSceneManager.GetActiveScene();
        if (!scene.isLoaded)
        {
            Debug.LogError("[EnemyMount] 没有已打开的场景，先打开 SampleScene");
            return false;
        }

        bool allOk = true;

        foreach (var e in Entries)
        {
            if (only != null && System.Array.IndexOf(only, e.prefabPath) < 0) continue;
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(e.prefabPath);
            if (prefab == null)
            {
                Debug.LogWarning("[EnemyMount] 跳过：找不到 prefab " + e.prefabPath);
                allOk = false;
                continue;
            }

            string goName = prefab.name;

            // —— 幂等：先找场景里已有的
            Vector3 place = ResolvePosition(e);

            var existing = FindInScene(goName);
            if (existing != null)
            {
                existing.transform.position = place;
                SetParentByName(existing.transform, e.parentName);
                existing.SetActive(true);
                ActorSorting.Apply(existing);          // 老实例也顺手纠到 Gameplay 层
                ActorRig.Fit(existing, out _);         // 碰撞箱按像素体积重算（幂等）
                float s1 = ActorScale.ApplyForMount(existing, place.y);  // 体型统一（保持脚底高度）
                AlignFeet(existing, place.y);                           // 碰撞盒底边精确落在地面上
                Debug.Log("[EnemyMount] 已存在，仅校正：" + goName + "  pos=" + place + "  scale=" + s1.ToString("0.000"));
                continue;
            }

            var parent = FindInScene(e.parentName);
            if (parent == null)
            {
                Debug.LogWarning("[EnemyMount] 找不到父节点 " + e.parentName + "，改为挂在场景根下");
            }

            var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            if (inst == null)
            {
                Debug.LogError("[EnemyMount] 实例化失败：" + e.prefabPath);
                allOk = false;
                continue;
            }

            inst.name = goName;
            inst.transform.position = place;
            inst.transform.rotation = Quaternion.identity;
            if (parent != null) inst.transform.SetParent(parent.transform, true);
            ActorSorting.Apply(inst);                      // 新敌人一律进 Gameplay 层
            ActorRig.Fit(inst, out _);                     // 碰撞箱按像素体积自动拟合
            float sNew = ActorScale.ApplyForMount(inst, place.y);   // 体型统一（保持脚底高度）
            AlignFeet(inst, place.y);                               // 碰撞盒底边精确落在地面上
            Undo.RegisterCreatedObjectUndo(inst, "Mount " + goName);

            Debug.Log("[EnemyMount] 已放进场景：" + goName + " @ " + inst.transform.position +
                      "  scale=" + sNew.ToString("0.000") +
                      "  父节点=" + (parent != null ? parent.name : "(根)"));
        }

        if (save)
        {
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("[EnemyMount] 场景已保存：" + scene.path);
        }

        Report();
        return allOk;
    }

    /// <summary>
    /// 求实际摆放位置：x/z 用配置值，y 吸附到该 x 处的地面（Ground 图层射线）。
    /// pivot 在脚底，所以 y = 地面高度即为"站在地上"。
    /// </summary>
    private static Vector3 ResolvePosition(MountEntry e)
    {
        Vector3 p = e.position;
        if (!e.snapToGround) return p;

        int groundMask = LayerMask.GetMask("Ground");
        if (groundMask == 0) { Debug.LogWarning("[EnemyMount] 工程里没有 Ground 图层，跳过地面吸附"); return p; }

        RaycastHit2D hit = Physics2D.Raycast(new Vector2(p.x, p.y + 4f), Vector2.down, 14f, groundMask);
        if (hit.collider != null)
        {
            p.y = hit.point.y;
        }
        else
        {
            Debug.LogWarning("[EnemyMount] x=" + p.x + " 处 14 单位内没有找到地面，" +
                             "敌人会悬空坠落 —— 请把 x 改到有地形的位置（当前地形约 x ∈ [-23, -3.5]）");
        }
        return p;
    }

    /// <summary>
    /// 把碰撞盒底边对齐到地面高度。
    /// 为什么不能只信 position.y：不同角色的 pivot 高度、不同体型的 scale 都不一样，
    /// 直接写 y 会让精英陷进地里 1 个单位（或悬空）。统一按"世界空间的碰撞盒底边"对齐最稳。
    /// </summary>
    private static void AlignFeet(GameObject go, float groundY)
    {
        var col = go.GetComponent<BoxCollider2D>();
        if (col == null) return;

        // 注意：不能读 col.bounds —— 编辑模式下刚改过 transform/scale 时 bounds 还没刷新，
        // 会读到上一次的旧值（实测差出 6 个单位）。这里直接用 offset/size/scale 手算。
        float scaleY = go.transform.localScale.y;
        float feet = go.transform.position.y + (col.offset.y - col.size.y * 0.5f) * scaleY;
        float dy = groundY - feet;
        if (Mathf.Abs(dy) < 0.001f) return;
        go.transform.position += new Vector3(0f, dy, 0f);
    }

    [MenuItem("Tools/敌人/2 - 检查装配结果", false, 2)]
    public static void Report()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("=== 敌人装配检查 ===");

        foreach (var e in Entries)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(e.prefabPath);
            string name = prefab != null ? prefab.name : System.IO.Path.GetFileNameWithoutExtension(e.prefabPath);
            var inst = FindInScene(name);

            sb.Append(name).Append("：");
            if (prefab == null) { sb.AppendLine("❌ prefab 缺失"); continue; }
            if (inst == null) { sb.AppendLine("❌ 场景中不存在"); continue; }

            var anim = inst.GetComponent<Animator>();
            var sr = inst.GetComponent<SpriteRenderer>();
            var hp = inst.GetComponent<EnemyHealth>();
            int clipCount = anim != null && anim.runtimeAnimatorController != null
                ? anim.runtimeAnimatorController.animationClips.Length : 0;

            sb.Append("✅ 场景存在  pos=").Append(inst.transform.position)
              .Append("  animator=").Append(anim != null && anim.runtimeAnimatorController != null ? "有" : "无")
              .Append("  clips=").Append(clipCount)
              .Append("  sprite=").Append(sr != null && sr.sprite != null ? sr.sprite.name : "无")
              .Append("  layer=").Append(sr != null ? sr.sortingLayerName + "/" + sr.sortingOrder : "无")
              .Append(sr != null && sr.sortingLayerName != ActorSorting.LayerName ? " ⚠️层不对" : "")
              .Append("  box=").Append(inst.GetComponent<BoxCollider2D>() != null
                    ? inst.GetComponent<BoxCollider2D>().size.ToString("0.00") + "@" +
                      inst.GetComponent<BoxCollider2D>().offset.y.ToString("0.00") : "无")
              .Append("  hp=").Append(hp != null ? hp.maxHp.ToString("0") : "无")
              .AppendLine();
        }

        sb.Append(ActorScale.Report());
        Debug.Log(sb.ToString());
        Debug.Log("[EnemyMount] 提示：若 Hierarchy 没刷新，按 Ctrl+R 重绘窗口。");
    }

    // ------------------------------------------------------------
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

    private static void SetParentByName(Transform t, string parentName)
    {
        var p = FindInScene(parentName);
        if (p != null && t.parent != p.transform) t.SetParent(p.transform, true);
    }
}
