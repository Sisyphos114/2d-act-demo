using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.U2D;
using UnityEditor.U2D.Sprites;
using UnityEngine;

/// <summary>
/// 主角「下落」循环动画装配（切片 + Clip + 状态机）。
/// 素材：`Enemy/_inbox/主角/Fall.mp4` → extract.py 抽帧 → 已在 Python 侧做过
///       「对齐跳跃顶点」的纵向偏移（-98px，使脚底线=284，与 Jump 顶点帧一致），
///       输出 `Assets/Art/Hero/fall/FallRight.png` / `FallLeft.png`（5×2=10 帧，格 512）。
///
/// 菜单：Tools/主角/1 - 导入下落动画
///   ① 两张表按 5×2 / 512×512 / PPU 128 切片（与 Hero 系列一致，Point 过滤）
///   ② 生成 Clip `Fall_Right/Left`：10 帧 @15fps = 0.667s，Loop Time 开
///   ③ 往 Hero.controller 加 Fall_Right/Left 两个状态（**不加转换**：
///      PlayerController 在下落时手动 Play，靠状态名判断，避免 AnyState 打架）
///
/// 可重复执行（幂等）。
/// </summary>
public static class PlayerFallSetup
{
    const string ArtDir   = "Assets/Art/Hero/fall";
    const string AnimDir  = "Assets/Animations";
    const string CtrlPath = "Assets/Animators/Hero.controller";

    const int Cols = 5, Rows = 2, Frames = 10;
    const int CellW = 512, CellH = 512;
    const float PPU = 128f;
    const float SampleFps = 15f;

    [MenuItem("Tools/主角/1 - 导入下落动画", false, 1)]
    public static void RunAll()
    {
        ImportAndSlice();
        AssetDatabase.Refresh();
        BuildClips();
        WireAnimator();
        Verify();
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
    }

    // ============================================================
    // ① 导入 + 切片
    // ============================================================
    static void ImportAndSlice()
    {
        foreach (string dir in new[] { "Right", "Left" })
        {
            string path = ArtDir + "/Fall" + dir + ".png";
            if (!File.Exists(path)) { Debug.LogError("[下落动画] 缺文件 " + path); continue; }
            ApplyImport(path);
            SliceGrid(path, "Fall" + dir);
        }
        Debug.Log("[下落动画] 切片完成（" + Frames + " 帧 × 2 向）");
    }

