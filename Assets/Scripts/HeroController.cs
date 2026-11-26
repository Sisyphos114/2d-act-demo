using UnityEngine;

/// <summary>
/// 横版「原地动作」角色控制器（旧版 Input Manager，Input.GetKey 直接读取，不使用新 Input System）。
/// 只驱动 Animator 参数播放原地动画，【不做任何 Transform 位移】。
///
/// 输入：
///   A / D（或 ← / →） ：水平移动，D 朝右、A 朝左（决定左右朝向）
///   W / S（或 ↑ / ↓） ：仅上下输入，触发走动动画，但【不改变左右朝向】
///   LeftShift         ：按住时由走动升级为跑动
///   Space             ：跳跃
///   J                 ：挥剑
///   K                 ：轻攻击
///   LeftControl       ：闪避
///   H / G / T         ：调试用——受击 / 受重击 / 阵亡（后续战斗系统可直接调公开 API）
///
/// 打断规则（最新输入优先）：
///   - 玩家动作（跳跃/挥剑/轻攻击/闪避）：可互相打断，也可打断受击/受重击；
///   - 移动（WASD）可打断挥剑/轻攻击；跳跃/闪避中移动只更新朝向记忆，播完落地回 Idle
///   - 受击/受重击：反应状态，无移动出口，自然播完回 Idle（但可被其他 Trigger 打断）
///   - 阵亡：终态，一旦触发所有输入和其他动画失效，定格倒地最后一帧
///
/// Animator 参数：
///   Bool    IsWalk     —— 是否处于移动（WASD 任一按下）
///   Bool    IsRun      —— 是否跑动（移动中按住 LeftShift）
///   Bool    IsDead     —— 是否已阵亡（终态锁）
///   Trigger TriggerJump —— 触发跳跃
///   Trigger TriggerSlash—— 触发挥剑
///   Trigger TriggerHit / TriggerHeavyHit / TriggerDodge / TriggerDeath / TriggerLightAttack
///   Int     Dir        —— 1=朝右，-1=朝左
///   Float   IdleTimer  —— 静止累计秒数；≥2 状态机自动切到 Idle_Relax
///
/// 防翻面设计（核心）：
///   _lastDir 永久记忆最后一次【有效水平输入】方向；松开所有方向键时【不把 Dir 归 0】，
///   因此停下后直接进入同朝向的 Idle，绝不会出现"左移停下待机突然翻面朝右"的 bug。
/// </summary>
[RequireComponent(typeof(Animator))]
public class HeroController : MonoBehaviour
{
    [Header("待机设置")]
    [Tooltip("静止多少秒后进入放松待机 Idle_Relax（与状态机阈值保持一致）")]
    [Min(0f)]
    public float relaxDelay = 2f;

    [Header("移动设置")]
    [Tooltip("水平移动速度（世界单位/秒）")]
    public float moveSpeed = 3f;
    [Tooltip("跑动速度倍率（按住 LeftShift 时）")]
    public float runSpeedMultiplier = 1.6f;

    private Animator _anim;
    private SpriteRenderer _sr;

    // ---- Animator 参数 Hash（比每帧传字符串高效）----
    private static readonly int IsWalkHash       = Animator.StringToHash("IsWalk");
    private static readonly int IsRunHash        = Animator.StringToHash("IsRun");
    private static readonly int IsDeadHash       = Animator.StringToHash("IsDead");
    private static readonly int TriggerJumpHash  = Animator.StringToHash("TriggerJump");
    private static readonly int TriggerSlashHash = Animator.StringToHash("TriggerSlash");
    private static readonly int TriggerHitHash   = Animator.StringToHash("TriggerHit");
    private static readonly int TriggerHeavyHitHash = Animator.StringToHash("TriggerHeavyHit");
    private static readonly int TriggerDodgeHash = Animator.StringToHash("TriggerDodge");
    private static readonly int TriggerDeathHash = Animator.StringToHash("TriggerDeath");
    private static readonly int TriggerLightAttackHash = Animator.StringToHash("TriggerLightAttack");
    private static readonly int DirHash          = Animator.StringToHash("Dir");
    private static readonly int IdleTimerHash    = Animator.StringToHash("IdleTimer");

    private int _lastDir = 1;   // 最后一次有效水平朝向（-1 左 / 1 右），默认朝右
    private float _idleTimer;   // 静止计时
    private bool _isDead;       // 阵亡终态锁

    void Awake()
    {
        _anim = GetComponent<Animator>();
        _sr = GetComponent<SpriteRenderer>();
        // 编辑器/窗口失焦时游戏继续运行（便于后台测试；正式项目可按需要在 Build Settings 另行配置）
        Application.runInBackground = true;
    }

    void Start()
    {
        // 初始即朝右，Dir 从一开始就稳定在 1（避免 0 导致状态机无匹配朝向）
        _anim.SetInteger(DirHash, _lastDir);
    }

