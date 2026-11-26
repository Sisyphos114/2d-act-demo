using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// 哥布林（枪兵）攻击节奏对齐：**让命中判定落在精灵真正刺出去的那一帧**。
///
/// 问题（用户 2026-11-06 报「实际攻击比精灵帧刺出去的还快」）：
///   Attack 精灵表 20 帧、SampleFps=15 → clip 1.333s；判定时刻 = windup 0.5s。
///   逐帧扫贴图包围盒测出来：枪尖最远的一帧是第 12 帧（0基），即 12/15 = 0.80s 才刺出去。
///   所以 0.5s 判定生效时，画面还停在"后拉蓄力"的第 7 帧 —— 玩家看到的是"还没刺就先挨打"。
///
/// 解法：不改素材、不改判定时刻，改**动画播放倍速**：
///   speed = 刺出帧时刻 / windup = 0.80 / 0.50 = 1.6
///   1.6 倍速后刺出帧正好出现在 0.50s，与判定重合；顺带把 15fps 的采样表还原成源视频 24fps 的手感。
///
/// 幂等：重复执行只会把 speed 写成同一个推导值。改过 windup 后重跑一次即可重新对齐。
///
/// 菜单：Tools/哥布林/3 - 攻击节奏（判定对齐刺出帧）
/// </summary>
public static class GoblinAttackTimingSetup
{
    private const string ControllerPath = "Assets/Animators/Goblin.controller";
    private const string PrefabPath = "Assets/Prefabs/Goblin.prefab";

    /// <summary>刺出帧下标（0基）：AttackRight.png 逐格扫 alpha 包围盒，xmax 在第 12 格突增到 510（枪尖最远）</summary>
    private const int PoseFrame = 12;
    /// <summary>与 GoblinSetup.SampleFps 保持一致（精灵表按 15fps 采样成 clip）</summary>
    private const float SampleFps = 15f;

    [MenuItem("Tools/哥布林/3 - 攻击节奏（判定对齐刺出帧）", false, 3)]
    public static void Apply()
    {
        var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        if (ctrl == null) { Debug.LogError("[Goblin] 找不到 " + ControllerPath); return; }

        // 先读 prefab 上的 windup（判定时刻以 prefab 序列化值为准，代码默认值可能被覆盖）
        float windup = ReadPrefabWindup();
        if (windup <= 0.01f) { Debug.LogError("[Goblin] 读不到 prefab 上的 windup，中止"); return; }

        float poseTime = PoseFrame / SampleFps;          // 0.800s
        float speed = poseTime / windup;                 // 1.600
        speed = Mathf.Round(speed * 100f) / 100f;        // 两位小数，避免 1.5999999 写进资产

        int changed = 0;
        var sm = ctrl.layers[0].stateMachine;
        foreach (var cs in sm.states)
        {
            if (cs.state == null) continue;
            if (!cs.state.name.StartsWith("Attack_")) continue;
            if (!Mathf.Approximately(cs.state.speed, speed)) { cs.state.speed = speed; changed++; }
        }
        EditorUtility.SetDirty(ctrl);
        AssetDatabase.SaveAssets();

        // prefab 上的 attackAnimSpeed 同步（CacheClipLengths 用它折算 TotalTime）
        float oldSpeed = WritePrefabAnimSpeed(speed);

        Debug.Log(string.Format(
            "[Goblin] 攻击节奏：刺出帧 f{0} @ {1}fps = {2:0.000}s，windup = {3:0.000}s → 状态倍速 {4:0.00}" +
            "（控制器改 {5} 个状态，prefab attackAnimSpeed {6:0.00} → {4:0.00}）" +
            "；动画有效长度 {7:0.000}s，刺出时刻对齐到 {2:0.000}/{4:0.00} = {8:0.000}s",
            PoseFrame, SampleFps, poseTime, windup, speed, changed, oldSpeed,
            ReadClipLength() * (oldSpeed > 0.01f ? oldSpeed : 1f), poseTime / speed));
    }

    private static float ReadPrefabWindup()
    {
        GameObject root = PrefabUtility.LoadPrefabContents(PrefabPath);
        if (root == null) return 0f;
        try
        {
            var brain = root.GetComponent<GoblinBrain>();
            if (brain == null || brain.attacks == null || brain.attacks.Length == 0)
            {
                Debug.LogWarning("[Goblin] prefab 上还没有 GoblinBrain.attacks（先跑一次 Tools/哥布林/1 - 装配）");
                return 0f;
            }
            return brain.attacks[0].windup;
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    private static float WritePrefabAnimSpeed(float speed)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(PrefabPath);
        if (root == null) return 0f;
        try
        {
            var brain = root.GetComponent<GoblinBrain>();
            if (brain == null) return 0f;
            float old = brain.attackAnimSpeed;
            brain.attackAnimSpeed = speed;
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            return old;
        }
        finally { PrefabUtility.UnloadPrefabContents(root); }
    }

    private static float ReadClipLength()
    {
        var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>("Assets/Animations/Goblin_Attack_Right.anim");
        return clip != null ? clip.length : 0f;
    }
}
