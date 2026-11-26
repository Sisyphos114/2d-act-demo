// WaterBuilder.cs —— 动画水面一键构建（菜单 Tools → 构建动画水面）
//   1. 4 张贴图导入设置（主层/高光 Single PPU100；流水/水草 Multiple 网格 PPU45）
//   2. 生成一个循环 AnimationClip（流水 12fps × 52帧）
//   3. 生成一个单状态 AnimatorController
//   4. 场景层级 Water：Highlight(order3) / Flow(order2,动画) / Base(order1,半透明0.55) / Grass(order0,静态)
using UnityEngine;
using UnityEditor;
using UnityEditor.Animations;
using System.Collections.Generic;
using System.IO;
using System.Linq;

public static class WaterBuilder
{
    private const string ArtDir   = "Assets/Art/Water";
    private const string AnimDir  = "Assets/Art/Water/Animations";

    private const int   FlowCols = 4, FlowRows = 13, FlowCount = 52;
    private const int   FlowCW = 800, FlowCH = 449, FlowSheetH = 5837;
    private const int   GrassCols = 4, GrassRows = 12, GrassCount = 48;
    private const int   GrassCW = 800, GrassCH = 450, GrassSheetH = 5400;

    [MenuItem("Tools/构建动画水面")]
    public static void Build()
    {
        if (!Directory.Exists(AnimDir)) Directory.CreateDirectory(AnimDir);

        SetupStatic("WaterBase.png", 100);
        SetupStatic("WaterHighlight.png", 100);
        SetupGrid("WaterFlow.png", FlowCW, FlowCH, FlowCols, FlowRows, FlowCount, FlowSheetH, 45);
        SetupGrid("WaterGrass.png", GrassCW, GrassCH, GrassCols, GrassRows, GrassCount, GrassSheetH, 45);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        var flowSprites  = LoadSprites("WaterFlow", "WaterFlow.png", FlowCount);

        var flowClip  = CreateClip("WaterFlow_Clip",  flowSprites, 12);

        var flowCtrl  = CreateController("WaterFlow", flowClip);

        BuildSceneHierarchy(flowCtrl);

        EditorUtility.DisplayDialog("动画水面", "构建完成。\n\nWater 层级已创建：\nHighlight(3) / Flow(2) / Base(1,半透明) / Grass(0)", "好");
    }

    // ---------------- 导入设置 ----------------

    private static void SetupStatic(string file, int ppu)
    {
        string path = ArtDir + "/" + file;
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        ti.textureType = TextureImporterType.Sprite;
        ti.spriteImportMode = SpriteImportMode.Single;
        ti.spritePixelsPerUnit = ppu;
        ti.mipmapEnabled = false;
        ti.filterMode = FilterMode.Bilinear;
        ti.textureCompression = TextureImporterCompression.Uncompressed;
        ti.alphaIsTransparency = true;
        ti.wrapMode = TextureWrapMode.Clamp;
        ti.SaveAndReimport();
    }

    private static void SetupGrid(string file, int cw, int ch, int cols, int rows, int count, int sheetH, int ppu)
    {
        string path = ArtDir + "/" + file;
        var ti = AssetImporter.GetAtPath(path) as TextureImporter;
        ti.textureType = TextureImporterType.Sprite;
        ti.spriteImportMode = SpriteImportMode.Multiple;
        ti.spritePixelsPerUnit = ppu;
        ti.mipmapEnabled = false;
        ti.filterMode = FilterMode.Bilinear;
        ti.textureCompression = TextureImporterCompression.Uncompressed;
        ti.alphaIsTransparency = true;
        ti.wrapMode = TextureWrapMode.Clamp;

        string baseName = Path.GetFileNameWithoutExtension(file);
        var metas = new List<SpriteMetaData>();
        for (int i = 0; i < count; i++)
        {
            int c = i % cols, r = i / cols;
            // Unity 纹理坐标自下而上
            var smd = new SpriteMetaData();
            smd.name = baseName + "_" + i;
            smd.rect = new Rect(c * cw, sheetH - (r + 1) * ch, cw, ch);
            smd.alignment = (int)SpriteAlignment.Center;
            smd.pivot = new Vector2(0.5f, 0.5f);
            metas.Add(smd);
        }
        ti.spritesheet = metas.ToArray();
        ti.SaveAndReimport();
    }

