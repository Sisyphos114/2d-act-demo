using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 史莱姆动作贴图「调色后重新导入」。
///
/// 背景（2026-11-27）：Idle 是手绘素材（201 色、大片硬色块、深蓝紫），
/// Walk / Attack / AttackHop / Hurt / Death 是 AI 视频抽帧（4 万色的渐变、发灰发白）。
/// 两套贴图在游戏里切换时颜色和清晰度明显不是一套。
///
/// 统一工作由工程外的脚本完成（像素级，Unity 里做不了）：
///   python Tools/pipeline/slime_regrade.py
/// 它把每个动作的 RGB 统计对齐 Idle、3x3 中值去噪、再把色阶最近邻映射到 Idle 的 201 色调色板。
/// 原图备份为 sheet_R.png.bak。
///
/// 本菜单只负责把改好的 png 立刻重导入并校验参数（filterMode / PPU / 尺寸 / 切片数），
/// 免得等 Unity 自己发现文件变化。
///
/// 菜单：Tools/敌人/10 - 重新导入史莱姆贴图（调色后）
/// </summary>
public static class SlimeRegradeMenu
{
    const string ROOT = "Assets/Art/Enemy/史莱姆";
    static readonly string[] Actions = { "Walk", "Attack", "AttackHop", "Hurt", "Death" };

    [MenuItem("Tools/敌人/10 - 重新导入史莱姆贴图（调色后）", false, 10)]
    public static void Reimport()
    {
        AssetDatabase.Refresh();

        var report = new System.Text.StringBuilder();
        report.AppendLine("[史莱姆调色] 重导入动作贴图");

        foreach (string act in Actions)
        {
            string png = ROOT + "/" + act + "/sheet_R.png";
            if (System.IO.File.Exists(png) == false)
            {
                report.AppendLine("  " + act + "：缺 " + png);
                continue;
            }
            AssetDatabase.ImportAsset(png, ImportAssetOptions.ForceUpdate);

            var ti = AssetImporter.GetAtPath(png) as TextureImporter;
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(png);
            if (ti == null || tex == null) { report.AppendLine("  " + act + "：读不到导入器/贴图"); continue; }

            int sprites = 0;
            foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(png))
                if (o is Sprite) sprites++;

            int expect = Mathf.Max(1, (tex.width / 512) * (tex.height / 512));
            report.AppendLine(string.Format(
                "  {0,-10} {1}x{2}  filter={3}  PPU={4}  切片 {5}/{6}  {7}",
                act, tex.width, tex.height, ti.filterMode, ti.spritePixelsPerUnit,
                sprites, expect,
                (ti.filterMode == FilterMode.Point && Mathf.Approximately(ti.spritePixelsPerUnit, 128f) && sprites == expect)
                    ? "OK" : "⚠ 参数不符"));
        }

        AssetDatabase.SaveAssets();
        Debug.Log(report.ToString());
    }

    /// <summary>只读校验：不重导入，只看 5 张表当前参数是否还是 Point / PPU128 / 切片正确。</summary>
    [MenuItem("Tools/敌人/11 - 校验史莱姆贴图参数（只读）", false, 11)]
    public static void Validate()
    {
        var report = new System.Text.StringBuilder();
        report.AppendLine("[史莱姆] 参数校验");
        foreach (string act in Actions)
        {
            string png = ROOT + "/" + act + "/sheet_R.png";
            var ti = AssetImporter.GetAtPath(png) as TextureImporter;
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(png);
            if (ti == null || tex == null) { report.AppendLine("  " + act + "：找不到"); continue; }
            int sprites = 0;
            foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(png)) if (o is Sprite) sprites++;
            report.AppendLine(string.Format("  {0,-10} {1}x{2} filter={3} PPU={4} 切片={5}",
                act, tex.width, tex.height, ti.filterMode, ti.spritePixelsPerUnit, sprites));
        }
        Debug.Log(report.ToString());
    }
}
