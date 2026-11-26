using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 战斗反馈资源装配工具。**美术一键替换的入口就在这里。**
///
/// 菜单：
///   Tools/战斗反馈/0 - 一键生成占位并绑定   —— 首次跑这个（生成 Prefab + 配置 + 绑定）
///   Tools/战斗反馈/1 - 生成特效 Prefab      —— 把 Assets/Art/FX 下的序列帧打成 Prefab
///   Tools/战斗反馈/2 - 扫描并绑定           —— **换完美术点这个**（按命名重新填配置）
///   Tools/战斗反馈/3 - 检查配置             —— 打印每个槽位有没有绑上
///
/// 命名约定（照做就能被自动识别，不用手动拖引用）：
///   特效序列帧  Assets/Art/FX/FX_{Key}_1.png, _2.png, ...   → 打成 Assets/Art/FX/{Key}.prefab
///   音效        Assets/Audio/SFX/SFX_{Key}.wav
///
/// 换成复杂特效（粒子/拖尾）时：直接把 `Assets/Art/FX/{Key}.prefab` 换掉即可，
/// 第 2 步扫描只认 Prefab 文件名，不关心里面是什么。
/// </summary>
public static class CombatFeedbackSetup
{
    public const string FxDir      = "Assets/Art/FX";
    public const string SfxDir     = "Assets/Audio/SFX";
    public const string ResourceDir = "Assets/Resources";
    public const string ProfilePath = "Assets/Resources/CombatFeedbackProfile.asset";

    // 槽位 key —— 与代码里 CombatFeedback.Hit/Hurt/... 使用的字符串一一对应
    static readonly string[] FxKeys  = { "HitLight", "HitMid", "HitHeavy", "Hurt", "Dodge" };
    static readonly string[] SfxKeys = { "HitLight", "HitMid", "HitHeavy", "Hurt", "Whoosh", "Dodge", "Exhausted", "Death", "Respawn" };

    // 特效默认染色（留白 = 不改）
    static Color DefaultFxTint(string key)
    {
        if (key == "Hurt") return new Color(1f, 0.72f, 0.68f, 1f);
        if (key == "Dodge") return new Color(0.78f, 0.92f, 1f, 0.85f);
        return Color.white;
    }

    // 特效排序层：本工程的角色在 "Gameplay"，背景/地形在 Default~Ground 之间。
    // 特效如果落在 Default 会被整层背景压住（本次踩过的坑），所以必须显式指定。
    const string FxSortingLayer = "Gameplay";
    const int    FxSortingOrder = 50;   // 角色是 10，特效压在角色之上

    [MenuItem("Tools/战斗反馈/0 - 一键生成占位并绑定", false, 0)]
    public static void SetupAll()
    {
        BuildFxPrefabs();
        BindAll();
        Verify();
        Debug.Log("[战斗反馈] 一键装配完成");
    }

    // ============================================================
    // 1. 序列帧 → Prefab
    // ============================================================
    [MenuItem("Tools/战斗反馈/1 - 生成特效 Prefab", false, 10)]
    public static void BuildFxPrefabs()
    {
        if (!Directory.Exists(FxDir)) { Debug.LogError("[战斗反馈] 缺少目录 " + FxDir); return; }

        // 按 FX_{Key}_{n}.png 归组
        var groups = new Dictionary<string, List<KeyValuePair<int, string>>>();
        var rx = new Regex(@"^FX_(?<key>[A-Za-z0-9]+)_(?<n>\d+)\.png$");
        foreach (string path in Directory.GetFiles(FxDir, "*.png"))
        {
            string file = Path.GetFileName(path);
            Match m = rx.Match(file);
            if (!m.Success) continue;
            string key = m.Groups["key"].Value;
            int n = int.Parse(m.Groups["n"].Value);
            if (!groups.ContainsKey(key)) groups[key] = new List<KeyValuePair<int, string>>();
            groups[key].Add(new KeyValuePair<int, string>(n, FxDir + "/" + file));
        }

        if (groups.Count == 0) { Debug.LogWarning("[战斗反馈] " + FxDir + " 下没有 FX_{Key}_{n}.png 序列帧"); return; }

        foreach (var kv in groups)
        {
            string key = kv.Key;
            var list = kv.Value;
            list.Sort((a, b) => a.Key.CompareTo(b.Key));

            // 逐帧导入设置
            var sprites = new List<Sprite>();
            foreach (var item in list)
            {
                ApplyFxImport(item.Value);
                var sp = AssetDatabase.LoadAssetAtPath<Sprite>(item.Value);
                if (sp != null) sprites.Add(sp);
            }
            if (sprites.Count == 0) continue;

            // 建 Prefab
            var go = new GameObject("FX_" + key);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprites[0];
            sr.sortingLayerName = FxSortingLayer;
            sr.sortingOrder = FxSortingOrder;
            var burst = go.AddComponent<FxSpriteBurst>();
            burst.frames = sprites.ToArray();
            burst.fps = 40f;

            string prefabPath = FxDir + "/" + key + ".prefab";
            PrefabUtility.SaveAsPrefabAsset(go, prefabPath);
            Object.DestroyImmediate(go);
            Debug.Log("[战斗反馈] 生成 Prefab：" + prefabPath + "（" + sprites.Count + " 帧）");
        }
        AssetDatabase.Refresh();
    }

