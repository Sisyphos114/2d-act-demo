using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 浣熊浪人 Play 冒烟（2026-11-17）：真正进 Play 跑几秒，确认「实机里能看到、在动、脚底踩地」。
///
/// **必须用 [InitializeOnLoad] + SessionState**：进 Play 会触发域重载，静态字段和
/// EditorApplication.update 订阅在重载后全部丢失 —— 2026-11-17 第一版就把自己跑丢了，
/// 表现是批处理永远停在 Play 里不出来（日志只剩每秒一条 audio listener 警告）。
/// 所以状态写进 SessionState（跨域重载存活），每次重载由静态构造函数重新挂 Tick。
///
/// 抓图走 RenderTexture（Camera.targetTexture + ReadPixels），不依赖屏幕捕获。
/// 批处理模式**别加** -nographics，否则没有图形设备、ReadPixels 出全黑。
///
/// 菜单：Tools/敌人/15 - 浣熊浪人 Play 冒烟
/// 批处理：-batchmode -executeMethod RaccoonPlaySmoke.Run   （不要 -nographics）
/// </summary>
[InitializeOnLoad]
public static class RaccoonPlaySmoke
{
    private const string ScenePath = "Assets/Scenes/World_Demo.unity";
    private const string Key = "RaccoonPlaySmoke.State";

    private static int _state;        // 0=等 Play 稳定  1=已抓图、等退出 Play
    private static double _t0;
    private static readonly System.Collections.Generic.List<string> _clips =
        new System.Collections.Generic.List<string>();

    /// <summary>采样当前 sprite 名，按前缀（RaccoonWalk_06 → RaccoonWalk）记账。</summary>
    private static void Sample()
    {
        GameObject rc = FindRaccoon();
        if (rc == null) return;
        SpriteRenderer sr = rc.GetComponent<SpriteRenderer>();
        string n = (sr != null && sr.sprite != null) ? sr.sprite.name : "";
        if (n.Length == 0) return;
        int k = n.LastIndexOf('_');
        string clip = k > 0 ? n.Substring(0, k) : n;
        if (_clips.Count == 0 || _clips[_clips.Count - 1] != clip) _clips.Add(clip);
    }

    private static void LogClips()
    {
        Debug.Log("[RaccoonPlaySmoke] 采样到的 clip 序列（去连续重复）：" + string.Join(" → ", _clips.ToArray()));
    }

    private static GameObject FindRaccoon()
    {
        foreach (GameObject go in Resources.FindObjectsOfTypeAll<GameObject>())
        {
            if (go.name != "Raccoon") continue;
            if (go.scene.IsValid() && go.scene.isLoaded) return go;
        }
        return null;
    }

    static RaccoonPlaySmoke()
    {
        string s = SessionState.GetString(Key, "");
        if (s != "playing" && s != "leaving") return;
        _state = s == "playing" ? 0 : 1;
        _t0 = EditorApplication.timeSinceStartup;
        EditorApplication.update -= Tick;     // 幂等，避免重复挂
        EditorApplication.update += Tick;
    }

    [MenuItem("Tools/敌人/15 - 浣熊浪人 Play 冒烟", false, 15)]
    public static void Run()
    {
        if (EditorSceneManager.GetActiveScene().path != ScenePath)
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);

