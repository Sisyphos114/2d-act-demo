using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

/// <summary>
/// 原地动作角色（Hero）一键资源构建：
///   素材根目录：Assets/Art/Hero/<idle|walk|run|jump|slash|hit|heavyhit|dodge|death|lightattack>/
///   - 20 张精灵表自动切片（512x512 格子、5 列，Point 过滤，无压缩，Pivot Center，贴图上限 8192）
///   - 生成 22 个动画 Clip（统一 15fps）：
///       Idle_Right / Idle_Left（42帧循环）
///       Idle_Relax_Right / Idle_Relax_Left（待机末帧，静态循环）
///       Walk_Right / Walk_Left（76帧循环）
///       Run_Right / Run_Left（18帧循环）
///       Jump_Right / Jump_Left（60帧精选9帧，前摇2帧加速，末帧 OnJumpEnd，约0.53s）
///       Slash_Right / Slash_Left（75帧：挥砍段抽5 + 后摇段补帧抽2 = 23帧，末帧 OnSlashEnd，约1.54s）
///       Hit_Right / Hit_Left（受击16帧，末帧 OnHitEnd，约1.07s）
///       HeavyHit_Right / HeavyHit_Left（受重击45帧，末帧 OnHeavyHitEnd，约3.0s）
///       Dodge_Right / Dodge_Left（40帧精选10帧，前摇2帧加速，末帧 OnDodgeEnd，约0.60s）
///       Death_Right / Death_Left（倒地27帧，非循环终态，停在最后一帧）
///       LightAttack_Right / LightAttack_Left（轻攻击29帧，末帧 OnLightAttackEnd，约1.93s）
///   - 生成 Hero.controller（参数：IsWalk / IsRun / TriggerJump / TriggerSlash /
///       TriggerHit / TriggerHeavyHit / TriggerDodge / TriggerDeath / TriggerLightAttack /
///       IsDead / Dir / IdleTimer）
///   - 场景创建 Hero 对象（仅 SpriteRenderer + Animator，不做位移）
/// 菜单：Tools / Build Hero Assets、Tools / Create Hero Object
/// </summary>
public static class HeroAssetBuilder
{
    private const string ArtRoot = "Assets/Art/Hero";
    private const string AnimDir = "Assets/Animations";
    private const string ControllerPath = "Assets/Animators/Hero.controller";

    private const int Cell = 512;
    private const float Fps = 15f;
    private const float Ppu = 128f; // 512px 帧 / PPU128 = 4世界单位高；1080p下屏显约432px≈0.84x原生，近原汁渲染且保持旧版观感比例

    /// <summary>精灵表配置：纹理名 / 切片前缀 / 列数 / 表高 / 有效帧的格子序号（从1开始，行优先）</summary>
    private class Sheet
    {
        public string TexPath, Prefix;
        public int Cols, Height;
        public int[] Frames;
        public string ClipName;       // 对应动画 Clip 名
        public bool Loop;
        public string EndEvent;       // 末帧动画事件函数名（null 表示无）
        public int HeadFrames;        // 前 N 帧节奏加权（前摇）
        public float HeadScale;       // 前 N 帧时长倍率（<1 加快，>1 放慢）
        public int TailFrames;        // 末段 N 帧（离结尾最近，优先级高，覆盖 Tail2 的重叠帧）
        public float TailScale;       // 末段 N 帧时长倍率
        public int TailFrames2;       // 次末段 N 帧（更大范围，先应用，重叠部分被末段覆盖）
        public float TailScale2;      // 次末段 N 帧时长倍率

        public Sheet(string tex, string prefix, int cols, int height, int[] frames,
                     string clipName, bool loop, string endEvent = null,
                     int headFrames = 0, float headScale = 1f,
                     int tailFrames = 0, float tailScale = 1f,
                     int tailFrames2 = 0, float tailScale2 = 1f)
        {
            TexPath = tex; Prefix = prefix; Cols = cols; Height = height;
            Frames = frames; ClipName = clipName; Loop = loop; EndEvent = endEvent;
            HeadFrames = headFrames; HeadScale = headScale;
            TailFrames = tailFrames; TailScale = tailScale;
            TailFrames2 = tailFrames2; TailScale2 = tailScale2;
        }
    }

    private static int[] Range1(int n)
    {
        var a = new int[n];
        for (int i = 0; i < n; i++) a[i] = i + 1;
        return a;
    }

