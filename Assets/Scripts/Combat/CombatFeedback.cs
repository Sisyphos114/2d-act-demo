using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 战斗反馈统一入口：**所有命中特效 / 音效都从这里发**。
///
/// 代码里只有这种调用：
///     CombatFeedback.Hit(pos, dir, 0);      // 打中敌人（0轻 / 1中 / 2重）
///     CombatFeedback.Hurt(pos, dir);        // 玩家被打
///     CombatFeedback.Dodge(pos);            // 闪避/无敌挡下
///     CombatFeedback.Sfx("Death", pos);     // 单个音效
///
/// 换美术时**不用改这里**：只需替换
///   Assets/Art/FX/{Key}.prefab  与  Assets/Audio/SFX/SFX_{Key}.wav
/// 然后点菜单 Tools/战斗反馈/2 - 扫描并绑定。
/// 槽位为空 → 该条静默跳过（不会 NullReference，也不会刷 Console）。
/// </summary>
public static class CombatFeedback
{
    public const string ResourcePath = "CombatFeedbackProfile";

    private const int SourceCount = 8;

    private static CombatFeedbackProfile _profile;
    private static bool _loaded;

    /// <summary>停止输出打击特效（音效照常）。只给录制脚本用，正常游戏恒为 false。</summary>
    public static bool fxMuted = false;
    private static AudioSource[] _sources;
    private static int _next;
    private static readonly Dictionary<string, float> LastPlay = new Dictionary<string, float>();

    /// <summary>配置（可能为 null，调用方自己判空）</summary>
    public static CombatFeedbackProfile Profile
    {
        get { EnsureLoaded(); return _profile; }
    }

    private static void EnsureLoaded()
    {
        if (_loaded) return;
        _loaded = true;
        _profile = Resources.Load<CombatFeedbackProfile>(ResourcePath);
        if (_profile == null)
            Debug.LogWarning("[CombatFeedback] 未找到 Resources/" + ResourcePath +
                             ".asset —— 特效与音效将静默跳过。跑一次 Tools/战斗反馈/2 - 扫描并绑定 即可生成。");
    }

    // ============================================================
    // 业务入口
    // ============================================================
    /// <summary>玩家打中敌人。strength：0=轻攻击1段 / 1=2段 / 2=终结技。</summary>
    public static void Hit(Vector3 pos, int dirSign, int strength)
    {
        string key = strength >= 2 ? "HitHeavy" : (strength == 1 ? "HitMid" : "HitLight");
        PlayFx(key, pos, dirSign);
        PlaySfx(key, pos);
    }

    /// <summary>玩家被敌人打中。</summary>
    public static void Hurt(Vector3 pos, int dirSign)
    {
        PlayFx("Hurt", pos, dirSign);
        PlaySfx("Hurt", pos);
    }

    /// <summary>闪避 / 无敌帧挡下（区别于受击的"咻"）。</summary>
    public static void Dodge(Vector3 pos)
    {
        PlayFx("Dodge", pos, 1);
        PlaySfx("Dodge", pos);
    }

    /// <summary>挥砍风切（起手时）。</summary>
    public static void Whoosh(Vector3 pos) { PlaySfx("Whoosh", pos); }

    // ============================================================
    // 基础播放
    // ============================================================
    public static void PlayFx(string key, Vector3 pos, int dirSign = 1)
    {
        // 录制开关：展示视频里要演示「关掉特效只剩判定框」，由 Editor 脚本临时置 true。
        // 正常游戏恒为 false，不影响线上表现。
        if (fxMuted) return;

        CombatFeedbackProfile p = Profile;
        if (p == null || !p.enableFx || string.IsNullOrEmpty(key)) return;

        CombatFeedbackProfile.FxSlot slot = p.FindFx(key);
        if (slot == null || slot.prefab == null) return;

        GameObject go = Object.Instantiate(slot.prefab, pos,
            dirSign < 0 ? Quaternion.Euler(0f, 180f, 0f) : Quaternion.identity);

        if (slot.tint != Color.white)
        {
            SpriteRenderer[] all = go.GetComponentsInChildren<SpriteRenderer>(true);
            for (int i = 0; i < all.Length; i++) all[i].color = slot.tint;
        }
    }

    public static void PlaySfx(string key, Vector3 pos)
    {
        CombatFeedbackProfile p = Profile;
        if (p == null || !p.enableSfx || string.IsNullOrEmpty(key)) return;

        // 防爆音：同一个 key 在极短时间内重复触发直接丢弃
        float last;
        if (LastPlay.TryGetValue(key, out last) && Time.unscaledTime - last < p.sameKeyCooldown) return;

        CombatFeedbackProfile.SfxSlot slot = p.FindSfx(key);
        if (slot == null || slot.clip == null) return;

        AudioSource src = NextSource();
        if (src == null) return;

        LastPlay[key] = Time.unscaledTime;
        src.pitch = 1f + Random.Range(-slot.pitchJitter, slot.pitchJitter);
        src.PlayOneShot(slot.clip, Mathf.Clamp01(slot.volume * p.masterSfxVolume));
    }

    private static AudioSource NextSource()
    {
        if (_sources == null)
        {
            GameObject go = new GameObject("~CombatFeedback");
            Object.DontDestroyOnLoad(go);
            _sources = new AudioSource[SourceCount];
            for (int i = 0; i < SourceCount; i++)
            {
                AudioSource s = go.AddComponent<AudioSource>();
                s.playOnAwake = false;
                s.spatialBlend = 0f;      // 2D 音源，Demo 阶段不做距离衰减
                s.loop = false;
                _sources[i] = s;
            }
        }
        if (_sources.Length == 0) return null;
        AudioSource src = _sources[_next % _sources.Length];
        _next++;
        return src;
    }

    /// <summary>换过配置后强制重读（编辑器里改完 SO 一般不需要，除非改了资源路径）</summary>
    public static void Reload()
    {
        _loaded = false;
        _profile = null;
        EnsureLoaded();
    }
}
