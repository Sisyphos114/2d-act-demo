using UnityEngine;

/// <summary>
/// 骷髅法师的「暗影弹」——代码 spawn 的独立投射物实体，**不是动画的一部分**。
///
/// 为什么不复用 EnemyArrow：
///   · 箭是程序生成的「杆 + 箭头 + 箭羽」，玩家一眼能认出是弓手射的；
///   · 法师的施法动作里手上是空的（素材里没有画弹丸），必须由代码生成，
///     否则就是「空手挥一下就掉血」；
///   · 箭参与弹反系统（ArrowParry），法球不该被刀打回去，两者语义不同。
///
/// 视觉：加法辉光 + 实心内芯（复用 BuffFxAssets.Dot，不占美术资源），
/// 飞行中轻微正弦浮动、命中/撞地时放一圈 FxBurst。
///
/// 判定：与 EnemyArrow 同口径 —— 不用 OnTriggerEnter2D（主角 z = -3.30，物理回调会因
/// z 轴不重叠失效），改成 x/y 轴 AABB 与玩家碰撞体比较。
/// 时间用 deltaTime：卡肉 / 时停时法球跟着一起停，和全场冻结一致。
/// </summary>
[DisallowMultipleComponent]
public class EnemyBolt : MonoBehaviour
{
    [Header("飞行")]
    public float speed = 8f;
    public float lifeTime = 2.6f;
    [Tooltip("上下浮动振幅（世界单位）。0 = 直线飞行")]
    public float waveAmplitude = 0.06f;
    public float waveHz = 2.2f;

    [Header("伤害")]
    public float damage = 9f;
    public float knockback = 2.4f;
    public float knockbackY = 1.2f;
    public float hitstop = 0.09f;

    private int _dir = 1;
    private float _life;
    private float _baseY;
    private float _phase;
    private bool _dead;
    private LayerMask _groundMask;
    private GameObject _owner;
    private PlayerStatusSim _player;
    private SpriteRenderer _glow;
    private SpriteRenderer _core;

    /// <summary>紫黑暗影弹的配色（与骷髅法师的紫袍 / 骨白形成对比）</summary>
    public static readonly Color BoltColor = new Color(0.72f, 0.42f, 1f, 1f);
    public static readonly Color BoltGlow = new Color(0.42f, 0.12f, 0.78f, 1f);

    /// <summary>
    /// 生成一发法球。from = 施法点（角色身前），dir = 1 右 / -1 左。
    /// groundMask 传 Ground 层，撞地就炸开消失（不穿地形）。
    /// </summary>
    public static EnemyBolt Spawn(Vector2 from, int dir, float damage, float speed,
                                  float hitstop, LayerMask groundMask, GameObject owner = null)
    {
        GameObject go = new GameObject("EnemyBolt");
        go.transform.position = new Vector3(from.x, from.y, 0f);

        EnemyBolt b = go.AddComponent<EnemyBolt>();
        b._dir = dir >= 0 ? 1 : -1;
        b.damage = damage;
        b.speed = Mathf.Max(1f, speed);
        b.hitstop = hitstop;
        b._groundMask = groundMask;
        b._owner = owner;
        b._baseY = from.y;
        b._phase = Random.value * Mathf.PI * 2f;

        // 视觉：外层加法辉光 + 内层实心球（两层同图不同材质，和 BuffFxAssets 的其它特效一致）
        int layerID = SortingLayer.NameToID("Gameplay");
        b._glow = BuffFxAssets.Make(go.transform, "glow", BuffFxAssets.Dot,
                                    BuffFxAssets.GlowMat, layerID, 12);
        b._glow.color = BoltGlow;
        b._glow.transform.localScale = Vector3.one * 1.35f;

        b._core = BuffFxAssets.Make(go.transform, "core", BuffFxAssets.Dot,
                                    BuffFxAssets.ColorMat, layerID, 13);
        b._core.color = BoltColor;
        b._core.transform.localScale = Vector3.one * 0.55f;

        return b;
    }

    private void Awake()
    {
        _player = null;
        // 纯位移，不参与物理（和 EnemyArrow 同口径）
        Rigidbody2D rb = GetComponent<Rigidbody2D>();
        if (rb != null) Destroy(rb);
    }

    private void Update()
    {
        if (_dead) return;
        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        _life += dt;
        if (_life >= lifeTime) { Explode(false); return; }

        Vector3 p = transform.position;
        p.x += _dir * speed * dt;
        // 正弦浮动：只改画面高度，判定跟着可见位置走，玩家能凭眼睛躲
        p.y = _baseY + Mathf.Sin(_life * Mathf.PI * 2f * waveHz + _phase) * waveAmplitude;
        transform.position = p;

        // 自转 + 呼吸，让「一团能量」看起来是活的
        float pulse = 1f + Mathf.Sin(_life * 9f) * 0.12f;
        if (_glow != null) _glow.transform.localScale = Vector3.one * (1.35f * pulse);
        if (_core != null) _core.transform.localScale = Vector3.one * (0.55f * (2f - pulse));

        // 撞墙 / 撞地
        if (_groundMask.value != 0 &&
            Physics2D.Raycast(transform.position, new Vector2(_dir, 0f), 0.22f, _groundMask).collider != null)
        {
            Explode(false);
            return;
        }

        if (HitsPlayer()) return;
        if (Mathf.Abs(transform.position.x) > 400f) Explode(false);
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
        if (p.x < b.min.x || p.x > b.max.x || p.y < b.min.y || p.y > b.max.y) return false;

        DamageInfo info = DamageInfo.Basic(damage, _dir, knockback, knockbackY, hitstop);
        info.source = gameObject;
        DamageResult r = _player.TakeDamage(info);

        if (r == DamageResult.Dodged) CombatFeedback.Dodge(b.center);
        Explode(r == DamageResult.Applied || r == DamageResult.Killed);
        return true;
    }

    /// <summary>炸开消失。hit=true 表示真的打中了（火花更亮、伤害已结算）。</summary>
    private void Explode(bool hit)
    {
        if (_dead) return;
        _dead = true;

        int layerID = SortingLayer.NameToID("Gameplay");
        FxBurst.Spawn(transform.position, hit ? 1.0f : 0.6f, layerID, 13,
                      new Color(0.72f, 0.42f, 1f, 1f),
                      new Color(0.45f, 0.15f, 0.85f, 1f),
                      hit ? 0.34f : 0.22f, hit ? 8 : 4,
                      BuffFxAssets.Diamond, 0.30f, hit ? 1.55f : 1.0f, hit ? 3.0f : 1.6f);

        Destroy(gameObject);
    }
}
