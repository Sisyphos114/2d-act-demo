using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 臭企鹅 NPC 一键部署（幂等可重跑）：
/// 素材 Assets/Art/Enemy/臭企鹅/{Idle1,Idle2,Walk,Run,Roar,Hypno}{Right,Left}.png
/// （512×512 格；右向为源表，左向为逐格镜像翻转版 —— 只翻转不反序；
///   Run / Roar / Hypno 三套由 PenguinSpritePipeline/newact_build.py 先在纹理空间
///   归一化到 Idle1 的体型（脚底 F=127、头内切圆 R≈51），因此本脚本对它们不做任何缩放）
///   1. 切片 12 张表（512 格、PPU 128 —— 角色高约 246px 与主角 idle 完全同尺寸；
///      Point / 无压缩 / 无 mipmap / maxSize 8192，表宽超默认 2048 会压碎错位）
///   2. 生成 12 个 Clip（15fps）：Idle1/Idle2/Walk/Run 循环，Roar/Hypno 单次
///   3. 建 Assets/Animators/PenguinNPC.controller：Int 参数 Action(0待机1/1待机2/2走路/
///      3飞踢/4奔跑/5战吼/6催眠) + Dir(1右/-1左)，12 状态；
///      每状态出 (状态数-1) 条瞬时条件转换（目标唯一 (Action,Dir) 组合，互斥无歧义）
///   4. 部署到 SampleScene：父节点 NPCs 下 3 个 NPC；并给 Hero 挂 PlayerStatusSim（血量存根）
///      与 CombatSimDebug（数字键 1~5 模拟战斗），详见 CombatSimDebug
/// 菜单：Tools / 部署臭企鹅NPC
/// </summary>
public static class PenguinNPCSetup
{
    private const string ArtRoot = "Assets/Art/Enemy/臭企鹅";
    private const string AnimDir = "Assets/Animations";
    private const string ControllerPath = "Assets/Animators/PenguinNPC.controller";
    private const string ScenePath = "Assets/Scenes/SampleScene.unity";
    private const string BossPrefabPath = "Assets/Prefabs/PenguinBoss.prefab";

    private const int Cell = 512;
    private const int Cols = 5;
    private const float Ppu = 128f;   // 角色 246px 高与主角同源尺寸，沿用项目统一 PPU

    /// <summary>
    /// 一张精灵表的完整描述。
    ///   tex/prefix : Assets/Art/Enemy/臭企鹅/{tex}.png，切片名 {prefix}_01..{frames}
    ///   clip/state : 生成的 Clip 与控制器状态名
    ///   cols       : 每行格数（Hypno 是 14 列，其余 5 列）
    ///   cellW/H    : 单格像素（Hypno/FlyingKick 之外都是 512x512）
    ///   frames     : 有效帧数 = 要切的格数（在网格里按行优先取前 frames 格）
    ///   feetPx     : 站姿帧脚底到格底的距离 → pivot_y = (feetPx + PPU) / cellH
    ///   loop       : Clip 是否循环（Idle/Walk/Run 循环；Kick/Roar/Hypno 单次后停在末帧）
    ///   action/dir : 控制器状态对应的 (Action, Dir) 条件值
    /// </summary>
    private struct SheetDef
    {
        public string tex, prefix, clip, state;
        public int cols, cellW, cellH, frames;
        public float feetPx;
        public bool loop;
        public int action, dir;

        public SheetDef(string tex, string clip, string state, int cols, int cellW, int cellH,
                        int frames, float feetPx, bool loop, int action, int dir)
        {
            this.tex = tex; this.prefix = tex; this.clip = clip; this.state = state;
            this.cols = cols; this.cellW = cellW; this.cellH = cellH; this.frames = frames;
            this.feetPx = feetPx; this.loop = loop; this.action = action; this.dir = dir;
        }
    }

