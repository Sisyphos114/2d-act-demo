using System.Collections;
using UnityEngine;

/// <summary>
/// 臭企鹅 NPC 自主行动 AI：随机漫步巡逻 + 玩家互动（发现 → 追击 → 飞踢）+ 战吼 / 催眠。
///
/// 巡逻状态机：
///   Idle —— Idle1 常驻；播放 idle2Delay 秒后，每秒以 idle2Chance 概率播一次 Idle2（播完回 Idle1）；
///           累计 idleDuration 后切 Walk
///   Walk —— 左右来回巡逻：以出生点为中心 ±patrolHalfRange，走到边界/撞墙/悬崖自动掉头
///
/// 玩家互动（按 Tag=Player 查找 Hero，优先级高于巡逻）：
///   Look  —— 玩家【进入】chaseRadius 的瞬间：停下看一眼 lookDuration 秒（发现反应）
///   Run   —— 看完就朝玩家奔跑（runSpeed），一直追到 kickRadius；玩家跑出
///           chaseRadius + chaseLoseExtra 就放弃追击回巡逻；撞墙/悬崖不做寻路，直接放弃
///   Kick  —— 玩家进入 kickRadius 且冷却完毕且在地面：三段式飞踢 ——
///           地面蓄力前摇(0~1.07s, 钉在地面) → 跃起空中飞踢(1.07~1.93s, 弧线位移+穿越玩家+
///           命中触发 Hero 重击受击) → 落地缓冲收招(至2.67s)，随后进入 kickCooldown 冷却
///           空中段会生成「地面速度线」特效（kickSpeedLinePrefab）：
///           原画 #17~#29 自带的绿线已从精灵表剥离，改由独立对象在世界 Y = 地面处播放，
///           只跟随 X → 绿线留在地面，不随企鹅升空。见 SpawnKickSpeedLine / KickSpeedLineFx。
///   Roar  —— 战吼：TakeDamage 扣血后，若血量 ≤ roarHpThreshold 且还没吼过 → 站住吼一次
///           （roarOnceOnly，仅一次）。吼完回交战流程；buff 挂点是 roarSpeedMul。
///   Hypno —— 催眠：玩家被击倒 → 必定触发；玩家血量 < hypnoPlayerHpThreshold → 每
///           hypnoCheckInterval 秒以 hypnoChance 掷一次。吼完进入 hypnoCooldown。
///   Cry   —— 哭泣（悲伤 debuff）：自身血量 ≤ cryHpThreshold（默认 30%）→ 立刻中断当前动作
///           原地哭一次（cryOnceOnly，仅一次）。**整套动作无敌帧**（EnemyHealth.SetInvincibleFor），
///           到 cryDebuffTime 时给 cryRadius 内的玩家挂「攻击力 ×cryAttackMul」的悲伤 debuff
///           （PlayerStatusSim.ApplyAttackDown）。哭完回交战流程。
///   OnHit —— 公开接口：不满足战吼/哭泣条件时，受击立刻朝玩家飞踢反击（兼容旧行为）
///
/// 状态优先级：Cry（残血反打，无敌）> Roar / Hypno（打断巡逻与追击，可从 Kick 中打断并收招）
///             > Kick > Run > Look > 巡逻
///
/// 移动通过 Rigidbody2D.velocity 驱动；动画通过 PenguinNPC.SetAction / SetDir 驱动
/// （Idle1=0, Idle2=1, Walk=2, Kick=3, Run=4, Roar=5, Hypno=6, Death=7, Cry=8）。
///
/// ============================ 卡住问题的修复说明 ============================
/// 【根因】地面原本只有裸的 TilemapCollider2D（144 个独立多边形，且部分 tile 的 Sprite
/// 物理形状带重复/共线顶点）。BoxCollider2D 的平底滑过相邻 tile 的接缝时会吃到"幽灵顶点"，
/// 实测接触法线出现 (0.80, 0.60) 这种斜向分量，水平推进被顶住 → 速度被解算器清零 → 原地不动。
/// 而已有的射线探墙完全看不到这种亚像素级的斜边（实测 BlockedOrCliff 左右都返回 false），
/// 于是掉头逻辑不触发，1 秒后只能靠"卡死检测"兜底退回待机 —— 表现为"走着走着突然卡住"。
/// 【修复】三层：
///   1) 场景侧：地面的 Tilemap 改用 CompositeCollider2D 合并（144 形状 → 1 条干净轮廓），
///      并给地面/企鹅挂 0 摩擦物理材质，从根上消掉接缝。详见 Ground 物体的 TilemapCollider2D。
///   2) 探测侧：IsGrounded 起点移到碰撞盒底边【之下】并只探 Ground 图层
///      （旧实现起点在碰撞盒内 + groundMask=Everything，会命中自己 → 永远返回 true）；
///      BlockedOrCliff 同样只探 Ground 图层。
///   3) AI 侧：新增接触式阻塞检测（OnCollisionStay2D 看法线水平分量），能捕捉射线漏掉的卡挡；
///      被卡时改为"原位掉头重试"（真正的绕开），左右都证实走不通才回待机。
/// ==========================================================================
/// </summary>
[RequireComponent(typeof(PenguinNPC), typeof(Rigidbody2D), typeof(BoxCollider2D))]
public class PenguinNPCAI : MonoBehaviour
{
    private enum NpcState { Idle, Walk, Look, Run, Kick, Roar, Hypno, Cry, Hurt }

    [Header("待机设置")]
    [Tooltip("单次待机总时长下限（秒）")]
    public float idleDurationMin = 2f;
    [Tooltip("单次待机总时长上限（秒）")]
    public float idleDurationMax = 5f;
    [Tooltip("Idle1 播放多少秒后才允许 Idle2 触发")]
    public float idle2Delay = 1.5f;
    [Tooltip("Idle2 每秒触发概率（0~1）")]
    [Range(0f, 1f)] public float idle2Chance = 0.4f;
    [Tooltip("Idle2 播放时长（秒），播完回到 Idle1")]
    public float idle2Duration = 2.5f;

    [Header("行走设置")]
    [Tooltip("走路速度（世界单位/秒）")]
    public float walkSpeed = 1.5f;
    [Tooltip("巡逻半径（世界单位）：以出生点为中心，左右各走这么远就掉头（来回巡逻）")]
    public float patrolHalfRange = 4f;
    [Tooltip("单次行走时长上限（秒），到达半径会提前掉头")]
    public float walkDurationMax = 6f;

    [Header("玩家互动")]
    [Tooltip("看玩家持续时长（秒）：刚发现玩家时先愣一眼，然后开始追击")]
    public float lookDuration = 1.6f;   // Alert 动画 24 帧 @15fps = 1.6s，播完正好转追击
    [Tooltip("发现玩家的半径（世界单位）：进入后 → 朝向玩家并奔跑追击，跑到 kickRadius 就飞踢。\n" +
             "应大于 lookRadius / kickRadius，形成「发现 → 追 → 踢」三段")]
    public float chaseRadius = 9f;
    [Tooltip("奔跑速度（世界单位/秒）")]
    public float runSpeed = 3.4f;
    [Tooltip("脱离追击的额外宽容量（世界单位）：玩家跑出 chaseRadius 再加这么多才放弃追击，避免边界抖动")]
    public float chaseLoseExtra = 2.5f;
    [Tooltip("飞踢触发半径（世界单位）")]
    public float kickRadius = 2.2f;
    [Tooltip("飞踢冷却（秒）")]
    public float kickCooldown = 3f;
    [Tooltip("飞踢动画时长（秒）：整套 40 帧(_01–_40)@15fps≈2.67，播完自动收招")]
    public float kickDuration = 40f / 15f;
    [Tooltip("起跳时刻（秒）：之前为地面蓄力前摇（帧1-16），之后跃入空中（帧17起）")]
    public float kickTakeoffTime = 16f / 15f;
    [Tooltip("落地时刻（秒）：空中飞踢段结束回到地面（帧30起落地缓冲）")]
    public float kickLandTime = 29f / 15f;
    [Tooltip("飞踢水平突进速度（世界单位/秒），整个空中段保持（会从玩家身体穿过）")]
    public float kickLungeSpeed = 5.5f;
    [Tooltip("飞踢起跳初速度（世界单位/秒）：跃起踢，空中划弧线")]
    public float kickJumpVelocity = 3.5f;
    [Tooltip("飞踢命中判定范围（与玩家水平距离小于该值算踢中）")]
    public float kickHitRange = 1.6f;
    [Tooltip("飞踢命中玩家的伤害（玩家 100 血 → 约 8 下打死）")]
    public float kickDamage = 12f;
    [Tooltip("飞踢命中玩家的卡肉时长（秒）。飞踢是特殊技能，比杂兵普攻重一倍左右")]
    public float kickHitstop = 0.18f;
    [Tooltip("战吼后的伤害倍率（与 roarSpeedMul 同属 buff）")]
    public float roarDamageMul = 1.35f;
    [Tooltip("飞踢收招后与玩家重叠时，恢复碰撞前的等待上限（秒），超时强制恢复")]
    public float kickCollisionRestoreTimeout = 1.5f;

