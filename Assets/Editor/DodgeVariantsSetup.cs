using UnityEditor;
using UnityEngine;

/// <summary>
/// 闪避/滑铲动作一键切片 + 建 Clip（幂等可重跑，不碰现有 Hero.controller）：
///   素材：
///     dodge/ 下 8 张表（4 闪避变体 × 右/左向），单行长条，格 768×512（非正方形！）
///     slide/ 下 2 张表（长距离滑铲 × 右/左向），3840×5120，格 768×512，5×10=50 帧全满
///             源表 50 帧太长（3.33s），按阶段抽样 21 帧 = 1.4s：
///               下切 f1,3,5,7,9,11,13 / 滑行 f16,20,24,28,32,36 / 起身 f38,40,42,44,45 / 收势 f46,48,50
///   1. 切片：PPU 128、Point 过滤、无压缩、无 mipmap、maxTextureSize 8192（默认 2048 会压碎表）、
///      Pivot = Center(0.5,0.5)（与 Hero 全系列同惯例，角色中心比格中心右偏 +30~36px）
///      多行网格按阅读顺序（行优先、自上而下）编号，Unity rect 的 y 需上下翻转（原点在左下）
///   2. 生成 Clip 到 Assets/Animations（15fps、非循环、末帧前 0.03s 触发 OnDodgeEnd）：
///      前走·完美闪避（下蹲残影）  7 帧 = 0.47s   DodgePerfectWalk_Right/Left
///      前走·普通闪避（贴地滑铲）  6 帧 = 0.40s   DodgeWalkNormal_Right/Left
///      后撤·招架防反（撤步斩）    6 帧 = 0.40s   DodgeBackPerfect_Right/Left（Y 键）
///      下段闪避（前滚翻）         9 帧 = 0.60s   DodgeRunNormal_Right/Left（H 键）
///      奔跑·长距离滑铲           21 帧 = 1.40s   Slide_Right/Left（奔跑+LeftControl）
///   注意：本工具只做「切片 + Clip」，不往 Hero.controller 加参数/状态/转换。
/// 菜单：Tools / 切片闪避变体动作
/// </summary>
public static class DodgeVariantsSetup
{
    private const string ArtRoot = "Assets/Art/Hero";
    private const string AnimDir = "Assets/Animations";

    private const int CellW = 768;      // 单格 768 宽
    private const int CellH = 512;      // 单格 512 高（非正方形！按 768 正方形切会把角色腰斩）
    private const float Ppu = 128f;
    private const float Fps = 15f;
    private const string EndEvent = "OnDodgeEnd";

    /// <summary>长距离滑铲：源表 50 帧按阶段抽样（1 基，阅读顺序=行优先自上而下）。</summary>
    private static readonly int[] SlidePick =
        { 1, 3, 5, 7, 9, 11, 13, 16, 20, 24, 28, 32, 36, 38, 40, 42, 44, 45, 46, 48, 50 };

    /// <summary>一个动作的右/左两张表 + 对应 Clip 名。</summary>
    private class Variant
    {
        public string Folder;   // 贴图目录（相对 Assets/Art/Hero）
        public string Prefix;   // 切片前缀（不含 _NN）
        public string Clip;     // Clip 名（不含 _Right/_Left）
        public int Cols;        // 源表列数
        public int Rows;        // 源表行数（单行长条 = 1）
        public int[] Pick;      // 手选源格（1 基阅读顺序）；null = 顺序取前 Frames 格
        public int Frames;      // Clip 帧数（Pick 非空时 = Pick.Length）
        public string Note;

        /// <summary>单行长条、顺序全取（4 个闪避变体）。</summary>
        public Variant(string folder, string prefix, int frames, string note)
        {
            Folder = folder; Prefix = prefix; Clip = prefix;
            Cols = frames; Rows = 1; Pick = null; Frames = frames; Note = note;
        }

        /// <summary>多行网格 + 手选抽帧（长距离滑铲）。</summary>
        public Variant(string folder, string prefix, int cols, int rows, int[] pick, string note)
        {
            Folder = folder; Prefix = prefix; Clip = prefix;
            Cols = cols; Rows = rows; Pick = pick; Frames = pick.Length; Note = note;
        }
    }

    private static readonly Variant[] Variants =
    {
        new Variant("dodge", "DodgePerfectWalk", 7, "前走·完美闪避（下蹲残影）"),
        new Variant("dodge", "DodgeWalkNormal",  6, "前走·普通闪避（贴地滑铲）"),
        new Variant("dodge", "DodgeBackPerfect", 6, "后撤·招架防反（撤步斩，Y 键）"),
        new Variant("dodge", "DodgeRunNormal",   9, "下段闪避（前滚翻，H 键）"),
        new Variant("slide", "Slide", 5, 10, SlidePick, "奔跑·长距离滑铲（50帧抽样21帧）"),
    };

