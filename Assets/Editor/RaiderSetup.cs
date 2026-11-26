using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.U2D;
using UnityEditor.U2D.Sprites;
using UnityEngine;

/// <summary>
/// 掠夺者（精英敌人）一键装配（幂等可重跑）：outbox 素材 → Unity 切片 → Clip → Controller → Prefab。
///
/// 结构完全参照 Assets/Editor/GoblinSetup.cs（同一套 Action/Dir 约定、同一套 pivot 约定），
/// 只把动作表换成 8 个（Idle/Walk/Attack1/Attack2/Attack3/Hurt/Stagger/Death）。
///
/// 数据源（唯一真源）：
///   Enemy/_outbox/掠夺者/&lt;动作&gt;/build.json   ← extract.py 写的实际网格 / 帧数 / feet_px
///   Enemy/_outbox/掠夺者/&lt;动作&gt;/sheet_R.png  → Assets/Art/Enemy/掠夺者/&lt;动作&gt;Right.png
/// pivot 约定：pivot_y = (feet_px + PPU) / cellH（脚底对齐碰撞盒底面），Custom 对齐。
///
/// 三个「不要手填」：
///   · 排序层  → ActorSorting.LayerName / ActorSorting.DefaultOrder
///   · 碰撞箱  → ActorRig.Fit（按贴图 alpha 拟合，盒底=脚底、宽度=躯干核心）
///   · 体型    → ActorScale.FindByActor(go.name)（bodyType=large → 1.15x，保持脚底高度）
///
/// 菜单：
///   Tools/掠夺者/1 - 装配（切片 + Clip + Controller + Prefab）
///   Tools/掠夺者/2 - 自检（帧数 / 时长 / 状态机进出边）
/// </summary>
public static class RaiderSetup
{
    private const string Role = "掠夺者";
    private const string ArtRoot = "Assets/Art/Enemy/掠夺者";
    private const string AnimDir = "Assets/Animations";
    private const string ControllerPath = "Assets/Animators/Raider.controller";
    private const string PrefabPath = "Assets/Prefabs/Raider.prefab";

    private const int Cell = 512;
    private const float Ppu = 128f;
    private const float SampleFps = 15f;

    /// <summary>一套动作：动作名 / ActionId / 是否循环 / 控制器里的 Y 摆位。</summary>
    private struct ActDef
    {
        public string name;
        public int action;
        public bool loop;
        public float y;
    }

    private static readonly ActDef[] Acts =
    {
        new ActDef { name = "Idle",    action = 0, loop = true,  y = -220f  },
        new ActDef { name = "Walk",    action = 1, loop = true,  y = -560f  },
        new ActDef { name = "Attack1", action = 2, loop = false, y = -900f  },
        new ActDef { name = "Attack2", action = 3, loop = false, y = -1240f },
        new ActDef { name = "Attack3", action = 4, loop = false, y = -1580f },
        new ActDef { name = "Hurt",    action = 5, loop = false, y = -1920f },
        new ActDef { name = "Stagger", action = 6, loop = false, y = -2260f },
        new ActDef { name = "Death",   action = 7, loop = false, y = -2600f },
        new ActDef { name = "Backstep", action = 8, loop = false, y = -2940f },   // 2026-10-25 新增：后撤步闪避（TryDodge 专用）
        new ActDef { name = "JumpSlam", action = 9, loop = false, y = -3280f },  // 2026-10-27 新增：跳跃突进（跳砸专用，水平/垂直位移由 RaiderBrain leap 驱动）
    };

    /// <summary>build.json 里的管线真实参数</summary>
    private class BuildMeta
    {
        public int frames, cols, rows, cellW, cellH, feetPx;
    }

    [MenuItem("Tools/掠夺者/1 - 装配（切片 + Clip + Controller + Prefab）", false, 11)]
    public static void RunAll()
    {
        EnsureArtFolder();
        var metas = ImportAndSlice();
        if (metas.Count == 0) { Debug.LogError("[Raider] outbox 里没有任何可用精灵表，中止装配"); return; }
        AssetDatabase.Refresh();

        var clips = BuildClips(metas);
        var ctrl = BuildController(clips);
        if (ctrl != null) BuildPrefab(ctrl, metas);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log("[Raider] 装配完成：" + metas.Count + " 套动作（切片 + Clip + Raider.controller + Raider.prefab）");

        // 重建 prefab 会把 AI Brain / EnemyPoise 等组件抹掉（2026-10-24 接入班实测），
        // 收尾必须补跑一次 AI 绑定，幂等。
        EnemyAIBind.BindAll();
    }

