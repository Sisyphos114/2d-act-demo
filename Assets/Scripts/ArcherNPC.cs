using UnityEngine;

/// <summary>
/// 哥布林弓手（远程敌人）外观控制：把 Action / Dir 同步到 GoblinArcher.controller 的两个 Int 参数。
///
///   Action: 0=Idle, 1=Walk, 2=Attack 空弦拉放, 3=Hurt, 4=Death
///   Dir:    1=朝右, -1=朝左（精灵表是预翻转的双向表，靠参数切状态，不做 flipX）
///
/// 与 GoblinNPC / RaiderNPC 同构：不做运行时缩放（精灵表已由 extract.py 统一归一化），
/// 缩放交给 Tools/pipeline/body_scale.py + 菜单 Tools/敌人/4 统一落地（bodyType=small → 0.80x）。
///
/// ⚠️ 设计约定：弓画在精灵里、箭由代码 spawn（EnemyArrow），所以动画里弦上必须空无一物。
/// </summary>
[DisallowMultipleComponent]
public class ArcherNPC : MonoBehaviour
{
    public enum ActionId
    {
        Idle = 0,
        Walk = 1,
        Attack = 2,   // 空弦拉放：拉弓 → 松弦（箭由 EnemyArrow 在松弦时刻 spawn）
        Hurt = 3,
        Death = 4,    // 终态，播完停在最后一帧
        Run = 5       // 追击/撤退用，复用 Walk 的帧、节奏快 59%（2026-12-08 加）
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
