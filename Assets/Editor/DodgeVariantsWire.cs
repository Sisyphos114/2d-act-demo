using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// 闪避变体（4 套）Animator 接线【增量】工具（幂等可重跑，不重建现有状态机）：
///   前置：先跑 Tools/切片闪避变体动作（DodgeVariantsSetup）生成 8 个 Clip。
///   本工具向现有 Hero.controller 增量添加（不动 IsMove/IsJump 等物理接线）：
///     1. 4 个 Trigger 参数：TriggerDodgePerfectWalk / TriggerDodgeWalkNormal /
///        TriggerDodgeBackPerfect / TriggerDodgeRunNormal
///     2. 8 个状态：{ClipBase}_Right/Left，motion 指向 Assets/Animations 下同名 Clip
///     3. 每状态 2 条 AnyState 转换（Trigger + Dir=±1 + IfNot IsDead），
///        追加在末尾 = 最低动作优先级（四变体互斥、FireAction 单点写入，无优先级竞争）
///     4. 播完 ExitTime=1 → 按当前 Dir 回对应朝向 Idle（8×2 条）
///     5. 两个普通闪避（DodgeWalkNormal / DodgeRunNormal）各加 4 条移动打断
///        （Run/Walk × 右/左，与 Slash/LightAttack 同款；打断时间点由
///        PlayerController 的闪避相位输入锁控制，Animator 侧不做帧门控）
///     完美变体（DodgePerfectWalk / DodgeBackPerfect）不加移动打断，全程硬锁。
/// 注意：不要用 HeroAssetBuilder.BuildAll() 重建（它不知道 IsMove/IsJump，会毁掉物理状态机）。
/// 菜单：Tools / 接线闪避变体动作
/// </summary>
public static class DodgeVariantsWire
{
    private const string ControllerPath = "Assets/Animators/Hero.controller";
    private const string AnimDir = "Assets/Animations";

    private class Variant
    {
        public string Clip;        // Clip 基名（不含 _Right/_Left），同时作为状态基名
        public string Trigger;     // 触发参数
        public bool Interruptible; // 普通闪避 = true（加移动打断）；完美闪避 = false（硬锁）
        public string Note;

        public Variant(string clip, string trigger, bool interruptible, string note)
        {
            Clip = clip; Trigger = trigger; Interruptible = interruptible; Note = note;
        }
    }

    private static readonly Variant[] Variants =
    {
        new Variant("DodgePerfectWalk", "TriggerDodgePerfectWalk", false, "前走·完美闪避（下蹲残影）"),
        new Variant("DodgeWalkNormal",  "TriggerDodgeWalkNormal",  true,  "前走·普通闪避（贴地滑铲）"),
        new Variant("DodgeBackPerfect", "TriggerDodgeBackPerfect", false, "后撤·招架防反（撤步斩，Y 键）"),
        new Variant("DodgeRunNormal",   "TriggerDodgeRunNormal",   true,  "下段闪避（前滚翻，H 键）"),
        new Variant("Slide",            "TriggerSlide",            false, "奔跑·长距离滑铲（奔跑+LeftControl，全程硬锁）"),
    };

