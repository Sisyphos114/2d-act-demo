using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 展示视频「导演脚本」：逐段离线渲染（2026-11-21）。
///
/// 为什么这么做：
///   · 实时录屏帧率飘、失误多、每段不能单独重跑；
///   · 这里用 Time.captureFramerate=60 把逻辑时钟钉死，再用主相机渲到 RenderTexture
///     逐帧 ReadPixels 存 PNG —— 帧数严格 = 秒数 × 60，动画与物理同步，不会掉帧。
///   · 判定框由 TechOverlay 的 GL 绘制负责，它走相机渲染所以能进 RenderTexture；
///     HUD 是 OnGUI、进不了 RenderTexture，文字与血条全部走后期合成（见 log.csv）。
///
/// 每段一个时间段函数，互不依赖，坏哪段重跑哪段：
///   -batchmode -executeMethod DemoDirector.RunS01
/// 不要加 -nographics，否则没有渲染设备。
///
/// 存盘：Demo/frames/Sxx/f0000.png ... + Demo/frames/Sxx/log.csv（TechOverlay 写的黑匣子）
/// </summary>
[InitializeOnLoad]
public static class DemoDirector
{
    private const string ScenePath = "Assets/Scenes/World_Demo.unity";
    private const string Key = "DemoDirector.State";
    private const int W = 1920, H = 1080, FPS = 60;

    private static int _state;          // 0=等 Play 1=录制中 2=收尾
    private static string _seg = "S01";
    private static float _dur = 7f;
    private static float _t;
    private static int _frame;
    private static string _dir;
    private static double _wall0;

    private static Camera _cam;
    private static RenderTexture _rt;
    private static Texture2D _tex;
    private static PlayerController _pc;
    private static HeroController _hero;
    private static LightAttackCombo _atk;
    private static TechOverlay _ov;
    private static bool _hooked;
    private static bool _capturing;
    private static CameraFollowPlayer _follow;
    private static Vector3 _camBase;
    private static bool _placed;
    private static float _faceDir = 1f;
    private static Transform _duelTarget;      // S02 里被追着打的那只
    private static SeedanceActor _showcase;    // S07 里被摆拍的那只（浣熊浪人）
    private static int _showIdx = -1;
    private static int _step = -1;             // S05/S06 的分步标记
    private static float _parryClock;
    private static float _parryNext;
    private static float _dodgeNext;
    private const float StageHeroX = 10.60f;   // S02/S03 舞台点（Demo/layouts/layout_C 挑出来的空地）
    private const float StageAiX = 77.5f;      // S05 的营地机位（实测平地）

    // S07：9 条基础动作 + 3 段连招 + 3 个特写，合计正好 20.0s（= 排片表 S07 的时长）。
    // 特写挑的是「刀最容易穿帮」的三条：Jump（腾空帧跨 47px）、PhaseShift（整段隐藏刀）、
    // Combo2/Combo3（帧里自带刀，要隐藏独立贴图）。
    private static readonly string[] ShowNames =
    {
        "Idle", "Walk", "Run", "Jump", "Attack1", "Attack2", "Attack3", "Hurt", "PhaseShift",
        "IaiSlash", "Combo2", "Combo3",
        "Jump", "PhaseShift", "Combo2", "Combo3",
    };
    private static readonly float[] ShowDurs =
    {
        0.9f, 0.9f, 0.9f, 0.9f, 0.9f, 0.9f, 0.9f, 0.9f, 1.4f,
        1.3f, 1.6f, 1.7f,
        2.0f, 2.0f, 1.4f, 1.4f,
    };
    private const float ShowCloseupAt = 13.2f;   // 从这里开始推近景

    static DemoDirector()
    {
        if (SessionState.GetString(Key, "") != "rec") return;
        Resume();
    }

    // ==================== 入口 ====================

    [MenuItem("Tools/展示视频/01 录 S01 世界巡览（7s）", false, 101)]
    public static void RunS01() { Start("S01", 7f); }

    [MenuItem("Tools/展示视频/02 录 S02 战斗与判定（18s）", false, 102)]
    public static void RunS02() { Start("S02", 18f); }

    /// <summary>先跑 4s 试构图（同一个 S02 目录，正式跑会覆盖），确认取景再跑全段。</summary>
    [MenuItem("Tools/展示视频/02b 试构图 S02（4s）", false, 103)]
    public static void RunS02Quick() { Start("S02", 4f); }

    /// <summary>
    /// S03 的第三段素材：同一套判定、把打击特效关掉（只留判定框与位移），4 秒。
    /// 拼段见 Tools/pipeline/make_s03.py（①原速 ②0.25× 都取 S02，③取这 4 秒）。
    /// </summary>
    [MenuItem("Tools/展示视频/03 录 S03 关特效版（4s）", false, 104)]
    public static void RunS03FxOff() { Start("S03", 4f); }

    /// <summary>S07：浣熊浪人武器独立精灵件 20s（9 条基础动作 + 3 段连招 + 3 个特写）。</summary>
    [MenuItem("Tools/展示视频/07 录 S07 浣熊武器（20s）", false, 107)]
    public static void RunS07() { _showIdx = -1; Start("S07", 20f); }

