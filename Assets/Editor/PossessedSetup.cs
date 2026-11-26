using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 「被同化成臭企鹅」的装配入口（幂等）。
///
/// 做三件事：
///   1. 把 Art/Hero/possessed/*.png 按 Single Sprite + PPU 128 导入
///      （必须和主角 Idle 的 PPU 一致，否则换图会突然变大/变小）
///   2. 在场景 Hero 上补 HypnoPossession + HypnoStackUI 两个组件
///   3. 把左右两张变身图塞进 HypnoPossession 的引用（运行时就不用 Resources.Load）
///
/// 菜单：Tools/主角/变身视觉（幂等）
/// </summary>
public static class PossessedSetup
{
    private const string DIR = "Assets/Art/Hero/possessed";
    private const string RIGHT = DIR + "/PossessedRight.png";
    private const string LEFT = DIR + "/PossessedLeft.png";
    private const float PPU = 128f;      // 与主角 Idle（512px / 128）完全一致

    [MenuItem("Tools/主角/变身视觉（幂等）", false, 10)]
    public static void Run()
    {
        int done = 0;
        done += EnsureImporter(RIGHT) ? 1 : 0;
        done += EnsureImporter(LEFT) ? 1 : 0;
        AssetDatabase.Refresh();

        Sprite spR = AssetDatabase.LoadAssetAtPath<Sprite>(RIGHT);
        Sprite spL = AssetDatabase.LoadAssetAtPath<Sprite>(LEFT);
        if (spR == null) { Debug.LogError("[Possessed] 找不到 " + RIGHT + "，先跑 Tools/pipeline/_make_possessed.py"); return; }

        // ---- 场景 Hero ----
        GameObject hero = GameObject.Find("Hero");
        if (hero == null) hero = GameObject.FindGameObjectWithTag("Player");
        if (hero == null) { Debug.LogError("[Possessed] 场景里找不到 Hero"); return; }

        HypnoPossession hp = hero.GetComponent<HypnoPossession>();
        if (hp == null) hp = hero.AddComponent<HypnoPossession>();

        HypnoStackUI ui = hero.GetComponent<HypnoStackUI>();
        if (ui == null) ui = hero.AddComponent<HypnoStackUI>();

        hp.possessedRight = spR;
        hp.possessedLeft = spL;
        hp.sortingOrder = 10;          // 和 Hero 本体的 SpriteRenderer 同层同序

        // ---- 叠层上限对齐（真源在 PlayerStatusSim，别在两处各写一套） ----
        PlayerStatusSim st = hero.GetComponent<PlayerStatusSim>();
        if (st != null)
        {
            st.hypnoStacksMax = 3;
            hp.fallbackStacksMax = st.hypnoStacksMax;
        }

        EditorUtility.SetDirty(hp);
        EditorUtility.SetDirty(ui);
        if (st != null) EditorUtility.SetDirty(st);
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(hero.scene);

        // ---- 自检输出 ----
        Debug.Log("[Possessed] 装配完成：sprite R=" + spR.name + "(" + spR.rect.width + "x" + spR.rect.height
            + " ppu=" + spR.pixelsPerUnit + ") L=" + (spL != null ? spL.name : "缺失")
            + " | Hero 组件 = HypnoPossession + HypnoStackUI"
            + " | 叠层上限 = " + (st != null ? st.hypnoStacksMax : -1)
            + " | 改动的导入器 = " + done);
    }

    [MenuItem("Tools/主角/检查变身装配", false, 11)]
    public static void Verify()
    {
        GameObject hero = GameObject.Find("Hero");
        if (hero == null) { Debug.LogError("[Possessed] 找不到 Hero"); return; }
        HypnoPossession hp = hero.GetComponent<HypnoPossession>();
        HypnoStackUI ui = hero.GetComponent<HypnoStackUI>();
        PlayerStatusSim st = hero.GetComponent<PlayerStatusSim>();

        System.Text.StringBuilder sb = new System.Text.StringBuilder();
        sb.AppendLine("=== 变身（被同化成臭企鹅）装配检查 ===");
        sb.AppendLine("HypnoPossession: " + (hp != null ? "有" : "缺")
            + (hp != null ? "  右图=" + (hp.possessedRight != null ? hp.possessedRight.name : "null")
                          + "  左图=" + (hp.possessedLeft != null ? hp.possessedLeft.name : "null")
                          + "  挣脱次数=" + hp.pressesNeeded
                          + "  衰减=" + hp.pressDecayPerSecond + "/s"
                          + "  走速=" + hp.walkSpeed : ""));
        sb.AppendLine("HypnoStackUI: " + (ui != null ? "有  ringSize=" + ui.ringSize + "  高度=" + ui.baseHeight : "缺"));
        sb.AppendLine("PlayerStatusSim: " + (st != null
            ? "叠层 " + st.HypnoStacks + "/" + st.HypnoStacksMax
              + "  免疫=" + st.HypnoImmune + "  动作锁=" + st.IsActionLocked
            : "缺"));
        Debug.Log(sb.ToString());
    }

    private static bool EnsureImporter(string path)
    {
        if (!File.Exists(path)) return false;
        TextureImporter ti = AssetImporter.GetAtPath(path) as TextureImporter;
        if (ti == null) return false;

        bool changed = false;
        if (ti.textureType != TextureImporterType.Sprite) { ti.textureType = TextureImporterType.Sprite; changed = true; }
        if (ti.spriteImportMode != SpriteImportMode.Single) { ti.spriteImportMode = SpriteImportMode.Single; changed = true; }
        if (!Mathf.Approximately(ti.spritePixelsPerUnit, PPU)) { ti.spritePixelsPerUnit = PPU; changed = true; }
        if (ti.filterMode != FilterMode.Bilinear) { ti.filterMode = FilterMode.Bilinear; changed = true; }
        if (ti.textureCompression != TextureImporterCompression.Uncompressed)
        {
            ti.textureCompression = TextureImporterCompression.Uncompressed;
            changed = true;
        }
        // pivot 保持 Center —— 主角 Idle 的切片就是 pivot 0.5/0.5，改了对不齐
        if (changed) ti.SaveAndReimport();
        return changed;
    }
}