    [Header("战吼（受击后加 buff）")]
    [Tooltip("血量数据已迁移到 EnemyHealth 组件（同物体）；战吼阈值：血量比例低于该值后，下一次受击触发战吼（仅一次）")]
    [Range(0f, 1f)] public float roarHpThreshold = 0.6f;
    [Tooltip("战吼动作时长（秒）：整套 50 帧 @15fps ≈ 3.33，播完回到追击/待机")]
    public float roarDuration = 50f / 15f;
    [Tooltip("战吼只触发一次：勾上后触发过就不再触发（需求：仅触发一次）")]
    public bool roarOnceOnly = true;
    [Tooltip("战吼后的 buff：移动速度倍率（1 = 无变化）。目前没有具体数值，先留成可调参数")]
    public float roarSpeedMul = 1.25f;

    [Header("死亡")]
    [Tooltip("倒地动画时长（秒）：Penguin_Death_* = 30 帧 @15fps = 2.0s。播完才淡出销毁")]
    public float deathAnimDuration = 2.0f;

    [Header("催眠")]
    [Tooltip("主人公血量比例低于该值时开始概率催眠（需求：低于 50%）")]
    [Range(0f, 1f)] public float hypnoPlayerHpThreshold = 0.5f;
    [Tooltip("每次判定的催眠概率（0~1）")]
    [Range(0f, 1f)] public float hypnoChance = 0.35f;
    [Tooltip("概率判定的间隔（秒）：每 hypnoCheckInterval 秒掷一次，避免每帧都掷成必中")]
    public float hypnoCheckInterval = 1f;
    [Tooltip("催眠动作时长（秒）：整套 75 帧 @15fps = 5.0。这是**动画本身的长度**，用来算加速比")]
    public float hypnoDuration = 75f / 15f;
    [Tooltip("玩家实际失控时长（秒）。之前催眠只播动画不产生任何效果，等于企鹅白给 5 秒；" +
             "现在按这个时长施放控制，并把动画按 hypnoDuration/hypnoEffectDuration 加速播完")]
    public float hypnoEffectDuration = 2.5f;
    [Tooltip("一次催眠结束后的冷却（秒），期间不再概率催眠；「玩家被击倒必触发」不受此冷却限制")]
    public float hypnoCooldown = 8f;

    [Header("哭泣（悲伤 debuff · 残血反打）")]
    [Tooltip("血量比例低于该值后，受击 / 掉血瞬间触发哭泣（需求：30%）")]
    [Range(0f, 1f)] public float cryHpThreshold = 0.3f;
    [Tooltip("哭泣动作时长（秒）：整套 60 帧 @15fps = 4.0，播完回到交战流程")]
    public float cryDuration = 60f / 15f;
    [Tooltip("哭泣只触发一次：勾上后触发过就不再触发（需求：仅一次）")]
    public bool cryOnceOnly = true;
    [Tooltip("悲伤落下的时刻（秒）：动画播到这时给范围内玩家挂 debuff，0 = 一开始就挂")]
    public float cryDebuffTime = 1.6f;
    [Tooltip("悲伤情绪的作用半径（世界单位）：玩家在这个距离内才会被减攻击力")]
    public float cryRadius = 7f;
    [Tooltip("悲伤 debuff：玩家攻击力倍率（0.6 = 只剩 60%）")]
    [Range(0.1f, 1f)] public float cryAttackMul = 0.6f;
    [Tooltip("悲伤 debuff 持续时间（秒）")]
    public float cryDebuffDuration = 8f;
    [Tooltip("无敌帧额外余量（秒）：保证动画最后一帧收招时也打不到")]
    public float cryInvinciblePad = 0.15f;

    [Header("受击（Hurt）")]
    [Tooltip("普通受击硬直（秒）：16 帧 @15fps = 1.07s，播完才恢复决策")]
    public float hurtDuration = 1.0f;
    [Tooltip("重击硬直（秒）：三段连击终结段 / 蓄力 ≥2s 的重击 → 更长的受击后仰")]
    public float hurtHeavyDuration = 1.5f;
    [Tooltip("受击期间击退初速的衰减系数（越大停得越快）；Hurt 状态不主动写速度，靠这段惯性滑出去")]
    public float hurtDecel = 8f;
    [Tooltip("受击重播保护（秒）：刚进 Hurt 的这段时间里再挨同样的轻击不重播动画，避免卡在第一帧")]
    public float hurtReplayGuard = 0.25f;

    [Header("飞踢特效")]
    [Tooltip("飞踢空中段的地面速度线特效预制体（Assets/Prefabs/KickSpeedLine.prefab）。\n" +
             "新原画在 #17~#29 自带一条绿色动感线，原先在精灵表里会随企鹅一起飞；" +
             "现已剥离成独立对象（见 PenguinSpritePipeline/newkick_speedline.py），" +
             "由它在世界 Y = 地面高度处播放，只跟随 X —— 于是绿线留在地面。\n" +
             "留空则完全不生成特效（企鹅表里也已经没有这条线了）。")]
    public GameObject kickSpeedLinePrefab;

    [Header("探测设置")]
    [Tooltip("地面图层掩码：只勾 Ground。不要用 Everything —— 射线会把玩家/装饰物当成墙或地；" +
             "本工程 Physics2D 开启了 QueriesStartInColliders，起点落在自身碰撞体内会命中自己。")]
    public LayerMask groundMask = 1 << 8;
    [Tooltip("脚下探测起点相对碰撞盒底边的下沉量（从底边下方起射，避免命中自身碰撞体）")]
    public float footProbeStart = 0.02f;
    [Tooltip("脚下地面判定射线长度（世界单位）")]
    public float footProbeLength = 0.15f;
    [Tooltip("悬崖探测：脚前缘探测点的前移量（相对碰撞盒边缘）")]
    public float edgeProbeForward = 0.45f;
    [Tooltip("悬崖探测射线长度（世界单位）")]
    public float groundProbeLength = 0.6f;
    [Tooltip("墙壁探测射线长度（世界单位）")]
    public float wallProbeLength = 0.5f;
    [Tooltip("掉头防抖间隔（秒），防止在障碍物前来回抖动")]
    public float turnDebounce = 0.25f;

    [Header("卡住恢复")]
    [Tooltip("位置停滞超过该时长即判定被卡（秒）")]
    public float stuckStallTime = 0.35f;
    [Tooltip("判定停滞的位移阈值（世界单位）")]
    public float stuckMoveEpsilon = 0.03f;
    [Tooltip("接触法线水平分量超过该值即认为该方向被挡住（0~1）")]
    public float contactBlockThreshold = 0.3f;
    [Tooltip("离开卡住处多远后清除『这个方向已试过』的记录（世界单位）")]
    public float blockedResetDistance = 0.8f;

    [Header("调试")]
    [Tooltip("在 Console 输出卡住/掉头/状态切换日志")]
    public bool debugLog = false;

    private NpcState _state = NpcState.Idle;
    private float _stateTimer;
    private float _stateDuration;

    // Idle2 触发相关
    private bool _idle2Playing;
    private float _idle2Timer;
    private float _idle2CheckCooldown;

    // 玩家互动
    private Transform _player;
    private float _kickCooldownTimer;
    private Collider2D[] _playerColliders;   // 飞踢穿越玩家用：暂时关闭与玩家的碰撞
    private bool _kickHitDone;               // 本次飞踢是否已命中（每次踢只结算一次）
    private bool _kickTookOff;               // 本次飞踢是否已起跳（前摇结束）
    private bool _kickLanded;                // 本次飞踢是否已落地
    private GameObject _kickFx;              // 本次飞踢的地面速度线特效实例

    // 飞踢结束后延迟恢复碰撞（避免与玩家重叠时被物理挤开）
    private bool _pendingCollisionRestore;
    private float _restoreTimer;

    // 巡逻 / 物理
    private float _spawnX;                   // 出生点（巡逻中心）
    private float _baseGravityScale;         // 正常重力（飞踢时临时改小）
    private float _turnCooldown;             // 掉头防抖
    private float _lastWalkX;                // 卡死检测：上次记录的 x
    private float _stuckTime;                // 卡死累计时间
    private bool _playerWasInLook;           // 玩家是否已在感知半径内（边沿触发看玩家）

    // 追击（奔跑）
    private bool _runHold;                   // 已进入踢击范围内侧但踢还在冷却 → 原地站住，不往玩家身上顶
    private bool _wasRunHold;                // 上一帧的 _runHold（用于只在切换瞬间改动画，避免每帧 SetAction）

    // 战吼
    private bool _hasRoared;                 // 是否已战吼过（仅一次）
    private bool _deathHandled;              // 死亡流程只跑一次（OnDeath 与 OnEnemyDeath 双通道）

