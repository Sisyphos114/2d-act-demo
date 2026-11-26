using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

/// <summary>
/// M07 Prefab 规范验证：生成 Town_Prefab_Test.unity，把 39 个 Prefab 全部实例化摆进场景，
/// 逐项断言「Pivot 底中 / 排序层 / 碰撞体 / 图层 / 贴地 / 交互接口」，再进 Play 做物理探针。
///
/// 菜单：
///   · Tools/生成城镇Prefab测试场景        —— 建场景（含 3 条地台带：环境 / 建筑 / 道具）
///   · Tools/校验城镇Prefab规范            —— Edit 模式逐项断言（Report()）
///   · Tools/校验城镇Prefab碰撞（Play）    —— Play 模式物理探针（PlayProbe()）
///   · Tools/城镇Prefab相机（环境/建筑/道具）—— 切换相机到对应地台带，供截图
/// </summary>
public static class TownBuildingTest
{
    public const string ScenePath = "Assets/Scenes/Town_Prefab_Test.unity";
    private const string HeroSourceScene = "Assets/Scenes/TerrainTest.unity";
    private const string RTGroundPath = "Assets/Art/Tiles/RT_TownGround.asset";
    private const string PEnv = "Assets/Prefabs/Environment";
    private const string PBld = "Assets/Prefabs/Buildings";
    private const string PInt = "Assets/Prefabs/Interactables";
    private const string LaneDeco = "deco";
    private const string LaneGameplay = "Gameplay";
    private const string LaneForeground = "Foreground";
    private const string LadderName = "ENV_Ladder";

    private static readonly string[] Bands = { "Band_Environment", "Band_Buildings", "Band_Interactables" };
    private static readonly float[] BandGroundTop = { 1f, 13f, 25f };
    private static readonly int[] BandOrder = { 0, 10, 20 };

    // ============================================================== 生成场景
    /// <summary>最近一次 Build 的诊断摘要（供 execute_code 直接读取，绕过 Console）。</summary>
    public static string LastBuildLog = "";