    // 顺序无关；同名 rewrite 幂等。Run/Roar/Hypno 的 PNG 已由 newact_build.py 归一化到 Idle1 体型。
    private static readonly SheetDef[] Sheets =
    {
        new SheetDef("Idle1Right", "Penguin_Idle1_Right", "Idle1_Right", 5, Cell, Cell, 50, 127f, true,  0,  1),
        new SheetDef("Idle1Left",  "Penguin_Idle1_Left",  "Idle1_Left",  5, Cell, Cell, 50, 127f, true,  0, -1),
        new SheetDef("Idle2Right", "Penguin_Idle2_Right", "Idle2_Right", 5, Cell, Cell, 50, 124f, true,  1,  1),
        new SheetDef("Idle2Left",  "Penguin_Idle2_Left",  "Idle2_Left",  5, Cell, Cell, 50, 124f, true,  1, -1),
        new SheetDef("WalkRight",  "Penguin_Walk_Right",  "Walk_Right",  5, Cell, Cell, 21, 123f, true,  2,  1),
        new SheetDef("WalkLeft",   "Penguin_Walk_Left",   "Walk_Left",   5, Cell, Cell, 21, 123f, true,  2, -1),

        // ★ 2026-10-17 新增三套动作（纹理已归一化 → feetPx 统一 127，与 Idle1 完全一致）
        new SheetDef("RunRight",   "Penguin_Run_Right",   "Run_Right",   5, Cell, Cell, 40, 127f, true,  4,  1),
        new SheetDef("RunLeft",    "Penguin_Run_Left",    "Run_Left",    5, Cell, Cell, 40, 127f, true,  4, -1),
        new SheetDef("RoarRight",  "Penguin_Roar_Right",  "Roar_Right",  5, Cell, Cell, 50, 127f, false, 5,  1),
        new SheetDef("RoarLeft",   "Penguin_Roar_Left",   "Roar_Left",   5, Cell, Cell, 50, 127f, false, 5, -1),
        new SheetDef("HypnoRight", "Penguin_Hypno_Right", "Hypno_Right", 14, Cell, Cell, 75, 127f, false, 6,  1),
        new SheetDef("HypnoLeft",  "Penguin_Hypno_Left",  "Hypno_Left",  14, Cell, Cell, 75, 127f, false, 6, -1),
        // 哭泣（悲伤 debuff，残血反打；cry_build.py 归一化 → feetPx 127，60 帧单次 4.0s）
        // 细节接线见 PenguinCrySetup（Tools/臭企鹅/3 - 导入哭泣动画），这里登记是为了重跑本脚本时不被清理
        new SheetDef("CryRight",   "Penguin_Cry_Right",   "Cry_Right",   5, Cell, Cell, 60, 127f, false, 8,  1),
        new SheetDef("CryLeft",    "Penguin_Cry_Left",    "Cry_Left",    5, Cell, Cell, 60, 127f, false, 8, -1),

        // 疑惑 / 受击（alert_hurt_build.py 归一化 → feetPx 127；4 列布局，不是 5 列）
        // 细节接线见 PenguinAlertHurtSetup（Tools/臭企鹅/5 - 导入疑惑与受击动作），这里登记是为了重跑本脚本时不被清理
        new SheetDef("AlertRight", "Penguin_Alert_Right", "Alert_Right", 4, Cell, Cell, 24, 127f, false, 9,  1),
        new SheetDef("AlertLeft",  "Penguin_Alert_Left",  "Alert_Left",  4, Cell, Cell, 24, 127f, false, 9, -1),
        new SheetDef("HurtRight",  "Penguin_Hurt_Right",  "Hurt_Right",  4, Cell, Cell, 16, 127f, false, 10,  1),
        new SheetDef("HurtLeft",   "Penguin_Hurt_Left",   "Hurt_Left",   4, Cell, Cell, 16, 127f, false, 10, -1),

        // 飞踢（格 768x512、脚底 F=130，与 newkick_build.py 产出的 meta 完全一致；
        // 纳入本表后切片/Clip/状态都由这一张表驱动，不会再出现两套脚本互相覆盖）
        new SheetDef("FlyingKickRight", "Penguin_Kick_Right", "Kick_Right", 5, 768, Cell, 40, 130f, false, 3,  1),
        new SheetDef("FlyingKickLeft",  "Penguin_Kick_Left",  "Kick_Left",  5, 768, Cell, 40, 130f, false, 3, -1),
    };

