using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;


/// <summary>
/// 史莱姆装配：切图 → 建 prefab（幂等）。
///
/// 素材只有一个 Idle：1536×1024，6 帧 512×512，带 spritesheet_1.json 描述。
/// 切片**按 json 的坐标切**，不按网格 —— json 里的帧顺序才是作者排的动画顺序，
/// 按 Unity 网格切（左下起）顺序会乱，6 帧呼吸会跳。
///
/// 建出来的 prefab 没有 Animator：外观由 SlimeNPC 代码播帧（见那里的说明）。
///
/// 菜单：Tools/敌人/8 - 生成史莱姆 prefab（幂等）
/// </summary>
public static class SlimeSetup
{
    private const string ART_DIR = "Assets/Art/Enemy/史莱姆/Idle";
    private const string PNG = ART_DIR + "/spritesheet_1.png";
    private const string JSON = ART_DIR + "/spritesheet_1.json";
    private const string PREFAB = "Assets/Prefabs/Slime.prefab";

    [MenuItem("Tools/敌人/8 - 生成史莱姆 prefab（幂等）", false, 8)]
    public static void Run()
    {
        Sprite[] frames = SliceAndImport();
        if (frames == null || frames.Length == 0) { Debug.LogError("[SlimeSetup] 切片失败"); return; }

        BuildPrefab(frames);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
    }

    // ==================== 切片 ====================
    private static Sprite[] SliceAndImport()
    {
        if (!File.Exists(PNG) || !File.Exists(JSON))
        {
            Debug.LogError("[SlimeSetup] 找不到素材：" + PNG + " / " + JSON);
            return null;
        }

        // 读 json（手写极简解析：只要 frames 里的 name/x/y/w/h）
        string json = File.ReadAllText(JSON);
        var entries = new List<(string name, float x, float y, float w, float h)>();
        int idx = 0;
        while (true)
        {
            int k = json.IndexOf("\"frames\"", idx);
            if (k < 0) break;
            idx = k + 8;
            break;
        }
        // 逐帧块：{"001.png": {"frame": {"x":..,"y":..,"w":..,"h":..}
        int p = 0;
        while (true)
        {
            int q = json.IndexOf("\"frame\"", p);
            if (q < 0) break;
            float x = ReadFloat(json, "\"x\"", q);
            float y = ReadFloat(json, "\"y\"", q);
            float w = ReadFloat(json, "\"w\"", q);
            float h = ReadFloat(json, "\"h\"", q);
            entries.Add(("SlimeIdle_" + (entries.Count + 1).ToString("00"), x, y, w, h));
            p = q + 7;
        }
        if (entries.Count == 0) { Debug.LogError("[SlimeSetup] json 里没解析到帧"); return null; }

        Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(PNG);
        if (tex == null) { Debug.LogError("[SlimeSetup] 读不到贴图"); return null; }
        float texH = tex.height;

        TextureImporter ti = AssetImporter.GetAtPath(PNG) as TextureImporter;
        if (ti == null) { Debug.LogError("[SlimeSetup] 拿不到 TextureImporter"); return null; }

        ti.textureType = TextureImporterType.Sprite;
        ti.spriteImportMode = SpriteImportMode.Multiple;
        ti.spritePixelsPerUnit = 128f;      // 与主角 / 其它敌人一致
        // 像素风必须 Point。2026-11-06 从 Bilinear 改回：Bilinear 下 1:1 也会把
        // 边缘糊成半透明过渡，和项目里其它素材（Hero/敌人）不一致。
        ti.filterMode = FilterMode.Point;
        ti.textureCompression = TextureImporterCompression.Uncompressed;
        ti.maxTextureSize = 2048;

        var metas = new SpriteMetaData[entries.Count];
        for (int i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            // json 的 y 从**上边**算，Unity 的 rect 从**下边**算
            metas[i] = new SpriteMetaData
            {
                name = e.name,
                rect = new Rect(e.x, texH - e.y - e.h, e.w, e.h),
                alignment = (int)SpriteAlignment.Center,
                pivot = new Vector2(0.5f, 0.5f),
            };
        }
        ti.spritesheet = metas;
        ti.SaveAndReimport();

        Sprite[] result = new Sprite[entries.Count];
        Object[] all = AssetDatabase.LoadAllAssetsAtPath(PNG);
        var map = new Dictionary<string, Sprite>();
        foreach (Object o in all)
        {
            Sprite sp = o as Sprite;
            if (sp != null) map[sp.name] = sp;
        }
        for (int i = 0; i < entries.Count; i++)
        {
            if (!map.TryGetValue(entries[i].name, out result[i]))
                Debug.LogWarning("[SlimeSetup] 缺帧 " + entries[i].name);
        }
        Debug.Log("[SlimeSetup] 切出 " + entries.Count + " 帧（" + entries[0].w + "×" + entries[0].h + "）");
        return result;
    }

    private static float ReadFloat(string s, string key, int from)
    {
        int k = s.IndexOf(key, from);
        if (k < 0) return 0f;
        int c = s.IndexOf(':', k);
        int end = s.IndexOfAny(new char[] { ',', '}' }, c + 1);
        string num = s.Substring(c + 1, end - c - 1).Trim();
        float v;
        return float.TryParse(num, System.Globalization.NumberStyles.Float,
                              System.Globalization.CultureInfo.InvariantCulture, out v) ? v : 0f;
    }

    // ==================== 建 prefab ====================
    private static void BuildPrefab(Sprite[] frames)
    {
        GameObject root = new GameObject("Slime");

        SpriteRenderer sr = root.AddComponent<SpriteRenderer>();
        sr.sprite = frames[0];
        sr.sortingLayerName = "Gameplay";
        sr.sortingOrder = 1;

        Rigidbody2D rb = root.AddComponent<Rigidbody2D>();
        rb.gravityScale = 4f;
        rb.freezeRotation = true;
        rb.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
        rb.interpolation = RigidbodyInterpolation2D.Interpolate;

        BoxCollider2D col = root.AddComponent<BoxCollider2D>();
        // 先给个占位，真正尺寸由 ActorRig.Fit 按像素拟合（菜单 Tools/敌人/3）
        col.size = new Vector2(0.9f, 0.7f);
        col.offset = new Vector2(0f, -0.35f);

        EnemyHealth hp = root.AddComponent<EnemyHealth>();
        hp.maxHp = 30f;              // 史莱姆是最脆的杂兵

        SlimeNPC npc = root.AddComponent<SlimeNPC>();
        // 多动作版：先只塞 Idle，其余动作等补拍素材到了由 Extend 步骤追加
        npc.SetIdleFrames(frames);   // 2026-10-24：改走 SetIdleFrames（内部 8fps 循环），避开 CS1061

        // 这三个由 Awake 兜底添加，但显式挂上便于检查
        root.AddComponent<EnemySense>();
        root.AddComponent<EnemyMotor>();
        SlimeBrain brain = root.AddComponent<SlimeBrain>();
        brain.attacks = SlimeBrain.MakeDefaultAttacks();

        bool exists = AssetDatabase.LoadAssetAtPath<GameObject>(PREFAB) != null;
        PrefabUtility.SaveAsPrefabAsset(root, PREFAB);
        Object.DestroyImmediate(root);

        Debug.Log("[SlimeSetup] prefab " + (exists ? "已更新" : "已新建") + "：" + PREFAB
            + "（帧 " + frames.Length + "，HP 30，招式 " + brain.attacks.Length + "）");
    }
}
