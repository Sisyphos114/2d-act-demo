using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.U2D;
using UnityEditor.U2D.Sprites;
using UnityEngine;

/// <summary>
/// 轻攻击三段（上挑 L1 / 下劈 L2 / 横斩 L3）素材与动画装配工具。
/// 策划依据：Docs/轻攻击三段连击策划参考.md
///
/// 菜单：
///   Tools/轻攻击/1 - 导入并切片      —— 6 张表（左右各 3）按 5×8 网格切 40 帧，PPU 107
///   Tools/轻攻击/2 - 生成动画 Clip   —— 按帧映射表以 60fps 摆关键帧，生成 6 个 Clip
///   Tools/轻攻击/3 - 接线 Animator   —— Hero.controller 加参数 / 状态 / 转换（可重复执行）
///   Tools/轻攻击/4 - 一键执行        —— 1 → 2 → 3
///   Tools/轻攻击/5 - 检查结果        —— 打印切片帧数、Clip 时长、状态与转换清单
/// </summary>
public static class LightAttackSetup
{
    public const string ArtDir     = "Assets/Art/Hero/lightattack";
    public const string AnimDir    = "Assets/Animations";
    public const string CtrlPath   = "Assets/Animators/Hero.controller";

    public const int Cols = 5, Rows = 8, Frames = 40;
    public const int CellW = 768, CellH = 512;
    // 校准：新表角色 206px / 脚线 365（格高 512），现有 Hero 系列角色 245px / PPU 128
    // → PPU 107 时角色高 1.93u、脚线 1.02u，与 idle（1.92u / 1.01u）对齐，见文档第 1.3 节
    public const float PPU = 107f;
    public const float Tick = 1f / 60f;

    // ---------------- 帧映射表（源帧号 1-based）----------------
    // 前摇 / 后摇：每源帧 2 逻辑帧；判定：每源帧 1 逻辑帧
    static readonly int[] L1_Pre  = { 1, 4, 5, 6, 7, 8 };
    static readonly int[] L1_Act  = { 18, 19, 20, 21 };
    static readonly int[] L1_Post = { 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 36, 37, 38, 39, 40 };

    static readonly int[] L2_Pre  = { 6, 7, 8, 9, 10, 11, 12, 13 };
    static readonly int[] L2_Act  = { 18, 19, 20, 21, 22 };
    static readonly int[] L2_Post = { 23, 24, 25, 26, 27, 28, 32, 33, 34, 35, 36, 37, 38, 39, 40 };

    static readonly int[] L3_Pre  = { 1, 8, 9, 10, 11 };
    static readonly int[] L3_Act  = { 12, 13, 14, 15, 16, 17 };
    static readonly int[] L3_Post = { 18, 20, 22, 24, 26, 28, 30, 31, 32, 33, 34, 35, 36 };

    class SheetDef
    {
        public string baseName;   // LightUppercut / LightOverhead / LightHorizontal
        public string key;        // 切片名前缀
        public int[] pre, act, post;
        public int step;          // 1/2/3
    }

    static readonly SheetDef[] Sheets =
    {
        new SheetDef { baseName = "LightUppercut",   key = "LightUppercut",   step = 1, pre = L1_Pre, act = L1_Act, post = L1_Post },
        new SheetDef { baseName = "LightOverhead",   key = "LightOverhead",   step = 2, pre = L2_Pre, act = L2_Act, post = L2_Post },
        new SheetDef { baseName = "LightHorizontal", key = "LightHorizontal", step = 3, pre = L3_Pre, act = L3_Act, post = L3_Post },
    };

    static readonly string[] Dirs = { "Right", "Left" };

    // ============================================================
    // 1. 导入并切片
    // ============================================================
    [MenuItem("Tools/轻攻击/1 - 导入并切片", false, 10)]
    public static void ImportAndSlice()
    {
        int ok = 0;
        foreach (var s in Sheets)
            foreach (var d in Dirs)
            {
                string path = ArtDir + "/" + s.baseName + d + ".png";
                if (!File.Exists(path))
                {
                    Debug.LogError("[轻攻击] 找不到文件：" + path);
                    continue;
                }
                if (ApplyImportSettings(path) && SliceGrid(path, s.key))
                    ok++;
            }
        AssetDatabase.Refresh();
        Debug.Log("[轻攻击] 切片完成：" + ok + " / 6 张表（PPU=" + PPU + "，格 " + CellW + "×" + CellH + "，5×8=40 帧）");
    }

    static bool ApplyImportSettings(string path)
    {
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti == null) { Debug.LogError("[轻攻击] 不是 TextureImporter：" + path); return false; }

