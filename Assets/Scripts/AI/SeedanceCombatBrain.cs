using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Seedance 系**通用战斗大脑**（2026-11-27）。
///
/// 背景：`SeedanceBrain` 是武士专用的（三段连击 / 格挡反击 / 刀身接触帧表全部写死），
/// 它的 fullAI 只在「同时具备 Heavy + Tsuki + Hurt」时自动打开。于是 11-18 之后接入的
/// 浣熊浪人 / 骷髅兵 / 骷髅法师 / 狼人 / 兽人弩手 / 石像魔全部停在「骨架期」：
/// `SeedanceBrain.fullAI == false` → `Decide()` 恒返回 Hold → 只翻朝向，
/// 有攻击 clip 也永远不出招，玩家看到的就是「站在那儿挨打」。
///
/// 本组件补的就是这一段：一套**按 clip 集自动生成招式表**的通用 AI，接进项目既有管线，
/// 不另起一套：
///   · EnemyAgentBase 状态机 / EnemySense / EnemyMotor / BattleWisdom / EnemyGroup；
///   · AttackSpec → InHitBox → PlayerStatusSim.TakeDamage（近战）；
///   · 远程走代码 spawn 的独立投射物：弩手 = EnemyArrow，法师 = EnemyBolt（暗影弹）；
///   · 前摇 **星辉预警**（AttackTelegraph，基类自动挂载）：轻招蓝、重招红 —— 这就是
///     「攻击提示特效」，命中前 0.2s 爆闪，玩家能读招闪避；
///   · 命中反馈走 CombatFeedback（火花 + 音效 + 卡肉 HitStop）。
///   **所有特效都是运行时独立实体，绝不烧进精灵帧。**
///
/// 招式表怎么来：
///   1. `attackClips` 非空 → 按它给的名字取（缺的自动跳过）；
///   2. 为空 → 按固定优先级自动探测：Attack1/2/3 → Combo2/3 → IaiSlash → Attack →
///      LightA/B/C → Heavy → Tsuki（浣熊 6 条、其它角色 1 条）。
///   3. 命中时刻**不写死秒数**：按「接触帧 / 总帧数」的比例 × clip 真实时长反推，
///      12fps / 10fps / 16 帧混在一起也不会错位（比例来自逐帧像素前缘探针
///      Tools/pipeline/attack_contact_probe.py，可用 ClipTune 单条覆盖）。
///
/// ⚠ 一个对象只能有一个 EnemyAgentBase。挂本组件前必须把 SeedanceBrain 摘掉/禁用，
/// 否则两套 Decide 每帧互相顶（编辑器菜单 `Tools/敌人/12` 会自动处理）。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(SeedanceActor))]
public class SeedanceCombatBrain : EnemyAgentBase
{
    public enum CombatStyle
    {
        /// <summary>近战：判定盒 + 卡肉 + 命中火花</summary>
        Melee,
        /// <summary>远程：命中时刻 spawn 独立投射物</summary>
        Ranged,
    }

    // ---------------- 动作号 ----------------
    private const int ACT_IDLE = 0;
    private const int ACT_WALK = 1;
    private const int ACT_HURT = 2;
    private const int ACT_DEATH = 3;
    /// <summary>攻击动作号偏移：第 i 条攻击 clip = ACT_ATK_BASE + i</summary>
    public const int ACT_ATK_BASE = 100;

    [Header("角色档案")]
    public CombatStyle style = CombatStyle.Melee;

    [Tooltip("攻击 clip 名（按顺序）。留空 = 自动探测（Attack1/2/3 → Combo2/3 → IaiSlash → Attack …）")]
    public string[] attackClips = new string[0];

    [Tooltip("每招的基础伤害。单条可用 ClipTune.damage 覆盖")]
    public float attackDamage = 8f;
    [Tooltip("判定盒最远够到距离（身体中心 → 盒最远端）。单条可用 ClipTune.reach 覆盖")]
    public float attackReach = 1.25f;
    [Tooltip("每招冷却（秒）")]
    public float attackCooldown = 1.6f;
    [Tooltip("首帧定格（蓄势）：出招瞬间把动画按在第 0 帧停这么久，玩家能读出「要出手了」")]
    public float windupHold = 0.10f;

    [Header("判定盒")]
    [Tooltip("判定盒高度 = 角色碰撞体高度 × 这个值。<1 表示只框躯干以上")]
    public float hitHeightMul = 0.92f;
    [Tooltip("判定盒中心相对脚底的高度 = 身高 × 这个值")]
    public float hitCenterYMul = 0.5f;