    /// <summary>S05：敌人 AI 20s。一次录制里三次换机位（哥布林包抄 / 弓箭手预警 / Boss），
    /// 换点压在 12.0s 与 16.0s 的硬切上，剪的时候直接按这两刀切。</summary>
    [MenuItem("Tools/展示视频/05 录 S05 敌人 AI（20s）", false, 105)]
    public static void RunS05() { _step = -1; Start("S05", 20f); }

    /// <summary>S06：武士精英 12s。主角不主动打，只按 Y 招架见切，让武士负责攻。</summary>
    [MenuItem("Tools/展示视频/06 录 S06 武士精英（12s）", false, 106)]
    public static void RunS06() { _step = -1; Start("S06", 12f); }

    /// <summary>S08：奶蛙催眠链 6s。奶蛙摆到主角面前，主角不还手，只看催眠叠加与转化。</summary>
    [MenuItem("Tools/展示视频/08 录 S08 奶蛙催眠（6s）", false, 108)]
    public static void RunS08() { _step = -1; Start("S08", 6f); }

    /// <summary>S04：闪避与无敌帧 10s。弓箭手在 6.5u 外放箭，主角反复翻滚穿箭。</summary>
    [MenuItem("Tools/展示视频/04 录 S04 无敌帧（10s）", false, 104)]
    public static void RunS04() { _step = -1; Start("S04", 10f); }

    public static void Start(string seg, float dur, string scenePath = null)
    {
        if (string.IsNullOrEmpty(scenePath)) scenePath = ScenePath;
        if (EditorSceneManager.GetActiveScene().path != scenePath)
            EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);

        _seg = seg;
        _dur = dur;
        SessionState.SetString(Key, "rec");
        SessionState.SetString(Key + ".seg", seg);
        SessionState.SetFloat(Key + ".dur", dur);
        SessionState.SetString(Key + ".scene", scenePath);

        string root = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Demo", "frames");
        _dir = Path.Combine(root, seg);
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        Directory.CreateDirectory(_dir);

        _state = 0;
        _t = 0f;
        _frame = 0;
        _wall0 = EditorApplication.timeSinceStartup;

