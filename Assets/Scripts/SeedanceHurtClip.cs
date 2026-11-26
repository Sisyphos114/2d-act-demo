using UnityEngine;

/// <summary>
/// 骨架期角色的受击表现：受击时播一次 Hurt clip，并短暂压制 locomotion，
/// 让击退/后仰动作播完，不被「巡逻 → Walk」立刻抢回去。
///
/// 为什么单独一个组件（2026-11-18 浣熊浪人接入时加）：
///   · SeedanceBrain 的 fullAI 是武士专属（ClipForAction 写死 Heavy/Tsuki 动作号），
///     骨架期角色开不了；EnemyHealth 本身也不播受击动画，只发 OnDamaged 事件。
///   · 奶蛙的 Hurt 是写在 NaiwaAI 里的，别的骨架期角色没有 → 以前受击只会顿一下、不播动画。
///   · 语义上 Hurt 必须由「真的被打到」触发，不能像 PhaseShift 那样定时演示，所以独立出来。
///
/// 时序要点（沿用 SeedanceDeathClip 的踩坑经验）：
///   · OnDamaged 事件里**只置标志**，不直接 Play —— 事件里播会被同帧 AI 的 ApplyPose 顶掉；
///     真正播放在 LateUpdate（所有 Update 之后），不会被抢、不闪一帧站姿。
///   · 死亡时 Die() 会紧跟 OnDamaged 调 OnDeath，此时 `_hp.IsDead` 为真 → 不播 Hurt，
///     把舞台让给 SeedanceDeathClip（若该角色挂了的话）。
///   · Suppress(SeedanceLocomotion) 让巡逻让位一段时间；这里不禁用组件，
///     避免 ExternalControl / 状态残留（与 NaiwaAI 的做法一致）。
/// </summary>
[DisallowMultipleComponent]
public class SeedanceHurtClip : MonoBehaviour
{
    [Tooltip("受击动画 clip 名；角色没有这条 clip 时整个组件空转")]
    public string clip = "Hurt";
    [Tooltip("受击表现持续时间（秒）。略大于 clip 时长，保证后仰完整播完再回巡逻")]
    public float hold = 1.0f;
    [Tooltip("是否把水平朝向也交给受击前的朝向（true = 不改朝向）")]
    public bool keepFacing = true;

    private SeedanceActor _actor;
    private SeedanceLocomotion _loco;
    private EnemyHealth _hp;
    private bool _pending;      // OnDamaged 置位，LateUpdate 消费
    private float _holdLeft;

    private void Awake()
    {
        _actor = GetComponent<SeedanceActor>();
        _loco = GetComponent<SeedanceLocomotion>();
        _hp = GetComponent<EnemyHealth>();
        if (_hp != null) _hp.OnDamaged += OnDamaged;
    }

    private void OnDestroy()
    {
        if (_hp != null) _hp.OnDamaged -= OnDamaged;
    }

    private void OnDamaged(DamageInfo info, float hp01)    {
        // 死了就别播受击（交给死亡组件）；无敌帧内被闪避也不该重复播
        if (_hp == null || _hp.IsDead) return;
        if (_actor == null || string.IsNullOrEmpty(clip) || !_actor.HasClip(clip)) return;
        _pending = true;
    }

    private void LateUpdate()
    {
        if (_holdLeft > 0f)
        {
            _holdLeft -= Time.deltaTime;
            if (_holdLeft <= 0f) _holdLeft = 0f;   // 到点自动交还 locomotion
            return;
        }
        if (!_pending) return;
        _pending = false;
        if (_hp == null || _hp.IsDead || _actor == null) return;
        if (_actor.CurrentClip == clip) return;    // 别人已经在播了，别重头再来

        int facing = _actor.Dir;
        _actor.SetExternalControl(true);
        _actor.Play(clip, true);
        if (keepFacing) _actor.SetDir(facing);
        if (_loco != null) _loco.Suppress(Mathf.Max(0.1f, hold));
        _holdLeft = Mathf.Max(0.1f, hold);
    }
}
