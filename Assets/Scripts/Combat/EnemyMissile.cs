using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 机甲的肩载导弹 —— 代码 spawn 的独立投射物，**不烧进任何精灵帧**。
///
/// 这是「出体物件一律不进动画」这条红线的又一次落地（先例：弓手的箭、法师的法球）：
///   · 精灵只负责机体姿态（挥斩 / 膝击 / 后坐），导弹、尾焰、命中爆炸全由代码生成；
///   · 曾经的翻车方式：让模型在帧里画「齐射」，它会自造弹体、拉长炮管、加弹链，
///     而且禁了三次照样画 —— 因为「发射」这个语义本身要求画面里出现飞出去的东西。
///
/// 判定口径与 EnemyArrow / EnemyBolt 一致：不用 OnTriggerEnter2D
/// （主角 z=-3.30，物理回调因 z 轴不重叠而失效），改成 x/y 轴 AABB 比玩家碰撞体 bounds。
/// 时间用 deltaTime：卡肉 / 时停时导弹跟着一起停。
/// </summary>
[DisallowMultipleComponent]
public class EnemyMissile : MonoBehaviour, IInterceptable
{
    [Header("飞行")]
    public float speed = 11f;
    public float accel = 3.5f;
    public float lifeTime = 3.2f;
    [Tooltip("重力下沉（世界单位/秒²）。0 = 完全直线；机甲肩载弹一般给 0.4~0.8 让它略往下坠")]
    public float gravity = 0.55f;

    [Header("伤害")]
    public float damage = 14f;
    public float knockback = 4.6f;
    public float knockbackY = 2.2f;
    public float hitstop = 0.12f;
    [Tooltip("爆炸半径（世界单位）。半径内的玩家也吃伤害；0 = 只判直接命中")]
    public float blastRadius = 0.0f;

    [Header("尾烟")]
    public float trailInterval = 0.035f;
    public float trailLife = 0.42f;

    [Header("爆炸特效（VfxLibrary 名，空 = 退回 FxBurst）")]
    public string impactVfx = VfxLibrary.ImpactFire;

    public static readonly Color MissileBody = new Color(0.86f, 0.88f, 0.93f, 1f);
    public static readonly Color MissileGlow = new Color(1f, 0.55f, 0.18f, 1f);
    public static readonly Color TrailColor = new Color(0.62f, 0.62f, 0.66f, 1f);

    private int _dir = 1;
    private float _life;
    private float _vy;
    private float _spd;
    private float _trailT;
    private bool _dead;
    private LayerMask _groundMask;
    private PlayerStatusSim _player;
    private GameObject _owner;
    private SpriteRenderer _body;

    private static readonly List<Transform> _trailPool = new List<Transform>();
    private static Transform _trailRoot;

    public ProjectileTeam Team { get { return ProjectileTeam.Enemy; } }
    public Vector2 InterceptPoint { get { return transform.position; } }

    /// <summary>
    /// 生成一发导弹。from = 发射口世界坐标，dir = 1 右 / -1 左。
    /// </summary>
    public static EnemyMissile Spawn(Vector2 from, int dir, float damage, float speed,
                                     LayerMask groundMask, GameObject owner = null)
    {
        GameObject go = new GameObject("EnemyMissile");
        go.transform.position = new Vector3(from.x, from.y, 0f);

        EnemyMissile m = go.AddComponent<EnemyMissile>();
        m._dir = dir >= 0 ? 1 : -1;
        m.damage = damage;
        m.speed = Mathf.Max(1f, speed);
        m._spd = m.speed;
        m._groundMask = groundMask;
        m._owner = owner;

        int layerID = SortingLayer.NameToID("Gameplay");
        // 弹体：细长条 + 外层暖色辉光，读起来是「一枚弹」而不是「一团光」
        m._body = BuffFxAssets.Make(go.transform, "body", BuffFxAssets.Streak,
                                    BuffFxAssets.ColorMat, layerID, 14);
        m._body.color = MissileBody;
        m._body.transform.localScale = new Vector3(0.62f, 0.16f, 1f);
        m._body.transform.localRotation = Quaternion.Euler(0f, 0f, m._dir > 0 ? 0f : 180f);

        SpriteRenderer glow = BuffFxAssets.Make(go.transform, "glow", BuffFxAssets.Dot,
                                               BuffFxAssets.GlowMat, layerID, 13);
        glow.color = MissileGlow;
        glow.transform.localScale = Vector3.one * 0.46f;

        ProjectileRegistry.Add(m);
        return m;
    }

    private void Awake()
    {
        // 纯位移，不挂物理（与 EnemyArrow / EnemyBolt 同口径）
        Rigidbody2D rb = GetComponent<Rigidbody2D>();
        if (rb != null) Destroy(rb);
    }

    private void OnDestroy()
    {
        ProjectileRegistry.Remove(this);
    }

    private void Update()
    {
        if (_dead) return;
        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        _life += dt;
        if (_life >= lifeTime) { Detonate(false); return; }

        _spd += accel * dt;
        _vy -= gravity * dt;

        Vector3 p = transform.position;
        p.x += _dir * _spd * dt;
        p.y += _vy * dt;
        transform.position = p;

        // 弹头朝速度方向（略低头，读起来像被重力拉着）
        if (_body != null)
        {
            float ang = Mathf.Atan2(_vy, _dir * _spd) * Mathf.Rad2Deg;
            _body.transform.localRotation = Quaternion.Euler(0f, 0f, ang);
        }

        SpawnTrail(dt);

        if (_groundMask.value != 0 &&
            Physics2D.Raycast(p, new Vector2(_dir, 0f), 0.24f, _groundMask).collider != null)
        {
            Detonate(false);
            return;
        }
        // 下落太快也要判地面，否则会从薄地面穿过去
        if (_groundMask.value != 0 &&
            Physics2D.Raycast(p, Vector2.down, 0.22f, _groundMask).collider != null)
        {
            Detonate(false);
            return;
        }

        if (TryHitPlayer()) return;
        if (Mathf.Abs(p.x) > 400f) Detonate(false);
    }

