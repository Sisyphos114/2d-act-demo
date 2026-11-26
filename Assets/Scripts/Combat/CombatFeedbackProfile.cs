using System;
using UnityEngine;

/// <summary>
/// 战斗反馈配置：**所有命中特效 / 音效的唯一数据源**。
///
/// 为什么要做成一个 SO：
///   美术换图时只需要「把文件按命名丢进固定目录 → 点一次菜单重新绑定」，
///   代码里没有一行硬编码资源路径，也不用去场景里一个个拖引用。
///
/// 资源位置固定为 `Assets/Resources/CombatFeedbackProfile.asset`，
/// 运行时用 Resources.Load 取，**场景零引用**（换机器/换场景都不会丢）。
///
/// 槽位 key 与文件名的对应关系（由 Tools/战斗反馈/2 扫描并绑定 自动填）：
///   特效：Assets/Art/FX/{Key}.prefab
///   音效：Assets/Audio/SFX/SFX_{Key}.wav（任何 AudioClip 只要文件名匹配都行）
///
/// 已知 key：
///   FX  —— HitLight / HitMid / HitHeavy / Hurt / Dodge
///   SFX —— HitLight / HitMid / HitHeavy / Hurt / Whoosh / Dodge / Exhausted / Death / Respawn
/// 槽位为空时该条静默跳过（没有美术也能正常跑，不会报错）。
/// </summary>
[CreateAssetMenu(fileName = "CombatFeedbackProfile", menuName = "2D ACT/战斗反馈配置")]
public class CombatFeedbackProfile : ScriptableObject
{
    [Serializable]
    public class SfxSlot
    {
        public string key;
        public AudioClip clip;
        [Range(0f, 1f)] public float volume = 0.85f;
        [Tooltip("音高随机范围（±），让同一音效连续播不呆板")]
        [Range(0f, 0.5f)] public float pitchJitter = 0.06f;
    }

    [Serializable]
    public class FxSlot
    {
        public string key;
        public GameObject prefab;
        [Tooltip("染色：留白=原色；受击火花通常用偏白黄，血花用偏红")]
        public Color tint = Color.white;
    }

    [Header("总开关")]
    public bool enableFx = true;
    public bool enableSfx = true;
    [Range(0f, 1f)] public float masterSfxVolume = 0.8f;

    [Header("防爆音")]
    [Tooltip("同一个音效在这个间隔内重复触发会被丢弃（秒）")]
    public float sameKeyCooldown = 0.035f;

    public FxSlot[] fx = new FxSlot[0];
    public SfxSlot[] sfx = new SfxSlot[0];

    public FxSlot FindFx(string key)
    {
        if (fx == null) return null;
        for (int i = 0; i < fx.Length; i++)
            if (fx[i] != null && fx[i].key == key) return fx[i];
        return null;
    }

    public SfxSlot FindSfx(string key)
    {
        if (sfx == null) return null;
        for (int i = 0; i < sfx.Length; i++)
            if (sfx[i] != null && sfx[i].key == key) return sfx[i];
        return null;
    }
}