    // 哭泣
    private bool _hasCried;                  // 是否已哭泣过（仅一次）
    private bool _cryDebuffDone;             // 本次哭泣的 debuff 是否已结算
    private SpriteRenderer _sr;              // 无敌期间做一层冷色描边（不改 EnemyHealth 的淡出基准色）
    private Color _srBaseColor = Color.white;

    // 受击（Hurt）：挨打不再直接飞踢，先播后仰硬直，硬直结束才做决策
    private bool _hurtHeavy;                 // 本次是重击（三段终结段 / 蓄力≥2s）
    private float _hurtTimer;                // 本次受击的总硬直时长
    private bool _hurtPendingCry;            // 硬直结束后是否立刻哭
    private bool _hurtPendingRoar;           // 硬直结束后是否立刻吼

    // 催眠
    private PlayerStatusSim _playerStatus;   // 主角状态存根（可为 null：主角没挂组件时退化为「不触发」）
    private float _hypnoRollTimer;           // 概率判定节流
    private float _hypnoCooldownTimer;       // 催眠冷却
    private bool _hypnoPending;              // 玩家被击倒 → 挂起一次「必定催眠」，等当前动作（踢/吼）收招再放
    private Coroutine _hypnoSpeedCo;         // 催眠动画加速协程（离开 Hypno 状态自动恢复 1x）

    // 主角状态缓存（每帧刷新；玩家组件缺失时全部按「未知」处理）
    private float _playerHp01 = 1f;

    // 接触式阻塞检测
    private bool _contactBlocked;            // 本物理步内有"反向水平"接触
    private bool _blockedLeft;               // 左向已被证实走不通
    private bool _blockedRight;              // 右向已被证实走不通
    private float _blockedAnchorX;           // 得出上述结论时所在位置

    private PenguinNPC _npc;
    private Rigidbody2D _rb;
    private BoxCollider2D _col;
    private AttackTelegraph _telegraph;   // 飞踢前摇的预警红光

    private void Awake()
    {
        _npc = GetComponent<PenguinNPC>();
        _rb = GetComponent<Rigidbody2D>();
        _col = GetComponent<BoxCollider2D>();
        _sr = GetComponentInChildren<SpriteRenderer>();
        if (_sr != null) _srBaseColor = _sr.color;

        // 飞踢是这只怪唯一的重攻击 → 前摇在踢击脚上闪红色星辉（轻/重判定见 EnemyAgentBase.IsHeavyAttack）
        _telegraph = GetComponent<AttackTelegraph>();
        if (_telegraph == null)
        {
            _telegraph = gameObject.AddComponent<AttackTelegraph>();
            // 锚点相对**可见像素轮廓**（0=脚底/1=头顶），尺寸单位 = 角色身高倍数
            _telegraph.Configure(new Vector2(0.78f, 0.18f),   // 脚（踢击落点）
                                 1.55f, 2.05f,                // 飞踢是唯一的重招，光给足
                                 new Color(0.45f, 0.88f, 1f, 1f));
        }

        // 血量集中在 EnemyHealth（通用组件）；没有就自动补一个，保证老场景也能跑
        Health = GetComponent<EnemyHealth>();
        if (Health == null) Health = gameObject.AddComponent<EnemyHealth>();
        Health.OnDamaged += HandleHealthDamaged;
        Health.OnDeath += HandleHealthDeath;
    }

    private void Start()
    {
        var playerGo = GameObject.FindGameObjectWithTag("Player");
        _player = playerGo ? playerGo.transform : null;
        if (_player != null)
        {
            _playerStatus = _player.GetComponent<PlayerStatusSim>();
            if (_playerStatus != null) _playerStatus.OnKnockdown += HandlePlayerKnockdown;
        }
        _spawnX = transform.position.x;
        _baseGravityScale = _rb.gravityScale;

        if (groundMask == ~0)
            Debug.LogWarning("[PenguinNPC] groundMask 是 Everything：射线会命中自身与玩家，" +
                             "请把 NPC 的 groundMask 只勾选 Ground 图层。", this);

        EnterIdle();
    }

    private void OnDestroy()
    {
        if (_playerStatus != null) _playerStatus.OnKnockdown -= HandlePlayerKnockdown;
    }

    /// <summary>
    /// 主角被击倒（PlayerStatusSim 事件）→ 挂起一次必定催眠。
    /// 用事件而不是每帧轮询，是因为击倒窗口只有 1.2s：如果这一瞬间企鹅正在飞踢/战吼，
    /// 轮询会整个错过这次「必定触发」。挂起后等当前动作收招立刻放，语义上仍是「必定触发」。
    /// </summary>
    private void HandlePlayerKnockdown()
    {
        _hypnoPending = true;
        Log($"{Time.frameCount} 收到『玩家被击倒』→ 挂起催眠（当前状态 {_state}）");
    }

    private void FixedUpdate()
    {
        bool grounded = IsGrounded();

        switch (_state)
        {
            case NpcState.Walk:
                if (grounded)
                    _rb.velocity = new Vector2(_npc.dir * walkSpeed, _rb.velocity.y);
                else
                    _rb.velocity = new Vector2(0f, _rb.velocity.y); // 半空不漂移
                break;

            case NpcState.Run:
                // 追击：朝玩家直线跑；已在踢击距离内但踢还在冷却时原地站住（_runHold），
                // 避免把玩家一路顶走。半空不主动给速度，交给重力。
                if (grounded && !_runHold)
                    _rb.velocity = new Vector2(_npc.dir * CurrentRunSpeed, _rb.velocity.y);
                else
                    _rb.velocity = new Vector2(0f, _rb.velocity.y);
                break;

            case NpcState.Kick:
                // 三段式：地面蓄力(前摇)钉死不动 → 空中飞踢段水平突进(竖直交给重力弧线) → 落地后定住收招
                if (_kickTookOff && !_kickLanded)
                    _rb.velocity = new Vector2(_npc.dir * kickLungeSpeed, _rb.velocity.y);
                else
                    _rb.velocity = new Vector2(0f, _rb.velocity.y);
                break;

            case NpcState.Hurt:
                // ★ 受击期间故意不写 X 速度：让攻击方写入的击退初速真的把企鹅推出去
                //   （衰减交给 UpdateHurt，否则每帧归零就等于原地挨打、毫无击退感）
                break;

            default:
                // 待机/看玩家/战吼/催眠时不主动给速度，水平归零防止惯性滑走
                _rb.velocity = new Vector2(0f, _rb.velocity.y);
                break;
        }
    }

    private void Update()
    {
        // 兜底：不在飞踢状态还在闪光（受击 / 硬直打断），立刻收掉预警光
        if (_telegraph != null && _telegraph.IsPlaying && _state != NpcState.Kick) _telegraph.Stop();

        if (_kickCooldownTimer > 0f) _kickCooldownTimer -= Time.deltaTime;
        if (_turnCooldown > 0f) _turnCooldown -= Time.deltaTime;
        if (_hypnoCooldownTimer > 0f) _hypnoCooldownTimer -= Time.deltaTime;

        if (_pendingCollisionRestore) UpdatePendingCollisionRestore();

        RefreshPlayerStatus();

        switch (_state)
        {
            case NpcState.Kick:
                UpdateKick();
                return; // 飞踢期间不响应其他逻辑

            case NpcState.Roar:
                UpdateRoar();
                return; // 战吼期间不响应其他逻辑（动作不可打断，除再次受击）

            case NpcState.Hypno:
                UpdateHypno();
                return; // 催眠期间不响应其他逻辑

            case NpcState.Cry:
                UpdateCry();
                return; // 哭泣期间不响应其他逻辑（无敌帧，动作不可打断）

            case NpcState.Hurt:
                UpdateHurt();
                return; // 受击硬直期间不做任何决策，硬直结束才结算
        }

        // 玩家已经被同化成企鹅 → 企鹅「收工」：不再催眠、不再飞踢、不再追击，
        // 只保留巡逻/待机（让它继续在附近晃，比定住不动自然）。
        // 注意这里不 return，否则会卡在当前状态不动；只是跳过两个「发起攻击」的入口。
        bool playerPossessed = HypnoPossession.PlayerIsPossessed;

        if (!playerPossessed)
        {
            // 催眠判定：玩家血量低于阈值（概率）或玩家被击倒（必触发）
            if (TryEnterHypno()) return;

            UpdatePlayerInteraction();
        }

        switch (_state)
        {
            case NpcState.Idle: UpdateIdle(); break;
            case NpcState.Walk: UpdateWalk(); break;
            case NpcState.Look: UpdateLook(); break;
            case NpcState.Run: UpdateRun(); break;
        }
    }

    // ---------- 对外接口（CombatSimDebug / 后续战斗系统调用） ----------

    /// <summary>血量组件（同物体；数据不再放在 AI 里，方便换敌人复用）</summary>
    public EnemyHealth Health { get; private set; }

    /// <summary>最大血量（转发到 EnemyHealth，旧代码 p.maxHp 依然可用）</summary>
    public float maxHp { get { return Health != null ? Health.maxHp : 0f; } }

