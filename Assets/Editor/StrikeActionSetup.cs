using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// Strike 攻击动作一键【增量】接入（幂等可重跑，不重建现有状态机）：
///   素材：Assets/Art/Hero/strike/strike right|left.png（3840×3072，768×512 格 5×6=30 格，
///         前 27 格有效、末 3 格空，正向时序）
///   1. 切片两张表（768×512 格、PPU 128 —— 站立 246px ≈ 1.92 世界单位，与 idle 等现有动作
///      完全同尺寸；Point 过滤、无压缩、无 mipmap、maxTextureSize 8192）
///   2. 生成 Assets/Animations/Strike_Right / Strike_Left（27 帧 @15fps = 1.8s，非循环，末帧 OnStrikeEnd）
///   3. 向现有 Hero.controller 增量添加（不动 IsMove/IsJump 等物理接线）：
///        TriggerStrike 参数、Strike_Right/Left 状态、
///        AnyState 转换（追加在 LightAttack 之后 = 最低动作优先级，IfNot IsDead 门控）、
///        播完 ExitTime 按 Dir 回 Idle、移动打断（与 Slash/LightAttack 完全同模式）
/// 注意：不要用 HeroAssetBuilder.BuildAll() 重建（它不知道 IsMove/IsJump，会毁掉物理状态机）。
/// 菜单：Tools / 接入Strike攻击动作
/// </summary>
public static class StrikeActionSetup
{
    private const string ArtRoot = "Assets/Art/Hero/strike";
    private const string AnimDir = "Assets/Animations";
    private const string ControllerPath = "Assets/Animators/Hero.controller";

    private const int CellW = 768;       // strike 表单格 768 宽
    private const int CellH = 512;       // 单格 512 高（非正方形！早期误按 768 正方形切会把角色腰斩）
    private const int Cols = 5;
    private const int SheetHeight = 3072;
    private const int FrameCount = 27;   // 5×6=30 格，前 27 格连续有效、末 3 格空；帧序 = 阅读顺序（攻击类动作不反序）
    private const float Ppu = 128f;      // 站立 246px 与 idle 等动作一致，直接沿用项目统一 PPU
    private const float Fps = 15f;

    [MenuItem("Tools/接入Strike攻击动作")]
    public static void Setup()
    {
        SliceSheets();
        AssetDatabase.Refresh();

        var clipR = BuildClip(ArtRoot + "/strike right.png", "StrikeRight", "Strike_Right");
        var clipL = BuildClip(ArtRoot + "/strike left.png",  "StrikeLeft",  "Strike_Left");
        if (clipR == null || clipL == null) return;

        WireController(clipR, clipL);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[Strike] 接入完成：2 张表切片(768×512/PPU128/27帧)、Strike_Right/Strike_Left Clip(15fps, 1.8s, OnStrikeEnd)、TriggerStrike 参数 + 状态机接线（AnyState 最低优先级 / 移动可打断 / 播完回 Idle）");
    }

    // ----------------------------------------------------------------
    // 切片（导入设置对齐 HeroAssetBuilder.SetupAndSlice：Point/无压缩/无mipmap；
    //      strike 单格 768×512 非正方形、PPU 128 与现有动作一致）
    // ----------------------------------------------------------------
    private static void SliceSheets()
    {
        foreach (var tex in new[] { "strike right", "strike left" })
        {
            string path = $"{ArtRoot}/{tex}.png";
            string prefix = tex == "strike right" ? "StrikeRight" : "StrikeLeft";

            var ti = (TextureImporter)AssetImporter.GetAtPath(path);
            ti.textureType = TextureImporterType.Sprite;
            ti.spriteImportMode = SpriteImportMode.Multiple;
            ti.spritePixelsPerUnit = Ppu;
            ti.filterMode = FilterMode.Point;
            ti.textureCompression = TextureImporterCompression.Uncompressed;
            ti.mipmapEnabled = false;
            ti.maxTextureSize = 8192; // 表宽 3840，默认 2048 会整体压碎导致切片错位

            var metas = new SpriteMetaData[FrameCount];
            for (int i = 0; i < FrameCount; i++)
            {
                int col = i % Cols;
                int rowTopDown = i / Cols;
                int unityY = SheetHeight - CellH - rowTopDown * CellH; // Unity 原点在左下，翻转 Y

                metas[i] = new SpriteMetaData
                {
                    name = string.Format("{0}_{1:00}", prefix, i + 1), // 按播放顺序连续命名
                    rect = new Rect(col * CellW, unityY, CellW, CellH),
                    alignment = (int)SpriteAlignment.Center,
                    pivot = new Vector2(0.5f, 0.5f)
                };
            }
            ti.spritesheet = metas;
            ti.SaveAndReimport();
        }
    }

