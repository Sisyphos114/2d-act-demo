using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 2D ACT 角色控制器（Rigidbody2D 物理版）。
///   A / D（或 ← / →）：水平移动
///   按住 Shift        ：奔跑（速度更快，播放 Run 动画）
///   Space             ：跳跃（土狼时间 + 长按高跳/短按低跳 + 下落重力放大）
///   L                 ：Strike 蓄力攻击（仅地面起手，27帧@15fps）：
///                       · 按住不放 → 播到第12帧定住蓄力，蓄满3秒自动播放剩余动作
///                       · 第12帧前松手（点按也算）→ 直接跳到第15帧攻击帧放招
///                       · 蓄力定住期间松手 → 同样跳到第15帧释放
///                       · 第15-19帧出招锁定；第19帧起后摇可被移动/跳跃打断
///   LeftControl       ：闪避（仅地面，2026-10-15 改版按键分工）：
///                       · 奔跑中（Shift+方向）→ Slide 长距离滑铲（≈10.2u，全程硬锁1.4s播完才解锁，无敌f3-f9）
///                       · 反向键按住        → 旧通用 Dodge 后撤（匀速2.0u，硬锁）
///                       · 走路/待机+完美窗口 → DodgePerfectWalk 下蹲残影（前滑1.3u，无敌f0-f5，硬锁）
///                       · 走路/待机+非完美   → DodgeWalkNormal 贴地滑铲（2.5u，无敌f3-f4，f5起可打断）
///   H                 ：下段闪避（前滚翻 DodgeRunNormal，前移3.6u，无敌f3-f5，f8起可打断）
///   Y                 ：招架防反（撤步斩 DodgeBackPerfect，后撤2.0u，无敌f1-f4，硬锁；
///                       真实「招架成功」门控待战斗系统接入，当前按键直接出招便于测试）
///                       完美判定 = 按键瞬间敌方攻击命中剩余时间 ≤ dodgePerfectWindow（默认4帧0.267s）
///
/// 特性：
///   1. 土狼时间（Coyote Time）：离开地面后 coyoteTime 内仍可起跳，掉下去瞬间还能救一下
///   2. 变量跳跃高度：按住空格跳得高；在长按判定窗口内松开 → 立刻削减向上冲量 → 低跳
///   3. 非对称重力：上升 upGravityScale；下落 ×fallGravityMultiplier，落地干脆
///   4. 单段跳：每次离地周期只允许一次（土狼窗口内），空中不能再触发
///   5. 地面检测：子物体 GroundCheck，OverlapCircle 检测 Ground 图层
///
/// Animator 参数（本脚本直接驱动）：
///   Bool IsMove —— 是否有水平输入
///   Bool IsRun  —— 水平移动中且按住 Shift
///   Bool IsJump —— 离地=true，落地=false
/// 兼容附加（现有 22 状态机需要，不影响新参数）：
///   Int Dir、Bool IsWalk、Trigger TriggerJump
/// 攻击（Trigger 单点写入 FireAction，同旧 HeroController 时序约定）：
///   Trigger TriggerStrike —— Strike 蓄力攻击（L 键，仅地面起手；
///   完整蓄力状态机见 UpdateStrike：起手1-12帧 / 定住蓄力3s / 释放跳15帧 / 19帧解锁后摇）
///
/// 与 CameraFollowPlayer / Parallax2D 链路：
///   FixedUpdate 写 rb.velocity 移动 Hero → 相机 LateUpdate 跟随 → 背景视差平移。无任何克隆代码。
/// </summary>
[RequireComponent(typeof(Rigidbody2D), typeof(Animator))]
public class PlayerController : MonoBehaviour
{
    [Header("移动设置")]
    [Tooltip("走路速度（世界单位/秒）")]
    public float moveSpeed = 7f;
    [Tooltip("奔跑速度（按住 Shift 时，世界单位/秒）")]
    public float runSpeed = 11f;

    [Header("蓄力跳跃（地面第一段）")]
    [Tooltip("瞬间松开时的跳跃初速度（短跳顶点约0.6u）")]
    public float minJumpForce = 6f;
    [Tooltip("按住超过 chargeTimeToMax 后的跳跃初速度（长跳顶点约3.4u）")]
    public float maxJumpForce = 11f;
    [Tooltip("从最小到最大跳跃力所需的按住时间（秒）")]
    public float chargeTimeToMax = 0.3f;
    [Tooltip("土狼时间：离开地面后多少秒内仍允许起跳")]
    public float coyoteTime = 0.12f;

    [Header("二段跳（空中）")]
    [Tooltip("空中允许的额外跳跃次数。0=单段跳，1=二段跳")]
    [Range(0, 3)]
    public int maxAirJumps = 1;
    [Tooltip("空中二段跳的固定初速度（瞬发不蓄力）")]
    public float airJumpForce = 9f;

    [Header("D 档空战")]
    [Tooltip("空中斩后摇可用二段跳取消（jump cancel），让「空中斩 → 二段跳 → 再斩」连起来")]
    public bool allowAirJumpCancel = true;
    [Tooltip("空中攻击期间保留水平惯性：externalActionLock 会把 _moveInput 清零，\n不接管的话起跳带进来的水平速度会被 FixedUpdate 一帧抹平")]
    public bool airAttackKeepMomentum = true;
    [Tooltip("空中攻击期间惯性衰减（u/s²）；0 = 完全保留，调大则缓慢刹车")]
    public float airAttackDriftFriction = 3f;

    [Header("重力设置")]
    [Tooltip("上升阶段重力缩放（Rigidbody2D.gravityScale）。1.8 → 上升期约0.62s")]
    public float upGravityScale = 1.8f;
    [Tooltip("下落重力放大倍数（下落 gravityScale = upGravityScale × 此值）。2.5 → 下落快、落地干脆")]
    public float fallGravityMultiplier = 2.5f;
    [Tooltip("贴墙缓降：空中贴着平台侧壁、几乎悬停时给的向下速度（u/s，负值向下）")]
    public float wallSlideSpeed = -2.5f;

    [Header("边缘助推（跳跃手感）")]
    [Tooltip("开启后：向右/左跳、贴着平台侧壁上升、脚底离平台顶只差一点点时，自动补一记上升速度把角色托上去。\n" +
             "解决「明明跳得够高，却总是差 0.1u 挂在台沿上掉下来」的手感问题")]
    public bool ledgeAssist = true;
    [Tooltip("脚底距平台顶面多少以内才补（世界单位）。0.75 ≈ 三分之二个瓦片高度；\n" +
             "实测 2 格高台阶：蓄力稍少时脚底最高只到台面下方 0.6~0.7，必须覆盖到这段才救得回来")]
    public float ledgeAssistMaxGap = 0.75f;
    [Tooltip("只在本帧垂直速度低于此值时才介入（u/s）：上升还很快时够得着，不需要补，避免把正常跳跃改高")]
    public float ledgeAssistMaxVy = 3.5f;
    [Tooltip("补到「刚好越过平台顶」之后再额外多给的高度（世界单位），留一点余量好让底部圆弧跨过去")]
    public float ledgeAssistMargin = 0.18f;
    [Tooltip("两次助推的最小间隔（秒）：防止连续帧反复补，变成自动爬墙")]
    public float ledgeAssistCooldown = 0.35f;

    [Header("调试")]
    [Tooltip("仅调试用：非 0 时强制覆盖左右输入（1=右，-1=左，0=用真实按键）。自动化测试用，正常游戏保持 0")]
    public float debugMoveInput = 0f;

    [Header("空中姿态")]
    [Tooltip("跳跃动画播放到此进度后冻结在该帧（0~1）。跳跃动画共9帧：第1帧=0、第5帧=0.444、末帧=0.889")]
    [Range(0f, 1f)]
    public float airPoseFreezeAt = 0.444f;

    [Tooltip("竖直速度低于此值（u/s，负=向下）判定为「下落」，切 Fall 循环动画；" +
             "滞空顶点附近速度接近 0，用一个负阈值可以避免顶点处抖动切换")]
    public float fallAnimVelocity = -1.2f;
    [Tooltip("离地后至少下落这么久才切 Fall（秒）：短促小跳不切，避免落地前一瞬间闪一下")]
    public float fallAnimDelay = 0.06f;
    [Tooltip("下落动画总开关。关掉 = 回到旧方案：全程保持跳跃顶点冻结帧，不播 Fall 循环")]
    public bool useFallAnimation = true;

    [Header("击倒（倒地）")]
    [Tooltip("倒地锁：由 PlayerStatusSim 在击倒时置 true、起身时置 false。" +
             "期间不读任何左右输入，水平速度只允许按摩擦力衰减到 0")]
    [HideInInspector] public bool knockdownLock;
    [Tooltip("倒地期间的水平摩擦减速度（u/s²）：击退余速会在这条阻力下滑停，按方向键也不会移动")]
    public float knockdownFriction = 22f;

    [Header("已弃用（不再使用）")]
    [Tooltip("已弃用：改用蓄力跳跃，minJumpForce/maxJumpForce/chargeTimeToMax 替代")]
    public float jumpForce = 11f;
    [Tooltip("已弃用：蓄力跳跃不再需要松手削减")]
    public float jumpCutMultiplier = 0.3f;
    [Tooltip("已弃用：蓄力跳跃不再需要时间窗口判断")]
    public float jumpHoldTimeThreshold = 0.18f;

    [Header("地面检测")]
    [Tooltip("地面检测点子物体（放在角色脚底）")]
    public Transform groundCheck;
    [Tooltip("地面检测半径")]
    public float groundCheckRadius = 0.15f;
    [Tooltip("地面图层（Ground）")]
    public LayerMask groundMask;

    [Header("蓄力重击（Strike · L 键）")]
    [Tooltip("按住多久算「重击」（秒）：从按下 L 起算，≥ 该值松手 → 敌人吃重击击退")]
    public float strikeHeavyCharge = 2f;
    [Tooltip("轻放（蓄力不足）的伤害")]
    public float strikeDamage = 16f;
    [Tooltip("重放的伤害倍率（≥ strikeHeavyCharge 时乘上去）")]
    public float strikeHeavyDamageMul = 1.8f;
    [Tooltip("轻放的敌人水平击退初速（u/s）")]
    public float strikeKnockback = 3.0f;
    [Tooltip("重放的击退倍率")]
    public float strikeHeavyKnockbackMul = 2.4f;
    [Tooltip("判定盒中心（相对角色原点，x 为正 = 朝向侧）")]
    public Vector2 strikeHitboxCenter = new Vector2(1.30f, 0.20f);
    [Tooltip("判定盒尺寸")]
    public Vector2 strikeHitboxSize = new Vector2(2.80f, 2.20f);
    [Tooltip("判定开启帧（27 帧里第几帧起生效）")]
    public float strikeHitFrame = 15f;
    [Tooltip("命中顿帧（秒）")]
    public float strikeHitstop = 0.15f;
    [Tooltip("敌人图层（默认全部，脚本内再按 IDamageable 过滤）")]
    public LayerMask strikeEnemyMask = ~0;

    [Header("闪避（LeftControl）")]
    [Tooltip("完美判定窗口上界（秒）：敌方攻击的命中时刻在 0.45s 内到达 → 完美闪避。\n" +
             "配合 PerfectWalk 的 0~0.4s 无敌帧，等于「这一下确实能吃住」，不是拍脑袋的固定时长")]
    public float dodgePerfectWindow = 0.45f;
    [Tooltip("完美判定下界宽容（秒）：命中比无敌帧还早一点点时仍判完美。0.03 ≈ 半帧，给按键延迟留余量")]
    public float dodgePerfectLeadGrace = 0.03f;
    [Tooltip("调试：勾选后所有闪避都按完美判定（验证完美变体表现用）")]
    public bool debugAlwaysPerfect = false;

    [Header("闪避 · 距离判定（远处挥空不再算闪避成功 / 不再触发时停）")]
    [Tooltip("攻击来源与玩家的水平距离超过它，就不注册完美窗口、也不发放闪避成功奖励。0 = 关闭距离判定（旧行为）")]
    public float dodgeProximityRadius = 3.2f;
    [Tooltip("垂直距离上限，单独放宽：站在高/低平台上时不该被判成「离太远」")]
    public float dodgeProximityHeight = 2.4f;
    [Tooltip("敌人挥空判定时，判定盒半宽之外额外允许的容差（沿用原有 1.6 手感，可在 Inspector 收紧）")]
    public float dodgeProximityPadding = 1.6f;

    [Header("完美闪避 · 时停（只冻结画面中已有的怪）")]
    [Tooltip("完美闪避起手时冻结触发那一刻画面里已经存在的怪物；玩家、UI、特效全部保持正常时间。之后刷出来的怪不受影响。关掉则只闪金光")]
    public bool perfectSlowMo = true;
    [Tooltip("冻结持续时长（真实时间，秒）")]
    public float perfectSlowDuration = 0.45f;
    [Tooltip("时停期间保持无敌：时停只冻结画面里已有的怪，后刷出来的怪仍可能补刀")]
    public bool perfectDodgeInvulnDuringSlow = true;