    [Header("命中时刻（接触帧比例）")]
    [Tooltip("接触帧 / 总帧数。默认 0.55 ≈ 挥砍最伸展的那几帧；" +
             "骷髅兵实测 7.5/12 = 0.625、狼人 5.5/12 = 0.458、石像魔 7.5/12 = 0.625")]
    [Range(0.15f, 0.95f)] public float contactRatio = 0.55f;

    [Serializable]
    public class ClipTune
    {
        public string clip;
        [Tooltip("接触帧比例（覆盖全局 contactRatio）；<0 = 不覆盖")]
        public float contactRatio = -1f;
        public float damage = -1f;
        public float reach = -1f;
        public float cooldown = -1f;
        public float windupHold = -1f;
        [Tooltip("招式选择权重；<0 = 用 1")]
        public float weight = -1f;
        [Tooltip("最小距离（远程拉开射程用）；<0 = 用 0")]
        public float minRange = -1f;
        [Tooltip("最大距离；<0 = 用 reach + 1.6（远程用 keepMax + 1）")]
        public float maxRange = -1f;
        [Tooltip("这一招一共结算几次命中（含首段）。0/1 = 单段；3 = 三连抓")]
        public int hitCount = 0;
        [Tooltip("第 2 段起各次命中的时刻（占 clip 比例）；留空 = 从首段到 0.90 均分")]
        public float[] extraHitAt = new float[0];
        [Tooltip("命中卡肉时长（秒）；<0 = 按 damage 自动分级")]
        public float hitstop = -1f;
    }
    public ClipTune[] tunes = new ClipTune[0];

    [Serializable]
    public class ChainRule
    {
        public string from;
        public string to;
        [Tooltip("本段播到 clip 长度的百分之几就把控制权交给下一段（必须 > 接触帧比例）")]
        [Range(0f, 1f)] public float linkAt = 0.88f;
    }
    [Header("连段（可选）")]
    public ChainRule[] chains = new ChainRule[0];
    [Tooltip("连段触发概率（掷骰在出招成功之后做一次）")]
    [Range(0f, 1f)] public float chainChance = 0.7f;

    [Header("远程")]
    [Tooltip("被贴身到这个距离就后撤拉距")]
    public float keepMin = 3.4f;
    [Tooltip("超出这个距离就走过去")]
    public float keepMax = 7.5f;
    [Tooltip("投射物飞行速度")]
    public float projectileSpeed = 13f;
    [Tooltip("生成点高度（相对角色原点）")]
    public float projectileHeight = 0.55f;
    [Tooltip("生成点身前距离（避免在身体里就撞到玩家）")]
    public float projectileForward = 0.72f;
    public float projectileHitstop = 0.09f;
    [Tooltip("true = 暗影弹（骷髅法师）；false = 弩箭（兽人弩手）")]
    public bool useBolt = false;

    [Header("外观 / 提示")]
    [Tooltip("轻招星辉颜色（重招固定红）")]
    public Color telegraphLightColor = new Color(0.45f, 0.88f, 1f, 1f);
    [Tooltip("轻招星辉尺寸（角色可见身高倍数）。1.1 左右 = 比身体略大一圈，能看清又不挡动作")]
    public float telegraphLightSpan = 1.10f;
    [Tooltip("重招星辉尺寸（角色身高倍数）。IaiSlash / 石像魔重砸这类大招给 1.4~1.5")]
    public float telegraphHeavySpan = 1.35f;
    [Tooltip("星辉绝对尺寸上限（世界单位）。0 = 不限制。\n" +
             "石像魔 / 浣熊这类大体型按身高倍数算会得到 3u+ 的光斑盖住半个身子，用这个封顶")]
    public float telegraphMaxWorld = 1.90f;

    [Header("死亡")]
    [Tooltip("没有 Death clip 的角色（如石像魔）：死亡后停多久淡出")]
    public float noDeathHold = 1.2f;

    // ---------------- 运行时 ----------------
    private SeedanceActor _actor;
    private string[] _atk = new string[0];
    private float _bodyHeight = 1.6f;
    private LayerMask _groundMask;

    private string _lastClip = "";
    private int _lastAtkIndex = -1;
    private float _lastAtkTime = -99f;

    private int _comboNextIndex = -1;
    private float _comboLinkAt;

    /// <summary>给 PlayableCharacter 等外部逻辑看：这具身体现在由本大脑驱动。</summary>
    public bool CombatReady { get { return _atk.Length > 0; } }
    public int AttackCount { get { return _atk.Length; } }