    // (场景物体名, 初始切片前缀, x, 贴地用 feetPx, Action, Dir)
    private static readonly (string name, string prefix, float x, float feetPx, int action, int dir)[] Npcs =
    {
        ("企鹅NPC_待机1", "Idle1Right",  4f, 127f, 0,  1),
        ("企鹅NPC_待机2", "Idle2Left",  -4f, 124f, 1, -1),
        ("企鹅NPC_走路",  "WalkRight",   7f, 123f, 2,  1),
    };

    // ============================================================
    // 臭企鹅 Boss prefab（2026-10-23）
    //
    // 为什么要单独一个入口：`Tools/部署臭企鹅NPC` 是**直接往当前场景塞 3 个装饰用 NPC**
    // （坐标写死 x=-4/7，在 World_Demo 里是虚空，一进 Play 就掉图）。
    // 现在要把臭企鹅当 Boss 放进城镇，需要的是 **prefab**，由
    // `Tools/敌人/9 - 放置世界怪物（幂等）` 统一摆位。
    //
    // 复用同一个文件里的切片 / controller 构建，保证和已有 NPC 用同一套图与状态机。
    // ============================================================
    [MenuItem("Tools/敌人/11 - 生成臭企鹅 Boss prefab（幂等）", false, 11)]
    public static void BuildBossPrefab()
    {
        SliceSheets();
        AssetDatabase.Refresh();
        var clips = new System.Collections.Generic.Dictionary<string, AnimationClip>();
        foreach (var sh in Sheets)
        {
            var clip = BuildClip($"{ArtRoot}/{sh.tex}.png", sh.prefix, sh.clip, sh.frames, sh.loop);
            if (clip == null) { Debug.LogError("[PenguinBoss] clip 构建失败：" + sh.clip); return; }
            clips[sh.clip] = clip;
        }
        var ctrl = BuildController(clips);
        if (ctrl == null) { Debug.LogError("[PenguinBoss] controller 构建失败"); return; }

        // prefab 缩略图：取 Idle1Right 表的第一帧
        Sprite firstSprite = null;
        Object[] idleAssets = AssetDatabase.LoadAllAssetsAtPath(ArtRoot + "/Idle1Right.png");
        for (int i = 0; i < idleAssets.Length; i++)
        {
            var sp = idleAssets[i] as Sprite;
            if (sp != null) { firstSprite = sp; break; }
        }
        if (firstSprite == null) Debug.LogWarning("[PenguinBoss] 没取到 Idle1Right 第一帧，prefab 缩略图会是空的");

        GameObject root = new GameObject("PenguinBoss");

        SpriteRenderer sr = root.AddComponent<SpriteRenderer>();
        sr.sprite = firstSprite;
        sr.sortingLayerName = "Gameplay";
        sr.sortingOrder = 1;

        Animator anim = root.AddComponent<Animator>();
        anim.runtimeAnimatorController = ctrl;

        // ⚠️ 体型是这个组件在管：`PenguinNPC.Apply()` 每次 SetAction 都会写
        //    localScale = baseScale × ActionNormalizeScale[action]，
        //    所以**不许手填 transform.localScale**，也不许调 SetScaleKeepFeet —— 一进 Play
        //    就会被这里覆盖回去。baseScale 必须 = 体型表算出来的 scale（body_scale.py 真源）。
        PenguinNPC npc = root.AddComponent<PenguinNPC>();
        float bodyScale = LookupBodyScale(BossPrefabPath);
        if (bodyScale > 0f)
        {
            npc.baseScale = bodyScale;
            npc.SetAction(PenguinNPC.ActionId.Idle1);   // 顺便把 localScale 写成 baseScale 的值
        }

        // PenguinNPCAI 的 Awake 里 GetComponent<BoxCollider2D>()，必须是 Box 不是 Capsule。
        // 尺寸不手填，交给 ActorRig 按贴图 alpha 拟合（项目硬规矩：不许手填碰撞箱）。
        BoxCollider2D col = root.AddComponent<BoxCollider2D>();
        string colInfo;
        if (!ActorRig.Fit(root, out colInfo))
        {
            Debug.LogWarning("[PenguinBoss] 碰撞箱拟合失败（" + colInfo + "），回退手工占位值");
            col.size = new Vector2(1.10f, 1.90f);
            col.offset = new Vector2(0f, -0.05f);
        }

        Rigidbody2D rb = root.AddComponent<Rigidbody2D>();
        rb.gravityScale = 4.5f;
        rb.freezeRotation = true;
        rb.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
        rb.interpolation = RigidbodyInterpolation2D.Interpolate;

        EnemyHealth hp = root.AddComponent<EnemyHealth>();
        hp.maxHp = 400f;                    // Boss 级（掠夺者精英 240）
        hp.hp = hp.maxHp;                   // EnemyHealth 默认 100，不写会开局就残血
        hp.displayName = "臭企鹅";
        hp.showTopBar = true;               // ← BossBarUI 只显示 showTopBar 的敌人

        PenguinNPCAI ai = root.AddComponent<PenguinNPCAI>();
        int gm = LayerMask.GetMask("Ground");
        ai.groundMask = gm == 0 ? 1 : gm;   // 默认 Everything 会把自己和玩家一起射中
        // 飞踢地面速度线：和 SampleScene 里的 3 只 NPC 同一套表现
        ai.kickSpeedLinePrefab =
            AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/KickSpeedLine.prefab");

        bool exists = AssetDatabase.LoadAssetAtPath<GameObject>(BossPrefabPath) != null;
        PrefabUtility.SaveAsPrefabAsset(root, BossPrefabPath);
        Object.DestroyImmediate(root);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Debug.Log("[PenguinBoss] prefab " + (exists ? "已更新" : "已新建") + "：" + BossPrefabPath
            + "\n  HP " + hp.maxHp + " / showTopBar / Gameplay order 1 / groundMask=Ground"
            + "\n  体型 scale=" + (bodyScale > 0f ? bodyScale.ToString("0.0000") : "（没读表，沿用默认值）")
            + " → PenguinNPC.baseScale（运行时由 PenguinNPC 写入 localScale）"
            + "\n  碰撞箱 " + colInfo
            + "\n  controller 状态 " + ctrl.layers[0].stateMachine.states.Length);
    }

