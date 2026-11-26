using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 浣熊浪人「完整动作接入」实机验收（2026-11-18）。
///
/// 真进 Play 跑 ~45s，验证 9 条动作在实机里都能被触发：
///   · Walk/Run 巡逻交替（TravelledDistance / TurnCount 佐证真的在走）
///   · Jump 真跳：采样 y 峰值明显高于静止 y
///   · Attack1→Attack2→Attack3 三段连招（comboSequences）
///   · PhaseShift 单动作轮播（与连招交替）
///   · Hurt 由受击事件真触发：中途主动 TakeDamage 一次，采样到 RaccoonHurt
///
/// 沿用必须的两条硬经验：[InitializeOnLoad]+SessionState（域重载存活）、
/// 批处理别加 -nographics（否则抓图全黑）。
///
/// 菜单：Tools/敌人/17 - 浣熊完整行为验收
/// 批处理：-batchmode -executeMethod RaccoonBehaviorSmoke.Run  （不要 -nographics）
/// </summary>
[InitializeOnLoad]
public static class RaccoonBehaviorSmoke
{
    private const string ScenePath = "Assets/Scenes/World_Demo.unity";
    private const string Key = "RaccoonBehaviorSmoke.State";
    private static int _state;           // 0=等Play 1=采样中 2=等退Play
    private static double _t0;
    private static float _sampleT;
    private static float _hurtAt;        // 触发伤害的时刻
    private static bool _hurtDone;
    private static float _yRest, _yPeak, _yMin;
    private static float _x0;
    private static readonly List<string> _clips = new List<string>();
    private static readonly HashSet<string> _seen = new HashSet<string>();
    private static GameObject _rc;
    private static bool _shotJump, _shotCombo, _shotPhase, _shotHurt;
    // 延迟抓图：clip 切换瞬间角色还在起手姿态，等 0.25s 抓动作中段才看得出在干什么
    private static string _pendingShot;
    private static float _pendingT;

