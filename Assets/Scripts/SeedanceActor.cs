using System;
using UnityEngine;

/// <summary>
/// Seedance 出片的通用帧动画演员（奶蛙 / 哥布林热气球投弹手共用）。
///
/// 为什么不用 Animator：这批素材是「一条 clip = 一张 4 列网格精灵表」，而且设计文档要求
/// `Reveal` hold `Draw` 末帧、`Dash` 复用 `Stance` 末帧（见
/// `Enemy/新角色动作设计_奶蛙与热气球投弹手.md`）。代码播帧可以直接按帧号停机，
/// 状态机反而要为一堆「运行时组合」的伪动作额外建空状态与转换。
///
/// 朝左用 flipX（与 SlimeNPC 同构）：`sheet_L.png` 是逐格镜像产物，留在 outbox 作备份，
/// 不进 Unity，省一半贴图。
///
/// 2026-11-09 首批只接 Idle / Laugh、IdleHover / Draw 四条 clip；
/// 其余 4 条 pending。`NewActorSetup` 是幂等的，clip 到齐重跑一次即可追加，不用改本文件。
///
/// 冻结兼容：完美闪避的 EnemyFreeze 在 LateUpdate 回拨 SpriteRenderer.sprite，
/// 晚于本组件的 Update，所以帧动画会被正确钉住，不需要额外处理。
/// </summary>
[DisallowMultipleComponent]
public class SeedanceActor : MonoBehaviour
{
    [Serializable]
    public class Clip
    {
        public string name;
        public Sprite[] frames;
        [Tooltip("播放帧率。抽帧产出 12/16 帧，按 12fps 播约 1.0~1.33s")]
        public float fps = 12f;
        [Tooltip("true=循环；false=播完停在最后一帧（Draw 用它做 Reveal 托举）")]
        public bool loop = true;
    }

    [Header("动作片段（按名字切）")]
    public Clip[] clips;

    [Header("精灵表原始朝向")]
    [Tooltip("true = 原始帧里角色（身体 + 武器一起）朝画面左；false = 朝右。\n" +
             "flipX = spriteFacesLeft ? (Dir > 0) : (Dir < 0)，SetDir(+1) 表示要朝右。\n" +
             "武士 15 条 clip 里 14 条朝右（斩击的刀身伸向画面右、披风甩在左后方），只有 Tsuki 朝左。\n" +
             "⚠ 判朝向**必须看披风/刀鞘甩在哪一侧 + 斩击时刀身伸向哪一侧**，不能只看刀尖：\n" +
             "腰前横持的刀尖朝向 ≠ 身体朝向；2026-11-12 两次按刀尖判都判错，一次倒着走、一次斩反。")]
    public bool spriteFacesLeft = false;

    [Header("分 clip 朝向修正")]
    [Tooltip("列在这里的 clip：原始帧朝向与上面基准【相反】，播放时自动取反 flipX。\n" +
             "武士只有 Tsuki：突刺方向朝画面左、披风甩在右后方，其余 14 条都朝右。")]
    public string[] oppositeBodyFacingClips = new string[0];

    [Header("表演节奏（骨架接入期用；完整状态机待 4 条 clip 齐）")]
    public string idleClip = "Idle";
    [Tooltip("周期性插入的表演：奶蛙=Laugh，投弹手=Draw")]
    public string specialClip = "";
    [Tooltip("两次表演之间的间隔（秒）")]
    public float specialInterval = 6f;
    [Tooltip("表演持续（秒）。Draw 播完停在末帧，这段时间就是 Reveal 托举")]
    public float specialDuration = 3f;

    public string CurrentClip { get; private set; }
    public int CurrentFrame { get; private set; }
    public bool Finished { get; private set; }
    public bool InSpecial { get { return _inSpecial; } }
    public int Dir { get; private set; }

    /// <summary>
    /// true = 由外部组件（SeedanceLocomotion）全权决定播哪条 clip。
    /// 默认 false，奶蛙 / 骨架期角色的「Idle → special → Idle」周期演出完全不变。
    /// </summary>
    public bool ExternalControl { get; private set; }