    /// <summary>
    /// 从体型表（`Tools/pipeline/actor_scale.txt`，由 body_scale.py --sync 生成）里按 prefab 路径取 scale。
    /// 手填 baseScale 一定会踩这两个坑（这类「改 prefab 字段不生效」的坑项目里已踩三次）：
    ///   ① 和 `Tools/敌人/4`（ActorScale 的 true source）对不上 → 编辑期与运行期尺寸不一致，
    ///      一按 Play 企鹅突然变大/变小，看着像随机 bug；
    ///   ② 下次重跑 ActorScale 又会被覆盖回去，改的人不知道自己改了个临时值。
    /// 所以 baseScale 的唯一真源是这张表，这里只负责搬运。
    /// </summary>
    private static float LookupBodyScale(string prefabPath)
    {
        ActorScale.Reload();
        ActorScale.Row row = ActorScale.FindByPrefab(prefabPath);
        if (row != null && row.scale > 0f) return row.scale;

        Debug.LogWarning("[PenguinBoss] 体型表里没有 " + prefabPath
            + "（先跑 body_scale.py --sync 并确保 actor_scale.json 里臭企鹅的 enabled=true），"
            + "沿用 PenguinNPC 的默认 baseScale");
        return 0f;
    }

    [MenuItem("Tools/部署臭企鹅NPC")]
    public static void Setup()
    {
        SliceSheets();
        AssetDatabase.Refresh();

        var clips = new System.Collections.Generic.Dictionary<string, AnimationClip>();
        foreach (var s in Sheets)
        {
            var clip = BuildClip($"{ArtRoot}/{s.tex}.png", s.prefix, s.clip, s.frames, s.loop);
            if (clip == null) return;
            clips[s.clip] = clip;
        }

        var ctrl = BuildController(clips);
        if (ctrl == null) return;

        DeployScene(ctrl);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log($"[PenguinNPC] 部署完成：{Sheets.Length} 张表切片(PPU128)、{Sheets.Length} 个 Clip(15fps，Idle/Walk/Run 循环、Roar/Hypno 单次)、PenguinNPC.controller(Action+Dir/{Sheets.Length}状态)、场景 NPCs/ 下 3 个 NPC，并给 Hero 挂上 PlayerStatusSim + CombatSimDebug。按 Play 后用数字键 1~5 模拟战斗（见 CombatSimDebug）。");
    }