    // ============================================================
    // 动作号 → clip
    // ============================================================
    protected override int ActionIdle { get { return ACT_IDLE; } }
    protected override int ActionWalk { get { return ACT_WALK; } }
    protected override int ActionHurt { get { return _actor != null && _actor.HasClip("Hurt") ? ACT_HURT : ACT_IDLE; } }
    protected override int ActionDeath { get { return HasDeath ? ACT_DEATH : ACT_IDLE; } }
    // 没有破防素材：原地待机代替（基类会停住不动，视觉上仍是硬直）
    protected override int ActionStagger { get { return -1; } }
    // 没有后撤步素材：返回 -1 让基类借用 Walk 循环演出（滑步拉开）
    protected override int ActionDodge { get { return -1; } }
    protected override int ActionBuff { get { return -1; } }

    private bool HasDeath { get { return _actor != null && _actor.HasClip("Death"); } }

    // ============================================================
    // 生命周期
    // ============================================================
    protected override void Awake()
    {
        _actor = GetComponent<SeedanceActor>();
        BuildAttackList();

        // 人格：远程自保、近战按体型分档（setup 会写 prefab，这里只是兜底）
        if (personality.label == "通用")
            personality = style == CombatStyle.Ranged ? EnemyPersonality.Caster() : EnemyPersonality.Brute();
        if (style == CombatStyle.Ranged)
        {
            personality.preferredGap = Mathf.Clamp(keepMin + 0.6f, 2.4f, 6f);
            // 法师 / 弩手不抢近战令牌，否则同屏有近战怪时永远轮不到它出手
            personality.patience = Mathf.Max(personality.patience, 0.7f);
        }
        else personality.preferredGap = Mathf.Max(1.25f, attackReach + 0.15f);

        telegraphEnabled = true;

        // 站定高度必须**在 base.Awake 之前**算好：基类 Awake 里会调 EnsureDefaultAttacks()
        // 生成招式表，判定盒高度依赖这个值（晚算会用默认 1.6 兜底，石像魔/浣熊的盒子就不对了）。
        _bodyHeight = MeasureBodyHeight();

        base.Awake();

        _groundMask = LayerMask.GetMask("Ground");
        if (_groundMask.value == 0) _groundMask = 1;

        if (style == CombatStyle.Ranged) walkSpeed = Mathf.Max(walkSpeed, 1.2f);

        // 星辉绝对尺寸封顶（基类 Awake 已经把组件建好并 Configure 过了）
        if (_telegraph != null && telegraphMaxWorld > 0.01f)
            _telegraph.maxWorldSpan = telegraphMaxWorld;
    }

    protected override void Start()
    {
        base.Start();
        SuppressLegacyDrivers();
        if (_actor != null) _actor.SetExternalControl(true);
        if (_actor != null) _actor.Play(_actor.idleClip, true);
        _lastClip = _actor != null ? _actor.CurrentClip : "";
    }

    /// <summary>
    /// 把「骨架期」那一套视觉驱动全部让位：
    ///   · SeedanceLocomotion 会在 LateUpdate 写 rb.position / vx 并抢 Walk，必须整段停掉；
    ///   · SeedanceHurtClip / SeedanceDeathClip 也会在 LateUpdate 抢 Hurt/Death，
    ///     而本大脑已经由基类的 HurtRoutine / HandleDeath 播同一条 clip，两套重复播会闪帧。
    /// </summary>
    private void SuppressLegacyDrivers()
    {
        SeedanceLocomotion loco = GetComponent<SeedanceLocomotion>();
        if (loco != null && loco.enabled) loco.enabled = false;

        SeedanceHurtClip hurt = GetComponent<SeedanceHurtClip>();
        if (hurt != null && hurt.enabled) hurt.enabled = false;

        SeedanceDeathClip death = GetComponent<SeedanceDeathClip>();
        if (death != null && death.enabled) death.enabled = false;
    }

    /// <summary>角色可见高度（碰撞体世界高度优先；取不到就按精灵单元估）</summary>
    private float MeasureBodyHeight()
    {
        Collider2D col = GetComponent<Collider2D>();
        if (col != null && col.bounds.size.y > 0.2f) return col.bounds.size.y;

        SpriteRenderer sr = GetComponentInChildren<SpriteRenderer>();
        if (sr != null && sr.sprite != null)
        {
            // 精灵单元是 4×4，角色本体大约占 40% —— 只作兜底，正常走不到这里
            return Mathf.Max(0.8f, sr.bounds.size.y * 0.42f);
        }
        return 1.6f;
    }