    private static void EnsureArtFolder()
    {
        if (!AssetDatabase.IsValidFolder("Assets/Art/Enemy")) AssetDatabase.CreateFolder("Assets/Art", "Enemy");
        if (!AssetDatabase.IsValidFolder(ArtRoot)) AssetDatabase.CreateFolder("Assets/Art/Enemy", Role);
        if (!AssetDatabase.IsValidFolder("Assets/Prefabs")) AssetDatabase.CreateFolder("Assets", "Prefabs");
        if (!AssetDatabase.IsValidFolder(AnimDir)) AssetDatabase.CreateFolder("Assets", "Animations");
        if (!AssetDatabase.IsValidFolder("Assets/Animators")) AssetDatabase.CreateFolder("Assets", "Animators");
    }

    // ============================================================
    // ① 拷表 + 切片
    // ============================================================
    private static Dictionary<string, BuildMeta> ImportAndSlice()
    {
        var result = new Dictionary<string, BuildMeta>();

        foreach (var a in Acts)
        {
            string srcDir = Path.Combine(Directory.GetCurrentDirectory(), "Enemy", "_outbox", Role, a.name);
            string buildJson = Path.Combine(srcDir, "build.json");
            if (!File.Exists(buildJson))
            {
                Debug.Log("[Raider] 跳过 " + a.name + "（还没有 build.json）");
                continue;
            }

            var meta = ParseBuildJson(File.ReadAllText(buildJson));
            if (meta == null || meta.frames <= 0)
            {
                Debug.LogError("[Raider] " + a.name + " 的 build.json 解析失败");
                continue;
            }

            bool any = false;
            foreach (string dir in new[] { "Right", "Left" })
            {
                string src = Path.Combine(srcDir, dir == "Right" ? "sheet_R.png" : "sheet_L.png");
                if (!File.Exists(src))
                {
                    Debug.LogError("[Raider] 缺 " + src);
                    continue;
                }
                string dst = ArtRoot + "/" + a.name + dir + ".png";
                File.Copy(src, dst, true);              // 覆盖同名文件 → GUID 不变，Clip 引用不断
                AssetDatabase.ImportAsset(dst, ImportAssetOptions.ForceUpdate);
                ApplyImport(dst);
                SliceGrid(dst, a.name + dir, meta);
                any = true;
            }

            if (any)
            {
                result[a.name] = meta;
                Debug.Log(string.Format("[Raider] {0}：{1} 帧 {2}×{3} 格，feet={4}px，pivot_y={5:0.000000}",
                    a.name, meta.frames, meta.cols, meta.rows, meta.feetPx,
                    (meta.feetPx + Ppu) / meta.cellH));
            }
        }
        return result;
    }

    private static BuildMeta ParseBuildJson(string json)
    {
        var m = new BuildMeta { cellW = Cell, cellH = Cell, feetPx = 127, cols = 5 };
        m.frames = ReadInt(json, "frames", 0);
        m.cols = ReadInt(json, "cols", 5);
        m.rows = ReadInt(json, "rows", 0);
        m.cellW = ReadInt(json, "cell_w", Cell);
        m.cellH = ReadInt(json, "cell_h", Cell);
        m.feetPx = ReadInt(json, "feet_px", 127);
        if (m.rows <= 0 && m.cols > 0) m.rows = (m.frames + m.cols - 1) / m.cols;
        return m;
    }

    private static int ReadInt(string json, string key, int fallback)
    {
        int i = json.IndexOf("\"" + key + "\"", System.StringComparison.Ordinal);
        if (i < 0) return fallback;
        int c = json.IndexOf(':', i);
        if (c < 0) return fallback;
        int j = c + 1;
        while (j < json.Length && (json[j] == ' ' || json[j] == '\t')) j++;
        int k = j;
        while (k < json.Length && (char.IsDigit(json[k]) || json[k] == '-')) k++;
        int v;
        return int.TryParse(json.Substring(j, k - j), out v) ? v : fallback;
    }

