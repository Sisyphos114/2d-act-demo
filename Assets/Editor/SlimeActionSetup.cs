using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.U2D;
using UnityEditor.U2D.Sprites;
using UnityEngine;

/// <summary>
/// 史莱姆「多动作」装配：把补拍的 Walk / Attack / Hurt / Death 精灵表切好、塞进 prefab 的 SlimeNPC.clips。
///
/// 素材来源（extract.py 出库）：
///   Assets/Art/Enemy/史莱姆/&lt;Action&gt;/sheet_R.png   —— 5 列 × N 行、格 512、PPU 128
///   extract.py 的 --feet-px 184 / --target-height 130 必须和 Idle 一致，
///   否则新动作的脚底会浮空或陷地（Idle 单帧脚底在 512 格里距底 184px）。
///
/// 为什么不进 Animator：SlimeNPC 是代码播帧的（见 SlimeNPC 头注释），
/// 史莱姆靠「挤压 + 物理弹跳」立住，不需要状态机。
///
/// 菜单：Tools/敌人/9 - 导入史莱姆动作（幂等）
///   可重复执行；已存在的动作会被最新的精灵表覆盖。
///   注意：重跑 SlimeSetup（8）会把 clips 重置成只有 Idle，之后需要再跑一次本菜单。
/// </summary>
public static class SlimeActionSetup
{
    const string ART_ROOT = "Assets/Art/Enemy/史莱姆";
    const string IDLE_PNG = ART_ROOT + "/Idle/spritesheet_1.png";
    const string PREFAB   = "Assets/Prefabs/Slime.prefab";

    const int CellW = 512, CellH = 512;
    const float PPU = 128f;

    /// key=目录名，value=(ActionId, fps, loop)
    struct ActionDef
    {
        public string dir;
        public SlimeNPC.ActionId id;
        public float fps;
        public bool loop;
        public ActionDef(string d, SlimeNPC.ActionId a, float f, bool l) { dir = d; id = a; fps = f; loop = l; }
    }

    static readonly ActionDef[] Actions =
    {
        // 弹跳前进：轻快，和物理 hopInterval(0.85s) 配合
        new ActionDef("Walk",   SlimeNPC.ActionId.Walk,   12f, true),
        // 蓄力撞击：短促，不循环
        new ActionDef("Attack", SlimeNPC.ActionId.Attack, 14f, false),
        // 受击：快进快出
        new ActionDef("Hurt",   SlimeNPC.ActionId.Hurt,   14f, false),
        // 死亡：塌陷，播完停住
        new ActionDef("Death",  SlimeNPC.ActionId.Death,  12f, false),
    };

    [MenuItem("Tools/敌人/9 - 导入史莱姆动作（幂等）", false, 9)]
    public static void Run()
    {
        // 抽帧脚本是在 Unity 外面写文件的，不 Refresh 的话 AssetDatabase 看不到新目录
        AssetDatabase.Refresh();

        var built = new Dictionary<SlimeNPC.ActionId, SlimeNPC.Clip>();

        // ---- Idle：沿用 SlimeSetup 切好的 6 帧 ----
        EnsurePointFilter(IDLE_PNG);
        Sprite[] idle = LoadSprites(IDLE_PNG, "SlimeIdle_");
        if (idle != null && idle.Length > 0)
        {
            built[SlimeNPC.ActionId.Idle] = new SlimeNPC.Clip
            {
                action = SlimeNPC.ActionId.Idle, frames = idle, fps = 8f, loop = true
            };
            Debug.Log("[史莱姆动作] Idle：" + idle.Length + " 帧");
        }
        else Debug.LogWarning("[史莱姆动作] 读不到 Idle 帧（先跑菜单 8）");

        // ---- 其余动作 ----
        foreach (ActionDef def in Actions)
        {
            string png = ART_ROOT + "/" + def.dir + "/sheet_R.png";
            if (!File.Exists(png))
            {
                Debug.LogWarning("[史莱姆动作] 跳过 " + def.dir + "：缺 " + png);
                continue;
            }
            int cols, rows;
            Sprite[] frames = SliceAndImport(png, def.dir, out cols, out rows);
            if (frames == null || frames.Length == 0) continue;

            built[def.id] = new SlimeNPC.Clip
            {
                action = def.id, frames = frames, fps = def.fps, loop = def.loop
            };
            Debug.Log(string.Format("[史莱姆动作] {0}：{1} 帧（{2}×{3} 格） @{4}fps loop={5}",
                def.dir, frames.Length, cols, rows, def.fps, def.loop));
        }

        if (built.Count == 0) { Debug.LogError("[史莱姆动作] 一个动作都没装配上"); return; }

        WritePrefab(built);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
    }