    static void ApplyFxImport(string path)
    {
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti == null) return;
        ti.textureType         = TextureImporterType.Sprite;
        ti.spriteImportMode    = SpriteImportMode.Single;
        ti.spritePixelsPerUnit = 100f;
        ti.filterMode          = FilterMode.Bilinear;   // 特效是软边，不要 Point
        ti.textureCompression  = TextureImporterCompression.Uncompressed;
        ti.mipmapEnabled       = false;
        ti.alphaIsTransparency = true;
        ti.maxTextureSize      = 512;
        ti.SaveAndReimport();
    }

    // ============================================================
    // 2. 扫描绑定
    // ============================================================
    [MenuItem("Tools/战斗反馈/2 - 扫描并绑定", false, 11)]
    public static void BindAll()
    {
        var profile = LoadOrCreateProfile();

        var fxSlots = new List<CombatFeedbackProfile.FxSlot>();
        foreach (string key in FxKeys)
        {
            var slot = profile.FindFx(key);
            if (slot == null) slot = new CombatFeedbackProfile.FxSlot { key = key, tint = DefaultFxTint(key) };

            string prefabPath = FxDir + "/" + key + ".prefab";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (prefab != null) slot.prefab = prefab;     // 找不到就保留原绑定，不清空
            fxSlots.Add(slot);
        }

        var sfxSlots = new List<CombatFeedbackProfile.SfxSlot>();
        foreach (string key in SfxKeys)
        {
            var slot = profile.FindSfx(key);
            if (slot == null) slot = new CombatFeedbackProfile.SfxSlot { key = key };

            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(SfxDir + "/SFX_" + key + ".wav");
            if (clip == null) clip = FindClipByName("SFX_" + key);
            if (clip != null) slot.clip = clip;
            sfxSlots.Add(slot);
        }

        profile.fx = fxSlots.ToArray();
        profile.sfx = sfxSlots.ToArray();
        EditorUtility.SetDirty(profile);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[战斗反馈] 绑定完成：" + profile.fx.Length + " 个特效槽 / " + profile.sfx.Length + " 个音效槽（" + ProfilePath + "）");
    }

    static AudioClip FindClipByName(string clipName)
    {
        foreach (string guid in AssetDatabase.FindAssets("t:AudioClip " + clipName, new[] { "Assets" }))
        {
            string p = AssetDatabase.GUIDToAssetPath(guid);
            if (Path.GetFileNameWithoutExtension(p) == clipName)
                return AssetDatabase.LoadAssetAtPath<AudioClip>(p);
        }
        return null;
    }

    static CombatFeedbackProfile LoadOrCreateProfile()
    {
        var profile = AssetDatabase.LoadAssetAtPath<CombatFeedbackProfile>(ProfilePath);
        if (profile != null) return profile;

        if (!Directory.Exists(ResourceDir)) Directory.CreateDirectory(ResourceDir);
        profile = ScriptableObject.CreateInstance<CombatFeedbackProfile>();
        AssetDatabase.CreateAsset(profile, ProfilePath);
        AssetDatabase.SaveAssets();
        Debug.Log("[战斗反馈] 新建配置：" + ProfilePath);
        return profile;
    }

    // ============================================================
    // 3. 检查
    // ============================================================
    [MenuItem("Tools/战斗反馈/3 - 检查配置", false, 20)]
    public static void Verify()
    {
        var profile = AssetDatabase.LoadAssetAtPath<CombatFeedbackProfile>(ProfilePath);
        if (profile == null) { Debug.LogWarning("[战斗反馈] 还没有配置文件，先跑第 0 步"); return; }

        var sb = new System.Text.StringBuilder();
        sb.AppendLine("=== 战斗反馈配置 ===");
        sb.AppendLine("总开关 FX=" + profile.enableFx + "  SFX=" + profile.enableSfx + "  主子音量=" + profile.masterSfxVolume);
        sb.AppendLine("--- 特效 ---");
        foreach (var s in profile.fx)
            sb.AppendLine("  " + s.key.PadRight(10) + (s.prefab == null ? "（空 · 静默跳过）" : "→ " + AssetDatabase.GetAssetPath(s.prefab)));
        sb.AppendLine("--- 音效 ---");
        foreach (var s in profile.sfx)
            sb.AppendLine("  " + s.key.PadRight(10) + (s.clip == null ? "（空 · 静默跳过）" : "→ " + AssetDatabase.GetAssetPath(s.clip)));
        Debug.Log("[战斗反馈] 检查结果\n" + sb);
    }
}