    [Header("闪避奖励 · 移速（普通蓝 / 完美金都给）")]
    [Tooltip("普通闪避成功（蓝光）也给一段移速加成")]
    public bool dodgeSpeedBoost = true;
    [Tooltip("普通档移速倍率：1.25 = 快 25%")]
    [Range(1f, 2.5f)] public float dodgeSpeedBoostMul = 1.25f;
    [Tooltip("普通档加速时长（真实时间，秒）")]
    public float dodgeSpeedBoostDuration = 2.0f;
    [Tooltip("完美闪避成功（金光）的移速加成")]
    public bool perfectDodgeSpeedBoost = true;
    [Tooltip("完美档移速倍率：1.35 = 快 35%")]
    [Range(1f, 2.5f)] public float perfectDodgeSpeedMul = 1.35f;
    [Tooltip("完美档加速时长（真实时间，秒）")]
    public float perfectDodgeSpeedDuration = 3.0f;

    [Header("完美闪避奖励 · 霸体免伤")]
    [Tooltip("完美闪避成功（金光）额外给一段霸体免伤：不掉血、不击退、不进受击硬直、不被催眠")]
    public bool perfectDodgeSuperArmor = true;
    [Tooltip("霸体免伤时长（真实时间，秒）")]
    public float perfectDodgeSuperArmorDuration = 3.0f;

    [Header("闪避表现")]
    [Tooltip("闪避成功（真的躲掉一次攻击）时放冲击环 + 火花")]
    public bool dodgeSuccessFx = true;
    [Tooltip("闪避残影：整个闪避过程留下逐渐淡出的影子")]
    public bool dodgeAfterimage = true;
    [Tooltip("残影间隔（秒）：越小越密，0.05 ≈ 一次闪避留 4~6 个")]
    public float dodgeAfterimageInterval = 0.05f;
    [Tooltip("残影存活时长（秒）")]
    public float dodgeAfterimageLife = 0.22f;
    [Header("外部动作锁（轻攻击连段调用，勿手改）")]
    [Tooltip("LightAttackCombo 出招期间置 true：吞掉移动/跳跃输入（等价于 Strike 的输入锁）")]
    [HideInInspector] public bool externalActionLock;
    [Tooltip("D 档：空中攻击进行中（LightAttackCombo 写）。FixedUpdate 据此保留水平惯性")]
    [HideInInspector] public bool airAttackDriftActive;
    [Tooltip("LightAttackCombo 判定段前冲：置 true 时 FixedUpdate 用 overrideVelocityX 覆盖水平速度")]
    [HideInInspector] public bool movementOverride;
    [Tooltip("外部位移接管时的水平速度（u/s），由连段脚本按 ease-out 曲线逐帧写入")]
    [HideInInspector] public float overrideVelocityX;

    [Header("受击 / 死亡（由 PlayerStatusSim 写入，勿手改）")]
    [Tooltip("受击硬直剩余秒数：>0 时吞掉移动/跳跃/攻击输入；闪避在 CanDodgeCancel 后放行")]
    [HideInInspector] public float hurtLockTimer;
    [Tooltip("受击击退中：FixedUpdate 用阻尼衰减速度，不写 _moveInput")]
    [HideInInspector] public bool hurtKnockback;
    [Tooltip("死亡锁：死亡到重生之间吞掉全部输入")]
    [HideInInspector] public bool deadLock;

    // ---- 内部状态 ----
    private Rigidbody2D _rb;
    private Animator _anim;
    private static PhysicsMaterial2D _noFrictionMat;   // 零摩擦材质（所有主角实例共用一份）
    private float _moveInput;          // -1 / 0 / 1（Update 采样，FixedUpdate 使用）
    private bool _runHeld;             // Shift 是否按住（奔跑）
    private float _coyoteTimer;       // 土狼时间剩余
    private bool _jumpConsumed;       // 本次离地周期已起跳（单段跳门控，仅对地面跳生效）
    private bool _isCharging;         // 是否正在蓄力（按住空格期间）
    private float _jumpChargeTimer;   // 本次蓄力时长（按住空格的时间）
    private int _airJumpCount;        // 本次离地周期内已用空中跳跃次数
    private bool _isGrounded;
    private bool _wasGrounded;        // 上一帧是否在地面（用于检测落地瞬间）
    private int _airDir;              // 空中姿态冻结时的朝向（0=无，1=右，-1=左）
    private float _airFallingTime;    // 本次离地后「持续下落」的累计时长（用来做 fallAnimDelay）
    private bool _fallAnimUsed;       // 本次滞空已进入下落动画（锁存：防止速度在阈值附近抖动导致姿势来回闪）
    private string _airAnimState;     // 当前手动播放的空中状态名（Fall_Right / Jump_Left…），落地清空
    private int _lastPressDir;        // 左右键「最后按下」的方向（0=没按过）：同时按住时用它决定往哪走
    private int _lastDir = 1;         // 最后一次有效水平朝向（攻击触发时使用；停止移动后保持不翻面）
    private float _curMoveSpeed;      // 当前水平速度（平时瞬时切换；力竭降速时平滑过渡）
    private float _ledgeAssistCd;     // 边缘助推冷却剩余
    private bool _ledgeAssistUsed;    // 本次起跳是否已经助推过（每次起跳/二段跳重置：防止连续帧叠加把角色顶飞）
    private Collider2D _bodyCol;      // 身体碰撞体缓存（测脚底高度用）
    private JumpTilePassthrough _jumpPass; // 跳跃穿台沿（临时忽略 Player×Ground，见 Assets/Scripts/JumpTilePassthrough.cs）
    private LightAttackCombo _lightAttack; // 轻攻击（空中姿态要让位给它，否则 PlayAir 会踩掉攻击状态）
    private bool _airAttackWasBusy;        // 上一帧是否正在空中攻击：攻击结束时主动恢复一次空中姿态

    // ---- 生命 / 耐力（同物体上的兄弟组件，可为 null）----
    private PlayerStamina _stamina;
    private PlayerStatusSim _status;

    // ---- Strike 蓄力攻击状态机 ----
    private enum StrikePhase { None, WaitEntry, Windup, Hold, Attack, Recovery }
    private StrikePhase _strikePhase = StrikePhase.None;
    private int _strikeStateHash;     // 当前 Strike 状态（Strike_Right/Left 的 shortNameHash）
    private float _strikeHoldTimer;   // 定住蓄力已持续时长
    private float _strikeWaitTimer;   // WaitEntry 防呆计时（转换迟迟未发生时强制复位）
    private float _strikeChargeElapsed; // 从按下 L 起的累计蓄力时长（Windup + Hold），判重击用
    private bool  _strikeReleaseHeavy;  // 本次释放是否算重击（松手/蓄满那一刻定下来）
    private readonly HashSet<Collider2D> _strikeHitTargets = new HashSet<Collider2D>();  // 本次出招已命中的碰撞体
    private Coroutine _strikeHitstopCo;

    // Strike 蓄力节奏（27 帧 @15fps；第F帧的显示区间为 normTime×27 ∈ [F-1, F)）
    private const float StrikeTotalFrames = 27f;
    private const float StrikeChargeFrame = 12f;   // 播到第12帧定住（蓄力姿势）
    private const float StrikeReleaseFrame = 15f;  // 松手/释放：直接跳到的攻击帧
    private const float StrikeFreeAfter = 19f;     // 播到第19帧起解锁输入（后摇可被打断）
    private const float StrikeHoldMax = 3f;        // 定住蓄满3秒自动释放

    // ---- 闪避状态机（四变体，策划见 Docs/闪避动作触发策划参考.md）----
    private enum DodgePhase { None, WaitEntry, Active, Recovery }
    private enum DodgeKind { PerfectWalk, WalkNormal, BackPerfect, RunNormal, SlideLong, LegacyBack }
    private DodgePhase _dodgePhase = DodgePhase.None;
    private DodgeKind _dodgeKind;
    private int _dodgeDir = 1;            // 起手时锁定的朝向（整个闪避期间不变；后撤也不翻面）
    private int _dodgeWaitFrames;          // WaitEntry 防呆帧数（按帧数而不是秒：编辑器掉帧/慢放都不会误判）
    private bool _dodgeMoveOverride;      // FixedUpdate 是否用闪避位移表覆盖水平速度
    private float _dodgeVelocityX;        // 当前帧查表得出的水平速度（Update 算、FixedUpdate 用）
    private float _dodgeSpeedBoostUntil;          // 闪避移速加成到期时刻（unscaledTime，0=无加成）
    private float _dodgeSpeedBoostMul = 1f;      // 当前生效的倍率（普通 / 完美两档）
    private bool _dodgeIsPerfect;                // 本次闪避是完美判定（决定特效档位 + 是否慢放）
    private bool _dodgeEvadedFired;              // 本次闪避已经报过"成功"了（一次闪避只表演一次）
    private float _dodgeTrailTimer;              // 残影生成节流
    private float _dodgeClock;                   // 闪避自身时钟（玩家侧时间：慢放按真实时间走，冻结时停）
    private SpriteRenderer _playerSr;            // 本体渲染器（残影 / 排序参照，懒取）
    private float _incomingAttackEta = -1f; // 最近敌方攻击的命中剩余时间（秒），-1=无威胁

    // 逐帧位移表（u，正值；方向由 dirSign 决定）。来源：策划文档第 5 节
    private static readonly float[] MovePerfectWalk = { 0.42f, 0.52f, 0.44f, 0.20f, 0.06f, 0f, 0f };       // 前 1.64u（残影在身后＝本体确实闪出去）
    private static readonly float[] MoveWalkNormal  = { 0.55f, 0.62f, 0.58f, 0.42f, 0.23f, 0.10f };      // 前 2.50u
    private static readonly float[] MoveBackPerfect = { 0.55f, 0.58f, 0.45f, 0.25f, 0.12f, 0.05f };      // 后 2.00u
    private static readonly float[] MoveRunNormal   = { 0.20f, 0.40f, 0.50f, 0.50f, 0.50f, 0.50f, 0.38f, 0.37f, 0.25f }; // 前 3.60u
    // 长距离滑铲（源表50帧抽样21帧：下切7/滑行6/起身5/收势3）×1.4 强化：前 ≈10.2u，
    // 峰值 ≈15.3 u/s（起滑比奔跑 11 u/s 更快，随后单调衰减趋停）——滑铲必须比纯跑更远才有价值
    private static readonly float[] MoveSlide =
        { 1.02f, 0.95f, 0.88f, 0.81f, 0.74f, 0.67f, 0.62f,      // 下切入滑（爆发冲刺）
          0.56f, 0.52f, 0.48f, 0.43f, 0.39f, 0.36f,             // 贴地滑行（缓慢衰减）
          0.34f, 0.31f, 0.28f, 0.25f, 0.22f,                    // 起身（继续刹车）
          0.18f, 0.11f, 0.06f };                                // 收势（趋停）
    private const float LegacyBackSpeed = 3.37f;    // 旧通用 Dodge 后撤匀速（2.0u / 0.593s）

    /// <summary>闪避变体参数：帧表/方向/无敌帧区间（0基含端点）/输入解锁帧（-1=硬锁到 OnDodgeEnd）</summary>
    private struct DodgeSpec
    {
        public float[] Moves;     // 逐帧位移；null = 匀速（旧通用 Dodge 帧时长不均匀，不查表）
        public float DirSign;     // +1 沿朝向（前），-1 逆朝向（后撤）
        public int Frames;        // 总帧数（帧号 = normTime × Frames）
        public int InvStart;      // 无敌起始帧（0基），-1 = 无无敌
        public int InvEnd;        // 无敌结束帧（0基，含）
        public int FreeFrame;     // 输入解锁帧（0基，到达后转 Recovery），-1 = 全程硬锁
    }

    private static DodgeSpec GetSpec(DodgeKind k)
    {
        switch (k)
        {
            case DodgeKind.PerfectWalk: // 动作1：下蹲残影 7帧，无敌 f0-f5（0~0.4s，起手即无敌），硬锁
                // 无敌帧改成**起手就生效**：完美闪避本来就该"按了就能吃住"，
                // 原来 f1 起（第 0 帧 0~0.067s 空窗）会出现「金光闪了却挨打」的割裂感。
                // 位移 2026-11-06 从「原地 0u」改成前滑 1.3u：动作前 3 帧的绿色残影是画在**身后**的，
                // 本来就表示"本体闪出去、影子留在原地"；原地不动会让人恰好收在怪体内 → 闪避结束必卡。
                return new DodgeSpec { Moves = MovePerfectWalk, DirSign = 1f, Frames = 7, InvStart = 0, InvEnd = 5, FreeFrame = -1 };
            case DodgeKind.WalkNormal:  // 动作2：贴地滑铲 6帧，无敌 f3-f4，f5（0.267s）起可打断
                return new DodgeSpec { Moves = MoveWalkNormal, DirSign = 1f, Frames = 6, InvStart = 2, InvEnd = 3, FreeFrame = 4 };
            case DodgeKind.BackPerfect: // 动作3：后撤斩 6帧，无敌 f1-f4，硬锁
                return new DodgeSpec { Moves = MoveBackPerfect, DirSign = -1f, Frames = 6, InvStart = 0, InvEnd = 3, FreeFrame = -1 };
            case DodgeKind.RunNormal:   // 动作4：前滚翻 9帧，无敌 f3-f5，f8（0.467s）起可打断（H 键·下段闪避）
                return new DodgeSpec { Moves = MoveRunNormal, DirSign = 1f, Frames = 9, InvStart = 2, InvEnd = 4, FreeFrame = 7 };
            case DodgeKind.SlideLong:   // 长距离滑铲 21帧=1.4s，无敌 f3-f9（0.467s），全程硬锁播完才回输入
                return new DodgeSpec { Moves = MoveSlide, DirSign = 1f, Frames = 21, InvStart = 2, InvEnd = 8, FreeFrame = -1 };
            default:                    // LegacyBack：旧通用 Dodge 10帧，向后匀速 2.0u，无无敌，硬锁
                return new DodgeSpec { Moves = null, DirSign = -1f, Frames = 10, InvStart = -1, InvEnd = -1, FreeFrame = -1 };
        }
    }

