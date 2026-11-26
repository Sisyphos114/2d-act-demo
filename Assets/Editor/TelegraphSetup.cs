using UnityEditor;
using UnityEngine;

/// <summary>
/// 把 AttackTelegraph（攻击前摇星辉）组件挂到所有敌人 prefab 上，并按每只怪的武器位置配好锚点（幂等）。
///
/// 注意：**真正的数据源在各 Brain 的 DefaultTelegraphAnchor / DefaultTelegraphScale**（运行时 Awake 会重刷），
/// 本菜单只是让组件出现在 prefab 上、方便在 Inspector 里预览与手调。
/// 手调之后要把 manualTuning 勾上，否则下次进 Play 又会被 Brain 默认值覆盖。
///
/// 锚点 = 角色**不透明像素轮廓**包围盒里的归一化坐标（0~1，会自动按朝向镜像）：
///   x=0 轮廓最左缘 / 1 最右缘，y=0 脚底 / 1 头顶。
/// 尺寸 = 角色可见身高的倍数（1.0 = 十字臂总长正好一个身高）。
///
/// 菜单：Tools/敌人/10 - 挂载攻击星辉
/// </summary>
public static class TelegraphSetup
{
    private struct Cfg
    {
        public string path;
        public Vector2 anchor;     // 武器尖端在「可见轮廓」内的归一化位置
        public float lightSpan;    // 轻攻击星辉总长 / 角色身高
        public float heavySpan;    // 重攻击星辉总长 / 角色身高
    }

    private static readonly Cfg[] All =
    {
        // 哥布林枪兵：刺出帧的枪尖（前方、身体中线）
        new Cfg { path = "Assets/Prefabs/Goblin.prefab",       anchor = new Vector2(0.96f, 0.50f), lightSpan = 1.50f, heavySpan = 2.00f },
        // 哥布林弓手：弓身（身前那侧）
        new Cfg { path = "Assets/Prefabs/GoblinArcher.prefab", anchor = new Vector2(0.93f, 0.55f), lightSpan = 1.55f, heavySpan = 2.05f },
        // 掠夺者：大刀刀尖
        new Cfg { path = "Assets/Prefabs/Raider.prefab",       anchor = new Vector2(0.96f, 0.48f), lightSpan = 1.45f, heavySpan = 1.95f },
        // 史莱姆：没武器 → 闪在身前偏下的撞击点
        new Cfg { path = "Assets/Prefabs/Slime.prefab",        anchor = new Vector2(0.96f, 0.45f), lightSpan = 1.75f, heavySpan = 2.30f },
        // 臭企鹅：飞踢 → 闪在踢出去的那只脚上
        new Cfg { path = "Assets/Prefabs/PenguinBoss.prefab",  anchor = new Vector2(0.78f, 0.18f), lightSpan = 1.55f, heavySpan = 2.05f },
        // 武士：已出鞘的刀尖（轮廓前缘、腰线略上）；运行时 Brain 的默认值会重刷
        new Cfg { path = "Assets/Prefabs/Samurai.prefab",      anchor = new Vector2(0.94f, 0.52f), lightSpan = 1.50f, heavySpan = 2.00f },
    };

    [MenuItem("Tools/敌人/10 - 挂载攻击星辉", false, 10)]
    public static void AttachAll()
    {
        int added = 0, tuned = 0;
        foreach (Cfg cfg in All)
        {
            GameObject root = PrefabUtility.LoadPrefabContents(cfg.path);
            if (root == null) { Debug.LogWarning("[星辉] 跳过（不存在）：" + cfg.path); continue; }
            try
            {
                AttackTelegraph t = root.GetComponent<AttackTelegraph>();
                bool isNew = t == null;
                if (isNew)
                {
                    t = root.AddComponent<AttackTelegraph>();
                    added++;
                }
                else
                {
                    tuned++;
                }

                t.anchorUV = cfg.anchor;
                t.lightSpan = cfg.lightSpan;
                t.heavySpan = cfg.heavySpan;

                PrefabUtility.SaveAsPrefabAsset(root, cfg.path);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }
        AssetDatabase.SaveAssets();
        Debug.Log("[星辉] 完成：新增 " + added + " 个、更新锚点 " + tuned + " 个。" +
                  "轻攻击蓝色十字星辉 / 重攻击红色。锚点基于可见像素轮廓，尺寸按角色身高倍数。" +
                  "运行时 EnemyAgentBase 会自动补并重刷默认值，不跑本菜单同样生效。");
    }
}