    /// <summary>
    /// 收集攻击 clip：显式列表优先，空则按优先级自动探测。
    /// 顺序 = 招式表顺序（连段规则按名字解析，不依赖顺序）。
    /// </summary>
    private void BuildAttackList()
    {
        List<string> list = new List<string>(8);
        if (attackClips != null && attackClips.Length > 0)
        {
            for (int i = 0; i < attackClips.Length; i++)
            {
                string n = attackClips[i];
                if (!string.IsNullOrEmpty(n) && _actor != null && _actor.HasClip(n) && !list.Contains(n))
                    list.Add(n);
            }
        }

        if (list.Count == 0 && _actor != null)
        {
            string[] order = { "Attack1", "Attack2", "Attack3", "Combo2", "Combo3", "IaiSlash",
                               "Attack", "LightA", "LightB", "LightC", "Heavy", "Tsuki" };
            for (int i = 0; i < order.Length; i++)
                if (_actor.HasClip(order[i])) list.Add(order[i]);
        }

        _atk = list.ToArray();
        if (_atk.Length == 0)
            Debug.LogWarning("[战斗AI] " + name + " 没有任何攻击 clip → 只会追人不会出招", this);
    }

    // ============================================================
    // 招式表
    // ============================================================
    protected override void EnsureDefaultAttacks()
    {
        if (attacks == null || attacks.Length == 0) attacks = MakeAttacks();
    }

    private ClipTune TuneOf(string clip)
    {
        if (tunes == null) return null;
        for (int i = 0; i < tunes.Length; i++)
            if (tunes[i] != null && tunes[i].clip == clip) return tunes[i];
        return null;
    }

    /// <summary>按 clip 集生成招式表（不写死秒数：时序在 CacheClipLengths 里按真实帧长反推）</summary>
    public AttackSpec[] MakeAttacks()
    {
        AttackSpec[] arr = new AttackSpec[_atk.Length];
        for (int i = 0; i < _atk.Length; i++)
        {
            string clip = _atk[i];
            ClipTune t = TuneOf(clip);
            float reach = t != null && t.reach > 0f ? t.reach : attackReach;
            float dmg = t != null && t.damage > 0f ? t.damage : attackDamage;
            float cd = t != null && t.cooldown > 0f ? t.cooldown : attackCooldown;
            float hold = t != null && t.windupHold >= 0f ? t.windupHold : windupHold;
            float weight = t != null && t.weight >= 0f ? t.weight : 1f;

            float minR = t != null && t.minRange >= 0f ? t.minRange
                       : (style == CombatStyle.Ranged ? keepMin * 0.7f : 0f);
            // 近战的 maxRange 就取「判定盒真实够到 + 玩家半宽余量」，不要在够不着的地方出招
            // （否则原地挥空刷屏，看起来像 AI 坏了）；远程射程按 keepMax 给。
            // 余量从 0.6 收到 0.4（2026-11-27 实机：1.57u 处连出 Attack2/3，判定盒到 1.45u，全是空刀）。
            // 2026-11-28 再收到 0.30：主角胶囊体半宽 = 0.35u（Hero CapsuleCollider2D size.x 0.7），
            // 所以只要 maxRange ≤ reach + 0.30，出招那一刻判定盒**一定**能碰到人；
            // 取 0.4 会留 0.10u 的"看起来够得着、其实差一点"的空刀带（狼人实测就是这里挥空）。
            float maxR = t != null && t.maxRange > 0f ? t.maxRange
                       : (style == CombatStyle.Ranged ? keepMax + 1.2f : reach + 0.30f);

            // 多段命中：hitCount > 1 时把"拍子"算出来，后续段的时刻按 clip 比例定（跟 fps 无关）
            int hits = t != null && t.hitCount > 1 ? t.hitCount : 1;
            float[] extraHits = t != null && t.extraHitAt != null ? t.extraHitAt : new float[0];
            if (hits > 1 && extraHits.Length == 0)
            {
                // 没显式给拍子：从首段之后到 0.90 均分
                float first = t != null && t.contactRatio > 0f ? t.contactRatio : contactRatio;
                extraHits = new float[hits - 1];
                for (int h = 0; h < extraHits.Length; h++)
                    extraHits[h] = Mathf.Lerp(first, 0.90f, (h + 1f) / hits);
            }
            float stop = t != null && t.hitstop >= 0f ? t.hitstop
                       : (dmg >= 14f ? 0.16f : (dmg >= 9f ? 0.11f : 0.09f));

            arr[i] = new AttackSpec
            {
                name = clip,
                actionId = ACT_ATK_BASE + i,
                windupHold = hold,
                // 真正的值由 CacheClipLengths 按 contactRatio × clip 时长重算
                windup = Mathf.Max(0.12f, 0.4f),
                active = 0.10f,
                recover = 0.32f,
                minRange = minR,
                maxRange = maxR,
                cooldown = cd,
                damage = dmg,
                poiseDamage = Mathf.Max(4f, dmg * 0.9f),
                knockback = 2.0f + dmg * 0.08f,
                hitstop = stop,
                hitCount = hits,
                extraHitAt = extraHits,
                ranged = style == CombatStyle.Ranged,
                // 判定盒：中心在身前 55% 处、宽度 90% → 最远端正好 = reach
                hitOffsetX = reach * 0.55f,
                hitWidth = reach * 0.90f,
                hitHeight = _bodyHeight * hitHeightMul,
                hitOffsetY = _bodyHeight * hitCenterYMul,
                // 远程不抢近战令牌（否则同屏近战怪会把名额占死）
                needsToken = style == CombatStyle.Melee,
                weight = weight,
                interruptibleByHeavy = dmg >= 16f,
            };
        }
        return arr;
    }