    /// <summary>当前血量（转发到 EnemyHealth，旧代码 p.hp 依然可用）</summary>
    public float hp { get { return Health != null ? Health.hp : 0f; } }

    /// <summary>血量比例 0~1</summary>
    public float Hp01 { get { return Health != null ? Health.Hp01 : 0f; } }

    /// <summary>当前状态名（调试 HUD 用）</summary>
    public string StateName => _state.ToString();

    /// <summary>当前动作（调试 HUD 用）</summary>
    public PenguinNPC.ActionId action => _npc != null ? _npc.action : PenguinNPC.ActionId.Idle1;

    /// <summary>是否已经战吼过</summary>
    public bool HasRoared => _hasRoared;

    /// <summary>是否已经哭泣过（悲伤 debuff 只放一次）</summary>
    public bool HasCried => _hasCried;

    /// <summary>当前是否在受击硬直中</summary>
    public bool IsHurting => _state == NpcState.Hurt;

    /// <summary>本次受击是否为重击（三段终结段 / 蓄力 ≥2s）</summary>
    public bool LastHurtWasHeavy => _hurtHeavy;

    /// <summary>
    /// 受击接口（兼容旧调用方 / 调试键）：转发到 EnemyHealth，由它扣血并广播事件。
    /// 真正的 AI 反应在 HandleHealthDamaged 里（战吼 / 受击反击）。
    /// </summary>
    public void TakeDamage(float dmg)
    {
        if (dmg <= 0f || Health == null) return;
        Health.ApplyDamage(dmg);
    }

    /// <summary>
    /// 受击反应（订阅 EnemyHealth.OnDamaged）—— 先有反应，再做决策。
    ///
    /// 旧行为是「挨打 → 立刻飞踢反击」，中间零帧反馈：玩家砍一刀，企鹅纹丝不动地踢回来。
    /// 现在改成三段：
    ///   ① 立刻播 Hurt 后仰（普通 1.0s / 重击 1.5s），期间不写速度，让击退惯性把身体推出去；
    ///   ② 硬直期间把「该不该哭 / 该不该吼」记下来（血量条件在这一刻判定，避免拖到硬直结束才判）；
    ///   ③ 硬直结束才执行决策，否则回 Idle，下一帧 UpdatePlayerInteraction 自动接回追击/飞踢。
    ///
    /// 注意：这里**不再扣血**，扣血是 EnemyHealth 的职责。
    /// </summary>
    private void HandleHealthDamaged(DamageInfo info, float hp01)
    {
        // 硬直条件在这一帧算好，等 Hurt 播完再用
        bool canCry  = !(_hasCried && cryOnceOnly) && hp01 <= cryHpThreshold && hp01 > 0f;
        bool canRoar = !(_hasRoared && roarOnceOnly) && hp01 <= roarHpThreshold;

        EnterHurt(info, canCry, canRoar);
    }

    /// <summary>死亡（订阅 EnemyHealth.OnDeath）：播倒地动画，播完才让 EnemyHealth 淡出/销毁。</summary>
    private void HandleHealthDeath()
    {
        if (_deathHandled) return;
        _deathHandled = true;

        if (_rb != null) _rb.velocity = Vector2.zero;
        _state = NpcState.Idle;
        RestoreCryVisual();   // 万一在哭泣中被强制击杀，别把冷色描边留给尸体

        // 倒地动作（终态，控制器里 Death_* 没有出边，播完保持最后一帧）
        if (_npc != null) _npc.SetAction(PenguinNPC.ActionId.Death);

        // 告诉 EnemyHealth：等我播完死亡动作再淡出（留一点余量给淡出重叠）
        if (Health != null)
            Health.SetDeathHold(Mathf.Max(0f, deathAnimDuration - 0.5f));

        enabled = false;   // 停 AI：不再追击/飞踢
    }

    /// <summary>EnemyHealth 死亡时会 SendMessage("OnEnemyDeath")，这里兜底</summary>
    private void OnEnemyDeath() { HandleHealthDeath(); }

    /// <summary>复位血量与「已战吼 / 已哭泣」标记（模拟 / 重生用）</summary>
    public void ResetCombat()
    {
        if (Health != null) Health.ResetFull();
        _hasRoared = false;
        _hasCried = false;
        _cryDebuffDone = false;
        RestoreCryVisual();
        _hypnoCooldownTimer = 0f;
        _hypnoRollTimer = 0f;

        // 受击残留：重生后不该继续吃上次的硬直/待决策
        _hurtHeavy = false;
        _hurtTimer = 0f;
        _hurtPendingCry = false;
        _hurtPendingRoar = false;
    }

    // ---------- 玩家互动 ----------

    /// <summary>
    /// 玩家互动入口：
    ///   进入 chaseRadius → 先「看」一眼（lookDuration），然后朝玩家奔跑追击；
    ///   追到 kickRadius（且冷却好、在地面）→ 飞踢；
    ///   玩家跑出 chaseRadius + chaseLoseExtra → 放弃追击，回到巡逻。
    /// </summary>
    private void UpdatePlayerInteraction()
    {
        if (_player == null) return;

        float dx = _player.position.x - transform.position.x;
        float dist = Mathf.Abs(dx);

        // 近距离 → 飞踢（冷却好 + 在地面），从任何非飞踢状态都能触发
        if (dist <= kickRadius && _kickCooldownTimer <= 0f && IsGrounded())
        {
            EnterKick(dx);
            return;
        }

        bool inChase = dist <= chaseRadius;
        if (inChase)
        {
            // 刚进入视野的那一瞬间先愣一下，再转入追击（沿用原有边沿触发逻辑）
            if (!_playerWasInLook && _state != NpcState.Look && _state != NpcState.Run)
                EnterLook(dx);
            else if (_state != NpcState.Look && _state != NpcState.Run)
                EnterRun();
        }
        else if (_state == NpcState.Run && dist > chaseRadius + chaseLoseExtra)
        {
            Log("玩家跑出追击范围 → 放弃追击");
            EnterIdle();
        }

        _playerWasInLook = inChase;
    }

    /// <summary>
    /// 受击反击：立刻朝玩家飞踢（旧行为，保留给「没到战吼阈值」的受击）。
    /// 现在正式入口是 TakeDamage(dmg)：先判战吼，不满足才落到这里。
    /// </summary>
    public void OnHit()
    {
        if (_state == NpcState.Kick) return; // 正在踢则不重复
        if (_player == null)
        {
            var playerGo = GameObject.FindGameObjectWithTag("Player");
            _player = playerGo ? playerGo.transform : null;
            if (_player == null) return;
        }
        EnterKick(_player.position.x - transform.position.x);
    }

    // ---------- Look（看玩家） ----------

    private void EnterLook(float dx)
    {
        _state = NpcState.Look;
        _stateTimer = 0f;
        _idle2Playing = false;
        _contactBlocked = false;
        if (Mathf.Abs(dx) > 0.05f)
            _npc.SetDir(dx > 0 ? 1 : -1);
        _npc.SetAction(PenguinNPC.ActionId.Alert);   // 疑虑甩头（24 帧 @15fps = 1.6s，lookDuration 对齐）
    }

    private void UpdateLook()
    {
        _stateTimer += Time.deltaTime;

        // 持续面向玩家（玩家可能绕到另一侧）
        if (_player != null)
        {
            float dx = _player.position.x - transform.position.x;
            if (Mathf.Abs(dx) > 0.05f && _npc.dir != (dx > 0 ? 1 : -1))
                _npc.SetDir(dx > 0 ? 1 : -1);
        }

        if (_stateTimer >= lookDuration)
        {
            // 看完了：玩家还在视野内 → 转入追击；已经走远 → 继续巡逻
            if (_player != null &&
                Mathf.Abs(_player.position.x - transform.position.x) <= chaseRadius)
                EnterRun();
            else
                EnterWalk();
        }
    }

    // ---------- Run（奔跑追击） ----------

    private float CurrentRunSpeed => runSpeed * (_hasRoared ? Mathf.Max(0.1f, roarSpeedMul) : 1f);

    private void EnterRun()
    {
        _state = NpcState.Run;
        _stateTimer = 0f;
        _idle2Playing = false;
        _contactBlocked = false;
        _runHold = false;
        _wasRunHold = false;
        _stuckTime = 0f;
        _lastWalkX = transform.position.x;
        _blockedLeft = _blockedRight = false;
        _blockedAnchorX = transform.position.x;
        Log($"{Time.frameCount} EnterRun");
        _npc.SetAction(PenguinNPC.ActionId.Run);
    }