    // ---- Animator Hash ----
    private static readonly int IsMoveHash = Animator.StringToHash("IsMove");
    private static readonly int IsRunHash  = Animator.StringToHash("IsRun");
    private static readonly int IsJumpHash = Animator.StringToHash("IsJump");
    // 兼容现有状态机
    private static readonly int DirHash          = Animator.StringToHash("Dir");
    private static readonly int IsWalkHash       = Animator.StringToHash("IsWalk");
    private static readonly int TriggerJumpHash  = Animator.StringToHash("TriggerJump");
    // 攻击
    private static readonly int TriggerStrikeHash = Animator.StringToHash("TriggerStrike");
    // Strike 状态（读取当前播放帧 / Play 跳帧用）
    private static readonly int StrikeRightStateHash = Animator.StringToHash("Strike_Right");
    private static readonly int StrikeLeftStateHash = Animator.StringToHash("Strike_Left");
    // 闪避（4 变体 Trigger + 旧通用 TriggerDodge 回落）
    private static readonly int TriggerDodgeHash             = Animator.StringToHash("TriggerDodge");
    private static readonly int TriggerDodgePerfectWalkHash  = Animator.StringToHash("TriggerDodgePerfectWalk");
    private static readonly int TriggerDodgeWalkNormalHash   = Animator.StringToHash("TriggerDodgeWalkNormal");
    private static readonly int TriggerDodgeBackPerfectHash  = Animator.StringToHash("TriggerDodgeBackPerfect");
    private static readonly int TriggerDodgeRunNormalHash    = Animator.StringToHash("TriggerDodgeRunNormal");
    private static readonly int TriggerSlideHash             = Animator.StringToHash("TriggerSlide");
    // 闪避状态集合（10 个 = 4 变体×2 向 + 旧 Dodge×2 向；用于"是否仍在闪避状态"检测）
    private static readonly int[] DodgeStateHashes =
    {
        Animator.StringToHash("DodgePerfectWalk_Right"), Animator.StringToHash("DodgePerfectWalk_Left"),
        Animator.StringToHash("DodgeWalkNormal_Right"),  Animator.StringToHash("DodgeWalkNormal_Left"),
        Animator.StringToHash("DodgeBackPerfect_Right"), Animator.StringToHash("DodgeBackPerfect_Left"),
        Animator.StringToHash("DodgeRunNormal_Right"),   Animator.StringToHash("DodgeRunNormal_Left"),
        Animator.StringToHash("Dodge_Right"),            Animator.StringToHash("Dodge_Left"),
        Animator.StringToHash("Slide_Right"),            Animator.StringToHash("Slide_Left"),
    };

    void Awake()
    {
        _rb = GetComponent<Rigidbody2D>();
        _anim = GetComponent<Animator>();
        _stamina = GetComponent<PlayerStamina>();
        _status = GetComponent<PlayerStatusSim>();
        _lightAttack = GetComponent<LightAttackCombo>();
        _curMoveSpeed = moveSpeed;

        // Rigidbody2D 推荐配置（防止角色翻倒、平滑插值）
        _rb.constraints = RigidbodyConstraints2D.FreezeRotation;
        if (_rb.interpolation == RigidbodyInterpolation2D.None)
            _rb.interpolation = RigidbodyInterpolation2D.Interpolate;

        // 引用兜底：Inspector 被 Reset 清空时自动找回，避免永久判定为空中
        if (groundCheck == null)
        {
            var t = transform.Find("GroundCheck");
            if (t != null) groundCheck = t;
        }
        if (groundMask.value == 0)
            groundMask = LayerMask.GetMask("Ground");

        // 桥面单独一层（Bridge，第 11 层）：只有主角把它当地面。
        // 怪物的 EnemyMotor.groundMask 只含 Ground，桥在它眼里不存在 → 走到桥头判成悬崖停步，
        // 这就是「主角能过、怪过不去」的全部机制，不需要给 AI 写额外禁行逻辑。
        int bridgeLayer = LayerMask.NameToLayer("Bridge");
        if (bridgeLayer >= 0) groundMask |= 1 << bridgeLayer;

        EnsureFrictionlessColliders();

        _bodyCol = GetComponent<Collider2D>();
        _ledgeAssistCd = 0f;

        // 层兜底：场景里旧的玩家实例可能还在 Default 层（分层是后来加的），进 Play 时自动纠正，
        // 否则「闪避穿透 / 怪物重叠」两条规则对它都不生效。
        PhysicsLayers.EnsurePlayerLayer(gameObject);

        // 霸体 / 加速的常驻光环：独立对象，每帧读本脚本与 PlayerStatusSim 的真实状态，
        // 不在这里 spawn 定时特效 —— 重生、调试强制清除 buff 时光环会跟着一起消失。
        PlayerBuffAura.Attach(this);

        // 箭矢偏转 / 弹反参数：场景里已挂好一份（Inspector 可调）；
        // 新场景 / 预制体没带就补一个，保证判定服务永远有配置可读。
        if (GetComponent<ArrowParrySettings>() == null)
            gameObject.AddComponent<ArrowParrySettings>();

        // 跳跃穿台沿：场景里已挂好一份（Inspector 可调）；新场景 / 预制体没带就补一个。
        _jumpPass = GetComponent<JumpTilePassthrough>();
        if (_jumpPass == null) _jumpPass = gameObject.AddComponent<JumpTilePassthrough>();
    }

    /// <summary>脚底世界坐标 y（取身体碰撞体的下边界；没有碰撞体时退回 transform）。</summary>
    private float FeetY()
    {
        if (_bodyCol == null) _bodyCol = GetComponent<Collider2D>();
        return _bodyCol != null ? _bodyCol.bounds.min.y : transform.position.y;
    }

    /// <summary>
    /// 把主角的碰撞体换成**零摩擦**材质。
    ///
    /// 为什么必须这么做（2026-10-23 用户报「往右跳一直按 D 就卡在平台边缘」）：
    ///   Unity 的 Collider2D 默认摩擦是 0.4。角色跳到平台侧面、水平顶着 D 键时，
    ///   摩擦力会抵住重力，角色就"挂"在平台的侧壁上不往下掉，看起来像卡死。
    ///   2D 平台游戏的角色移动本来全部由代码写 velocity（松手立刻停），不需要任何摩擦，
    ///   所以把摩擦设为 0 是标准做法 —— 贴墙时垂直方向只受重力，自然滑下去。
    ///
    /// 注意：物理材质是两方混合的，只要主角这边是 0，和任何地面混合结果都是 0，
    /// 不用去改 Tilemap 的材质。
    /// </summary>
    private void EnsureFrictionlessColliders()
    {
        Collider2D[] cols = GetComponents<Collider2D>();
        if (cols == null || cols.Length == 0) return;

        for (int i = 0; i < cols.Length; i++)
        {
            Collider2D c = cols[i];
            if (c == null || c.isTrigger) continue;
            if (c.sharedMaterial != null && c.sharedMaterial.friction <= 0.001f) continue;

            if (_noFrictionMat == null)
            {
                _noFrictionMat = new PhysicsMaterial2D("PlayerNoFriction");
                _noFrictionMat.friction = 0f;
                _noFrictionMat.bounciness = 0f;
            }
            c.sharedMaterial = _noFrictionMat;
        }
    }

