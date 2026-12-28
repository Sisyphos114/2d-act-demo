using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// ============================================================
// 角色碰撞箱拟合器
// 解决的问题：BoxCollider2D 是手填的 size/offset，跟角色实际体积对不上
//             （2026-10-19 哥布林：size 0.8×1.5、offset y=0.75 —— 盒子飘在头顶上，
//              而角色本体是从脚底往上 1.8 个单位）。
// 做法：**从贴图 alpha 反推真实体积**，不是靠肉眼估：
//   1. 把 sprite 的纹理 Blit 到 RenderTexture 再 ReadPixels（Unity 默认纹理不可读，
//      直接 GetPixels32 会抛 "not readable"）；
//   2. 扫同一张表里所有帧，逐帧求「不透明像素 bbox」→ 取中位的脚底/头顶；
//   3. 宽度用**躯干核心**：某列的不透明高度 ≥ 帧高 70% 才算"身体列"，
//      取最长连续段 —— 这样盾牌、长矛、挥砍残影不会被算进碰撞体积；
//   4. 换算成 sprite 局部单位（pixelsPerUnit），直接写 size / offset。
// 幂等：随时重跑，同一份素材得到同一组数字。
// 用法：菜单 Tools/敌人/3 - 按像素适配碰撞箱（幂等）
//       EnemyMount 放进场景时也会自动调一次，新增角色不用记着手填。
// ============================================================
public static class ActorRig
{
    // 躯干核心判定：某列不透明像素高度 ≥ 帧高的这个比例，才算身体列
    private const float BodyColumnRatio = 0.70f;
    // alpha 阈值：低于此视为透明（贴图有半透明边缘）
    private const byte AlphaCut = 40;

    /// <summary>
    /// 躯干列法失效的角色：细长腿/天线/横持武器的造型里，满足「列高 ≥ 70% 帧高」的连续列
    /// 只剩中间一小条（机甲实测 158px 体宽只量出 38px），碰撞盒会窄到打不中。
    /// 这里按像素实测体宽手填（只覆盖宽度，高度仍由像素拟合）。
    /// 机甲：bbox 158px 宽（含腰前横持的刀）→ 取 0.95u ≈ 122px，覆盖肩宽与躯干，不吃刀的虚宽。
    /// </summary>
    private static readonly Dictionary<string, float> WidthOverride = new Dictionary<string, float>
    {
        { "Mecha", 0.95f },
        // 蜥蜴人：竖持的长矛是画面里唯一"通高"的竖条，70% 阈值只量到矛身（16px），
        // 撞出来的盒子宽 0.13 —— 打不中。像素实测躯干段（40% 阈值）宽 86.5px、中心偏左 8.8px，
        // 换算到世界单位（scale 1.0616 / PPU 128）：宽 0.72u、中心 -0.069 局部单位。
        { "Lizardman", 0.72f },
        // 飞龙（2026-12-05）：翼展 429px 是全宽的绝对主体，70% 阈值只量到躯干中缝 **21px**，
        // 撞出来的盒子宽 0.16u ≈ 一条线，物理上会被玩家直接穿过、也压不住地面缝隙。
        // 取世界宽 1.10u ≈ 躯干+四足（不含翼），局部 = 1.10/1.1685 = 0.94。
        // 中心保持像素测得的 +0.71（头颈在右、翼在后），盒子只框躯干不框翼膜。
        { "Wyvern", 0.94f },
        // 岩石巨人：291px 宽、两条粗腿之间有大空隙，70% 段只剩 110px → 盒宽 0.83u，
        // 比它自己的臂展（2.18u）窄一半，贴身时玩家能从腿缝里穿过去。
        // 世界宽 1.60u（局部 0.98），覆盖双腿+躯干，仍小于肩宽。
        { "RockGiant", 0.98f },
        // 森林守卫 BOSS：260px 宽但枝叶是碎块拼接，70% 段 188px 里被枝杈切碎，
        // 拟合出 1.47 局部（世界 2.74u）过宽，会把玩家顶到 reach 之外。
        // 世界宽 1.60u（局部 0.86），留出 3.20 reach 的攻击余量。
        { "ForestGuardian", 0.86f },
    };

    /// <summary>
    /// 与 WidthOverride 配套：躯干段中心对 pivot 的横向偏移（sprite 局部单位，正面 = +x）。
    /// 只改宽度不改中心会出现"盒子一边贴身子、一边空出去"，攻击判定的可及距离左右不对称。
    /// </summary>
    private static readonly Dictionary<string, float> CenterXOverride = new Dictionary<string, float>
    {
        { "Lizardman", -0.069f },
    };

