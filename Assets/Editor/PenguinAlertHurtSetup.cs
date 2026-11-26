using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.U2D;
using UnityEditor.U2D.Sprites;
using UnityEngine;

/// <summary>
/// 臭企鹅「疑惑（Alert）」与「受击（Hurt）」两套动作装配（切片 + Clip + 状态机）——幂等可重跑。
///
/// 素材：
///   Enemy/臭企鹅/疑惑/企鹅疑惑.png   3072×3072  4×6=24 帧（朝右）
///   Enemy/臭企鹅/受击/企鹅受击.png   3072×2048  4×4=16 帧（朝右）
///   PenguinSpritePipeline/alert_hurt_build.py 已在纹理空间归一化到 Idle1 的体型，
///   并逐格镜像出左向表 → Assets/Art/Enemy/臭企鹅/{AlertRight,AlertLeft,HurtRight,HurtLeft}.png
///   （512 格、脚底 F=127、头内切圆 R≈52.9 / 53.5 ≈ Idle1 的 51.2）
///
/// 菜单：Tools/臭企鹅/5 - 导入疑惑与受击动作
///   ① 四张表按 4×6 / 4×4 / 512×512 / PPU 128 / pivot_y=0.498047 切片
///   ② 生成 Clip：
///        Penguin_Alert_Right/Left  24 帧 @15fps = 1.600s，单次
///        Penguin_Hurt_Right/Left   16 帧 @15fps = 1.067s，单次
///   ③ 往 PenguinNPC.controller 加 Alert_Right/Left、Hurt_Right/Left 四个状态，
///      并补齐与现有状态的互转（Action==9 / Action==10 + Dir 互斥；Death 不出边）
///
/// 语义说明：
///   Alert —— 「发现玩家愣一下」。原来 EnterLook() 直接播 Idle1，现在改播 Alert。
///   Hurt  —— 「挨打后仰」。普通受击与重击击退**共用这一套精灵图**，
///            两者的差别由 AI 侧的硬直时长 / 击退力度 / 播放速度体现（不额外占素材）。
///
/// 与 PenguinNPCSetup（Tools/部署臭企鹅NPC）的关系：
///   本脚本只碰这四张表 / 四个 Clip / 四个状态；
///   PenguinNPCSetup 的 Sheets 里也登记了它们，重跑主部署脚本时不会被当成"已废弃"清掉。
/// </summary>
public static class PenguinAlertHurtSetup
{
    const string ArtDir   = "Assets/Art/Enemy/臭企鹅";
    const string AnimDir  = "Assets/Animations";
    const string CtrlPath = "Assets/Animators/PenguinNPC.controller";

    const int Cell = 512;
    const float PPU = 128f;
    const float FeetPx = 127f;                     // alert_hurt_build.py 落位：脚底距格底 127px
    const float SampleFps = 15f;

    static float PivotY { get { return (FeetPx + PPU) / Cell; } }   // 0.49804688

    /// <summary>一套动作的定义：名字 / 网格 / 帧数 / Action 值。</summary>
    class ActDef
    {
        public string Name;      // "Alert"
        public int Cols, Rows;
        public int Frames;       // = Cols * Rows（本批两套都满帧，无空格）
        public int Action;       // PenguinNPC.ActionId
        public float Y;          // 状态机里的摆放位置
    }

    static readonly ActDef[] Acts =
    {
        new ActDef { Name = "Alert", Cols = 4, Rows = 6, Frames = 24, Action = 9,  Y = -980f },
        new ActDef { Name = "Hurt",  Cols = 4, Rows = 4, Frames = 16, Action = 10, Y = -1240f },
    };

