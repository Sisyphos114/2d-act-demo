using UnityEngine;

/// <summary>
/// 横版ACT动画预览测试脚本。
/// 仅驱动 Animator 参数，不做物理移动（角色原地演示动画）。
/// 按键：A/D 移动(走/跑)、W 跳跃、Shift 冲刺、J 轻攻击、K 重攻击、H 受击、L 死亡。
/// 挂载：角色预制体根节点（需有 Animator 组件）。
/// </summary>
[RequireComponent(typeof(Animator))]
public class PlayerAnimatorTester : MonoBehaviour
{
    [Header("速度切换：超过该输入强度判定为奔跑")]
    [Range(0f, 1f)] public float runThreshold = 0.5f;

    private Animator _anim;
    private int _isMove = Animator.StringToHash("IsMove");
    private int _isRun  = Animator.StringToHash("IsRun");
    private int _isJump = Animator.StringToHash("IsJump");
    private int _isDash = Animator.StringToHash("IsDash");
    private int _isDeath = Animator.StringToHash("IsDeath");
    private int _atkLight = Animator.StringToHash("AttackLight");
    private int _atkHeavy = Animator.StringToHash("AttackHeavy");
    private int _hitTrigger = Animator.StringToHash("HitTrigger");

    private bool _dead;

    void Awake()
    {
        _anim = GetComponent<Animator>();
    }

    void Update()
    {
        if (_dead) return; // 死亡后锁定全部输入

        // ---- 移动：A/D（也可用方向键）----
        float move = 0f;
        if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) move -= 1f;
        if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) move += 1f;

        bool moving = Mathf.Abs(move) > 0.01f;
        bool running = moving && Input.GetKey(KeyCode.LeftControl); // Ctrl+方向 = 跑
        _anim.SetBool(_isMove, moving);
        _anim.SetBool(_isRun, running);

        // 朝向（精灵面朝右为默认，向左则翻转）
        if (Mathf.Abs(move) > 0.01f)
        {
            Vector3 s = transform.localScale;
            s.x = move > 0 ? Mathf.Abs(s.x) : -Mathf.Abs(s.x);
            transform.localScale = s;
        }

        // ---- 跳跃 W（按住期间 = 在空中，松开 = 落地）----
        _anim.SetBool(_isJump, Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.Space));

        // ---- 冲刺 Shift（点按置 true，动画结束事件 OnDashEnd 复位）----
        if (Input.GetKeyDown(KeyCode.LeftShift))
            _anim.SetBool(_isDash, true);

        // ---- 攻击（Trigger 点按）----
        if (Input.GetKeyDown(KeyCode.J)) _anim.SetTrigger(_atkLight);
        if (Input.GetKeyDown(KeyCode.K)) _anim.SetTrigger(_atkHeavy);

        // ---- 受击 H ----
        if (Input.GetKeyDown(KeyCode.H)) _anim.SetTrigger(_hitTrigger);

        // ---- 死亡 L（一次性，不可逆）----
        if (Input.GetKeyDown(KeyCode.L))
        {
            _dead = true;
            _anim.SetBool(_isDeath, true);
            _anim.SetBool(_isMove, false);
            _anim.SetBool(_isJump, false);
        }
    }

    // ===== 动画事件回调（在攻击/受击/冲刺动画最后一帧触发，自动复位）=====
    // Animation Clip 里通过 Animation Event 调用同名方法即可。
    public void OnDashEnd()      { _anim.SetBool(_isDash, false); }
    public void OnActionEnd()    { /* 攻击/受击结束，AnyState 过渡自动回 idle */ }
    public void OnDeathEnd()     { /* 死亡动画播完，停留 */ }
}