    /// <summary>
    /// 隔帧抽样：每 stride 格取 1 格（保持 15fps 不变、加快动作节奏），末帧强制保留（收势/落地姿势）。
    /// 例：Strided(60, 4) → 1,5,9,...,57,60 共 16 帧。
    /// </summary>
    private static int[] Strided(int n, int stride)
    {
        var list = new List<int>();
        for (int i = 1; i <= n; i += stride) list.Add(i);
        if (list[list.Count - 1] != n) list.Add(n);
        return list.ToArray();
    }

    /// <summary>
    /// 分段抽帧：1..split 段每 stride 格取 1（挥砍快节奏），其后每 tailStride 格取 1（后摇用原表补帧放慢），
    /// 末帧强制保留。例：StridedTail(75, 5, 46, 2) → 1,6,...,46,51,53,...,75 共 23 帧。
    /// </summary>
    private static int[] StridedTail(int n, int stride, int split, int tailStride)
    {
        var list = new List<int>();
        for (int i = 1; i <= split; i += stride) list.Add(i);
        for (int i = split + stride; i <= n; i += tailStride) list.Add(i);
        if (list[list.Count - 1] != n) list.Add(n);
        return list.ToArray();
    }

    private static List<Sheet> Sheets()
    {
        // 2026-09-13 新版高分辨率精灵表：512px 格、统一 5 列，各表格子连续无空洞
        return new List<Sheet>
        {
            new Sheet(ArtRoot + "/idle/IdleRight.png",  "IdleRight",  5, 4608, Range1(42), "Idle_Right", true),
            new Sheet(ArtRoot + "/idle/IdleLeft.png",   "IdleLeft",   5, 4608, Range1(42), "Idle_Left",  true),
            new Sheet(ArtRoot + "/walk/WalkRight.png",  "WalkRight",  5, 8192, Range1(76), "Walk_Right", true),
            new Sheet(ArtRoot + "/walk/WalkLeft.png",   "WalkLeft",   5, 8192, Range1(76), "Walk_Left",  true),
            new Sheet(ArtRoot + "/run/RunRight.png",    "RunRight",   5, 2048, Range1(18), "Run_Right",  true),
            new Sheet(ArtRoot + "/run/RunLeft.png",     "RunLeft",    5, 2048, Range1(18), "Run_Left",   true),
            new Sheet(ArtRoot + "/jump/JumpRight.png",  "JumpRight",  5, 6144, new[]{1,17,25,33,41,49,53,57,60}, "Jump_Right", false, "OnJumpEnd",
                      headFrames: 2, headScale: 0.45f),  // 紧凑9帧：前摇2帧(站/蹲)加速到30ms，总长约0.53s
            new Sheet(ArtRoot + "/jump/JumpLeft.png",   "JumpLeft",   5, 6144, new[]{1,17,25,33,41,49,53,57,60}, "Jump_Left",  false, "OnJumpEnd",
                      headFrames: 2, headScale: 0.45f),
            new Sheet(ArtRoot + "/slash/SlashRight.png","SlashRight", 5, 7680, StridedTail(75, 5, 46, 2), "Slash_Right", false, "OnSlashEnd"),
            new Sheet(ArtRoot + "/slash/SlashLeft.png", "SlashLeft",  5, 7680, StridedTail(75, 5, 46, 2), "Slash_Left", false, "OnSlashEnd"),
            // 2026-09-14 新增 5 组动作：全帧 15fps、非循环；除 Death 外末帧各有解锁事件
            new Sheet(ArtRoot + "/hit/HitRight.png",            "HitRight",        5, 2048, Range1(16), "Hit_Right",        false, "OnHitEnd"),
            new Sheet(ArtRoot + "/hit/HitLeft.png",             "HitLeft",         5, 2048, Range1(16), "Hit_Left",         false, "OnHitEnd"),
            new Sheet(ArtRoot + "/heavyhit/HeavyHitRight.png",  "HeavyHitRight",   5, 4608, Range1(45), "HeavyHit_Right",   false, "OnHeavyHitEnd"),
            new Sheet(ArtRoot + "/heavyhit/HeavyHitLeft.png",   "HeavyHitLeft",    5, 4608, Range1(45), "HeavyHit_Left",    false, "OnHeavyHitEnd"),
            new Sheet(ArtRoot + "/dodge/DodgeRight.png",        "DodgeRight",      5, 4096, new[]{11,13,15,17,19,21,23,25,28,32}, "Dodge_Right", false, "OnDodgeEnd",
                      headFrames: 2, headScale: 0.45f),  // 紧凑10帧：去前7帧站桩/后9帧站定/刹车段留1帧，约0.60s
            new Sheet(ArtRoot + "/dodge/DodgeLeft.png",         "DodgeLeft",       5, 4096, new[]{11,13,15,17,19,21,23,25,28,32}, "Dodge_Left", false, "OnDodgeEnd",
                      headFrames: 2, headScale: 0.45f),
            new Sheet(ArtRoot + "/death/DeathRight.png",        "DeathRight",      5, 3072, Range1(27), "Death_Right",      false, null),
            new Sheet(ArtRoot + "/death/DeathLeft.png",         "DeathLeft",       5, 3072, Range1(27), "Death_Left",       false, null),
            new Sheet(ArtRoot + "/lightattack/LightAttackRight.png", "LightAttackRight", 5, 3072, Range1(29), "LightAttack_Right", false, "OnLightAttackEnd"),
            new Sheet(ArtRoot + "/lightattack/LightAttackLeft.png",  "LightAttackLeft",  5, 3072, Range1(29), "LightAttack_Left",  false, "OnLightAttackEnd"),
        };
    }

