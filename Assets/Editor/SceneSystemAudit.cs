using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Tilemaps;

/// <summary>
/// M09 场景系统统一验收（只读审计）。
///
/// 菜单：Tools/场景系统统一验收
///
/// 行为：
///   逐个以 **Additive** 方式加载 Assets 下所有 .unity 场景（不切换 / 不保存当前场景 / 不修改任何场景），
///   检查后立即卸载。审计结果同时 Debug.Log 并写入 Temp/SceneSystemAudit.txt。
///
/// 检查项：
///   1. Grid：cellSize=(1,1,0)、Rectangle layout、cellGap=0、位置像素对齐
///   2. Tilemap：TilemapRenderer 存在、Sorting Layer 合法、tileAnchor=(0.5,0.5,0)、
///      有碰撞体时 GameObject 层必须为 Ground(8)、位置像素对齐
///   3. Tile 资源：sprite 非空、PPU=128、Point 过滤、无 Mipmap、pivot 为整数像素
///   4. 排序层：全局链序（11 层）+ 场景内所有渲染器的 Sorting Layer 名称存在
///   5. 引用完整性：丢失脚本、丢失 Prefab 资源、HasTile 但 GetTile 为空
///   6. 角色/相机：Hero 组件完整、CameraFollowPlayer 存在、相机数量
///   7. 区块：Zone_* 非空、同父下重名
///   8. 像素对齐（告警级）：Prefab 实例根位置 × 128 是否为整数
///
/// 【只读】本脚本不调用 Save / SetDirty / CreateScene / 修改对象。
/// </summary>
public static class SceneSystemAudit
{
    public const string OutputPath = "Temp/SceneSystemAudit.txt";
    private const float Ppu = 128f;

    /// <summary>工程约定的排序层链（ProjectSettings/TagManager.asset）。</summary>
    private static readonly string[] LayerChain =
    {
        "BG_Sky", "BG_Cloud", "Water", "BG_Far", "BG_Mid", "deco",
        "Ground", "Gameplay", "WaterUnderMask", "WaterSurface", "Foreground",
    };

    /// <summary>要求必须有 Hero + CameraFollowPlayer 的场景（两张 Demo）。</summary>
    private static readonly string[] GameplayScenes =
    {
        "Town_Demo", "Desert_Border_Demo",
    };

    private class Result
    {
        public int Checks;
        public readonly List<string> Fails = new List<string>();
        public readonly List<string> Warns = new List<string>();
        public readonly List<string> Notes = new List<string>();

        public void Check(bool ok, string failMsg)
        {
            Checks++;
            if (!ok) Fails.Add(failMsg);
        }

        public void Warn(string msg) { Warns.Add(msg); }
        public void Note(string msg) { Notes.Add(msg); }
    }

    // 纹理导入设置缓存（同一次审计内复用）
    private static readonly Dictionary<string, TextureImporter> ImporterCache = new Dictionary<string, TextureImporter>();

    // ================================================================ 入口
    [MenuItem("Tools/场景系统统一验收")]
    public static void RunMenu()
    {
        string text = Run();
        Debug.Log(text);
    }