    /// <summary>
    /// 打开外部接管时顺手清掉 special 计时，避免残留的 _inSpecial
    /// 让 InSpecial 属性一直报 true（TickSpecial 已经不再跑了）。
    /// </summary>
    public void SetExternalControl(bool on)
    {
        ExternalControl = on;
        if (on) { _inSpecial = false; _idleT = 0f; _specialT = 0f; }
    }

    /// <summary>
    /// 播放速率倍率（1 = 按 clip 自身 fps 播）。
    ///
    /// 为什么需要它：机甲这套 clip 是按「重型机兵慢慢挪」调的 —— Walk 12 帧只有 3.5fps
    /// （3.4 秒一个步循环），当 BOSS 时和 1.1u/s 的位移正好匹配。但玩家操控时它要跑到
    /// 2.6~4.4u/s，同一套 fps 就变成"幻灯片 + 严重滑步"。直接改 prefab 的 fps 又会把
    /// 已经验收过的 BOSS 手感推翻，所以把「播放倍率」做成运行时可调：
    /// 玩家接管期间由 <see cref="PlayableMecha"/> 覆盖，让位时复位成 1，BOSS 侧零影响。
    /// </summary>
    public float PlaybackRate { get; set; }

    private SpriteRenderer _sr;
    private Clip _cur;
    private float _t;
    private float _idleT;
    private float _specialT;
    private bool _inSpecial;
    private bool _stopped;
    private int _frameStep = 1;    // +1 正播 / -1 倒播（起跳下蹲前摇用）
    private int _stopFrame = -1;   // 倒播停在哪一帧（<0 = 第 0 帧）

    private void Awake()
    {
        _sr = GetComponent<SpriteRenderer>();
        Dir = 1;
        CurrentClip = "";
        PlaybackRate = 1f;
        ApplyFacing();     // 原始帧朝左的角色，一开始就是「朝右」状态，必须先镜像
        Play(idleClip, true);
    }

    private void Update()
    {
        if (_stopped) return;
        TickSpecial(Time.deltaTime);
        TickFrames(Time.deltaTime);
    }

    /// <summary>周期性演出：Idle → Special（含末帧 hold）→ Idle。</summary>
    private void TickSpecial(float dt)
    {
        // 基础移动组件接管后，special 周期会把 Walk / Draw 抢回来，必须整段让出。
        if (ExternalControl) return;
        if (string.IsNullOrEmpty(specialClip) || !HasClip(specialClip)) return;
        if (!_inSpecial)
        {
            _idleT += dt;
            if (_idleT < Mathf.Max(0.1f, specialInterval)) return;
            _idleT = 0f;
            _inSpecial = true;
            _specialT = 0f;
            Play(specialClip, true);
        }
        else
        {
            _specialT += dt;
            if (_specialT < Mathf.Max(0.1f, specialDuration)) return;
            _inSpecial = false;
            Play(idleClip, true);
        }
    }

    private void TickFrames(float dt)
    {
        if (_cur == null || _cur.frames == null || _cur.frames.Length == 0 || _sr == null || Finished) return;
        float rate = Mathf.Max(0.01f, PlaybackRate);
        float step = 1f / Mathf.Max(0.01f, _cur.fps * rate);
        _t += dt;
        while (_t >= step)
        {
            _t -= step;
            int next = CurrentFrame + _frameStep;

            if (_frameStep < 0)
            {
                int stop = _stopFrame < 0 ? 0 : _stopFrame;
                if (next <= stop) { next = stop; Finished = true; }
            }
            else if (next >= _cur.frames.Length)
            {
                if (_cur.loop) next = 0;
                else { next = _cur.frames.Length - 1; Finished = true; }
            }

            CurrentFrame = next;
            if (_cur.frames[CurrentFrame] != null) _sr.sprite = _cur.frames[CurrentFrame];
            if (Finished) break;
        }
    }

