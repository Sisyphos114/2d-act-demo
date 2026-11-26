using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// 空中斩（M 档 AirSlash / D 档 AirSlash2）素材与 Animator 装配工具。
///
/// 设计：不重画任何精灵图、不烧出片额度，直接复用已有轻攻击表里切好的 40 帧，
/// 按更短的时间轴重排成专用 Clip —— 空中动作要利落，不能把地面 L2/L3 的后摇搬到天上。
///
///   AirSlash （L2 下劈表）  前摇 5×2=10f / 判定 5×1=5f / 后摇 10×2=20f = 35f = 0.583s
///   AirSlash2（L3 横斩表）  前摇 4×2= 8f / 判定 5×1=5f / 后摇  9×2=18f = 31f = 0.517s
///   与 LightAttackCombo.airSlash / airSlash2 的 Total 一一对齐。
///
/// 关键：**增量接线**。不调用 LightAttackSetup.WireAnimator()（它会删掉重建
/// Light1/2/3 六个状态，可能把后来手工加的转换一起清掉）。本脚本只增删自己
/// 的两个 Trigger / 四个状态，可反复执行。
///
/// 出口按 IsJump（PlayerController 每帧写 !IsGrounded）分流：
///   还在空中 → Fall_*，落地了 → Idle_*，避免「天上站着播待机」那一帧。
///
/// 菜单：Tools/轻攻击/6 - 生成并接线空中斩（含二连斩）
/// </summary>
public static class AirSlashSetup
{
    public const string ArtDir  = LightAttackSetup.ArtDir;
    public const string AnimDir = LightAttackSetup.AnimDir;
    public const string CtrlPath = LightAttackSetup.CtrlPath;

    public const float Tick = LightAttackSetup.Tick;
    public const string TriggerName  = "TriggerAirSlash";
    public const string Trigger2Name = "TriggerAirSlash2";
    public const string StatePrefix  = "AirSlash_";
    public const string State2Prefix = "AirSlash2_";

    static readonly string[] Dirs = { "Right", "Left" };

    class ClipDef
    {
        public string prefix;      // 状态 / Clip 名前缀
        public string trigger;     // AnyState 起手 Trigger
        public string sheet;       // 精灵表基名
        public string key;         // 切片名前缀
        public int[] pre, act, post;
        public float y;            // 状态机布局坐标
    }

    static readonly ClipDef[] Defs =
    {
        new ClipDef {
            prefix = StatePrefix, trigger = TriggerName,
            sheet = "LightOverhead", key = "LightOverhead", y = 180f,
            pre  = new [] { 8, 9, 10, 11, 12 },
            act  = new [] { 18, 19, 20, 21, 22 },
            post = new [] { 23, 24, 25, 26, 27, 28, 32, 33, 34, 35 },
        },
        new ClipDef {
            prefix = State2Prefix, trigger = Trigger2Name,
            sheet = "LightHorizontal", key = "LightHorizontal", y = 420f,
            pre  = new [] { 1, 8, 9, 10 },
            act  = new [] { 12, 13, 14, 15, 16 },
            post = new [] { 17, 18, 20, 22, 24, 26, 28, 30, 32 },
        },
    };

    // ============================================================
    // Clip 生成
    // ============================================================
    [MenuItem("Tools/轻攻击/6a - 生成空中斩 Clip", false, 30)]
    public static void BuildClips()
    {
        int ok = 0;
        foreach (var d in Dirs)
            foreach (var def in Defs)
                if (BuildOne(d, def)) ok++;
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[空中斩] Clip 生成完成：" + ok + " / 4");
    }

