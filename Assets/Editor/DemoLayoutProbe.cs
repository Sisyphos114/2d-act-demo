using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 试构图探针：进 Play 后把主角/对手逐个摆到候选位置上，各抓一张 1920×1080 JPG，
/// 用来一次性挑出「两人都完整、不被灌木/围栏挡住」的取景，免得每换一次位置就录一整段。
///   -batchmode -executeMethod DemoLayoutProbe.Run
/// 输出：Demo/layouts/layout_A.jpg ...
/// </summary>
[InitializeOnLoad]
public static class DemoLayoutProbe
{
    private const string Key = "DemoLayoutProbe.State";
    private const int W = 1920, H = 1080;

    // 候选：(主角 x, 对手相对主角的 x 偏移)
    private static readonly Vector2[] Spots =
    {
        new Vector2(14.64f,  2.00f),   // A 当前取景（灌木在前）
        new Vector2(12.60f,  2.10f),   // B 左移一格
        new Vector2(10.60f,  2.10f),   // C 帐篷前
        new Vector2(17.60f,  2.10f),   // D 拱门右、土台脚
        new Vector2(19.60f,  2.10f),   // E 贴土台
        new Vector2(12.60f, -2.10f),   // F 对手在左（反向）
    };

    private static Camera _cam;
    private static RenderTexture _rt;
    private static Texture2D _tex;
    private static HeroController _hero;
    private static Transform _enemy;
    private static float _heroY;
    private static int _idx;
    private static double _t0;
    private static int _state;   // 0=等 Play 1=摆位中 2=完成

    static DemoLayoutProbe()
    {
        if (SessionState.GetString(Key, "") != "rec") return;
        _state = 0;
        _t0 = EditorApplication.timeSinceStartup;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/World_Demo.unity", OpenSceneMode.Single);
        SessionState.SetString(Key, "rec");
        Directory.CreateDirectory(Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Demo", "layouts"));
        _state = 0;
        _idx = 0;
        _t0 = EditorApplication.timeSinceStartup;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
        EditorApplication.EnterPlaymode();
    }

    private static void Tick()
    {
        try
        {
            double wall = EditorApplication.timeSinceStartup - _t0;
            if (_state == 0)
            {
                if (!EditorApplication.isPlaying) { if (wall > 60) Exit(1); return; }
                if (wall < 0.5) return;

                _hero = UnityEngine.Object.FindObjectOfType<HeroController>();
                _cam = Camera.main;
                if (_hero == null || _cam == null) { Debug.LogError("[LayoutProbe] 找不到主角或相机"); Exit(1); return; }

                // 对手 = 带独立武器精灵件的那一只（浣熊浪人）
                _enemy = null;
                foreach (EnemyHealth hp in Resources.FindObjectsOfTypeAll<EnemyHealth>())
                {
                    if (hp == null || !hp.gameObject.scene.IsValid() || !hp.gameObject.activeInHierarchy) continue;
                    if (hp.GetComponentInChildren<WeaponAttach>() == null) continue;
                    _enemy = hp.transform;
                    break;
                }
                if (_enemy == null) { Debug.LogError("[LayoutProbe] 找不到持刀敌人"); Exit(1); return; }

                _heroY = _hero.transform.position.y;
                _rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32) { antiAliasing = 1 };
                _tex = new Texture2D(W, H, TextureFormat.RGB24, false);
                Debug.Log("[LayoutProbe] 主角基准 y=" + _heroY.ToString("0.00"));
                Next();
                return;
            }

            if (_state == 1)
            {
                // 等 0.45s 让物理/朝向稳定，再抓这一张
                if (wall < 0.45) return;
                Grab();
                _idx++;
                Next();
                return;
            }
        }
        catch (Exception e) { Debug.LogError("[LayoutProbe] " + e); Exit(1); }
    }

    private static void Next()
    {
        if (_idx >= Spots.Length) { Exit(0); return; }
        Vector2 s = Spots[_idx];
        _hero.transform.position = new Vector3(s.x, _heroY, _hero.transform.position.z);
        _enemy.position = new Vector3(s.x + s.y, _heroY + 0.12f, _enemy.position.z);
        Rigidbody2D rb = _enemy.GetComponentInChildren<Rigidbody2D>();
        if (rb != null) rb.velocity = Vector2.zero;

        // 相机是 Lerp 跟随（smoothSpeed 0.08），瞬移后会拖半秒才追上，直接按新位置重算构图
        CameraFollowPlayer cfp = _cam != null ? _cam.GetComponent<CameraFollowPlayer>() : null;
        if (cfp != null)
        {
            cfp.ApplyFraming();
            Vector3 cp = _cam.transform.position;
            _cam.transform.position = new Vector3(s.x, cp.y, cp.z);   // x 也直接对齐，别等 lerp
        }

        _state = 1;
        _t0 = EditorApplication.timeSinceStartup;
        Debug.Log("[LayoutProbe] 摆位 " + (char)('A' + _idx) + "：主角 x=" + s.x.ToString("0.00")
                  + "，对手 x=" + (s.x + s.y).ToString("0.00"));
    }

    private static void Grab()
    {
        RenderTexture prev = RenderTexture.active;
        try
        {
            _cam.targetTexture = _rt;
            _cam.Render();
            RenderTexture.active = _rt;
            _tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
            _tex.Apply();
            string p = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Demo", "layouts",
                                    "layout_" + (char)('A' + _idx) + ".jpg");
            File.WriteAllBytes(p, _tex.EncodeToJPG(95));
            Debug.Log("[LayoutProbe] 已存 " + p);
        }
        catch (Exception e) { Debug.LogWarning("[LayoutProbe] 抓图失败：" + e.Message); }
        finally
        {
            _cam.targetTexture = null;
            RenderTexture.active = prev;
        }
    }

    private static void Exit(int code)
    {
        SessionState.EraseString(Key);
        EditorApplication.update -= Tick;
        Debug.Log("[LayoutProbe] 结束 code=" + code);
        if (Application.isBatchMode) EditorApplication.Exit(code);
    }
}