    private void UpdateRun()
    {
        if (_player == null) { EnterIdle(); return; }

        float dx = _player.position.x - transform.position.x;
        float dist = Mathf.Abs(dx);

        // 站住等踢的判定距离必须【小于】kickRadius。
        // 2026-10-17 修复：原来写的是 kickRadius * 1.05（2.31），而踢的触发条件是 dist <= kickRadius（2.20），
        // 于是企鹅跑到 2.31 就原地站住 —— 永远差 0.11 进不了踢击范围，只能等玩家自己走过来才踢。
        // 现在改成在踢击范围【内侧】才站住：跑到 2.09 停下，冷却一好
        // UpdatePlayerInteraction 那边就会因为 dist <= kickRadius 直接进 Kick。
        _runHold = dist <= kickRadius * 0.95f;

        // 站住等冷却的时间不计入「追击超时」，否则每 8 秒会假超时回一次待机
        if (!_runHold) _stateTimer += Time.deltaTime;

        // 站住等踢时不要继续播跑步循环（原地跑步看起来就像"卡住了"），切成待机；
        // 只在切换的那一帧改动画，别每帧 SetAction。
        if (_runHold != _wasRunHold)
        {
            _wasRunHold = _runHold;
            _npc.SetAction(_runHold ? PenguinNPC.ActionId.Idle1 : PenguinNPC.ActionId.Run);
        }

        // 一直朝玩家
        if (Mathf.Abs(dx) > 0.05f)
        {
            int want = dx > 0 ? 1 : -1;
            if (_npc.dir != want) _npc.SetDir(want);
        }

        // 走不通（撞墙 / 平台边缘）：不做寻路，直接放弃追击回待机
        if (!_runHold && IsGrounded() && BlockedOrCliff(_npc.dir))
        {
            Log($"{Time.frameCount} 追击被挡（dir={_npc.dir}）→ 回待机");
            EnterIdle();
            return;
        }

        // 兜底：追太久也没追上（例如玩家在无法到达的高处）→ 回待机
        if (_stateTimer >= 8f)
        {
            Log($"{Time.frameCount} 追击超时 → 回待机");
            EnterIdle();
        }
    }

    // ---------- Roar（战吼） ----------

    /// <summary>
    /// 战吼：受击时若血量已低于阈值且还没吼过 → 站住吼一次（只一次）。
    /// 从飞踢中被战吼打断时先 EndKick 收招（恢复重力 + 延后恢复与玩家的碰撞）。
    /// 之后「加 buff」的挂点：roarSpeedMul（追击速度）、以及以后要加的攻击力/减伤，都在这里接。
    /// </summary>
    private void EnterRoar()
    {
        if (_state == NpcState.Kick) EndKick();

        _state = NpcState.Roar;
        _stateTimer = 0f;
        _hasRoared = true;
        _idle2Playing = false;
        _contactBlocked = false;
        _runHold = false;

        if (_player != null)
        {
            float dx = _player.position.x - transform.position.x;
            if (Mathf.Abs(dx) > 0.05f) _npc.SetDir(dx > 0 ? 1 : -1);
        }
        _npc.SetAction(PenguinNPC.ActionId.Roar);
        Log($"{Time.frameCount} EnterRoar  HP={hp:0}/{maxHp:0} ({Hp01 * 100f:0}%)");
    }

    private void UpdateRoar()
    {
        _stateTimer += Time.deltaTime;
        if (_stateTimer >= roarDuration)
        {
            Log($"{Time.frameCount} 战吼结束 → 回到交战流程");
            EnterIdle(); // 下一帧 UpdatePlayerInteraction 会把玩家在范围内的情况接回 Run / Kick
        }
    }

    // ---------- Hypno（催眠） ----------

    private void RefreshPlayerStatus()
    {
        if (_playerStatus == null)
        {
            if (_player == null)
            {
                var go = GameObject.FindGameObjectWithTag("Player");
                _player = go ? go.transform : null;
            }
            if (_player != null) _playerStatus = _player.GetComponent<PlayerStatusSim>();
        }

        if (_playerStatus != null)
        {
            _playerHp01 = _playerStatus.Hp01;
        }
        else
        {
            // 主角没有状态组件 → 视为「健康」，即永不触发概率催眠（击倒事件也无从订阅）
            _playerHp01 = 1f;
        }
    }

    /// <summary>
    /// 催眠判定：
    ///   ① 玩家被击倒 → 必定触发（由 OnKnockdown 事件挂起，不受冷却限制；若此时正在踢/吼，
    ///      等那段动作收招后立刻放）;
    ///   ② 玩家血量 &lt; hypnoPlayerHpThreshold → 每 hypnoCheckInterval 秒掷一次 hypnoChance；
    ///   ③ 一次催眠结束后的 hypnoCooldown 内不再触发概率催眠。
    /// 返回 true 表示本帧已进入催眠（调用方应中断后续逻辑）。
    /// </summary>
    private bool TryEnterHypno()
    {
        if (_state == NpcState.Hypno) return false;

        // ① 玩家被击倒：必定触发（事件挂起 → 当前动作收招后立刻放）
        if (_hypnoPending)
        {
            _hypnoPending = false;
            EnterHypno("玩家被击倒 → 必定催眠");
            return true;
        }

        // ③ 冷却中
        if (_hypnoCooldownTimer > 0f) return false;

        // ② 玩家血量低于阈值：按间隔掷骰
        if (_playerHp01 >= hypnoPlayerHpThreshold) { _hypnoRollTimer = 0f; return false; }

        _hypnoRollTimer -= Time.deltaTime;
        if (_hypnoRollTimer > 0f) return false;
        _hypnoRollTimer = Mathf.Max(0.1f, hypnoCheckInterval);

        if (Random.value < hypnoChance)
        {
            EnterHypno($"玩家血量 {_playerHp01 * 100f:0}% < {hypnoPlayerHpThreshold * 100f:0}% → 概率催眠命中");
            return true;
        }
        return false;
    }

    private void EnterHypno(string reason)
    {
        if (_state == NpcState.Kick) EndKick();

        _state = NpcState.Hypno;
        _stateTimer = 0f;
        _idle2Playing = false;
        _contactBlocked = false;
        _runHold = false;

        if (_player != null)
        {
            float dx = _player.position.x - transform.position.x;
            if (Mathf.Abs(dx) > 0.05f) _npc.SetDir(dx > 0 ? 1 : -1);
        }
        _npc.SetAction(PenguinNPC.ActionId.Hypno);

        // 催眠真正生效（2026-10-22 修）：之前这里只播动画，玩家照常移动输出，
        // 等于企鹅自己僵直 5 秒当靶子。现在把控制交给 PlayerStatusSim：
        // 期间玩家不能走/跳/攻击，但可以用闪避挣脱（控制类效果留反制手段）。
        RefreshPlayerStatus();
        if (_playerStatus != null) _playerStatus.ApplyDaze(hypnoEffectDuration);
        else Log("催眠未能生效：玩家身上没有 PlayerStatusSim");

        StartHypnoAnimSpeed();
        Log($"{Time.frameCount} EnterHypno（{reason}）失控 {hypnoEffectDuration:0.##}s");
    }

    private void UpdateHypno()
    {
        _stateTimer += Time.deltaTime;
        // 用「控制时长」而不是动画长度做结束条件：动画按 hypnoDuration/hypnoEffectDuration
        // 加速播放，两者正好同时结束，不会留下「控完了还在演 2.5 秒」的空窗
        if (_stateTimer >= hypnoEffectDuration)
        {
            _hypnoCooldownTimer = Mathf.Max(0f, hypnoCooldown);
            Log($"{Time.frameCount} 催眠结束 → 冷却 {hypnoCooldown:0.#}s");
            EnterIdle();
        }
    }

    /// <summary>
    /// 催眠动画加速：动画 75 帧 @15fps = 5s，控制只要 2.5s，按 2x 播完。
    /// 用协程盯着 _state，一离开 Hypno 立刻恢复 1x —— 不能直接改 Animator.speed 就撒手，
    /// 否则被受击/死亡打断后企鹅所有动作都会加速。
    /// </summary>
    private void StartHypnoAnimSpeed()
    {
        if (_hypnoSpeedCo != null) StopCoroutine(_hypnoSpeedCo);
        _hypnoSpeedCo = StartCoroutine(HypnoAnimSpeedRoutine());
    }

    private IEnumerator HypnoAnimSpeedRoutine()
    {
        Animator an = GetComponent<Animator>();
        if (an == null) { _hypnoSpeedCo = null; yield break; }
        float target = Mathf.Clamp(hypnoDuration / Mathf.Max(0.1f, hypnoEffectDuration), 1f, 3f);
        an.speed = target;
        while (_state == NpcState.Hypno) yield return null;
        an.speed = 1f;
        _hypnoSpeedCo = null;
    }

    // ---------- Hurt（受击 · 普通与重击共用一套精灵图） ----------

