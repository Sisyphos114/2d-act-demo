// WaterReflection.cs —— 像素风 2D 水面控制器
//   挂在水面 Quad（WaterSurface）上。每帧创建镜像反射相机，
//   把场景渲进 RenderTexture，写进材质 _ReflectionTex。
//   [ExecuteAlways]：编辑模式下也实时预览（无需进 Play）。
//   反射相机渲染前后自动关/开水面自身 Renderer，避免自我反射。
using UnityEngine;
using UnityEngine.Rendering;

[ExecuteAlways]
[RequireComponent(typeof(Renderer))]
public class WaterReflection : MonoBehaviour
{
    [Header("反射内容（默认 Everything）")]
    public LayerMask reflectLayers = ~0;
    [Header("反射贴图分辨率比例（0.5 更省性能，1 最清晰）")]
    [Range(0.25f, 1f)] public float resolutionScale = 0.75f;

    [Header("渲染排序（同 Sprite Renderer）")]
    [Tooltip("Sorting Layer，默认 Default 层")]
    [SerializeField] private int sortingLayerID = 0;
    [Tooltip("Order in Layer，同层内的前后顺序")]
    [SerializeField] private int sortingOrder = 10;

    [Header("水面外观（实时写入 Shader）")]
    [Tooltip("水面底色（偏亮的蓝绿色）")]
    public Color surfaceColor = new Color(0.18f, 0.55f, 0.72f, 1f);
    [Tooltip("深水颜色（偏暗的蓝绿色）")]
    public Color deepColor = new Color(0.04f, 0.22f, 0.30f, 1f);
    [Tooltip("反射强度")]
    [Range(0f, 1f)] public float reflectionStrength = 0.6f;
    [Tooltip("高光颜色")]
    public Color glowColor = new Color(0.75f, 0.95f, 1.0f, 1f);
    [Tooltip("高光带宽度")]
    [Range(0f, 0.15f)] public float glowWidth = 0.04f;
    [Tooltip("高光强度")]
    [Range(0f, 2f)] public float glowIntensity = 1.2f;
    [Tooltip("高光柔和度（像素风格建议调小）")]
    [Range(0.001f, 0.1f)] public float glowSoftness = 0.02f;
    [Tooltip("深水染色强度")]
    [Range(0f, 1f)] public float depthTint = 0.6f;
    [Tooltip("底部渐隐")]
    [Range(0f, 1f)] public float bottomFade = 0.5f;
    [Tooltip("像素风格（硬边高光）")]
    public bool pixelStyle = true;

    private Renderer waterRenderer;
    private Camera reflCam;
    private RenderTexture rt;
    private MaterialPropertyBlock mpb;
    private static readonly int ReflTexID = Shader.PropertyToID("_ReflectionTex");
    private static readonly int SurfaceColorID = Shader.PropertyToID("_SurfaceColor");
    private static readonly int DeepColorID = Shader.PropertyToID("_DeepColor");
    private static readonly int ReflectionStrengthID = Shader.PropertyToID("_ReflectionStrength");
    private static readonly int GlowColorID = Shader.PropertyToID("_GlowColor");
    private static readonly int GlowWidthID = Shader.PropertyToID("_GlowWidth");
    private static readonly int GlowIntensityID = Shader.PropertyToID("_GlowIntensity");
    private static readonly int GlowSoftnessID = Shader.PropertyToID("_GlowSoftness");
    private static readonly int DepthTintID = Shader.PropertyToID("_DepthTint");
    private static readonly int BottomFadeID = Shader.PropertyToID("_BottomFade");
    private static readonly int PixelStyleID = Shader.PropertyToID("_PixelStyle");

    // 挂到反射相机上：渲染本帧前关掉水面，渲染后恢复
    private class CamHook : MonoBehaviour
    {
        public WaterReflection owner;
        void OnPreRender() { if (owner != null && owner.waterRenderer != null) owner.waterRenderer.enabled = false; }
        void OnPostRender() { if (owner != null && owner.waterRenderer != null) owner.waterRenderer.enabled = true; }
    }

    void OnEnable()
    {
        waterRenderer = GetComponent<Renderer>();
        ApplySorting();
        mpb = new MaterialPropertyBlock();

        var go = new GameObject("WaterReflectionCam");
        go.hideFlags = HideFlags.HideAndDontSave;
        reflCam = go.AddComponent<Camera>();
        var hook = go.AddComponent<CamHook>();
        hook.owner = this;
    }

    void OnDisable()
    {
        if (reflCam != null) DestroyImmediate(reflCam.gameObject);
        reflCam = null;
        if (rt != null) { rt.Release(); DestroyImmediate(rt); }
        rt = null;
    }

    void LateUpdate()
    {
        Camera mainCam = Camera.main;
        if (mainCam == null || reflCam == null || waterRenderer == null) return;

        // 1) 反射相机 = 主相机关于水面线的镜像
        float waterY = transform.position.y + transform.lossyScale.y * 0.5f;
        reflCam.CopyFrom(mainCam);
        Vector3 cp = mainCam.transform.position;
        reflCam.transform.position = new Vector3(cp.x, 2f * waterY - cp.y, cp.z);
        reflCam.transform.rotation = mainCam.transform.rotation;
        reflCam.cullingMask = reflectLayers;
        reflCam.clearFlags = CameraClearFlags.SolidColor;
        reflCam.backgroundColor = new Color(0f, 0f, 0f, 0f);
        reflCam.depth = mainCam.depth - 1f;

        // 2) RenderTexture 跟随屏幕尺寸
        int w = Mathf.Max(8, Mathf.RoundToInt(mainCam.pixelWidth * resolutionScale));
        int h = Mathf.Max(8, Mathf.RoundToInt(mainCam.pixelHeight * resolutionScale));
        if (rt == null || rt.width != w || rt.height != h)
        {
            if (rt != null) { rt.Release(); DestroyImmediate(rt); }
            rt = new RenderTexture(w, h, 16, RenderTextureFormat.ARGB32);
            rt.name = "WaterReflectionRT";
            rt.Create();
        }
        reflCam.targetTexture = rt;

        // 3) 写进材质 PropertyBlock（不污染材质资产）
        mpb.SetTexture(ReflTexID, rt);
        mpb.SetColor(SurfaceColorID, surfaceColor);
        mpb.SetColor(DeepColorID, deepColor);
        mpb.SetFloat(ReflectionStrengthID, reflectionStrength);
        mpb.SetColor(GlowColorID, glowColor);
        mpb.SetFloat(GlowWidthID, glowWidth);
        mpb.SetFloat(GlowIntensityID, glowIntensity);
        mpb.SetFloat(GlowSoftnessID, glowSoftness);
        mpb.SetFloat(DepthTintID, depthTint);
        mpb.SetFloat(BottomFadeID, bottomFade);
        mpb.SetFloat(PixelStyleID, pixelStyle ? 1f : 0f);
        waterRenderer.SetPropertyBlock(mpb);

        // 编辑模式手动触发渲染
        if (!Application.isPlaying)
            reflCam.Render();
    }

    private void ApplySorting()
    {
        if (waterRenderer == null) return;
        waterRenderer.sortingLayerID = sortingLayerID;
        waterRenderer.sortingOrder = sortingOrder;
    }

#if UNITY_EDITOR
    void OnValidate()
    {
        if (waterRenderer == null) waterRenderer = GetComponent<Renderer>();
        ApplySorting();
    }
#endif
}