    [MenuItem("Tools/接线闪避变体动作")]
    public static void Setup()
    {
        var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        if (ctrl == null)
        {
            Debug.LogError($"[DodgeWire] 找不到 {ControllerPath}，中止");
            return;
        }

        // 1. 参数（查重）
        foreach (var v in Variants)
        {
            bool hasParam = false;
            foreach (var p in ctrl.parameters)
                if (p.name == v.Trigger) { hasParam = true; break; }
            if (!hasParam) ctrl.AddParameter(v.Trigger, AnimatorControllerParameterType.Trigger);
        }

        var sm = ctrl.layers[0].stateMachine;

        // 2. 引用地面回路目标状态（Idle/Run/Walk 双向）
        var idleR = FindState(sm, "Idle_Right");
        var idleL = FindState(sm, "Idle_Left");
        var runR  = FindState(sm, "Run_Right");
        var runL  = FindState(sm, "Run_Left");
        var walkR = FindState(sm, "Walk_Right");
        var walkL = FindState(sm, "Walk_Left");

        int states = 0;
        foreach (var v in Variants)
        {
            var clipR = AssetDatabase.LoadAssetAtPath<AnimationClip>($"{AnimDir}/{v.Clip}_Right.anim");
            var clipL = AssetDatabase.LoadAssetAtPath<AnimationClip>($"{AnimDir}/{v.Clip}_Left.anim");
            if (clipR == null || clipL == null)
            {
                Debug.LogError($"[DodgeWire] 缺少 Clip {v.Clip}_Right/Left，跳过（请先跑 Tools/切片闪避变体动作）");
                continue;
            }

            // 3. 状态（motion 每次都重新指上，幂等）
            var stR = GetOrAddState(sm, v.Clip + "_Right", clipR);
            var stL = GetOrAddState(sm, v.Clip + "_Left", clipL);
            states += 2;

            // 4. AnyState → 状态（追加末尾 = 最低动作优先级；查重）
            bool anyR = false, anyL = false;
            foreach (var t in sm.anyStateTransitions)
            {
                if (t.destinationState == stR) anyR = true;
                if (t.destinationState == stL) anyL = true;
            }
            if (!anyR) HeroAssetBuilder.AnyAction(sm, stR, 1, v.Trigger, true);
            if (!anyL) HeroAssetBuilder.AnyAction(sm, stL, -1, v.Trigger, true);

            // 5. 播完 ExitTime → 按当前 Dir 回 Idle（同 recoverable 组）
            TryAdd(stR, idleR, () => HeroAssetBuilder.ExitToDir(stR, idleR, 1));
            TryAdd(stR, idleL, () => HeroAssetBuilder.ExitToDir(stR, idleL, -1));
            TryAdd(stL, idleL, () => HeroAssetBuilder.ExitToDir(stL, idleL, -1));
            TryAdd(stL, idleR, () => HeroAssetBuilder.ExitToDir(stL, idleR, 1));

            // 6. 普通闪避加移动打断（与 Slash/LightAttack 同款 4 条；
            //    生效时间点由 PlayerController 闪避相位输入锁决定，Animator 无帧门控）；
            //    硬锁变体（含 Slide——2026-10-15 由可打断改硬锁）清理旧版可能残留的打断转换
            if (v.Interruptible)
            {
                const float blend = 0.06f;
                TryAdd(stR, runR,  () => HeroAssetBuilder.Go(stR, runR,  blend, ("IsWalk", true), ("IsRun", true),  ("Dir", 1)));
                TryAdd(stR, walkR, () => HeroAssetBuilder.Go(stR, walkR, blend, ("IsWalk", true), ("IsRun", false), ("Dir", 1)));
                TryAdd(stL, runL,  () => HeroAssetBuilder.Go(stL, runL,  blend, ("IsWalk", true), ("IsRun", true),  ("Dir", -1)));
                TryAdd(stL, walkL, () => HeroAssetBuilder.Go(stL, walkL, blend, ("IsWalk", true), ("IsRun", false), ("Dir", -1)));
            }
            else
            {
                RemoveMovementInterrupts(stR, runR, walkR);
                RemoveMovementInterrupts(stL, runL, walkL);
            }
        }

        EditorUtility.SetDirty(ctrl);
        AssetDatabase.SaveAssets();

        var sb = new System.Text.StringBuilder();
        sb.Append("[DodgeWire] 接线完成：").Append(Variants.Length).Append(" 个 Trigger 参数 + ").Append(states).Append("/").Append(Variants.Length * 2).Append(" 个状态（AnyState 最低优先级 / ExitTime 回 Idle）\n");
        foreach (var v in Variants)
            sb.Append("        ").Append(v.Note).Append("  ").Append(v.Clip)
              .Append(v.Interruptible ? "（普通：后半段可移动打断）" : "（全程硬锁）").Append("\n");
        Debug.Log(sb.ToString());
    }

    private static AnimatorState GetOrAddState(AnimatorStateMachine sm, string name, Motion motion)
    {
        foreach (var s in sm.states)
        {
            if (s.state.name != name) continue;
            s.state.motion = motion;
            return s.state;
        }
        var st = sm.AddState(name);
        st.motion = motion;
        return st;
    }

    private static AnimatorState FindState(AnimatorStateMachine sm, string name)
    {
        foreach (var s in sm.states)
            if (s.state.name == name) return s.state;
        return null;
    }

    /// <summary>from → to 转换不存在时才执行 add（幂等）；to 缺失时报错跳过。</summary>
    private static void TryAdd(AnimatorState from, AnimatorState to, System.Action add)
    {
        if (from == null) return;
        if (to == null)
        {
            Debug.LogError($"[DodgeWire] 状态机缺少目标状态，跳过 {from.name} 的一条转换");
            return;
        }
        foreach (var t in from.transitions)
            if (t.destinationState == to) return;
        add();
    }

    /// <summary>硬锁变体清理：删除指向移动状态（Run/Walk）的旧打断转换。
    /// 2022.3 没有 AnimatorStateMachine.RemoveStateTransition（2023+ 才有），
    /// 改走 SerializedObject 删 m_Transitions 引用 + 移除 transition 子资产。</summary>
    private static void RemoveMovementInterrupts(AnimatorState st, params AnimatorState[] targets)
    {
        if (st == null) return;
        var victims = new System.Collections.Generic.HashSet<Object>();
        foreach (var t in st.transitions)
        {
            if (t.destinationState == null) continue;
            foreach (var tg in targets)
                if (t.destinationState == tg) { victims.Add(t); break; }
        }
        if (victims.Count == 0) return;

        var so = new SerializedObject(st);
        var prop = so.FindProperty("m_Transitions");
        for (int i = prop.arraySize - 1; i >= 0; i--)
        {
            var el = prop.GetArrayElementAtIndex(i);
            if (!victims.Contains(el.objectReferenceValue)) continue;
            prop.DeleteArrayElementAtIndex(i);                    // 引用型数组：首删置空
            if (i < prop.arraySize && prop.GetArrayElementAtIndex(i).objectReferenceValue == null)
                prop.DeleteArrayElementAtIndex(i);                // 二删移除空槽
        }
        so.ApplyModifiedProperties();

        foreach (var v in victims)
        {
            AssetDatabase.RemoveObjectFromAsset(v);
            Object.DestroyImmediate(v);
        }
        Debug.Log($"[DodgeWire] 清理 {st.name} 的 {victims.Count} 条旧移动打断转换");
    }
}