    // ---------------- 资源生成 ----------------

    private static Sprite[] LoadSprites(string baseName, string sheetFile, int count)
    {
        var all = AssetDatabase.LoadAllAssetsAtPath(ArtDir + "/" + sheetFile);
        var map = new Dictionary<string, Sprite>();
        foreach (var o in all)
            if (o is Sprite s) map[s.name] = s;

        var result = new Sprite[count];
        for (int i = 0; i < count; i++)
            result[i] = map[baseName + "_" + i];
        return result;
    }

    private static AnimationClip CreateClip(string name, Sprite[] sprites, int fps)
    {
        string path = AnimDir + "/" + name + ".anim";
        var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
        if (clip == null)
        {
            clip = new AnimationClip();
            AssetDatabase.CreateAsset(clip, path);
        }
        clip.frameRate = fps;

        float step = 1f / fps;
        var keyframes = new ObjectReferenceKeyframe[sprites.Length];
        for (int i = 0; i < sprites.Length; i++)
        {
            keyframes[i] = new ObjectReferenceKeyframe();
            keyframes[i].time = i * step;
            keyframes[i].value = sprites[i];
        }

        var binding = new EditorCurveBinding();
        binding.path = "";
        binding.type = typeof(SpriteRenderer);
        binding.propertyName = "m_Sprite";
        AnimationUtility.SetObjectReferenceCurve(clip, binding, keyframes);

        var settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.loopTime = true;
        AnimationUtility.SetAnimationClipSettings(clip, settings);

        EditorUtility.SetDirty(clip);
        AssetDatabase.SaveAssets();
        return clip;
    }

    private static AnimatorController CreateController(string name, AnimationClip clip)
    {
        string path = AnimDir + "/" + name + ".controller";
        var ctrl = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
        if (ctrl == null)
        {
            ctrl = AnimatorController.CreateAnimatorControllerAtPath(path);
            var state = ctrl.layers[0].stateMachine.AddState(name);
            state.motion = clip;
            ctrl.layers[0].stateMachine.defaultState = state;
        }
        else
        {
            var states = ctrl.layers[0].stateMachine.states;
            states[0].state.motion = clip;
        }
        EditorUtility.SetDirty(ctrl);
        return ctrl;
    }

    // ---------------- 场景层级 ----------------

    private static void BuildSceneHierarchy(AnimatorController flowCtrl)
    {
        var existing = GameObject.Find("Water");
        if (existing != null) Object.DestroyImmediate(existing);

        var root = new GameObject("Water");

        var hi = MakeChild(root, "WaterHighlight", "WaterHighlight.png", null);
        var flow = MakeChild(root, "WaterFlow", "WaterFlow.png", "WaterFlow_0");
        var bse = MakeChild(root, "WaterBase", "WaterBase.png", null);
        var grs = MakeChild(root, "WaterGrass", "WaterGrass.png", "WaterGrass_0");

        hi.GetComponent<SpriteRenderer>().sortingOrder = 3;
        flow.GetComponent<SpriteRenderer>().sortingOrder = 2;
        bse.GetComponent<SpriteRenderer>().sortingOrder = 1;
        bse.GetComponent<SpriteRenderer>().color = new Color(1f, 1f, 1f, 0.55f); // 半透明 → 透过看水草
        grs.GetComponent<SpriteRenderer>().sortingOrder = 0;
        // 水草：不挂 Animator，固定第一帧静态图（彻底消除帧切换抖动）

        var fa = flow.AddComponent<Animator>();
        fa.runtimeAnimatorController = flowCtrl;

        EditorUtility.SetDirty(root);
        MarkSceneDirty();
    }

    private static GameObject MakeChild(GameObject parent, string name, string spriteFile, string subSprite)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent.transform, false);
        var sr = go.AddComponent<SpriteRenderer>();
        string path = ArtDir + "/" + spriteFile;
        if (string.IsNullOrEmpty(subSprite))
            sr.sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
        else
            sr.sprite = AssetDatabase.LoadAllAssetsAtPath(path)
                        .FirstOrDefault(o => (o as Sprite)?.name == subSprite) as Sprite;
        return go;
    }

    private static void MarkSceneDirty()
    {
        var scene = UnityEditor.SceneManagement.EditorSceneManager.GetActiveScene();
        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
    }
}
