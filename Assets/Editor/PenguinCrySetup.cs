using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.U2D;
using UnityEditor.U2D.Sprites;
using UnityEngine;

/// <summary>
/// 臭企鹅「哭泣 · 悲伤 debuff」动作装配（切片 + Clip + 状态机）——幂等可重跑。
///
/// 素材：Enemy/臭企鹅/cry-对玩家释放悲伤情绪减攻击力debuff/企鹅哭泣.png（5×12 = 60 帧，格 768×512，朝右）
///       PenguinSpritePipeline/cry_build.py 已在纹理空间把它归一化到 Idle1 的体型，
///       并逐格镜像出左向表 → Assets/Art/Enemy/臭企鹅/{CryRight,CryLeft}.png
///       （512 格、脚底 F=127、头内切圆 R≈53.6 ≈ Idle1 的 51.2）
///
/// 菜单：Tools/臭企鹅/3 - 导入哭泣动画
///   ① 两张表按 5×12 / 512×512 / PPU 128 / pivot_y=0.498047 切片（与 Roar/Hypno 完全一致）
///   ② 生成 Clip `Penguin_Cry_Right/Left`：60 帧 @15fps = 4.0s，单次（不循环）
///   ③ 往 PenguinNPC.controller 加 Cry_Right/Left 两个状态，并补齐与现有状态的互转
///      （Action==8 + Dir 互斥；Death 仍是终态、不出边；Cry→Death 补一条，防止调试期边哭边死卡住）
///
/// 与 PenguinNPCSetup（Tools/部署臭企鹅NPC）的关系：
///   本脚本只碰 Cry 的两张表 / 两个 Clip / 两个状态，不动别的动作；
///   PenguinNPCSetup 的 Sheets 里也登记了 Cry，重跑主部署脚本时状态不会被当成"已废弃"清掉。
/// </summary>
public static class PenguinCrySetup
{
    const string ArtDir   = "Assets/Art/Enemy/臭企鹅";
    const string AnimDir  = "Assets/Animations";
    const string CtrlPath = "Assets/Animators/PenguinNPC.controller";

    const int Cols = 5, Rows = 12, Frames = 60;
    const int CellW = 512, CellH = 512;
    const float PPU = 128f;
    const float FeetPx = 127f;                       // cry_build.py 落位：脚底距格底 127px
    const float SampleFps = 15f;

    const int CryActionValue = 8;                    // PenguinNPC.ActionId.Cry

    static float PivotY { get { return (FeetPx + PPU) / CellH; } }   // 0.49804688

