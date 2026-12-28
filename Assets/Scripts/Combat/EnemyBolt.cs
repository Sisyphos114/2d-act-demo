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
/// 视觉：外层加法辉光 + 实心内芯（复用 BuffFxAssets.Dot，不占美术资源），
/// 飞行中轻微正弦浮动、命中/撞地时放一圈 FxBurst。
///
/// 2026-12-07 起：装了 VFX 素材（VfxLibrary）后，弹体与爆点都换成序列帧 prefab
/// （火球 / 冰棱 / 暗影球），Dot 球退为**兜底**——素材缺失时战斗照常进行，不会因为
/// 少一张图就变成"空手挥一下就掉血"。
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

    [Header("特效（VfxLibrary 名，空 = 用代码生成的 Dot 球兜底）")]
    public string projectileVfx;
    public string impactVfx;
    [Tooltip("prefab 之上的额外倍率（prefab 自身已放 2 倍）。\n" +
             "Pocket Battle VFX 的弹体帧是 96×48、球体本身只有 ~0.3u 直径，\n" +
             "2.0 = 球体约 0.6~0.7u，对 1.7~3.3u 高的角色才读得出「一颗球」")]
    public float vfxScale = 2f;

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
    // 爆炸配色 / 余火种类（2026-12-25：粒子爆炸 + 地面燃烧用）
    private Color _fxCore = BoltColor;
    private Color _fxGlow = BoltGlow;
    private int _burnKind;      // 0 其它（只出粒子爆点） / 1 火（火焰 + 地面余火） / 2 冰（霜雾 + 地面冷雾）

    // 高位斜射：吐息类（冰霜巨龙从 4.27u 高的嘴发出）必须向下收敛到玩家胸口，
    // 否则平飞会从 1.6u 高的玩家头顶掠过。低于该阈值时保持直线（骷髅法师/弩手等）。
    private const float DescendTrigger = 0.9f;
    private bool _descend;
    private float _startX;
    private float _aimFromY;
    private float _aimToY;
    private float _aimDist;

    /// <summary>紫黑暗影弹的配色（与骷髅法师的紫袍 / 骨白形成对比）</summary>
    public static readonly Color BoltColor = new Color(0.72f, 0.42f, 1f, 1f);
    public static readonly Color BoltGlow = new Color(0.42f, 0.12f, 0.78f, 1f);

    /// <summary>
    /// 生成一发法球。from = 施法点（角色身前），dir = 1 右 / -1 左。
    /// groundMask 传 Ground 层，撞地就炸开消失（不穿地形）。
    /// 不带颜色 = 骷髅法师的紫黑暗影弹。
    /// </summary>
    public static EnemyBolt Spawn(Vector2 from, int dir, float damage, float speed,
                                  float hitstop, LayerMask groundMask, GameObject owner = null)
    {
        return Spawn(from, dir, damage, speed, hitstop, groundMask, owner, BoltColor, BoltGlow, null, null);
    }

    /// <summary>
    /// 带配色的重载：飞龙的火焰吐息用橙红（core），辉光取暗一档的暖色。
    /// 只影响这一发的两层 SpriteRenderer，静态 BoltColor 仍是默认紫。
    /// </summary>
    public static EnemyBolt Spawn(Vector2 from, int dir, float damage, float speed,
                                  float hitstop, LayerMask groundMask, GameObject owner,
                                  Color core, Color glow)
    {
        return Spawn(from, dir, damage, speed, hitstop, groundMask, owner, core, glow, null, null);
    }

    /// <summary>
    /// 完整重载：再指定序列帧特效名（VfxLibrary 里的 prefab 名）。
    /// projectileVfx 有值时弹体外观整个交给 prefab（Dot 球不再生成）；
    /// impactVfx 有值时命中/撞地的炸点用它，否则退回 FxBurst。
    /// </summary>
    public static EnemyBolt Spawn(Vector2 from, int dir, float damage, float speed,
                                  float hitstop, LayerMask groundMask, GameObject owner,
                                  Color core, Color glow,
                                  string projectileVfx, string impactVfx, float vfxScale = 1f)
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
        b._startX = from.x;
        b.projectileVfx = projectileVfx;
        b.impactVfx = impactVfx;
        b.vfxScale = vfxScale;
        b._fxCore = core;
        b._fxGlow = glow;
        // 余火种类：火球 → 橙色火苗，冰棱 → 冷蓝霜雾；其余元素（暗影 / 幽魂 / 奥术）只出粒子爆点不留地面火
        if (projectileVfx == VfxLibrary.Fireball || impactVfx == VfxLibrary.ImpactFire) b._burnKind = 1;
        else if (projectileVfx == VfxLibrary.IceShards || impactVfx == VfxLibrary.ImpactIce) b._burnKind = 2;

        // 高位斜射：发射点明显高于玩家胸口时，按「到玩家水平距离」把高度线性收敛到胸口。
        // 视觉上就是龙从高处吐息斜射下来，也保证 AABB 判定能真正碰到人。
        b._aimFromY = from.y;
        b._aimToY = from.y;
        b._aimDist = 4f;
        GameObject hero = GameObject.FindGameObjectWithTag("Player");
        if (hero != null)
        {
            Collider2D heroCol = hero.GetComponent<Collider2D>();
            if (heroCol != null) b._aimToY = heroCol.bounds.center.y;
            b._aimDist = Mathf.Max(1.5f, Mathf.Abs(hero.transform.position.x - from.x));
            b._descend = from.y - b._aimToY > DescendTrigger;
        }

        // 视觉：优先序列帧 prefab（火球/冰棱/暗影球），装不上再退回「外层加法辉光 + 内层实心球」
        int layerID = SortingLayer.NameToID("Gameplay");
        if (VfxLibrary.Has(b.projectileVfx))
        {
            // 弹体的 prefab 自带 loop=true（飞行中一直循环），帧率 30fps；
            // 根节点 pivot 在帧中心，直接挂在自己身上、本地坐标归零即可。
            VfxLibrary.Attach(b.projectileVfx, b.transform, vfxScale, 14, b._dir);
        }
        else
        {
            b._glow = BuffFxAssets.Make(go.transform, "glow", BuffFxAssets.Dot,
                                        BuffFxAssets.GlowMat, layerID, 12);
            b._glow.color = glow;
            b._glow.transform.localScale = Vector3.one * 1.35f;

            b._core = BuffFxAssets.Make(go.transform, "core", BuffFxAssets.Dot,
                                        BuffFxAssets.ColorMat, layerID, 13);
            b._core.color = core;
            b._core.transform.localScale = Vector3.one * 0.55f;
        }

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
        float wave = Mathf.Sin(_life * Mathf.PI * 2f * waveHz + _phase) * waveAmplitude;
        if (_descend)
        {
            float t = Mathf.Clamp01(Mathf.Abs(p.x - _startX) / _aimDist);
            p.y = Mathf.Lerp(_aimFromY, _aimToY, t * t * (3f - 2f * t)) + wave;
        }
        else
        {
            p.y = _baseY + wave;
        }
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

    /// <summary>炸开消失。hit=true 表示真的打中了（爆炸更大、伤害已结算）。</summary>
    private void Explode(bool hit)
    {
        if (_dead) return;
        _dead = true;

        // 粒子爆炸（2026-12-25）：白热闪爆 + 火团 + 冲击环 + 火星 + 余烬 + 烟（冰棱 = 冷色 + 碎冰 + 霜雾）。
        // 配色沿用弹体 core/glow，火球 / 冰棱 / 暗影弹各是各的颜色；返回 null（资源异常）时回退旧序列帧 / FxBurst。
        int layerID = SortingLayer.NameToID("Gameplay");
        GameObject ex = BoltExplosionSim.Spawn(transform.position, _dir, _fxCore, _fxGlow, _burnKind == 2,
                                               hit ? 1.0f : 0.82f, 54);
        if (ex == null)
        {
            GameObject fx = VfxLibrary.Spawn(impactVfx, transform.position, hit ? 1.35f : 1.0f,
                                             13, _dir, false);
            if (fx == null)
            {
                FxBurst.Spawn(transform.position, hit ? 1.0f : 0.6f, layerID, 13,
                              _fxCore, _fxGlow,
                              hit ? 0.34f : 0.22f, hit ? 8 : 4,
                              BuffFxAssets.Diamond, 0.30f, hit ? 1.55f : 1.0f, hit ? 3.0f : 1.6f);
            }
        }

        // 爆炸后地面余火（粒子）：在爆炸点正下方找地面，留 2 处小火堆自己烧 2~3 秒
        if (_burnKind == 1)
            BreathParticles.BurnSpot(transform.position, _groundMask, BreathParticles.FireColors, 3, 1.0f);
        else if (_burnKind == 2)
            BreathParticles.BurnSpot(transform.position, _groundMask, BreathParticles.FrostColors, 2, 0.95f);

        Destroy(gameObject);
    }
}