    [MenuItem("Tools/切片闪避变体动作")]
    public static void Setup()
    {
        SliceAll();
        AssetDatabase.Refresh();

        int okClips = 0;
        foreach (var v in Variants)
        {
            if (BuildClip(v, "Right")) okClips++;
            if (BuildClip(v, "Left")) okClips++;
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        var sb = new System.Text.StringBuilder();
        sb.Append("[Dodge] 切片 ").Append(Variants.Length * 2).Append(" 张表（768×512 格 / PPU128 / Point / 无压缩 / 8192）");
        sb.Append("、生成 ").Append(okClips).Append("/").Append(Variants.Length * 2).Append(" 个 Clip（15fps 非循环，末帧 OnDodgeEnd）\n");
        foreach (var v in Variants)
            sb.Append("        ").Append(v.Note).Append("  ").Append(v.Frames).Append("帧 = ")
              .Append((v.Frames / Fps).ToString("0.00")).Append("s  ")
              .Append(v.Clip).Append("_Right/Left\n");
        sb.Append("        未改动 Hero.controller（接线用 Tools/接线闪避变体动作）");
        Debug.Log(sb.ToString());
    }

    // ----------------------------------------------------------------
    // 切片
    // ----------------------------------------------------------------
    private static void SliceAll()
    {
        foreach (var v in Variants)
        {
            SliceOne(v, "Right");
            SliceOne(v, "Left");
        }
    }

    private static void SliceOne(Variant v, string side)
    {
        string path = $"{ArtRoot}/{v.Folder}/{v.Prefix}{side}.png";
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti == null)
        {
            Debug.LogError($"[Dodge] 找不到贴图 {path}，跳过");
            return;
        }

        ti.textureType = TextureImporterType.Sprite;
        ti.spriteImportMode = SpriteImportMode.Multiple;
        ti.spritePixelsPerUnit = Ppu;
        ti.filterMode = FilterMode.Point;
        ti.textureCompression = TextureImporterCompression.Uncompressed;
        ti.mipmapEnabled = false;
        ti.maxTextureSize = 8192; // 默认 2048 会把宽表压碎导致切片错位
        ti.alphaIsTransparency = true;

        var prefix = v.Prefix + side;
        int total = v.Cols * v.Rows;
        var metas = new SpriteMetaData[total];
        for (int i = 0; i < total; i++)
        {
            int col = i % v.Cols;
            int rowFromTop = i / v.Cols;   // 阅读顺序自上而下
            metas[i] = new SpriteMetaData
            {
                name = string.Format("{0}_{1:00}", prefix, i + 1), // 按源格阅读顺序连续命名
                // Unity rect 原点在左下 → 行号需上下翻转；单行长条时 y 恒为 0
                rect = new Rect(col * CellW, (v.Rows - 1 - rowFromTop) * CellH, CellW, CellH),
                alignment = (int)SpriteAlignment.Center,
                pivot = new Vector2(0.5f, 0.5f)
            };
        }
        ti.spritesheet = metas;
        ti.SaveAndReimport();
    }

    // ----------------------------------------------------------------
    // Clip（删旧重建保证幂等；复用 HeroAssetBuilder.CreateClip，
    //       内含「动画事件必须在 CreateAsset 之后用 SetAnimationEvents 添加」的防丢失逻辑）
    // ----------------------------------------------------------------
    private static bool BuildClip(Variant v, string side)
    {
        string clipName = v.Clip + "_" + side;
        string clipPath = $"{AnimDir}/{clipName}.anim";
        if (AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath) != null)
            AssetDatabase.DeleteAsset(clipPath);

        string texPath = $"{ArtRoot}/{v.Folder}/{v.Prefix}{side}.png";
        var prefix = v.Prefix + side;

        Sprite[] sprites;
        if (v.Pick == null)
        {
            sprites = HeroAssetBuilder.LoadSprites(texPath, prefix, v.Frames);
        }
        else
        {
            // 手选抽帧：按切片名（前缀_源格号）查找并按 Pick 顺序排列
            var all = AssetDatabase.LoadAllAssetRepresentationsAtPath(texPath);
            var byName = new System.Collections.Generic.Dictionary<string, Sprite>();
            foreach (var o in all)
                if (o is Sprite s) byName[s.name] = s;

            sprites = new Sprite[v.Frames];
            for (int i = 0; i < v.Frames; i++)
                byName.TryGetValue(string.Format("{0}_{1:00}", prefix, v.Pick[i]), out sprites[i]);
        }

        for (int i = 0; i < v.Frames; i++)
        {
            if (sprites[i] != null) continue;
            Debug.LogError($"[Dodge] {texPath} 缺少第 {i + 1} 帧所需切片（Pick={v.Pick?[i]}），中止该 Clip");
            return false;
        }

        HeroAssetBuilder.CreateClip(clipName, sprites, false, EndEvent);
        return true;
    }
}