    void Update()
    {
        // 阵亡终态：冻结全部输入，动画停在倒地末帧（复活请重进 Play 模式或调用 Revive()）
        if (_isDead) return;

        // ============================================================
        // 1. 每帧全量读取输入（无任何屏蔽区，最新输入优先）
        // ============================================================
        bool left  = Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow);
        bool right = Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow);
        bool up    = Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow);
        bool down  = Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow);

        bool horizontalInput = left || right;
        bool moving = horizontalInput || up || down; // WASD 任一按下都算移动输入

        // —— 仅【水平输入】更新记忆朝向；W/S 不改朝向 ——
        if (right) _lastDir = 1;
        else if (left) _lastDir = -1;

        // ============================================================
        // 2. 一次性动作触发（按键 / 调试键；公开 API 同样走 FireAction 单点写入）
        // ============================================================
        if (Input.GetKeyDown(KeyCode.Space))        FireAction(TriggerJumpHash);
        if (Input.GetKeyDown(KeyCode.J))            FireAction(TriggerSlashHash);
        if (Input.GetKeyDown(KeyCode.K))            FireAction(TriggerLightAttackHash);
        if (Input.GetKeyDown(KeyCode.LeftControl))  FireAction(TriggerDodgeHash);
        if (Input.GetKeyDown(KeyCode.H))            PlayHit();
        if (Input.GetKeyDown(KeyCode.G))            PlayHeavyHit();
        if (Input.GetKeyDown(KeyCode.T))            { PlayDeath(); return; }

        // ============================================================
        // 3. 移动参数照常写入（挥剑/轻攻击中 → 状态机随时打断到 Walk/Run；
        //    跳跃/闪避中 → 仅更新朝向记忆，播完经 Idle 直接接 Walk/Run）
        // ============================================================
        _anim.SetInteger(DirHash, _lastDir);                       // 松开键也保持朝向（防翻面）
        _anim.SetBool(IsWalkHash, moving);
        _anim.SetBool(IsRunHash, moving && Input.GetKey(KeyCode.LeftShift));

        // 任一移动输入立即重置静止计时；无输入才累计
        if (moving) _idleTimer = 0f;
        else _idleTimer += Time.deltaTime;
        _anim.SetFloat(IdleTimerHash, _idleTimer);

        // ============================================================
        // 4. 水平位移（仅水平输入时移动 X 轴；跑动时加速；Y 不变）
        //    朝向由 Dir 参数驱动独立左右动画，无需 flipX（否则与 Left 动画叠加双重翻转）
        // ============================================================
        if (horizontalInput)
        {
            float curSpeed = Input.GetKey(KeyCode.LeftShift) ? moveSpeed * runSpeedMultiplier : moveSpeed;
            float dx = (right ? 1f : -1f) * curSpeed * Time.deltaTime;
            transform.position = new Vector3(transform.position.x + dx, transform.position.y, transform.position.z);
        }
    }

    // ================================================================
    // 动作触发（Animator Trigger 的唯一写入点：先就位 Dir，再发 Trigger，
    // 最后清静止计时——顺序固定，避免 Any State 转换读到旧朝向）
    // ================================================================
    private void FireAction(int triggerHash)
    {
        _anim.SetInteger(DirHash, _lastDir);
        _anim.SetTrigger(triggerHash);
        _idleTimer = 0f;
    }

    // ---- 供后续战斗系统调用的公开 API（当前由调试键 H/G/T 驱动）----
    public void PlayHit()      => FireAction(TriggerHitHash);
    public void PlayHeavyHit() => FireAction(TriggerHeavyHitHash);
    public void PlayDodge()    => FireAction(TriggerDodgeHash);
    public void PlayLightAttack() => FireAction(TriggerLightAttackHash);

    /// <summary>阵亡：置终态锁 IsDead，状态机进入 Death 后不再响应任何动作。</summary>
    public void PlayDeath()
    {
        if (_isDead) return;
        _isDead = true;
        _anim.SetBool(IsDeadHash, true);
        FireAction(TriggerDeathHash);
    }

    /// <summary>复活/重置（重生点使用）：解除输入锁；状态离开 Death 需再触发任一动作（如跳跃）。</summary>
    public void Revive()
    {
        _isDead = false;
        _anim.SetBool(IsDeadHash, false);
        _idleTimer = 0f;
        _anim.SetFloat(IdleTimerHash, 0f);
        FireAction(TriggerJumpHash); // 用一个玩家动作把状态机拉出 Death（重生起身占位，后续可换专用复活动画）
    }

    // ================================================================
    // 动画事件回调（由各动作 Clip 末帧调用，自然播完才会触发；
    // 被打断提前离场时不会触发，无需处理）
    // ================================================================
    public void OnJumpEnd()        => _idleTimer = 0f; // 落地后重新累计静止时间
    public void OnSlashEnd()       => _idleTimer = 0f; // 收剑后重新累计
    public void OnHitEnd()         => _idleTimer = 0f;
    public void OnHeavyHitEnd()    => _idleTimer = 0f;
    public void OnDodgeEnd()       => _idleTimer = 0f;
    public void OnLightAttackEnd() => _idleTimer = 0f;
}