    [MenuItem("Tools/臭企鹅/3 - 导入哭泣动画", false, 3)]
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
            string path = ArtDir + "/Cry" + dir + ".png";
            if (!File.Exists(path)) { Debug.LogError("[哭泣动画] 缺文件 " + path); continue; }
            ApplyImport(path);
            SliceGrid(path, "Cry" + dir);
        }
        Debug.Log("[哭泣动画] 切片完成（" + Frames + " 帧 × 2 向，pivot_y=" + PivotY.ToString("0.000000") + "）");
    }

    static void ApplyImport(string path)
    {
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti == null) return;
        ti.textureType         = TextureImporterType.Sprite;
        ti.spriteImportMode    = SpriteImportMode.Multiple;
        ti.spritePixelsPerUnit = PPU;
        ti.filterMode          = FilterMode.Point;        // 与现有企鹅系列一致
        ti.textureCompression  = TextureImporterCompression.Uncompressed;
        ti.mipmapEnabled       = false;
        ti.alphaIsTransparency = true;
        ti.maxTextureSize      = 8192;                    // 表宽 2560、高 6144
        ti.SaveAndReimport();
    }

    static void SliceGrid(string path, string key)
    {
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        var factory = new SpriteDataProviderFactories();
        factory.Init();
        var dp = factory.GetSpriteEditorDataProviderFromObject(ti);
        if (dp == null) { Debug.LogError("[哭泣动画] 取不到 SpriteEditorDataProvider：" + path); return; }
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
                // 必须用 Custom：SpriteEditorDataProvider 在 alignment=Center 时会把 pivot 重置回 0.5/0.5，
                // 那样脚底会比 Idle1 高 1px（256 vs 255），和 PPU 128 的碰撞盒底面对不齐
                alignment = SpriteAlignment.Custom,
                pivot     = new Vector2(0.5f, PivotY),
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
    // ② 生成 Clip（60 帧 @15fps = 4.0s，单次）
    // ============================================================
    static void BuildClips()
    {
        foreach (string dir in new[] { "Right", "Left" })
            BuildOneClip(dir);
    }

    static void BuildOneClip(string dir)
    {
        string texPath = ArtDir + "/Cry" + dir + ".png";
        var map = new Dictionary<string, Sprite>();
        foreach (var o in AssetDatabase.LoadAllAssetsAtPath(texPath))
        {
            var sp = o as Sprite;
            if (sp != null) map[sp.name] = sp;
        }
        if (map.Count != Frames)
        {
            Debug.LogError("[哭泣动画] " + texPath + " 只有 " + map.Count + " 个 Sprite（应为 " + Frames + "）");
            return;
        }

        var keys = new List<ObjectReferenceKeyframe>();
        float t = 0f;
        for (int f = 1; f <= Frames; f++)
        {
            string nm = "Cry" + dir + "_" + f.ToString("00");
            if (!map.ContainsKey(nm)) { Debug.LogError("[哭泣动画] 缺帧 " + nm); return; }
            keys.Add(new ObjectReferenceKeyframe { time = t, value = map[nm] });
            t += 1f / SampleFps;
        }
        // 收尾关键帧（提前一帧，抵消 Unity 建资产时的 +1 帧补齐）
        keys.Add(new ObjectReferenceKeyframe
        {
            time = t - 1f / SampleFps,
            value = map["Cry" + dir + "_" + Frames.ToString("00")]
        });

        var clip = new AnimationClip();
        clip.name      = "Penguin_Cry_" + dir;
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
        Debug.Log(string.Format("[哭泣动画] {0}：{1} 帧 @{2}fps = {3:0.00}s",
            clip.name, Frames, SampleFps, t));
    }

    // ============================================================
    // ③ 接线状态机
    // ============================================================
    static void WireAnimator()
    {
        var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(CtrlPath);
        if (ac == null) { Debug.LogError("[哭泣动画] 找不到 " + CtrlPath); return; }
        var sm = ac.layers[0].stateMachine;

        // 幂等：先删旧状态（连带删掉指向它的转换）
        foreach (string dir in new[] { "Right", "Left" })
        {
            var old = FindState(sm, "Cry_" + dir);
            if (old != null) sm.RemoveState(old);
        }

        var cry = new Dictionary<string, AnimatorState>();
        float y = -680f;
        foreach (string dir in new[] { "Right", "Left" })
        {
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(AnimDir + "/Penguin_Cry_" + dir + ".anim");
            if (clip == null) { Debug.LogError("[哭泣动画] 缺 Clip Penguin_Cry_" + dir); continue; }
            var st = sm.AddState("Cry_" + dir, new Vector3(300f, dir == "Right" ? y : y - 260f, 0f));
            st.motion = clip;
            st.speed  = 1f;
            cry["Cry_" + dir] = st;
        }
        if (cry.Count < 2) return;

        // 补齐互转：① 除 Death / Cry 外的所有状态 → Cry；② Cry → 所有其它状态（含 Death）
        var all = new List<AnimatorState>();
        foreach (var cs in sm.states) if (cs.state != null) all.Add(cs.state);

        int added = 0;
        foreach (var src in all)
        {
            if (src.name.StartsWith("Death_") || src.name.StartsWith("Cry_")) continue;
            added += AddTransition(src, cry["Cry_Right"], "Right");
            added += AddTransition(src, cry["Cry_Left"], "Left");
        }
        foreach (var cryState in cry.Values)
            foreach (var dst in all)
                if (dst != cryState) added += AddTransition(cryState, dst, null);

        EditorUtility.SetDirty(ac);
        Debug.Log("[哭泣动画] 状态机接线完成：2 个状态 + " + added + " 条转换（Action=" + CryActionValue + "）");
    }

    /// <summary>按转换条件补一条 from→to（已存在则跳过）。dir 为 null 时按目标状态的 (Action,Dir) 推断。</summary>
    static int AddTransition(AnimatorState from, AnimatorState to, string dir)
    {
        foreach (var t in from.transitions)
            if (t.destinationState == to) return 0;

        var tr = from.AddTransition(to);
        tr.hasExitTime         = false;
        tr.hasFixedDuration    = true;
        tr.duration            = 0.06f;
        tr.canTransitionToSelf = false;

        int action = ActionValueOf(to.name);
        int d = dir != null ? (dir == "Right" ? 1 : -1) : DirOf(to.name);
        tr.AddCondition(AnimatorConditionMode.Equals, action, "Action");
        tr.AddCondition(AnimatorConditionMode.Equals, d, "Dir");
        return 1;
    }

    static int ActionValueOf(string stateName)
    {
        if (stateName.StartsWith("Idle1_")) return 0;
        if (stateName.StartsWith("Idle2_")) return 1;
        if (stateName.StartsWith("Walk_"))  return 2;
        if (stateName.StartsWith("Kick_"))  return 3;
        if (stateName.StartsWith("Run_"))   return 4;
        if (stateName.StartsWith("Roar_"))  return 5;
        if (stateName.StartsWith("Hypno_")) return 6;
        if (stateName.StartsWith("Death_")) return 7;
        if (stateName.StartsWith("Cry_"))   return CryActionValue;
        return -1;
    }

    static int DirOf(string stateName)
    {
        return stateName.EndsWith("_Left") ? -1 : 1;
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
    [MenuItem("Tools/臭企鹅/4 - 检查哭泣动画", false, 21)]
    public static void Verify()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("=== 切片 ===");
        foreach (string dir in new[] { "Right", "Left" })
        {
            int n = 0;
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(ArtDir + "/Cry" + dir + ".png"))
                if (o is Sprite) n++;
            sb.AppendLine("  Cry" + dir + " : " + n + " 帧");
        }

        sb.AppendLine("=== Clip ===");
        foreach (string dir in new[] { "Right", "Left" })
        {
            var c = AssetDatabase.LoadAssetAtPath<AnimationClip>(AnimDir + "/Penguin_Cry_" + dir + ".anim");
            sb.AppendLine("  Penguin_Cry_" + dir + " : " + (c == null ? "缺失" : c.length.ToString("0.000") + "s"));
        }

        var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(CtrlPath);
        if (ac != null)
        {
            var sm = ac.layers[0].stateMachine;
            sb.AppendLine("=== 状态（共 " + sm.states.Length + "）===");
            foreach (string dir in new[] { "Right", "Left" })
            {
                var st = FindState(sm, "Cry_" + dir);
                sb.AppendLine("  Cry_" + dir + " : " + (st == null ? "缺失" : "motion=" + st.motion.name + " 出边=" + st.transitions.Length + " 入边=" + CountIncoming(sm, st)));
            }
        }
        Debug.Log("[哭泣动画] 检查结果\n" + sb);
    }

    static int CountIncoming(AnimatorStateMachine sm, AnimatorState target)
    {
        int n = 0;
        foreach (var cs in sm.states)
            foreach (var t in cs.state.transitions)
                if (t.destinationState == target) n++;
        return n;
    }
}