    /// <summary>
    /// 该 clip 播完一遍需要的时间（秒）。连招衔接要用它算「播到后摇第几成切下一段」，
    /// 不能按固定秒数，否则 12 帧与 16 帧的动作会被切在同一时间点、长短不一。
    /// </summary>
    public float DurationOf(string name)
    {
        Clip c = Find(name);
        if (c == null || c.frames == null || c.frames.Length == 0) return 0f;
        return c.frames.Length / Mathf.Max(0.01f, c.fps);
    }

    /// <summary>取 clip 的播放帧率；招式判定要按「接触帧号 / fps」换算成秒，别写死秒数。</summary>
    public float FpsOf(string name)
    {
        Clip c = Find(name);
        return c != null ? Mathf.Max(0.01f, c.fps) : 0f;
    }

    public bool HasClip(string name)
    {
        if (clips == null || string.IsNullOrEmpty(name)) return false;
        for (int i = 0; i < clips.Length; i++)
        {
            Clip c = clips[i];
            if (c != null && c.name == name && c.frames != null && c.frames.Length > 0) return true;
        }
        return false;
    }

    /// <summary>切 clip。找不到时退回 idle，绝不把 sprite 置空。</summary>
    public void Play(string name, bool restart = true)
    {
        Play(name, restart, 0);
    }

    /// <summary>
    /// 切 clip，并从 <paramref name="startFrame"/> 帧起播。
    ///
    /// 为什么要这个重载：武士的每条攻击 clip 开头 2~3 帧是「从持刀待机抬刀」的准备帧、
    /// 末尾 3~4 帧是「收刀归位」。三段连招如果每段都完整播，玩家看到的就是
    /// **每次出招都把刀收回腰前再抬一次**。连段续接时用起始帧跳过抬刀准备帧，
    /// 配合 `AttackSpec.comboLinkAt` 提前切段，才是真正的「一口气砍三刀」。
    /// 帧含义见 `Enemy/武士/武士_动作设计.md` §十一。
    /// </summary>
    public void Play(string name, bool restart, int startFrame)
    {
        Clip next = Find(name);
        if (next == null) next = Find(idleClip);
        if (next == null) return;
        _cur = next;
        CurrentClip = next.name;
        Finished = false;
        _t = 0f;
        _frameStep = 1;          // 任何一次正常 Play 都回到正播
        _stopFrame = -1;
        int sf = restart ? Mathf.Clamp(startFrame, 0, next.frames.Length - 1)
                         : Mathf.Clamp(CurrentFrame, 0, next.frames.Length - 1);
        CurrentFrame = sf;
        if (_sr == null) _sr = GetComponent<SpriteRenderer>();
        if (_sr != null && next.frames[CurrentFrame] != null) _sr.sprite = next.frames[CurrentFrame];
        // 切 clip 可能换了一套朝向基准（武士移动类 vs 攻击类），必须立刻重刷 flipX。
        ApplyFacing();
    }

    /// <summary>
    /// 按「绝对 fps」播放（内部换算成倍率）。
    ///
    /// 机甲 Walk 在 prefab 里是 3.5fps（配 BOSS 的 1.1u/s），玩家操控要 12fps 才跟得上手感。
    /// 这个重载让调用方直接写"我要多少 fps"，不用自己算 12/3.5 这种比值。
    /// </summary>
    public void PlayAtFps(string name, float fps, bool restart = true)
    {
        Play(name, restart);
        float baseFps = FpsOf(CurrentClip);
        PlaybackRate = baseFps > 0.01f ? Mathf.Clamp(fps / baseFps, 0.02f, 40f) : 1f;
    }

    /// <summary>
    /// 倒着播一段（<paramref name="fromFrame"/> 递减到 <paramref name="toFrame"/> 停住）。
    ///
    /// 唯一用途：机甲的起跳前摇。它没有专门的「下蹲蓄力」clip，但 Land 的动作是
    /// **触地屈膝(f0) → 站直(f9)**，倒过来播就是**站直 → 屈膝**，正好是起跳该有的下蹲。
    /// 播到 toFrame 时置 Finished，精灵停在那一帧，蓄多久就蹲多久。
    /// </summary>
    public void PlayReverse(string name, int fromFrame, int toFrame, float fps)
    {
        Play(name, true, fromFrame);
        if (_cur == null) return;
        _frameStep = -1;
        _stopFrame = Mathf.Clamp(toFrame, 0, _cur.frames.Length - 1);
        Finished = false;
        float baseFps = FpsOf(CurrentClip);
        PlaybackRate = baseFps > 0.01f ? Mathf.Clamp(fps / baseFps, 0.02f, 40f) : 1f;
    }