    /// <summary>
    /// 把 clip 真实时长写进招式，并把 windup 对齐到「接触帧」。
    /// 接触帧按比例算（不写死秒数）：12fps / 15fps / 10fps 混排也不会错位。
    /// </summary>
    protected override void CacheClipLengths()
    {
        base.CacheClipLengths();
        if (_actor == null || attacks == null) return;

        for (int i = 0; i < attacks.Length && i < _atk.Length; i++)
        {
            AttackSpec spec = attacks[i];
            if (spec == null) continue;
            string clip = _atk[i];
            float dur = _actor.DurationOf(clip);
            if (dur <= 0.01f) continue;

            spec.clipLength = Mathf.Max(spec.clipLength, dur);
            ClipTune t = TuneOf(clip);
            float ratio = t != null && t.contactRatio > 0f ? t.contactRatio : contactRatio;
            float contact = dur * ratio;
            // HitTime = windupHold + windup，所以 windup 要扣掉定格那一段
            spec.windup = Mathf.Max(0.06f, contact - Mathf.Max(0f, spec.windupHold));
            if (style == CombatStyle.Ranged) spec.windup = Mathf.Max(0.18f, spec.windup);   // 远程留足读招窗口
        }
    }

    protected override string ActionNameGuess(int actionId)
    {
        if (actionId >= ACT_ATK_BASE)
        {
            int i = actionId - ACT_ATK_BASE;
            if (i >= 0 && i < _atk.Length) return _atk[i];
        }
        switch (actionId)
        {
            case ACT_WALK: return "Walk";
            case ACT_HURT: return "Hurt";
            case ACT_DEATH: return "Death";
            default: return "Idle";
        }
    }

    // ============================================================
    // 外观
    // ============================================================
    private string ClipFor(int actionId)
    {
        if (actionId >= ACT_ATK_BASE)
        {
            int i = actionId - ACT_ATK_BASE;
            if (i >= 0 && i < _atk.Length) return _atk[i];
            return _actor != null ? _actor.idleClip : "Idle";
        }
        switch (actionId)
        {
            case ACT_WALK:
                if (_actor != null && _actor.HasClip("Walk")) return "Walk";
                break;
            case ACT_HURT:
                if (_actor != null && _actor.HasClip("Hurt")) return "Hurt";
                break;
            case ACT_DEATH:
                if (HasDeath) return "Death";
                break;
        }
        return _actor != null ? _actor.idleClip : "Idle";
    }

    protected override void ApplyPoseRaw(int actionId, int dir)
    {
        if (_actor == null) _actor = GetComponent<SeedanceActor>();
        if (_actor == null) return;

        _actor.SetDir(dir);
        string clip = ClipFor(actionId);
        if (string.IsNullOrEmpty(clip)) return;

        // 去重：基类 FaceTowardsTarget 翻朝向时会重设同一个动作，
        // 不去重帧号会被每帧重置、动画卡在第 0 帧。
        if (clip == _lastClip && _actor.CurrentClip == clip) return;
        _lastClip = clip;

        _actor.Play(clip, true);

        // 挥砍风切（纯音效，不进精灵帧）：攻击 clip 起播的那一拍
        if (actionId >= ACT_ATK_BASE && style == CombatStyle.Melee)
            CombatFeedback.Whoosh(TipPos(0.85f, _bodyHeight * 0.55f));
    }

    private Vector3 TipPos(float offsetX, float offsetY)
    {
        return transform.position + new Vector3(_dir * offsetX, offsetY, 0f);
    }

    // 星辉（攻击提示）锚点 / 尺寸 / 颜色
    protected override Vector2 DefaultTelegraphAnchor
    {
        get { return style == CombatStyle.Ranged ? new Vector2(0.94f, 0.60f) : new Vector2(0.97f, 0.55f); }
    }

    protected override Vector2 DefaultTelegraphScale
    {
        get { return new Vector2(telegraphLightSpan, telegraphHeavySpan); }
    }

    protected override Color DefaultTelegraphLightColor { get { return telegraphLightColor; } }