    [MenuItem("Tools/Build Hero Assets")]
    public static void BuildAll()
    {
        CleanOldAssets(); // 幂等：先删除旧的 Hero Clip / Controller，避免重复创建报错

        var sheets = Sheets();

        // 1. 导入设置 + 切片
        foreach (var s in sheets)
            SetupAndSlice(s);
        AssetDatabase.Refresh();

        // 2. 生成 10 个序列 Clip（支持前摇/后摇非均匀帧时长）
        var clips = new Dictionary<string, AnimationClip>();
        foreach (var s in sheets)
        {
            var sprites = LoadSprites(s.TexPath, s.Prefix, s.Frames.Length);
            clips[s.ClipName] = CreateClip(s.ClipName, sprites, s.Loop, s.EndEvent,
                s.HeadFrames, s.HeadScale, s.TailFrames, s.TailScale, s.TailFrames2, s.TailScale2);
        }

        // 3. 两个静态 Relax Clip（各取本侧待机动画最后一帧，共 42 帧）
        clips["Idle_Relax_Right"] = CreateStaticClip("Idle_Relax_Right",
            LoadSprites(ArtRoot + "/idle/IdleRight.png", "IdleRight", 42)[41]);
        clips["Idle_Relax_Left"] = CreateStaticClip("Idle_Relax_Left",
            LoadSprites(ArtRoot + "/idle/IdleLeft.png", "IdleLeft", 42)[41]);

        // 4. Animator Controller
        BuildController(clips);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        // Controller 是删后重建的（GUID 变化），需把场景中已有 Hero 的 Animator 引用接上
        var sceneHero = GameObject.Find("Hero");
        if (sceneHero != null)
        {
            var sceneAnimator = sceneHero.GetComponent<Animator>();
            if (sceneAnimator != null)
            {
                sceneAnimator.runtimeAnimatorController =
                    AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(ControllerPath);
                EditorUtility.SetDirty(sceneAnimator);
            }
        }

        Debug.Log("[Hero] 构建完成：20 张精灵表切片、22 个 Clip(15fps，含受击/重击/闪避/倒地/轻攻击)、Hero.controller(动作可打断、死亡终态)");
    }

    /// <summary>删除上一次构建生成的 Hero 动画资产（保留精灵表与切片），保证可重复执行。</summary>
    private static void CleanOldAssets()
    {
        AssetDatabase.DeleteAsset(ControllerPath);
        foreach (var name in new[]
        {
            "Idle_Right", "Idle_Left", "Idle_Relax_Right", "Idle_Relax_Left",
            "Walk_Right", "Walk_Left", "Run_Right", "Run_Left",
            "Jump_Right", "Jump_Left", "Slash_Right", "Slash_Left",
            "Hit_Right", "Hit_Left", "HeavyHit_Right", "HeavyHit_Left",
            "Dodge_Right", "Dodge_Left", "Death_Right", "Death_Left",
            "LightAttack_Right", "LightAttack_Left"
        })
        {
            AssetDatabase.DeleteAsset(string.Format("{0}/{1}.anim", AnimDir, name));
        }
    }

