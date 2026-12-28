using System;
using UnityEngine;

/// <summary>
/// 史莱姆外观控制（多动作版）。
///
/// 2026-10-23 更新：原来只有 Idle 一个动作（素材只有 6 帧），所以用代码播帧凑；
/// 补拍 Walk / Attack / Hurt / Death 之后，这里改成**按动作切帧序列**。
/// 依然不上 Animator —— 史莱姆的动作全靠"挤压 + 弹跳"这两个物理动作立住，
/// 代码播帧足够，省掉一整套 controller 和状态机。
///
/// 动作编号与 ArcherNPC / GoblinNPC 等保持一致（0=Idle 1=Walk 2=Attack 3=Hurt 4=Death），
/// 这样 `EnemyAgentBase.ApplyPoseRaw(actionId)` 可以直接把 actionId 透传进来。
/// </summary>
[DisallowMultipleComponent]
public class SlimeNPC : MonoBehaviour
{
    // 2026-11-14：追加 5=AttackHop（跳起来撞向人）。**只追加、不重编号** ——
    // prefab 里 clips 是按 action 整数序列化的，改编号会让整套动作错位。
    // Run = 6：复用 Walk 的帧、fps 从 12 提到 20（2026-12-08 加，追击/撤退用）
    public enum ActionId { Idle = 0, Walk = 1, Attack = 2, Hurt = 3, Death = 4, AttackHop = 5, Run = 6 }

    [Serializable]
    public class Clip
    {
        public ActionId action;
        public Sprite[] frames;
        public float fps = 8f;
        [Tooltip("是否循环。Hurt / Death 一般不循环")]
        public bool loop = true;
    }

    [Header("动作片段")]
    public Clip[] clips;

    [Header("当前状态")]
    public ActionId action = ActionId.Idle;
    [Range(-1, 1)] public int dir = 1;

    [Header("挤压")]
    public float squashX = 1.22f;
    public float squashY = 0.78f;
    public float squashRecover = 0.16f;

    private SpriteRenderer _sr;
    private Clip _cur;
    private int _frame;
    private float _t;
    private float _squash;
    private bool _finished;          // 不循环的片段播完了
    private Vector3 _baseScale = Vector3.one;

    public bool Finished { get { return _finished; } }

    void Awake()
    {
        _sr = GetComponent<SpriteRenderer>();
        _baseScale = transform.localScale;
        ApplyFacing();
        SwitchClip(action, true);
    }

    void Update()
    {
        if (_cur != null && _cur.frames != null && _cur.frames.Length > 0 && _sr != null && !_finished)
        {
            float step = 1f / Mathf.Max(0.01f, _cur.fps);
            _t += Time.deltaTime;
            while (_t >= step)
            {
                _t -= step;
                _frame++;
                if (_frame >= _cur.frames.Length)
                {
                    if (_cur.loop) _frame = 0;
                    else { _frame = _cur.frames.Length - 1; _finished = true; }
                }
                _sr.sprite = _cur.frames[_frame];
            }
        }

        // 挤压恢复（卡肉时也回弹，所以用 unscaled）
        if (_squash > 0f)
        {
            _squash = Mathf.Max(0f, _squash - Time.unscaledDeltaTime / Mathf.Max(0.01f, squashRecover));
            float k = Mathf.Sin(_squash * Mathf.PI);
            transform.localScale = new Vector3(
                _baseScale.x * Mathf.Lerp(1f, squashX, k),
                _baseScale.y * Mathf.Lerp(1f, squashY, k),
                _baseScale.z);
        }
    }

    /// <summary>切动作（同动作重复调用不重置进度）</summary>
    public void SetAction(ActionId a, bool forceRestart = false)
    {
        if (!forceRestart && _cur != null && _cur.action == a && !_finished) return;
        action = a;
        SwitchClip(a, forceRestart);
    }

    public void SetDir(int d)
    {
        int want = d >= 0 ? 1 : -1;
        if (dir == want) return;
        dir = want;
        ApplyFacing();
    }

    /// <summary>
    /// 朝左靠 flipX 实现，不另存一份左向图集：
    /// 史莱姆是球状对称的，镜像没有任何副作用，省一半贴图。
    /// </summary>
    private void ApplyFacing()
    {
        if (_sr == null) _sr = GetComponent<SpriteRenderer>();
        if (_sr != null) _sr.flipX = dir < 0;
    }

    /// <summary>朝向某个世界坐标</summary>
    public void FaceTowards(Vector3 worldPos)
    {
        SetDir(worldPos.x >= transform.position.x ? 1 : -1);
    }

    private void SwitchClip(ActionId a, bool restart)
    {
        Clip next = Find(a);
        if (next == null) next = Find(ActionId.Idle);
        if (next == null) { _cur = null; return; }

        _cur = next;
        _finished = false;
        if (restart) { _frame = 0; _t = 0f; }
        else _frame = Mathf.Clamp(_frame, 0, _cur.frames != null && _cur.frames.Length > 0 ? _cur.frames.Length - 1 : 0);

        if (_cur.frames != null && _cur.frames.Length > 0 && _sr != null)
            _sr.sprite = _cur.frames[Mathf.Clamp(_frame, 0, _cur.frames.Length - 1)];
    }

    private Clip Find(ActionId a)
    {
        if (clips == null) return null;
        for (int i = 0; i < clips.Length; i++)
            if (clips[i] != null && clips[i].action == a
                && clips[i].frames != null && clips[i].frames.Length > 0)
                return clips[i];
        return null;
    }

    /// <summary>落地挤压（SlimeBrain 在着地时调）</summary>
    public void PlaySquash(float strength = 1f) { _squash = Mathf.Clamp01(strength); }

    /// <summary>兼容旧调用 / Setup 脚本：只设 Idle 帧序列</summary>
    public void SetIdleFrames(Sprite[] frames)
    {
        if (frames == null || frames.Length == 0) return;
        SetFrames(ActionId.Idle, frames, 8f, true);
    }

    /// <summary>Setup 脚本用：写入某个动作的帧序列</summary>
    public void SetFrames(ActionId a, Sprite[] frames, float fps, bool loop)
    {
        if (frames == null || frames.Length == 0) return;
        Clip c = null;
        if (clips != null)
            for (int i = 0; i < clips.Length; i++)
                if (clips[i] != null && clips[i].action == a) { c = clips[i]; break; }

        if (c == null)
        {
            c = new Clip { action = a };
            var list = new System.Collections.Generic.List<Clip>(clips ?? new Clip[0]);
            list.Add(c);
            clips = list.ToArray();
        }
        c.frames = frames;
        c.fps = fps;
        c.loop = loop;
        if (action == a) SwitchClip(a, true);
    }
}