    // ==================== 切图 ====================
    /// <summary>像素风必须 Point。Bilinear 会把 1:1 的边缘也糊成半透明过渡。</summary>
    static void EnsurePointFilter(string png)
    {
        TextureImporter ti = AssetImporter.GetAtPath(png) as TextureImporter;
        if (ti == null || ti.filterMode == FilterMode.Point) return;
        ti.filterMode = FilterMode.Point;
        ti.SaveAndReimport();
        Debug.Log("[史莱姆动作] " + png + " filterMode 已改为 Point");
    }

    // 2026-11-14 改为 public：SlimeHopSetup 增量接入新动作时复用同一套切图口径，
    // 不重跑本菜单（重跑会把已有 4 张表连同 .meta 一起重切）。
    public static Sprite[] SliceAndImport(string png, string key, out int cols, out int rows)
    {
        cols = 5; rows = 0;

        // ⚠️ 顺序很重要：**先**把 importer 设成 4096 / Sprite，SaveAndReimport，**再**读尺寸算网格。
        // 反过来会踩坑：贴图第一次导入时受默认 2048 上限约束，2560×1024 被缩成 2048×819，
        // 按它算出来 2048/512=4 列、819/512=1.59 行，切片全错（2026-11-06 实测）。
        TextureImporter ti = AssetImporter.GetAtPath(png) as TextureImporter;
        if (ti == null) { Debug.LogError("[史莱姆动作] 拿不到 TextureImporter " + png); return null; }
        ti.textureType = TextureImporterType.Sprite;
        ti.spriteImportMode = SpriteImportMode.Multiple;
        ti.spritePixelsPerUnit = PPU;
        ti.filterMode = FilterMode.Point;
        ti.textureCompression = TextureImporterCompression.Uncompressed;
        ti.maxTextureSize = 4096;   // 5 列 × 512 = 2560 > 默认 2048
        ti.alphaIsTransparency = true;
        // ⚠️ 光设 ti.maxTextureSize 只改「默认平台」。meta 里 Standalone / WebGL 这些
        // 平台覆盖条目还留着 2048，出包时贴图会被压到 2048 宽 → 5 列 512 的网格错位、
        // 动画直接花屏。必须逐个平台覆盖也设上去（2026-11-06 在 meta 里亲眼看到 85/98 行还是 2048）。
        foreach (string pf in new string[] { "DefaultTexturePlatform", "Standalone", "WebGL", "Android", "iPhone" })
        {
            TextureImporterPlatformSettings ps = ti.GetPlatformTextureSettings(pf);
            if (ps == null) continue;
            ps.maxTextureSize = 4096;
            ti.SetPlatformTextureSettings(ps);
        }
        ti.SaveAndReimport();

        Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(png);
        if (tex == null) { Debug.LogError("[史莱姆动作] 读不到贴图 " + png); return null; }
        if (tex.width % CellW != 0 || tex.height % CellH != 0)
        {
            Debug.LogError(string.Format("[史莱姆动作] {0} 导入后尺寸 {1}×{2} 不是 512 的整数倍",
                png, tex.width, tex.height));
            return null;
        }
        cols = tex.width / CellW;
        rows = tex.height / CellH;
        int total = cols * rows;

        var factory = new SpriteDataProviderFactories();
        factory.Init();
        ISpriteEditorDataProvider dp = factory.GetSpriteEditorDataProviderFromObject(ti);
        dp.InitSpriteEditorDataProvider();

        var rects = new SpriteRect[total];
        for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++)
            {
                int i = r * cols + c;
                rects[i] = new SpriteRect
                {
                    name = "Slime" + key + "_" + (i + 1).ToString("00"),
                    spriteID = GUID.Generate(),
                    // 纹素原点在左下：第 r 行（自上往下）对应 y = (rows-1-r)*CellH
                    rect = new Rect(c * CellW, (rows - 1 - r) * CellH, CellW, CellH),
                    alignment = SpriteAlignment.Center,
                    pivot = new Vector2(0.5f, 0.5f),
                    border = Vector4.zero,
                };
            }
        dp.SetSpriteRects(rects);