        ti.textureType         = TextureImporterType.Sprite;
        ti.spriteImportMode    = SpriteImportMode.Multiple;
        ti.spritePixelsPerUnit = PPU;
        ti.filterMode          = FilterMode.Point;
        ti.textureCompression  = TextureImporterCompression.Uncompressed;
        ti.mipmapEnabled       = false;
        ti.alphaIsTransparency = true;
        ti.wrapMode            = TextureWrapMode.Clamp;
        ti.maxTextureSize      = 8192;   // 表宽 3840，默认 2048 会压碎
        ti.sRGBTexture         = true;
        ti.SaveAndReimport();
        return true;
    }

    static bool SliceGrid(string path, string key)
    {
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        var factory = new SpriteDataProviderFactories();
        factory.Init();
        var dp = factory.GetSpriteEditorDataProviderFromObject(ti);
        if (dp == null) { Debug.LogError("[轻攻击] 取不到 SpriteEditorDataProvider：" + path); return false; }
        dp.InitSpriteEditorDataProvider();

        var rects = new SpriteRect[Frames];
        for (int i = 0; i < Frames; i++)
        {
            int r = i / Cols, c = i % Cols;              // 行优先：第 1 行是源表最上面一行
            rects[i] = new SpriteRect
            {
                name      = key + "_" + (i + 1).ToString("00"),
                spriteID  = GUID.Generate(),
                rect      = new Rect(c * CellW, (Rows - 1 - r) * CellH, CellW, CellH), // 纹素坐标，原点左下
                alignment = SpriteAlignment.Center,
                pivot     = new Vector2(0.5f, 0.5f),
                border    = Vector4.zero,
            };
        }
        dp.SetSpriteRects(rects);

        var nameIdProvider = dp.GetDataProvider<ISpriteNameFileIdDataProvider>();
        if (nameIdProvider != null)
        {
            var pairs = new List<SpriteNameFileIdPair>(Frames);
            foreach (var r in rects) pairs.Add(new SpriteNameFileIdPair(r.name, r.spriteID));
            nameIdProvider.SetNameFileIdPairs(pairs);
        }
        dp.Apply();
        ti.SaveAndReimport();
        return true;
    }

    // ============================================================
    // 2. 生成 Clip
    // ============================================================
    [MenuItem("Tools/轻攻击/2 - 生成动画 Clip", false, 11)]
    public static void BuildClips()
    {
        if (!AssetDatabase.IsValidFolder(AnimDir)) AssetDatabase.CreateFolder("Assets", "Animations");
        int ok = 0;
        foreach (var s in Sheets)
            foreach (var d in Dirs)
            {
                if (BuildOneClip(s, d)) ok++;
            }
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[轻攻击] Clip 生成完成：" + ok + " / 6");
    }

    static bool BuildOneClip(SheetDef s, string dir)
    {
        string texPath = ArtDir + "/" + s.baseName + dir + ".png";
        var map = new Dictionary<string, Sprite>();
        foreach (var o in AssetDatabase.LoadAllAssetsAtPath(texPath))
        {
            var sp = o as Sprite;
            if (sp != null) map[sp.name] = sp;
        }
        if (map.Count != Frames)
        {
            Debug.LogError("[轻攻击] " + texPath + " 只有 " + map.Count + " 个 Sprite（应为 " + Frames + "），先跑步骤 1");
            return false;
        }

        // 组装 (源帧, 持续逻辑帧)
        var seq = new List<KeyValuePair<int, int>>();
        foreach (int f in s.pre)  seq.Add(new KeyValuePair<int, int>(f, 2));
        foreach (int f in s.act)  seq.Add(new KeyValuePair<int, int>(f, 1));
        foreach (int f in s.post) seq.Add(new KeyValuePair<int, int>(f, 2));

        var keys = new List<ObjectReferenceKeyframe>(seq.Count + 1);
        float t = 0f;
        for (int i = 0; i < seq.Count; i++)
        {
            string nm = s.key + "_" + seq[i].Key.ToString("00");
            if (!map.ContainsKey(nm))
            {
                Debug.LogError("[轻攻击] 缺帧 " + nm + "（" + texPath + "）");
                return false;
            }
            keys.Add(new ObjectReferenceKeyframe { time = t, value = map[nm] });
            t += seq[i].Value * Tick;
        }
        // 末尾补一个「收尾关键帧」把最后一帧的停留时间撑满。
        // 注意 Unity 建 Clip 时会把 stopTime 自动补到「末关键帧 + 1 帧」（+16.7ms），
        // 所以这里故意提前 1 帧，最终时长才等于设计的逻辑帧数（实测见 Verify 输出）
        keys.Add(new ObjectReferenceKeyframe { time = t - Tick, value = map[s.key + "_" + seq[seq.Count - 1].Key.ToString("00")] });

        var clip = new AnimationClip();
        clip.name      = "LightAttack" + s.step + "_" + dir;
        clip.frameRate = 60f;
        clip.legacy    = false;

        var binding = new EditorCurveBinding
        {
            path         = "",
            type         = typeof(SpriteRenderer),
            propertyName = "m_Sprite",
        };
        AnimationUtility.SetObjectReferenceCurve(clip, binding, keys.ToArray());

        // 非循环 + 精确收尾（Unity 建资产时会把 stopTime 补到「末关键帧 + 1 帧」，这里压回设计值，
        // 否则 exit time 会比脚本里的 Total 晚一帧，收招多停 16ms）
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

        string outPath = AnimDir + "/LightAttack" + s.step + "_" + dir + ".anim";
        AssetDatabase.DeleteAsset(outPath);
        AssetDatabase.CreateAsset(clip, outPath);

        Debug.Log(string.Format("[轻攻击] {0}：{1} 源帧 / {2} 逻辑帧 = {3:0.000}s（前摇 {4:0.000}s 判定 {5:0.000}s 后摇 {6:0.000}s）",
            clip.name, seq.Count, Mathf.RoundToInt(t / Tick), t,
            s.pre.Length * 2 * Tick, s.act.Length * Tick, s.post.Length * 2 * Tick));
        return true;
    }

    // ============================================================
    // 3. 接线 Animator
    // ============================================================
    static readonly string[] StepStates = { "Light1", "Light2", "Light3" };

    [MenuItem("Tools/轻攻击/3 - 接线 Animator", false, 12)]
    public static void WireAnimator()
    {
        var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(CtrlPath);
        if (ac == null) { Debug.LogError("[轻攻击] 找不到 " + CtrlPath); return; }

        // ---- 参数 ----
        for (int i = 1; i <= 3; i++) EnsureTrigger(ac, "TriggerLight" + i);

        var sm = ac.layers[0].stateMachine;

        // ---- 清理旧状态（保证可重复执行）----
        for (int i = 1; i <= 3; i++)
            foreach (var d in Dirs)
            {
                var old = FindState(sm, StepStates[i - 1] + "_" + d);
                if (old != null) sm.RemoveState(old);
            }
        // 清掉指向已删状态的 AnyState 残留
        for (int k = sm.anyStateTransitions.Length - 1; k >= 0; k--)
            if (sm.anyStateTransitions[k].destinationState == null)
                sm.RemoveAnyStateTransition(sm.anyStateTransitions[k]);

        // ---- 目标状态引用 ----
        var idle = new Dictionary<string, AnimatorState>();
        var walk = new Dictionary<string, AnimatorState>();
        var run  = new Dictionary<string, AnimatorState>();
        foreach (var d in Dirs)
        {
            idle[d] = FindState(sm, "Idle_" + d);
            walk[d] = FindState(sm, "Walk_" + d);
            run[d]  = FindState(sm, "Run_" + d);
            if (idle[d] == null) Debug.LogError("[轻攻击] 状态机里没有 Idle_" + d);
        }

        // ---- 建状态 ----
        var light = new Dictionary<string, AnimatorState>();   // "Light1_Right" -> state
        for (int i = 1; i <= 3; i++)
            foreach (var d in Dirs)
            {
                string stName = StepStates[i - 1] + "_" + d;
                var clipPath = AnimDir + "/LightAttack" + i + "_" + d + ".anim";
                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
                if (clip == null) { Debug.LogError("[轻攻击] 缺 Clip " + clipPath + "，先跑步骤 2"); continue; }

                var st = sm.AddState(stName, new Vector3(900f + i * 210f, d == "Right" ? 60f : -60f, 0f));
                st.motion = clip;
                st.speed  = 1f;
                light[stName] = st;
            }

        // ---- AnyState → Light1（只允许从空闲/移动类状态起手，其余由脚本把关）----
        foreach (var d in Dirs)
        {
            if (!light.ContainsKey("Light1_" + d)) continue;
            var t = sm.AddAnyStateTransition(light["Light1_" + d]);
            SetupTransition(t, 0.03f);
            t.AddCondition(AnimatorConditionMode.If,    0, "TriggerLight1");
            t.AddCondition(AnimatorConditionMode.Equals, d == "Right" ? 1f : -1f, "Dir");
            t.AddCondition(AnimatorConditionMode.IfNot, 0, "IsDead");
        }

        // ---- 状态内转换 ----
        for (int i = 1; i <= 3; i++)
            foreach (var d in Dirs)
            {
                string cur = StepStates[i - 1] + "_" + d;
                if (!light.ContainsKey(cur)) continue;
                var st = light[cur];

                // ① 接下一段（左右两种朝向都给，靠 Dir 分流）
                if (i < 3)
                    foreach (var nd in Dirs)
                    {
                        string nxt = StepStates[i] + "_" + nd;
                        if (!light.ContainsKey(nxt)) continue;
                        var t = st.AddTransition(light[nxt]);
                        SetupTransition(t, 0.03f);
                        t.AddCondition(AnimatorConditionMode.If,    0, "TriggerLight" + (i + 1));
                        t.AddCondition(AnimatorConditionMode.Equals, nd == "Right" ? 1f : -1f, "Dir");
                    }

                // ② 播完回 Idle（与现有 Slash/LightAttack 同款写法）
                foreach (var nd in Dirs)
                {
                    if (idle[nd] == null) continue;
                    var t = st.AddTransition(idle[nd]);
                    SetupTransition(t, 0f);
                    t.hasExitTime = true;
                    t.exitTime    = 1f;
                    t.AddCondition(AnimatorConditionMode.Equals, nd == "Right" ? 1f : -1f, "Dir");
                }

                // ③ 移动打断（同现有动作状态）
                if (run[d] != null)
                {
                    var t = st.AddTransition(run[d]);
                    SetupTransition(t, 0.06f);
                    t.AddCondition(AnimatorConditionMode.If,    0, "IsWalk");
                    t.AddCondition(AnimatorConditionMode.If,    0, "IsRun");
                    t.AddCondition(AnimatorConditionMode.Equals, d == "Right" ? 1f : -1f, "Dir");
                }
                if (walk[d] != null)
                {
                    var t = st.AddTransition(walk[d]);
                    SetupTransition(t, 0.06f);
                    t.AddCondition(AnimatorConditionMode.If,     0, "IsWalk");
                    t.AddCondition(AnimatorConditionMode.IfNot,  0, "IsRun");
                    t.AddCondition(AnimatorConditionMode.Equals, d == "Right" ? 1f : -1f, "Dir");
                }
            }

        EditorUtility.SetDirty(ac);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[轻攻击] Animator 接线完成：3 参数 + 6 状态（Light1/2/3 × Right/Left）");
    }

    static void SetupTransition(AnimatorStateTransition t, float dur)
    {
        t.hasExitTime        = false;
        t.exitTime           = 0f;
        t.duration           = dur;
        t.hasFixedDuration   = true;
        t.canTransitionToSelf = false;
        t.interruptionSource = TransitionInterruptionSource.None;
    }

    static void EnsureTrigger(AnimatorController ac, string name)
    {
        foreach (var p in ac.parameters) if (p.name == name) return;
        ac.AddParameter(name, AnimatorControllerParameterType.Trigger);
    }

    static AnimatorState FindState(AnimatorStateMachine sm, string name)
    {
        foreach (var cs in sm.states)
            if (cs.state != null && cs.state.name == name) return cs.state;
        return null;
    }

    // ============================================================
    // 4 / 5
    // ============================================================
    [MenuItem("Tools/轻攻击/4 - 一键执行", false, 1)]
    public static void RunAll()
    {
        ImportAndSlice();
        BuildClips();
        WireAnimator();
        Verify();
    }

    [MenuItem("Tools/轻攻击/5 - 检查结果", false, 20)]
    public static void Verify()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("=== 切片 ===");
        foreach (var s in Sheets)
            foreach (var d in Dirs)
            {
                string p = ArtDir + "/" + s.baseName + d + ".png";
                int n = 0;
                foreach (var o in AssetDatabase.LoadAllAssetsAtPath(p)) if (o is Sprite) n++;
                sb.AppendLine("  " + s.baseName + d + " : " + n + " 帧");
            }

        sb.AppendLine("=== Clip ===");
        foreach (var s in Sheets)
            foreach (var d in Dirs)
            {
                var c = AssetDatabase.LoadAssetAtPath<AnimationClip>(AnimDir + "/LightAttack" + s.step + "_" + d + ".anim");
                sb.AppendLine("  LightAttack" + s.step + "_" + d + " : " + (c == null ? "缺失" : c.length.ToString("0.000") + "s"));
            }

        var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(CtrlPath);
        if (ac != null)
        {
            sb.AppendLine("=== 参数 ===");
            foreach (var p in ac.parameters) sb.AppendLine("  " + p.name + " : " + p.type);
            sb.AppendLine("=== 轻攻击状态 ===");
            var sm = ac.layers[0].stateMachine;
            for (int i = 1; i <= 3; i++)
                foreach (var d in Dirs)
                {
                    var st = FindState(sm, StepStates[i - 1] + "_" + d);
                    if (st == null) { sb.AppendLine("  缺失：" + StepStates[i - 1] + "_" + d); continue; }
                    sb.AppendLine("  " + st.name + " motion=" + (st.motion == null ? "NULL" : st.motion.name) + " 出边=" + st.transitions.Length);
                }
            sb.AppendLine("=== AnyState 总数 ===");
            sb.AppendLine("  " + sm.anyStateTransitions.Length);
        }
        Debug.Log("[轻攻击] 检查结果\n" + sb.ToString());
    }
}
