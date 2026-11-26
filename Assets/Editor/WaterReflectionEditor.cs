// WaterReflectionEditor.cs —— WaterReflection 的自定义 Inspector
//   为 MeshRenderer 水面补齐完整的可视化参数面板：
//   反射设置 + 水面外观（颜色/高光/遮罩）+ 渲染排序
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

[CustomEditor(typeof(WaterReflection))]
[CanEditMultipleObjects]
public class WaterReflectionEditor : Editor
{
    private SerializedProperty reflectLayers;
    private SerializedProperty resolutionScale;

    private SerializedProperty surfaceColor;
    private SerializedProperty deepColor;
    private SerializedProperty reflectionStrength;
    private SerializedProperty glowColor;
    private SerializedProperty glowWidth;
    private SerializedProperty glowIntensity;
    private SerializedProperty glowSoftness;
    private SerializedProperty depthTint;
    private SerializedProperty bottomFade;
    private SerializedProperty pixelStyle;

    private SerializedProperty sortingLayerID;
    private SerializedProperty sortingOrder;

    void OnEnable()
    {
        reflectLayers       = serializedObject.FindProperty("reflectLayers");
        resolutionScale     = serializedObject.FindProperty("resolutionScale");

        surfaceColor        = serializedObject.FindProperty("surfaceColor");
        deepColor           = serializedObject.FindProperty("deepColor");
        reflectionStrength  = serializedObject.FindProperty("reflectionStrength");
        glowColor           = serializedObject.FindProperty("glowColor");
        glowWidth           = serializedObject.FindProperty("glowWidth");
        glowIntensity       = serializedObject.FindProperty("glowIntensity");
        glowSoftness        = serializedObject.FindProperty("glowSoftness");
        depthTint           = serializedObject.FindProperty("depthTint");
        bottomFade          = serializedObject.FindProperty("bottomFade");
        pixelStyle          = serializedObject.FindProperty("pixelStyle");

        sortingLayerID      = serializedObject.FindProperty("sortingLayerID");
        sortingOrder        = serializedObject.FindProperty("sortingOrder");
    }

    public override void OnInspectorGUI()
    {
        serializedObject.Update();

        // === 反射设置 ===
        EditorGUILayout.LabelField("Reflection", EditorStyles.boldLabel);
        EditorGUILayout.PropertyField(reflectLayers);
        EditorGUILayout.PropertyField(resolutionScale);
        EditorGUILayout.Space(6);

        // === 水面外观 ===
        EditorGUILayout.LabelField("Water Appearance", EditorStyles.boldLabel);
        EditorGUILayout.PropertyField(surfaceColor, new GUIContent("Surface Color", "水面底色（偏亮的蓝绿色）"));
        EditorGUILayout.PropertyField(deepColor, new GUIContent("Deep Color", "深水颜色（偏暗的蓝绿色）"));
        EditorGUILayout.PropertyField(reflectionStrength);
        EditorGUILayout.Space(4);

        EditorGUILayout.LabelField("Surface Glow", EditorStyles.miniBoldLabel);
        EditorGUILayout.PropertyField(glowColor, new GUIContent("Glow Color", "高光带颜色"));
        EditorGUILayout.PropertyField(glowWidth, new GUIContent("Glow Width", "高光带离水面线的宽度"));
        EditorGUILayout.PropertyField(glowIntensity);
        EditorGUILayout.PropertyField(glowSoftness, new GUIContent("Glow Softness", "像素风格建议调小"));
        EditorGUILayout.Space(4);

        EditorGUILayout.LabelField("Underwater Mask", EditorStyles.miniBoldLabel);
        EditorGUILayout.PropertyField(depthTint, new GUIContent("Depth Tint", "越深越浓的染色强度"));
        EditorGUILayout.PropertyField(bottomFade, new GUIContent("Bottom Fade", "底部渐隐程度"));
        EditorGUILayout.Space(4);

        EditorGUILayout.PropertyField(pixelStyle, new GUIContent("Pixel Style", "硬边高光"));
        EditorGUILayout.Space(6);

        // === 渲染排序 ===
        EditorGUILayout.LabelField("Additional Settings", EditorStyles.boldLabel);

        SortingLayer[] layers = SortingLayer.layers;
        string[] names = new string[layers.Length];
        int currentIndex = -1;
        for (int i = 0; i < layers.Length; i++)
        {
            names[i] = layers[i].name;
            if (layers[i].id == sortingLayerID.intValue)
                currentIndex = i;
        }
        if (currentIndex < 0)
        {
            currentIndex = 0;
            EditorGUILayout.HelpBox("当前 Sorting Layer 已不存在，将回落到 Default。", MessageType.Warning);
        }
        int newIndex = EditorGUILayout.Popup(new GUIContent("Sorting Layer"), currentIndex, names);
        if (newIndex != currentIndex)
            sortingLayerID.intValue = layers[newIndex].id;

        EditorGUILayout.PropertyField(sortingOrder, new GUIContent("Order in Layer"));

        serializedObject.ApplyModifiedProperties();
    }
}