        var nameId = dp.GetDataProvider<ISpriteNameFileIdDataProvider>();
        if (nameId != null)
        {
            var pairs = new List<SpriteNameFileIdPair>(total);
            foreach (var r in rects) pairs.Add(new SpriteNameFileIdPair(r.name, r.spriteID));
            nameId.SetNameFileIdPairs(pairs);
        }
        dp.Apply();
        ti.SaveAndReimport();

        Sprite[] result = LoadSprites(png, "Slime" + key + "_");
        if (result == null || result.Length != total)
            Debug.LogWarning("[史莱姆动作] " + png + " 切出 " + (result == null ? 0 : result.Length)
                             + " 帧，期望 " + total);
        return result;
    }

    static Sprite[] LoadSprites(string png, string prefix)
    {
        var map = new Dictionary<string, Sprite>();
        foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(png))
        {
            Sprite sp = o as Sprite;
            if (sp != null && sp.name.StartsWith(prefix)) map[sp.name] = sp;
        }
        var list = new List<Sprite>(map.Values);
        list.Sort(delegate (Sprite a, Sprite b) { return string.CompareOrdinal(a.name, b.name); });
        return list.ToArray();
    }

    // ==================== 写 prefab ====================
    static void WritePrefab(Dictionary<SlimeNPC.ActionId, SlimeNPC.Clip> built)
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PREFAB);
        if (prefab == null) { Debug.LogError("[史莱姆动作] 找不到 " + PREFAB + "（先跑菜单 8）"); return; }

        GameObject root = PrefabUtility.LoadPrefabContents(PREFAB);
        SlimeNPC npc = root.GetComponent<SlimeNPC>();
        if (npc == null) { Debug.LogError("[史莱姆动作] prefab 上没有 SlimeNPC"); PrefabUtility.UnloadPrefabContents(root); return; }

        // 原有 clips 里已有、这次没重切的（比如只有 Idle）保留
        var final = new List<SlimeNPC.Clip>();
        if (npc.clips != null)
            foreach (var c in npc.clips)
                if (c != null && !built.ContainsKey(c.action) && c.frames != null && c.frames.Length > 0)
                    final.Add(c);
        foreach (var kv in built) final.Add(kv.Value);
        final.Sort(delegate (SlimeNPC.Clip a, SlimeNPC.Clip b) { return ((int)a.action).CompareTo((int)b.action); });

        npc.clips = final.ToArray();
        EditorUtility.SetDirty(npc);

        PrefabUtility.SaveAsPrefabAsset(root, PREFAB);
        PrefabUtility.UnloadPrefabContents(root);

        var names = new List<string>();
        foreach (var c in final) names.Add(c.action + "(" + c.frames.Length + "帧)");
        Debug.Log("[史莱姆动作] prefab 已更新：" + string.Join(", ", names.ToArray()));
    }
}
