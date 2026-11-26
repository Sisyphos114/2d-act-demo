using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.U2D;
using UnityEditor.U2D.Sprites;
using UnityEngine;

/// <summary>
/// 臭企鹅死亡动画装配（切片 + Clip + 状态机）。
/// 素材：`Enemy/臭企鹅/dead/企鹅死亡.png`（5×8=40 帧，格 768×512，朝右），
///      已镜像出 `Assets/Art/Enemy/臭企鹅/DeathLeft.png`。
///
/// 菜单：Tools/臭企鹅/1 - 导入死亡动画
///   ① 两张表按 5×8 / 768×512 / PPU 128 切片（与现有企鹅系列一致，Point 过滤）
///   ② 生成 Clip `Penguin_Death_Right/Left`：**只用第 5~34 帧**（1~5 是站立重复、35~40 是倒地定格）
///      15fps × 30 帧 = 2.0s
///   ③ 往 PenguinNPC.controller 加 Death_Right/Left 两个终态 + 从全部现有状态的转换
///
/// 可重复执行（幂等）。
/// </summary>
public static class PenguinDeathSetup
{
    const string ArtDir   = "Assets/Art/Enemy/臭企鹅";
    const string AnimDir  = "Assets/Animations";
    const string CtrlPath = "Assets/Animators/PenguinNPC.controller";

    const int Cols = 5, Rows = 8, Frames = 40;
    const int CellW = 768, CellH = 512;
    const float PPU = 128f;

    // 有效帧：第 5~34 帧（1-based，含）
    const int FirstFrame = 5;
    const int LastFrame  = 34;
    const float SampleFps = 15f;

    const int DeathActionValue = 7;   // PenguinNPC.ActionId.Death