    void Update()
    {
        // ============================================================
        // 1. 输入采样（旧 Input Manager）
        // ============================================================
        bool right = Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow);
        bool left  = Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow);

        // 左右同时按住时的仲裁：取「最后按下」的那一侧（格斗/横版动作的通行做法）。
        // 旧写法是 (right?1:0)-(left?1:0)，两边都按住就变成 0 → 角色定住；
        // 而转向时人几乎不可能做到「先松手再按另一侧」，中间必然出现同时按住的几帧，
        // 于是每次换向都会卡一下。改成"后按的赢"之后，第二根手指按下的一瞬间就完成转向。
        if (Input.GetKeyDown(KeyCode.D) || Input.GetKeyDown(KeyCode.RightArrow)) _lastPressDir = 1;
        if (Input.GetKeyDown(KeyCode.A) || Input.GetKeyDown(KeyCode.LeftArrow))  _lastPressDir = -1;

        if (right && left)
            _moveInput = _lastPressDir != 0 ? _lastPressDir : (_lastDir >= 0 ? 1 : -1);
        else
            _moveInput = (right ? 1f : 0f) - (left ? 1f : 0f);

        // 调试钩子：非 0 时强制覆盖左右输入（自动化手感测试用，正常游戏保持 0）
        if (Mathf.Abs(debugMoveInput) > 0.01f) _moveInput = Mathf.Sign(debugMoveInput);

        _runHeld = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

        // Strike 蓄力/出招期间锁输入：移动、转向、跳跃全部吞掉（第19帧后摇阶段解锁）。
        // _moveInput 归零后：FixedUpdate 不再写水平速度、IsMove/IsWalk 保持 false，
        // 现有 AnyState 移动打断转换自然不会触发——解锁后输入放行，打断即刻生效
        bool strikeLock = _strikePhase != StrikePhase.None && _strikePhase != StrikePhase.Recovery;
        // 闪避同款输入锁：WaitEntry（等转换）与 Active（解锁帧之前）期间吞掉移动/跳跃；
        // 普通闪避到达解锁帧后转 Recovery → 放行输入，Animator 移动打断转换自然接管
        bool dodgeLock = _dodgePhase == DodgePhase.WaitEntry || _dodgePhase == DodgePhase.Active;
        // 受击硬直 / 死亡锁：同样吞掉移动输入（击退速度由 FixedUpdate 的 hurtKnockback 分支衰减）
        bool hurtLock = hurtLockTimer > 0f;
        // 倒地锁：只要人还躺着，就不接受任何左右输入（哪怕 hurtLockTimer 已经被起身流程提前清掉）
        if (strikeLock || dodgeLock || externalActionLock || deadLock || hurtLock || knockdownLock) _moveInput = 0f;

        // 敌方攻击命中倒计时（完美闪避判定用；负值表示无威胁）
        if (_incomingAttackEta >= 0f) _incomingAttackEta -= Time.deltaTime;

        // 受击硬直倒计时（PlayerStatusSim 写入；硬直本身由 Hit_* 状态保证，这里只负责吞输入）
        if (hurtLockTimer > 0f) hurtLockTimer -= Time.deltaTime;

        // ============================================================
        // 2. 地面检测 + 土狼时间
        // ============================================================
        _isGrounded = CheckGrounded();
        if (_isGrounded)
        {
            bool justLanded = !_wasGrounded;   // 这一帧刚落地
            _coyoteTimer = coyoteTime;   // 在地面：窗口持续刷新
            _jumpConsumed = false;        // 落地：允许下一次地面跳
            _airJumpCount = 0;            // 落地：重置空中跳跃次数
            _wasGrounded = true;

            // 落地瞬间清掉残留 TriggerJump：避免 AnyState 转换条件成立时重播跳跃动画
            // （二段跳/蓄力跳都可能让 TriggerJump 残留未消费，落地后条件再次满足会误触发动画）
            if (justLanded)
            {
                _anim.ResetTrigger(TriggerJumpHash);
                _anim.SetBool(IsJumpHash, false);
            }
        }
        else
        {
            _wasGrounded = false;
            _coyoteTimer -= Time.deltaTime; // 离地：窗口倒计时
        }

        // ============================================================
        // 3. 跳跃输入分发：
        //    3a. 地面+土狼窗口内 → 蓄力跳（按住计时，松手起跳）
        //    3b. 空中+剩余次数 → 二段跳（瞬发，固定力）
        //    3c. D 档：正在播空中斩时按二段跳 → jump cancel（先收招再跳）
        // ============================================================
        bool commonJumpOk = !strikeLock && !dodgeLock && !deadLock && !hurtLock && !knockdownLock;
        bool jumpPressed = Input.GetKeyDown(KeyCode.Space) && !_isCharging;
        bool airAttackBusyForJump = !_isGrounded && _lightAttack != null && _lightAttack.IsAttacking;

        if (commonJumpOk && jumpPressed && airAttackBusyForJump && allowAirJumpCancel
            && _airJumpCount < maxAirJumps)
        {
            // 顺序不能反：EndCombo 会释放 externalActionLock 并清掉攻击 Trigger，
            // 然后 DoAirJump 才发 TriggerJump，否则会留下一个挂着的外部动作锁。
            _lightAttack.CancelForAirJump();
            DoAirJump();
        }
        else if (commonJumpOk && !externalActionLock && jumpPressed)
        {
            if (_coyoteTimer > 0f && !_jumpConsumed)
            {
                // 地面跳：开始蓄力，等松手起跳
                _isCharging = true;
                _jumpChargeTimer = 0f;
            }
            else if (!_isGrounded && _airJumpCount < maxAirJumps)
            {
                // 空中二段跳：瞬发，不蓄力
                DoAirJump();
            }
        }

        // 3.2 蓄力计时
        if (_isCharging)
            _jumpChargeTimer += Time.deltaTime;

        // 3.3 松开：地面蓄力跳触发
        if (Input.GetKeyUp(KeyCode.Space) && _isCharging)
        {
            DoChargedJump();
            _isCharging = false;
        }

        // ============================================================
        // 3.5 攻击输入：L=Strike 蓄力攻击（仅地面起手，空中禁用同前）。
        //     完整状态机见 UpdateStrike()（Update 末尾统一处理——
        //     Hold 定住动画必须覆盖第6节地面分支每帧的 speed=1）
        // ============================================================

        // ============================================================
        // 5. Animator 同步（统一一处，按物理状态推导）
        // ============================================================
        bool moving = Mathf.Abs(_moveInput) > 0.01f;
        _anim.SetBool(IsMoveHash, moving);
        _anim.SetBool(IsRunHash, moving && _runHeld);   // 有方向输入且按住 Shift → 奔跑
        _anim.SetBool(IsJumpHash, !_isGrounded);

        // —— 兼容现有 22 状态机（Dir 驱动左右动画、IsWalk 驱动待机/走动切换）——
        if (moving)
        {
            _lastDir = _moveInput > 0f ? 1 : -1;
            _anim.SetInteger(DirHash, _lastDir);
            _anim.SetBool(IsWalkHash, true);
        }
        else
        {
            _anim.SetBool(IsWalkHash, false);
        }

        // ============================================================
        // 6. 空中姿态：上升段播跳跃并冻结在顶点；下降段切「下落」循环
        //    S 档：空中轻攻击期间这段逻辑必须让位 —— PlayAir() 会把 Light1 状态直接踩掉，
        //    顶点 speed=0 会把攻击动画定格；而 LightAttackCombo 一发现状态被换走就 EndCombo()。
        //    攻击结束后主动恢复一次空中姿态，否则角色会挂在攻击末帧直到落地。
        // ============================================================
        bool airAttackBusy = _lightAttack != null && _lightAttack.IsAttacking;
        if (!_isGrounded && airAttackBusy)
        {
            _anim.speed = 1f;        // 解冻（顶点冻结会让攻击动画定住）
            _airAnimState = null;    // 让攻击结束后重新 PlayAir 一次
            _airAttackWasBusy = true;
        }
        else if (!_isGrounded)
        {
            if (_airAttackWasBusy)
            {
                _airAttackWasBusy = false;
                // 攻击期间第 6 节整段让位，_airFallingTime / _fallAnimUsed 一帧都没更新。
                // 收招时可能已从上升变成快速下落（实测 vy≈-20），这里按当前速度重判并补齐锁存，
                // 免得开了 useFallAnimation 的场景切回过时的上升姿态。
                // useFallAnimation=false 时行为不变：仍是 Jump_* 定格在 airPoseFreezeAt（本项目当前配置）。
                string sideRec = _airDir >= 0 ? "Right" : "Left";
                bool fallingNow = useFallAnimation
                                  && (_fallAnimUsed || (_rb != null && _rb.velocity.y < fallAnimVelocity));
                if (fallingNow) _fallAnimUsed = true;
                string recState = (fallingNow ? "Fall_" : "Jump_") + sideRec;
                PlayAir(recState, fallingNow ? 0f : airPoseFreezeAt);
                _airAnimState = recState;
                _airFallingTime = 0f;
            }
            // 下落判定：竖直速度持续向下超过阈值，且已经持续一小段时间
            // （fallAnimDelay 用来躲开「跳跃顶点速度接近 0」和「落地前一瞬」的抖动切换）
            bool descending = _rb.velocity.y < fallAnimVelocity;
            _airFallingTime = descending ? _airFallingTime + Time.deltaTime : 0f;

            // 锁存：一旦真的开始下落，本次滞空就一直用下落姿态，不再回退到跳跃帧。
            // 竖直速度在阈值附近来回摆时（顶点附近、贴墙缓降、斜坡边缘），
            // 原先 falling 会逐帧翻转，角色在「跳跃帧 ↔ 下落帧」之间反复横跳，看起来就是"闪现"。
            // 二段跳会显式清掉这个锁（见 DoAirJump），所以不影响正常的再起跳。
            if (_airFallingTime >= fallAnimDelay) _fallAnimUsed = true;
            bool falling = _fallAnimUsed && useFallAnimation;

            int want = moving ? (_moveInput > 0f ? 1 : -1) : 0;

            // 空中换向：直接切到对应方向的动画（不能用 trigger——
            // trigger 会让转换在下一帧才发生，而冻结检查同帧就把 speed 冻成 0，转换永远不执行）
            // 换向时**保留播放进度**：循环不能从头重播，否则每按一次方向键姿势就闪一下。
            if (want != 0 && want != _airDir)
            {
                _airDir = want;
                _lastDir = want;
                _anim.SetInteger(DirHash, want);
                string turned = (falling ? "Fall_" : "Jump_") + (want > 0 ? "Right" : "Left");
                PlayAir(turned, falling ? CurrentAirPhase() : airPoseFreezeAt);
                _airAnimState = turned;
            }

            string side = _airDir >= 0 ? "Right" : "Left";

            if (falling)
            {
                // 下落段：Fall 循环（10 帧 @15fps），从头播，速度还原（可能被上一段冻成 0）
                string fallState = "Fall_" + side;
                if (_airAnimState != fallState)
                {
                    PlayAir(fallState, 0f);
                    _airAnimState = fallState;
                }
                else
                {
                    _anim.speed = 1f;
                }
            }
            else
            {
                // 上升/顶点：若刚从 Fall 切回来（二段跳 / 运行时关了下落动画），直接回到跳跃的冻结帧；
                // 否则交给 Animator 自己播 TriggerJump 触发的跳跃动画
                if (_airAnimState != null && _airAnimState.StartsWith("Fall_"))
                {
                    PlayAir("Jump_" + side, airPoseFreezeAt);
                    _airAnimState = "Jump_" + side;
                }

                var st = _anim.GetCurrentAnimatorStateInfo(0);
                string wantJump = "Jump_" + side;
                if (st.IsName(wantJump) && st.normalizedTime >= airPoseFreezeAt)
                    _anim.speed = 0f;   // 末帧冻结：保持滞空姿态
            }
        }
        else
        {
            _airAttackWasBusy = false;
            _anim.speed = 1f;   // 落地恢复动画播放
            _airFallingTime = 0f;
            _fallAnimUsed = false;  // 落地：下次离地重新判定
            _airAnimState = null;   // 下次离地重新判定

            // 落地必须把 Dir 补成有效值：Fall/Jump 的落地出边都带 Dir 条件，
            // 若 Dir 停在 0（原地起跳/原地落下，从未按过方向键）转换就永远不触发，
            // 表现是「落地后一直悬在 Fall 循环里出不来」。
            if (_anim.GetInteger(DirHash) == 0) _anim.SetInteger(DirHash, _lastDir);

            _airDir = moving ? (_moveInput > 0f ? 1 : -1) : _airDir;
        }

        // ============================================================
        // 7. Strike 蓄力攻击状态机（放最后：Hold 定住要覆盖第6节的 speed=1）
        // ============================================================
        UpdateStrike();

        // ============================================================
        // 8. 闪避状态机（放 Strike 之后：读的是同一帧采样，先后无冲突）
        // ============================================================
        UpdateDodge();
    }

    void FixedUpdate()
    {
        // ============================================================
        // 物理写入全部在 FixedUpdate（与物理步进同步，手感稳定）
        // ============================================================

        // 闪避期间用逐帧位移表覆盖水平速度（原地表 + 代码位移）；
        // 否则正常移动：按住 Shift → 奔跑速度，否则走路速度
        if (deadLock)
        {
            // 死亡：只保留重力，不响应任何水平输入
            _rb.velocity = new Vector2(0f, _rb.velocity.y);
        }
        else if (knockdownLock)
        {
            // 倒地：任何来源的水平位移（输入 / 闪避位移 / 残留击退）都只能按摩擦衰减到 0。
            // 之前只看 hurtLockTimer —— 一旦起身流程提前清掉计时器，或者闪避位移覆盖还在生效，
            // 躺着的人就会跟着方向键滑走，看起来像"尸体在平移"。
            float vx = Mathf.MoveTowards(_rb.velocity.x, 0f, knockdownFriction * Time.fixedDeltaTime);
            _rb.velocity = new Vector2(vx, _rb.velocity.y);
        }
        else if (_dodgeMoveOverride)
        {
            // 乘时间补偿：慢放里位移速度跟着放大，位移距离不变、但按真实时间走完
            _rb.velocity = new Vector2(_dodgeVelocityX, _rb.velocity.y);
        }
        else if (hurtKnockback)
        {
            // 受击击退：不写 _moveInput，用阻尼让击退速度自然衰减
            Vector2 v = _rb.velocity;
            v.x *= 0.90f;
            if (Mathf.Abs(v.x) < 0.6f)
            {
                hurtKnockback = false;      // 衰减完毕 → 交还正常移动
                v.x = 0f;
            }
            _rb.velocity = v;
        }
        else if (movementOverride)
        {
            // 外部动作接管（轻攻击判定段前冲）：优先进攻位移，其余情况走正常移动
            _rb.velocity = new Vector2(overrideVelocityX, _rb.velocity.y);
        }
        else if (airAttackKeepMomentum && airAttackDriftActive)
        {
            // D 档：空中攻击期间 _moveInput 被 externalActionLock 清零，正常移动分支会把
            // 起跳带来的水平速度一帧抹平（人像撞墙一样急停）。这里改成缓慢衰减，
            // 让「跳过去 → 空中斩 → 继续飘向目标」这条空战路径成立。
            float vx = airAttackDriftFriction <= 0f
                ? _rb.velocity.x
                : Mathf.MoveTowards(_rb.velocity.x, 0f, airAttackDriftFriction * Time.fixedDeltaTime);
            _rb.velocity = new Vector2(vx, _rb.velocity.y);
        }
        else
        {
            // 耐力：力竭/过低时不能再冲刺 → 目标速度降为走路；降级时平滑过渡，避免速度突变
            bool wantRun = _runHeld && (_stamina == null || _stamina.CanSprint);
            float targetSpeed = wantRun ? runSpeed : moveSpeed;
            // 闪避成功奖励：普通蓝 / 完美金各有自己的倍率（unscaledTime 计时，不受任何时停影响）
            if (Time.unscaledTime < _dodgeSpeedBoostUntil)
                targetSpeed *= _dodgeSpeedBoostMul;
            if (!wantRun && _curMoveSpeed > targetSpeed)
                _curMoveSpeed = Mathf.MoveTowards(_curMoveSpeed, targetSpeed, 45f * Time.fixedDeltaTime);
            else
                _curMoveSpeed = targetSpeed;

            _rb.velocity = new Vector2(_moveInput * _curMoveSpeed, _rb.velocity.y);

            // 冲刺持续消耗（只有真的在跑才扣）
            if (_stamina != null && wantRun && Mathf.Abs(_moveInput) > 0.01f)
                _stamina.Drain(_stamina.sprintCostPerSecond * Time.fixedDeltaTime);
        }

        // 非对称重力：上升正常，下落放大
        if (_rb.velocity.y > 0.01f)
        {
            _rb.gravityScale = upGravityScale;
        }
        else
        {
            _rb.gravityScale = upGravityScale * fallGravityMultiplier;
        }

        if (_ledgeAssistCd > 0f) _ledgeAssistCd -= Time.fixedDeltaTime;

        // 跳跃穿台沿：必须在边缘助推 / 贴墙缓降之前判定。
        // 实测贴墙上升时 vx 会被物理整帧吃掉（x 卡在 20.58 十来帧），
        // 旧逻辑只能靠 ledgeAssist 补一记 vy 硬托上去，看起来就是「卡一下」。
        // 临时忽略 Player×Ground 后水平速度全程保持，窗口结束即恢复碰撞。
        if (_jumpPass != null)
            _jumpPass.Tick(_moveInput, _isGrounded, FeetY(), _rb);
        bool tilePassing = _jumpPass != null && _jumpPass.IsPassing;

        // 边缘助推保留：穿透只解决水平阻挡，垂直高度确实差一点时仍由它补一把。
        // 贴墙缓降必须跳过：它在 vy≈0 时会把角色按成 -2.5，正好打断穿透窗口的「再升一点就过顶」。
        ApplyLedgeAssist();
        if (!tilePassing) ApplyWallSlideAssist();
    }

    /// <summary>
    /// 边缘助推（Ledge Assist）：贴着平台侧壁往上跳、脚底离平台顶面只差一点点时，
    /// 补一记「刚好够翻上去」的上升速度。
    ///
    /// 为什么需要它（2026-11-06 用户反馈「跳跃的时候容易卡碰墙的边缘，手感不好」）：
    ///   实测在 2 格高（2.0u）的台阶前起跳 ——
    ///     · 满蓄力 v=11（跳高 3.4u）→ 脚底升到台面上方，vx 恢复，正常上台；
    ///     · 蓄力稍少 v≈8（跳高 2.05u）→ 脚底最高只到台面下方 0.1~0.5u。
    ///   贴墙上升的整个过程里水平速度被墙面完全吃掉（vx 恒为 0，每帧写入都被物理挡住），
    ///   于是角色「蹭」着墙升到顶点，再原路滑回地面 —— 画面上就是挂在台沿旁边上不去。
    ///
    /// 做法（业界通行的 ledge assist / corner boost）：
    ///   只在「正在上升 + 上升速度已经快不够 + 前方有墙 + 墙顶在脚底上方 maxGap 以内」时，
    ///   把垂直速度补到刚好越过墙顶再留一点余量。补的高度不超过 maxGap，所以不会变成自动爬墙；
    ///   再叠加 cooldown 限制触发频率，防止连续帧反复补。
    /// </summary>
    private void ApplyLedgeAssist()
    {
        if (!ledgeAssist || _rb == null || _isGrounded) return;
        if (_ledgeAssistCd > 0f) return;
        if (_ledgeAssistUsed) return;                          // 一次起跳只托一把，避免叠加把角色顶飞
        if (Mathf.Abs(_moveInput) < 0.1f) return;              // 没按方向键：自己悬着，不干预
        if (groundMask.value == 0) return;

        float vy = _rb.velocity.y;
        if (vy <= 0.05f) return;                               // 只救「还在往上走」的人
        if (vy > ledgeAssistMaxVy) return;                     // 上升还很有力，够得着，别动它

        int dir = _moveInput > 0f ? 1 : -1;

        // 1) 前方 0.55 内必须有墙（贴墙才算数）
        //    注意射线起点必须贴着**脚底**，不能用身体中心：
        //    上升到「脚底快够到台面」时，身体中心早就高过墙顶了，
        //    从中心往右打会直接射空，整条助推逻辑永远不触发。
        float feet = FeetY();
        Vector2 origin = new Vector2(transform.position.x, feet + 0.15f);
        RaycastHit2D wall = Physics2D.Raycast(origin, new Vector2(dir, 0f), 0.55f, groundMask);
        if (wall.collider == null) return;

        // 2) 找这一侧地形的顶面：从墙面前方一点、脚底上方 2.2u 处往下打
        Vector2 probe = new Vector2(wall.point.x + dir * 0.06f, feet + 2.2f);
        RaycastHit2D top = Physics2D.Raycast(probe, Vector2.down, 2.6f, groundMask);
        if (top.collider == null) return;

        float gap = top.point.y - feet;                        // 脚底还需要升多少才越过
        if (gap <= 0.02f) return;                              // 已经过顶：交给正常水平推进
        if (gap > ledgeAssistMaxGap) return;                   // 差太远 = 这堵墙本来就跳不上去，不帮

        // 3) 补到刚好越过 + 余量（按当前重力反解所需初速）
        float g = Mathf.Abs(Physics2D.gravity.y) * Mathf.Abs(_rb.gravityScale);
        if (g < 0.01f) return;
        float need = Mathf.Sqrt(2f * g * (gap + ledgeAssistMargin));
        if (need <= vy) return;                                // 现有速度已经够，不重复施加

        _rb.velocity = new Vector2(_rb.velocity.x, need);
        _ledgeAssistCd = ledgeAssistCooldown;
        _ledgeAssistUsed = true;
    }

    /// <summary>
    /// 贴墙缓降：空中贴着平台侧壁、水平一直按着方向键、垂直又几乎静止时，轻轻往下推。
    ///
    /// 配合「碰撞体零摩擦」一起用（见 EnsureFrictionlessColliders）。
    /// 零摩擦解决的是"摩擦力把角色挂在墙上"；这一条覆盖剩下的一种情况——
    /// 胶囊体的圆弧正好骑在 tile 的角上，几何上被卡住、物理上没有摩擦也不会滑。
    /// 用户 2026-10-23 原话：「往右跳一直按 D 就卡住了，这种情况一般直接掉下去会比较好」。
    ///
    /// 只在「几乎悬停」时介入：明显上升（正在跳跃）或明显下落时都不管，不影响正常手感。
    /// </summary>
    private void ApplyWallSlideAssist()
    {
        if (_rb == null || _isGrounded) return;
        if (Mathf.Abs(_moveInput) < 0.1f) return;              // 没按方向键：那是自己悬着，不干预
        // 上升中一律不干预。旧写法用 Abs(vy) <= 1.5 判「几乎悬停」，把「上升末段」也算进去了：
        // 角色明明已经跳到台沿高度、只差一点就能过，却在 vy 掉到 1.5 以下的那一帧被硬按下 -2.5，
        // 于是看着就像「挂在边缘卡一下然后掉下去」。这是 2026-11-06 用户反馈「跳跃卡碰墙边缘」的成因之一。
        if (_rb.velocity.y > 0.05f) return;
        if (_rb.velocity.y < -1.5f) return;                    // 已经明显在下落，不用帮忙

        int dir = _moveInput > 0f ? 1 : -1;
        Vector2 origin = (Vector2)transform.position + new Vector2(0f, 0.1f);
        float reach = 0.55f;
        if (groundMask.value != 0)
        {
            RaycastHit2D hit = Physics2D.Raycast(origin, new Vector2(dir, 0f), reach, groundMask);
            if (hit.collider == null) return;                  // 前面没墙，是普通悬空，别管
        }
        else return;

        // 贴墙 + 几乎悬停 → 给一个温和的向下速度，让它顺着墙面滑下去
        _rb.velocity = new Vector2(_rb.velocity.x, wallSlideSpeed);
    }

    // ================================================================
    // 空中动画的统一切换口：**保留/指定播放进度**地硬切状态。
    // 用 Play 而不是 CrossFade：精灵动画做不了交叉淡入，混合期间只会两帧互相抢，
    // 视觉上就是"闪一下"；而 Play 是立即生效、没有过渡。
    // ================================================================
    private void PlayAir(string state, float phase)
    {
        _anim.speed = 1f;
        _anim.Play(state, 0, Mathf.Repeat(phase, 1f));
    }

    /// <summary>当前空中动画的播放进度（0~1）；不在 Fall 循环里时返回 0。</summary>
    private float CurrentAirPhase()
    {
        var st = _anim.GetCurrentAnimatorStateInfo(0);
        if (st.IsName("Fall_Right") || st.IsName("Fall_Left"))
            return st.normalizedTime % 1f;
        return 0f;
    }

    // ================================================================
    // 蓄力跳跃：按蓄力时长线性插值跳跃力（minJumpForce → maxJumpForce）
    // 松手时刻即起跳时刻，计时天然精确，无需判上升期
    // ================================================================
    private void DoChargedJump()
    {
        _jumpConsumed = true;        // 锁地面跳
        _coyoteTimer = 0f;           // 关掉土狼窗口
        _airFallingTime = 0f;        // 新的一次滞空：重新判定下落
        _fallAnimUsed = false;
        _ledgeAssistUsed = false;    // 新的一次起跳：允许边缘助推

        // 蓄力比例 [0,1]，超过 chargeTimeToMax 后封顶
        float t = Mathf.Clamp01(_jumpChargeTimer / chargeTimeToMax);
        float force = Mathf.Lerp(minJumpForce, maxJumpForce, t);

        // 起跳：只重置 y 速度、保留 x（空中变向跳跃不被打断）
        _rb.velocity = new Vector2(_rb.velocity.x, force);
        _rb.gravityScale = upGravityScale;

        // 动画：IsJump=true + 兼容 TriggerJump（现有 Jump_Right/Left 状态由此触发）
        int dir = _moveInput > 0f ? 1 : (_moveInput < 0f ? -1 : (_airDir != 0 ? _airDir : 1));
        _airDir = dir;
        _anim.SetBool(IsJumpHash, true);
        _anim.SetInteger(DirHash, dir);
        _anim.SetTrigger(TriggerJumpHash);
    }

    // ================================================================
    // 空中二段跳：瞬发，固定力 airJumpForce，不蓄力
    // ================================================================
    private void DoAirJump()
    {
        _airJumpCount++;             // 用掉一次空中跳
        _airFallingTime = 0f;        // 二段跳：重新开始算下落（并解除下落锁，回到跳跃姿态）
        _fallAnimUsed = false;
        _ledgeAssistUsed = false;    // 二段跳是一次新的上升机会：允许再托一把

        // 起跳：重置 y 速度为二段跳力，保留 x
        _rb.velocity = new Vector2(_rb.velocity.x, airJumpForce);
        _rb.gravityScale = upGravityScale;   // 强制回到上升重力（无论之前在上升还是下落）

        // 动画：直接硬切到对应方向的跳跃帧从头播，**不再发 TriggerJump**。
        // 二段跳时角色本来就停在 Jump_*（本项目 useFallAnimation=false，空中定格在跳跃帧），
        // AnyState→Jump_* 的 canTransitionToSelf=0 会让 SetTrigger 永远不被消费；
        // 那一发残留 Trigger 等 AirSlash 一起手就从 AnyState 把状态抢回 Jump_*，
        // 连段脚本一见状态被换走立刻 EndCombo —— 表现就是「二段跳后按 J 没反应」。
        // 2026-11-13 逐帧实测：AirSlash 播到 f06 后 f07 突然回到 Jump_Right(norm=0.053)。
        // 用 PlayAir 硬切既重播了二段跳姿态，又不留 Trigger 残留。
        int dir = _moveInput > 0f ? 1 : (_moveInput < 0f ? -1 : (_airDir != 0 ? _airDir : 1));
        _airDir = dir;
        _anim.SetBool(IsJumpHash, true);
        _anim.SetInteger(DirHash, dir);
        _anim.ResetTrigger(TriggerJumpHash);
        string jumpState = "Jump_" + (dir > 0 ? "Right" : "Left");
        PlayAir(jumpState, 0f);
        _airAnimState = jumpState;
        // jump-cancel 刚收招，别让第 6 节的「攻击结束恢复姿态」再覆盖一次刚重播的跳跃帧
        _airAttackWasBusy = false;

        // D 档：新的一段跳跃归还空中起手次数，才能打出「空中斩 → 二段跳 → 再斩」
        if (_lightAttack != null) _lightAttack.OnAirJump();
    }

    // ================================================================
    // Strike 蓄力攻击状态机（27帧 @15fps，L 键仅地面起手）：
    //   按下L → WaitEntry（等 AnyState 真正切进 Strike 状态）
    //   Windup 起手段 1-12帧：期间松手（点按也算）→ 直接跳第15帧攻击帧放招
    //                        播到第12帧仍按住 → 定住进 Hold
    //   Hold   定住蓄力：动画 speed=0 冻在第12帧蓄力姿势
    //                    ├ 蓄满3秒 → 恢复播放，从定住帧继续播剩余动作
    //                    └ 中途松手 → 跳第15帧释放攻击
    //   Attack 出招段 15-19帧：锁定（移动/跳跃不可打断）
    //   Recovery 后摇 第19帧起：输入解锁，移动/跳跃经现有 AnyState 转换打断后摇；
    //            什么都不做则播完由 OnStrikeEnd（末帧动画事件）复位
    // 输入锁的实现：Update 第1节按 phase 把 _moveInput 归零、跳过跳跃采样，
    //   解锁后 IsMove/TriggerJump 自然放行 → 不需要在 Animator 加任何新参数/转换
    // ================================================================
    private void UpdateStrike()
    {
        bool inStrikeState = false;
        bool strikeKeyUp = Input.GetKeyUp(KeyCode.L);

        if (_strikePhase != StrikePhase.None)
        {
            var st = _anim.GetCurrentAnimatorStateInfo(0);
            inStrikeState = st.shortNameHash == StrikeRightStateHash || st.shortNameHash == StrikeLeftStateHash;
            if (inStrikeState)
                _strikeStateHash = st.shortNameHash;
            else if (_strikePhase != StrikePhase.WaitEntry)
            {
                // 已离开 strike 状态（后摇被打断 / 播完切走）→ 复位
                EndStrike();
                return;
            }
        }

        switch (_strikePhase)
        {
            case StrikePhase.None:
                if (Input.GetKeyDown(KeyCode.L) && _isGrounded && _dodgePhase == DodgePhase.None
                    && !deadLock && hurtLockTimer <= 0f)
                {
                    // 蓄力斩耐力消耗 30（策划 §4.2）：起手即扣，蓄力中取消不退
                    if (_stamina != null && !_stamina.TrySpend(30f)) break;
                    // 起手瞬间必须压掉 IsMove/IsWalk：移动打断 AnyState 优先级更高，
                    // 同一次状态机更新里 IsMove=true 会抢先吃掉本次攻击触发
                    _moveInput = 0f;
                    _anim.SetBool(IsMoveHash, false);
                    _anim.SetBool(IsRunHash, false);
                    _anim.SetBool(IsWalkHash, false);
                    _isCharging = false;              // 正在蓄力跳则取消，避免松手时意外起跳
                    FireAction(TriggerStrikeHash);
                    CombatFeedback.Whoosh(transform.position + new Vector3(_lastDir * 0.8f, 0.2f, 0f));
                    _strikeChargeElapsed = 0f;     // 蓄力计时从按下这一刻起算
                    _strikeReleaseHeavy = false;
                    _strikeHitTargets.Clear();
                    _strikePhase = StrikePhase.WaitEntry;
                    _strikeWaitTimer = 0f;
                }
                break;

            case StrikePhase.WaitEntry:               // 等待转换进入 Strike（瞬时转换，通常1帧即达）
                _strikeWaitTimer += Time.deltaTime;
                if (inStrikeState)
                {
                    if (strikeKeyUp)                  // 极速点按：还没进起手段就松手了 → 直接放招
                    {
                        JumpToStrikeFrame();
                        _strikePhase = StrikePhase.Attack;
                    }
                    else
                        _strikePhase = StrikePhase.Windup;
                }
                else if (_strikeWaitTimer > 0.25f)    // 防呆：转换迟迟未发生，避免永久锁输入
                    EndStrike();
                break;

            case StrikePhase.Windup:                  // 起手段 1-12 帧
                _strikeChargeElapsed += Time.deltaTime;   // 起手段也算蓄力（12 帧 ≈ 0.73s）
                if (strikeKeyUp)                      // 第12帧前松手 → 轻放招
                {
                    JumpToStrikeFrame();
                    _strikePhase = StrikePhase.Attack;
                }
                else if (GetCurrentStrikeFrame() >= StrikeChargeFrame - 1f)
                {
                    _anim.speed = 0f;                 // 第12帧起定住蓄力
                    _strikeHoldTimer = 0f;
                    _strikePhase = StrikePhase.Hold;
                }
                break;

            case StrikePhase.Hold:                    // 定住蓄力（第6节地面分支每帧 speed=1，这里每帧压回0）
                _anim.speed = 0f;
                _strikeHoldTimer += Time.deltaTime;
                _strikeChargeElapsed += Time.deltaTime;
                if (strikeKeyUp)                      // 蓄力中途松手 → 释放攻击
                {
                    _anim.speed = 1f;
                    JumpToStrikeFrame();
                    _strikePhase = StrikePhase.Attack;
                }
                else if (_strikeHoldTimer >= StrikeHoldMax)
                {
                    _anim.speed = 1f;                 // 蓄满：从定住的第12帧继续播放剩余动作
                    _strikePhase = StrikePhase.Attack;
                }
                break;

            case StrikePhase.Attack:                  // 出招段：锁定到第19帧
                // 释放那一刻的蓄力时长决定这一下是不是重击（之后 charge 不再累加，值就固定了）
                if (_strikeHitTargets.Count == 0)
                    _strikeReleaseHeavy = _strikeChargeElapsed >= strikeHeavyCharge;
                TryStrikeHit();
                if (GetCurrentStrikeFrame() >= StrikeFreeAfter - 1f)
                    _strikePhase = StrikePhase.Recovery;   // 第19帧起解锁输入，可打断后摇
                break;

            case StrikePhase.Recovery:                // 后摇：输入已解锁；播完/被打断由上方离开检测复位
                break;
        }
    }

    // 当前 Strike 播到第几帧（normTime×总帧数；第F帧显示区间为 [F-1, F)）
    private float GetCurrentStrikeFrame()
    {
        return _anim.GetCurrentAnimatorStateInfo(0).normalizedTime * StrikeTotalFrames;
    }

    // 直接跳到第15帧攻击帧（normalizedTime = (15-1)/27）
    private void JumpToStrikeFrame()
    {
        _anim.Play(_strikeStateHash, 0, (StrikeReleaseFrame - 1f) / StrikeTotalFrames);
    }

    // 退出 Strike：复位状态机 + 保险恢复动画速度（任何退出路径都必须恢复，否则永久定格）
    private void EndStrike()
    {
        _strikePhase = StrikePhase.None;
        _anim.speed = 1f;
        _anim.ResetTrigger(TriggerStrikeHash);        // 清残留触发（防转换失败后延迟误触发）
    }

    /// <summary>
    /// 击倒锁总开关（PlayerStatusSim 在击倒/起身时调用）。
    /// 置 true 时顺手掐掉所有还能推动身体的状态：闪避位移覆盖、外部动作位移、残留击退、蓄力。
    /// 只要漏掉任何一条旁路，"人已经躺下了还在滑"就会从那个口子漏出来。
    /// </summary>
    public void SetKnockdownLock(bool on)
    {
        knockdownLock = on;
        if (!on) return;

        EndDodge();            // 闪避位移覆盖：不清就会按 _dodgeVelocityX 继续推
        EndStrike();           // 蓄力/出招：不清会在躺着的姿势上继续播 Strike
        movementOverride = false;
        hurtKnockback = false;
        _dodgeVelocityX = 0f;
        _isCharging = false;
    }

    // ================================================================
    // Strike 命中结算
    //   判定窗口：第 strikeHitFrame 帧起 ~ 第 19 帧（解锁帧）之前，每帧扫一次；
    //   同一次出招对同一个碰撞体只结算一次（_strikeHitTargets）。
    //   重击判据：松手那一刻 strikeChargeElapsed ≥ strikeHeavyCharge（默认 2s）
    //   → info.heavy = true → 敌人播更长的受击硬直 + 吃更大击退（PenguinNPCAI.EnterHurt）。
    // ================================================================
    private void TryStrikeHit()
    {
        float f = GetCurrentStrikeFrame();
        if (f < strikeHitFrame - 1f || f >= StrikeFreeAfter) return;

        int dir = _lastDir >= 0 ? 1 : -1;
        Vector2 center = (Vector2)transform.position +
                         new Vector2(strikeHitboxCenter.x * dir, strikeHitboxCenter.y);

        // 蓄力重击同样能打箭：普通时机弹飞，完美时机弹反（完美率比轻攻击高一档）
        ArrowParry.TryHitBox(center, strikeHitboxSize, ArrowHitKind.Heavy, dir, transform);

        Collider2D[] cols = Physics2D.OverlapBoxAll(center, strikeHitboxSize, 0f, strikeEnemyMask);

        bool hitAny = false;
        foreach (var col in cols)
        {
            if (col == null) continue;
            if (col.transform == transform || col.transform.IsChildOf(transform)) continue;
            if (_strikeHitTargets.Contains(col)) continue;

            var target = col.GetComponentInParent<IDamageable>();
            if (target == null || target.IsDead) continue;

            _strikeHitTargets.Add(col);

            bool heavy = _strikeReleaseHeavy;
            DamageInfo info = new DamageInfo();
            info.damage = strikeDamage * (heavy ? strikeHeavyDamageMul : 1f);
            info.knockback = new Vector2(dir * strikeKnockback * (heavy ? strikeHeavyKnockbackMul : 1f), 0f);
            info.knockdown = false;
            info.heavy = heavy;
            info.hitstop = strikeHitstop;
            info.poiseDamage = heavy ? 30f : 12f;   // 蓄力重击是唯一能打断"霸体蓄力招"的手段
            info.source = gameObject;

            DamageResult res = target.TakeDamage(info);
            // 格挡（武士防反）：伤害被敌人前置拦截，只留一个刀口火花；
            // 不进 hitAny，避免再叠一次全场顿帧（敌人的格挡反馈已经 Request 过）。
            if (res == DamageResult.Blocked)
            {
                CombatFeedback.PlayFx("HitMid", col.bounds.center, -dir);
                continue;
            }
            if (res == DamageResult.Dodged)
            {
                CombatFeedback.Dodge(col.bounds.center);
                continue;
            }
            if (res == DamageResult.Ignored) continue;

            var rb = col.attachedRigidbody != null ? col.attachedRigidbody : col.GetComponentInParent<Rigidbody2D>();
            if (rb != null)
                rb.velocity = new Vector2(info.knockback.x, rb.velocity.y);

            // strength：0=轻 / 2=重（CombatFeedback 用 0/1/2 映射三档打击音效）
            CombatFeedback.Hit(col.bounds.center, dir, heavy ? 2 : 0);
            Debug.Log(string.Format("[蓄力重击] {0} 命中 {1}：伤害 {2:0.#}，蓄力 {3:0.00}s → {4}",
                heavy ? "重放" : "轻放", target.Self.name, info.damage, _strikeChargeElapsed,
                heavy ? "重击击退" : "普通击退"));
            hitAny = true;
        }

        if (hitAny) StartStrikeHitstop(strikeHitstop);
    }

    private void StartStrikeHitstop(float duration)
    {
        if (duration <= 0f) return;
        // 统一走 HitStop 服务（和轻攻击 / 玩家挨打共用一份冻结计时）
        HitStop.Request(duration);
    }

    // 顿帧中被禁用/切场景时必须还原 timeScale，否则整场卡死
    private void OnDisable()
    {
        if (_strikeHitstopCo != null) { StopCoroutine(_strikeHitstopCo); _strikeHitstopCo = null; }
        HitStop.ForceReset();

        // 退出 Play / 禁用主角时，别把「忽略 Player×Ground」的运行时状态留在编辑器里。
        if (_jumpPass != null) _jumpPass.ForceReset();

        _dodgeClock = 0f;
        _dodgeSpeedBoostUntil = 0f;
        _dodgeSpeedBoostMul = 1f;
        if (_anim != null) _anim.speed = 1f;
    }

    // ================================================================
    // 闪避状态机（LeftControl / H / Y，仅地面）：
    //   None      → 按键且前置通过 → 选变体（LeftControl 走决策树，H/Y 直选）
    //   WaitEntry → 等 AnyState 真正切进闪避状态（0.25s 防呆超时强制复位）
    //   Active    → 逐帧位移表驱动；普通变体到达解锁帧转 Recovery
    //   Recovery  → 输入已放行（移动/跳跃经 AnyState 打断）；无输入则继续播完
    //               剩余位移，OnDodgeEnd（末帧动画事件）复位
    // 完美判定：按键瞬间 _incomingAttackEta ∈ [0, dodgePerfectWindow] 即完美；
    //   战斗系统未接入前用 debugAlwaysPerfect 开关验证完美变体表现
    // ================================================================
    private void UpdateDodge()
    {
        bool inDodgeState = false;

        if (_dodgePhase != DodgePhase.None)
        {
            var st = _anim.GetCurrentAnimatorStateInfo(0);
            inDodgeState = IsDodgeState(st.shortNameHash);
            if (!inDodgeState && _dodgePhase != DodgePhase.WaitEntry)
            {
                // 已离开闪避状态（Recovery 被打断 / 播完切走）→ 复位
                EndDodge();
                return;
            }
            // 时钟只在动画真正起播（Active）之后推：起手那几帧动画还在过渡（实机 nt 会卡 0.1s 左右），
            // 提前推时钟会让位移跑在动画前面 —— 看上去是「站着平移」。等 Active 再起算，位移和蹲姿同步。
        }
        switch (_dodgePhase)
        {
            case DodgePhase.None:
                // 前置：在地面、非闪避中、非 Strike 中（空中闪避本期不允许，见策划 4.1）
                if (!_isGrounded || _strikePhase != StrikePhase.None || deadLock) break;
                // 受击硬直：起手 0.25s 内不允许闪避取消，之后放行（策划 §3.2）
                if (hurtLockTimer > 0f && (_status == null || !_status.CanDodgeCancel)) break;
                if (Input.GetKeyDown(KeyCode.LeftControl))
                    TryStartDodgeLeftControl();                                              // 闪避（决策树见方法注释）
                else if (Input.GetKeyDown(KeyCode.H))
                    TryStartDodge(DodgeKind.RunNormal, TriggerDodgeRunNormalHash);           // H：下段闪避（前滚翻）
                else if (Input.GetKeyDown(KeyCode.Y))
                    TryStartDodge(DodgeKind.BackPerfect, TriggerDodgeBackPerfectHash);       // Y：招架防反（撤步斩）
                break;

            case DodgePhase.WaitEntry:                // 等转换进入闪避状态（瞬时转换，通常1帧即达）
                // 防呆按**帧数**而不是秒：慢放 / 编辑器掉帧时 deltaTime 会被拉长，
                // 用秒计时会在一次长帧后立刻误判超时（实机表现是"按了闪避没反应，直接取消"）。
                _dodgeWaitFrames++;
                if (inDodgeState)
                {
                    _dodgePhase = DodgePhase.Active;
                    _dodgeClock = 0f;                 // 动画起播的这一刻作为位移表的 0
                }
                else if (_dodgeWaitFrames > 20)       // 20 帧还没切进去 = 转换真的坏了，放开输入别把人锁死
                    EndDodge();
                break;

            case DodgePhase.Active:
                AdvanceDodgeClock();
                UpdateDodgeMotion();
                UpdateDodgeTrail();
                var spec = GetSpec(_dodgeKind);
                if (spec.FreeFrame >= 0 && GetCurrentDodgeFrame() >= spec.FreeFrame)
                    _dodgePhase = DodgePhase.Recovery;   // 普通变体到达解锁帧 → 放行输入可打断
                break;

            case DodgePhase.Recovery:
                AdvanceDodgeClock();
                UpdateDodgeMotion();
                UpdateDodgeTrail();
                // 玩家重新给方向输入 → 交出位移控制权（移动打断转换随即切走，顶部检测复位）
                if (Mathf.Abs(_moveInput) > 0.01f) _dodgeMoveOverride = false;
                break;
        }
    }

    // LeftControl 闪避决策树（2026-10-15 改版）：
    //   反向键 > 奔跑（长距离滑铲）> 走路/待机（完美→下蹲残影 / 非完美→贴地滑铲）
    //   前滚翻已移至 H 键（下段闪避）、撤步斩移至 Y 键（招架防反），不再进本树
    private void TryStartDodgeLeftControl()
    {
        float rawMove = _moveInput;   // 压掉之前先读原始输入
        bool running  = Mathf.Abs(rawMove) > 0.01f && _runHeld;
        bool backward = (rawMove < 0f && _lastDir > 0) || (rawMove > 0f && _lastDir < 0);
        bool perfect  = debugAlwaysPerfect || IsPerfectDodgeTiming();

        if (backward)     TryStartDodge(DodgeKind.LegacyBack,  TriggerDodgeHash);
        else if (running) TryStartDodge(DodgeKind.SlideLong,   TriggerSlideHash);
        else if (perfect) TryStartDodge(DodgeKind.PerfectWalk, TriggerDodgePerfectWalkHash, true);
        else              TryStartDodge(DodgeKind.WalkNormal,  TriggerDodgeWalkNormalHash);
    }

    /// <summary>
    /// 完美闪避判定：不看「固定 0.267 秒」这种拍脑袋的时长，而是看
    /// **这一下会不会被 PerfectWalk 的无敌帧吃住** —— 命中时刻落在无敌区间内（含提前宽容）
    /// 才算完美。好处是改帧表（无敌帧变长/变短）时判定自动跟着走，不会出现
    /// 「判定说完美、无敌帧却没覆盖」的割裂。
    /// </summary>
    private bool IsPerfectDodgeTiming()
    {
        if (_incomingAttackEta < 0f) return false;              // 没有正在来的攻击

        var ps = GetSpec(DodgeKind.PerfectWalk);
        if (ps.InvStart < 0) return false;
        const float fps = 15f;                                   // 闪避动作统一 15fps（见位移表注释）
        float invStart = ps.InvStart / fps;
        float invEnd   = (ps.InvEnd + 1) / fps;
        float upper    = Mathf.Max(dodgePerfectWindow, invEnd);

        return _incomingAttackEta >= invStart - dodgePerfectLeadGrace
            && _incomingAttackEta <= upper;
    }

    // 各闪避变体的耐力消耗（策划 §4.2）：闪避/后撤 20、翻滚 22、滑铲 32
    private float GetDodgeCost(DodgeKind kind)
    {
        switch (kind)
        {
            case DodgeKind.SlideLong:  return 32f;
            case DodgeKind.RunNormal:  return 22f;
            default:                   return 20f;
        }
    }

    private void TryStartDodge(DodgeKind kind, int trigger, bool consumePerfect = false)
    {
        // 耐力门槛：不足则**不进入闪避**（不扣、不改状态），并广播 OnDenied 给 HUD 闪一下
        if (_stamina != null && !_stamina.TrySpend(GetDodgeCost(kind))) return;

        // 起手瞬间必须压掉 IsMove/IsWalk：移动打断转换优先级更高，同帧会抢先吃掉闪避触发
        _moveInput = 0f;
        _anim.SetBool(IsMoveHash, false);
        _anim.SetBool(IsRunHash, false);
        _anim.SetBool(IsWalkHash, false);
        _isCharging = false;              // 正在蓄力跳则取消，避免松手时意外起跳

        _dodgeKind = kind;
        _dodgeDir = _lastDir;             // 朝向锁定（后撤/招架防反也不翻面）

        // Y = 招架防反（撤步斩）：起手开启一个主动招架窗口，范围内朝自己飞来的箭
        // 不需要攻击盒精确命中就会被弹反，且完美率按 Y 档（默认 100%）。
        if (kind == DodgeKind.BackPerfect)
            ArrowParry.OpenYParry(transform, _dodgeDir);

        _dodgeMoveOverride = true;
        _dodgeVelocityX = 0f;
        if (consumePerfect) _incomingAttackEta = -1f;  // 消费掉攻击窗口（一次攻击只能被完美闪避一次）
        FireAction(trigger);              // 单点写入：SetInteger(Dir,_lastDir) → SetTrigger

        // 闪避是催眠的唯一反制手段（玩家被控住时闪出来）。按事件通知而不是让
        // PlayerStatusSim 每帧轮询 _dodgePhase —— 两者 Update 顺序不保证，轮询会漏掉起手那一帧。
        // 注意：只在「闪避起手」这一刻解除，所以"先闪避、后被催眠"不会免疫控制。
        // 无催眠时 ClearDaze 内部直接返回，不影响正常受击取消。
        if (_status != null && _status.dazeCanDodgeBreak) _status.ClearDaze();

        _dodgePhase = DodgePhase.WaitEntry;
        _dodgeWaitFrames = 0;

        // 完美闪避：记档位 → 进慢动作。慢放放在起手这一刻而不是"真躲开"那一刻，
        // 是为了让玩家按键的瞬间就吃到反馈（按对了 → 世界立刻变慢），
        // 而不是等怪的攻击判定跑完（那时玩家已经滚到两米外，感觉上会"迟一拍"）。
        _dodgeIsPerfect = consumePerfect;
        _dodgeEvadedFired = false;
        _dodgeTrailTimer = 0f;
        _dodgeClock = 0f;          // 位移表从这个时钟的 0 开始查（不依赖动画 normalizedTime）
        if (consumePerfect)
        {
            // 时停：冻结触发瞬间画面里已有的怪，玩家自己照常按真实时间行动。
            // 不再动全局 timeScale，也就不再有 HitStop 抢 timeScale / 起手顿住的问题。
            if (perfectSlowMo) EnemyFreeze.Request(perfectSlowDuration);
        }

        CombatFeedback.PlaySfx("Dodge", transform.position);   // 闪避"咻"
    }

    // 当前闪避播到第几帧（0基；第F帧显示区间为 [F-1, F)）
    //
    // 为什么不用 Animator 的 normalizedTime 而自己塞时钟：
    //   ① 动画状态刚起手时有一小段过渡，normalizedTime 会**卡在旧状态上不动**
    //      （实测完美闪避起手后 0.14s 内 nt 一直停在 0.12~0.17），这段时间位移表一行都不查 →
    //      人原地不动。玩家看到的就是「金光闪了、时间慢了，人没动」。
    //   ② 状态没切进去时（转换被挡住）normalizedTime 永远给 0 → moves[0]（= 0）→ 也一样不动。
    //   自己数时钟就不会有这两种情况：位移表从起手那一帧就开始走。
    //
    // 现在不再有全局慢放（时停只冻结怪），玩家自己的时钟就是 Time.deltaTime，
    // 位移表和动画天然对齐，不需要任何补偿倍率。
    private float GetCurrentDodgeFrame()
    {
        return _dodgeClock * 15f;      // 闪避动作统一 15fps
    }

    // 推进闪避时钟（起手后每帧调用一次，含 WaitEntry / Active / Recovery）
    private void AdvanceDodgeClock()
    {
        _dodgeClock += Time.deltaTime;
    }

    // 按当前帧查位移表 → 水平速度（Update 算好存字段，FixedUpdate 直接用，避免物理步读动画状态）
    private void UpdateDodgeMotion()
    {
        if (!_dodgeMoveOverride) return;
        var spec = GetSpec(_dodgeKind);
        if (spec.Moves == null)
        {
            _dodgeVelocityX = _dodgeDir * spec.DirSign * LegacyBackSpeed;   // 旧通用 Dodge：匀速后撤
        }
        else
        {
            int idx = Mathf.Clamp((int)GetCurrentDodgeFrame(), 0, spec.Moves.Length - 1);
            _dodgeVelocityX = _dodgeDir * spec.DirSign * spec.Moves[idx] * 15f;  // 帧位移 × 15fps
        }
    }

    private static bool IsDodgeState(int shortNameHash)
    {
        for (int i = 0; i < DodgeStateHashes.Length; i++)
            if (DodgeStateHashes[i] == shortNameHash) return true;
        return false;
    }

    // 退出闪避：复位状态机 + 交还位移控制 + 清全部闪避残留触发（任何退出路径都必须走这里）
    private void EndDodge()
    {
        _dodgePhase = DodgePhase.None;
        _dodgeMoveOverride = false;
        _dodgeVelocityX = 0f;
        _anim.speed = 1f;                 // 蓄力定帧 / 空中冻结也会写它，退出闪避必须复位
        _anim.ResetTrigger(TriggerDodgePerfectWalkHash);
        _anim.ResetTrigger(TriggerDodgeWalkNormalHash);
        _anim.ResetTrigger(TriggerDodgeBackPerfectHash);
        _anim.ResetTrigger(TriggerDodgeRunNormalHash);
        _anim.ResetTrigger(TriggerSlideHash);
        _anim.ResetTrigger(TriggerDodgeHash);

        // 主角与怪常驻无物理碰撞（见 PhysicsLayers），不需要再做「脱出怪堆 / 恢复碰撞」。
        // 闪避奖励（移速 / 霸体）在 NotifyAttackEvaded 里按「闪避成功」发，空放不奖励。
    }

    /// <summary>地面状态（轻攻击 / 实机验收读它判「本次是否为空中」）。</summary>
    public bool IsGrounded { get { return _isGrounded; } }

    /// <summary>
    /// 实机验收入口：绕过蓄力跳输入，直接把角色垂直弹起（Editor 自动化脚本用，正常游戏不调）。
    /// 只写速度，grounded 仍由每帧 CheckGrounded() 真实计算，避免伪造物理状态。
    /// </summary>
    public void DebugLaunch(float vy)
    {
        if (_rb != null) _rb.velocity = new Vector2(0f, vy);
        // 真实跳跃（DoChargedJump）会发 TriggerJump 让 Animator 进 Jump_*。不补这一发，
        // 角色会停在「Idle + IsJump=true」这个非法组合，状态机转换全跑偏，测出来的是假失败。
        if (_anim != null)
        {
            _anim.SetInteger(DirHash, _lastDir);
            _anim.SetTrigger(TriggerJumpHash);
        }
    }

    /// <summary>
    /// 实机验收入口：绕过 Space 输入直接触发一次二段跳（Editor 自动化脚本用，正常游戏不调）。
    /// 走的是真实的 DoAirJump()，所以动画 Trigger / 次数 / 重力都和玩家按键一致。
    /// </summary>
    public void DebugAirJump()
    {
        if (_isGrounded) { Debug.LogWarning("[PlayerController] DebugAirJump 在地面调用无效"); return; }
        DoAirJump();
    }

    /// <summary>
    /// 录制入口：绕过按键直接触发一次闪避（Editor 自动化脚本用，正常游戏不调）。
    /// kind: 0 = 左 Ctrl 决策闪避（按当前是否后退/奔跑自动选） / 1 = H 下段前滚 / 2 = Y 招架防反。
    /// 返回 true 表示真的进了闪避流程。
    /// </summary>
    public bool DebugDodge(int kind = 0)
    {
        if (!_isGrounded || _strikePhase != StrikePhase.None || deadLock) return false;
        if (_dodgePhase != DodgePhase.None) return false;
        if (kind == 1) TryStartDodge(DodgeKind.RunNormal, TriggerDodgeRunNormalHash);
        else if (kind == 2) TryStartDodge(DodgeKind.BackPerfect, TriggerDodgeBackPerfectHash);
        else TryStartDodgeLeftControl();
        return _dodgePhase != DodgePhase.None;
    }

    /// <summary>
    /// 实机验收入口：模拟「空中斩进行中按空格二段跳」，走的是与真实输入同一条
    /// jump-cancel 分支（Editor 自动化脚本用，正常游戏不调）。
    /// </summary>
    public bool DebugJumpCancel()
    {
        if (_isGrounded || _airJumpCount >= maxAirJumps) return false;
        if (_lightAttack == null || !_lightAttack.IsAttacking) return false;
        if (!allowAirJumpCancel) return false;
        _lightAttack.CancelForAirJump();
        DoAirJump();
        return true;
    }

    /// <summary>无敌帧查询（战斗系统钩子）：闪避 Active 阶段且当前帧在无敌区间内时为 true</summary>
    public bool IsInvincible
    {
        get
        {
            if (_dodgePhase == DodgePhase.None || _dodgePhase == DodgePhase.Recovery) return false;

            // 完美闪避：起手过渡（WaitEntry 等动画切过去）和整个时停期间都保持无敌。
            // 时停只冻结「画面中已有的怪」，后刷出来的怪仍可能补刀，所以这段无敌不能省。
            if (_dodgeIsPerfect && perfectDodgeInvulnDuringSlow
                && (_dodgePhase == DodgePhase.WaitEntry || EnemyFreeze.IsActive))
                return true;

            if (_dodgePhase != DodgePhase.Active) return false;
            var spec = GetSpec(_dodgeKind);
            if (spec.InvStart < 0) return false;
            float f = GetCurrentDodgeFrame();
            return f >= spec.InvStart && f < spec.InvEnd + 1;
        }
    }

    /// <summary>
    /// 战斗系统钩子：敌人攻击起手时调用，告知命中判定还剩 eta 秒到达玩家（完美判定依据）。
    ///
    /// 2026-11-09：新增攻击来源位置与距离门槛。旧版每个敌人起手都无条件写一个 eta，
    /// 10 米外的怪挥空也会让「完美判定」成立 → 闪金光 + EnemyFreeze 冻结全屏怪。
    /// 现在只接受近到「这一下确实够得着玩家」的招。
    /// </summary>
    public void RegisterIncomingAttack(float eta, Vector3 sourcePos)
    {
        if (!IsWithinDodgeProximity(sourcePos)) return;
        _incomingAttackEta = eta;
    }

    /// <summary>
    /// 闪避判定统一距离门槛（水平 / 垂直分开判，2D 横版比欧氏距离更准：
    /// 站在高台上的怪 x 很近但 y 差很多，欧氏距离会误杀）。
    /// 传进来的应当是攻击判定盒中心，不是怪物根节点 —— 大招盒子伸得远，
    /// 按根节点算会把明明够得着的招也挡掉。
    /// </summary>
    public bool IsWithinDodgeProximity(Vector3 sourcePos)
    {
        if (dodgeProximityRadius <= 0f) return true;   // 0 = 保留旧行为，方便 A/B 对照
        float dx = Mathf.Abs(sourcePos.x - transform.position.x);
        float dy = Mathf.Abs(sourcePos.y - transform.position.y);
        return dx <= dodgeProximityRadius && dy <= dodgeProximityHeight;
    }

    /// <summary>当前朝向（1=右 / -1=左）。轻攻击连段用它决定出招方向与判定盒镜像。</summary>
    public int LastDir { get { return _lastDir; } }

    // ---- 敌人 AI 的"读招"接口：让怪看得懂玩家在起手 / 在收招 / 在闪 ----

    /// <summary>重击（L 键蓄力）是否正在进行（含前摇与后摇）</summary>
    public bool IsStriking
    {
        get { return _strikePhase != StrikePhase.None && _strikePhase != StrikePhase.Recovery; }
    }

    /// <summary>重击前摇 / 蓄力中：敌人此时应该闪避或拉开</summary>
    public bool IsStrikeStartup
    {
        get
        {
            return _strikePhase == StrikePhase.WaitEntry
                || _strikePhase == StrikePhase.Windup
                || _strikePhase == StrikePhase.Hold;
        }
    }

    /// <summary>重击后摇：破绽窗口</summary>
    public bool IsStrikeRecovery { get { return _strikePhase == StrikePhase.Recovery; } }

    /// <summary>本次重击是否算重击（蓄力 ≥ strikeHeavyCharge）</summary>
    public bool IsStrikeHeavy { get { return _strikeReleaseHeavy; } }

    /// <summary>是否正在闪避（无敌帧可能生效）</summary>
    public bool IsDodging
    {
        get { return _dodgePhase == DodgePhase.WaitEntry || _dodgePhase == DodgePhase.Active; }
    }

    /// <summary>
    /// 闪避动作还在播（含 Recovery：普通闪避到了可打断帧之后、人还在滑的那一段）。
    /// 用于「敌人打空 + 玩家在闪」的成功判定 —— 只认 Active 会漏掉"靠后半段位移躲开"的情况。
    /// </summary>
    public bool IsInDodgeAction { get { return _dodgePhase != DodgePhase.None; } }

    /// <summary>本次闪避是不是完美判定（决定特效档位，也用于调试显示）</summary>
    public bool CurrentDodgeIsPerfect { get { return IsDodging && _dodgeIsPerfect; } }

    // ---- 闪避奖励的对外只读状态（PlayerBuffAura 每帧读它来画常驻光环）----
    /// <summary>移速加成是否生效（真实时间计时，重生 / 重置后自动为 false）</summary>
    public bool HasDodgeSpeedBoost { get { return Time.unscaledTime < _dodgeSpeedBoostUntil; } }
    /// <summary>当前是不是「完美档」加成（倍率高于普通档即视为完美档）</summary>
    public bool IsPerfectSpeedBoost { get { return _dodgeSpeedBoostMul > dodgeSpeedBoostMul + 0.01f; } }
    /// <summary>当前生效的移速倍率</summary>
    public float DodgeSpeedBoostMul { get { return _dodgeSpeedBoostMul; } }
    /// <summary>移速加成剩余秒数（用于特效的「即将结束」闪烁提示）</summary>
    public float DodgeSpeedBoostLeft { get { return Mathf.Max(0f, _dodgeSpeedBoostUntil - Time.unscaledTime); } }
    /// <summary>当前水平速度（速度线特效按它决定方向与是否喷发）</summary>
    public float HorizontalSpeed { get { return _rb != null ? _rb.velocity.x : 0f; } }

    /// <summary>
    /// 敌人一次攻击结算时调用（判定盒与玩家相交却被无敌帧吃掉 / 或者直接打空）。
    /// 玩家此刻正在闪避 → 算「闪避成功」：放冲击环 + 火花，完美档额外补一点顿帧。
    ///
    /// 返回 true 表示本次已按闪避成功处理，调用方不必再放「通用免伤」反馈。
    /// 一次闪避只演一次（多段攻击 / 怪群同时打不会刷屏）。
    /// </summary>
    public bool NotifyAttackEvaded(Vector3 attackerPos)
    {
        // Recovery（普通闪避到了可打断帧之后）也算"还在闪"：玩家这时候靠位移躲掉了，
        // 凭据同样是"在闪避动作里"，所以也放蓝光，不苛刻到只认 Active 的几帧。
        if (_dodgePhase == DodgePhase.None) return false;   // 没在闪避 = 普通挥空，不表演
        // 距离兜底：EnemyAgentBase 的挥空路径自带判定盒距离带，但 PlayerStatusSim 的
        // 无敌帧免伤路径（含箭矢）不走那里，统一在这里再卡一道，两条路径都不会被远处怪刷成功。
        // 放在 _dodgeEvadedFired 之前 —— 被挡掉的这次不能占用「本次闪避只演一次」的名额。
        if (!IsWithinDodgeProximity(attackerPos)) return false;
        if (_dodgeEvadedFired) return false;    // 本次闪避已经报过成功了
        _dodgeEvadedFired = true;

        if (dodgeSuccessFx)
        {
            SpriteRenderer sr = PlayerRenderer;
            Vector3 pos = transform.position + new Vector3(0f, 0.2f, 0f);
            DodgeSuccessFx.Spawn(pos, PlayerFxDiameter(),
                                 sr != null ? sr.sortingLayerID : 0,
                                 sr != null ? sr.sortingOrder : 0,
                                 _dodgeIsPerfect);
        }

        CombatFeedback.PlaySfx("Dodge", transform.position);

        // 闪避成功奖励：普通蓝 / 完美金都给移速加成；完美档额外给霸体免伤。
        // 绑在「成功」这一刻而不是闪避起手 —— 空放（没躲掉任何攻击）不奖励。
        GrantDodgeRewards(_dodgeIsPerfect);
        return true;
    }

    /// <summary>
    /// 闪避成功的奖励发放（NotifyAttackEvaded 有 _dodgeEvadedFired 把关，一次闪避只走一次）。
    /// 普通蓝闪避 → 短加速；完美金闪避 → 更长更快的加速 + 霸体免伤。
    /// 取更晚的到期时刻，避免随后一次普通闪避把正在生效的完美档加成缩短 / 降倍率。
    /// </summary>
    private void GrantDodgeRewards(bool perfect)
    {
        float now = Time.unscaledTime;
        if (perfect)
        {
            if (perfectDodgeSpeedBoost)
            {
                _dodgeSpeedBoostMul = perfectDodgeSpeedMul;
                _dodgeSpeedBoostUntil = Mathf.Max(_dodgeSpeedBoostUntil,
                    now + Mathf.Max(0.1f, perfectDodgeSpeedDuration));
            }
            if (perfectDodgeSuperArmor && _status != null)
                _status.GrantSuperArmor(perfectDodgeSuperArmorDuration);
        }
        else if (dodgeSpeedBoost)
        {
            if (now >= _dodgeSpeedBoostUntil) _dodgeSpeedBoostMul = dodgeSpeedBoostMul;
            _dodgeSpeedBoostUntil = Mathf.Max(_dodgeSpeedBoostUntil,
                now + Mathf.Max(0.1f, dodgeSpeedBoostDuration));
        }
    }

    /// <summary>本体渲染器（残影 / 排序参照；懒取一次）</summary>
    private SpriteRenderer PlayerRenderer
    {
        get
        {
            if (_playerSr == null) _playerSr = GetComponentInChildren<SpriteRenderer>();
            return _playerSr;
        }
    }

    /// <summary>特效基准直径：拿身体碰撞盒高度算，换体型也不会失调</summary>
    private float PlayerFxDiameter()
    {
        if (_bodyCol == null) _bodyCol = GetComponent<Collider2D>();
        float h = _bodyCol != null ? _bodyCol.bounds.size.y : 1.6f;
        return Mathf.Max(0.8f, h * 1.15f);
    }

    /// <summary>闪避残影：按固定间隔复制当前帧，淡出后自毁（间隔用 gameTime，慢动作里跟着变慢）</summary>
    private void UpdateDodgeTrail()
    {
        if (!dodgeAfterimage) return;

        _dodgeTrailTimer -= Time.deltaTime;
        if (_dodgeTrailTimer > 0f) return;
        _dodgeTrailTimer = Mathf.Max(0.01f, dodgeAfterimageInterval);

        SpriteRenderer sr = PlayerRenderer;
        if (sr == null) return;

        Color tint = _dodgeIsPerfect
            ? new Color(1f, 0.93f, 0.66f, 0.40f)     // 完美：金
            : new Color(0.58f, 0.80f, 1f, 0.34f);    // 普通：蓝
        DodgeAfterimage.Spawn(sr, tint, dodgeAfterimageLife);
    }

    /// <summary>受击接管：由 PlayerStatusSim 在结算伤害时调用，让 FixedUpdate 走击退衰减分支。</summary>
    public void ApplyHurtKnockback()
    {
        hurtKnockback = true;
        _dodgeMoveOverride = false;
        // 变身成企鹅期间移动由 HypnoPossession 接管（possessLock），这里不能顺手关掉
        // —— 否则被怪打一下，玩家的「随机乱走」就永久停了（FixedUpdate 再也回不到 override 分支）。
        // 击退本身不受影响：FixedUpdate 里 hurtKnockback 分支排在 movementOverride 之前。
        if (_status == null || !_status.possessLock) movementOverride = false;
    }

    // ================================================================
    // 攻击动作触发（Animator Trigger 的唯一写入点：先就位朝向，再发 Trigger；
    // 与旧 HeroController.FireAction 相同的顺序约定，避免 Any State 读到旧朝向）
    // ================================================================
    private void FireAction(int triggerHash)
    {
        _anim.SetInteger(DirHash, _lastDir);
        _anim.SetTrigger(triggerHash);
    }

    // ---- Strike 末帧动画事件回调：复位蓄力状态机（后续战斗系统钩子）----
    public void OnStrikeEnd() { EndStrike(); }

    // ---- 闪避末帧动画事件回调：复位闪避状态机（8 变体 Clip + 旧 Dodge 共用此事件）----
    public void OnDodgeEnd() { EndDodge(); }

    private bool CheckGrounded()
    {
        if (groundCheck == null) return false;
        // OverlapCircle：检测点周围半径内是否存在 Ground 图层碰撞体
        var hit = Physics2D.OverlapCircle(groundCheck.position, groundCheckRadius, groundMask);
        return hit != null;
    }

    // 场景视图里画出检测圈，方便调 radius / 位置
    void OnDrawGizmosSelected()
    {
        if (groundCheck == null) return;
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(groundCheck.position, groundCheckRadius);
    }
}
