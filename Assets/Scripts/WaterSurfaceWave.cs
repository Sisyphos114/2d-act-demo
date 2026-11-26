// WaterSurfaceWave.cs —— 动态水面波纹（2D Mesh，连续曲线，无 Tile 接缝）
//   挂在 WaterSurface 物体上（MeshFilter + MeshRenderer），渲染在 WaterReflection 上层：
//     - 启动时程序化生成一条横向条带 Mesh（上下两排顶点），宽 width、segments 段；
//     - 每帧只改顶点 Y：主线正弦波 + 半幅二次谐波，相位随时间滚动；
//     - 顶点色：上边沿蓝色实高光，向下 alpha 衰减为 0，形成一条贴着波浪的亮线；
//     - 波纹只围绕物体原点上下起伏，所以把物体放在水位线上即可。
//   [ExecuteAlways]：编辑模式也能实时看到流动，参数改动自动重建网格。
using UnityEngine;

[ExecuteAlways]
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class WaterSurfaceWave : MonoBehaviour
{
    [Header("几何")]
    [Tooltip("条带总宽（世界单位，应不窄于 WaterReflection 水面）")]
    public float width = 340f;
    [Tooltip("横向分段数（越大曲线越平滑）")]
    [Min(8)] public int segments = 480;
    [Tooltip("条带厚度（世界单位，亮线向下渐隐的范围）")]
    [Range(0.02f, 1f)] public float thickness = 0.12f;

    [Header("波纹")]
    [Tooltip("主波幅度（世界单位）")]
    [Range(0f, 1f)] public float amplitude = 0.10f;
    [Tooltip("主波波长（世界单位/一个完整周期）")]
    public float wavelength = 8f;
    [Tooltip("滚动速度（世界单位/秒）")]
    public float scrollSpeed = 2.2f;
    [Tooltip("二次谐波幅度（0=纯单正弦，越大波纹越不规整）")]
    [Range(0f, 1f)] public float harmonic = 0.35f;

    [Header("外观")]
    public Color lineColor = new Color(0.62f, 0.92f, 1.0f, 1f);
    [Tooltip("像素风：把波高量化成 1/16 台阶（连续曲线感时保持关闭）")]
    public bool pixelSnap = false;

    private Mesh mesh;
    private Vector3[] verts;
    private Color[] colors;
    private int[] tris;
    private float scrollPhase;
    private float lastWidth = -1f;
    private int lastSegments = -1;
    private Color lastColor = Color.clear;

    void OnEnable()
    {
        RebuildMesh();
    }

    void OnDisable() => DisposeMesh();
    void OnDestroy() => DisposeMesh();

    void Update()
    {
        if (Application.isPlaying)
            scrollPhase += scrollSpeed * Time.deltaTime;
#if UNITY_EDITOR
        else
            scrollPhase = (float)(UnityEditor.EditorApplication.timeSinceStartup * scrollSpeed);
#endif
        // 尺寸参数变化才重建拓扑；每帧只刷新顶点
        if (!Mathf.Approximately(width, lastWidth) || segments != lastSegments)
            RebuildMesh();
        UpdateVertices();
        UpdateColors();
    }

#if UNITY_EDITOR
    void OnValidate()
    {
        segments = Mathf.Max(8, segments);
        width = Mathf.Max(1f, width);
        wavelength = Mathf.Max(0.1f, wavelength);
        UnityEditor.EditorApplication.delayCall += DelayedRebuild;
    }

    void DelayedRebuild()
    {
        if (this == null) return;
        UnityEditor.EditorApplication.delayCall -= DelayedRebuild;
        if (mesh == null || !Mathf.Approximately(width, lastWidth) || segments != lastSegments)
            RebuildMesh();
        UpdateVertices();
        UpdateColors();
    }
#endif

    private void UpdateColors()
    {
        if (lineColor == lastColor) return;
        int n = segments + 1;
        for (int i = 0; i < n; i++)
        {
            colors[i * 2] = lineColor;
            colors[i * 2 + 1] = new Color(lineColor.r, lineColor.g, lineColor.b, 0f);
        }
        mesh.colors = colors;
        lastColor = lineColor;
    }

    // ---- 条带拓扑：每段一个四边形，顶点 [上边 i, 下边 i] 交错 ----
    private void RebuildMesh()
    {
        if (mesh == null)
        {
            mesh = new Mesh { name = "WaterSurfaceWaveMesh" };
            mesh.MarkDynamic();
            GetComponent<MeshFilter>().mesh = mesh;
        }
        mesh.Clear();

        int n = segments + 1;
        verts = new Vector3[n * 2];
        colors = new Color[n * 2];
        tris = new int[segments * 6];

        for (int i = 0; i < n; i++)
        {
            float x = -width * 0.5f + width * i / segments;
            verts[i * 2] = new Vector3(x, 0f, 0f);       // 上边（波峰沿）
            verts[i * 2 + 1] = new Vector3(x, -thickness, 0f); // 下边（渐隐底）
            colors[i * 2] = lineColor;
            colors[i * 2 + 1] = new Color(lineColor.r, lineColor.g, lineColor.b, 0f);
        }

        int t = 0;
        for (int i = 0; i < segments; i++)
        {
            int a = i * 2, b = a + 1, c = a + 2, d = a + 3;
            tris[t++] = a; tris[t++] = c; tris[t++] = b;
            tris[t++] = c; tris[t++] = d; tris[t++] = b;
        }

        mesh.vertices = verts;
        mesh.colors = colors;
        mesh.triangles = tris;
        mesh.RecalculateBounds();

        lastWidth = width;
        lastSegments = segments;
    }

    private void UpdateVertices()
    {
        if (mesh == null || verts == null) return;

        float k = 2f * Mathf.PI / Mathf.Max(0.001f, wavelength);
        for (int i = 0; i <= segments; i++)
        {
            float x = -width * 0.5f + width * i / segments;
            // 主波 + 半幅倍频谐波（速度略不同，避免图案重复死板）
            float y = amplitude * Mathf.Sin(x * k - scrollPhase * k);
            y += amplitude * harmonic * 0.5f * Mathf.Sin(x * k * 2f - scrollPhase * k * 1.6f + 1.3f);
            if (pixelSnap) y = Mathf.Round(y * 16f) / 16f;

            verts[i * 2].y = y;
            verts[i * 2 + 1].y = y - thickness;
        }
        mesh.vertices = verts;
    }

    private void DisposeMesh()
    {
        if (mesh == null) return;
        if (Application.isPlaying) Destroy(mesh);
        else DestroyImmediate(mesh);
        mesh = null;
    }
}
