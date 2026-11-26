using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEngine;

// ============================================================
// 体型统一器 —— 按「脑袋大小」对标主人公（2026-10-19 用户口径）
//   普通怪：脑袋 = 主人公的 0.8 ~ 1.2 倍
//   精英怪：脑袋 = 主人公的 1.0 ~ 2.5 倍
//
// 倍率不手填：Tools/pipeline/body_scale.py 从贴图 alpha 量出头的包围盒尺度
// （√(头宽×头高)，耳朵/头发只会撑宽一边，两项相乘能互相抵消），写进
// Tools/pipeline/actor_scale.txt；本脚本只负责把 scale 打到 prefab 与场景实例。
//
// 关键：缩放必须**保持脚底世界高度**，否则放大 1.6 倍的角色会陷进地面 0.6。
// 脚底位置取自 BoxCollider2D 的盒底（ActorRig 拟合时就是按脚底对齐的）。
//
// 用法：菜单 Tools/敌人/4 - 按头部统一体型（幂等）
// ============================================================
public static class ActorScale
{
    public const string TablePath = "Tools/pipeline/actor_scale.txt";

    public class Row
    {
        public string role;
        public string tier;
        public float scale = 1f;
        public float headUnits;
        public float bodyUnits;
        public string prefab;
        public string Key { get { return Path.GetFileNameWithoutExtension(prefab); } }
    }

    private static List<Row> _rows;
    private static float _refHeadUnits;
    private static Vector2 _normal = new Vector2(0.8f, 1.2f);
    private static Vector2 _elite = new Vector2(1.0f, 2.5f);