    private static readonly Dictionary<int, Color32[]> TexCache = new Dictionary<int, Color32[]>();

    [MenuItem("Tools/敌人/3 - 按像素适配碰撞箱（幂等）", false, 3)]
    public static void FitAll()
    {
        var sb = new System.Text.StringBuilder();
        int nPrefab = 0, nScene = 0;

        foreach (var path in EnemyMount.PrefabPaths)
        {
            if (!System.IO.File.Exists(path)) continue;
            if (FitPrefab(path, out string info)) { nPrefab++; sb.AppendLine("  [prefab] " + info); }
            else sb.AppendLine("  [prefab] 跳过 " + path);
        }

        var scene = EditorSceneManager.GetActiveScene();
        if (scene.isLoaded)
        {
            foreach (var name in EnemyMount.ActorNames)
            {
                var go = FindInScene(name);
                if (go == null) continue;
                if (Fit(go, out string info)) { nScene++; sb.AppendLine("  [scene ] " + info); }
            }
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        AssetDatabase.SaveAssets();
        Debug.Log("[ActorRig] 碰撞箱拟合完成 prefab=" + nPrefab + " 场景=" + nScene + "\n" + sb);
        Debug.Log(ActorRig.Report());
    }

    /// <summary>直接改 prefab 资产（新实例才继承）。</summary>
    public static bool FitPrefab(string prefabPath, out string info)
    {
        info = null;
        if (AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath) == null) return false;
        var root = PrefabUtility.LoadPrefabContents(prefabPath);
        try
        {
            bool ok = Fit(root, out info);
            if (ok) PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            return ok;
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    /// <summary>按像素给一个角色的 BoxCollider2D 赋值。</summary>
    public static bool Fit(GameObject go, out string info)
    {
        info = null;
        if (go == null) return false;

        var sr = go.GetComponent<SpriteRenderer>();
        if (sr == null || sr.sprite == null) { info = go.name + " 无 SpriteRenderer/sprite，跳过"; return false; }

        var refSp = sr.sprite;
        Color32[] px = ReadTex(refSp.texture);
        if (px == null) { info = go.name + " 读纹理失败"; return false; }

        int texW = refSp.texture.width, texH = refSp.texture.height;
        float ppu = refSp.pixelsPerUnit > 0 ? refSp.pixelsPerUnit : 100f;

        // 同一张表里的所有帧（网格切片 → rect/pivot 同构，可以安全聚合）
        var frames = new List<Sprite>();
        string texPath = AssetDatabase.GetAssetPath(refSp.texture);
        foreach (var o in AssetDatabase.LoadAllAssetsAtPath(texPath))
            if (o is Sprite s && s.texture == refSp.texture && s.rect.size == refSp.rect.size)
                frames.Add(s);
        if (frames.Count == 0) frames.Add(refSp);

        var feetL = new List<float>();
        var topL = new List<float>();
        var wL = new List<float>();
        var cL = new List<float>();

        foreach (var s in frames)
        {
            int rx = Mathf.RoundToInt(s.rect.x), ry = Mathf.RoundToInt(s.rect.y);
            int rw = Mathf.RoundToInt(s.rect.width), rh = Mathf.RoundToInt(s.rect.height);
            if (rx < 0 || ry < 0 || rx + rw > texW || ry + rh > texH) continue;

            // 逐列统计不透明高度 + 整体 bbox
            var colH = new int[rw];
            int minY = int.MaxValue, maxY = int.MinValue, minX = int.MaxValue, maxX = int.MinValue;
            for (int x = 0; x < rw; x++)
            {
                int cnt = 0;
                int tx = rx + x;
                for (int y = 0; y < rh; y++)
                {
                    if (px[(ry + y) * texW + tx].a < AlphaCut) continue;
                    cnt++;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                }
                colH[x] = cnt;
            }
            if (maxY < minY || maxX < minX) continue;      // 空帧

            int bodyH = maxY - minY + 1;
            int thr = Mathf.Max(1, Mathf.RoundToInt(bodyH * BodyColumnRatio));

            // 最长连续"身体列"段 = 躯干核心（排除盾牌/长矛/残影）
            int bestLen = 0, bestStart = 0, curLen = 0, curStart = 0;
            for (int x = 0; x < rw; x++)
            {
                if (colH[x] >= thr)
                {
                    if (curLen == 0) curStart = x;
                    curLen++;
                    if (curLen > bestLen) { bestLen = curLen; bestStart = curStart; }
                }
                else curLen = 0;
            }
            if (bestLen <= 0) { bestStart = minX; bestLen = maxX - minX + 1; }

            // 像素 → sprite 局部单位（sprite.pivot 就是 rect 内的 pivot 像素坐标）
            feetL.Add(minY - s.pivot.y);
            topL.Add(maxY + 1 - s.pivot.y);
            wL.Add(bestLen);
            cL.Add((bestStart + bestLen * 0.5f) - s.pivot.x);
        }

        if (feetL.Count == 0) { info = go.name + " 所有帧都是空的"; return false; }

        float feet = Median(feetL) / ppu;
        float top = Median(topL) / ppu;
        float width = Median(wL) / ppu;
        float centerX = Median(cL) / ppu;

        float wOv;
        if (WidthOverride.TryGetValue(go.name, out wOv)) width = wOv;
        float cOv;
        if (CenterXOverride.TryGetValue(go.name, out cOv)) centerX = cOv;

        if (top - feet < 0.2f) { info = go.name + " 测出的高度异常"; return false; }

        var col = go.GetComponent<BoxCollider2D>();
        if (col == null) col = go.AddComponent<BoxCollider2D>();

        col.size = new Vector2(width, top - feet);
        col.offset = new Vector2(centerX, feet + col.size.y * 0.5f);
        col.edgeRadius = 0f;

        EditorUtility.SetDirty(go);
        info = string.Format("{0}: size=({1:0.00}, {2:0.00}) offset=({3:0.00}, {4:0.00})  脚底 y={5:0.00} 头顶 y={6:0.00}",
            go.name, col.size.x, col.size.y, col.offset.x, col.offset.y, feet, top);
        return true;
    }

    /// <summary>自检：打印各角色碰撞箱与像素体积的对齐情况。</summary>
    public static string Report()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine("=== 碰撞箱自检（vs 像素体积）===");
        foreach (var name in EnemyMount.ActorNames)
        {
            var go = FindInScene(name);
            if (go == null) { sb.AppendLine(name + "：不在场景"); continue; }
            var sr = go.GetComponent<SpriteRenderer>();
            var col = go.GetComponent<BoxCollider2D>();
            if (sr == null || sr.sprite == null || col == null) { sb.AppendLine(name + "：缺 sprite/collider"); continue; }

            // 视觉体积（sprite 全格的 bounds，仅供对照）
            var b = sr.sprite.bounds;
            sb.AppendLine(string.Format("{0}: collider size=({1:0.00},{2:0.00}) offsetY={3:0.00} | 盒底 y={4:0.00} 盒顶 y={5:0.00} | 格子 {6:0.0}×{7:0.0}",
                name, col.size.x, col.size.y, col.offset.y,
                col.offset.y - col.size.y * 0.5f, col.offset.y + col.size.y * 0.5f,
                b.size.x, b.size.y));
        }
        return sb.ToString();
    }

    // ------------------------------------------------------------
    private static Color32[] ReadTex(Texture2D tex)
    {
        if (tex == null) return null;
        int id = tex.GetInstanceID();
        if (TexCache.TryGetValue(id, out var cached)) return cached;

        RenderTexture rt = RenderTexture.GetTemporary(tex.width, tex.height, 0,
            RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        var prev = RenderTexture.active;
        try
        {
            Graphics.Blit(tex, rt);
            RenderTexture.active = rt;
            var t2 = new Texture2D(tex.width, tex.height, TextureFormat.RGBA32, false);
            t2.ReadPixels(new Rect(0, 0, tex.width, tex.height), 0, 0);
            t2.Apply();
            var px = t2.GetPixels32();
            Object.DestroyImmediate(t2);
            TexCache[id] = px;
            return px;
        }
        finally
        {
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
        }
    }

    private static float Median(List<float> v)
    {
        v.Sort();
        int n = v.Count;
        return n % 2 == 1 ? v[n / 2] : (v[n / 2 - 1] + v[n / 2]) * 0.5f;
    }

    private static GameObject FindInScene(string name)
    {
        var scene = SceneManager.GetActiveScene();
        foreach (var root in scene.GetRootGameObjects())
        {
            var t = FindRecursive(root.transform, name);
            if (t != null) return t.gameObject;
        }
        return null;
    }

    private static Transform FindRecursive(Transform t, string name)
    {
        if (t.name == name) return t;
        for (int i = 0; i < t.childCount; i++)
        {
            var r = FindRecursive(t.GetChild(i), name);
            if (r != null) return r;
        }
        return null;
    }
}