    [MenuItem("Tools/生成城镇Prefab测试场景")]
    public static void Build()
    {
        var diag = new StringBuilder();
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
        {
            Debug.LogWarning("[TownBuildingTest] 用户取消，未执行。");
            return;
        }
        var env = PrefabsIn(PEnv);
        var bld = PrefabsIn(PBld);
        var ints = PrefabsIn(PInt);
        int total = env.Length + bld.Length + ints.Length;
        if (total == 0)
        {
            Debug.LogError("[TownBuildingTest] 找不到任何 Prefab，请先跑 Tools/接入城镇建筑Prefab。");
            return;
        }

        int groundLayer = LayerMask.NameToLayer("Ground");
        if (groundLayer < 0) { Debug.LogWarning("[TownBuildingTest] 缺少 Ground 层，回退 Default。"); groundLayer = 0; }
        var groundRT = AssetDatabase.LoadAssetAtPath<RuleTile>(RTGroundPath);
        if (groundRT == null) Debug.LogWarning("[TownBuildingTest] 缺少 " + RTGroundPath + "，地台将没有碰撞。");

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        // ---------- Grid / Ground ----------
        var gridGo = new GameObject("Grid");
        var grid = gridGo.AddComponent<Grid>();
        grid.cellSize = new Vector3(1f, 1f, 0f);
        grid.cellLayout = GridLayout.CellLayout.Rectangle;

        var groundGo = new GameObject("Ground");
        groundGo.transform.SetParent(gridGo.transform, false);
        groundGo.layer = groundLayer;
        var gm = groundGo.AddComponent<Tilemap>();
        var gr = groundGo.AddComponent<TilemapRenderer>();
        if (HasSortingLayer("Ground")) gr.sortingLayerName = "Ground";
        gr.sortingOrder = 0;
        groundGo.AddComponent<TilemapCollider2D>();

        // ---------- 三条地台带 ----------
        var groups = new[] { env, bld, ints };
        var ext = new Vector2[3];
        for (int b = 0; b < 3; b++)
            ext[b] = PlaceBand(Bands[b], groups[b], BandGroundTop[b], BandOrder[b], groundLayer, gm, groundRT);
        gm.RefreshAllTiles();

        // ---------- Hero（自 TerrainTest 复制，站在环境带左侧独立小台）----------
        var hero = ImportHero();
        if (hero != null)
        {
            float heroX = ext[0].x - 2.5f;
            for (int x = Mathf.FloorToInt(heroX) - 3; x <= Mathf.CeilToInt(heroX) + 3; x++)
                for (int y = 0; y >= -2; y--)
                    if (groundRT != null) gm.SetTile(new Vector3Int(x, y, 0), groundRT);
            gm.RefreshAllTiles();
            hero.transform.position = new Vector3(heroX, BandGroundTop[0] + HeroHalfHeight(hero), 0f);
        }

        // ---------- 相机（默认对准建筑带；另可菜单切换）----------
        var camGo = new GameObject("Main Camera");
        var cam = camGo.AddComponent<Camera>();
        camGo.tag = "MainCamera";
        cam.orthographic = true;
        cam.orthographicSize = 8f;
        cam.backgroundColor = new Color(0.11f, 0.12f, 0.15f, 1f);
        cam.clearFlags = CameraClearFlags.SolidColor;
        var follow = camGo.AddComponent<CameraFollowPlayer>();
        follow.enabled = false;
        FocusOn(1);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene, ScenePath);
        diag.AppendLine("groundTiles=" + gm.GetUsedTilesCount() + " bounds=" + gm.cellBounds);
        diag.AppendLine("bands=" + ext[0] + " / " + ext[1] + " / " + ext[2]);
        diag.AppendLine("hero=" + (hero == null ? "NULL" : "ok"));
        diag.AppendLine("prefabs= Environment " + env.Length + " / Buildings " + bld.Length +
                        " / Interactables " + ints.Length);
        LastBuildLog = diag.ToString();
        Debug.Log("[TownBuildingTest] 已生成 " + ScenePath + "\n" + LastBuildLog);
    }

    /// <summary>把一组 Prefab 依次摆上一条地台带（底中 Pivot 直接贴地台顶面）。返回该带的世界 X 范围。</summary>
    private static Vector2 PlaceBand(string name, string[] paths, float groundTop, int order,
                                     int groundLayer, Tilemap gm, RuleTile groundRT)
    {
        var root = new GameObject(name);
        float cursor = 0f, gap = 1.4f, minX = float.MaxValue, maxX = float.MinValue;
        var placed = new List<GameObject>();
        foreach (var p in paths)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(p);
            if (asset == null) continue;
            var inst = (GameObject)PrefabUtility.InstantiatePrefab(asset);
            inst.transform.SetParent(root.transform, false);
            float w = WidthOf(inst);
            float x = cursor + w * 0.5f;
            inst.transform.localPosition = new Vector3(x, 0f, 0f);
            cursor += w + gap;
            minX = Mathf.Min(minX, x - w * 0.5f);
            maxX = Mathf.Max(maxX, x + w * 0.5f);
            placed.Add(inst);
        }
        if (placed.Count == 0) return Vector2.zero;
        float off = -(minX + maxX) * 0.5f;
        root.transform.position = new Vector3(off, groundTop, 0f);

        // 该带的地台瓦片（3 行，顶面 = groundTop）
        int cx0 = Mathf.FloorToInt(off + minX) - 2;
        int cx1 = Mathf.CeilToInt(off + maxX) + 2;
        int top = Mathf.RoundToInt(groundTop) - 1;
        if (groundRT != null)
            for (int y = top; y >= top - 2; y--)
                for (int x = cx0; x <= cx1; x++)
                    gm.SetTile(new Vector3Int(x, y, 0), groundRT);
        return new Vector2(off + minX, off + maxX);
    }

    private static float WidthOf(GameObject go)
    {
        float w = 0f;
        foreach (var sr in go.GetComponentsInChildren<SpriteRenderer>())
            if (sr.sprite != null) w = Mathf.Max(w, sr.sprite.bounds.size.x);
        return w > 0f ? w : 1f;
    }

    // ============================================================== Edit 断言
    [MenuItem("Tools/校验城镇Prefab规范")]
    public static void ReportMenu() { Debug.Log(Report()); }

    public static string Report()
    {
        var sb = new StringBuilder();
        int pass = 0, total = 0, warn = 0;
        var fails = new List<string>();

        for (int b = 0; b < 3; b++)
        {
            var root = GameObject.Find(Bands[b]);
            if (root == null)
            {
                sb.AppendLine("[M07] 场景里找不到 " + Bands[b] + "，请先跑 Tools/生成城镇Prefab测试场景。");
                return sb.ToString();
            }
            sb.AppendLine("---- " + Bands[b] + " (" + root.transform.childCount + " 个) ----");
            for (int i = 0; i < root.transform.childCount; i++)
            {
                var inst = root.transform.GetChild(i).gameObject;
                sb.Append(Check(inst, BandOrder[b], ref pass, ref total, ref warn, fails));
            }
        }
        sb.Insert(0, "[M07] Prefab 规范断言：" + pass + "/" + total + " 通过" +
                     (fails.Count > 0 ? "，" + fails.Count + " 项失败，详情见下" : "") +
                     (warn > 0 ? "，" + warn + " 项告警" : "") + "\n");
        if (fails.Count > 0)
        {
            sb.AppendLine("==== 失败项 ====");
            foreach (var f in fails) sb.AppendLine("  ✗ " + f);
        }
        return sb.ToString();
    }

    private static string Check(GameObject inst, int expectOrder,
                                ref int pass, ref int total, ref int warn, List<string> fails)
    {
        var sb = new StringBuilder();
        string name = Clean(inst.name);
        var srs = inst.GetComponentsInChildren<SpriteRenderer>();
        bool isAssembled = srs.Length > 0 && inst.GetComponent<SpriteRenderer>() == null;
        string line = "  " + name.PadRight(20);

        // A1 Sprite 存在
        if (srs.Length == 0) { Fail(ref pass, ref total, fails, name + "：没有任何 SpriteRenderer"); return line + " FAIL(no sprite)\n"; }
        foreach (var sr in srs)
            if (sr.sprite == null) Fail(ref pass, ref total, fails, name + "：SpriteRenderer 的 sprite 为空");

        // A2 Pivot = 底中 (0.5, 0)
        foreach (var sr in srs)
        {
            var p = sr.sprite.pivot;
            var r = sr.sprite.rect;
            bool ok = Mathf.Abs(p.x - r.width * 0.5f) < 0.51f && Mathf.Abs(p.y) < 0.51f;
            if (ok) Pass(ref pass, ref total);
            else Fail(ref pass, ref total, fails, name + "：Sprite「" + sr.sprite.name + "」pivot=" + p +
                                                   " 不是底中(" + (r.width * 0.5f) + ",0)");
        }

        // A3 排序层 / 排序序
        foreach (var sr in srs)
        {
            if (sr.sortingLayerName != LaneDeco)
                Fail(ref pass, ref total, fails, name + "：排序层 = " + sr.sortingLayerName + "（应为 " + LaneDeco + "）");
            else Pass(ref pass, ref total);
            if (sr.sortingOrder == expectOrder) Pass(ref pass, ref total);
            else Fail(ref pass, ref total, fails, name + "：排序序 = " + sr.sortingOrder + "（应为 " + expectOrder + "）");
        }

        // A4 GameObject 图层 = Ground(8)
        int gl = LayerMask.NameToLayer("Ground");
        if (inst.layer == gl) Pass(ref pass, ref total);
        else Fail(ref pass, ref total, fails, name + "：GameObject 层 = " + inst.layer + "（应为 Ground=" + gl + "）");

        // A5 碰撞体
        var bc = inst.GetComponent<BoxCollider2D>();
        if (bc == null)
        {
            if (name == LadderName) { warn++; sb.Append("(无碰撞·设计如此)"); }
            else Fail(ref pass, ref total, fails, name + "：根节点缺少 BoxCollider2D");
        }
        else if (bc.size.x > 0.01f && bc.size.y > 0.01f)
        {
            Pass(ref pass, ref total);
            // 碰撞盒底边须贴根节点（底中 Pivot 的基线）
            if (Mathf.Abs(bc.offset.y - bc.size.y * 0.5f) > 0.02f && bc.offset.y < 0.99f)
                Fail(ref pass, ref total, fails, name + "：碰撞盒垂直偏移 = " + bc.offset.y +
                                               "，底边未对齐根节点（应为 " + (bc.size.y * 0.5f) + " 或 Top 型）");
            else Pass(ref pass, ref total);
        }
        else Fail(ref pass, ref total, fails, name + "：BoxCollider2D 尺寸为 0");

        // A6 贴地：所有 SpriteRenderer 的世界包围盒最低点 == 根节点 y
        float minY = float.MaxValue, maxY = float.MinValue;
        foreach (var sr in srs) { minY = Mathf.Min(minY, sr.bounds.min.y); maxY = Mathf.Max(maxY, sr.bounds.max.y); }
        if (Mathf.Abs(minY - inst.transform.position.y) <= 0.02f) Pass(ref pass, ref total);
        else Fail(ref pass, ref total, fails, name + "：贴地失败 minY=" + minY.ToString("0.###") +
                                             " 根 y=" + inst.transform.position.y.ToString("0.###"));

        // A7 Interactables 的交互接口
        var tp = inst.GetComponent<TownProp>();
        if (Bands[2] == CurrentBandOf(inst))
        {
            if (tp == null) Fail(ref pass, ref total, fails, name + "：缺少 TownProp 组件");
            else
            {
                Pass(ref pass, ref total);
                if (tp.kind != TownPropKind.None) Pass(ref pass, ref total);
                else Fail(ref pass, ref total, fails, name + "：TownProp.kind = None");
                if (tp.artRoot != null && tp.artRoot.name == "Art") Pass(ref pass, ref total);
                else Fail(ref pass, ref total, fails, name + "：TownProp.artRoot 未指向 Art 子节点（外观/逻辑未分离）");
                if (tp.interactRadius > 0.01f) Pass(ref pass, ref total);
                else if (tp.kind != TownPropKind.StreetLamp)
                    Fail(ref pass, ref total, fails, name + "：interactRadius = 0");
                var zone = inst.transform.Find("InteractZone");
                var cc = zone != null ? zone.GetComponent<CircleCollider2D>() : null;
                if (cc != null && cc.isTrigger && Mathf.Abs(cc.radius - tp.interactRadius) < 0.02f) Pass(ref pass, ref total);
                else if (tp.kind != TownPropKind.StreetLamp)
                    Fail(ref pass, ref total, fails, name + "：InteractZone 缺失 / 非 Trigger / 半径不符");
            }
        }

        sb.AppendLine(line + (isAssembled ? "组装件(" + srs.Length + " sprite)" : "单件") +
                      "  h=" + (maxY - minY).ToString("0.##"));
        return sb.ToString();
    }

    private static string CurrentBandOf(GameObject inst)
    {
        var t = inst.transform.parent;
        return t != null ? t.name : "";
    }

    private static void Pass(ref int pass, ref int total) { pass++; total++; }
    private static void Fail(ref int pass, ref int total, List<string> fails, string msg)
    { total++; fails.Add(msg); }

    // ============================================================== Play 探针
    [MenuItem("Tools/校验城镇Prefab碰撞（Play）")]
    public static void PlayProbeMenu() { Debug.Log(PlayProbe()); }

    public static string PlayProbe()
    {
        if (!Application.isPlaying) return "[M07] PlayProbe 需在 Play 模式下调用。";
        var sb = new StringBuilder();
        int pass = 0, total = 0;
        var fails = new List<string>();

        // P1 排序层序：deco 必须先于 Gameplay，Gameplay 先于 Foreground
        int iDeco = SortingIndex(LaneDeco), iGame = SortingIndex(LaneGameplay), iFore = SortingIndex(LaneForeground);
        if (iDeco >= 0 && iGame > iDeco && iFore > iGame) pass++;
        else fails.Add("排序层序异常 deco=" + iDeco + " Gameplay=" + iGame + " Foreground=" + iFore);
        total++;

        // P2 逐件：向下射线打到自己的碰撞体
        for (int b = 0; b < 2; b++)   // 环境 + 建筑（道具在 P3）
        {
            var root = GameObject.Find(Bands[b]);
            if (root == null) continue;
            for (int i = 0; i < root.transform.childCount; i++)
            {
                var inst = root.transform.GetChild(i).gameObject;
                string name = Clean(inst.name);
                var cols = inst.GetComponentsInChildren<Collider2D>();
                var solid = new List<Collider2D>();
                foreach (var c in cols) if (!c.isTrigger) solid.Add(c);
                if (solid.Count == 0)
                {
                    if (name == LadderName) { pass++; total++; continue; }   // 梯子无碰撞属设计
                    fails.Add(name + "：没有实体碰撞体"); total++; continue;
                }
                var bb = solid[0].bounds;
                foreach (var c in solid) bb.Encapsulate(c.bounds);
                Vector2 from = new Vector2(inst.transform.position.x, bb.max.y + 2f);
                int gl = LayerMask.NameToLayer("Ground");
                var hit = Physics2D.Raycast(from, Vector2.down, bb.size.y + 4f, 1 << gl);
                total++;
                if (hit.collider != null && hit.collider.transform.root == inst.transform.root) pass++;
                else fails.Add(name + "：射线（仅 Ground 层）未命中自身碰撞体（hit=" +
                               (hit.collider == null ? "null" : hit.collider.name) + "，" +
                               "说明碰撞体不在 Ground=8 层或形状为 0）");
            }
        }

        // P3 道具：交互触发区可被 OverlapCircle 检出，且实体碰撞盒也存在
        var intRoot = GameObject.Find(Bands[2]);
        if (intRoot != null)
        {
            for (int i = 0; i < intRoot.transform.childCount; i++)
            {
                var inst = intRoot.transform.GetChild(i).gameObject;
                string name = Clean(inst.name);
                var tp = inst.GetComponent<TownProp>();
                bool solid = inst.GetComponent<BoxCollider2D>() != null;
                int gl = LayerMask.NameToLayer("Ground");
                var found = false;
                if (tp != null)
                {
                    Vector2 c = tp.interactionAnchor != null ? (Vector2)tp.interactionAnchor.position
                                                             : (Vector2)inst.transform.position;
                    foreach (var h in Physics2D.OverlapCircleAll(c, tp.interactRadius * 0.9f, 1 << gl))
                        if (h.isTrigger && h.transform.root == inst.transform.root) found = true;
                }
                bool lamp = tp != null && tp.kind == TownPropKind.StreetLamp;
                total += 2;
                if (solid) pass++; else fails.Add(name + "：缺少实体 BoxCollider2D");
                if (found) pass++;
                else if (lamp) pass++;
                else fails.Add(name + "：交互触发区未被 OverlapCircle 检出");
            }
        }

        sb.AppendLine("[M07] Play 物理探针：" + pass + "/" + total + " 通过");
        foreach (var f in fails) sb.AppendLine("  ✗ " + f);
        if (fails.Count == 0) sb.AppendLine("  全部通过：碰撞体已激活、排序层序正确、交互触发区可检出。");
        return sb.ToString();
    }

    // ============================================================== 相机取景
    [MenuItem("Tools/城镇Prefab相机 - 环境带")]
    public static void FocusEnv() { FocusOn(0); }
    [MenuItem("Tools/城镇Prefab相机 - 建筑带")]
    public static void FocusBld() { FocusOn(1); }
    [MenuItem("Tools/城镇Prefab相机 - 道具带")]
    public static void FocusInt() { FocusOn(2); }

    public static void FocusOn(int band)
    {
        var cam = Camera.main;
        if (cam == null) return;
        var root = GameObject.Find(Bands[band]);
        float cx = 0f, cy = BandGroundTop[band], halfW = 0f, halfH = 3f;
        if (root != null)
        {
            float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
            foreach (var sr in root.GetComponentsInChildren<SpriteRenderer>())
            {
                minX = Mathf.Min(minX, sr.bounds.min.x); maxX = Mathf.Max(maxX, sr.bounds.max.x);
                minY = Mathf.Min(minY, sr.bounds.min.y); maxY = Mathf.Max(maxY, sr.bounds.max.y);
            }
            if (minX < maxX)
            {
                cx = (minX + maxX) * 0.5f;
                cy = (minY + maxY) * 0.5f;
                halfW = (maxX - minX) * 0.5f;
                halfH = (maxY - minY) * 0.5f;
            }
        }
        if (band == 0) { halfW += 1.5f; cx -= 1.5f; }   // 左侧留出 Hero 站位
        cy = Mathf.Max(cy, BandGroundTop[band] + halfH - 1f);
        float need = Mathf.Max(5f, Mathf.Max(halfW / Mathf.Max(cam.aspect, 0.5f), halfH) + 3f);
        cam.orthographicSize = need;
        cam.transform.position = new Vector3(cx, cy, -10f);
    }

    // ============================================================== 工具
    private static string[] PrefabsIn(string folder)
    {
        var list = new List<string>();
        foreach (var g in AssetDatabase.FindAssets("t:Prefab", new[] { folder }))
            list.Add(AssetDatabase.GUIDToAssetPath(g));
        list.Sort();
        return list.ToArray();
    }

    private static string Clean(string n) { return n.Replace("(Clone)", "").Trim(); }

    private static int SortingIndex(string name)
    {
        var layers = SortingLayer.layers;
        for (int i = 0; i < layers.Length; i++) if (layers[i].name == name) return layers[i].value;
        return -1;
    }

    private static bool HasSortingLayer(string name)
    {
        foreach (var l in SortingLayer.layers) if (l.name == name) return true;
        return false;
    }

    private static float HeroHalfHeight(GameObject hero)
    {
        var cap = hero.GetComponent<CapsuleCollider2D>();
        return cap != null ? cap.size.y * hero.transform.localScale.y * 0.5f : 1.04f;
    }

    private static GameObject ImportHero()
    {
        if (!System.IO.File.Exists(HeroSourceScene))
        { Debug.LogWarning("[TownBuildingTest] 找不到 " + HeroSourceScene + "，场景将没有 Hero。"); return null; }
        var target = SceneManager.GetActiveScene();
        var src = EditorSceneManager.OpenScene(HeroSourceScene, OpenSceneMode.Additive);
        GameObject heroSrc = null;
        foreach (var go in src.GetRootGameObjects()) if (go.name == "Hero") heroSrc = go;
        GameObject hero = null;
        if (heroSrc != null)
        {
            SceneManager.SetActiveScene(target);
            hero = Object.Instantiate(heroSrc);
            hero.name = "Hero";
            SceneManager.MoveGameObjectToScene(hero, target);
            hero.transform.rotation = Quaternion.identity;
        }
        else Debug.LogWarning("[TownBuildingTest] " + HeroSourceScene + " 里没有 Hero。");
        EditorSceneManager.CloseScene(src, true);
        return hero;
    }
}