    protected override bool IsHeavyAttack(AttackSpec spec)
    {
        if (spec == null) return false;
        if (spec.damage >= 14f || spec.launch >= 4f) return true;
        // 名字层面的大招也算重（星辉变红，提示更醒目）
        string n = spec.name ?? "";
        if (n.StartsWith("Iai") || n.StartsWith("Heavy") || n.StartsWith("Attack3") || n.StartsWith("Combo3"))
            return true;
        return false;
    }

    // ============================================================
    // 决策
    // ============================================================
    protected override EnemyIntent Decide()
    {
        if (_dead || _atk.Length == 0)
            return EnemyIntent.Of(EnemyIntentKind.Hold, 1f, "没有攻击素材：只贴近不进攻");

        return style == CombatStyle.Ranged ? DecideRanged() : DecideMelee();
    }

    private EnemyIntent DecideMelee()
    {
        EnemySense s = _sense;
        float hp01 = _health != null ? _health.Hp01 : 1f;
        float dist = Mathf.Abs(s.Dx);
        bool tokenFree = EnemyGroup.TokenAvailable(this);
        bool haveToken = EnemyGroup.HasToken(this);

        // 超出「判定盒真实够到 + 玩家半宽」就不再原地挥空，改为推进
        bool outOfReliable = dist > attackReach + 0.40f;

        List<EnemyIntent> list = BattleWisdom.NewList();

        // ① 读招闪避
        bool dodgeReady = _dodgeCdLeft <= 0f && _reactionLock <= 0f;
        float dodge = _wisdom.ScoreDodge(s, hp01, dodgeReady);
        if (dodge > 0f)
            list.Add(EnemyIntent.Of(EnemyIntentKind.Dodge, dodge, "读招后撤"));

        // ② 招式评分
        for (int i = 0; i < attacks.Length; i++)
        {
            AttackSpec spec = attacks[i];
            if (spec == null) continue;
            float score = _wisdom.ScoreAttack(spec, s, CooldownLeft(i), tokenFree, hp01, _damageMul);
            if (score <= 0f) continue;

            // 够不到：原地招压分（避免"站桩挥空"刷屏）
            if (outOfReliable) score -= 0.85f;
            // 连段接续：上一招刚打完的窗口内优先出下一段
            if (i == _comboNextIndex && Time.time - _lastAtkTime < 1.4f) score += 0.55f;
            // 抓破绽：重招加分
            if (s.Vulnerability >= 0.7f && spec.damage >= 14f) score += 0.30f;

            if (score <= 0f) continue;
            EnemyIntent it = EnemyIntent.Of(EnemyIntentKind.Attack, score, spec.name);
            it.attackIndex = i;
            list.Add(it);
        }

        // ③ 位置
        float approach = _wisdom.ScoreApproach(s, dist);
        if (outOfReliable) approach += 0.65f;      // 够不着就强制推进
        if (approach > 0f)
        {
            int dir = s.Dx >= 0f ? 1 : -1;
            if (dist < 1.0f && !tokenFree) dir = -dir;
            EnemyIntent it = EnemyIntent.Of(EnemyIntentKind.Approach, approach, "推进到够得着");
            it.moveDir = dir;
            it.speedScale = 1f;
            list.Add(it);
        }

        int allies = EnemyGroup.AliveCountNear(transform.position, 7f, this);
        float flank = _wisdom.ScoreFlank(s, allies, haveToken, tokenFree);
        if (flank > 0f)
        {
            int side = EnemyGroup.SuggestFlankSide(this, s.PlayerPos.x);
            float slotX = EnemyGroup.FlankPointX(s.PlayerPos.x, side);
            int dir = transform.position.x < slotX ? 1 : -1;
            bool arrived = Mathf.Abs(transform.position.x - slotX) < 0.5f;
            EnemyIntent it = EnemyIntent.Of(EnemyIntentKind.Flank, arrived ? flank * 0.3f : flank,
                                           arrived ? "守住侧翼" : "绕到侧翼");
            it.moveDir = arrived ? 0 : dir;
            it.speedScale = 0.85f;
            list.Add(it);
        }

        list.Add(EnemyIntent.Of(EnemyIntentKind.Hold, _wisdom.ScoreHold(s, hp01), "等冷却"));

        bool pressured = s.PlayerAttacking && s.PlayerFacingMe && dist < 3.0f;
        float retreat = _wisdom.ScoreRetreat(s, hp01, pressured);
        if (retreat > 0f)
        {
            EnemyIntent it = EnemyIntent.Of(EnemyIntentKind.Retreat, retreat, "脱离接触");
            it.speedScale = 0.9f;
            list.Add(it);
        }

        EnemyIntent best = _wisdom.PickBest(list, EnemyIntent.Of(EnemyIntentKind.Hold, 0f, "观望"));
        if (logBrain) Debug.Log("[战斗AI] " + name + " " + best + " dist=" + dist.ToString("0.0"), this);
        return best;
    }