        SessionState.SetString(Key, "playing");
        _state = 0;
        _clips.Clear();
        _t0 = EditorApplication.timeSinceStartup;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;      // 域重载后构造函数会重新挂，这里先顶上
        EditorApplication.EnterPlaymode();
    }

    private static void Tick()
    {
        try
        {
            double el = EditorApplication.timeSinceStartup - _t0;

            if (_state == 0)
            {
                if (!EditorApplication.isPlaying)
                {
                    if (el > 40) Abort("40s 还没进 Play");
                    return;
                }
                if (el < 1.0) return;

                // 逐帧采样 sprite 名，看 locomotion（Walk/Run）与周期演示（Attack1）是否真的在播。
                Sample();
                if (_clips.Contains("RaccoonAttack1"))
                {
                    Capture();
                    LogClips();
                    _state = 1;
                    SessionState.SetString(Key, "leaving");
                    _t0 = EditorApplication.timeSinceStartup;
                    EditorApplication.ExitPlaymode();
                    return;
                }
                if (el > 30)          // 30s 还没轮到 Attack1 就别等了（间隔 4.5s，正常 15s 内必出）
                {
                    Capture();
                    LogClips();
                    Debug.LogWarning("[RaccoonPlaySmoke] 30s 内没抓到 Attack1，见上面采样");
                    _state = 1;
                    SessionState.SetString(Key, "leaving");
                    _t0 = EditorApplication.timeSinceStartup;
                    EditorApplication.ExitPlaymode();
                }
                return;
            }

            // _state == 1：退出 Play 后再等 1.5s 落盘
            if (el > 90) { Abort("退 Play 超时"); return; }
            if (EditorApplication.isPlaying || el < 1.5) return;

            SessionState.EraseString(Key);
            EditorApplication.update -= Tick;
            Debug.Log("[RaccoonPlaySmoke] 冒烟结束");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
        catch (Exception e)
        {
            Abort("Tick 异常：" + e);
        }
    }

    private static void Abort(string why)
    {
        Debug.LogError("[RaccoonPlaySmoke] " + why);
        SessionState.EraseString(Key);
        EditorApplication.update -= Tick;
        if (Application.isBatchMode) EditorApplication.Exit(1);
    }

    private static void Capture()
    {
        GameObject rc = FindRaccoon();
        if (rc == null) { Debug.LogError("[RaccoonPlaySmoke] 运行场景里找不到 Raccoon"); return; }

        SpriteRenderer sr = rc.GetComponent<SpriteRenderer>();
        BoxCollider2D col = rc.GetComponent<BoxCollider2D>();
        Camera cam = Camera.main;
        string sprite = (sr != null && sr.sprite != null) ? sr.sprite.name : "(无)";
        string flip = sr != null ? (sr.flipX ? "flipX=开" : "flipX=关") : "";
        float feet = col != null ? col.bounds.min.y : rc.transform.position.y;
        float x = rc.transform.position.x;
        string inView = "?";
        if (cam != null)
        {
            float hw = cam.orthographicSize * cam.aspect;
            inView = (x > cam.transform.position.x - hw && x < cam.transform.position.x + hw) ? "是" : "否";
        }
        Debug.Log("[RaccoonPlaySmoke] 位置x=" + x.ToString("0.00")
                  + " 脚底y=" + feet.ToString("0.000")
                  + " sprite=" + sprite + " " + flip
                  + " sorting=" + (sr != null ? sr.sortingLayerName + "/" + sr.sortingOrder : "-")
                  + " 相机x=" + (cam != null ? cam.transform.position.x.ToString("0.00") : "-")
                  + " 在画面内=" + inView);

        if (cam == null) return;

        // 批处理模式帧率极低，CameraFollowPlayer 的 Lerp 在 4s 内只挪了不到 1u
        // （实测相机 x=6.69，玩家 x=14.64）→ 抓图前把相机摆到稳态位置，否则拍到的是旧区域。
        GameObject player = GameObject.FindWithTag("Player");
        if (player != null)
        {
            Vector3 cp = cam.transform.position;
            cam.transform.position = new Vector3(player.transform.position.x, cp.y, cp.z);
            Debug.Log("[RaccoonPlaySmoke] 玩家x=" + player.transform.position.x.ToString("0.00")
                      + " 相机已摆到稳态 x=" + cam.transform.position.x.ToString("0.00"));
        }

        int w = 960, h = 540;
        RenderTexture rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
        RenderTexture prev = cam.targetTexture;
        RenderTexture prevActive = RenderTexture.active;
        try
        {
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            byte[] png = tex.EncodeToPNG();
            string outPath = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Logs/raccoon_play.png");
            File.WriteAllBytes(outPath, png);
            Debug.Log("[RaccoonPlaySmoke] 抓图 → " + outPath + " (" + png.Length + " bytes)");
            UnityEngine.Object.DestroyImmediate(tex);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[RaccoonPlaySmoke] 抓图失败：" + e.Message);
        }
        finally
        {
            cam.targetTexture = prev;
            RenderTexture.active = prevActive;
            rt.Release();
            UnityEngine.Object.DestroyImmediate(rt);
        }
    }
}