    /// <summary>
    /// 进入受击硬直。**普通受击与重击击退共用 `Hurt` 这一套精灵图**，差别只在：
    ///   · 硬直时长：普通 hurtDuration(1.0s) / 重击 hurtHeavyDuration(1.5s)
    ///   · 击退初速：由攻击方写进 Rigidbody2D（重击那边会乘 heavyKnockbackMul）
    ///   · Hurt 期间 FixedUpdate 不写 X 速度 → 这段初速真的会把企鹅推出去
    ///
    /// 重播保护：连段每一下都会触发受击，若每次都从头播动画会卡在第 1 帧，
    /// 所以「刚进 Hurt 的 hurtReplayGuard 内 + 这次不是重击」只刷新硬直、不重播。
    /// </summary>
    private void EnterHurt(DamageInfo info, bool pendingCry, bool pendingRoar)
    {
        if (_state == NpcState.Hurt && !info.heavy && _stateTimer < hurtReplayGuard)
        {
            // 用本次判定覆盖而不是 |=：血量只会更低，以最新一帧的条件为准，
            // 也避免上一轮残留的 true 把这一轮又带进 Cry
            _hurtPendingCry = pendingCry;
            _hurtPendingRoar = pendingRoar;
            return;
        }

        if (_state == NpcState.Kick) EndKick();
        if (_state == NpcState.Hypno)
            _hypnoCooldownTimer = Mathf.Max(_hypnoCooldownTimer, hypnoCooldown);

        _state = NpcState.Hurt;
        _stateTimer = 0f;
        _hurtHeavy = info.heavy;
        _hurtTimer = info.heavy ? hurtHeavyDuration : hurtDuration;
        _hurtPendingCry = pendingCry;
        _hurtPendingRoar = pendingRoar;
        _idle2Playing = false;
        _contactBlocked = false;
        _runHold = false;

        _npc.SetAction(PenguinNPC.ActionId.Hurt);
        // 朝向不主动改：保持挨打前的朝向，被打飞时突然转身反而怪

        Log($"{Time.frameCount} EnterHurt{(info.heavy ? "（重击）" : "")}  硬直 {_hurtTimer:0.00}s  击退 {info.knockback.x:0.0}");
    }

    private void UpdateHurt()
    {
        _stateTimer += Time.deltaTime;

        // 击退惯性衰减（FixedUpdate 在 Hurt 分支不写 X 速度）
        if (_rb != null)
        {
            Vector2 v = _rb.velocity;
            v.x *= Mathf.Exp(-Mathf.Max(0.1f, hurtDecel) * Time.deltaTime);
            if (Mathf.Abs(v.x) < 0.05f) v.x = 0f;
            _rb.velocity = v;
        }

        if (_stateTimer >= _hurtTimer)
        {
            // 硬直结束才执行受击那一刻记下的决策；这里再做一次「是否还该触发」的复核，
            // 并在消费后清零 —— 否则残留的 true 会在下一次硬直结束时重复放技能
            bool wantCry  = _hurtPendingCry  && !(_hasCried && cryOnceOnly);
            bool wantRoar = _hurtPendingRoar && !(_hasRoared && roarOnceOnly);
            _hurtPendingCry = false;
            _hurtPendingRoar = false;

            if (wantCry)  { EnterCry();  return; }
            if (wantRoar) { EnterRoar(); return; }
            EnterIdle();
        }
    }

    // ---------- Cry（哭泣 · 对玩家释放悲伤情绪，减攻击力 debuff） ----------

    /// <summary>
    /// 哭泣触发：**残血反打**。血量跌破 cryHpThreshold（默认 30%）时被受击事件叫起来。
    ///
    /// 三个要点：
    ///   ① 无敌帧：进入瞬间就用 EnemyHealth.SetInvincibleFor 覆盖整段动作
    ///      （cryDuration + cryInvinciblePad），期间玩家打过来只会得到 Dodged，
    ///      轻攻击那边也不会结算击退 —— 「放技能的无敌（霸体）」而不是「挨打不掉血但被打断」。
    ///   ② debuff 结算点：cryDebuffTime 那一帧（动画情绪最满的地方）给 cryRadius 内的玩家
    ///      挂 PlayerStatusSim.ApplyAttackDown(cryAttackMul, cryDebuffDuration)。
    ///   ③ 收招：Cry 状态不可打断，播完回 EnterIdle，下一帧 UpdatePlayerInteraction 自动接回
    ///      追击 / 飞踢流程；如果是从 Kick 中被打断的，先 EndKick 收招（恢复重力与碰撞）。
    /// </summary>
    private void EnterCry()
    {
        if (_state == NpcState.Kick) EndKick();
        if (_state == NpcState.Hypno)
            _hypnoCooldownTimer = Mathf.Max(_hypnoCooldownTimer, hypnoCooldown); // 催眠被打断也算放过了

        _state = NpcState.Cry;
        _stateTimer = 0f;
        _hasCried = true;
        _cryDebuffDone = false;
        _idle2Playing = false;
        _contactBlocked = false;
        _runHold = false;

        if (_player != null)
        {
            float dx = _player.position.x - transform.position.x;
            if (Mathf.Abs(dx) > 0.05f) _npc.SetDir(dx > 0 ? 1 : -1);   // 朝着玩家哭
        }
        _npc.SetAction(PenguinNPC.ActionId.Cry);

        // 整段动作无敌（含收招余量）
        if (Health != null) Health.SetInvincibleFor(cryDuration + Mathf.Max(0f, cryInvinciblePad));

        Log($"{Time.frameCount} EnterCry  HP={hp:0}/{maxHp:0} ({Hp01 * 100f:0}%)  无敌 {cryDuration + cryInvinciblePad:0.00}s");
    }

    private void UpdateCry()
    {
        _stateTimer += Time.deltaTime;

        // 无敌期的冷色描边：让玩家一眼看出「现在打不动」
        if (_sr != null && !_cryDebuffDone)
        {
            float p = 0.5f + 0.5f * Mathf.Sin(Time.time * 10f);
            _sr.color = Color.Lerp(_srBaseColor, new Color(0.62f, 0.72f, 1f, _srBaseColor.a), 0.30f + 0.25f * p);
        }

        // 悲伤落下：到点结算一次 debuff
        if (!_cryDebuffDone && _stateTimer >= Mathf.Max(0f, cryDebuffTime))
        {
            _cryDebuffDone = true;
            RestoreCryVisual();
            ApplyCryDebuff();
        }

        if (_stateTimer >= cryDuration)
        {
            RestoreCryVisual();
            Log($"{Time.frameCount} 哭泣结束 → 回到交战流程");
            EnterIdle();
        }
    }

    /// <summary>
    /// 「悲伤」叠到玩家身上：只按水平距离判定（ACT 里跳跃躲 debuff 太苛刻，先不做高度）。
    /// 玩家不在范围内 / 没有 PlayerStatusSim（纯演示场景）→ 什么都不做。
    /// </summary>
    private void ApplyCryDebuff()
    {
        if (_player == null) return;

        float dist = Mathf.Abs(_player.position.x - transform.position.x);
        if (dist > cryRadius)
        {
            Log($"悲伤 debuff 未命中：玩家距离 {dist:0.0} > {cryRadius:0.0}");
            return;
        }

        if (_playerStatus == null) _playerStatus = _player.GetComponent<PlayerStatusSim>();
        if (_playerStatus == null) return;

        _playerStatus.ApplyAttackDown(cryAttackMul, cryDebuffDuration);
        Log($"{Time.frameCount} 悲伤 debuff 命中玩家：攻击力 ×{cryAttackMul:0.##}，持续 {cryDebuffDuration:0.#}s（距离 {dist:0.0}）");
    }

    private void RestoreCryVisual()
    {
        if (_sr != null) _sr.color = _srBaseColor;
    }

    // ---------- Kick ----------

    /// <summary>
    /// 飞踢命中玩家 → 走正式伤害入口。
    /// 旧实现是 `hero.PlayHeavyHit()`，而 HeroController 在场景里是禁用状态，
    /// 所以玩家既不掉血也不播受击动作（等于挨了打没反应）。现在统一到
    /// PlayerStatusSim.TakeDamage(DamageInfo)，无敌帧 / 击退 / 硬直 / 死亡都由它负责。
    /// </summary>
    private void ApplyKickDamageToPlayer()
    {
        if (_player == null) return;
        if (_playerStatus == null) _playerStatus = _player.GetComponent<PlayerStatusSim>();
        if (_playerStatus == null) return;

        int dirSign = _player.position.x >= transform.position.x ? 1 : -1;
        float dmg = kickDamage * (_hasRoared ? Mathf.Max(1f, roarDamageMul) : 1f);
        // 飞踢是企鹅的「特殊技能」（冲刺 + 整个人撞上来），卡肉要给足，
        // 否则玩家只看到自己掉了血却没有被踹飞的实感。
        DamageInfo info = DamageInfo.Basic(dmg, dirSign, 3.5f, 2.5f, kickHitstop);
        info.source = gameObject;

        DamageResult r = _playerStatus.TakeDamage(info);
        if (r == DamageResult.Dodged) Log("飞踢被无敌帧/闪避挡下");
        else if (r != DamageResult.Ignored) Log($"飞踢命中玩家 -{dmg:0}（剩余 {_playerStatus.hp:0}/{_playerStatus.maxHp:0}）");
    }