    // ----------------------------------------------------------------
    // 切片（导入设置对齐 StrikeActionSetup：Point/无压缩/无mipmap）
    // ----------------------------------------------------------------
    private static void SliceSheets()
    {
        foreach (var s in Sheets)
        {
            string path = $"{ArtRoot}/{s.tex}.png";
            var ti = (TextureImporter)AssetImporter.GetAtPath(path);
            ti.textureType = TextureImporterType.Sprite;
            ti.spriteImportMode = SpriteImportMode.Multiple;
            ti.spritePixelsPerUnit = Ppu;
            ti.filterMode = FilterMode.Point;
            ti.textureCompression = TextureImporterCompression.Uncompressed;
            ti.mipmapEnabled = false;
            ti.maxTextureSize = 8192; // idle 表高 5120、Hypno 表宽 7168，默认 2048 会被压碎

            int rows = (s.frames + s.cols - 1) / s.cols; // 按行优先切前 frames 格
            int sheetH = rows * s.cellH;
            float pivotY = (s.feetPx + Ppu) / s.cellH;   // 脚底对齐碰撞盒底面（碰撞盒半高 = PPU/2 px）
            var metas = new SpriteMetaData[s.frames];
            for (int i = 0; i < s.frames; i++)
            {
                int col = i % s.cols;
                int rowTopDown = i / s.cols;
                int unityY = sheetH - s.cellH - rowTopDown * s.cellH; // Unity 原点在左下，翻转 Y

                metas[i] = new SpriteMetaData
                {
                    name = string.Format("{0}_{1:00}", s.prefix, i + 1),
                    rect = new Rect(col * s.cellW, unityY, s.cellW, s.cellH),
                    alignment = (int)SpriteAlignment.Center,
                    pivot = new Vector2(0.5f, pivotY)
                };
            }
            ti.spritesheet = metas;
            ti.SaveAndReimport();
        }
    }

    // ----------------------------------------------------------------
    // Clip（删旧重建保证幂等；循环/单次由 SheetDef.loop 决定）
    // ----------------------------------------------------------------
    private static AnimationClip BuildClip(string texPath, string prefix, string clipName, int frames, bool loop)
    {
        string clipPath = $"{AnimDir}/{clipName}.anim";
        if (AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath) != null)
            AssetDatabase.DeleteAsset(clipPath);

        var sprites = HeroAssetBuilder.LoadSprites(texPath, prefix, frames);
        for (int i = 0; i < frames; i++)
        {
            if (sprites[i] != null) continue;
            Debug.LogError($"[PenguinNPC] {texPath} 缺少切片 {prefix}_{i + 1:00}，中止（请检查切片是否成功）");
            return null;
        }

