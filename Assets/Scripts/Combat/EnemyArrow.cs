using System.Collections.Generic;
using UnityEngine;

/// <summary>箭矢被玩家打中之后的去向。</summary>
public enum ArrowFate
{
    Incoming,      // 敌方来箭，会伤害玩家
    Dropped,       // 普通偏转 · 下劈打落：垂直坠落，不伤任何人
    KnockedAway,   // 普通偏转 · 上挑/横斩/重击弹飞：斜向飞出，不伤任何人
    Reflected      // 完美弹反：反向加速，变成玩家方投射物，命中敌人结算伤害
}

/// <summary>
/// 哥布林弓手的箭。**代码 spawn 的独立实体**，不是动画的一部分。
///
/// 为什么箭必须和精灵分开：
///   弓的动画里「弦上不能有箭」（否则模型画出箭 + 代码再 spawn 一支 = 双箭穿帮，
///   2026-10-22 实测踩过）。所以角色只做「空弦拉放」，箭由这里生成。
///
/// 为什么不用 prefab：箭的视觉是代码生成的 32×8 像素图（杆 + 箭头 + 箭羽），
/// 静态缓存一张纹理，字段一设就能飞。不占美术资源、不改场景、不依赖 prefab 引用。
///
/// 命中判定不用 OnTriggerEnter2D：2D 里主角 z=-3.30、箭 z=0 时物理回调/Intersects
/// 都可能因为 z 轴不重叠而失效（踩过一次大坑），这里一律比 x/y AABB。
///
/// 2026-11-07 新增「偏转 / 弹反」：箭不再只有「飞→打玩家→消失」一条路。
///   · 攻击盒打中它，由 ArrowParry 决定是普通偏转还是完美弹反；
///   · 每支箭只能被结算一次（Fate != Incoming 后所有扫描都会跳过它）；
///   · 反射后的箭只认 EnemyHealth.All 里的敌人，绝不会再回头打到玩家。
/// </summary>
[DisallowMultipleComponent]
public class EnemyArrow : MonoBehaviour
{
    [Header("飞行")]
    public float speed = 15f;
    public float lifeTime = 3f;
    [Tooltip("重力（0 = 直线飞行；负数会下坠，弓手默认 0 更好预判）")]
    public float gravity = 0f;

    [Header("伤害")]
    public float damage = 10f;
    public float knockback = 3f;
    public float knockbackY = 1.4f;
    [Tooltip("命中玩家的卡肉（秒）")]
    public float hitstop = 0.08f;

    // ---------------- 对外（ArrowParry / EnemyFreeze 用）----------------
    /// <summary>场上所有还活着的箭。用列表而不是每帧 FindObjectsOfType（攻击判定段每帧都要扫）。</summary>
    public static readonly List<EnemyArrow> All = new List<EnemyArrow>();

    /// <summary>当前状态</summary>
    public ArrowFate Fate { get { return _fate; } }
    /// <summary>是否仍属敌方来箭（EnemyFreeze 只冻结这一类；被打落/弹飞的箭不该被时停定住）</summary>
    public bool IsHostile { get { return _fate == ArrowFate.Incoming; } }
    /// <summary>飞行方向（1 右 / -1 左）</summary>
    public int Dir { get { return _dir; } }
    /// <summary>射出它的敌人（弹反时优先打回原主，日志/调试也用得上）</summary>
    public GameObject Owner { get { return _owner; } }

    private int _dir = 1;
    private float _life;
    private float _vy;
    private bool _dead;
    private SpriteRenderer _sr;
    private SpriteRenderer _halo;
    private PlayerStatusSim _player;
    private LayerMask _groundMask;
    private GameObject _owner;

    private ArrowFate _fate = ArrowFate.Incoming;
    private float _stateT;         // 进入偏转/反射状态后的存活计时
    private float _spin;           // 旋转角速度（度/秒）
    private float _knockVx, _knockVy;
    private float _reflectSpeed;
    private float _reflectDamage;
    private float _reflectPoise;
    private float _reflectHitstop;
    private float _reflectLife;
    private float _fallGravity;
    private float _fallLife;

    private static Sprite _spriteCache;    // 32×8 的箭，全场景共用一张