    /// <summary>远程：被贴身先撤、射程内站桩、太远走过去（口径同 ArcherBrain）</summary>
    private EnemyIntent DecideRanged()
    {
        EnemySense s = _sense;
        float hp01 = _health != null ? _health.Hp01 : 1f;
        float dist = Mathf.Abs(s.Dx);

        List<EnemyIntent> list = BattleWisdom.NewList();

        bool dodgeReady = _dodgeCdLeft <= 0f && _reactionLock <= 0f;
        float dodge = _wisdom.ScoreDodge(s, hp01, dodgeReady);
        if (dodge > 0f)
            list.Add(EnemyIntent.Of(EnemyIntentKind.Dodge, dodge + 0.25f, "被近身，后跳"));

        for (int i = 0; i < attacks.Length; i++)
        {
            AttackSpec spec = attacks[i];
            if (spec == null) continue;
            // 远程固定传 tokenOk = true：射箭不该和近战抢出手名额（否则永远轮不到）
            float score = _wisdom.ScoreAttack(spec, s, CooldownLeft(i), true, hp01, _damageMul);
            if (score > 0f)
            {
                EnemyIntent it = EnemyIntent.Of(EnemyIntentKind.Attack, score, spec.name);
                it.attackIndex = i;
                list.Add(it);
            }
        }

        int toward = s.Dx >= 0f ? 1 : -1;
        if (dist < keepMin)
        {
            int away = -toward;
            if (_motor != null && _motor.BlockedOrCliff(away))
            {
                list.Add(EnemyIntent.Of(EnemyIntentKind.Hold, 0.55f, "退无可退，原地施法"));
            }
            else
            {
                EnemyIntent it = EnemyIntent.Of(EnemyIntentKind.Retreat, 1.15f, "被贴身 → 后撤拉距");
                it.moveDir = away;
                it.speedScale = 1f;
                list.Add(it);
            }
        }
        else if (dist > keepMax)
        {
            EnemyIntent it = EnemyIntent.Of(EnemyIntentKind.Approach, 1.0f, "太远 → 进入射程");
            it.moveDir = toward;
            it.speedScale = 0.9f;
            list.Add(it);
        }
        else
        {
            EnemyIntent it = EnemyIntent.Of(EnemyIntentKind.Hold, 0.35f, "射程内等冷却");
            if (dist < keepMin + 1.0f) it.moveDir = -toward;
            it.speedScale = 0.6f;
            list.Add(it);
        }

        EnemyIntent best = _wisdom.PickBest(list, EnemyIntent.Of(EnemyIntentKind.Hold, 0f, "观望"));
        if (logBrain) Debug.Log("[远程AI] " + name + " " + best + " d=" + dist.ToString("0.00"), this);
        return best;
    }

    // ============================================================
    // 出招 / 连段
    // ============================================================
    protected override void EnterAttack(int index, string reason)
    {
        if (index < 0 || index >= attacks.Length || attacks[index] == null) return;

        _lastClip = "";        // 同一招连续出两次也要从第 0 帧重播
        base.EnterAttack(index, reason);

        if (_state != AiState.Attack || _currentAttack != attacks[index]) return;

        _lastAtkIndex = index;
        _lastAtkTime = Time.time;

        // 连段计划：按名字解析下一条（浣熊 Attack1 → Combo2 → Combo3）
        _comboNextIndex = -1;
        _comboLinkAt = 0f;
        if (chains == null || chains.Length == 0) return;
        string from = attacks[index].name;
        for (int i = 0; i < chains.Length; i++)
        {
            ChainRule r = chains[i];
            if (r == null || r.from != from || string.IsNullOrEmpty(r.to)) continue;
            int next = IndexOfClip(r.to);
            if (next < 0 || next == index) continue;
            if (CooldownLeft(next) > 0f) continue;
            if (UnityEngine.Random.value > chainChance) continue;
            _comboNextIndex = next;
            _comboLinkAt = Mathf.Clamp01(r.linkAt);
            break;
        }
    }

    private int IndexOfClip(string clip)
    {
        for (int i = 0; i < _atk.Length; i++) if (_atk[i] == clip) return i;
        return -1;
    }

    protected override float ComboLinkTime(AttackSpec spec)
    {
        if (_comboNextIndex < 0 || spec == null || _comboLinkAt <= 0.01f) return -1f;
        int i = spec.actionId - ACT_ATK_BASE;
        if (i < 0 || i >= _atk.Length) return -1f;
        float dur = _actor != null ? _actor.DurationOf(_atk[i]) : 0f;
        if (dur <= 0.01f) return -1f;
        float link = Mathf.Max(0f, spec.windupHold) + dur * _comboLinkAt;
        return Mathf.Max(0f, link);
    }