    [MenuItem("Tools/Create Hero Object")]
    public static void CreateHero()
    {
        var existing = GameObject.Find("Hero");
        if (existing != null)
        {
            Debug.LogWarning("[Hero] 场景已存在 Hero，未重复创建。");
            Selection.activeGameObject = existing;
            return;
        }

        var go = new GameObject("Hero");

        var sr = go.AddComponent<SpriteRenderer>();
        foreach (var a in AssetDatabase.LoadAllAssetsAtPath(ArtRoot + "/idle/IdleRight.png"))
        {
            if (a is Sprite sp && sp.name == "IdleRight_01") { sr.sprite = sp; break; }
        }

        var animator = go.AddComponent<Animator>();
        animator.runtimeAnimatorController =
            AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(ControllerPath);

        go.AddComponent<HeroController>(); // 纯动画控制，无 Rigidbody，不做位移

        go.transform.position = Vector3.zero;
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(
            UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene());
        Selection.activeGameObject = go;
        Debug.Log("[Hero] 场景对象已创建：SpriteRenderer + Animator + HeroController");
    }

    // ----------------------------------------------------------------
    // 精灵表导入 + 切片
    // ----------------------------------------------------------------
    private static void SetupAndSlice(Sheet s)
    {
        var ti = (TextureImporter)AssetImporter.GetAtPath(s.TexPath);
        ti.textureType = TextureImporterType.Sprite;
        ti.spriteImportMode = SpriteImportMode.Multiple;
        ti.spritePixelsPerUnit = Ppu;
        ti.filterMode = FilterMode.Point;
        ti.textureCompression = TextureImporterCompression.Uncompressed;
        ti.mipmapEnabled = false;
        ti.maxTextureSize = 8192; // 新表高最大 8192，超过默认 2048 会导致切片错位

        var metas = new SpriteMetaData[s.Frames.Length];
        for (int i = 0; i < s.Frames.Length; i++)
        {
            int cellIdx = s.Frames[i] - 1;               // 0 基格子序号
            int col = cellIdx % s.Cols;
            int rowTopDown = cellIdx / s.Cols;
            int unityY = s.Height - Cell - rowTopDown * Cell; // Unity 原点在左下，翻转 Y

            metas[i] = new SpriteMetaData
            {
                name = string.Format("{0}_{1:00}", s.Prefix, i + 1), // 按播放顺序连续命名
                rect = new Rect(col * Cell, unityY, Cell, Cell),
                alignment = (int)SpriteAlignment.Center,
                pivot = new Vector2(0.5f, 0.5f)
            };
        }
        ti.spritesheet = metas;
        ti.SaveAndReimport();
    }

    internal static Sprite[] LoadSprites(string texPath, string prefix, int count)
    {
        var result = new Sprite[count];
        foreach (var a in AssetDatabase.LoadAllAssetsAtPath(texPath))
        {
            if (!(a is Sprite sp) || !sp.name.StartsWith(prefix + "_")) continue;
            string num = sp.name.Substring(prefix.Length + 1);
            if (int.TryParse(num, out int idx) && idx >= 1 && idx <= count)
                result[idx - 1] = sp;
        }
        return result;
    }

