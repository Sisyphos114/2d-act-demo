using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 水面精灵层 · 从左向右补铺（只新增，不删改）。
///
/// 现状（SampleScene）：
///   水面细节层 WaterGrass / WaterBase / WaterFlow 只铺了 3 段（x ≈ -25.6..7.5）；
///   而反射 Quad（WaterReflection/WaterSurface）已铺到 x ≈ -103.1..86.6，波浪线 WaterSurface 也在同高度。
///   → 两端只有反射色块、没有水面细节，看起来像「水面/反射没了」。
///
/// 本工具按既有层序（Grass 0 → Base 1 → Flow 2）与实测段间距 21.13（局部）从左右两端向外补齐，
/// 水面基准线保持 WaterSurface 的 y = -9.97 不动；WaterHighlight 只在原中段存在，不复制（避免亮带重复）。
///
/// 菜单：Tools/水面/从左向右补铺水面精灵
///       Tools/水面/校验水面铺设（只读）
/// </summary>
public static class WaterSurfaceLay
{
    public const string ScenePath = "Assets/Scenes/SampleScene.unity";
    private const string WaterRootName = "Water";
    private const string ReflectionRootName = "WaterReflection";
    private const string QuadObjectName = "WaterSurface";
    private const string FillPrefix = "Fill_";

    /// <summary>实测局部间距：WaterGrass(-4.59) → WaterGrass (1)(16.54) = 21.13（世界 12.47）。</summary>
    private const float StepLocal = 21.13f;

    /// <summary>复制的水面层（与中段 Water(1) / Water(2) 一致，不含 WaterHighlight）。</summary>
    private static readonly string[] LayerNames = { "WaterGrass", "WaterBase", "WaterFlow" };

    // ================================================================ 生成
    [MenuItem("Tools/水面/从左向右补铺水面精灵")]
    public static void FillMenu()
    {
        string report = Fill();
        if (report.StartsWith("ABORT")) Debug.LogWarning(report);
        else Debug.Log(report);
    }