    protected override int ComboFollowUp(AttackSpec spec)
    {
        int next = _comboNextIndex;
        _comboNextIndex = -1;
        if (next < 0 || next >= attacks.Length || attacks[next] == null) return -1;
        if (CooldownLeft(next) > 0f) return -1;
        return next;
    }

    protected override void EndAttack()
    {
        _comboNextIndex = -1;
        base.EndAttack();
    }

    // ============================================================
    // 命中结算 + 特效
    // ============================================================
    protected override void OnAttackHit(AttackSpec spec)
    {
        if (spec == null) return;

        if (style == CombatStyle.Ranged)
        {
            SpawnProjectile(spec);
            return;
        }

        DamageResult r = DefaultMeleeHit(spec);
        if (r != DamageResult.Applied && r != DamageResult.Killed) return;

        // 命中点取玩家躯干中心：火花贴在被打的人身上，而不是按自己刀尖估
        Vector3 at = transform.position;
        if (_sense.Player != null)
        {
            Collider2D pc = _sense.Player.GetComponent<Collider2D>();
            at = pc != null ? (Vector3)pc.bounds.center : _sense.Player.transform.position;
            at.y += 0.05f;
        }

        int strength = spec.damage >= 14f ? 2 : (spec.damage >= 9f ? 1 : 0);
        CombatFeedback.Hit(at, _dir, strength);

        if (logBrain)
            Debug.Log("[战斗AI] " + name + " " + spec.name + " 命中·卡肉 " + spec.hitstop.ToString("0.00") + "s", this);
    }

    /// <summary>远程：在命中时刻生成独立投射物（弩手 = 箭，法师 = 暗影弹）</summary>
    private void SpawnProjectile(AttackSpec spec)
    {
        Vector2 from = (Vector2)transform.position + new Vector2(_dir * projectileForward, projectileHeight);
        float dmg = spec.damage * _damageMul;

        if (useBolt)
            EnemyBolt.Spawn(from, _dir, dmg, projectileSpeed, projectileHitstop, _groundMask, gameObject);
        else
            EnemyArrow.Spawn(from, _dir, dmg, projectileSpeed, projectileHitstop, _groundMask, gameObject);

        // 出手瞬间手上闪一下：让"法术/弩机真的放出来了"看得见
        CombatFeedback.PlayFx("HitLight", from, _dir);

        if (logBrain)
            Debug.Log("[远程AI] " + name + " 出手 " + spec.name + " 伤害=" + dmg.ToString("0.0"), this);
    }

    // ============================================================
    // 死亡：没有 Death clip 的角色也要停够时间再淡出
    // ============================================================
    protected override void HandleDeath()
    {
        base.HandleDeath();
        if (_health == null) return;
        float hold = HasDeath && _actor != null ? _actor.DurationOf("Death") + 0.35f : noDeathHold;
        // 基类的 HandleDeath 就在 EnemyHealth.OnDeath 事件里跑，此时设置仍然有效
        _health.SetDeathHold(Mathf.Max(0.6f, hold));
    }

    /// <summary>给编辑器 / 诊断用：当前招式表摘要</summary>
    public string DescribeAttacks()
    {
        if (attacks == null || attacks.Length == 0) return "(空)";
        System.Text.StringBuilder sb = new System.Text.StringBuilder();
        for (int i = 0; i < attacks.Length; i++)
        {
            AttackSpec s = attacks[i];
            if (s == null) continue;
            sb.Append(s.name).Append("[dmg ").Append(s.damage.ToString("0"))
              .Append(" reach ").Append(s.Reach.ToString("0.00"))
              .Append(" hit@").Append(s.HitTime.ToString("0.00")).Append("s] ");
        }
        return sb.ToString();
    }

    // ============================================================
    // 调试视图：把判定盒画出来（drawGizmos 开关沿用基类）
    // ============================================================
    protected override void OnDrawGizmosSelected()
    {
        base.OnDrawGizmosSelected();
        if (attacks == null || attacks.Length == 0) return;
        Gizmos.color = new Color(1f, 0.35f, 0.2f, 0.35f);
        for (int i = 0; i < attacks.Length; i++)
        {
            AttackSpec s = attacks[i];
            if (s == null) continue;
            Vector3 c = transform.position + new Vector3(0f, s.hitOffsetY, 0f);
            Gizmos.DrawWireCube(c + new Vector3(s.hitOffsetX, 0f, 0f),
                                new Vector3(s.hitWidth, s.hitHeight, 0.1f));
            Gizmos.DrawWireCube(c + new Vector3(-s.hitOffsetX, 0f, 0f),
                                new Vector3(s.hitWidth, s.hitHeight, 0.1f));
        }
    }
}