    static bool BuildOne(string dir, ClipDef def)
    {
        string texPath = ArtDir + "/" + def.sheet + dir + ".png";
        var map = new Dictionary<string, Sprite>();
        foreach (var o in AssetDatabase.LoadAllAssetsAtPath(texPath))
        {
            var sp = o as Sprite;
            if (sp != null) map[sp.name] = sp;
        }
        if (map.Count != LightAttackSetup.Frames)
        {
            Debug.LogError("[空中斩] " + texPath + " 只有 " + map.Count + " 个 Sprite（应为 40），先跑 Tools/轻攻击/1");
            return false;
        }

        var seq = new List<KeyValuePair<int, int>>();
        foreach (int f in def.pre)  seq.Add(new KeyValuePair<int, int>(f, 2));
        foreach (int f in def.act)  seq.Add(new KeyValuePair<int, int>(f, 1));
        foreach (int f in def.post) seq.Add(new KeyValuePair<int, int>(f, 2));

        var keys = new List<ObjectReferenceKeyframe>(seq.Count + 1);
        float t = 0f;
        foreach (var kv in seq)
        {
            string nm = def.key + "_" + kv.Key.ToString("00");
            if (!map.ContainsKey(nm)) { Debug.LogError("[空中斩] 缺帧 " + nm); return false; }
            keys.Add(new ObjectReferenceKeyframe { time = t, value = map[nm] });
            t += kv.Value * Tick;
        }
        // 末关键帧把最后一帧的停留时间撑满（Unity 建资产时会自动 +1 帧，这里提前一帧抵消）
        keys.Add(new ObjectReferenceKeyframe
        {
            time = t - Tick,
            value = map[def.key + "_" + seq[seq.Count - 1].Key.ToString("00")]
        });

        var clip = new AnimationClip();
        clip.name = def.prefix + dir;
        clip.frameRate = 60f;
        clip.legacy = false;

        var binding = new EditorCurveBinding
        {
            path = "",
            type = typeof(SpriteRenderer),
            propertyName = "m_Sprite",
        };
        AnimationUtility.SetObjectReferenceCurve(clip, binding, keys.ToArray());

        var so = new SerializedObject(clip);
        var settings = so.FindProperty("m_AnimationClipSettings");
        if (settings != null)
        {
            var loop = settings.FindPropertyRelative("m_LoopTime");
            if (loop != null) loop.boolValue = false;
            var stop = settings.FindPropertyRelative("m_StopTime");
            if (stop != null) stop.floatValue = t;
        }
        so.ApplyModifiedProperties();

        string outPath = AnimDir + "/" + clip.name + ".anim";
        AssetDatabase.DeleteAsset(outPath);
        AssetDatabase.CreateAsset(clip, outPath);
        Debug.Log(string.Format("[空中斩] {0}：{1} 源帧 / {2} 逻辑帧 = {3:0.000}s",
            clip.name, seq.Count, Mathf.RoundToInt(t / Tick), t));
        return true;
    }