    public static string Fill()
    {
        Scene scene = FindScene(out bool opened);
        if (!scene.IsValid()) return "ABORT：==" + ScenePath + " 未加载且打开失败";

        Scene prevActive = SceneManager.GetActiveScene();
        SceneManager.SetActiveScene(scene);

        try
        {
            Transform water = FindRoot(scene, WaterRootName);
            if (water == null) return "ABORT：场景缺少 " + WaterRootName + " 根节点";

            // ---------- 模板段（不含 (1)/(2) 后缀的中段）----------
            var templates = new List<Transform>();
            foreach (var name in LayerNames)
            {
                Transform t = FindDirectChild(water, name);
                if (t == null) return "ABORT：Water 下缺少模板段 " + name;
                templates.Add(t);
            }

            Transform quad = FindByName(scene, ReflectionRootName, QuadObjectName);
            if (quad == null) return "ABORT：缺少 " + ReflectionRootName + "/" + QuadObjectName + "（水面基准）";
            var quadRenderer = quad.GetComponent<Renderer>();
            if (quadRenderer == null) return "ABORT：水面 Quad 缺少 Renderer";
            Bounds quadBounds = quadRenderer.bounds;

            float scaleX = water.lossyScale.x;
            if (scaleX <= 0.0001f) return "ABORT：Water 缩放异常 " + scaleX;

            // ---------- 现状：已有段的中心范围（既有的 + 之前补的）----------
            float minCenter = float.MaxValue, maxCenter = float.MinValue;
            foreach (Transform child in water)
            {
                if (!child.name.Contains("WaterGrass")) continue;
                minCenter = Mathf.Min(minCenter, child.localPosition.x);
                maxCenter = Mathf.Max(maxCenter, child.localPosition.x);
            }
            if (minCenter == float.MaxValue) return "ABORT：Water 下没有 WaterGrass 段可参考";

            // ---------- 中间不能断（只新增，不修补空洞）----------
            var centers = new List<float>();
            foreach (Transform child in water)
                if (child.name.Contains("WaterGrass")) centers.Add(child.localPosition.x);
            centers.Sort();
            for (int i = 1; i < centers.Count; i++)
                if (centers[i] - centers[i - 1] > StepLocal * 1.5f)
                    return "ABORT：现有水面段中间存在空洞（" + centers[i - 1].ToString("F1") + " → " +
                           centers[i].ToString("F1") + "），本工具只向两端新增，不修补中间。";

            // 单段半宽（局部单位，取最窄的那层做保守判断）
            float quadMinLocal = (quadBounds.min.x - water.position.x) / scaleX;
            float quadMaxLocal = (quadBounds.max.x - water.position.x) / scaleX;

            // ---------- 逐层向外新增 ----------
            // 每层的贴图宽度不同 → 各层用自己的步长，接缝不会落在同一条竖线上；
            // 重叠量按层给：WaterGrass 不透明可放心重叠（彻底堵住透光缝），
            // WaterBase 叠两层会加亮（0.55 alpha 叠加 ≈ 0.80），所以只做边贴边、留极小重叠。
            int made = 0, segLeft = 0, segRight = 0;
            var layerReport = new StringBuilder();
            foreach (var tpl in templates)
            {
                var r = tpl.GetComponent<Renderer>();
                if (r == null) continue;
                string layer = tpl.name;
                float widthLocal = r.bounds.size.x / scaleX;
                if (widthLocal <= 0.01f) continue;
                float half = widthLocal * 0.5f;
                float step = widthLocal - LayerOverlapWorld(layer) / scaleX;

                // 该层现有中心范围（原段 + 之前补的）
                float minC = float.MaxValue, maxC = float.MinValue;
                foreach (Transform child in water)
                {
                    if (!child.name.StartsWith(layer)) continue;
                    minC = Mathf.Min(minC, child.localPosition.x);
                    maxC = Mathf.Max(maxC, child.localPosition.x);
                }
                if (minC == float.MaxValue) continue;

                int nextL = 1, nextR = 1;
                while (HasChild(water, FillPrefix + layer + "_L" + nextL)) nextL++;
                while (HasChild(water, FillPrefix + layer + "_R" + nextR)) nextR++;

                int l = 0, rr = 0;
                while (minC - half > quadMinLocal + 0.3f && l < 64)
                {
                    minC -= step;
                    made += CloneOne(water, tpl, minC, "L" + (nextL + l));
                    l++;
                }
                while (maxC + half < quadMaxLocal - 0.3f && rr < 64)
                {
                    maxC += step;
                    made += CloneOne(water, tpl, maxC, "R" + (nextR + rr));
                    rr++;
                }
                segLeft += l; segRight += rr;
                layerReport.Append("  " + layer + "：宽 " + widthLocal.ToString("F2") + "，步长 " + step.ToString("F2") +
                                  "，左 " + l + " / 右 " + rr + "\n");
            }

            if (made == 0)
                return "[水面] 无需新增：各层左右两端已铺满水面边界（Quad x " +
                       quadBounds.min.x.ToString("F1") + ".." + quadBounds.max.x.ToString("F1") + "）。";

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);

            return "[水面] 补铺完成 · 场景 " + ScenePath +
                   "\n· 新增对象 " + made + "（左 " + segLeft + " / 右 " + segRight + " 段）\n" + layerReport +
                   "· 基准线沿用 " + ReflectionRootName + "/" + QuadObjectName + "（顶面 y = " + quadBounds.max.y.ToString("F2") + "）" +
                   "\n· 只新增：未改动既有段、反射 Quad、波浪线、WaterUnderMask、地形。";
        }
        finally
        {
            if (prevActive.IsValid() && prevActive != scene) SceneManager.SetActiveScene(prevActive);
            if (opened) EditorSceneManager.CloseScene(scene, true);
        }
    }

    private static bool HasChild(Transform parent, string name)
    {
        for (int i = 0; i < parent.childCount; i++)
            if (parent.GetChild(i).name == name) return true;
        return false;
    }

    /// <summary>逐层重叠量（世界单位）：只在安全的地方给重叠，WaterBase 叠两层会加亮 → 取极小值。</summary>
    private static float LayerOverlapWorld(string layer)
    {
        switch (layer)
        {
            case "WaterGrass": return 0.55f;   // 不透明底层：叠多少都不会变亮，用来堵死透光缝
            case "WaterFlow": return 0.20f;    // 稀疏流纹（边缘 alpha ≈ 13/255），轻叠几乎不可见
            default: return 0.05f;             // WaterBase：0.55 alpha，只做边贴边
        }
    }

    /// <summary>克隆单层到指定局部 x，返回创建的对象数。</summary>
    private static int CloneOne(Transform water, Transform tpl, float localX, string tag)
    {
        var clone = Object.Instantiate(tpl.gameObject, tpl.parent);
        clone.name = FillPrefix + tpl.name + "_" + tag;
        var tr = clone.transform;
        Vector3 lp = tpl.localPosition;
        tr.localPosition = new Vector3(localX, lp.y, lp.z);
        tr.localRotation = tpl.localRotation;
        tr.localScale = tpl.localScale;
        return 1;
    }

    // ================================================================ 校验（只读）
    [MenuItem("Tools/水面/校验水面铺设")]
    public static void ValidateMenu() { Debug.Log(Validate()); }

    public static string Validate()
    {
        Scene scene = FindScene(out _);
        if (!scene.IsValid()) return "[水面] 校验：SampleScene 未加载";

        Transform water = FindRoot(scene, WaterRootName);
        Transform quad = FindByName(scene, ReflectionRootName, QuadObjectName);
        var sb = new StringBuilder();
        int pass = 0, fail = 0;
        var fails = new List<string>();
        void A(bool ok, string msg) { if (ok) pass++; else { fail++; fails.Add(msg); } }

        A(water != null, "缺少 Water 根节点");
        A(quad != null, "缺少水面基准 Quad");
        if (water == null || quad == null) return Summarize(pass, fail, fails);

        Bounds quadBounds = quad.GetComponent<Renderer>().bounds;
        float scaleX = water.lossyScale.x;

        // V1：补铺段数量与层序
        int fillSegments = 0;
        foreach (Transform child in water)
            if (child.name.StartsWith(FillPrefix) && child.name.EndsWith("_L1")) fillSegments++;
        foreach (Transform child in water)
            if (child.name.StartsWith(FillPrefix) && child.name.EndsWith("_R1")) fillSegments++;
        A(fillSegments >= 2, "补铺段不足（左右各至少 1 段），当前 " + fillSegments);

        // V2：每段三层齐全、排序正确、同一世界 y
        var layerRange = new Dictionary<string, int>();
        float? sharedY = null;
        foreach (var sr in water.GetComponentsInChildren<SpriteRenderer>(true))
        {
            if (!sr.name.StartsWith(FillPrefix)) continue;
            int order = sr.sortingOrder;
            A(sr.sortingLayerName == "Water", sr.name + " 排序层不是 Water");
            string layer = sr.name.Replace(FillPrefix, "").Split('_')[0];
            layerRange[layer] = order;
            if (sharedY == null) sharedY = sr.transform.position.y;
            else A(Mathf.Abs(sr.transform.position.y - sharedY.Value) < 0.01f, sr.name + " 的 y 与其他水面层不一致");
        }
        A(layerRange.Count == 3, "补铺层数应为 3，实际 " + layerRange.Count);
        A(layerRange.ContainsKey("WaterGrass") && layerRange["WaterGrass"] == 0, "WaterGrass 排序应为 0");
        A(layerRange.ContainsKey("WaterBase") && layerRange["WaterBase"] == 1, "WaterBase 排序应为 1");
        A(layerRange.ContainsKey("WaterFlow") && layerRange["WaterFlow"] == 2, "WaterFlow 排序应为 2");

        // V3：覆盖连续（无 >0.5 空洞）且铺满 Quad 左右端
        var spans = new List<Vector2>();
        foreach (var sr in water.GetComponentsInChildren<SpriteRenderer>(true))
        {
            if (sr.name.StartsWith(FillPrefix) || sr.name == "WaterBase" || sr.name.StartsWith("WaterBase "))
                spans.Add(new Vector2(sr.bounds.min.x, sr.bounds.max.x));
        }
        spans.Sort((a, b) => a.x.CompareTo(b.x));
        float reachMin = spans.Count > 0 ? spans[0].x : 0f;
        float reachMax = spans.Count > 0 ? spans[spans.Count - 1].y : 0f;
        float cursor = reachMin;
        float maxGap = 0f;
        foreach (var s in spans)
        {
            if (s.x > cursor) maxGap = Mathf.Max(maxGap, s.x - cursor);
            cursor = Mathf.Max(cursor, s.y);
        }
        A(maxGap <= 0.5f, "水面段之间存在 " + maxGap.ToString("F2") + " 的空洞");
        A(reachMin <= quadBounds.min.x + 0.6f, "左端未铺到水面边界（" + reachMin.ToString("F1") + " > " + quadBounds.min.x.ToString("F1") + "）");
        A(reachMax >= quadBounds.max.x - 0.6f, "右端未铺到水面边界（" + reachMax.ToString("F1") + " < " + quadBounds.max.x.ToString("F1") + "）");

        // V4：反射系统未被动过
        var wr = quad.GetComponent<WaterReflection>();
        A(wr != null && wr.enabled, "反射组件缺失或被禁用");
        if (wr != null) A(wr.reflectionStrength > 0.01f, "反射强度为 0");
        A(quad.GetComponent<Renderer>().sharedMaterial != null &&
          quad.GetComponent<Renderer>().sharedMaterial.shader.name == "Custom/WaterReflection",
          "水面 Quad 材质不是 Custom/WaterReflection");

        // V5：基准线 = WaterSurface 波浪线的 y
        Transform wave = FindRoot(scene, QuadObjectName);
        if (wave != null)
            A(Mathf.Abs(wave.position.y - quadBounds.max.y) < 0.05f,
              "基准线不一致：波浪线 y=" + wave.position.y.ToString("F2") +
              "，反射 Quad 顶面 y=" + quadBounds.max.y.ToString("F2"));

        sb.Append(Summarize(pass, fail, fails));
        return sb.ToString();
    }

    private static string Summarize(int pass, int fail, List<string> fails)
    {
        var sb = new StringBuilder();
        sb.AppendLine("[水面] 铺设校验：" + pass + "/" + (pass + fail) + (fail == 0 ? " 全部通过" : " 失败 " + fail));
        foreach (var f in fails) sb.AppendLine("  ✗ " + f);
        return sb.ToString();
    }

    // ================================================================ 工具
    private static Scene FindScene(out bool opened)
    {
        opened = false;
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            var s = SceneManager.GetSceneAt(i);
            if (s.path == ScenePath) return s;
        }
        var loaded = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Additive);
        opened = loaded.IsValid();
        return loaded;
    }

    private static Transform FindRoot(Scene scene, string name)
    {
        foreach (var root in scene.GetRootGameObjects())
            if (root.name == name) return root.transform;
        return null;
    }

    private static Transform FindDirectChild(Transform parent, string name)
    {
        for (int i = 0; i < parent.childCount; i++)
            if (parent.GetChild(i).name == name) return parent.GetChild(i);
        return null;
    }

    private static Transform FindByName(Scene scene, string rootName, string childName)
    {
        Transform root = FindRoot(scene, rootName);
        return root != null ? FindDirectChild(root, childName) : null;
    }
}
