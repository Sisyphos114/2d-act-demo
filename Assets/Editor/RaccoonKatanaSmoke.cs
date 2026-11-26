using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 浣熊浪人 · 武士刀挂载实机验收（2026-11-17）。
///
/// 三段抓图，各验一个风险点：
///   1) idle  —— 同格画布对位是否精确（刀是否压在腰侧、没有整体偏移）；
///   2) flip  —— 角色朝左时刀是否跟着镜像（flipX 只镜像自己那一个 Renderer，
///               子节点不会自动翻，全靠 WeaponAttach 每帧同步）；
///   3) attack —— 蹲下动作腰线下移 30px，逐 clip 偏移是否把刀拉回腰上。
///
/// 沿用 RaccoonPlaySmoke 的两条硬经验：
///   · 必须 [InitializeOnLoad] + SessionState（进 Play 触发域重载，静态状态全丢）；
///   · 批处理**不能加** -nographics，否则 ReadPixels 全黑。
/// 另外批处理帧率极低，相机 Lerp 追不上玩家 → 抓图前把相机直接摆到角色身上并拉近。
///
/// 菜单：Tools/敌人/16 - 浣熊浪人 武士刀验收
/// 批处理：-batchmode -executeMethod RaccoonKatanaSmoke.Run  （不要 -nographics）
/// </summary>
[InitializeOnLoad]
public static class RaccoonKatanaSmoke
{
    private const string ScenePath = "Assets/Scenes/World_Demo.unity";
    private const string Key = "RaccoonKatanaSmoke.State";
    private const float ZoomSize = 1.05f;

    private static int _stage;
    private static double _t0;
    private static GameObject _rc;
    private static SeedanceActor _actor;
    private static SpriteRenderer _bodySr;
    private static WeaponAttach _weapon;