    private void EnterKick(float dx)
    {
        _state = NpcState.Kick;
        _stateTimer = 0f;
        _kickCooldownTimer = kickCooldown;
        _kickHitDone = false;
        _kickTookOff = false;
        _kickLanded = false;
        _idle2Playing = false;
        _contactBlocked = false;
        _pendingCollisionRestore = false;   // 新一次飞踢接管碰撞开关，别让延迟恢复把碰撞打开
        _npc.SetDir(dx >= 0 ? 1 : -1);
        _npc.SetAction(PenguinNPC.ActionId.Kick);

        // 通知玩家「这一脚还有多久到」→ 让 PlayerController 的完美闪避判定生效
        if (_player != null)
        {
            var pcCtrl = _player.GetComponent<PlayerController>();
            // 带攻击来源位置：远处起脚不该喂出完美闪避窗口（PlayerController 会按距离门槛过滤）
            Vector3 kickSource = _npc != null ? _npc.transform.position : transform.position;
            if (pcCtrl != null) pcCtrl.RegisterIncomingAttack(kickTakeoffTime + 0.12f, kickSource);
        }

        // 飞踢前摇预警：红光（重攻击）。时长 = 到起跳的时间，起跳瞬间收光。
        // 传朝向：企鹅同样是「左右两套预翻转精灵表」，锚点要靠 dir 镜像
        if (_telegraph != null) _telegraph.Begin(kickTakeoffTime + 0.12f, true, _npc != null ? _npc.dir : 0);

        // 飞踢穿越玩家：暂时关闭与玩家所有碰撞体（保留与地面碰撞，不会穿地板）
        if (_player != null)
        {
            _playerColliders = _player.GetComponentsInChildren<Collider2D>(true);
            BoxCollider2D self = _col;
            foreach (var pc in _playerColliders)
                if (pc != null) Physics2D.IgnoreCollision(self, pc, true);
        }
        // 注意：前摇期间不加任何速度、不改重力 —— 蓄力钉在地面，起跳在 UpdateKick 到时刻触发
    }

    private void UpdateKick()
    {
        _stateTimer += Time.deltaTime;

        // ---- 起跳：前摇结束瞬间给向上初速度 + 临时减小重力 → 空中弧线 ----
        if (!_kickTookOff && _stateTimer >= kickTakeoffTime)
        {
            _kickTookOff = true;
            if (_telegraph != null) _telegraph.Stop();   // 起跳 = 已经打出去，收光
            // 由帧间隔反推重力：空中时间 T = 2*v0/g → g = 2*v0/T，保证动画落地帧恰好落地
            float airTime = Mathf.Max(0.05f, kickLandTime - kickTakeoffTime);
            _rb.gravityScale = 2f * kickJumpVelocity / (9.81f * airTime);
            _rb.velocity = new Vector2(_npc.dir * kickLungeSpeed, kickJumpVelocity);

            // 地面速度线：在这一刻生成，之后世界 Y 锁死在地面（不随企鹅升空）
            SpawnKickSpeedLine(airTime);
        }

        // ---- 空中段：命中判定 + 落地检测 ----
        if (_kickTookOff && !_kickLanded)
        {
            // 命中判定：空中段内与玩家水平距离足够近 → 玩家播重击受击动作（每次飞踢只结算一次）
            if (!_kickHitDone && _player != null)
            {
                float dist = Mathf.Abs(_player.position.x - transform.position.x);
                if (dist <= kickHitRange)
                {
                    _kickHitDone = true;
                    ApplyKickDamageToPlayer();
                }
            }

            // 落地：到达动画落地帧，或物理上已踩回地面（下落中脚下探测器命中）
            if (_stateTimer >= kickLandTime || (_rb.velocity.y <= 0f && IsGrounded()))
            {
                _kickLanded = true;
                _rb.gravityScale = _baseGravityScale;
            }
        }

        if (_stateTimer >= kickDuration)
        {
            EndKick();
            EnterIdle(); // 收招回待机；玩家仍在范围内时下一帧 UpdatePlayerInteraction 会转向玩家
        }
    }

    /// <summary>
    /// 起跳瞬间生成「地面速度线」特效。
    ///
    /// 关键：实例**不挂到 NPC 下**（SetParent(null)）。原画 #17~#29 的绿线本来是格子内的
    /// 像素，随 transform 一起飞；KickSpeedLineFx 会把它的世界 Y 锁死在生成位置（= 起跳时的
    /// 地面高度），只在 X 上跟随本 NPC —— 于是绿线留在贴地的位置滑行，不会跟着企鹅升空。
    ///
    /// 尺寸：与企鹅精灵用同一份缩放（lossyScale），因为两张表 PPU / pivot 完全一致，
    ///       这样特效和原画里的位置逐像素对齐。
    /// 排序：沿用企鹅的 sortingLayer / order，保证与本体同一个渲染层级。
    /// </summary>
    private void SpawnKickSpeedLine(float airTime)
    {
        if (kickSpeedLinePrefab == null) return;      // 未配置则不出特效
        if (_kickFx != null) Destroy(_kickFx);        // 防御：上一次没回收干净

        _kickFx = Instantiate(kickSpeedLinePrefab, transform.position, Quaternion.identity);
        _kickFx.name = "KickSpeedLine(Clone)";
        _kickFx.transform.SetParent(null, true);      // ★ 必须在场景根节点，不能跟着 NPC 走
        Vector3 ls = transform.lossyScale;
        _kickFx.transform.localScale = new Vector3(ls.x, ls.y, ls.z);

        SpriteRenderer self = GetComponent<SpriteRenderer>();
        SpriteRenderer fxSr = _kickFx.GetComponent<SpriteRenderer>();
        if (self != null && fxSr != null)
        {
            fxSr.sortingLayerID = self.sortingLayerID;
            fxSr.sortingOrder = self.sortingOrder;
        }

        KickSpeedLineFx fx = _kickFx.GetComponent<KickSpeedLineFx>();
        if (fx != null) fx.Setup(_npc.dir, transform, 0f, airTime);

        // 兜底回收：即使特效组件没跑到销毁分支（被禁用/异常），也不会留下野对象
        Destroy(_kickFx, airTime + 0.2f);
    }

    /// <summary>
    /// 飞踢收招：恢复正常重力，并把"恢复与玩家的碰撞"延后到两者不再重叠时。
    /// 直接在重叠状态下恢复碰撞，Physics2D 的解算会把玩家（或自己）挤开 ——
    /// 之前实测会把 Hero 顶到栅栏上。这里改为等分开后再恢复，最多等 kickCollisionRestoreTimeout 秒。
    /// </summary>
    private void EndKick()
    {
        _rb.gravityScale = _baseGravityScale;

        if (_playerColliders != null && _playerColliders.Length > 0)
        {
            _pendingCollisionRestore = true;
            _restoreTimer = 0f;
        }
    }

    private void UpdatePendingCollisionRestore()
    {
        if (_playerColliders == null) { _pendingCollisionRestore = false; return; }

        _restoreTimer += Time.deltaTime;

        bool overlapping = false;
        Bounds self = _col.bounds;
        foreach (var pc in _playerColliders)
        {
            if (pc == null || !pc.enabled) continue;
            Bounds ob = pc.bounds;
            ob.Expand(-0.1f);                 // 收缩后再判交叠：真正插进去了才算
            if (self.Intersects(ob)) { overlapping = true; break; }
        }

        // 已分开 → 立刻恢复；否则等超时强制恢复，避免永久穿透
        if (!overlapping || _restoreTimer >= kickCollisionRestoreTimeout)
            RestoreKickCollision();
    }

    /// <summary>恢复玩家碰撞（飞踢彻底结束后调用）</summary>
    private void RestoreKickCollision()
    {
        if (_playerColliders != null)
        {
            foreach (var pc in _playerColliders)
                if (pc != null) Physics2D.IgnoreCollision(_col, pc, false);
            _playerColliders = null;
        }
        _pendingCollisionRestore = false;
        _restoreTimer = 0f;
    }

    // ---------- Idle ----------

    private void EnterIdle()
    {
        _state = NpcState.Idle;
        _stateDuration = Random.Range(idleDurationMin, idleDurationMax);
        _stateTimer = 0f;
        _idle2Playing = false;
        _idle2Timer = 0f;
        _idle2CheckCooldown = 0f;
        _contactBlocked = false;
        _runHold = false;
        Log($"{Time.frameCount} EnterIdle");
        _npc.SetAction(PenguinNPC.ActionId.Idle1);
    }

    private void UpdateIdle()
    {
        _stateTimer += Time.deltaTime;

        // Idle2：Idle1 播过 idle2Delay 秒后，每秒掷一次概率，命中则播一段 Idle2
        if (!_idle2Playing)
        {
            if (_stateTimer >= idle2Delay)
            {
                _idle2CheckCooldown -= Time.deltaTime;
                if (_idle2CheckCooldown <= 0f)
                {
                    _idle2CheckCooldown = 1f;
                    if (Random.value < idle2Chance)
                    {
                        _idle2Playing = true;
                        _idle2Timer = 0f;
                        _npc.SetAction(PenguinNPC.ActionId.Idle2);
                    }
                }
            }
        }
        else
        {
            _idle2Timer += Time.deltaTime;
            if (_idle2Timer >= idle2Duration)
            {
                _idle2Playing = false;
                _npc.SetAction(PenguinNPC.ActionId.Idle1);
            }
        }

        // 待机计时结束 → 继续巡逻（看玩家由 Look 状态单独处理，不会卡住巡逻）
        if (_stateTimer >= _stateDuration)
            EnterWalk();
    }