    // ----------------------------------------------------------------
    // Clip
    // ----------------------------------------------------------------
    internal static AnimationClip CreateClip(string clipName, IList<Sprite> sprites, bool loop, string endEvent,
        int headFrames = 0, float headScale = 1f, int tailFrames = 0, float tailScale = 1f,
        int tailFrames2 = 0, float tailScale2 = 1f)
    {
        var clip = new AnimationClip { name = clipName, frameRate = Fps };

        var settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = loop;
        AnimationUtility.SetAnimationClipSettings(clip, settings);

        // 非均匀帧时长：前摇 headFrames×headScale；后摇两段——先大范围 tailFrames2×tailScale2，
        // 再用离结尾更近的 tailFrames×tailScale 覆盖重叠帧（末段优先级高）
        int n = sprites.Count;
        var durations = new float[n];
        for (int i = 0; i < n; i++) durations[i] = 1f / Fps;
        for (int i = 0; i < headFrames && i < n; i++) durations[i] = headScale / Fps;
        for (int i = 0; i < tailFrames2 && i < n; i++) durations[n - 1 - i] = tailScale2 / Fps;
        for (int i = 0; i < tailFrames && i < n; i++) durations[n - 1 - i] = tailScale / Fps;

        var keys = new ObjectReferenceKeyframe[n];
        float t = 0f;
        for (int i = 0; i < n; i++)
        {
            keys[i] = new ObjectReferenceKeyframe { time = t, value = sprites[i] };
            t += durations[i];
        }

        var binding = new EditorCurveBinding
        {
            type = typeof(SpriteRenderer),
            path = "",
            propertyName = "m_Sprite"
        };
        AnimationUtility.SetObjectReferenceCurve(clip, binding, keys);

        // 注意：AnimationEvent 必须在 CreateAsset【之后】添加并 SetDirty，
        // 否则资源保存到磁盘时事件会丢失
        string path = string.Format("{0}/{1}.anim", AnimDir, clipName);
        AssetDatabase.CreateAsset(clip, path);

        if (!string.IsNullOrEmpty(endEvent))
        {
            // 末帧前 0.03s 触发解锁事件，保证最后一帧仍被看到
            var ev = new AnimationEvent
            {
                functionName = endEvent,
                time = clip.length - 0.03f
            };
            // Unity 6：编辑器下运行时 API AnimationClip.AddEvent 会报
            // "Please use Editor.AnimationUtility..."，持久化事件必须用 SetAnimationEvents
            AnimationUtility.SetAnimationEvents(clip, new[] { ev });
            EditorUtility.SetDirty(clip);
        }

        return clip;
    }

    private static AnimationClip CreateStaticClip(string clipName, Sprite frame)
    {
        var clip = new AnimationClip { name = clipName, frameRate = Fps };
        var settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = true; // 静态帧循环显示
        AnimationUtility.SetAnimationClipSettings(clip, settings);

        var binding = new EditorCurveBinding
        {
            type = typeof(SpriteRenderer),
            path = "",
            propertyName = "m_Sprite"
        };
        AnimationUtility.SetObjectReferenceCurve(clip, binding, new[]
        {
            new ObjectReferenceKeyframe { time = 0f, value = frame }
        });
        AssetDatabase.CreateAsset(clip, AnimDir + "/" + clipName + ".anim");
        return clip;
    }

