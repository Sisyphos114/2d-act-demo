using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 投弹手 B 阶段装配（幂等）：把 4 种弹药 sprite / 4 张四色光 / 核弹语音接进 Bomber.prefab。
///
/// 为什么单独做装配脚本：这些素材是「运行时实体 / 特效」，不在 SeedanceActor.clips 里，
/// NewActorSetup（菜单 12）完全不会碰它们。手写 prefab 序列化容易漏 .meta，
/// 这里统一走 AssetDatabase + PrefabUtility，可重复执行。
///
/// 幂等：组件「有就复用、没有才加」，importer 已是 Sprite 就不重导。
/// 菜单：Tools/投弹手/B 阶段装配（幂等）
/// </summary>
public static class BomberSetup
{
    const string PREFAB = "Assets/Prefabs/Bomber.prefab";
    const string AMMO = "Assets/Art/Enemy/哥布林热气球投弹手/Ammo/";
    const string RAY = "Assets/Art/FX/Reveal/";
    const string VOICE = "Assets/Audio/SFX/Reveal/核弹预警_侦测到在途的聚变打击_无线电.wav";

    static readonly string[] AmmoFiles = { "Stone.png", "Bomb.png", "Molotov.png", "Nuke.png" };
    static readonly string[] RayFiles =
    {
        "RevealRay_01_绿光.png", "RevealRay_02_蓝光.png",
        "RevealRay_03_红光.png", "RevealRay_04_金光.png"
    };

    [MenuItem("Tools/投弹手/B 阶段装配（幂等）", false, 20)]
    public static void Run()
    {
        AssetDatabase.Refresh();
        var lines = new List<string>();

        // 新切出的弹药 PNG 首次导入默认是 Texture，不设成 Sprite 就 Load<Sprite> 拿不到。
        // 四色光虽然是 RGBA 加法光效「不走抠像」，但设 importer 类型不是抠像，安全。
        string[] paths = new string[AmmoFiles.Length + RayFiles.Length];
        for (int i = 0; i < AmmoFiles.Length; i++) paths[i] = AMMO + AmmoFiles[i];
        for (int i = 0; i < RayFiles.Length; i++) paths[AmmoFiles.Length + i] = RAY + RayFiles[i];
        foreach (string p in paths) EnsureSprite(p, lines);
        AssetDatabase.Refresh();

        if (AssetDatabase.LoadAssetAtPath<GameObject>(PREFAB) == null)
        {
            Debug.LogError("[投弹手B] 找不到 " + PREFAB + "（先跑菜单 12）");
            WriteLog(lines);
            return;
        }

        GameObject root = PrefabUtility.LoadPrefabContents(PREFAB);
        try
        {
            BomberAI ai = root.GetComponent<BomberAI>();
            if (ai == null) { ai = root.AddComponent<BomberAI>(); lines.Add("+ 新增 BomberAI 组件"); }
            else lines.Add("= 复用已有 BomberAI");

            ai.ammoStone = Load<Sprite>(AMMO + AmmoFiles[0], lines);
            ai.ammoBomb = Load<Sprite>(AMMO + AmmoFiles[1], lines);
            ai.ammoMolotov = Load<Sprite>(AMMO + AmmoFiles[2], lines);
            ai.ammoNuke = Load<Sprite>(AMMO + AmmoFiles[3], lines);

            var rays = new Sprite[RayFiles.Length];
            for (int i = 0; i < RayFiles.Length; i++) rays[i] = Load<Sprite>(RAY + RayFiles[i], lines);
            ai.revealRays = rays;
            ai.nukeVoice = Load<AudioClip>(VOICE, lines);
            ai.groundMask = LayerMask.GetMask("Ground");
            lines.Add("groundMask = " + ai.groundMask.value);

            // 双保险：BomberAI 会在 Start 禁用 Locomotion，但它的 oneShotClips={"Draw"}
            // 若在禁用前抢跑一帧就会把 Draw 抢走。直接清空，不让它有周期演出。
            SeedanceLocomotion loco = root.GetComponent<SeedanceLocomotion>();
            if (loco != null)
            {
                loco.oneShotClips = new string[0];
                EditorUtility.SetDirty(loco);
                lines.Add("Locomotion.oneShotClips 已清空");
            }

            EditorUtility.SetDirty(ai);
            PrefabUtility.SaveAsPrefabAsset(root, PREFAB);
            lines.Add("已保存 " + PREFAB);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        WriteLog(lines);
        Debug.Log("[投弹手B] 装配完成，详见 Library/bomber_setup.txt");
    }

    static void EnsureSprite(string path, List<string> lines)
    {
        TextureImporter ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti == null) { lines.Add("MISS  importer " + path); return; }
        bool changed = false;
        if (ti.textureType != TextureImporterType.Sprite) { ti.textureType = TextureImporterType.Sprite; changed = true; }
        if (ti.spriteImportMode != SpriteImportMode.Single) { ti.spriteImportMode = SpriteImportMode.Single; changed = true; }
        if (!ti.alphaIsTransparency) { ti.alphaIsTransparency = true; changed = true; }
        if (ti.filterMode != FilterMode.Point) { ti.filterMode = FilterMode.Point; changed = true; }
        if (ti.mipmapEnabled) { ti.mipmapEnabled = false; changed = true; }
        if (ti.textureCompression != TextureImporterCompression.Uncompressed)
        { ti.textureCompression = TextureImporterCompression.Uncompressed; changed = true; }
        if (changed) { ti.SaveAndReimport(); lines.Add("IMPORT  " + path); }
        else lines.Add("IMPORT ok " + path);
    }

    static T Load<T>(string path, List<string> lines) where T : UnityEngine.Object
    {
        T o = AssetDatabase.LoadAssetAtPath<T>(path);
        lines.Add((o != null ? "OK    " : "MISS  ") + path);
        return o;
    }

    static void WriteLog(List<string> lines)
    {
        string p = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Library", "bomber_setup.txt"));
        File.WriteAllLines(p, lines.ToArray(), System.Text.Encoding.UTF8);
        foreach (string l in lines) Debug.Log("[投弹手B] " + l);
    }
}