    [MenuItem("Tools/臭企鹅/5 - 导入疑惑与受击动作", false, 5)]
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
        foreach (var a in Acts)
        {
            foreach (string dir in new[] { "Right", "Left" })
            {
                string path = ArtDir + "/" + a.Name + dir + ".png";
                if (!File.Exists(path)) { Debug.LogError("[疑惑受击] 缺文件 " + path); continue; }
                ApplyImport(path);
                SliceGrid(path, a);
            }
            Debug.Log("[疑惑受击] " + a.Name + " 切片完成：" + a.Frames + " 帧 × 2 向，pivot_y=" + PivotY.ToString("0.000000"));
        }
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
        ti.maxTextureSize      = 8192;                    // 表最大 2048×3072
        ti.SaveAndReimport();
    }

    static void SliceGrid(string path, ActDef a)
    {
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        var factory = new SpriteDataProviderFactories();
        factory.Init();
        var dp = factory.GetSpriteEditorDataProviderFromObject(ti);
        if (dp == null) { Debug.LogError("[疑惑受击] 取不到 SpriteEditorDataProvider：" + path); return; }
        dp.InitSpriteEditorDataProvider();

        string key = a.Name + (path.Contains("Left") ? "Left" : "Right");

        var rects = new SpriteRect[a.Frames];
        for (int i = 0; i < a.Frames; i++)
        {
            int r = i / a.Cols, c = i % a.Cols;
            rects[i] = new SpriteRect
            {
                name      = key + "_" + (i + 1).ToString("00"),
                spriteID  = GUID.Generate(),
                rect      = new Rect(c * Cell, (a.Rows - 1 - r) * Cell, Cell, Cell),  // 纹素原点左下
                // 必须用 Custom：alignment=Center 时 SpriteEditorDataProvider 会把 pivot 重置回 0.5，
                // 脚底会比 Idle1 高 1px，和 PPU 128 的碰撞盒底面对不齐
                alignment = SpriteAlignment.Custom,
                pivot     = new Vector2(0.5f, PivotY),
                border    = Vector4.zero,
            };
        }
        dp.SetSpriteRects(rects);

        var nameId = dp.GetDataProvider<ISpriteNameFileIdDataProvider>();
        if (nameId != null)
        {
            var pairs = new List<SpriteNameFileIdPair>(a.Frames);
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
        foreach (var a in Acts)
        {
            foreach (string dir in new[] { "Right", "Left" })
                BuildOneClip(a, dir);
        }
    }

    static void BuildOneClip(ActDef a, string dir)
    {
        string texPath = ArtDir + "/" + a.Name + dir + ".png";
        var map = new Dictionary<string, Sprite>();
        foreach (var o in AssetDatabase.LoadAllAssetsAtPath(texPath))
        {
            var sp = o as Sprite;
            if (sp != null) map[sp.name] = sp;
        }
        if (map.Count != a.Frames)
        {
            Debug.LogError("[疑惑受击] " + texPath + " 只有 " + map.Count + " 个 Sprite（应为 " + a.Frames + "）");
            return;
        }

        var keys = new List<ObjectReferenceKeyframe>();
        float t = 0f;
        for (int f = 1; f <= a.Frames; f++)
        {
            string nm = a.Name + dir + "_" + f.ToString("00");
            if (!map.ContainsKey(nm)) { Debug.LogError("[疑惑受击] 缺帧 " + nm); return; }
            keys.Add(new ObjectReferenceKeyframe { time = t, value = map[nm] });
            t += 1f / SampleFps;
        }
        // 收尾关键帧（提前一帧，抵消 Unity 建资产时的 +1 帧补齐）
        keys.Add(new ObjectReferenceKeyframe
        {
            time = t - 1f / SampleFps,
            value = map[a.Name + dir + "_" + a.Frames.ToString("00")]
        });

        var clip = new AnimationClip();
        clip.name      = "Penguin_" + a.Name + "_" + dir;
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
        Debug.Log(string.Format("[疑惑受击] {0}：{1} 帧 @{2}fps = {3:0.00}s",
            clip.name, a.Frames, SampleFps, t));
    }

    // ============================================================
    // ③ 接线状态机
    // ============================================================
    static void WireAnimator()
    {
        var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(CtrlPath);
        if (ac == null) { Debug.LogError("[疑惑受击] 找不到 " + CtrlPath); return; }
        var sm = ac.layers[0].stateMachine;

        // 幂等：先删旧状态（连带删掉指向它的转换）
        foreach (var a in Acts)
            foreach (string dir in new[] { "Right", "Left" })
            {
                var old = FindState(sm, a.Name + "_" + dir);
                if (old != null) sm.RemoveState(old);
            }

        var added = new Dictionary<string, AnimatorState>();
        foreach (var a in Acts)
        {
            float y = a.Y;
            foreach (string dir in new[] { "Right", "Left" })
            {
                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(AnimDir + "/Penguin_" + a.Name + "_" + dir + ".anim");
                if (clip == null) { Debug.LogError("[疑惑受击] 缺 Clip Penguin_" + a.Name + "_" + dir); continue; }
                var st = sm.AddState(a.Name + "_" + dir, new Vector3(620f, dir == "Right" ? y : y - 260f, 0f));
                st.motion = clip;
                st.speed  = 1f;
                added[a.Name + "_" + dir] = st;
            }
        }
        if (added.Count < Acts.Length * 2) return;

        var all = new List<AnimatorState>();
        foreach (var cs in sm.states) if (cs.state != null) all.Add(cs.state);

        // to = 每组两向；from = 除 Death 与自身组以外的所有状态
        int n = 0;
        foreach (var a in Acts)
        {
            var toR = added[a.Name + "_Right"];
            var toL = added[a.Name + "_Left"];

            foreach (var src in all)
            {
                if (src.name.StartsWith("Death_")) continue;
                if (src.name.StartsWith(a.Name + "_")) continue;   // 同组内部不走（左右由 Dir 参数切换）
                n += AddTransition(src, toR, a.Action, 1);
                n += AddTransition(src, toL, a.Action, -1);
            }
            // 出边：Alert/Hurt → 所有其它状态（含 Death）
            foreach (var self in new[] { toR, toL })
                foreach (var dst in all)
                {
                    if (dst == self) continue;
                    if (dst.name.StartsWith(a.Name + "_")) continue;
                    n += AddTransition(self, dst, ActionValueOf(dst.name), DirOf(dst.name));
                }
        }

        // 两套动作之间的互转：Hurt → Alert、Alert → Hurt
        n += AddTransition(added["Alert_Right"], added["Hurt_Right"], 10, 1);
        n += AddTransition(added["Alert_Right"], added["Hurt_Left"],  10, -1);
        n += AddTransition(added["Alert_Left"],  added["Hurt_Right"], 10, 1);
        n += AddTransition(added["Alert_Left"],  added["Hurt_Left"],  10, -1);
        n += AddTransition(added["Hurt_Right"],  added["Alert_Right"], 9, 1);
        n += AddTransition(added["Hurt_Right"],  added["Alert_Left"],  9, -1);
        n += AddTransition(added["Hurt_Left"],   added["Alert_Right"], 9, 1);
        n += AddTransition(added["Hurt_Left"],   added["Alert_Left"],  9, -1);

        EditorUtility.SetDirty(ac);
        Debug.Log("[疑惑受击] 状态机接线完成：4 个状态 + " + n + " 条转换（Alert=9, Hurt=10）");
    }

    static int AddTransition(AnimatorState from, AnimatorState to, int action, int dir)
    {
        foreach (var t in from.transitions)
            if (t.destinationState == to) return 0;

        var tr = from.AddTransition(to);
        tr.hasExitTime         = false;
        tr.hasFixedDuration    = true;
        tr.duration            = 0.06f;
        tr.canTransitionToSelf = false;
        tr.AddCondition(AnimatorConditionMode.Equals, action, "Action");
        tr.AddCondition(AnimatorConditionMode.Equals, dir, "Dir");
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
        if (stateName.StartsWith("Cry_"))   return 8;
        if (stateName.StartsWith("Alert_")) return 9;
        if (stateName.StartsWith("Hurt_"))  return 10;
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
    [MenuItem("Tools/臭企鹅/6 - 检查疑惑与受击动作", false, 23)]
    public static void Verify()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("=== 切片 ===");
        foreach (var a in Acts)
            foreach (string dir in new[] { "Right", "Left" })
            {
                int n = 0;
                foreach (var o in AssetDatabase.LoadAllAssetsAtPath(ArtDir + "/" + a.Name + dir + ".png"))
                    if (o is Sprite) n++;
                sb.AppendLine("  " + a.Name + dir + " : " + n + " 帧（应为 " + a.Frames + "）");
            }

        sb.AppendLine("=== Clip ===");
        foreach (var a in Acts)
            foreach (string dir in new[] { "Right", "Left" })
            {
                var c = AssetDatabase.LoadAssetAtPath<AnimationClip>(AnimDir + "/Penguin_" + a.Name + "_" + dir + ".anim");
                sb.AppendLine("  Penguin_" + a.Name + "_" + dir + " : " +
                              (c == null ? "缺失" : c.length.ToString("0.000") + "s"));
            }

        var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(CtrlPath);
        if (ac != null)
        {
            var sm = ac.layers[0].stateMachine;
            sb.AppendLine("=== 状态（共 " + sm.states.Length + "）===");
            foreach (var a in Acts)
                foreach (string dir in new[] { "Right", "Left" })
                {
                    var st = FindState(sm, a.Name + "_" + dir);
                    sb.AppendLine("  " + a.Name + "_" + dir + " : " + (st == null ? "缺失" :
                        "motion=" + st.motion.name + " 出边=" + st.transitions.Length + " 入边=" + CountIncoming(sm, st)));
                }
        }
        Debug.Log("[疑惑受击] 检查结果\n" + sb);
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