    static RaccoonKatanaSmoke()
    {
        string s = SessionState.GetString(Key, "");
        if (s != "playing" && s != "leaving") return;
        _stage = s == "playing" ? 0 : 99;
        _t0 = EditorApplication.timeSinceStartup;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    [MenuItem("Tools/敌人/16 - 浣熊浪人 武士刀验收", false, 16)]
    public static void Run()
    {
        if (EditorSceneManager.GetActiveScene().path != ScenePath)
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        SessionState.SetString(Key, "playing");
        _stage = 0;
        _t0 = EditorApplication.timeSinceStartup;
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
        EditorApplication.EnterPlaymode();
    }

    private static void Tick()
    {
        try
        {
            double el = EditorApplication.timeSinceStartup - _t0;

            if (_stage == 0)
            {
                if (!EditorApplication.isPlaying) { if (el > 40) Abort("40s 没进 Play"); return; }
                if (el < 1.2) return;
                if (!Resolve()) return;
                // 停掉 root 上**所有** MonoBehaviour（SeedanceActor / SeedanceLocomotion / Brain /
                // EnemyMotor …），否则 locomotion 每帧 Play(Walk)+SetDir 会把我们摆的
                // clip 和朝向全部抢回去 —— 第一版只关了 SeedanceActor 不管用，因为
                // 关掉组件只停 Unity 的 Update 回调，外部照样能调它的 public 方法。
                // WeaponAttach 挂在子节点上，不受影响。
                foreach (MonoBehaviour mb in _rc.GetComponents<MonoBehaviour>())
                    if (mb != null) mb.enabled = false;
                _bodySr.flipX = false;
                _actor.HoldFrame("Idle", 0);
                _stage = 1; _t0 = EditorApplication.timeSinceStartup;
                return;
            }

            // 每个 stage 都是「先等 0.4s 让 LateUpdate 把挂点/朝向写实，再抓图」。
            // 2026-11-17 第一版是「设置完立刻抓图」，抓到的是上一帧状态，误报成
            // 「body flipX=True 但 weapon flipX=False」——其实只是没等到 LateUpdate。
            if (_stage == 1)
            {
                if (el < 0.4) return;
                Report("Idle");
                Capture("katana_1_idle");
                _bodySr.flipX = true;                 // 强制朝左
                _stage = 2; _t0 = EditorApplication.timeSinceStartup;
                return;
            }

            if (_stage == 2)
            {
                if (el < 0.4) return;
                Report("朝左镜像");
                Capture("katana_2_flip");
                _bodySr.flipX = false;
                _actor.HoldFrame("Attack1", 6);        // 蹲下的那一格
                _stage = 3; _t0 = EditorApplication.timeSinceStartup;
                return;
            }

            if (_stage == 3)
            {
                if (el < 0.4) return;
                Report("Attack1 蹲");
                Capture("katana_3_attack1");
                _stage = 4; _t0 = EditorApplication.timeSinceStartup;
                return;
            }

            // 2026-11-18：逐帧偏移验收 —— Jump 腾空帧(frame3) 与深蹲帧(frame8)，
            // 腰线跨度 47px，单 clip 偏移贴不住，逐帧表必须把刀拉回腰上。
            if (_stage == 4)
            {
                if (el < 0.4) return;
                _actor.HoldFrame("Jump", 3);
                Report("Jump 腾空 f3");
                Capture("katana_4_jump_air");
                _stage = 5; _t0 = EditorApplication.timeSinceStartup;
                return;
            }

            if (_stage == 5)
            {
                if (el < 0.4) return;
                _actor.HoldFrame("Jump", 8);
                Report("Jump 深蹲 f8");
                Capture("katana_5_jump_crouch");
                _stage = 6; _t0 = EditorApplication.timeSinceStartup;
                return;
            }

            // 2026-11-18：Hurt 受击后仰（frame5 腰线最低 291），单偏移 -14 是否把刀拉回腰上
            if (_stage == 6)
            {
                if (el < 0.4) return;
                _actor.HoldFrame("Hurt", 5);
                Report("Hurt f5");
                Capture("katana_6_hurt");
                _stage = 7; _t0 = EditorApplication.timeSinceStartup;
                return;
            }

            // 2026-11-18：PhaseShift 趴地捡帽 —— hiddenClips 应让刀整段隐藏
            if (_stage == 7)
            {
                if (el < 0.4) return;
                _actor.HoldFrame("PhaseShift", 10);   // 趴地爬行的中间帧
                if (_weapon != null) _weapon.ForceSync();   // 不等低帧率的 LateUpdate，立即刷新
                Report("PhaseShift 趴地 f10");
                Capture("katana_7_phase_prone");
                _stage = 8; _t0 = EditorApplication.timeSinceStartup;
                return;
            }

            if (_stage == 8)
            {
                if (el < 0.4) return;
                SessionState.SetString(Key, "leaving");
                _stage = 99; _t0 = EditorApplication.timeSinceStartup;
                EditorApplication.ExitPlaymode();
                return;
            }

            // 退 Play
            if (el > 90) { Abort("退 Play 超时"); return; }
            if (EditorApplication.isPlaying || el < 1.2) return;
            SessionState.EraseString(Key);
            EditorApplication.update -= Tick;
            Debug.Log("[RaccoonKatanaSmoke] 验收结束");
            if (Application.isBatchMode) EditorApplication.Exit(0);
        }
        catch (Exception e) { Abort("Tick 异常：" + e); }
    }

    private static bool Resolve()
    {
        if (_rc != null) return true;
        foreach (GameObject go in Resources.FindObjectsOfTypeAll<GameObject>())
        {
            if (go.name != "Raccoon" || !go.scene.IsValid() || !go.scene.isLoaded) continue;
            _rc = go;
            _actor = go.GetComponent<SeedanceActor>();
            _bodySr = go.GetComponent<SpriteRenderer>();
            _weapon = go.GetComponentInChildren<WeaponAttach>(true);
            return _actor != null && _bodySr != null;
        }
        return false;
    }

    private static void Report(string tag)
    {
        if (!Resolve()) return;
        string w = "[RaccoonKatanaSmoke][" + tag + "] ";
        if (_weapon == null) { Debug.LogError(w + "没找到 WeaponAttach"); return; }
        SpriteRenderer wsr = _weapon.weapon;
        Debug.Log(w
            + "body flipX=" + _bodySr.flipX
            + " | weapon flipX=" + (wsr != null ? wsr.flipX.ToString() : "-")
            + " sprite=" + (wsr != null && wsr.sprite != null ? wsr.sprite.name : "(空)")
            + " order=" + (wsr != null ? wsr.sortingOrder : -1)
            + " clip=" + (_actor != null ? _actor.CurrentClip : "-")
            + " frame=" + (_actor != null ? _actor.CurrentFrame.ToString() : "-")
            + " localPos=" + (_weapon.transform.localPosition.ToString("0.000"))
            + " px=" + _weapon.EffectivePx()
            + " enabled=" + (wsr != null && wsr.enabled));
    }

    private static void Capture(string name)
    {
        Camera cam = Camera.main;
        if (cam == null) { Debug.LogError("[RaccoonKatanaSmoke] 没有主相机"); return; }
        if (!Resolve()) return;

        // 批处理帧率低、CameraFollowPlayer 的 Lerp 追不上 → 直接把镜头怼到角色身上
        Vector3 keep = cam.transform.position;
        float keepSize = cam.orthographicSize;
        cam.transform.position = new Vector3(_rc.transform.position.x + 0.15f,
                                             _rc.transform.position.y + 0.55f,
                                             keep.z);
        cam.orthographicSize = ZoomSize;

        int w = 720, h = 720;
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
            string dir = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Logs");
            Directory.CreateDirectory(dir);
            string outPath = Path.Combine(dir, name + ".png");
            File.WriteAllBytes(outPath, png);
            Debug.Log("[RaccoonKatanaSmoke] 抓图 → " + outPath + " (" + png.Length + " bytes)");
            UnityEngine.Object.DestroyImmediate(tex);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[RaccoonKatanaSmoke] 抓图失败：" + e.Message);
        }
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
        Debug.LogError("[RaccoonKatanaSmoke] " + why);
        SessionState.EraseString(Key);
        EditorApplication.update -= Tick;
        if (Application.isBatchMode) EditorApplication.Exit(1);
    }
}
