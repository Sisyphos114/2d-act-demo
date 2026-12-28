using UnityEngine;

/// <summary>
/// 哥布林外观控制：把 Action / Dir 同步到 Goblin.controller 的两个 Int 参数。
///
///   Action: 0=Idle 待机, 1=Walk 行走, 2=Attack 突刺, 3=Hurt 受击, 4=Death 死亡, 5=Run 小跑
///   Dir:    1=朝右, -1=朝左（精灵表是预翻转的双向表，靠参数切状态，不做 flipX）
///
/// Run（2026-12-08 新增）不是新美术：图生图做 Run 三次全废（模型把 chibi 体型重画了），
/// 改成「复用 Walk 的同一批 sprite，只把 key 间隔从 0.0667s 压到 0.04s」——
/// 时长 1.333s → 0.8s，步频快 66%，造型 100% 一致。
/// 生成脚本 Tools/pipeline/make_run_from_walk.py。
///
/// 为什么不做 flipX：本项目所有敌人（臭企鹅 / 哥布林）都是「右向源表 + 逐格镜像出左向表」，
/// 用 Dir 参数切到 *_Left 状态。flipX 会让精灵的脚底 pivot 左右不对称，站位会漂。
///
/// 与 PenguinNPC 的关系：结构照抄（同一套 Action/Dir 约定），但**不做动作缩放表**——
/// 哥布林的精灵表已经由 Tools/pipeline/extract.py 统一归一化到「脚底 127px / 身高 235px」，
/// 各动作天然同尺度，运行时不需要再补缩放。
/// </summary>
[DisallowMultipleComponent]
public class GoblinNPC : MonoBehaviour
{
    public enum ActionId
    {
        Idle = 0,
        Walk = 1,
        Attack = 2,   // 突刺：前摇 0.4~0.7s（见 Docs/PHASE1_落地对齐.md §2.3）
        Hurt = 3,
        Death = 4,    // 终态，播完停在最后一帧
        Run = 5       // 追击/撤退用，复用 Walk 的帧、节奏快 66%
    }

    public ActionId action = ActionId.Idle;
    [Range(-1, 1)] public int dir = 1;

    [Header("体型")]
    [Tooltip("整只哥布林的缩放。1 = 精灵表原尺寸（身高 235px / PPU 128 ≈ 1.84 世界单位）")]
    public float baseScale = 0.62f;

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

        // pivot 已经在贴图里对齐脚底，X/Y 同比缩放即可，不会浮空
        transform.localScale = new Vector3(baseScale, baseScale, baseScale);
    }

#if UNITY_EDITOR
    private void OnValidate()
    {
        if (Application.isPlaying && _anim != null) Apply();
    }
#endif
}