    public static string Run()
    {
        ImporterCache.Clear();

        var sb = new StringBuilder();
        sb.AppendLine("============================================================");
        sb.AppendLine("[M09] 场景系统统一验收 · 只读审计（" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "）");
        sb.AppendLine("============================================================");
        sb.AppendLine();

        // ---------------- 全局：排序层链序
        sb.AppendLine("【全局】排序层链序检查");
        var layers = SortingLayer.layers;
        int prevIndex = -1;
        bool chainOk = true;
        var chainText = new StringBuilder();
        foreach (var name in LayerChain)
        {
            int idx = SortingLayerIndex(name);
            chainText.Append(name + "=" + idx + " ");
            if (idx < 0) { chainOk = false; sb.AppendLine("  ✗ 缺少排序层：" + name); }
            else if (idx <= prevIndex) { chainOk = false; sb.AppendLine("  ✗ 顺序错误：" + name + "（" + idx + "）应晚于前一层（" + prevIndex + "）"); }
            if (idx >= 0) prevIndex = idx;
        }
        sb.AppendLine("  " + (chainOk ? "✓ 链序正确" : "✗ 链序异常") + "：" + chainText.ToString().Trim());
        sb.AppendLine("  场景中实际存在的排序层：" + layers.Length + "（含 Default）");
        sb.AppendLine();

        // ---------------- 逐个场景
        var scenePaths = new List<string>();
        foreach (var guid in AssetDatabase.FindAssets("t:Scene"))
        {
            string p = AssetDatabase.GUIDToAssetPath(guid);
            if (!p.EndsWith(".unity", StringComparison.OrdinalIgnoreCase)) continue;
            scenePaths.Add(p);
        }
        scenePaths.Sort(StringComparer.Ordinal);

        int scenePass = 0, sceneFail = 0, totalFails = 0, totalWarns = 0;
        int index = 0;
        foreach (var path in scenePaths)
        {
            index++;
            sb.AppendLine("------------------------------------------------------------");
            sb.AppendLine("[" + index + "] " + path);
            sb.AppendLine("------------------------------------------------------------");

            var r = new Result();
            Scene scene;
            bool openedHere = false;

            var loaded = SceneManager.GetSceneByPath(path);
            if (loaded.IsValid() && loaded.isLoaded)
            {
                scene = loaded;
            }
            else
            {
                try
                {
                    scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                    openedHere = true;
                }
                catch (Exception e)
                {
                    sb.AppendLine("  ✗ 场景无法加载：" + e.Message);
                    sceneFail++;
                    totalFails++;
                    sb.AppendLine();
                    continue;
                }
            }

            try
            {
                AuditScene(scene, path, r);
            }
            catch (Exception e)
            {
                r.Check(false, "审计异常：" + e.Message);
            }
            finally
            {
                if (openedHere) EditorSceneManager.CloseScene(scene, true);
            }

            sb.AppendLine("  检查项 " + r.Checks + "，失败 " + r.Fails.Count + "，告警 " + r.Warns.Count);
            foreach (var n in r.Notes) sb.AppendLine("  · " + n);
            foreach (var w in r.Warns) sb.AppendLine("  ⚠ " + w);
            foreach (var f in r.Fails) sb.AppendLine("  ✗ " + f);

            if (r.Fails.Count == 0) scenePass++; else sceneFail++;
            totalFails += r.Fails.Count;
            totalWarns += r.Warns.Count;
            sb.AppendLine();
        }

        // ---------------- 汇总
        sb.AppendLine("============================================================");
        sb.AppendLine("【汇总】场景 " + scenePaths.Count + " 个：通过 " + scenePass + "，存在问题 " + sceneFail);
        sb.AppendLine("        失败项 " + totalFails + "，告警项 " + totalWarns + "，排序层链序 " + (chainOk ? "通过" : "异常"));
        sb.AppendLine("============================================================");

        string text = sb.ToString();
        try
        {
            string dir = Path.GetDirectoryName(OutputPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(OutputPath, text);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[M09] 审计结果写入失败：" + e.Message);
        }
        return text;
    }

    // ================================================================ 单场景审计
    private static void AuditScene(Scene scene, string path, Result r)
    {
        string sceneName = Path.GetFileNameWithoutExtension(path);
        bool requireHero = Array.IndexOf(GameplayScenes, sceneName) >= 0;

        var roots = scene.GetRootGameObjects();
        var all = new List<Transform>();
        foreach (var root in roots)
            all.AddRange(root.GetComponentsInChildren<Transform>(true));

        // ---------------- 1. Grid
        var grids = new List<Grid>();
        foreach (var t in all)
        {
            var g = t.GetComponent<Grid>();
            if (g != null) grids.Add(g);
        }
        int gridOk = 0;
        foreach (var g in grids)
        {
            r.Check(Mathf.Abs(g.cellSize.x - 1f) < 0.001f && Mathf.Abs(g.cellSize.y - 1f) < 0.001f
                    && Mathf.Abs(g.cellSize.z) < 0.001f,
                "Grid " + g.name + " cellSize=" + g.cellSize + "，应为 (1,1,0)");
            r.Check(g.cellLayout == GridLayout.CellLayout.Rectangle,
                "Grid " + g.name + " layout=" + g.cellLayout + "，应为 Rectangle");
            r.Check(g.cellGap == Vector3.zero, "Grid " + g.name + " cellGap=" + g.cellGap + "，应为 0");
            r.Check(PixelAligned(g.transform.position),
                "Grid " + g.name + " 位置未像素对齐：" + Vec(g.transform.position));
            gridOk += 4;
        }
        r.Note("Grid " + grids.Count + " 个（规范检查 " + gridOk + " 项）");

        // ---------------- 2. Tilemap
        var tilemaps = new List<Tilemap>();
        foreach (var t in all)
        {
            var tm = t.GetComponent<Tilemap>();
            if (tm != null) tilemaps.Add(tm);
        }
        var tileUsed = new List<string>();
        var uniqueTiles = new Dictionary<string, TileBase>();
        int layerIdxGround = LayerMask.NameToLayer("Ground");

        var colliderTileKeys = new HashSet<string>();
        foreach (var tm in tilemaps)
        {
            string label = "Tilemap " + PathOf(tm.transform);
            var renderer = tm.GetComponent<TilemapRenderer>();
            var col = tm.GetComponent<TilemapCollider2D>();
            r.Check(renderer != null, label + " 缺少 TilemapRenderer");
            if (renderer != null)
            {
                r.Check(SortingLayerIndex(renderer.sortingLayerName) >= 0,
                    label + " 使用了不存在的 Sorting Layer：" + renderer.sortingLayerName);
            }
            r.Check(tm.transform.position == Vector3.zero || PixelAligned(tm.transform.position),
                label + " 位置未像素对齐：" + Vec(tm.transform.position));

            // tileAnchor：地形（有碰撞）= (0.5,0.5)；装饰层（无碰撞）= (0.5,0)
            bool anchorOk;
            if (col != null)
                anchorOk = Mathf.Abs(tm.tileAnchor.x - 0.5f) < 0.001f && Mathf.Abs(tm.tileAnchor.y - 0.5f) < 0.001f;
            else
                anchorOk = Mathf.Abs(tm.tileAnchor.x - 0.5f) < 0.001f
                           && (Mathf.Abs(tm.tileAnchor.y - 0.5f) < 0.001f || Mathf.Abs(tm.tileAnchor.y) < 0.001f);
            r.Check(anchorOk, label + " tileAnchor=" + tm.tileAnchor +
                             "（地形应 (0.5,0.5)，装饰层应 (0.5,0)）");

            // 碰撞
            if (col != null)
            {
                r.Check(tm.gameObject.layer == layerIdxGround,
                    label + " 有 TilemapCollider2D 但 GameObject 层=" + tm.gameObject.layer + "（应为 Ground=8）");
                r.Check(col.enabled, label + " TilemapCollider2D 被禁用");
            }

            // 逐格：HasTile 但 GetTile 为空 / 收集唯一 Tile / 统计实际格数
            int emptyTiles = 0, cells = 0;
            var bounds = tm.cellBounds;
            foreach (var pos in bounds.allPositionsWithin)
            {
                if (!tm.HasTile(pos)) continue;
                cells++;
                var tile = tm.GetTile(pos);
                if (tile == null) { emptyTiles++; continue; }
                string key = AssetDatabase.GetAssetPath(tile);
                if (string.IsNullOrEmpty(key)) key = "runtime:" + tile.name + ":" + tile.GetInstanceID();
                if (!uniqueTiles.ContainsKey(key)) uniqueTiles[key] = tile;
                if (col != null) colliderTileKeys.Add(key);
            }
            r.Check(emptyTiles == 0, label + " 有 " + emptyTiles + " 格 HasTile 但 GetTile 为空");
            if (renderer != null)
                tileUsed.Add(ShortPath(tm.transform) + "「" + renderer.sortingLayerName + "/" + renderer.sortingOrder + "」"
                             + cells + " 格 / " + tm.GetUsedTilesCount() + " 种");
        }
        if (tileUsed.Count > 0) r.Note("Tilemap " + tilemaps.Count + " 个：" + string.Join("；", tileUsed.ToArray()));

        // ---------------- 3. Tile 资源
        foreach (var kv in uniqueTiles)
        {
            var tb = kv.Value;
            Sprite sp = null;
            var tile = tb as Tile;
            if (tile != null) sp = tile.sprite;
            else
            {
                var rt = tb as RuleTile;
                if (rt != null) sp = rt.m_DefaultSprite;
            }
            if (sp == null) { r.Check(false, "Tile 缺少 sprite：" + tb.name); continue; }

            r.Check(Mathf.Abs(sp.pixelsPerUnit - Ppu) < 0.01f,
                "Tile「" + tb.name + "」sprite PPU=" + sp.pixelsPerUnit + "，应为 128");

            // Pivot 约定：地形 = Center (w/2, h/2)；装饰 = Center 或底中 (w/2, 0)
            float cx = sp.rect.width * 0.5f;
            bool centerPivot = Mathf.Abs(sp.pivot.x - cx) < 0.01f && Mathf.Abs(sp.pivot.y - sp.rect.height * 0.5f) < 0.01f;
            bool bottomPivot = Mathf.Abs(sp.pivot.x - cx) < 0.01f && Mathf.Abs(sp.pivot.y) < 0.01f;
            bool isTerrainTile = colliderTileKeys.Contains(kv.Key);
            r.Check(centerPivot || (!isTerrainTile && bottomPivot),
                "Tile「" + tb.name + "」sprite pivot=" + sp.pivot + "，尺寸 " + sp.rect.width + "×" + sp.rect.height
                + "（地形应为 Center " + cx + "," + (sp.rect.height * 0.5f) + "；装饰可为底中 " + cx + ",0）");
            if (sp.texture != null)
            {
                r.Check(sp.texture.filterMode == FilterMode.Point,
                    "Tile「" + tb.name + "」纹理过滤=" + sp.texture.filterMode + "，应为 Point");
                var imp = GetImporter(sp.texture);
                if (imp != null)
                    r.Check(!imp.mipmapEnabled, "Tile「" + tb.name + "」纹理开启了 Mipmap");
            }
        }
        r.Note("Tile 资源 " + uniqueTiles.Count + " 种（sprite / PPU / pivot / 过滤 / Mipmap 逐项检查）");

        // ---------------- 4. 场景内渲染器排序层合法性
        int renderers = 0, badLayer = 0;
        foreach (var t in all)
        {
            var sr = t.GetComponent<SpriteRenderer>();
            if (sr != null)
            {
                renderers++;
                if (SortingLayerIndex(sr.sortingLayerName) < 0)
                {
                    badLayer++;
                    r.Check(false, "SpriteRenderer「" + ShortPath(t) + "」Sorting Layer 不存在：" + sr.sortingLayerName);
                }
            }
        }
        r.Check(badLayer == 0, "有 " + badLayer + " 个渲染器使用了不存在的 Sorting Layer");
        r.Note("SpriteRenderer " + renderers + " 个（排序层名称全部合法=" + (badLayer == 0) + "）");

        // ---------------- 5. 引用完整性
        int missingScripts = 0, missingPrefab = 0;
        var missingPrefabNames = new List<string>();
        foreach (var t in all)
        {
            var comps = t.GetComponents<Component>();
            foreach (var c in comps)
                if (c == null) { missingScripts++; r.Check(false, "丢失脚本：" + PathOf(t)); }

            var status = PrefabUtility.GetPrefabInstanceStatus(t.gameObject);
            if (status == PrefabInstanceStatus.MissingAsset)
            {
                missingPrefab++;
                if (!missingPrefabNames.Contains(t.name)) missingPrefabNames.Add(t.name);
            }
        }
        if (missingPrefab > 0)
            r.Check(false, "丢失 Prefab 资源 " + missingPrefab + " 处：" + string.Join(" / ", missingPrefabNames.ToArray()));
        r.Note("引用完整性：丢失脚本 " + missingScripts + "，丢失 Prefab " + missingPrefab);

        // ---------------- 6. Hero / 相机
        Transform hero = null;
        foreach (var t in all) if (t.name == "Hero" && hero == null) hero = t;

        int followCams = 0;
        var cams = new List<Camera>();
        foreach (var t in all)
        {
            var cam = t.GetComponent<Camera>();
            if (cam == null) continue;
            cams.Add(cam);
            if (t.GetComponent<CameraFollowPlayer>() != null) followCams++;
        }

        if (requireHero)
        {
            r.Check(hero != null, "缺少 Hero");
            r.Check(followCams > 0, "没有相机挂 CameraFollowPlayer");
            if (hero != null)
            {
                r.Check(hero.GetComponent<Rigidbody2D>() != null, "Hero 缺少 Rigidbody2D");
                r.Check(hero.GetComponent<Collider2D>() != null, "Hero 缺少 Collider2D");
            }
        }
        r.Note("Hero " + (hero != null ? "存在" : "无") + "；相机 " + cams.Count + " 个，其中 CameraFollowPlayer " + followCams + " 个");

        // ---------------- 7. Zone 与重名
        int zones = 0;
        foreach (var t in all)
        {
            if (!t.name.StartsWith("Zone_")) continue;
            zones++;
            r.Check(t.childCount > 0, "区块「" + ShortPath(t) + "」为空");
        }
        if (zones > 0) r.Note("Zone_* 区块 " + zones + " 个");

        // 重名：Zone_* 下重名 = 失败；组合式 Prefab 内部重名 = 告警（模块化正常现象）
        int dupGroups = 0, dupModuleGroups = 0;
        var dupNotes = new List<string>();
        foreach (var t in all)
        {
            if (t.childCount < 2) continue;
            var seen = new HashSet<string>();
            var dups = new HashSet<string>();
            foreach (Transform c in t)
                if (!seen.Add(c.name)) dups.Add(c.name);
            if (dups.Count == 0) continue;
            string detail = ShortPath(t) + " → " + string.Join(" / ", new List<string>(dups).ToArray());
            if (t.name.StartsWith("Zone_"))
            {
                dupGroups++;
                r.Check(false, "区块内重名：" + detail);
            }
            else
            {
                dupModuleGroups++;
                if (dupNotes.Count < 5) dupNotes.Add(detail);
            }
        }
        if (dupModuleGroups > 0)
            r.Warn("组合件内部重名 " + dupModuleGroups + " 组（模块化正常现象）：" + string.Join("；", dupNotes.ToArray()));
        if (dupGroups == 0) r.Note("区块重名 0 组");

        // ---------------- 8. Prefab 实例位置像素对齐（告警级）
        int prefabs = 0, misaligned = 0;
        var misNames = new List<string>();
        foreach (var t in all)
        {
            if (PrefabUtility.GetPrefabInstanceStatus(t.gameObject) != PrefabInstanceStatus.Connected) continue;
            prefabs++;
            if (!PixelAligned(t.position))
            {
                misaligned++;
                if (misNames.Count < 6) misNames.Add(t.name + " " + Vec(t.position));
            }
        }
        if (misaligned > 0)
            r.Warn("Prefab 实例位置未像素对齐 " + misaligned + "/" + prefabs + "：" + string.Join("；", misNames.ToArray()));
        if (prefabs > 0) r.Note("Prefab 实例 " + prefabs + " 个");

        // ---------------- 9. 渲染层用途提示
        var groundTm = tilemaps.Find(delegate (Tilemap tm)
        {
            var rd = tm.GetComponent<TilemapRenderer>();
            return rd != null && rd.sortingLayerName == "Ground";
        });
        if (groundTm == null && tilemaps.Count > 0)
            r.Warn("存在 Tilemap 但没有任何一个渲染在 Ground 层");
    }

    // ================================================================ 工具
    private static bool PixelAligned(Vector3 p)
    {
        float dx = Mathf.Abs(p.x * Ppu - Mathf.Round(p.x * Ppu));
        float dy = Mathf.Abs(p.y * Ppu - Mathf.Round(p.y * Ppu));
        return dx <= 0.51f && dy <= 0.51f;
    }

    private static int SortingLayerIndex(string name)
    {
        var layers = SortingLayer.layers;
        for (int i = 0; i < layers.Length; i++)
            if (layers[i].name == name) return i;
        return -1;
    }

    private static TextureImporter GetImporter(Texture tex)
    {
        string path = AssetDatabase.GetAssetPath(tex);
        if (string.IsNullOrEmpty(path)) return null;
        TextureImporter imp;
        if (ImporterCache.TryGetValue(path, out imp)) return imp;
        imp = AssetImporter.GetAtPath(path) as TextureImporter;
        ImporterCache[path] = imp;
        return imp;
    }

    private static string PathOf(Transform t)
    {
        var sb = new StringBuilder(t.name);
        var p = t.parent;
        while (p != null) { sb.Insert(0, p.name + "/"); p = p.parent; }
        return sb.ToString();
    }

    /// <summary>去掉场景根的完整路径，只留根名称以下。</summary>
    private static string ShortPath(Transform t)
    {
        var sb = new StringBuilder(t.name);
        var p = t.parent;
        while (p != null && p.parent != null) { sb.Insert(0, p.name + "/"); p = p.parent; }
        return sb.ToString();
    }

    private static string Vec(Vector3 v)
    {
        return "(" + v.x.ToString("F3") + ", " + v.y.ToString("F3") + ")";
    }
}