    private static float F(string s)
    {
        float v;
        return float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) ? v : 0f;
    }

    public static void Reload()
    {
        _rows = new List<Row>();
        string abs = Path.Combine(Directory.GetParent(Application.dataPath).FullName, TablePath);
        if (!File.Exists(abs))
        {
            Debug.LogWarning("[ActorScale] 找不到体型表：" + abs + "\n先跑 body_scale.py --sync 生成");
            return;
        }
        foreach (var raw in File.ReadAllLines(abs))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("#")) continue;
            var c = line.Split('\t');
            if (c[0] == "REF" && c.Length >= 6)
            {
                _refHeadUnits = F(c[1]);
                _normal = new Vector2(F(c[2]), F(c[3]));
                _elite = new Vector2(F(c[4]), F(c[5]));
                continue;
            }
            if (c.Length < 6) continue;
            _rows.Add(new Row
            {
                role = c[0],
                tier = c[1],
                scale = F(c[2]),
                headUnits = F(c[3]),
                bodyUnits = F(c[4]),
                prefab = c[5],
            });
        }
    }

    private static void Ensure()
    {
        if (_rows == null) Reload();
    }

    public static Row FindByActor(string actorName)
    {
        Ensure();
        foreach (var r in _rows)
            if (r.Key == actorName || r.role == actorName) return r;
        return null;
    }

    public static Row FindByPrefab(string prefabPath)
    {
        Ensure();
        if (string.IsNullOrEmpty(prefabPath)) return null;
        string p = prefabPath.Replace('\\', '/');
        foreach (var r in _rows)
            if (r.prefab.Replace('\\', '/') == p) return r;
        return null;
    }

    /// <summary>脚底在物体局部坐标里的 y（ActorRig 保证盒底=脚底）。</summary>
    public static float FeetLocalY(GameObject go)
    {
        var col = go.GetComponent<BoxCollider2D>();
        if (col == null)
        {
            ActorRig.Fit(go, out _);          // 没有就先按像素拟合一个
            col = go.GetComponent<BoxCollider2D>();
        }
        if (col == null) return 0f;
        return col.offset.y - col.size.y * 0.5f;
    }

    public static float WorldFeetY(GameObject go)
    {
        return go.transform.position.y + FeetLocalY(go) * go.transform.localScale.y;
    }

    /// <summary>设成等比 scale，并把 y 挪回去，使脚底落在 feetWorldY。</summary>
    public static void SetScaleKeepFeet(GameObject go, float s, float feetWorldY)
    {
        float feetLocal = FeetLocalY(go);
        var p = go.transform.position;
        go.transform.localScale = new Vector3(s, s, s);
        p.y = feetWorldY - feetLocal * s;
        go.transform.position = p;
        EditorUtility.SetDirty(go);
    }

    /// <summary>菜单用：保持角色现在站立的位置，只改大小。</summary>
    public static void ApplyPreserveFeet(GameObject go, float s)
    {
        float feetWorld = WorldFeetY(go);
        SetScaleKeepFeet(go, s, feetWorld);
    }

    /// <summary>
    /// 装配用：Entry 里的 position 是「scale=1 时 pivot 应站的位置」。
    /// 先按 scale=1 推出脚底世界高度，再按实际 scale 摆回去 —— 这样
    /// 放大的精英怪不会陷进地面，多个角色也共用同一条地面线。
    /// </summary>
    public static float ApplyForMount(GameObject go, float baselinePivotY)
    {
        var row = FindByActor(go.name);
        float s = row != null ? row.scale : 1f;
        float feetLocal = FeetLocalY(go);
        float feetWorld = baselinePivotY + feetLocal;       // scale=1 时的脚底
        SetScaleKeepFeet(go, s, feetWorld);
        return s;
    }

    [MenuItem("Tools/敌人/4 - 按头部统一体型（幂等）", false, 4)]
    public static void ApplyAll()
    {
        Reload();
        if (_rows == null || _rows.Count == 0)
        {
            Debug.LogWarning("[ActorScale] 体型表为空，先跑 Tools/pipeline/body_scale.py --sync");
            return;
        }

        var sb = new System.Text.StringBuilder();
        sb.AppendLine("=== 按头部统一体型（对应主人公头尺度 " + _refHeadUnits.ToString("0.000") + "u）===");

        // 1) prefab
        foreach (var r in _rows)
        {
            if (string.IsNullOrEmpty(r.prefab)) continue;
            if (AssetDatabase.LoadAssetAtPath<GameObject>(r.prefab) == null)
            {
                sb.AppendLine("  · " + r.role + "：prefab 还没做出来，跳过（" + r.prefab + "）");
                continue;
            }
                var root = PrefabUtility.LoadPrefabContents(r.prefab);
            try
            {
                var c = root.GetComponent<BoxCollider2D>();
                if (c == null) ActorRig.Fit(root, out _);
                float feetLocal = FeetLocalY(root);
                float before = root.transform.localScale.x;
                // prefab 里的 localScale 只动大小，不动位置（实例化后再按 mount 摆）
                root.transform.localScale = new Vector3(r.scale, r.scale, r.scale);
                PrefabUtility.SaveAsPrefabAsset(root, r.prefab);
                sb.AppendLine(string.Format("  · {0} [{1}] prefab scale {2:0.000} → {3:0.000}  （头 {4:0.00}x 主人公，体高 {5:0.00}u，脚底 local {6:0.00}）",
                    r.role, r.tier, before, r.scale, Ratio(r), r.bodyUnits, feetLocal));
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        // 2) 场景实例
        var scene = UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene();
        if (scene.isLoaded)
        {
            foreach (var r in _rows)
            {
                var go = FindInScene(r.Key);
                if (go == null) continue;
                float feetWorld = WorldFeetY(go);
                float before = go.transform.localScale.x;
                SetScaleKeepFeet(go, r.scale, feetWorld);
                sb.AppendLine(string.Format("  · {0} 场景实例 scale {1:0.000} → {2:0.000}，脚底保持 y={3:0.000}  {4}",
                    r.role, before, r.scale, feetWorld, Ok(Ratio(r), r.tier)));
                Undo.RegisterCompleteObjectUndo(go, "ActorScale " + go.name);
            }
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
            UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene);
        }
        else sb.AppendLine("  · 没有已打开的场景，只刷了 prefab");

        Debug.Log(sb.ToString());
    }

    /// <summary>该角色脑袋是主人公的几倍（含 tier 区间判断）。</summary>
    public static float Ratio(Row r)
    {
        return _refHeadUnits > 0f ? r.headUnits / _refHeadUnits : 0f;
    }

    /// <summary>区间判定。tol 是容差：scale 只有 4 位小数，夹在边界上的角色会算出 0.7999 这种值。</summary>
    public static string Ok(float ratio, string tier, float tol = 0.015f)
    {
        float lo = tier == "elite" ? _elite.x : _normal.x;
        float hi = tier == "elite" ? _elite.y : _normal.y;
        return (ratio >= lo - tol && ratio <= hi + tol) ? "✅" : "⚠️超区间";
    }

    public static string Report()
    {
        Reload();
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("--- 体型（头尺度对标主人公 " + _refHeadUnits.ToString("0.000") + "u）---");
        if (_rows == null || _rows.Count == 0) { sb.AppendLine("  体型表为空，先跑 body_scale.py --sync"); return sb.ToString(); }
        foreach (var r in _rows)
        {
            var lo = r.tier == "elite" ? _elite.x : _normal.x;
            var hi = r.tier == "elite" ? _elite.y : _normal.y;
            float ratio = Ratio(r);
            bool pass = ratio >= lo - 0.015f && ratio <= hi + 0.015f;   // 容差：scale 只有 4 位小数
            var go = FindInScene(r.Key);
            float actual = go != null ? go.transform.localScale.x : 0f;
            sb.AppendLine(string.Format("  {0} [{1}] 头 {2:0.00}x（允许 {3:0.0}~{4:0.0}）{5}  scale={6:0.000}{7} 体高 {8:0.00}u",
                r.role, r.tier, ratio, lo, hi, Ok(ratio, r.tier),
                actual, (go != null && Mathf.Abs(actual - r.scale) > 0.02f) ? "（与表不符！）" : "", r.bodyUnits));
        }
        return sb.ToString();
    }

    private static GameObject FindInScene(string name)
    {
        return GameObject.Find(name);   // 只找激活对象；未激活的实例本来也不参与游戏
    }
}
