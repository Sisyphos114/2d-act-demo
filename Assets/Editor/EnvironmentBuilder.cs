using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 视差场景环境一键构建（按用户 2026-09-21 规格：蓝天固定 + 云/远/中三层视差）。
/// 菜单：Tools/构建视差场景环境
///
/// 层级（从最底到最顶渲染顺序）：
///   ParallaxBackground
///     Sky          (PPU100, factor0, 不挂脚本, y=0 铺满)
///     Cloud        (PPU100, factor0.1, 挂Parallax2D, y=+2.0 云带上部)
///     FarMountain  (PPU100, factor0.3, 挂Parallax2D, y=+1.4 山在云下)
///     MidScene     (PPU100, factor0.6, 挂Parallax2D, y=-1.85 城镇在下)
/// 每层 2 个并排拷贝无限循环；蓝天不挂脚本固定不动。
/// </summary>
public static class EnvironmentBuilder
{
    private const string EnvRoot = "Assets/Art/Environment";

    private struct Cfg
    {
        public string File;        // 工程内文件名
        public string ChildName;  // 子物体名
        public int OrderInLayer;  // Sorting Order：-3最底→0中景，数字越大越靠前
        public float Ppu;
        public float Factor;
        public float Y;
        public bool AttachScript; // 藍天=false，其他=true
        public Cfg(string file, string child, int order, float ppu, float factor, float y, bool attach)
        {
            File = file; ChildName = child; OrderInLayer = order; Ppu = ppu;
            Factor = factor; Y = y; AttachScript = attach;
        }
    }

    // 2026-09-21 用户规格：4 层独立（禁止合并），PPU=100，Orthographic Size=5
    // 全部用 Default SortingLayer + Sorting Order 控制前后（Z 全 0）
    //   蓝天 -3（最底固定）→ 云朵 -2 → 远景 -1 → 中景 0 → Hero 1（最靠前）
    private static readonly Cfg[] Cfgs =
    {
        new Cfg("Sky.png",        "Sky",         -3, 100f, 0.0f,  0.00f, false),
        new Cfg("Cloud.png",      "Cloud",       -2, 100f, 0.1f,  2.00f, true),
        new Cfg("FarMountain.png","FarMountain", -1, 100f, 0.3f,  1.40f, true),
        new Cfg("MidScene.png",   "MidScene",     0, 100f, 0.6f, -1.85f, true),
    };

    [MenuItem("Tools/构建视差场景环境")]
    public static void Build()
    {
        ConfigureImporters();
        BuildHierarchy();
        ConfigureHero();
        ConfigureCamera();

        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        EditorSceneManager.SaveOpenScenes();
        AssetDatabase.SaveAssets();
        Debug.Log("[EnvironmentBuilder] 视差环境构建完成。蓝天固定，云/远/中三层视差。Play 后按住 D 推进镜头，R 键复位。");
    }