    private void SpawnTrail(float dt)
    {
        _trailT += dt;
        if (_trailT < trailInterval) return;
        _trailT = 0f;

        Transform tr = TakeTrail();
        if (tr == null) return;
        tr.position = transform.position;
        tr.gameObject.SetActive(true);
        MissileSmoke puff = tr.GetComponent<MissileSmoke>();
        if (puff != null) puff.Play(trailLife);
    }

    private Transform TakeTrail()
    {
        for (int i = _trailPool.Count - 1; i >= 0; i--)
        {
            Transform tr = _trailPool[i];
            // 静态池会跨场景存活，切场景后里面全是已销毁对象，必须先剔掉再判 activeSelf
            if (tr == null) { _trailPool.RemoveAt(i); continue; }
            if (!tr.gameObject.activeSelf) return tr;
        }
        if (_trailPool.Count >= 48) return null;      // 上限，防止极端情况堆爆

        if (_trailRoot == null)
        {
            GameObject root = GameObject.Find("[MissileTrail]");
            if (root == null) root = new GameObject("[MissileTrail]");
            _trailRoot = root.transform;
        }

        GameObject go = new GameObject("puff");
        go.transform.SetParent(_trailRoot, false);
        int layerID = SortingLayer.NameToID("Gameplay");
        SpriteRenderer sr = BuffFxAssets.Make(go.transform, "dot", BuffFxAssets.Dot,
                                             BuffFxAssets.GlowMat, layerID, 12);
        sr.color = TrailColor;
        sr.transform.localPosition = Vector3.zero;
        go.AddComponent<MissileSmoke>();
        go.SetActive(false);
        _trailPool.Add(go.transform);
        return go.transform;
    }

    private bool TryHitPlayer()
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
        if (p.x < b.min.x || p.x > b.max.x || p.y < b.min.y || p.y > b.max.y) return false;

        DamageInfo info = DamageInfo.Basic(damage, _dir, knockback, knockbackY, hitstop);
        info.source = gameObject;
        DamageResult r = _player.TakeDamage(info);

        if (r == DamageResult.Dodged) CombatFeedback.Dodge(b.center);
        Detonate(r == DamageResult.Applied || r == DamageResult.Killed);
        return true;
    }

    /// <summary>被激光点阵打掉：小一号的火花，不算命中。</summary>
    public bool Intercept()
    {
        if (_dead) return false;
        int layerID = SortingLayer.NameToID("Gameplay");
        FxBurst.Spawn(transform.position, 0.55f, layerID, 15,
                      new Color(1f, 0.92f, 0.55f, 1f),
                      new Color(1f, 0.55f, 0.15f, 1f),
                      0.26f, 6, BuffFxAssets.Diamond, 0.28f, 1.15f, 2.4f);
        Detonate(false, silent: true);
        return true;
    }

    /// <summary>炸开消失。hit=true 表示真的打到玩家了（火花更大）。</summary>
    private void Detonate(bool hit, bool silent = false)
    {
        if (_dead) return;
        _dead = true;
        ProjectileRegistry.Remove(this);

        if (!silent)
        {
            int layerID = SortingLayer.NameToID("Gameplay");
            // 序列帧爆炸优先（橙色火球炸开 36 帧）；素材缺失才退回菱形火花
            if (VfxLibrary.Spawn(impactVfx, transform.position, hit ? 1.4f : 1.1f, 15, _dir) == null)
            {
                FxBurst.Spawn(transform.position, hit ? 1.16f : 0.78f, layerID, 15,
                              new Color(1f, 0.72f, 0.32f, 1f),
                              new Color(1f, 0.38f, 0.10f, 1f),
                              hit ? 0.40f : 0.28f, hit ? 12 : 7,
                              BuffFxAssets.Diamond, 0.32f, hit ? 1.75f : 1.2f,
                              hit ? 3.4f : 2.2f);
            }
        }
        Destroy(gameObject);
    }
}

/// <summary>
/// 导弹尾烟的一颗：复用同一个池，只做「放大 + 淡出」，不参与任何判定。
/// 单独成类是为了能挂在池对象上反复 Play，而不是每次 new 一个特效对象。
/// </summary>
public class MissileSmoke : MonoBehaviour
{
    [Tooltip("尺寸倍率：玩家导弹尾迹要更粗才在浅色天空上读得出来，敌人侧保持 1")]
    public float scaleMul = 1f;

    private SpriteRenderer _sr;
    private float _t;
    private float _life = 0.4f;
    private Color _base;

    private void Awake()
    {
        _sr = GetComponentInChildren<SpriteRenderer>();
        if (_sr != null) _base = _sr.color;
    }

    public void Play(float life)
    {
        _t = 0f;
        _life = Mathf.Max(0.05f, life);
        if (_sr != null) _sr.color = _base;
    }

    private void Update()
    {
        if (_sr == null) { gameObject.SetActive(false); return; }
        _t += Time.deltaTime;
        float k = Mathf.Clamp01(_t / _life);
        Color c = _base;
        c.a = (1f - k) * 0.55f;
        _sr.color = c;
        _sr.transform.localScale = Vector3.one * Mathf.Lerp(0.30f, 0.78f, k) * Mathf.Max(0.1f, scaleMul);
        if (k >= 1f) gameObject.SetActive(false);
    }
}