    // ----------------------------------------------------------------
    // Clip（删旧重建保证幂等；复用 HeroAssetBuilder.CreateClip —— 含
    // "事件必须在 CreateAsset 之后添加" 的防丢失逻辑）
    // ----------------------------------------------------------------
    private static AnimationClip BuildClip(string texPath, string prefix, string clipName)
    {
        string clipPath = $"{AnimDir}/{clipName}.anim";
        if (AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath) != null)
            AssetDatabase.DeleteAsset(clipPath);

        var sprites = HeroAssetBuilder.LoadSprites(texPath, prefix, FrameCount);
        for (int i = 0; i < FrameCount; i++)
        {
            if (sprites[i] != null) continue;
            Debug.LogError($"[Strike] {texPath} 缺少切片 {prefix}_{i + 1:00}，中止（请检查切片是否成功）");
            return null;
        }

        return HeroAssetBuilder.CreateClip(clipName, sprites, false, "OnStrikeEnd");
    }

    // ----------------------------------------------------------------
    // 增量接线（全部先查重，重跑不产生重复参数/状态/转换）
    // ----------------------------------------------------------------
    private static void WireController(AnimationClip clipR, AnimationClip clipL)
    {
        var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        if (ctrl == null)
        {
            Debug.LogError($"[Strike] 找不到 {ControllerPath}，中止");
            return;
        }

        // 1. 参数
        bool hasParam = false;
        foreach (var p in ctrl.parameters)
            if (p.name == "TriggerStrike") { hasParam = true; break; }
        if (!hasParam) ctrl.AddParameter("TriggerStrike", AnimatorControllerParameterType.Trigger);

        var sm = ctrl.layers[0].stateMachine;

        // 2. 状态（Clip 删旧重建过，motion 每次都重新指上）
        var stR = GetOrAddState(sm, "Strike_Right", clipR);
        var stL = GetOrAddState(sm, "Strike_Left", clipL);

        // 3. AnyState → Strike（AddAnyStateTransition 追加在末尾 = LightAttack 之后的最低动作优先级）
        bool anyR = false, anyL = false;
        foreach (var t in sm.anyStateTransitions)
        {
            if (t.destinationState == stR) anyR = true;
            if (t.destinationState == stL) anyL = true;
        }
        if (!anyR) HeroAssetBuilder.AnyAction(sm, stR, 1, "TriggerStrike", true);
        if (!anyL) HeroAssetBuilder.AnyAction(sm, stL, -1, "TriggerStrike", true);

        // 4. 播完 ExitTime → 按当前 Dir 落回对应朝向 Idle（同 recoverable 组）
        var idleR = FindState(sm, "Idle_Right");
        var idleL = FindState(sm, "Idle_Left");
        TryAdd(stR, idleR, () => HeroAssetBuilder.ExitToDir(stR, idleR, 1));
        TryAdd(stR, idleL, () => HeroAssetBuilder.ExitToDir(stR, idleL, -1));
        TryAdd(stL, idleL, () => HeroAssetBuilder.ExitToDir(stL, idleL, -1));
        TryAdd(stL, idleR, () => HeroAssetBuilder.ExitToDir(stL, idleR, 1));

        // 5. 移动打断：挥击中按 A/D 立即切走/跑（与 Slash/LightAttack 同款 4 条）
        var runR = FindState(sm, "Run_Right");
        var runL = FindState(sm, "Run_Left");
        var walkR = FindState(sm, "Walk_Right");
        var walkL = FindState(sm, "Walk_Left");
        const float blend = 0.06f;
        TryAdd(stR, runR,  () => HeroAssetBuilder.Go(stR, runR,  blend, ("IsWalk", true), ("IsRun", true),  ("Dir", 1)));
        TryAdd(stR, walkR, () => HeroAssetBuilder.Go(stR, walkR, blend, ("IsWalk", true), ("IsRun", false), ("Dir", 1)));
        TryAdd(stL, runL,  () => HeroAssetBuilder.Go(stL, runL,  blend, ("IsWalk", true), ("IsRun", true),  ("Dir", -1)));
        TryAdd(stL, walkL, () => HeroAssetBuilder.Go(stL, walkL, blend, ("IsWalk", true), ("IsRun", false), ("Dir", -1)));

        EditorUtility.SetDirty(ctrl);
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
        if (to == null)
        {
            Debug.LogError($"[Strike] 状态机缺少目标状态，跳过 {from.name} 的一条转换");
            return;
        }
        foreach (var t in from.transitions)
            if (t.destinationState == to) return;
        add();
    }
}
