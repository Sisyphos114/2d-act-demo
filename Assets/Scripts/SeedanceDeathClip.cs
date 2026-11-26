using UnityEngine;

/// <summary>
/// 死亡表现：死亡后播一次 Death clip 并停在末帧（ActionDef 里 loop=false 时 SeedanceActor 自动定格）。
///
/// 为什么需要这个组件（2026-11-15 骷髅兵 Death 接入时加）：
/// `EnemyAgentBase.HandleDeath()` 播的是 `ActionDeath`，而 `SeedanceBrain.ActionDeath`
/// 在 `fullAI == false` 时返回 0（Idle）—— 骨架期没开完整 AI 的角色死后会留在站姿。
/// 开了 fullAI 的武士由招式表驱动、自己播 Death 的奶蛙由 NaiwaAI 播，
/// 所以这里**只挂骨架期角色**（当前只有骷髅兵）。
///
/// 两条时序都是实机踩出来的，别改回去：
///
/// ① **死亡的等待时长必须在 `OnDeath` 事件里设**。
///    `EnemyHealth.Die()` 的顺序是：`OnDeath` 事件 → `SendMessage("OnEnemyDeath")` → `StartCoroutine(DeathRoutine())`。
///    DeathRoutine 一启动就判断 `deathHoldTime > 0`，之后再 `SetDeathHold` 已经来不及 ——
///    实测尸体 0.6s（fadeOutTime）就淡出销毁，Death 只播了 7 帧。
///
/// ② **播 clip 必须放在 `LateUpdate`，不能放在 `OnDeath` 里**。
///    在事件里播会被紧随其后的 `ApplyPose(ActionDeath = Idle)` 顶掉，
///    实机表现是「死了但一直在播 Idle、帧号一路推进」。
///    LateUpdate 在所有 Update 之后、渲染之前，此时 AI 已 `_dead` 停手，播出来不会被抢也不会闪一帧站姿。
/// </summary>
[DisallowMultipleComponent]
public class SeedanceDeathClip : MonoBehaviour
{
    [Tooltip("死亡动画 clip 名；空或资源里没有就整个跳过")]
    public string clip = "Death";

    [Tooltip("末帧定格额外留白（秒）：DeathRoutine 等待 = clip 时长 + 这个值")]
    public float holdExtra = 0.35f;

    [Tooltip("播放时关掉 SeedanceLocomotion（它本身已按 _dead 让位，这里只作兜底）")]
    public bool disableLocomotion = true;

    private SeedanceActor _actor;
    private SeedanceLocomotion _loco;
    private EnemyHealth _hp;
    private bool _handled;

    private void Awake()
    {
        _actor = GetComponent<SeedanceActor>();
        _loco = GetComponent<SeedanceLocomotion>();
        _hp = GetComponent<EnemyHealth>();
        if (_hp != null) _hp.OnDeath += OnDeath;
    }

    private void OnDestroy()
    {
        if (_hp != null) _hp.OnDeath -= OnDeath;
    }

    private void OnDeath()
    {
        if (_hp == null || _actor == null) return;
        if (string.IsNullOrEmpty(clip) || !_actor.HasClip(clip)) return;
        // 趁 DeathRoutine 还没启动，先把「等多久」写进去
        _hp.SetDeathHold(ClipLength() + Mathf.Max(0f, holdExtra));
    }

    private void LateUpdate()
    {
        if (_handled || _hp == null || !_hp.IsDead) return;
        if (_actor == null || string.IsNullOrEmpty(clip) || !_actor.HasClip(clip)) return;
        if (_actor.CurrentClip == clip) { _handled = true; return; }   // 别人已经播上了，别重头再播

        _handled = true;
        if (disableLocomotion && _loco != null) _loco.enabled = false;
        _actor.SetExternalControl(true);
        _actor.Play(clip, true);
    }

    /// <summary>clip 时长；取不到就退回 1.5s，绝不除 0。</summary>
    private float ClipLength()
    {
        float dur = 1.5f;
        if (_actor == null || _actor.clips == null) return dur;
        for (int i = 0; i < _actor.clips.Length; i++)
        {
            SeedanceActor.Clip c = _actor.clips[i];
            if (c == null || c.name != clip) continue;
            if (c.frames != null && c.frames.Length > 0 && c.fps > 0.01f)
                dur = c.frames.Length / c.fps;
            break;
        }
        return dur;
    }
}