    // ---------------- 导入设置 ----------------
    private static void ConfigureImporters()
    {
        foreach (var cfg in Cfgs)
        {
            string path = EnvRoot + "/" + cfg.File;
            var ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti == null)
            {
                Debug.LogWarning("[EnvironmentBuilder] 缺少素材 " + path);
                continue;
            }
            ti.textureType = TextureImporterType.Sprite;
            ti.spriteImportMode = SpriteImportMode.Single;
            ti.spritePixelsPerUnit = cfg.Ppu;
            ti.sRGBTexture = true;
            ti.alphaSource = TextureImporterAlphaSource.FromInput; // 保留原图透明通道
            ti.alphaIsTransparency = true;
            ti.mipmapEnabled = false;
            ti.filterMode = FilterMode.Bilinear;
            ti.textureCompression = TextureImporterCompression.Uncompressed;
            ti.maxTextureSize = 8192;  // 云/远 5024px、中景 5104px，必须 8192 否则被压
            ti.wrapMode = TextureWrapMode.Clamp;
            ti.SaveAndReimport();
        }
    }

    // ---------------- 场景层级 ----------------
    private static GameObject EnsureChild(Transform parent, string name)
    {
        if (parent == null)
        {
            var go0 = GameObject.Find(name);
            if (go0 != null) return go0;
            return new GameObject(name);
        }
        var t = parent.Find(name);
        if (t != null) return t.gameObject;
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        return go;
    }

    private static void BuildHierarchy()
    {
        // 清理旧版 Environment 根物体（2026-09-21 前命名）
        var oldEnv = GameObject.Find("Environment");
        if (oldEnv != null) Object.DestroyImmediate(oldEnv);

        // 父物体 ParallaxBackground
        var rootGo = EnsureChild(null, "ParallaxBackground");
        rootGo.transform.position = Vector3.zero;

        var childNames = new HashSet<string>();
        foreach (var cfg in Cfgs) childNames.Add(cfg.ChildName);

        // 删除不在新名单内的旧子物体（如旧 Far/Mid/Gameplay/Foreground 层）
        for (int i = rootGo.transform.childCount - 1; i >= 0; i--)
        {
            var child = rootGo.transform.GetChild(i);
            if (!childNames.Contains(child.name))
                Object.DestroyImmediate(child.gameObject);
        }

        foreach (var cfg in Cfgs)
        {
            var layerGo = EnsureChild(rootGo.transform, cfg.ChildName);
            layerGo.transform.position = new Vector3(0f, cfg.Y, 0f);

            // 挂 Parallax2D（蓝天不挂）
            if (cfg.AttachScript)
            {
                var p = layerGo.GetComponent<Parallax2D>();
                if (p == null) p = layerGo.AddComponent<Parallax2D>();
                p.parallaxFactor = cfg.Factor;
            }
            else
            {
                // 蓝天：移除可能残留的 Parallax2D
                var old = layerGo.GetComponent<Parallax2D>();
                if (old != null) Object.DestroyImmediate(old);
            }

            // 清除旧拷贝
            var oldTiles = new List<GameObject>();
            for (int i = layerGo.transform.childCount - 1; i >= 0; i--)
                oldTiles.Add(layerGo.transform.GetChild(i).gameObject);
            foreach (var go in oldTiles)
                Object.DestroyImmediate(go);

            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(EnvRoot + "/" + cfg.File);
            if (sprite == null)
            {
                Debug.LogWarning("[EnvironmentBuilder] Sprite 未就绪 " + cfg.File);
                continue;
            }
            float tileW = sprite.bounds.size.x;
            // 2 个并排拷贝（tile 宽 >> 视锥宽，2 拷贝足够循环）
            for (int i = 0; i < 2; i++)
            {
                var tileGo = new GameObject("Tile" + i);
                tileGo.transform.SetParent(layerGo.transform, true);
                var sr = tileGo.AddComponent<SpriteRenderer>();
                sr.sprite = sprite;
                sr.sortingLayerName = "Default";       // 全部 Default 层，靠 Sorting Order 控制前后
                sr.sortingOrder = cfg.OrderInLayer;   // -3/-2/-1/0
                tileGo.transform.position = new Vector3(i * tileW, cfg.Y, 0f);
            }
        }
    }

    // ---------------- Hero ----------------
    private static void ConfigureHero()
    {
        var hero = GameObject.Find("Hero");
        if (hero == null)
        {
            Debug.LogWarning("[EnvironmentBuilder] 场景中未找到 Hero");
            return;
        }
        var sr = hero.GetComponent<SpriteRenderer>();
        if (sr != null)
        {
            sr.sortingLayerName = "Default";
            sr.sortingOrder = 1;   // Hero 最靠前，永不被背景遮挡
        }
    }

    // ---------------- 相机 ----------------
    private static void ConfigureCamera()
    {
        var cam = Camera.main;
        if (cam == null)
        {
            Debug.LogWarning("[EnvironmentBuilder] 场景中无 Main Camera");
            return;
        }
        cam.orthographic = true;
        cam.orthographicSize = 5f;
        if (cam.GetComponent<ParallaxCameraDriver>() == null)
            cam.gameObject.AddComponent<ParallaxCameraDriver>();
    }
}