        Hook();
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
        EditorApplication.EnterPlaymode();
    }

    private static void Resume()
    {
        _seg = SessionState.GetString(Key + ".seg", "S01");
        _dur = SessionState.GetFloat(Key + ".dur", 7f);        string root = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Demo", "frames");
        _dir = Path.Combine(root, _seg);
        Directory.CreateDirectory(_dir);
        _t = 0f;
        _frame = 0;
        _state = 0;
        _wall0 = EditorApplication.timeSinceStartup;
        Hook();
        EditorApplication.update -= Tick;
        EditorApplication.update += Tick;
    }

    private static void Hook()
    {
        if (_hooked) return;
        Camera.onPostRender -= OnPostRender;
        Camera.onPostRender += OnPostRender;
        _hooked = true;
    }

    // ==================== 主循环 ====================

    private static void Tick()
    {
        try
        {
            double wall = EditorApplication.timeSinceStartup - _wall0;

            if (_state == 0)
            {
                if (!EditorApplication.isPlaying)
                {
                    if (wall > 60) Abort("60s 没进 Play");
                    return;
                }
                if (!Bind()) return;
                Time.captureFramerate = FPS;
                BeginTimeline();
                _state = 1;
                _wall0 = EditorApplication.timeSinceStartup;
                Debug.Log("[DemoDirector] 开始录制 " + _seg + " 时长 " + _dur + "s，输出 " + _dir);
                return;
            }

            if (_state == 1)
            {
                // 帧推进与抓帧都在 OnPostRender 里做，这里只兜底超时
                if (wall > _dur * 4 + 120) Abort("录制超时 wall=" + wall.ToString("0"));
                return;
            }

            if (_state == 2)
            {
                if (EditorApplication.isPlaying) return;
                SessionState.EraseString(Key);
                SessionState.EraseString(Key + ".seg");
                SessionState.EraseString(Key + ".dur");
                EditorApplication.update -= Tick;
                Camera.onPostRender -= OnPostRender;
                _hooked = false;
                Debug.Log("[DemoDirector] " + _seg + " 完成，共 " + _frame + " 帧");
                if (Application.isBatchMode) EditorApplication.Exit(0);
            }
        }
        catch (Exception e) { Abort("Tick 异常：" + e); }
    }

    private static bool Bind()
    {
        _cam = Camera.main;
        if (_cam == null) { Abort("找不到 Camera.main"); return false; }
        _pc = UnityEngine.Object.FindObjectOfType<PlayerController>();
        _hero = UnityEngine.Object.FindObjectOfType<HeroController>();
        _atk = UnityEngine.Object.FindObjectOfType<LightAttackCombo>();
        if (_pc == null) { Abort("找不到 PlayerController"); return false; }

        _ov = TechOverlay.Ensure();
        _ov.Rescan();
        _ov.BeginRecording(_dir);

        // S03 的第三拍要演示「关掉打击特效只剩判定框」，只在这段里静音特效
        CombatFeedback.fxMuted = (_seg == "S03");

        if (_rt == null)
        {
            _rt = new RenderTexture(W, H, 24, RenderTextureFormat.ARGB32) { antiAliasing = 1 };
            _tex = new Texture2D(W, H, TextureFormat.RGB24, false);
        }
        // 直接把相机的输出挂到 RT 上：之后每帧 onPostRender 触发时 RT 里已经画好了，
        // 只需要 ReadPixels。这样每帧只渲染一次（在回调里再调 camera.Render 会递归触发自己）。
        _cam.targetTexture = _rt;
        return true;
    }

    private static void OnPostRender(Camera c)
    {
        if (_state != 1 || _capturing) return;
        if (c != _cam) return;
        if (!EditorApplication.isPlaying) return;
        _capturing = true;
        try
        {
            // 时间轴驱动
            float dt = Time.deltaTime;
            if (dt <= 0f) dt = 1f / FPS;      // captureFramerate 下正常是 1/60
            _t += dt;
            ApplyTimeline(_seg, _t);

            // 相机这一帧已经渲进 _rt，直接读
            RenderTexture prevActive = RenderTexture.active;
            try
            {
                RenderTexture.active = _rt;
                _tex.ReadPixels(new Rect(0, 0, W, H), 0, 0);
                _tex.Apply();
                // 用 JPG(q95) 而不是 PNG：1920×1080 的 EncodeToPNG 约 0.5s/帧，
                // 全片 8700 帧要录一个多小时；JPG 约 60ms，全片十几分钟，画质对像素风够用。
                File.WriteAllBytes(Path.Combine(_dir, "f" + _frame.ToString("D4") + ".jpg"),
                                   _tex.EncodeToJPG(95));
            }
            catch (Exception e)
            {
                Debug.LogWarning("[DemoDirector] 抓帧失败：" + e.Message);
            }
            finally
            {
                RenderTexture.active = prevActive;
            }

            _frame++;
            if (_frame % 60 == 0)
                Debug.Log("[DemoDirector] " + _seg + " 帧 " + _frame + " / " + Mathf.RoundToInt(_dur * FPS));

            if (_t >= _dur)
            {
                _ov.EndRecording();
                _state = 2;
                _wall0 = EditorApplication.timeSinceStartup;
                if (_cam != null) _cam.targetTexture = null;
                EditorApplication.ExitPlaymode();
            }
        }
        finally { _capturing = false; }
    }

    // ==================== 各段时间轴 ====================

    private static void BeginTimeline()
    {
        // 每段开始前统一清掉调试输入，避免上一段残留
        if (_pc != null) _pc.debugMoveInput = 0f;
        if (_atk != null) _atk.debugAutoPlay = false;
        if (_ov != null) _ov.drawBoxes = true;
        _placed = false;
        _duelTarget = null;

        switch (_seg)
        {
            case "S01":
                // 主角留在原地，靠相机横移带出世界（主角自己跑会向左掉下悬崖、向右撞土台，
                // 实测第 178 帧就是 Death_Left）。相机断开跟随，按时间插值平移。
                if (_pc != null) _pc.debugMoveInput = 0f;
                _follow = UnityEngine.Object.FindObjectOfType<CameraFollowPlayer>();
                if (_follow != null) _follow.enabled = false;
                _camBase = _cam.transform.position;
                break;
            case "S02":
                // 把主角摆到最近一只哥布林左侧 2 单位，朝右，然后交给 debugAutoPlay 连打。
                // 不摆位的话主角出生点到营地要走十几秒，18 秒的段里几乎录不到命中。
                GoblinNPCAI gob = FindNearest<GoblinNPCAI>(_pc.transform.position);
                if (gob != null)
                {
                    Vector3 p = gob.transform.position;
                    p.x -= 2.0f;
                    p.y += 0.3f;
                    _pc.transform.position = p;
                    Debug.Log("[DemoDirector] S02 主角摆位到 (" + p.x.ToString("0.0") + "," + p.y.ToString("0.0") + ") 目标哥布林 x=" + gob.transform.position.x.ToString("0.0"));
                }
                else Debug.LogWarning("[DemoDirector] S02 场景里没找到 GoblinNPCAI，原地开打");
                if (_atk != null) _atk.debugAutoPlay = true;
                break;

            case "S07":
                // 浣熊浪人摆拍：主角先收起来（20 秒里不出现），相机改跟浣熊。
                // AI 关掉 + 外部控制，clip 完全按时间表切，避免它自己走开或出招。
                _follow = UnityEngine.Object.FindObjectOfType<CameraFollowPlayer>();
                if (_follow != null) _follow.enabled = false;

                _showcase = null;
                foreach (EnemyHealth hp in Resources.FindObjectsOfTypeAll<EnemyHealth>())
                {
                    if (hp == null || !hp.gameObject.scene.IsValid() || !hp.gameObject.activeInHierarchy) continue;
                    SeedanceActor act = hp.GetComponentInChildren<SeedanceActor>();
                    if (act == null || hp.GetComponentInChildren<WeaponAttach>() == null) continue;
                    _showcase = act;
                    break;
                }

                if (_showcase != null)
                {
                    _showcase.transform.position = new Vector3(StageHeroX, 2.30f, _showcase.transform.position.z);
                    EnemyAgentBase b = _showcase.GetComponentInChildren<EnemyAgentBase>();
                    if (b != null) b.enabled = false;
                    EnemyHealth h = _showcase.GetComponentInChildren<EnemyHealth>();
                    if (h != null) h.invincible = true;
                    _showcase.SetExternalControl(true);
                    _showcase.SetDir(1);
                    if (_cam != null)
                    {
                        CameraFollowPlayer cfp = _cam.GetComponent<CameraFollowPlayer>();
                        if (cfp != null) cfp.ApplyFraming();
                        Vector3 cp = _cam.transform.position;
                        _cam.transform.position = new Vector3(StageHeroX, cp.y, cp.z);
                    }
                    Debug.Log("[DemoDirector] S07 摆拍对象 = " + _showcase.name + "，clip 数 " + _showcase.clips.Length);
                }
                else Debug.LogWarning("[DemoDirector] S07 没找到持刀的 SeedanceActor");

                if (_pc != null) _pc.gameObject.SetActive(false);     // 主角退场
                if (_ov != null) _ov.drawBoxes = false;               // 精灵件展示不需要判定框
                break;

            case "S05":
                // 两拍：哥布林包抄 / 弓箭手远程预警。主角只站着不动，让敌人的状态机自己演。
                // 相机断开跟随、手动摆：弓箭手在主角右 5u，跟随视角会把它挤到画幅边缘（实测 f0850）。
                if (_atk != null) _atk.debugAutoPlay = false;
                if (_pc != null) _pc.debugMoveInput = 0f;
                _follow = UnityEngine.Object.FindObjectOfType<CameraFollowPlayer>();
                if (_follow != null) _follow.enabled = false;
                _camBase = _cam.transform.position;
                break;

            case "S06":
                // 武士精英：把武士搬到主角面前，主角只招架不进攻
                if (_atk != null) _atk.debugAutoPlay = false;
                _parryClock = 0f;
                break;

            case "S08":
                if (_atk != null) _atk.debugAutoPlay = false;
                break;

            case "S04":
                // 画面底部加「无敌帧时间轴」；主角不进攻，只闪
                if (_atk != null) _atk.debugAutoPlay = false;
                if (_ov != null) { _ov.drawTimeline = true; _ov.drawBoxes = true; }
                break;
        }
    }

    private static void ApplyTimeline(string seg, float t)
    {
        switch (seg)
        {
            case "S01":
                // 相机从主角左侧 4 单位移到右侧 10 单位，7s 匀速，主角在画面里由左滑到右
                if (_cam != null)
                {
                    float k = Mathf.Clamp01(t / 7f);
                    _cam.transform.position = new Vector3(
                        _camBase.x + Mathf.Lerp(-4f, 10f, k), _camBase.y, _camBase.z);
                }
                break;

            case "S08":
                if (_step < 0)
                {
                    _step = 0;
                    StageNaiwa();
                }
                break;

            case "S04":
                if (_step < 0)
                {
                    _step = 0;
                    SetupDodgeBeat();
                    _dodgeNext = 0.8f;
                }
                if (_pc != null && _duelTarget != null)
                {
                    float adx = _duelTarget.position.x - _pc.transform.position.x;
                    // 距离太近就往回走，保持 4u 以上，不然一个翻滚就贴到弓箭手脸上了
                    _pc.debugMoveInput = Mathf.Abs(adx) < 4.5f ? (adx > 0f ? -1f : 1f) : 0f;
                    if (t >= _dodgeNext && Mathf.Abs(adx) >= 4.5f)
                    {
                        _pc.DebugDodge(0);            // 左 Ctrl 决策闪避（站定时是贴地滑铲）
                        _dodgeNext = t + 0.9f;
                    }
                }
                break;

            case "S05":
            {
                // 三拍都扎在哥布林营地（x≈77.5，实测是平地），对手换成 哥布林 / 弓箭手 / Boss。
                // 一开始想「人跟着敌人跑」，但 107 那一带是断崖缺口，主角直接掉进坑里（实测 f0800），
                // 干脆反过来：对手搬过来。
                int want = t < 11.9f ? 0 : 1;
                if (want != _step)
                {
                    _step = want;
                    SetupAiBeat(want);
                }
                if (_cam != null)
                {
                    // 第一拍居中对主角，第二拍往右挪 2.2u 把弓箭手一起框进来
                    float cx = StageAiX + (_step == 1 ? 2.2f : 0f);
                    _cam.transform.position = new Vector3(cx, _camBase.y, _camBase.z);
                }
                break;
            }

            case "S06":
                if (_step < 0)
                {
                    _step = 0;
                    StageSamurai();
                    _parryNext = 1.0f;
                }
                if (t >= _parryNext && _pc != null)
                {
                    _pc.DebugDodge(2);          // Y：招架见切
                    _parryNext += 0.85f;
                }
                // 见切是「撤步斩」，每次后退 2u，不管的话主角会一路退出画面；
                // 中间补一段走位把距离拉回来，画面上正好是「退—进—再退」的对刀节奏。
                if (_pc != null && _duelTarget != null)
                {
                    float sdx = _duelTarget.position.x - _pc.transform.position.x;
                    _pc.debugMoveInput = Mathf.Abs(sdx) > 2.2f ? Mathf.Sign(sdx) : 0f;
                }
                break;

            case "S07":
                // 相机跟浣熊；13.2s 之后推近景（正交 1.7），把刀和角色的两层渲染看清楚
                if (_showcase != null && _cam != null)
                {
                    bool close = t >= ShowCloseupAt;
                    float zoom = close ? 1.7f : 3.0f;
                    if (!Mathf.Approximately(_cam.orthographicSize, zoom)) _cam.orthographicSize = zoom;
                    float cy = close ? _showcase.transform.position.y + 0.55f : 3.0f;
                    _cam.transform.position = new Vector3(_showcase.transform.position.x, cy, _cam.transform.position.z);
                }
                // 按时间表切 clip：只在新的一段开始时 Play，别每帧重启
                if (_showcase != null)
                {
                    float acc = 0f;
                    int idx = ShowNames.Length - 1;
                    for (int i = 0; i < ShowNames.Length; i++)
                    {
                        if (t < acc + ShowDurs[i]) { idx = i; break; }
                        acc += ShowDurs[i];
                    }
                    if (idx != _showIdx)
                    {
                        _showIdx = idx;
                        _showcase.SetExternalControl(true);
                        _showcase.Play(ShowNames[idx], true);
                    }
                }
                break;

            case "S03":
            case "S02":
                // 摆位必须延后：场景里这些敌人是运行时才挂 AI/碰撞箱的，进 Play 第一帧
                // FindObjectsOfType 还查不到（实测直接返回"没找到 GoblinNPCAI"）。
                // 摆完先朝目标走 0.35s 把朝向掰过去（攻击方向跟最后移动方向），再交给自动连打。
                // 2026-11-21 第二次返工：把主角搬到敌人旁边这条路走不通 —— 营地里的敌人全在
                // 土台上，主角搬过去会被地面物理推下来、落回平地，18 秒全在对着空气挥剑
                // （实测 f0300/f0700）。改成「两人一起搬到选好的空地上」（Demo/layouts 里挑的 C 位）。
                if (!_placed && t > 0.15f)
                {
                    _placed = true;
                    // S03 只有 4 秒，必须第一刀就见血：摆近一点，省掉走过去的时间
                    _faceDir = StageDuel(_seg == "S03" ? 1.6f : 2.1f);
                }
                if (_placed)
                {
                    // 不再「先走 0.35s 掰朝向」：那 0.4 秒是盲走，主角会直接走进对手身体里，
                    // 两个人叠成一坨（实测 f0060）。主角出生朝向本来就朝右、对手就摆在右边，
                    // 朝向不需要掰。
                    EnemyHealth tgtHp = _duelTarget != null ? _duelTarget.GetComponent<EnemyHealth>() : null;
                    bool dead = tgtHp != null && tgtHp.IsDead;

                    float dx = _duelTarget != null && _pc != null
                        ? _duelTarget.position.x - _pc.transform.position.x : 0f;

                    // 迟滞：远了才走（2.2），近了就站住（不往回走）。只有一个阈值会在
                    // 「刚够近又因击退变远」之间来回抖，主角走着走着就绕过对手变成朝左挥剑（实测末段）。
                    // 出招阈值必须 ≥ 走位阈值，否则中间会留一段「既不走路也不出招」的死时间（实测 2.4s 呆站）。
                    if (!dead && Mathf.Abs(dx) > 2.2f) _pc.debugMoveInput = Mathf.Sign(dx);
                    else if (_pc != null) _pc.debugMoveInput = 0f;

                    // 出了刀长就别挥空；对手死了也停手，别对着尸体连打
                    if (_atk != null) _atk.debugAutoPlay = !dead && Mathf.Abs(dx) <= 2.2f;
                }
                break;
        }
    }

    private static T FindNearest<T>(Vector3 from) where T : Component
    {
        T best = null;
        float bd = float.MaxValue;
        foreach (T c in UnityEngine.Object.FindObjectsOfType<T>())
        {
            if (c == null) continue;
            float d = Vector3.Distance(c.transform.position, from);
            if (d < bd) { bd = d; best = c; }
        }
        return best;
    }

    /// <summary>
    /// S02 的舞台调度：主角原地不动，把场上「最高的一只敌人」（= 浣熊浪人）整只搬到
    /// 主角前方 offsetX 处的平地上，形成同高度 1v1。返回主角该朝的方向。
    ///
    /// 为什么搬敌人而不是搬主角：营地里的敌人全站在土台上，把主角搬到土台坐标后，
    /// 主角的身体会跟土台侧面碰撞、被推出来掉回平地，于是整段都在对着空气挥剑。
    /// 搬敌人只需要改 transform.position（敌人是 Chase 驱动，落地就会自己跑过来）。
    /// 用 Resources.FindObjectsOfTypeAll 而不是 FindObjectsOfType：场景里的敌人实例
    /// 有未激活的，普通查找会漏。
    /// </summary>
    private static float StageDuel(float offsetX)
    {
        if (_pc == null) return 1f;
        Vector3 me = _pc.transform.position;

        EnemyHealth best = null;
        float bestH = -1f;
        EnemyHealth tall = null;
        float tallH = -1f;
        var log = new System.Text.StringBuilder("[DemoDirector] S02 敌人清单：");

        foreach (EnemyHealth hp in Resources.FindObjectsOfTypeAll<EnemyHealth>())
        {
            if (hp == null) continue;
            GameObject go = hp.gameObject;
            if (!go.scene.IsValid()) continue;              // prefab 资产，不是场景实例
            if (!go.activeInHierarchy) continue;
            if (go.layer != PhysicsLayers.EnemyLayer) continue;
            if (hp.hp <= 0f) continue;

            Renderer r = go.GetComponentInChildren<Renderer>();
            float h = r != null ? r.bounds.size.y : 0f;
            Vector3 p = go.transform.position;
            bool armed = go.GetComponentInChildren<WeaponAttach>() != null;
            log.Append("\n  · " + go.name + " @(" + p.x.ToString("0.00") + "," + p.y.ToString("0.00")
                       + ") 高=" + h.ToString("0.00") + " hp=" + hp.hp.ToString("0")
                       + (armed ? " [持刀]" : ""));

            // 首选「带独立武器精灵件的敌人」= 浣熊浪人：S02 要打的对手就是它，
            // 按名字/高度都不可靠（奶蛙比它还高），但只有它身上挂 WeaponAttach。
            if (armed && h > bestH) { bestH = h; best = hp; }
            if (h > tallH) { tallH = h; tall = hp; }
        }
        Debug.Log(log.ToString());
        if (best == null) best = tall;                       // 没有持刀的，退回最高那只

        if (best == null) { Debug.LogWarning("[DemoDirector] S02 摆位失败：场景里没有可用敌人"); return 1f; }

        Vector3 tp = best.transform.position;

        // 舞台点：主角搬到 StageHeroX（Demo/layouts layout_C 挑的位），对手站在它右侧 offsetX 处。
        // 不搬主角只搬敌人试过两次都不行：出生点前面那截有灌木和围栏，对手一半身子被叶子盖住。
        Vector3 heroDest = new Vector3(StageHeroX, me.y, me.z);
        Vector3 dest = new Vector3(StageHeroX + offsetX, me.y + 0.12f, tp.z);

        // 把挡在取景里的杂兵挪开：它们跟舞台点同高、又离得近，会一起冲上来抢画面
        foreach (EnemyHealth hp in Resources.FindObjectsOfTypeAll<EnemyHealth>())
        {
            if (hp == null || hp == best) continue;
            GameObject go = hp.gameObject;
            if (!go.scene.IsValid() || !go.activeInHierarchy) continue;
            if (go.layer != PhysicsLayers.EnemyLayer) continue;
            Vector3 d = go.transform.position - dest;
            if (Mathf.Abs(d.x) < 4.0f && Mathf.Abs(d.y) < 1.5f)
            {
                go.SetActive(false);
                Debug.Log("[DemoDirector] S02 挪走抢镜杂兵 " + go.name + " @(" + go.transform.position.x.ToString("0.00") + ")");
            }
        }

        _pc.transform.position = heroDest;
        best.transform.position = dest;
        Rigidbody2D rb = best.GetComponentInChildren<Rigidbody2D>();
        if (rb != null) { rb.velocity = Vector2.zero; rb.angularVelocity = 0f; }

        // 血量撑到 600：默认 40 血三下就被打死；上一版给 200，18 秒里第 18 击就把对手打死，
        // 之后判定框关掉、主角穿过尸体变朝左挥剑。600 血够打完 18 秒还剩一截。
        best.maxHp = 600f;
        best.hp = 600f;

        // 把对手的追击半径压到很小：它本来会主动贴到主角身上，两个人叠在一起既看不清判定框，
        // 也看不出「前摇→命中→硬直」的过程。压成 0.8 之后它只在原地挨打（受击/硬直照常播），
        // 距离由主角这边按 1.75 控制，画面里两个人始终有一段干净的间隔。
        EnemyAgentBase brain = best.GetComponentInChildren<EnemyAgentBase>();
        if (brain != null)
        {
            brain.chaseRadius = 0.8f;
            // 关掉闪避：它会以 7u/s 侧闪 0.26s（约 1.8u），正好从主角身上穿过去，
            // 两个人左右互换，段子中途方向就反了（实测 f0960 主角朝左）。
            brain.dodgeCooldown = 9999f;
            // 关掉「卡住就跳」：打到土台边上时它会原地起跳，落点直接翻到主角身后，
            // 于是末段又变成朝左挥剑（实测 v3 第 934 帧翻转）。
            brain.stuckHopAfter = 9999f;
        }

        // 相机是 Lerp 跟随，主角瞬移 4 个单位后要拖半秒才追上，开录就先把它摆到位
        if (_cam != null)
        {
            CameraFollowPlayer cfp = _cam.GetComponent<CameraFollowPlayer>();
            if (cfp != null) cfp.ApplyFraming();
            Vector3 cp = _cam.transform.position;
            _cam.transform.position = new Vector3(StageHeroX, cp.y, cp.z);
        }

        _duelTarget = best.transform;

        Debug.Log("[DemoDirector] S02 舞台就位：主角 (" + heroDest.x.ToString("0.00") + "," + heroDest.y.ToString("0.00")
                  + ")，" + best.gameObject.name + " (" + dest.x.ToString("0.00") + "," + dest.y.ToString("0.00")
                  + ")，原位置 (" + tp.x.ToString("0.00") + "," + tp.y.ToString("0.00") + ")，血量 " + best.hp.ToString("0"));
        return 1f;
    }

    /// <summary>
    /// S05 的三拍布景。beat 0 = 哥布林包抄（原样， heroes 站在营地中央）；
    /// beat 1 = 弓箭手在 8 单位外抬手预警；beat 2 = Boss 站到面前（相机拉远才装得下）。
    /// 每拍只留需要的那一只敌人，其余 SetActive(false)，免得抢画面。
    /// </summary>
    private static void SetupAiBeat(int beat)
    {
        if (_pc == null) return;
        const float heroX = StageAiX;
        SnapHeroTo(heroX);

        string keep = beat == 0 ? "" : "Archer";
        float keepX = heroX + 5.0f;      // 正交 3.6 时半宽 6.4u，8u 就出画了（实测 f0800 只剩主角）

        foreach (EnemyHealth hp in Resources.FindObjectsOfTypeAll<EnemyHealth>())
        {
            if (hp == null || !hp.gameObject.scene.IsValid() || !hp.gameObject.activeInHierarchy) continue;
            GameObject go = hp.gameObject;
            if (keep.Length == 0) continue;
            if (go.name.IndexOf(keep, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                go.transform.position = new Vector3(keepX, _pc.transform.position.y + 0.2f, go.transform.position.z);
                Rigidbody2D rb = go.GetComponentInChildren<Rigidbody2D>();
                if (rb != null) rb.velocity = Vector2.zero;
                EnemyAgentBase b = go.GetComponentInChildren<EnemyAgentBase>();
                if (b != null) b.chaseRadius = 6f;       // 让它主动抬手，不然站在那儿发呆
            }
            else
            {
                Vector3 d = go.transform.position - _pc.transform.position;
                if (Mathf.Abs(d.x) < 16f && Mathf.Abs(d.y) < 4f)
                {
                    go.SetActive(false);
                }
            }
        }

        if (_cam != null) _cam.orthographicSize = beat == 1 ? 3.2f : 4.21875f;
        Debug.Log("[DemoDirector] S05 beat " + beat + "（留 " + (keep.Length == 0 ? "全部" : keep) + "）");
    }

    /// <summary>把主角瞬移到指定 x（S05 换机位用），并把相机一起摆过去，避免跟随 lerp 甩镜。</summary>
    private static void SnapHeroTo(float x)
    {
        if (_pc == null) return;
        Vector3 p = _pc.transform.position;
        _pc.transform.position = new Vector3(x, p.y + 0.35f, p.z);   // 抬高一点再落地，别卡进地面
        if (_cam != null)
        {
            CameraFollowPlayer cfp = _cam.GetComponent<CameraFollowPlayer>();
            if (cfp != null) cfp.ApplyFraming();
            Vector3 cp = _cam.transform.position;
            _cam.transform.position = new Vector3(x, cp.y, cp.z);
        }
        Debug.Log("[DemoDirector] S05 换机位 -> x=" + x.ToString("0.0"));
    }

    /// <summary>把武士搬到主角面前的地面上（S06），并把它的追击半径放开，让它主动攻。</summary>
    private static void StageSamurai()
    {
        if (_pc == null) return;
        EnemyHealth sam = null;
        foreach (EnemyHealth hp in Resources.FindObjectsOfTypeAll<EnemyHealth>())
        {
            if (hp == null || !hp.gameObject.scene.IsValid() || !hp.gameObject.activeInHierarchy) continue;
            if (hp.gameObject.name.IndexOf("Samurai", StringComparison.OrdinalIgnoreCase) < 0) continue;
            sam = hp;
            break;
        }
        if (sam == null) { Debug.LogWarning("[DemoDirector] S06 没找到 Samurai"); return; }

        Vector3 me = _pc.transform.position;
        sam.transform.position = new Vector3(me.x + 2.6f, me.y + 0.15f, sam.transform.position.z);
        Rigidbody2D rb = sam.GetComponentInChildren<Rigidbody2D>();
        if (rb != null) rb.velocity = Vector2.zero;
        EnemyAgentBase b = sam.GetComponentInChildren<EnemyAgentBase>();
        if (b != null) b.chaseRadius = 9f;
        _duelTarget = sam.transform;

        if (_cam != null)
        {
            CameraFollowPlayer cfp = _cam.GetComponent<CameraFollowPlayer>();
            if (cfp != null) cfp.ApplyFraming();
            Vector3 cp = _cam.transform.position;
            _cam.transform.position = new Vector3(me.x, cp.y, cp.z);
        }
        Debug.Log("[DemoDirector] S06 武士搬到位 -> (" + sam.transform.position.x.ToString("0.00")
                  + "," + sam.transform.position.y.ToString("0.00") + ") 主角 (" + me.x.ToString("0.00") + ")");
    }

    /// <summary>S08 布景：奶蛙搬到主角右侧 3u 的平地，放开追击半径让它主动起手催眠。</summary>
    private static void StageNaiwa()
    {
        if (_pc == null) return;
        EnemyHealth naiwa = null;
        foreach (EnemyHealth hp in Resources.FindObjectsOfTypeAll<EnemyHealth>())
        {
            if (hp == null || !hp.gameObject.scene.IsValid() || !hp.gameObject.activeInHierarchy) continue;
            if (hp.gameObject.name.IndexOf("Naiwa", StringComparison.OrdinalIgnoreCase) < 0) continue;
            naiwa = hp;
            break;
        }
        if (naiwa == null) { Debug.LogWarning("[DemoDirector] S08 没找到 Naiwa"); return; }

        Vector3 me = _pc.transform.position;
        naiwa.transform.position = new Vector3(me.x + 3.0f, me.y + 0.2f, naiwa.transform.position.z);
        Rigidbody2D rb = naiwa.GetComponentInChildren<Rigidbody2D>();
        if (rb != null) rb.velocity = Vector2.zero;
        EnemyAgentBase b = naiwa.GetComponentInChildren<EnemyAgentBase>();
        if (b != null) b.chaseRadius = 9f;
        _duelTarget = naiwa.transform;

        if (_cam != null)
        {
            CameraFollowPlayer cfp = _cam.GetComponent<CameraFollowPlayer>();
            if (cfp != null) cfp.ApplyFraming();
            Vector3 cp = _cam.transform.position;
            _cam.transform.position = new Vector3(me.x, cp.y, cp.z);
        }
        Debug.Log("[DemoDirector] S08 奶蛙就位 -> (" + naiwa.transform.position.x.ToString("0.00") + ")");
    }

    /// <summary>S04 布景：弓箭手摆在主角右侧 6.5u，相机保持默认取景。</summary>
    private static void SetupDodgeBeat()
    {
        if (_pc == null) return;
        EnemyHealth arch = null;
        foreach (EnemyHealth hp in Resources.FindObjectsOfTypeAll<EnemyHealth>())
        {
            if (hp == null || !hp.gameObject.scene.IsValid() || !hp.gameObject.activeInHierarchy) continue;
            if (hp.gameObject.name.IndexOf("Archer", StringComparison.OrdinalIgnoreCase) < 0) continue;
            arch = hp;
            break;
        }
        if (arch == null) { Debug.LogWarning("[DemoDirector] S04 没找到 Archer"); return; }

        Vector3 me = _pc.transform.position;
        arch.transform.position = new Vector3(me.x + 7.0f, me.y + 0.2f, arch.transform.position.z);
        Rigidbody2D rb = arch.GetComponentInChildren<Rigidbody2D>();
        if (rb != null) rb.velocity = Vector2.zero;
        EnemyAgentBase b = arch.GetComponentInChildren<EnemyAgentBase>();
        if (b != null) b.chaseRadius = 0.5f;   // 不追：追上来就变成贴脸，弓根本拉不开
        _duelTarget = arch.transform;

        if (_cam != null)
        {
            CameraFollowPlayer cfp = _cam.GetComponent<CameraFollowPlayer>();
            if (cfp != null) cfp.ApplyFraming();
            Vector3 cp = _cam.transform.position;
            _cam.transform.position = new Vector3(me.x, cp.y, cp.z);
        }
        Debug.Log("[DemoDirector] S04 弓箭手就位 -> (" + arch.transform.position.x.ToString("0.00") + ")");
    }

    private static void Abort(string why)
    {
        Debug.LogError("[DemoDirector] " + why);
        SessionState.EraseString(Key);
        SessionState.EraseString(Key + ".seg");
        SessionState.EraseString(Key + ".dur");
        EditorApplication.update -= Tick;
        Camera.onPostRender -= OnPostRender;
        _hooked = false;
        if (Application.isBatchMode) EditorApplication.Exit(1);
    }
}
