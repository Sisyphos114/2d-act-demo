using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// M02-3：统一 Assets/Art/Tiles 下地形/装饰图集的导入设置（幂等）。
///
/// 菜单：Tools/统一地形纹理导入设置
///
/// 修正内容（含 **平台覆盖**，这是 M00 发现的 P0-2 / P0-3）：
///   - textureCompression = Uncompressed（基础平台 + Standalone + WebGL 覆盖全部改掉）
///   - maxTextureSize      = 4096（同上，消除 2048 导致的 07_DecorativeProps 2170px 被压到 2048）
///   - filterMode          = Point
///   - mipmapEnabled       = false
///   - alphaIsTransparency = true
///   - npotScale           = None
///
/// 【不会】改动 `ChatGPT Image*.png`（与本体系无关的 8192 原图）与 Assets/Art/Tiles/DeepBlue/ 下的新瓦片。
/// </summary>
public static class TileTextureImportFix
{
    public const string Dir = "Assets/Art/Tiles";
    private const int MaxSize = 4096;

    private static readonly string[] SkipPrefixes = { "ChatGPT Image" };

    [MenuItem("Tools/统一地形纹理导入设置")]
    public static void Fix()
    {
        var files = Directory.GetFiles(Dir, "*.png", SearchOption.TopDirectoryOnly);
        var report = new List<string>();
        int changed = 0;

        foreach (var f in files)
        {
            string name = Path.GetFileName(f);
            bool skip = false;
            foreach (var p in SkipPrefixes) if (name.StartsWith(p)) skip = true;
            if (skip) { report.Add("SKIP  " + name); continue; }

            string path = Dir + "/" + name;
            var ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti == null) { report.Add("MISS  " + name); continue; }

            var before = Describe(ti);

            // 按贴图实际尺寸算需要的 2 的幂档位（够用即可，避免 07 的 2170px 被 2048 压掉）
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
            int need = 128;
            if (tex != null) need = Mathf.NextPowerOfTwo(Mathf.Max(tex.width, tex.height));
            need = Mathf.Clamp(need, 128, MaxSize);

            // ---- 基础平台（= DefaultTexturePlatform）----
            ti.textureCompression = TextureImporterCompression.Uncompressed;
            ti.maxTextureSize = need;
            ti.filterMode = FilterMode.Point;
            ti.mipmapEnabled = false;
            ti.alphaIsTransparency = true;
            ti.npotScale = TextureImporterNPOTScale.None;
            ti.wrapMode = TextureWrapMode.Clamp;

            // ---- 关于 Standalone / WebGL 覆盖条目 ----
            // 这些 .meta 条目原写着 `textureCompression: 1 / maxTextureSize: 2048`，但同块的
            // `overridden: 0` 表示 **未启用覆盖**，构建时回落到基础平台设置。
            // M00 的 P0-2 / P0-3 就是只看 raw meta 数值、没看 `overridden` 造成的误读。
            // 这里显式打开覆盖并写成 Uncompressed（maxTextureSize 只是"上限钳制"，
            // 不会给小于该值的小图带来额外显存开销，故统一给 need 即可）。
            foreach (var platform in new[] { "Standalone", "WebGL" })
            {
                var ps = ti.GetPlatformTextureSettings(platform);
                ps.overridden = true;
                ps.maxTextureSize = need;
                ps.textureCompression = TextureImporterCompression.Uncompressed;
                ps.format = TextureImporterFormat.Automatic;
                ti.SetPlatformTextureSettings(ps);
            }

            // TextureImporter 的设置必须 SaveAndReimport 才会写进 .meta
            ti.SaveAndReimport();

            var after = Describe(AssetImporter.GetAtPath(path) as TextureImporter);
            if (before != after) { changed++; report.Add("FIX   " + name + "\n        before: " + before + "\n        after : " + after); }
            else report.Add("OK    " + name);
        }

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        Debug.Log("[TileImportFix] 处理 " + files.Length + " 张，改动 " + changed + " 张：\n" + string.Join("\n", report));
    }

    private static string Describe(TextureImporter ti)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append("base[comp=" + (int)ti.textureCompression + ",max=" + ti.maxTextureSize + ",filter=" + (int)ti.filterMode + ",mip=" + (ti.mipmapEnabled ? 1 : 0) + "]");
        foreach (var platform in new[] { "Standalone", "WebGL" })
        {
            var ps = ti.GetPlatformTextureSettings(platform);
            if (ps.overridden)
                sb.Append(" " + platform + "[comp=" + (int)ps.textureCompression + ",max=" + ps.maxTextureSize + "]");
        }
        return sb.ToString();
    }
}