    // ==================== 生成 ====================
    /// <summary>
    /// 从 from 射出、朝 dir（1 右 / -1 左）。owner 传射出它的敌人，弹反时可优先打回原主。
    /// 返回实例，调用方可忽略（箭自己会销毁）。
    /// </summary>
    public static EnemyArrow Spawn(Vector2 from, int dir, float damage, float speed,
                                   float hitstop, LayerMask groundMask, GameObject owner = null)
    {
        GameObject go = new GameObject("EnemyArrow");
        go.transform.position = new Vector3(from.x, from.y, 0f);

        EnemyArrow a = go.AddComponent<EnemyArrow>();
        a._dir = dir >= 0 ? 1 : -1;
        a.damage = damage;
        a.speed = speed;
        a.hitstop = hitstop;
        a._groundMask = groundMask;
        a._owner = owner;

        SpriteRenderer sr = go.AddComponent<SpriteRenderer>();
        sr.sprite = GetSprite();
        sr.sortingLayerName = "Gameplay";
        sr.sortingOrder = 12;               // 压在角色（10）之上，飞过去看得见
        sr.flipX = a._dir < 0;
        a._sr = sr;

        return a;
    }

    void Awake()
    {
        _player = null;
        // 箭不参与物理：纯位移，避免和地形碰撞体纠缠
        Rigidbody2D rb = GetComponent<Rigidbody2D>();
        if (rb != null) Destroy(rb);
    }

    void OnEnable()
    {
        if (!All.Contains(this)) All.Add(this);
    }

    void OnDisable()
    {
        All.Remove(this);
    }

    // ==================== 主循环 ====================
    void Update()
    {
        if (_dead) return;
        // 用 deltaTime：卡肉（timeScale=0）时箭也一起停住，和全场冻结一致
        float dt = Time.deltaTime;

        switch (_fate)
        {
            case ArrowFate.Incoming: UpdateIncoming(dt); break;
            case ArrowFate.Dropped: UpdateDropped(dt); break;
            case ArrowFate.KnockedAway: UpdateKnocked(dt); break;
            case ArrowFate.Reflected: UpdateReflected(dt); break;
        }
    }

    private void UpdateIncoming(float dt)
    {
        _life += dt;
        if (_life >= lifeTime) { Despawn(); return; }

        _vy += gravity * dt;
        Vector2 step = new Vector2(_dir * speed * dt, _vy * dt);
        transform.position += new Vector3(step.x, step.y, 0f);

        // 撞墙 / 撞地：Ground 层短射线
        if (_groundMask.value != 0)
        {
            Vector2 dirV = new Vector2(_dir, _vy / Mathf.Max(1f, speed)).normalized;
            RaycastHit2D hit = Physics2D.Raycast(transform.position, dirV, 0.22f, _groundMask);
            if (hit.collider != null) { Despawn(); return; }
        }

        // 命中玩家：x/y AABB（不用 Bounds.Intersects，z 轴不重叠）
        if (HitsPlayer()) return;

        // 飞出很远了也回收
        if (Mathf.Abs(transform.position.x) > 400f) Despawn();
    }

    private bool HitsPlayer()
    {
        if (_player == null)
        {
            GameObject hero = GameObject.FindGameObjectWithTag("Player");
            if (hero == null) return false;
            _player = hero.GetComponent<PlayerStatusSim>();
            if (_player == null) return false;
        }
        if (_player.IsDead) return false;

        Collider2D col = _player.GetComponent<Collider2D>();
        if (col == null) return false;

        Bounds b = col.bounds;
        Vector3 p = transform.position;
        bool overlap = p.x >= b.min.x && p.x <= b.max.x
                    && p.y >= b.min.y && p.y <= b.max.y;
        if (!overlap) return false;

        DamageInfo info = DamageInfo.Basic(damage, _dir, knockback, knockbackY, hitstop);
        info.source = gameObject;
        DamageResult r = _player.TakeDamage(info);

        if (r == DamageResult.Dodged)
        {
            // 被闪避/无敌挡下：箭照样消失（视觉上"擦过去了"），不做穿透
            CombatFeedback.Dodge(b.center);
        }
        Despawn();
        return true;
    }