    static RaccoonBehaviorSmoke()
    {
        string s = SessionState.GetString(Key, "");
        if (s != "playing" && s != "leaving") return;
        _state = s == "playing" ? 0 : 2;
        _t0 = EditorApplication.timeSinceStartup;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    [MenuItem("Tools/敌人/17 - 浣熊完整行为验收", false, 17)]
    public static void Run()
    {
        if (EditorSceneManager.GetActiveScene().path != ScenePath)
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        SessionState.SetString(Key, "playing");
        _state = 0;
        _t0 = EditorApplication.timeSinceStartup;
        _clips.Clear(); _seen.Clear();
        _shotJump = _shotCombo = _shotPhase = _shotHurt = false;
        _pendingShot = null; _pendingT = 0f;
        _hurtDone = false;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
        EditorApplication.EnterPlaymode();
    }

    private static void Reset(GameObject rc)
    {
        _rc = rc;
        _x0 = rc.transform.position.x;
        _yRest = _yPeak = _yMin = rc.transform.position.y;
        _sampleT = 0f;
        _hurtAt = 14f;   // 采样 14s 后打一下，避开前面的连招/跳跃
    }

    private static void Tick()
    {
        try
        {
            double el = EditorApplication.timeSinceStartup - _t0;
            if (_state == 0)
            {
                if (!EditorApplication.isPlaying) { if (el > 40) Abort("40s 没进 Play"); return; }
                GameObject rc = FindRaccoon();
                if (rc == null) { if (el > 20) Abort("找不到 Raccoon"); return; }
                Reset(rc);
                _state = 1; _t0 = EditorApplication.timeSinceStartup;
                Debug.Log("[BehaviorSmoke] 进 Play，开始采样，restY=" + _yRest.ToString("0.000"));
                return;
            }

            if (_state == 1)
            {
                GameObject rc = FindRaccoon();
                if (rc == null) { Abort("采样中 Raccoon 消失"); return; }
                float dt = (float)(EditorApplication.timeSinceStartup - _t0);
                // 用真实 deltaTime 推进采样计时（批处理帧率低，别用 Tick 间隔）
                _sampleT += Time.deltaTime;

                SeedanceActor actor = rc.GetComponent<SeedanceActor>();
                SpriteRenderer sr = rc.GetComponent<SpriteRenderer>();
                string clip = actor != null && !string.IsNullOrEmpty(actor.CurrentClip)
                    ? actor.CurrentClip
                    : SpriteClip(sr);
                if (clip.Length > 0 && (_clips.Count == 0 || _clips[_clips.Count - 1] != clip))
                    _clips.Add(clip);
                _seen.Add(clip);

                float y = rc.transform.position.y;
                if (y > _yPeak) _yPeak = y;
                if (y < _yMin) _yMin = y;

                // 到点执行延迟抓图（抓动作中段，而不是起手第一帧）
                if (!string.IsNullOrEmpty(_pendingShot) && _sampleT >= _pendingT)
                {
                    Shot(_pendingShot);
                    _pendingShot = null;
                }
                // 采到关键动作各排一张延迟抓图（只排一次）
                if (!_shotJump && clip == "Jump") { _pendingShot = "beh_jump"; _pendingT = _sampleT + 0.25f; _shotJump = true; }
                if (!_shotCombo && (clip == "Attack2" || clip == "Attack3")) { _pendingShot = "beh_combo"; _pendingT = _sampleT + 0.20f; _shotCombo = true; }
                if (!_shotPhase && clip == "PhaseShift") { _pendingShot = "beh_phase"; _pendingT = _sampleT + 0.5f; _shotPhase = true; }
                if (!_shotHurt && clip == "Hurt") { _pendingShot = "beh_hurt"; _pendingT = _sampleT + 0.22f; _shotHurt = true; }

                // 到点主动打一下，验证 Hurt 受击触发
                if (!_hurtDone && _sampleT >= _hurtAt)
                {
                    _hurtDone = true;
                    EnemyHealth hp = rc.GetComponent<EnemyHealth>();
                    if (hp != null)
                    {
                        hp.TakeDamage(DamageInfo.Basic(3f, 1, 0f, 0f));
                        Debug.Log("[BehaviorSmoke] 主动施加伤害 3 点，等待 Hurt 表现");
                    }
                }

                // 采样 40s 收尾（真实时间上限也要兜底，防批处理低帧率卡死）
                if (_sampleT >= 40f || el > 150)
                {
                    SeedanceLocomotion loco = rc.GetComponent<SeedanceLocomotion>();
                    Debug.Log("[BehaviorSmoke] === 采样汇总 ===");
                    Debug.Log("[BehaviorSmoke] clip序列: " + string.Join(" → ", _clips.ToArray()));
                    Debug.Log("[BehaviorSmoke] 见过的clip: " + string.Join(",", new List<string>(_seen).ToArray()));
                    Debug.Log("[BehaviorSmoke] y静止=" + _yRest.ToString("0.000")
                              + " 峰值=" + _yPeak.ToString("0.000")
                              + " 最低=" + _yMin.ToString("0.000")
                              + " 跳高=" + (_yPeak - _yRest).ToString("0.000"));
                    if (loco != null)
                        Debug.Log("[BehaviorSmoke] 位移=" + loco.TravelledDistance.ToString("0.00")
                                  + " 折返=" + loco.TurnCount
                                  + " clip=" + loco.LastClip);
                    Shot("beh_final");
                    SessionState.SetString(Key, "leaving");
                    _state = 2; _t0 = EditorApplication.timeSinceStartup;
                    EditorApplication.ExitPlaymode();
                }
                return;
            }

            // _state == 2：退 Play 后落盘
            if (el > 120) { Abort("退 Play 超时"); return; }
            if (EditorApplication.isPlaying || el < 1.5) return;
            SessionState.EraseString(Key);
            EditorApplication.update -= Tick;
            Debug.Log("[BehaviorSmoke] 验收结束");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
        catch (Exception e) { Abort("Tick 异常：" + e); }
    }

    private static string SpriteClip(SpriteRenderer sr)
    {
        if (sr == null || sr.sprite == null) return "";
        string n = sr.sprite.name;
        int k = n.LastIndexOf('_');
        return k > 0 ? n.Substring(0, k) : n;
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

    private static void Shot(string name)
    {
        Camera cam = Camera.main;
        if (cam == null || _rc == null) return;
        // 和 katana smoke 同款：相机怼到角色身上 + 拉近正交 + 设 RenderTexture.active
        // （缺 active 那行 ReadPixels 会读到空缓冲 → 全灰；缺拉近 → 角色只有几个像素）
        Vector3 keep = cam.transform.position;
        float keepSize = cam.orthographicSize;
        cam.transform.position = new Vector3(_rc.transform.position.x + 0.15f,
                                             _rc.transform.position.y + 0.55f, keep.z);
        cam.orthographicSize = 1.15f;
        int w = 480, h = 480;
        RenderTexture rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32);
        RenderTexture prev = cam.targetTexture;
        RenderTexture prevActive = RenderTexture.active;
        try
        {
            cam.targetTexture = rt;
            cam.Render();
            RenderTexture.active = rt;
            Texture2D tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
            tex.Apply();
            string dir = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Logs");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, name + ".png");
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Debug.Log("[BehaviorSmoke] 抓图 " + path);
            UnityEngine.Object.DestroyImmediate(tex);
        }
        catch (Exception e) { Debug.LogWarning("[BehaviorSmoke] 抓图失败：" + e.Message); }
        finally
        {
            cam.targetTexture = prev;
            RenderTexture.active = prevActive;
            cam.transform.position = keep;
            cam.orthographicSize = keepSize;
            rt.Release();
            UnityEngine.Object.DestroyImmediate(rt);
        }
    }

    private static void Abort(string why)
    {
        Debug.LogError("[BehaviorSmoke] " + why);
        SessionState.EraseString(Key);
        EditorApplication.update -= Tick;
        if (Application.isBatchMode) EditorApplication.Exit(1);
    }
}