    // ----------------------------------------------------------------
    // Animator Controller
    // ----------------------------------------------------------------
    private static void BuildController(Dictionary<string, AnimationClip> clips)
    {
        var ctrl = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
        ctrl.AddParameter("IsWalk", AnimatorControllerParameterType.Bool);
        ctrl.AddParameter("IsRun", AnimatorControllerParameterType.Bool);
        ctrl.AddParameter("TriggerJump", AnimatorControllerParameterType.Trigger);
        ctrl.AddParameter("TriggerSlash", AnimatorControllerParameterType.Trigger);
        ctrl.AddParameter("TriggerHit", AnimatorControllerParameterType.Trigger);
        ctrl.AddParameter("TriggerHeavyHit", AnimatorControllerParameterType.Trigger);
        ctrl.AddParameter("TriggerDodge", AnimatorControllerParameterType.Trigger);
        ctrl.AddParameter("TriggerDeath", AnimatorControllerParameterType.Trigger);
        ctrl.AddParameter("TriggerLightAttack", AnimatorControllerParameterType.Trigger);
        ctrl.AddParameter("IsDead", AnimatorControllerParameterType.Bool);
        ctrl.AddParameter("Dir", AnimatorControllerParameterType.Int);
        ctrl.AddParameter("IdleTimer", AnimatorControllerParameterType.Float);

        var sm = ctrl.layers[0].stateMachine;
        var st = new Dictionary<string, AnimatorState>();
        foreach (var kv in clips)
        {
            var state = sm.AddState(kv.Key);
            state.motion = kv.Value;
            st[kv.Key] = state;
        }
        sm.defaultState = st["Idle_Right"];

        const float Blend = 0.06f; // 状态间短融合，避免硬切

        // —— 任意状态 → 动作（按添加顺序决定优先级：死亡 > 受重击 > 受击 > 闪避 > 跳跃 > 挥剑 > 轻攻击）——
        // 死亡是终态，转换不做 IsDead 门控（只进一次）；其余全部 IfNot IsDead，死后一切动作失效
        AnyAction(sm, st["Death_Right"],     1, "TriggerDeath", false);
        AnyAction(sm, st["Death_Left"],     -1, "TriggerDeath", false);
        AnyAction(sm, st["HeavyHit_Right"],  1, "TriggerHeavyHit", true);
        AnyAction(sm, st["HeavyHit_Left"],  -1, "TriggerHeavyHit", true);
        AnyAction(sm, st["Hit_Right"],       1, "TriggerHit", true);
        AnyAction(sm, st["Hit_Left"],       -1, "TriggerHit", true);
        AnyAction(sm, st["Dodge_Right"],     1, "TriggerDodge", true);
        AnyAction(sm, st["Dodge_Left"],     -1, "TriggerDodge", true);
        AnyAction(sm, st["Jump_Right"],      1, "TriggerJump", true);
        AnyAction(sm, st["Jump_Left"],      -1, "TriggerJump", true);
        AnyAction(sm, st["Slash_Right"],     1, "TriggerSlash", true);
        AnyAction(sm, st["Slash_Left"],     -1, "TriggerSlash", true);
        AnyAction(sm, st["LightAttack_Right"], 1, "TriggerLightAttack", true);
        AnyAction(sm, st["LightAttack_Left"], -1, "TriggerLightAttack", true);

        // —— 动作播完（Exit Time）→ 按当前 Dir 落到对应朝向 Idle；Death 无出口（终态定格）——
        string[] recoverable = { "Jump", "Slash", "Hit", "HeavyHit", "Dodge", "LightAttack" };
        foreach (var a in recoverable)
        {
            ExitToDir(st[a + "_Right"], st["Idle_Right"], 1);
            ExitToDir(st[a + "_Right"], st["Idle_Left"], -1);
            ExitToDir(st[a + "_Left"],  st["Idle_Left"], -1);
            ExitToDir(st[a + "_Left"],  st["Idle_Right"], 1);
        }

        // —— 挥剑可被移动打断（攻击中转向走/跑 = 最新输入优先；Run 条件更具体，先于 Walk 添加）——
        Go(st["Slash_Right"], st["Run_Right"],  Blend, ("IsWalk", true), ("IsRun", true),  ("Dir", 1));
        Go(st["Slash_Right"], st["Walk_Right"], Blend, ("IsWalk", true), ("IsRun", false), ("Dir", 1));
        Go(st["Slash_Left"],  st["Run_Left"],   Blend, ("IsWalk", true), ("IsRun", true),  ("Dir", -1));
        Go(st["Slash_Left"],  st["Walk_Left"],  Blend, ("IsWalk", true), ("IsRun", false), ("Dir", -1));

        // —— 轻攻击同样可被移动打断 ——
        Go(st["LightAttack_Right"], st["Run_Right"],  Blend, ("IsWalk", true), ("IsRun", true),  ("Dir", 1));
        Go(st["LightAttack_Right"], st["Walk_Right"], Blend, ("IsWalk", true), ("IsRun", false), ("Dir", 1));
        Go(st["LightAttack_Left"],  st["Run_Left"],   Blend, ("IsWalk", true), ("IsRun", true),  ("Dir", -1));
        Go(st["LightAttack_Left"],  st["Walk_Left"],  Blend, ("IsWalk", true), ("IsRun", false), ("Dir", -1));

        // —— 地面 8 状态之间的转换 ——
        string[] idleLike = { "Idle_Right", "Idle_Left", "Idle_Relax_Right", "Idle_Relax_Left" };
        string dirR = "Idle_Right", dirL = "Idle_Left";

        foreach (var g in idleLike)
        {
            // Idle / Relax → 走动（朝向由 Dir 决定）
            Go(st[g], st["Walk_Right"], Blend, ("IsWalk", true), ("Dir", 1));
            Go(st[g], st["Walk_Left"],  Blend, ("IsWalk", true), ("Dir", -1));
        }

        // 静止 2 秒 → Relax（保持同朝向）
        Go(st["Idle_Right"], st["Idle_Relax_Right"], Blend, ("IdleTimer>", 2f), ("Dir", 1));
        Go(st["Idle_Left"],  st["Idle_Relax_Left"],  Blend, ("IdleTimer>", 2f), ("Dir", -1));
        // 一旦有输入（Timer 被脚本清零）→ 回到普通 Idle
        Go(st["Idle_Relax_Right"], st["Idle_Right"], Blend, ("IdleTimer<", 0.05f));
        Go(st["Idle_Relax_Left"],  st["Idle_Left"],  Blend, ("IdleTimer<", 0.05f));

        // 走动 / 跑动 → 跑动（Shift）
        Go(st["Walk_Right"], st["Run_Right"], Blend, ("IsRun", true), ("Dir", 1));
        Go(st["Walk_Left"],  st["Run_Left"],  Blend, ("IsRun", true), ("Dir", -1));
        // 跑动 → 走动（松 Shift）
        Go(st["Run_Right"], st["Walk_Right"], Blend, ("IsRun", false));
        Go(st["Run_Left"],  st["Walk_Left"],  Blend, ("IsRun", false));

        // 移动中换向（即时切到另一方向的同动作，先于其他转换）
        Go(st["Walk_Right"], st["Walk_Left"], Blend, ("Dir", -1));
        Go(st["Walk_Left"],  st["Walk_Right"], Blend, ("Dir", 1));
        Go(st["Run_Right"],  st["Run_Left"], Blend, ("Dir", -1));
        Go(st["Run_Left"],   st["Run_Right"], Blend, ("Dir", 1));

        // 停下 → Idle（双向保险，实际停下时 Dir 必为当前朝向）
        Go(st["Walk_Right"], st[dirR], Blend, ("IsWalk", false), ("Dir", 1));
        Go(st["Walk_Right"], st[dirL], Blend, ("IsWalk", false), ("Dir", -1));
        Go(st["Walk_Left"],  st[dirL], Blend, ("IsWalk", false), ("Dir", -1));
        Go(st["Walk_Left"],  st[dirR], Blend, ("IsWalk", false), ("Dir", 1));
        Go(st["Run_Right"],  st[dirR], Blend, ("IsWalk", false), ("Dir", 1));
        Go(st["Run_Right"],  st[dirL], Blend, ("IsWalk", false), ("Dir", -1));
        Go(st["Run_Left"],   st[dirL], Blend, ("IsWalk", false), ("Dir", -1));
        Go(st["Run_Left"],   st[dirR], Blend, ("IsWalk", false), ("Dir", 1));

        EditorUtility.SetDirty(ctrl);
    }