    // ==================== 普通偏转 ====================
    /// <summary>
    /// 普通时机打中：drop=true → 垂直掉落（下劈），false → 斜向弹飞（上挑 / 横斩 / 重击）。
    /// 两种都不再伤害玩家，也不伤害敌人。
    /// </summary>
    public bool Deflect(bool drop, int awayDir, float fallGravity, float life,
                        float knockSpeed, float knockLift, float spin)
    {
        if (_dead || _fate != ArrowFate.Incoming) return false;
        _stateT = 0f;
        _spin = spin;
        _fallLife = life;
        _fallGravity = -Mathf.Abs(fallGravity);
        _vy = 0f;

        // 染一层冷蓝：一眼能看出「这箭已经不咬人了」
        if (_sr != null) _sr.color = new Color(0.62f, 0.82f, 1f, 0.92f);

        if (drop)
        {
            _fate = ArrowFate.Dropped;
            _knockVx = _dir * speed * 0.22f;   // 只剩一点惯性，几乎原地往下掉
            _knockVy = 0.5f;
        }
        else
        {
            _fate = ArrowFate.KnockedAway;
            int d = awayDir >= 0 ? 1 : -1;
            _knockVx = d * Mathf.Max(1f, knockSpeed);
            _knockVy = Mathf.Max(1f, knockLift);
            if (_sr != null) _sr.flipX = d < 0;
        }
        return true;
    }

    private void UpdateDropped(float dt)
    {
        _stateT += dt;
        _knockVx *= Mathf.Exp(-4f * dt);      // 水平惯性迅速衰减
        _vy += _fallGravity * dt;
        transform.position += new Vector3(_knockVx * dt, (_knockVy + _vy) * dt, 0f);
        transform.Rotate(0f, 0f, _spin * dt);
        if (_stateT >= _fallLife) Despawn();
    }

    private void UpdateKnocked(float dt)
    {
        _stateT += dt;
        _vy += _fallGravity * 0.45f * dt;
        transform.position += new Vector3(_knockVx * dt, (_knockVy + _vy) * dt, 0f);
        transform.Rotate(0f, 0f, _spin * dt);
        if (_stateT >= _fallLife) Despawn();
    }

    // ==================== 完美弹反 ====================
    /// <summary>
    /// 完美时机打中：反向加速变成玩家方投射物，命中敌人时结算伤害。
    /// reflectDir 应传 -Dir（打回来路）。
    /// </summary>
    public bool Reflect(int reflectDir, float speedMul, float damageMul,
                        float poise, float reflectStop, float life)
    {
        if (_dead || _fate != ArrowFate.Incoming) return false;

        _fate = ArrowFate.Reflected;
        _stateT = 0f;
        _dir = reflectDir >= 0 ? 1 : -1;
        _reflectSpeed = Mathf.Max(1f, Mathf.Abs(speed) * speedMul);
        _reflectDamage = Mathf.Max(0f, damage * damageMul);
        _reflectPoise = poise;
        _reflectHitstop = reflectStop;
        _reflectLife = Mathf.Max(0.2f, life);
        _vy = 0f;

        if (_sr != null)
        {
            _sr.flipX = _dir < 0;
            _sr.color = new Color(1f, 0.86f, 0.42f, 1f);   // 染金
            _sr.sortingOrder = 14;
        }

        // 金色柔光晕：反射箭在画面里一眼可辨，不需要额外美术
        _halo = BuffFxAssets.Make(transform, "reflectHalo", BuffFxAssets.Dot,
                                  BuffFxAssets.GlowMat, _sr != null ? _sr.sortingLayerID : 0,
                                  _sr != null ? _sr.sortingOrder - 1 : 11);
        _halo.color = new Color(1f, 0.86f, 0.45f, 0.65f);
        return true;
    }

    private void UpdateReflected(float dt)
    {
        _stateT += dt;
        transform.position += new Vector3(_dir * _reflectSpeed * dt, 0f, 0f);

        if (_halo != null)
        {
            float pulse = 0.85f + 0.25f * Mathf.Sin(Time.unscaledTime * 18f);
            _halo.transform.localScale = new Vector3(0.62f * pulse, 0.22f * pulse, 1f);
        }

        if (HitsEnemy()) return;
        if (_stateT >= _reflectLife || Mathf.Abs(transform.position.x) > 400f) Despawn();
    }