    static void ApplyImport(string path)
    {
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti == null) return;
        ti.textureType         = TextureImporterType.Sprite;
        ti.spriteImportMode    = SpriteImportMode.Multiple;
        ti.spritePixelsPerUnit = PPU;
        ti.filterMode          = FilterMode.Point;
        ti.textureCompression  = TextureImporterCompression.Uncompressed;
        ti.mipmapEnabled       = false;
        ti.alphaIsTransparency = true;
        ti.maxTextureSize      = 4096;
        ti.SaveAndReimport();
    }

    static void SliceGrid(string path, string key)
    {
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        var factory = new SpriteDataProviderFactories();
        factory.Init();
        var dp = factory.GetSpriteEditorDataProviderFromObject(ti);
        if (dp == null) { Debug.LogError("[下落动画] 取不到 SpriteEditorDataProvider：" + path); return; }
        dp.InitSpriteEditorDataProvider();

        var rects = new SpriteRect[Frames];
        for (int i = 0; i < Frames; i++)
        {
            int r = i / Cols, c = i % Cols;
            rects[i] = new SpriteRect
            {
                name      = key + "_" + (i + 1).ToString("00"),
                spriteID  = GUID.Generate(),
                rect      = new Rect(c * CellW, (Rows - 1 - r) * CellH, CellW, CellH),  // 纹素原点左下
                alignment = SpriteAlignment.Center,
                pivot     = new Vector2(0.5f, 0.5f),
                border    = Vector4.zero,
            };
        }
        dp.SetSpriteRects(rects);

        var nameId = dp.GetDataProvider<ISpriteNameFileIdDataProvider>();
        if (nameId != null)
        {
            var pairs = new List<SpriteNameFileIdPair>(Frames);
            foreach (var r in rects) pairs.Add(new SpriteNameFileIdPair(r.name, r.spriteID));
            nameId.SetNameFileIdPairs(pairs);
        }
        dp.Apply();
        ti.SaveAndReimport();
    }

    // ============================================================
    // ② 生成 Clip（循环）
    // ============================================================
    static void BuildClips()
    {
        foreach (string dir in new[] { "Right", "Left" })
            BuildOneClip(dir);
    }

    static void BuildOneClip(string dir)
    {
        string texPath = ArtDir + "/Fall" + dir + ".png";
        var map = new Dictionary<string, Sprite>();
        foreach (var o in AssetDatabase.LoadAllAssetsAtPath(texPath))
        {
            var sp = o as Sprite;
            if (sp != null) map[sp.name] = sp;
        }
        if (map.Count != Frames)
        {
            Debug.LogError("[下落动画] " + texPath + " 只有 " + map.Count + " 个 Sprite（应为 " + Frames + "）");
            return;
        }

        var keys = new List<ObjectReferenceKeyframe>();
        float t = 0f;
        for (int f = 1; f <= Frames; f++)
        {
            string nm = "Fall" + dir + "_" + f.ToString("00");
            if (!map.ContainsKey(nm)) { Debug.LogError("[下落动画] 缺帧 " + nm); return; }
            keys.Add(new ObjectReferenceKeyframe { time = t, value = map[nm] });
            t += 1f / SampleFps;
        }
        // 循环：最后一帧之后不再补尾帧，让 Unity 自动补到「末关键帧+1帧」= 一整轮

        var clip = new AnimationClip();
        clip.name      = "Fall_" + dir;
        clip.frameRate = SampleFps;
        clip.legacy    = false;

        var binding = new EditorCurveBinding
        {
            path = "",
            type = typeof(SpriteRenderer),
            propertyName = "m_Sprite",
        };
        AnimationUtility.SetObjectReferenceCurve(clip, binding, keys.ToArray());

        var so = new SerializedObject(clip);
        var st = so.FindProperty("m_AnimationClipSettings");
        if (st != null)
        {
            var loop = st.FindPropertyRelative("m_LoopTime");
            if (loop != null) loop.boolValue = true;
            var stop = st.FindPropertyRelative("m_StopTime");
            if (stop != null) stop.floatValue = t;
        }
        so.ApplyModifiedProperties();

        string outPath = AnimDir + "/" + clip.name + ".anim";
        AssetDatabase.DeleteAsset(outPath);
        AssetDatabase.CreateAsset(clip, outPath);
        Debug.Log(string.Format("[下落动画] {0}：{1} 帧 @{2}fps = {3:0.00}s（循环）",
            clip.name, Frames, SampleFps, t));
    }

    // ============================================================
    // ③ 接线状态机（只加状态，不加转换）
    // ============================================================
    static void WireAnimator()
    {
        var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(CtrlPath);
        if (ac == null) { Debug.LogError("[下落动画] 找不到 " + CtrlPath); return; }
        var sm = ac.layers[0].stateMachine;

        foreach (string dir in new[] { "Right", "Left" })
        {
            var old = FindState(sm, "Fall_" + dir);
            if (old != null) sm.RemoveState(old);
        }

        int added = 0;
        foreach (string dir in new[] { "Right", "Left" })
        {
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(AnimDir + "/Fall_" + dir + ".anim");
            if (clip == null) { Debug.LogError("[下落动画] 缺 Clip Fall_" + dir); continue; }
            var st = sm.AddState("Fall_" + dir, new Vector3(1200f, dir == "Right" ? 240f : -240f, 0f));
            st.motion = clip;
            st.speed  = 1f;
            added++;
        }

        // 出边：Fall 是循环动画，不能用 Jump 那种 exitTime=1 的写法（循环永远到不了 1）。
        // 落地时 PlayerController 会把 IsJump 置 false → 靠这个条件回 Idle，再由 Idle 的 IsWalk 转走/跑。
        int links = 0;
        foreach (string dir in new[] { "Right", "Left" })
        {
            var fall  = FindState(sm, "Fall_" + dir);
            var idle  = FindState(sm, "Idle_" + dir);
            if (fall == null || idle == null) continue;
            var t = fall.AddTransition(idle);
            t.hasExitTime         = false;
            t.hasFixedDuration    = true;
            t.duration            = 0.08f;
            t.canTransitionToSelf = false;
            t.AddCondition(AnimatorConditionMode.IfNot, 0f, "IsJump");
            t.AddCondition(AnimatorConditionMode.Equals, dir == "Right" ? 1f : -1f, "Dir");
            links++;
        }

        EditorUtility.SetDirty(ac);
        Debug.Log("[下落动画] 状态机已加 " + added + " 个状态 + " + links + " 条落地出边（其余由 PlayerController 手动 Play）");
    }

    static AnimatorState FindState(AnimatorStateMachine sm, string name)
    {
        foreach (var cs in sm.states)
            if (cs.state != null && cs.state.name == name) return cs.state;
        return null;
    }

    // ============================================================
    // 检查
    // ============================================================
    [MenuItem("Tools/主角/2 - 检查下落动画", false, 20)]
    public static void Verify()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("=== 切片 ===");
        foreach (string dir in new[] { "Right", "Left" })
        {
            int n = 0;
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(ArtDir + "/Fall" + dir + ".png"))
                if (o is Sprite) n++;
            sb.AppendLine("  Fall" + dir + " : " + n + " 帧");
        }

        sb.AppendLine("=== Clip ===");
        foreach (string dir in new[] { "Right", "Left" })
        {
            var c = AssetDatabase.LoadAssetAtPath<AnimationClip>(AnimDir + "/Fall_" + dir + ".anim");
            sb.AppendLine("  Fall_" + dir + " : " + (c == null ? "缺失" : c.length.ToString("0.000") + "s"));
        }

        var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(CtrlPath);
        if (ac != null)
        {
            var sm = ac.layers[0].stateMachine;
            sb.AppendLine("=== 状态（共 " + sm.states.Length + "）===");
            foreach (string dir in new[] { "Right", "Left" })
            {
                var st = FindState(sm, "Fall_" + dir);
                sb.AppendLine("  Fall_" + dir + " : " + (st == null ? "缺失" : "motion=" + st.motion.name + " 出边=" + st.transitions.Length));
            }
        }
        Debug.Log("[下落动画] 检查结果\n" + sb);
    }
}