    [MenuItem("Tools/臭企鹅/1 - 导入死亡动画", false, 1)]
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
            string path = ArtDir + "/Death" + dir + ".png";
            if (!File.Exists(path)) { Debug.LogError("[死亡动画] 缺文件 " + path); continue; }
            ApplyImport(path);
            SliceGrid(path, "Death" + dir);
        }
        Debug.Log("[死亡动画] 切片完成（" + Frames + " 帧 × 2 向）");
    }

    static void ApplyImport(string path)
    {
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti == null) return;
        ti.textureType         = TextureImporterType.Sprite;
        ti.spriteImportMode    = SpriteImportMode.Multiple;
        ti.spritePixelsPerUnit = PPU;
        ti.filterMode          = FilterMode.Point;          // 与现有企鹅系列一致
        ti.textureCompression  = TextureImporterCompression.Uncompressed;
        ti.mipmapEnabled       = false;
        ti.alphaIsTransparency = true;
        ti.maxTextureSize      = 8192;                       // 表宽 3840
        ti.SaveAndReimport();
    }

    static void SliceGrid(string path, string key)
    {
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        var factory = new SpriteDataProviderFactories();
        factory.Init();
        var dp = factory.GetSpriteEditorDataProviderFromObject(ti);
        if (dp == null) { Debug.LogError("[死亡动画] 取不到 SpriteEditorDataProvider：" + path); return; }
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
    // ② 生成 Clip
    // ============================================================
    static void BuildClips()
    {
        foreach (string dir in new[] { "Right", "Left" })
            BuildOneClip(dir);
    }

    static void BuildOneClip(string dir)
    {
        string texPath = ArtDir + "/Death" + dir + ".png";
        var map = new Dictionary<string, Sprite>();
        foreach (var o in AssetDatabase.LoadAllAssetsAtPath(texPath))
        {
            var sp = o as Sprite;
            if (sp != null) map[sp.name] = sp;
        }
        if (map.Count != Frames)
        {
            Debug.LogError("[死亡动画] " + texPath + " 只有 " + map.Count + " 个 Sprite（应为 " + Frames + "）");
            return;
        }

        var keys = new List<ObjectReferenceKeyframe>();
        float t = 0f;
        for (int f = FirstFrame; f <= LastFrame; f++)
        {
            string nm = "Death" + dir + "_" + f.ToString("00");
            if (!map.ContainsKey(nm)) { Debug.LogError("[死亡动画] 缺帧 " + nm); return; }
            keys.Add(new ObjectReferenceKeyframe { time = t, value = map[nm] });
            t += 1f / SampleFps;
        }
        // 收尾关键帧（提前一帧，抵消 Unity 建资产时的 +1 帧补齐）
        keys.Add(new ObjectReferenceKeyframe
        {
            time = t - 1f / SampleFps,
            value = map["Death" + dir + "_" + LastFrame.ToString("00")]
        });

        var clip = new AnimationClip();
        clip.name      = "Penguin_Death_" + dir;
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
            if (loop != null) loop.boolValue = false;
            var stop = st.FindPropertyRelative("m_StopTime");
            if (stop != null) stop.floatValue = t;
        }
        so.ApplyModifiedProperties();

        string outPath = AnimDir + "/" + clip.name + ".anim";
        AssetDatabase.DeleteAsset(outPath);
        AssetDatabase.CreateAsset(clip, outPath);
        Debug.Log(string.Format("[死亡动画] {0}：{1} 帧 @{2}fps = {3:0.00}s",
            clip.name, LastFrame - FirstFrame + 1, SampleFps, t));
    }

    // ============================================================
    // ③ 接线状态机
    // ============================================================
    static void WireAnimator()
    {
        var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(CtrlPath);
        if (ac == null) { Debug.LogError("[死亡动画] 找不到 " + CtrlPath); return; }
        var sm = ac.layers[0].stateMachine;

        // 幂等：先删旧状态（连带删掉指向它的转换）
        foreach (string dir in new[] { "Right", "Left" })
        {
            var old = FindState(sm, "Death_" + dir);
            if (old != null) sm.RemoveState(old);
        }

        // 建状态
        var death = new Dictionary<string, AnimatorState>();
        foreach (string dir in new[] { "Right", "Left" })
        {
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(AnimDir + "/Penguin_Death_" + dir + ".anim");
            if (clip == null) { Debug.LogError("[死亡动画] 缺 Clip Penguin_Death_" + dir); continue; }
            var st = sm.AddState("Death_" + dir, new Vector3(1400f, dir == "Right" ? 240f : -240f, 0f));
            st.motion = clip;
            st.speed  = 1f;
            death["Death_" + dir] = st;
        }
        if (death.Count < 2) return;

        // 从所有「已经在场」的状态各加两条转换 → Death_Right / Death_Left
        int added = 0;
        foreach (var cs in sm.states)
        {
            var src = cs.state;
            if (src == null || src.name.StartsWith("Death_")) continue;   // 死亡状态是终态，不再出边

            foreach (string dir in new[] { "Right", "Left" })
            {
                var t = src.AddTransition(death["Death_" + dir]);
                t.hasExitTime         = false;
                t.hasFixedDuration    = true;
                t.duration            = 0.06f;
                t.canTransitionToSelf = false;
                t.AddCondition(AnimatorConditionMode.Equals, DeathActionValue, "Action");
                t.AddCondition(AnimatorConditionMode.Equals, dir == "Right" ? 1f : -1f, "Dir");
                added++;
            }
        }

        EditorUtility.SetDirty(ac);
        Debug.Log("[死亡动画] 状态机接线完成：2 个终态 + " + added + " 条转换（Death 自身无出边）");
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
    [MenuItem("Tools/臭企鹅/2 - 检查死亡动画", false, 20)]
    public static void Verify()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("=== 切片 ===");
        foreach (string dir in new[] { "Right", "Left" })
        {
            int n = 0;
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(ArtDir + "/Death" + dir + ".png"))
                if (o is Sprite) n++;
            sb.AppendLine("  Death" + dir + " : " + n + " 帧");
        }

        sb.AppendLine("=== Clip ===");
        foreach (string dir in new[] { "Right", "Left" })
        {
            var c = AssetDatabase.LoadAssetAtPath<AnimationClip>(AnimDir + "/Penguin_Death_" + dir + ".anim");
            sb.AppendLine("  Penguin_Death_" + dir + " : " + (c == null ? "缺失" : c.length.ToString("0.000") + "s"));
        }

        var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(CtrlPath);
        if (ac != null)
        {
            var sm = ac.layers[0].stateMachine;
            sb.AppendLine("=== 状态（共 " + sm.states.Length + "）===");
            foreach (string dir in new[] { "Right", "Left" })
            {
                var st = FindState(sm, "Death_" + dir);
                sb.AppendLine("  Death_" + dir + " : " + (st == null ? "缺失" : "motion=" + st.motion.name + " 出边=" + st.transitions.Length));
            }
            int toDeath = 0;
            foreach (var cs in sm.states)
                foreach (var t in cs.state.transitions)
                    if (t.destinationState != null && t.destinationState.name.StartsWith("Death_")) toDeath++;
            sb.AppendLine("  指向 Death 的转换共 " + toDeath + " 条");
        }
        Debug.Log("[死亡动画] 检查结果\n" + sb);
    }
}