    // ---------- Walk ----------

    private void EnterWalk()
    {
        _state = NpcState.Walk;
        _stateDuration = walkDurationMax;
        _stateTimer = 0f;
        _stuckTime = 0f;
        _lastWalkX = transform.position.x;
        _blockedAnchorX = transform.position.x;
        _blockedLeft = false;
        _blockedRight = false;
        _contactBlocked = false;

        // 朝剩余巡逻空间更大的一侧走（左右来回巡逻）；若该方向撞墙/悬崖则换另一边
        float roomRight = (_spawnX + patrolHalfRange) - transform.position.x;
        float roomLeft = transform.position.x - (_spawnX - patrolHalfRange);
        int dir = roomRight >= roomLeft ? 1 : -1;
        if (BlockedOrCliff(dir))
            dir = -dir;
        _npc.SetDir(dir);
        _npc.SetAction(PenguinNPC.ActionId.Walk);
    }

    private void UpdateWalk()
    {
        _stateTimer += Time.deltaTime;
        if (_stateTimer >= _stateDuration)
        {
            EnterIdle();
            return;
        }

        int dir = _npc.dir;

        // ---- 停滞检测：行走状态但位置几乎没动 → 认为被卡住 ----
        if (Mathf.Abs(transform.position.x - _lastWalkX) < stuckMoveEpsilon)
        {
            _stuckTime += Time.deltaTime;
        }
        else
        {
            _stuckTime = 0f;
            _lastWalkX = transform.position.x;
            // 已经走远 → 之前"这个方向走不通"的结论作废
            if (Mathf.Abs(transform.position.x - _blockedAnchorX) >= blockedResetDistance)
                _blockedLeft = _blockedRight = false;
        }

        // ---- 被卡优先处理：先原地掉头重试（真正绕开），左右都不通才回待机 ----
        if (_stuckTime >= stuckStallTime || _contactBlocked)
        {
            OnBlocked(dir);
            return;
        }

        // 掉头判断（带防抖间隔，防止在障碍物/边界前原地抖动）
        if (_turnCooldown > 0f) return;

        // 走出巡逻半径 → 掉头（形成左右来回的固定巡逻路线）
        if ((dir > 0 && transform.position.x >= _spawnX + patrolHalfRange) ||
            (dir < 0 && transform.position.x <= _spawnX - patrolHalfRange))
        {
            TurnAround();
            return;
        }

        // 撞墙或到平台边缘 → 掉头
        if (BlockedOrCliff(dir))
            TurnAround();
    }

    private void TurnAround()
    {
        _npc.SetDir(-_npc.dir);
        _turnCooldown = turnDebounce;
        _stuckTime = 0f;
        _lastWalkX = transform.position.x;
        _contactBlocked = false;
    }

    /// <summary>
    /// 被挡住时的恢复策略：
    ///   ① 第一次 → 原位掉头，继续走（不回待机，巡逻不中断）；
    ///   ② 反方向也被证实走不通 → 回待机（真正无路可走的兜底）。
    /// 与旧的"卡 1 秒就 EnterIdle"相比，卡住不再是死路，而是变成一次掉头。
    /// </summary>
    private void OnBlocked(int dir)
    {
        MarkBlocked(dir);
        _contactBlocked = false;
        _stuckTime = 0f;
        _lastWalkX = transform.position.x;

        int other = -dir;
        if (!IsBlocked(other))
        {
            _npc.SetDir(other);
            _turnCooldown = turnDebounce * 2f;
            Log($"方向 {dir} 被卡 → 掉头重试 {other}（x={transform.position.x:0.000}）");
        }
        else
        {
            Log($"左右都走不通（x={transform.position.x:0.000}）→ 回待机");
            EnterIdle();
        }
    }

    private bool IsBlocked(int d)
    {
        if (d < 0) return _blockedLeft;
        if (d > 0) return _blockedRight;
        return true;
    }

    private void MarkBlocked(int d)
    {
        if (d < 0) _blockedLeft = true;
        else if (d > 0) _blockedRight = true;
        _blockedAnchorX = transform.position.x;
    }

    // ---------- 接触式阻塞检测 ----------

    /// <summary>
    /// 射线探墙会漏掉 TilemapCollider2D 接缝那种"幽灵顶点/斜边"接触（法线带斜向水平分量），
    /// 这里直接读接触点法线：法线由对方指向我方，若其水平分量与行进方向相反且足够大，
    /// 就认为该方向被挡住（交给 OnBlocked 掉头）。站着不动踩在地面上时法线是 (0,1)，不会误判。
    /// </summary>
    private void OnCollisionStay2D(Collision2D collision)
    {
        if (_state != NpcState.Walk) return;
        int dir = _npc.dir;
        if (dir == 0) return;

        int count = collision.contactCount;
        for (int i = 0; i < count; i++)
        {
            Vector2 normal = collision.GetContact(i).normal;
            if (normal.x * -dir >= contactBlockThreshold)
            {
                _contactBlocked = true;
                return;
            }
        }
    }

    // ---------- 探测 ----------

    /// <summary>
    /// 脚下是否有地面。
    /// 关键点：本工程 Physics2D 打开了 QueriesStartInColliders，射线起点若落在自身碰撞体内会命中自己。
    /// 旧实现起点取 b.min.y + 0.05f（在碰撞盒内部）且 groundMask 是 Everything，于是永远返回 true。
    /// 现在起点下移到碰撞盒底边【下方】footProbeStart，且只探 groundMask（默认仅 Ground 图层）。
    /// </summary>
    private bool IsGrounded()
    {
        Bounds b = _col.bounds;
        Vector2 origin = new Vector2(b.center.x, b.min.y - footProbeStart);
        RaycastHit2D hit = Physics2D.Raycast(origin, Vector2.down, footProbeLength + footProbeStart, groundMask);
        return hit.collider != null;
    }

    /// <summary>dir 方向上是否撞墙或踩空（用于掉头判断）</summary>
    private bool BlockedOrCliff(int dir)
    {
        if (dir == 0) return false;
        Bounds b = _col.bounds;

        // 墙壁探测：身前中线略偏下，水平打射线
        Vector2 wallOrigin = new Vector2(
            b.center.x + Mathf.Sign(dir) * (b.extents.x + 0.05f), b.min.y + b.size.y * 0.25f);
        if (Physics2D.Raycast(wallOrigin, new Vector2(dir, 0f), wallProbeLength, groundMask))
            return true;

        // 悬崖探测：脚前缘向下打射线，落空即悬崖
        float footY = b.min.y - footProbeStart;
        Vector2 frontFoot = new Vector2(
            b.center.x + Mathf.Sign(dir) * (b.extents.x + edgeProbeForward), footY);
        return Physics2D.Raycast(frontFoot, Vector2.down, groundProbeLength, groundMask).collider == null;
    }

    [System.Diagnostics.Conditional("UNITY_EDITOR")]
    private void Log(string msg)
    {
        if (debugLog) Debug.Log("[PenguinNPC] " + msg, this);
    }

#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        var col = GetComponent<BoxCollider2D>();
        if (col == null) return;
        Bounds b = col.bounds;

        // 发现 / 飞踢半径
        Gizmos.color = new Color(0f, 1f, 1f, 0.35f);
        Gizmos.DrawWireSphere(transform.position, chaseRadius);
        Gizmos.color = new Color(0f, 0.6f, 1f, 0.25f);
        Gizmos.DrawWireSphere(transform.position, chaseRadius + chaseLoseExtra);
        Gizmos.color = new Color(1f, 0.5f, 0f, 0.5f);
        Gizmos.DrawWireSphere(transform.position, kickRadius);

        int dir = _npc ? _npc.dir : 1;

        // 墙壁探测
        Gizmos.color = Color.yellow;
        Gizmos.DrawRay(new Vector3(b.center.x + (b.extents.x + 0.05f) * Mathf.Sign(dir), b.min.y + b.size.y * 0.25f, 0f),
                       new Vector3(wallProbeLength * dir, 0f, 0f));

        // 悬崖探测
        Gizmos.color = Color.red;
        Gizmos.DrawRay(new Vector3(b.center.x + (b.extents.x + edgeProbeForward) * Mathf.Sign(dir), b.min.y - footProbeStart, 0f),
                       Vector3.down * groundProbeLength);

        // 脚下地面探测
        Gizmos.color = Color.green;
        Gizmos.DrawRay(new Vector3(b.center.x, b.min.y - footProbeStart, 0f),
                       Vector3.down * (footProbeLength + footProbeStart));
    }
#endif
}