    /// <summary>
    /// Any State → 动作状态：Trigger 被消费即跳转，且不可自转；朝向由 Dir(Int) 精确匹配。
    /// aliveOnly=true 时追加 IfNot(IsDead) 条件，保证死亡终态不会被任何其他动作抢走。
    /// </summary>
    internal static void AnyAction(AnimatorStateMachine sm, AnimatorState to, int dir, string trigger, bool aliveOnly)
    {
        var t = sm.AddAnyStateTransition(to);
        t.canTransitionToSelf = false;
        t.hasExitTime = false;
        t.duration = 0.02f;
        t.AddCondition(AnimatorConditionMode.If, 0f, trigger);
        t.AddCondition(AnimatorConditionMode.Equals, dir, "Dir");
        if (aliveOnly) t.AddCondition(AnimatorConditionMode.IfNot, 0f, "IsDead");
    }

    /// <summary>动作播完 → 按当时 Dir 落到指定朝向的 Idle（无融合，直接落地）。</summary>
    internal static void ExitToDir(AnimatorState from, AnimatorState to, int dir)
    {
        var t = from.AddTransition(to);
        t.hasExitTime = true;
        t.exitTime = 1f;
        t.duration = 0f;
        t.AddCondition(AnimatorConditionMode.Equals, dir, "Dir");
    }

    /// <summary>
    /// 通用条件转换。条件元组 (参数名, 值)：
    ///   bool 值      → If / IfNot
    ///   ("Dir",  ±1) → Int Equals
    ///   ("IdleTimer>", 2f) / ("IdleTimer<", 0.05f) → Float Greater / Less
    /// </summary>
    internal static void Go(AnimatorState from, AnimatorState to, float duration, params (string key, object val)[] conds)
    {
        var t = from.AddTransition(to);
        t.hasExitTime = false;
        t.duration = duration;
        foreach (var c in conds)
        {
            if (c.key == "IdleTimer>")
                t.AddCondition(AnimatorConditionMode.Greater, (float)c.val, "IdleTimer");
            else if (c.key == "IdleTimer<")
                t.AddCondition(AnimatorConditionMode.Less, (float)c.val, "IdleTimer");
            else if (c.key == "Dir")
                t.AddCondition(AnimatorConditionMode.Equals, (int)c.val, "Dir");
            else if (c.val is bool b)
                t.AddCondition(b ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot, 0f, c.key);
        }
    }
}