    private static void ApplyImport(string path)
    {
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti == null) return;
        ti.textureType = TextureImporterType.Sprite;
        ti.spriteImportMode = SpriteImportMode.Multiple;
        ti.spritePixelsPerUnit = Ppu;
        ti.filterMode = FilterMode.Point;              // 像素风：必须 Point
        ti.textureCompression = TextureImporterCompression.Uncompressed;
        ti.mipmapEnabled = false;
        ti.alphaIsTransparency = true;
        ti.maxTextureSize = 8192;                      // 默认 2048 会把大表压碎
        ti.SaveAndReimport();
    }

    private static void SliceGrid(string path, string prefix, BuildMeta meta)
    {
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti == null) return;

        var factory = new SpriteDataProviderFactories();
        factory.Init();
        var dp = factory.GetSpriteEditorDataProviderFromObject(ti);
        if (dp == null) { Debug.LogError("[Raider] 取不到 SpriteEditorDataProvider：" + path); return; }
        dp.InitSpriteEditorDataProvider();

        float pivotY = (meta.feetPx + Ppu) / meta.cellH;

        var rects = new SpriteRect[meta.frames];
        for (int i = 0; i < meta.frames; i++)
        {
            int r = i / meta.cols, c = i % meta.cols;
            rects[i] = new SpriteRect
            {
                name = string.Format("{0}_{1:00}", prefix, i + 1),
                spriteID = GUID.Generate(),
                rect = new Rect(c * meta.cellW, (meta.rows - 1 - r) * meta.cellH, meta.cellW, meta.cellH),
                // 必须 Custom：Center 会把 pivot 重置回 0.5，脚底对不上碰撞盒底面
                alignment = SpriteAlignment.Custom,
                pivot = new Vector2(0.5f, pivotY),
                border = Vector4.zero,
            };
        }
        dp.SetSpriteRects(rects);

        var nameId = dp.GetDataProvider<ISpriteNameFileIdDataProvider>();
        if (nameId != null)
        {
            var pairs = new List<SpriteNameFileIdPair>(meta.frames);
            foreach (var r in rects) pairs.Add(new SpriteNameFileIdPair(r.name, r.spriteID));
            nameId.SetNameFileIdPairs(pairs);
        }
        dp.Apply();
        ti.SaveAndReimport();
    }

    // ============================================================
    // ② Clip
    // ============================================================
    private static Dictionary<string, AnimationClip> BuildClips(Dictionary<string, BuildMeta> metas)
    {
        var clips = new Dictionary<string, AnimationClip>();

        foreach (var a in Acts)
        {
            if (!metas.ContainsKey(a.name)) continue;
            var meta = metas[a.name];

            foreach (string dir in new[] { "Right", "Left" })
            {
                string texPath = ArtRoot + "/" + a.name + dir + ".png";
                string clipName = "Raider_" + a.name + "_" + dir;
                string clipPath = AnimDir + "/" + clipName + ".anim";

                var map = new Dictionary<string, Sprite>();
                foreach (var o in AssetDatabase.LoadAllAssetsAtPath(texPath))
                {
                    var sp = o as Sprite;
                    if (sp != null) map[sp.name] = sp;
                }
                if (map.Count != meta.frames)
                {
                    Debug.LogError("[Raider] " + texPath + " 只有 " + map.Count + " 个 Sprite（应为 " + meta.frames + "）");
                    continue;
                }

                var keys = new List<ObjectReferenceKeyframe>();
                float t = 0f;
                bool bad = false;
                for (int f = 1; f <= meta.frames; f++)
                {
                    string nm = string.Format("{0}{1}_{2:00}", a.name, dir, f);
                    if (!map.ContainsKey(nm)) { Debug.LogError("[Raider] 缺帧 " + nm); bad = true; break; }
                    keys.Add(new ObjectReferenceKeyframe { time = t, value = map[nm] });
                    t += 1f / SampleFps;
                }
                if (bad) continue;

                // 收尾关键帧（提前一帧，抵消 Unity 建资产时的 +1 帧补齐）
                keys.Add(new ObjectReferenceKeyframe
                {
                    time = t - 1f / SampleFps,
                    value = map[string.Format("{0}{1}_{2:00}", a.name, dir, meta.frames)]
                });

                var clip = new AnimationClip();
                clip.name = clipName;
                clip.frameRate = SampleFps;
                clip.legacy = false;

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
                    var loopProp = st.FindPropertyRelative("m_LoopTime");
                    if (loopProp != null) loopProp.boolValue = a.loop;
                    var stopProp = st.FindPropertyRelative("m_StopTime");
                    if (stopProp != null) stopProp.floatValue = t;
                }
                so.ApplyModifiedProperties();

                AssetDatabase.DeleteAsset(clipPath);
                AssetDatabase.CreateAsset(clip, clipPath);
                clips[clipName] = clip;

                Debug.Log(string.Format("[Raider] {0}：{1} 帧 @{2}fps = {3:0.000}s（{4}）",
                    clipName, meta.frames, SampleFps, meta.frames / SampleFps, a.loop ? "循环" : "单次"));
            }
        }
        return clips;
    }

    // ============================================================
    // ③ Controller
    // ============================================================
    private static AnimatorController BuildController(Dictionary<string, AnimationClip> clips)
    {
        if (clips.Count == 0) { Debug.LogError("[Raider] 没有 Clip，跳过 Controller"); return null; }

        var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        if (ctrl == null) ctrl = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);

        EnsureIntParam(ctrl, "Action", 0);
        EnsureIntParam(ctrl, "Dir", 1);

        var sm = ctrl.layers[0].stateMachine;

        // 幂等：先清掉所有状态（本控制器只由本脚本管理）
        for (int i = sm.states.Length - 1; i >= 0; i--)
            if (sm.states[i].state != null) sm.RemoveState(sm.states[i].state);

        var map = new Dictionary<string, AnimatorState>();

        foreach (var a in Acts)
        {
            if (!clips.ContainsKey("Raider_" + a.name + "_Right")) continue;
            foreach (string dir in new[] { "Right", "Left" })
            {
                string stName = a.name + "_" + dir;
                var st = sm.AddState(stName,
                    new Vector3(320f, dir == "Right" ? a.y : a.y - 180f, 0f));
                st.motion = clips["Raider_" + a.name + "_" + dir];
                st.speed = 1f;
                map[stName] = st;
            }
        }

        if (map.ContainsKey("Idle_Right")) sm.defaultState = map["Idle_Right"];

        // 全互转（Death 只入不出，符合终态语义）
        int n = 0;
        foreach (var a in Acts)
        {
            foreach (string d1 in new[] { "Right", "Left" })
            {
                string fromName = a.name + "_" + d1;
                if (!map.ContainsKey(fromName)) continue;

                foreach (var b in Acts)
                {
                    foreach (string d2 in new[] { "Right", "Left" })
                    {
                        string toName = b.name + "_" + d2;
                        if (!map.ContainsKey(toName)) continue;
                        if (toName == fromName) continue;
                        if (fromName.StartsWith("Death_")) continue;   // 死亡是终态，不出边
                        n += AddTransition(map[fromName], map[toName], b.action, d2 == "Right" ? 1 : -1);
                    }
                }
            }
        }

        EditorUtility.SetDirty(ctrl);
        Debug.Log("[Raider] Raider.controller：" + map.Count + " 个状态 + " + n + " 条转换（Action/Dir 互斥）");
        return ctrl;
    }

    private static void EnsureIntParam(AnimatorController ctrl, string name, int def)
    {
        foreach (var p in ctrl.parameters) if (p.name == name) return;
        ctrl.AddParameter(new AnimatorControllerParameter
        {
            name = name,
            type = AnimatorControllerParameterType.Int,
            defaultInt = def
        });
    }

    private static int AddTransition(AnimatorState from, AnimatorState to, int action, int dir)
    {
        foreach (var t in from.transitions)
            if (t.destinationState == to) return 0;
        var tr = from.AddTransition(to);
        tr.hasExitTime = false;
        tr.hasFixedDuration = true;
        tr.duration = 0.06f;
        tr.canTransitionToSelf = false;
        tr.AddCondition(AnimatorConditionMode.Equals, action, "Action");
        tr.AddCondition(AnimatorConditionMode.Equals, dir, "Dir");
        return 1;
    }

    // ============================================================
    // ④ Prefab
    // ============================================================
    private static void BuildPrefab(AnimatorController ctrl, Dictionary<string, BuildMeta> metas)
    {
        var go = new GameObject("Raider");

        var sr = go.AddComponent<SpriteRenderer>();
        sr.sortingLayerName = ActorSorting.LayerName;   // 必须是 Gameplay，否则会被插到错误的排序上下文
        sr.sortingOrder = ActorSorting.DefaultOrder;

        var anim = go.AddComponent<Animator>();
        anim.runtimeAnimatorController = ctrl;

        var rb = go.AddComponent<Rigidbody2D>();
        rb.gravityScale = 4f;
        rb.freezeRotation = true;
        rb.collisionDetectionMode = CollisionDetectionMode2D.Continuous;
        rb.interpolation = RigidbodyInterpolation2D.Interpolate;

        var col = go.AddComponent<BoxCollider2D>();
        col.size = new Vector2(0.8f, 1.8f);      // 占位值，随后由 ActorRig.Fit 按像素体积改写
        col.offset = new Vector2(0f, 0f);

        var hp = go.AddComponent<EnemyHealth>();
        hp.displayName = "掠夺者";
        hp.maxHp = 240f;     // 策划 §4.2 精英：HP 240（最终值待用户拍板，见 Docs/任务清单.md §四·C）
        hp.hp = 240f;

        go.AddComponent<RaiderNPC>();
        // 三招式 AI 属 O2-KR2，素材齐了再写 RaiderNPCAI（现在先保证能看见、能被打）

        // 首帧图（Idle 第一帧）
        if (metas.ContainsKey("Idle"))
        {
            foreach (var o in AssetDatabase.LoadAllAssetsAtPath(ArtRoot + "/IdleRight.png"))
            {
                var sp = o as Sprite;
                if (sp != null && sp.name.EndsWith("_01")) { sr.sprite = sp; break; }
            }
        }

        // 碰撞箱按像素体积自动拟合（别手填 size/offset）
        ActorRig.Fit(go, out string rigInfo);
        Debug.Log("[Raider] " + rigInfo);

        // 体型统一：按 Tools/pipeline/actor_scale.txt 里的 scale（bodyType=large → 1.15x）
        var scaleRow = ActorScale.FindByActor(go.name);
        if (scaleRow != null)
        {
            go.transform.localScale = Vector3.one * scaleRow.scale;
            Debug.Log("[Raider] 体型 scale = " + scaleRow.scale.ToString("0.000") + "（头 " + scaleRow.headUnits.ToString("0.00") + "u）");
        }
        else Debug.LogWarning("[Raider] 体型表里没有本角色，先用 body_scale.py --sync 生成后再装配");

        PrefabUtility.SaveAsPrefabAsset(go, PrefabPath);
        Object.DestroyImmediate(go);
        Debug.Log("[Raider] Prefab 已生成：" + PrefabPath);
    }

    // ============================================================
    // 自检
    // ============================================================
    [MenuItem("Tools/掠夺者/2 - 自检（帧数 / 时长 / 状态机）", false, 12)]
    public static void Verify()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("=== 切片 & Clip ===");

        var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
        var sm = ctrl != null ? ctrl.layers[0].stateMachine : null;

        foreach (var a in Acts)
        {
            foreach (string dir in new[] { "Right", "Left" })
            {
                string texPath = ArtRoot + "/" + a.name + dir + ".png";
                int frames = 0;
                foreach (var o in AssetDatabase.LoadAllAssetsAtPath(texPath)) if (o is Sprite) frames++;

                var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(AnimDir + "/Raider_" + a.name + "_" + dir + ".anim");
                string clipInfo = clip == null ? "缺 Clip"
                    : string.Format("{0:0.000}s（应为 {1:0.000}s）", clip.length, frames / SampleFps);
                bool ok = clip != null && Mathf.Abs(clip.length - frames / SampleFps) < 0.02f;

                int inEdges = 0, outEdges = 0;
                if (sm != null)
                {
                    var st = FindState(sm, a.name + "_" + dir);
                    if (st != null)
                    {
                        outEdges = st.transitions.Length;
                        foreach (var cs in sm.states)
                            foreach (var t in cs.state.transitions)
                                if (t.destinationState == st) inEdges++;
                    }
                }

                sb.AppendLine(string.Format("  {0}_{1}: {2} 帧 / {3} / 入边 {4} 出边 {5} {6}",
                    a.name, dir, frames, clipInfo, inEdges, outEdges, ok ? "OK" : "!! 不一致"));
            }
        }

        sb.AppendLine("=== Prefab ===");
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        sb.AppendLine("  " + (prefab == null ? "缺失" : prefab.name + " 组件：" + prefab.GetComponents<Component>().Length + " 个"));

        Debug.Log("[Raider] 自检结果\n" + sb);
    }

    private static AnimatorState FindState(AnimatorStateMachine sm, string name)
    {
        foreach (var cs in sm.states)
            if (cs.state != null && cs.state.name == name) return cs.state;
        return null;
    }
}
