using UnityEngine;

/// <summary>
/// 掠夺者（精英敌人）外观控制：把 Action / Dir 同步到 Raider.controller 的两个 Int 参数。
///
///   Action: 0=Idle, 1=Walk, 2=Attack1 横扫, 3=Attack2 冲撞, 4=Attack3 蓄力重砸,
///           5=Hurt, 6=Stagger 破防, 7=Death, 8=Backstep 后撤步闪避, 9=JumpSlam 跳跃突进
///   Dir:    1=朝右, -1=朝左（精灵表是预翻转的双向表，靠参数切状态，不做 flipX）
///
/// 与 GoblinNPC 同构：不做运行时缩放（精灵表已由 extract.py 统一归一化），
/// 缩放交给 Tools/pipeline/body_scale.py + 菜单 Tools/敌人/4 统一落地（bodyType=large → 1.15x）。
/// </summary>
[DisallowMultipleComponent]
public class RaiderNPC : MonoBehaviour
{
    public enum ActionId
    {
        Idle = 0,
        Walk = 1,
        Attack1 = 2,   // 横扫：前摇 0.5s / 后摇 0.6s
        Attack2 = 3,   // 冲撞：前摇 0.8s / 撞墙硬直
        Attack3 = 4,   // 蓄力重砸：前摇 1.0s，蓄力期可被重攻击打断
        Hurt = 5,
        Stagger = 6,   // 破防：韧性归零，停 2s
        Death = 7,     // 终态，播完停在最后一帧
        Backstep = 8,  // 后撤步闪避（2026-10-25 新增，EnemyAgentBase.TryDodge 用）
        JumpSlam = 9,  // 跳跃突进（2026-10-27 新增，跳砸专用动画：腾空位移由代码 leap 驱动）
        Run = 10       // 追击/撤退用，复用 Walk 的帧、节奏快 59%（2026-12-08 加）
    }

    public ActionId action = ActionId.Idle;
    [Range(-1, 1)] public int dir = 1;

    private static readonly int ActionHash = Animator.StringToHash("Action");
    private static readonly int DirHash = Animator.StringToHash("Dir");

    private Animator _anim;

    private void Awake()
    {
        _anim = GetComponent<Animator>();
        Apply();
    }

    public void SetAction(ActionId a)
    {
        action = a;
        Apply();
    }

    public void SetDir(int d)
    {
        dir = d >= 0 ? 1 : -1;
        Apply();
    }

    /// <summary>朝向某个世界坐标（通常传玩家位置）。</summary>
    public void FaceTowards(Vector3 worldPos)
    {
        SetDir(worldPos.x >= transform.position.x ? 1 : -1);
    }

    private void Apply()
    {
        if (_anim == null) return;
        _anim.SetInteger(ActionHash, (int)action);
        _anim.SetInteger(DirHash, dir);
    }

#if UNITY_EDITOR
    private void OnValidate()
    {
        if (Application.isPlaying && _anim != null) Apply();
    }
#endif
}