    /// <summary>反射箭只认敌人碰撞盒，绝不回头打玩家。</summary>
    private bool HitsEnemy()
    {
        Vector3 p = transform.position;
        const float pad = 0.16f;      // 箭是一个点，给一点容差避免擦着边飞过去

        for (int i = 0; i < EnemyHealth.All.Count; i++)
        {
            EnemyHealth e = EnemyHealth.All[i];
            if (e == null || e.IsDead) continue;

            Collider2D col = e.GetComponent<Collider2D>();
            if (col == null) col = e.GetComponentInChildren<Collider2D>();
            if (col == null) continue;

            Bounds b = col.bounds;
            if (p.x < b.min.x - pad || p.x > b.max.x + pad
             || p.y < b.min.y - pad || p.y > b.max.y + pad) continue;

            DamageInfo info = new DamageInfo();
            info.damage = _reflectDamage;
            info.knockback = new Vector2(_dir * 4.5f, 1.5f);
            info.knockdown = true;
            info.heavy = true;
            info.poiseDamage = _reflectPoise;
            info.hitstop = _reflectHitstop;
            info.source = gameObject;
            DamageResult res = e.TakeDamage(info);

            if (res == DamageResult.Dodged) CombatFeedback.Dodge(b.center);
            else
            {
                CombatFeedback.Hit(b.center, _dir, 2);
                var rb = col.attachedRigidbody != null ? col.attachedRigidbody : e.GetComponent<Rigidbody2D>();
                if (rb != null) rb.velocity = new Vector2(info.knockback.x, info.knockback.y);
                if (_reflectHitstop > 0f) HitStop.Request(_reflectHitstop);
            }

            FxBurst.Spawn(b.center, 1.1f,
                          _sr != null ? _sr.sortingLayerID : 0,
                          _sr != null ? _sr.sortingOrder + 4 : 18,
                          new Color(1f, 0.66f, 0.14f, 1f), new Color(1f, 0.92f, 0.62f, 1f),
                          life: 0.36f, sparks: 8, sparkSprite: BuffFxAssets.Diamond,
                          ringFrom: 0.30f, ringTo: 1.5f, sparkSpeed: 2.3f, coreMul: 0.34f);

            Debug.Log(string.Format("[箭矢] 弹反命中 {0}：伤害 {1:0.#}（原箭 {2:0.#} ×{3:0.##}）",
                e.displayName, info.damage, damage, _reflectDamage / Mathf.Max(0.01f, damage)));
            Despawn();
            return true;
        }
        return false;
    }

    private void Despawn()
    {
        if (_dead) return;
        _dead = true;
        if (_sr != null) _sr.enabled = false;
        if (_halo != null) _halo.enabled = false;
        Destroy(gameObject);
    }

    // ==================== 箭的贴图（代码生成，静态复用） ====================
    private static Sprite GetSprite()
    {
        if (_spriteCache != null) return _spriteCache;

        const int W = 32, H = 8;
        Color[] px = new Color[W * H];
        Color shaft = new Color(0.42f, 0.28f, 0.16f, 1f);
        Color shaftLit = new Color(0.58f, 0.40f, 0.24f, 1f);
        Color head = new Color(0.80f, 0.82f, 0.86f, 1f);
        Color headLit = new Color(0.95f, 0.96f, 1f, 1f);
        Color fletch = new Color(0.72f, 0.26f, 0.22f, 1f);

        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++)
            {
                Color c = new Color(0f, 0f, 0f, 0f);
                int cy = y - H / 2;                       // -4 ~ 3

                // 杆：中间两行
                if (x >= 6 && x < 25 && Mathf.Abs(cy) <= 1)
                    c = (cy == 0) ? shaftLit : shaft;

                // 箭头：右侧三角
                if (x >= 24)
                {
                    int half = (W - 1 - x);               // 越靠尖端越窄
                    if (Mathf.Abs(cy) <= half)
                        c = (Mathf.Abs(cy) <= 1) ? headLit : head;
                }

                // 箭羽：左侧上下两片
                if (x >= 1 && x <= 7 && Mathf.Abs(cy) >= 2 && Mathf.Abs(cy) <= 3)
                    c = fletch;

                px[y * W + x] = c;
            }
        }

        Texture2D tex = new Texture2D(W, H, TextureFormat.RGBA32, false);
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Point;
        tex.name = "EnemyArrowTex";
        tex.SetPixels(px);
        tex.Apply();

        // ppu = 像素宽 / 期望世界长度 → 箭长约 0.45 单位
        _spriteCache = Sprite.Create(tex, new Rect(0f, 0f, W, H), new Vector2(0.5f, 0.5f), W / 0.45f);
        return _spriteCache;
    }
}