        return HeroAssetBuilder.CreateClip(clipName, sprites, loop, null);
    }

    // ----------------------------------------------------------------
    // 控制器（幂等）：12 状态，任意两状态间以目标唯一的 (Action,Dir) 组合互斥转换
    // ----------------------------------------------------------------
    private static AnimatorController BuildController(System.Collections.Generic.Dictionary<string, AnimationClip> clips)
    {
        var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        if (ctrl == null)
            ctrl = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);

        EnsureIntParam(ctrl, "Action", 0);
        EnsureIntParam(ctrl, "Dir", 1);

        var sm = ctrl.layers[0].stateMachine;

        // 状态表直接由 Sheets 派生，避免两张表漂移（新增动作只需要改 Sheets）
        var defs = new (string state, string clip, int action, int dir)[Sheets.Length];
        for (int i = 0; i < Sheets.Length; i++)
            defs[i] = (Sheets[i].state, Sheets[i].clip, Sheets[i].action, Sheets[i].dir);

        var map = new System.Collections.Generic.Dictionary<string, AnimatorState>();
        foreach (var d in defs)
            map[d.state] = GetOrAddState(sm, d.state, clips[d.clip]);

        sm.defaultState = map["Idle1_Right"];

        const float blend = 0.06f;
        foreach (var from in defs)
        {
            foreach (var to in defs)
            {
                if (from.state == to.state) continue;
                TryAdd(map[from.state], map[to.state], blend,
                    ("Action", to.action), ("Dir", to.dir));
            }
        }

        // 已废弃状态清理：只保留 Sheets 里声明的状态（旧版本残留的状态会让 AnyState 转换打架）。
        // 例外：Death_* 由 PenguinDeathSetup 单独管理（死亡只取原表的第 5~34 帧，无法用本表的
        // frames 字段表达），重跑本脚本时不要把它清掉。
        for (int i = sm.states.Length - 1; i >= 0; i--)
        {
            var st = sm.states[i].state;
            bool keep = st.name.StartsWith("Death_");
            foreach (var d in defs) if (d.state == st.name) { keep = true; break; }
            if (!keep) sm.RemoveState(st);
        }

        EditorUtility.SetDirty(ctrl);
        return ctrl;
    }

    private static void EnsureIntParam(AnimatorController ctrl, string name, int def)
    {
        foreach (var p in ctrl.parameters)
            if (p.name == name) return;
        ctrl.AddParameter(new AnimatorControllerParameter
        {
            name = name,
            type = AnimatorControllerParameterType.Int,
            defaultInt = def
        });
    }

    private static AnimatorState GetOrAddState(AnimatorStateMachine sm, string name, Motion motion)
    {
        foreach (var s in sm.states)
        {
            if (s.state.name != name) continue;
            s.state.motion = motion; // Clip 删旧重建过，每次都重新指上
            return s.state;
        }
        var st = sm.AddState(name);
        st.motion = motion;
        return st;
    }

    /// <summary>from → to 转换不存在时才添加（幂等）；条件为 Int 相等元组。</summary>
    private static void TryAdd(AnimatorState from, AnimatorState to, float duration,
        params (string key, int val)[] conds)
    {
        foreach (var t in from.transitions)
            if (t.destinationState == to) return;
        var t2 = from.AddTransition(to);
        t2.hasExitTime = false;
        t2.duration = duration;
        foreach (var c in conds)
            t2.AddCondition(AnimatorConditionMode.Equals, c.val, c.key);
    }

    // ----------------------------------------------------------------
    // 场景部署（幂等）：NPCs/ 下 3 个物体，贴地、同 Hero 层级排序
    // ----------------------------------------------------------------
    private static void DeployScene(AnimatorController ctrl)
    {
        var scene = EditorSceneManager.GetActiveScene();
        if (System.IO.Path.GetFileNameWithoutExtension(scene.path) != "SampleScene")
            scene = EditorSceneManager.OpenScene(ScenePath);

        var parent = GameObject.Find("NPCs");
        if (parent == null) parent = new GameObject("NPCs");

        foreach (var d in Npcs)
        {
            GameObject go;
            var t = parent.transform.Find(d.name);
            if (t != null)
            {
                go = t.gameObject;
            }
            else
            {
                var stray = GameObject.Find(d.name); // 兼容上次失败运行残留在根级的同名物体
                go = stray != null ? stray : new GameObject(d.name);
                go.transform.SetParent(parent.transform, false);
            }

            // 贴地：优先向下射线吸附 Ground 层地表（适配重画后的水域+平台地图），
            // 射不到则回退旧测试地面顶 y=0.5。
            // Center pivot 原点在格中心（距格底 256px）、脚底距格底 feetPx
            // → 原点应高于地表 (256-feetPx)/128
            float surface = GroundSurfaceY(d.x);
            float y = surface + (256f - d.feetPx) / Ppu;
            go.transform.position = new Vector3(d.x, y, 0f);

            // 注意：Unity 伪 null —— GetComponent 缺组件时编辑器下返回"引用非空但 ==null"的
            // 包装对象，?? / ?. 运算符按引用比较会错拿伪 null（实测导致部署中断），
            // 必须用重载的 == null 判断后再 AddComponent
            var sr = go.GetComponent<SpriteRenderer>();
            if (sr == null) sr = go.AddComponent<SpriteRenderer>();
            var sprites = HeroAssetBuilder.LoadSprites($"{ArtRoot}/{d.prefix}.png", d.prefix, FrameCountOf(d.prefix));
            sr.sprite = sprites[0];
            sr.sortingOrder = 1; // 与 Hero 同层（MidScene=0 之上）

            var anim = go.GetComponent<Animator>();
            if (anim == null) anim = go.AddComponent<Animator>();
            anim.runtimeAnimatorController = ctrl;

            var npc = go.GetComponent<PenguinNPC>();
            if (npc == null) npc = go.AddComponent<PenguinNPC>();
            npc.action = (PenguinNPC.ActionId)d.action;
            npc.dir = d.dir;
            EditorUtility.SetDirty(npc);
        }

        // ---- Hero 侧：挂战斗模拟存根 ----
        // 主角血量 / 攻击 / 死亡还没实现，先用 PlayerStatusSim 提供「血量 + 击倒」两个状态，
        // 由 CombatSimDebug 的数字键注入伤害事件，好让战吼 / 催眠的触发条件能被验证。
        // 真正的战斗系统上线后：删掉 CombatSimDebug，把伤害接到 PlayerStatusSim.TakeDamage 即可。
        var hero = GameObject.FindGameObjectWithTag("Player");
        if (hero == null)
        {
            Debug.LogWarning("[PenguinNPC] 场景里没有 Tag=Player 的物体：跳过 PlayerStatusSim 挂载，" +
                             "企鹅的催眠分支会退化为「读不到玩家血量 → 不触发」。");
        }
        else
        {
            if (hero.GetComponent<PlayerStatusSim>() == null) hero.AddComponent<PlayerStatusSim>();
            if (hero.GetComponent<CombatSimDebug>() == null) hero.AddComponent<CombatSimDebug>();
            Debug.Log($"[PenguinNPC] 已确保 Hero({hero.name}) 挂上 PlayerStatusSim + CombatSimDebug");
        }

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveOpenScenes();
    }

    /// <summary>x 处正下方 Ground 层地表高度；射不到（水面等无碰撞区域）回退 0.5 并警告。</summary>
    private static float GroundSurfaceY(float x)
    {
        bool oldTriggers = Physics2D.queriesHitTriggers;
        Physics2D.queriesHitTriggers = false; // 排除水面等触发器
        var hit = Physics2D.Raycast(new Vector2(x, 12f), Vector2.down, 40f, LayerMask.GetMask("Ground"));
        Physics2D.queriesHitTriggers = oldTriggers;
        if (hit.collider != null) return hit.point.y;
        Debug.LogWarning($"[PenguinNPC] x={x} 正下方未检测到 Ground 层碰撞体，该 NPC 回退到旧测试地面高度 y=0.5（若悬空/落水，告诉我想要的站位坐标）");
        return 0.5f;
    }

    private static int FrameCountOf(string prefix)
    {
        foreach (var s in Sheets)
            if (s.prefix == prefix) return s.frames;
        return 0;
    }
}