    // ============================================================
    // Animator 增量接线
    // ============================================================
    [MenuItem("Tools/轻攻击/6b - 接线空中斩 Animator", false, 31)]
    public static void Wire()
    {
        var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(CtrlPath);
        if (ac == null) { Debug.LogError("[空中斩] 找不到 " + CtrlPath); return; }

        EnsureTrigger(ac, TriggerName);
        EnsureTrigger(ac, Trigger2Name);
        var sm = ac.layers[0].stateMachine;

        // 幂等：只删自己的四个状态，并清掉指向它们的 AnyState 残留
        foreach (var def in Defs)
            foreach (var d in Dirs)
            {
                var old = FindState(sm, def.prefix + d);
                if (old != null) sm.RemoveState(old);
            }
        for (int k = sm.anyStateTransitions.Length - 1; k >= 0; k--)
            if (sm.anyStateTransitions[k].destinationState == null)
                sm.RemoveAnyStateTransition(sm.anyStateTransitions[k]);
        // 清掉其它状态里指向已删状态的残留转换
        foreach (var cs in sm.states)
        {
            if (cs.state == null) continue;
            for (int k = cs.state.transitions.Length - 1; k >= 0; k--)
                if (cs.state.transitions[k].destinationState == null)
                    cs.state.RemoveTransition(cs.state.transitions[k]);
        }

        var idle = new Dictionary<string, AnimatorState>();
        var fall = new Dictionary<string, AnimatorState>();
        foreach (var d in Dirs)
        {
            idle[d] = FindState(sm, "Idle_" + d);
            fall[d] = FindState(sm, "Fall_" + d);
            if (idle[d] == null) Debug.LogError("[空中斩] 状态机里没有 Idle_" + d);
            if (fall[d] == null) Debug.LogWarning("[空中斩] 状态机里没有 Fall_" + d + "，出口只回 Idle");
        }

        var built = new List<AnimatorState>();
        foreach (var def in Defs)
        {
            foreach (var d in Dirs)
            {
                string name = def.prefix + d;
                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(AnimDir + "/" + name + ".anim");
                if (clip == null) { Debug.LogError("[空中斩] 缺 Clip " + name + ".anim，先跑 6a"); continue; }

                var st = sm.AddState(name, new Vector3(1560f + (def.prefix == State2Prefix ? 240f : 0f),
                    d == "Right" ? def.y : -def.y, 0f));
                st.motion = clip;
                st.speed = 1f;

                // AnyState 起手：Dir 分流 + 死亡拦截，和三段连击同款
                var t = sm.AddAnyStateTransition(st);
                SetupTransition(t, 0.02f);
                t.AddCondition(AnimatorConditionMode.If, 0, def.trigger);
                t.AddCondition(AnimatorConditionMode.Equals, d == "Right" ? 1f : -1f, "Dir");
                t.AddCondition(AnimatorConditionMode.IfNot, 0, "IsDead");
                built.Add(st);

                // 出口：播完按 IsJump 分流（互斥，顺序无所谓）
                foreach (var nd in Dirs)
                {
                    float dirVal = nd == "Right" ? 1f : -1f;
                    if (fall[nd] != null)
                    {
                        var tf = st.AddTransition(fall[nd]);
                        SetupTransition(tf, 0f);
                        tf.hasExitTime = true;
                        tf.exitTime = 1f;
                        tf.AddCondition(AnimatorConditionMode.If, 0, "IsJump");
                        tf.AddCondition(AnimatorConditionMode.Equals, dirVal, "Dir");
                    }
                    if (idle[nd] != null)
                    {
                        var ti = st.AddTransition(idle[nd]);
                        SetupTransition(ti, 0f);
                        ti.hasExitTime = true;
                        ti.exitTime = 1f;
                        ti.AddCondition(AnimatorConditionMode.IfNot, 0, "IsJump");
                        ti.AddCondition(AnimatorConditionMode.Equals, dirVal, "Dir");
                    }
                }
            }
        }

        EditorUtility.SetDirty(ac);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[空中斩] Animator 接线完成：TriggerAirSlash / TriggerAirSlash2 + 4 个状态（" + built.Count + " 个已建）");
    }

    // ============================================================
    // 一键 / 检查
    // ============================================================
    [MenuItem("Tools/轻攻击/6 - 生成并接线空中斩", false, 29)]
    public static void RunAll()
    {
        BuildClips();
        Wire();
        Verify();
    }

    [MenuItem("Tools/轻攻击/7 - 检查空中斩", false, 32)]
    public static void Verify()
    {
        var sb = new System.Text.StringBuilder();
        var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(CtrlPath);
        if (ac != null)
        {
            bool t1 = false, t2 = false;
            foreach (var p in ac.parameters)
            {
                if (p.name == TriggerName) t1 = true;
                if (p.name == Trigger2Name) t2 = true;
            }
            sb.AppendLine("TriggerAirSlash=" + t1 + "  TriggerAirSlash2=" + t2);
            var sm = ac.layers[0].stateMachine;
            foreach (var def in Defs)
                foreach (var d in Dirs)
                {
                    string name = def.prefix + d;
                    var c = AssetDatabase.LoadAssetAtPath<AnimationClip>(AnimDir + "/" + name + ".anim");
                    sb.AppendLine("  " + name + ".anim : " + (c == null ? "缺失" : c.length.ToString("0.000") + "s"));
                    var st = FindState(sm, name);
                    sb.AppendLine("  状态 " + name + " : " + (st == null ? "缺失"
                        : "motion=" + (st.motion == null ? "NULL" : st.motion.name) + " 出边=" + st.transitions.Length));
                }
            int any1 = 0, any2 = 0;
            foreach (var t in sm.anyStateTransitions)
                foreach (var c in t.conditions)
                {
                    if (c.parameter == TriggerName) any1++;
                    if (c.parameter == Trigger2Name) any2++;
                }
            sb.AppendLine("  AnyState 起手转换：AirSlash=" + any1 + " AirSlash2=" + any2);
        }
        Debug.Log("[空中斩] 检查结果\n" + sb.ToString());
    }

    static void SetupTransition(AnimatorStateTransition t, float dur)
    {
        t.hasExitTime = false;
        t.exitTime = 0f;
        t.duration = dur;
        t.hasFixedDuration = true;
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
}