    /// <summary>
    /// 定格在指定 clip 的指定帧（格挡架势用：举刀停在格挡那一格，等玩家出招）。
    /// 与 HoldLastFrame 同理 —— 置 Finished 让 TickFrames 直接返回，帧号不再推进。
    /// 恢复播放只需再调 Play(...)。
    /// </summary>
    public void HoldFrame(string name, int frame)
    {
        Play(name, true, frame);
        Clip c = Find(CurrentClip);
        if (c == null) return;
        Finished = true;
        CurrentFrame = Mathf.Clamp(CurrentFrame, 0, c.frames.Length - 1);
        if (_sr == null) _sr = GetComponent<SpriteRenderer>();
        if (_sr != null && c.frames[CurrentFrame] != null) _sr.sprite = c.frames[CurrentFrame];
    }

    /// <summary>当前 clip 的帧数（连段起始帧的合法范围要按它夹）。</summary>
    public int FrameCountOf(string name)
    {
        Clip c = Find(name);
        return c != null && c.frames != null ? c.frames.Length : 0;
    }

    /// <summary>Reveal 用：停在指定 clip 的末帧（Draw 的单臂高举托举姿势）。</summary>
    public void HoldLastFrame(string name)
    {
        Play(name, true);
        Clip c = Find(name);
        if (c == null) return;
        CurrentFrame = c.frames.Length - 1;
        Finished = true;
        if (_sr == null) _sr = GetComponent<SpriteRenderer>();
        if (_sr != null && c.frames[CurrentFrame] != null) _sr.sprite = c.frames[CurrentFrame];
    }

    public void SetDir(int d)
    {
        int want = d >= 0 ? 1 : -1;
        // 不能早退：spriteFacesLeft 可能在运行时被装配脚本写入，
        // 即使方向没变也要重刷一次 flipX（赋值一个 bool 的成本可忽略）。
        Dir = want;
        ApplyFacing();
    }

    /// <summary>
    /// 逻辑朝向 Dir（+1=玩家在右）→ 视觉朝向 flipX。
    /// 原始帧朝左的基准：flipX = (Dir &gt; 0)；原始帧朝右：flipX = (Dir &lt; 0)。
    /// oppositeBodyFacingClips 里的 clip 原始帧朝向与基准相反（武士 Tsuki），取反基准。
    /// 2026-11-12 16:4x：判朝向要看「披风/刀鞘甩在哪侧 + 斩击时刀身伸向哪侧」，
    /// 别只看腰前横持的刀尖 —— 按刀尖判会把全部斩击镜像成「砍向身后」。
    /// </summary>
    private void ApplyFacing()
    {
        if (_sr == null) _sr = GetComponent<SpriteRenderer>();
        if (_sr == null) return;

        bool left = spriteFacesLeft;
        if (oppositeBodyFacingClips != null && !string.IsNullOrEmpty(CurrentClip))
        {
            for (int i = 0; i < oppositeBodyFacingClips.Length; i++)
            {
                if (oppositeBodyFacingClips[i] == CurrentClip) { left = !left; break; }
            }
        }
        _sr.flipX = left ? (Dir > 0) : (Dir < 0);
    }

    public void FaceTowards(Vector3 worldPos)
    {
        SetDir(worldPos.x >= transform.position.x ? 1 : -1);
    }

    /// <summary>死亡时停帧：保留最后一帧，让 EnemyHealth 的淡出接手。</summary>
    public void StopAnimation()
    {
        _stopped = true;
        Finished = true;
    }

    private Clip Find(string name)
    {
        if (clips == null) return null;
        for (int i = 0; i < clips.Length; i++)
        {
            Clip c = clips[i];
            if (c != null && c.name == name && c.frames != null && c.frames.Length > 0) return c;
        }
        return null;
    }
}
