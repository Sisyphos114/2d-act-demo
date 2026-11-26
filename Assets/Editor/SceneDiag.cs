using System;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 一次性诊断：把「当前场景 / 主角点 / 所有相机的名字与位置」打进日志。
/// 用于排查录制时画面只有天空（相机根本没跟着主角）到底是谁的问题。
///   -batchmode -executeMethod SceneDiag.Run -logFile _diag.log
/// </summary>
[InitializeOnLoad]
public static class SceneDiag
{
    private const string Key = "SceneDiag.State";
    private static int _state;
    private static double _t0;
    private static string _scene;

    static SceneDiag()
    {
        if (SessionState.GetString(Key, "") != "rec") return;
        _scene = SessionState.GetString(Key + ".scene", "");
        _state = 0;
        _t0 = EditorApplication.timeSinceStartup;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    public static void Run()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/SampleScene.unity", OpenSceneMode.Single);
        Dump("静态场景");
        SessionState.SetString(Key, "rec");
        SessionState.SetString(Key + ".scene", "Assets/Scenes/SampleScene.unity");
        _state = 0;
        _t0 = EditorApplication.timeSinceStartup;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
        EditorApplication.EnterPlaymode();
    }

    private static void Tick()
    {
        double wall = EditorApplication.timeSinceStartup - _t0;
        if (_state == 0)
        {
            if (!EditorApplication.isPlaying) { if (wall > 60) { Finish(); } return; }
            if (wall < 0.4) return;             // 等一帧，让运行时组件都挂上
            Dump("Play 0.4s");
            _state = 1;
            _t0 = EditorApplication.timeSinceStartup;
            return;
        }
        if (!EditorApplication.isPlaying) { Finish(); return; }
        if (wall > 5) { EditorApplication.ExitPlaymode(); }
    }

    private static void Finish()
    {
        SessionState.EraseString(Key);
        SessionState.EraseString(Key + ".scene");
        EditorApplication.update -= Tick;
        if (Application.isBatchMode) EditorApplication.Exit(0);
    }

    private static void Dump(string tag)
    {
        var sb = new StringBuilder();
        sb.AppendLine("===== " + tag + " =====");
        sb.AppendLine("activeScene = " + EditorSceneManager.GetActiveScene().path);

        PlayerController pc = UnityEngine.Object.FindObjectOfType<PlayerController>();
        HeroController hero = UnityEngine.Object.FindObjectOfType<HeroController>();
        sb.AppendLine("PlayerController = " + (pc != null ? pc.name + " @ " + P(pc.transform.position) : "null"));
        sb.AppendLine("HeroController   = " + (hero != null ? hero.name + " @ " + P(hero.transform.position) : "null"));

        Camera main = Camera.main;
        sb.AppendLine("Camera.main = " + (main != null ? main.name + " @ " + P(main.transform.position)
                      + " ortho=" + main.orthographic + " size=" + main.orthographicSize + " depth=" + main.depth : "null"));

        Camera[] cams = UnityEngine.Object.FindObjectsOfType<Camera>();
        sb.AppendLine("相机总数 = " + cams.Length);
        foreach (Camera c in cams)
        {
            sb.AppendLine("  · " + c.name + " @ " + P(c.transform.position)
                          + " size=" + c.orthographicSize + " depth=" + c.depth
                          + " enabled=" + c.enabled + " active=" + c.isActiveAndEnabled
                          + " tag=" + c.tag);
        }

        var follow = UnityEngine.Object.FindObjectOfType<CameraFollowPlayer>();
        sb.AppendLine("CameraFollowPlayer = " + (follow != null ? follow.name + " enabled=" + follow.enabled : "null"));

        Debug.Log("[SceneDiag]\n" + sb);
    }

    private static string P(Vector3 v)
    {
        return "(" + v.x.ToString("0.00") + "," + v.y.ToString("0.00") + "," + v.z.ToString("0.00") + ")";
    }
}
