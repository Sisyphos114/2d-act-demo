using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 热气球投弹手 · 运行时弹药实体（B 阶段，2026-11-14）。
/// 设计真源：Enemy/新角色动作设计_奶蛙与热气球投弹手.md §二「状态机与概率」。
///
/// 四种弹药共用这一个组件，只换 sprite / 数值 / 落地行为。
/// 弹药绝不进角色帧（设计硬禁令）：Reveal 靠 hold Draw 末帧 + 代码 spawn，
/// 所以 4 种弹药只用了 1 套角色动作，省 3 套素材、零额度。
///
/// 数值表（设计）：石头 R0.8/8、炸弹 R1.0/28、燃烧瓶 R2.5/4 每 0.5s 共 4s、核弹 R5/120。
/// </summary>
public class BomberAmmo : MonoBehaviour
{
    public enum Kind { Stone = 0, Bomb = 1, Molotov = 2, Nuke = 3 }

    [Header("由 BomberAI.SpawnAmmoFor 填充")]
    public Kind kind = Kind.Stone;
    public float damage = 8f;
    public float radius = 0.8f;
    public float fireDuration = 4f;
    public float fireTick = 0.5f;
    public GameObject owner;
    public float groundY = 3f;
    public LayerMask groundMask;

    [Header("抛物线")]
    public float gravity = 18f;
    public float vx = 2.6f;
    public float vy = 1.0f;

    private SpriteRenderer _sr;
    private BomberAI _ownerAI;
    private Vector2 _vel;
    private float _age;
    private bool _landed;
    private float _burnT;
    private float _tickT;
    private readonly HashSet<int> _hitIds = new HashSet<int>();

    public bool Landed { get { return _landed; } }
    public bool Finished { get; private set; }

    public void Init(Kind k, Sprite sprite, GameObject src, Vector3 pos, int dir, float gy, LayerMask mask)
    {
        kind = k;
        owner = src;
        groundY = gy;
        groundMask = mask;
        _ownerAI = src != null ? src.GetComponent<BomberAI>() : null;
        transform.position = pos;

        // 用 Ground 层射线校准落点；打不到就用 AI 传进来的 gy。
        if (mask.value != 0)
        {
            RaycastHit2D hit = Physics2D.Raycast(pos, Vector2.down, 40f, mask);
            if (hit.collider != null) groundY = hit.point.y;
        }

        _sr = GetComponent<SpriteRenderer>();
        if (_sr == null) _sr = gameObject.AddComponent<SpriteRenderer>();
        _sr.sprite = sprite;
        _sr.sortingLayerName = "Gameplay";
        _sr.sortingOrder = 12;

        _vel = new Vector2(dir * Mathf.Abs(vx), vy);
        _age = 0f;
        _landed = false;
        _burnT = 0f;
        _tickT = 0f;
        Finished = false;
        _hitIds.Clear();
    }

    private void Update()
    {
        if (Finished) return;
        float dt = Time.deltaTime;
        if (dt <= 0f) return;
        _age += dt;

        if (!_landed)
        {
            _vel.y -= gravity * dt;
            Vector3 p = transform.position;
            p.x += _vel.x * dt;
            p.y += _vel.y * dt;
            transform.position = p;
            transform.Rotate(0f, 0f, -220f * dt);
            if (p.y <= groundY || _age > 4f) Land();
            return;
        }

        if (kind == Kind.Molotov)
        {
            _burnT += dt;
            _tickT += dt;
            if (_tickT >= Mathf.Max(0.05f, fireTick))
            {
                _tickT = 0f;
                DamageInRadius(damage, false);
            }
            if (_burnT >= fireDuration) Finish();
        }
        else Finish();
    }

    private void Land()
    {
        _landed = true;
        Vector3 p = transform.position;
        p.y = groundY;
        transform.position = p;
        transform.rotation = Quaternion.identity;

        if (kind == Kind.Molotov)
        {
            // 火场：立刻结算一次，之后每 fireTick 一次，火场不是单发爆炸
            DamageInRadius(damage, false);
            _tickT = 0f;
            CombatFeedback.PlayFx("HitMid", p, 1);
            return;
        }

        bool heavy = kind == Kind.Nuke || kind == Kind.Bomb;
        DamageInRadius(damage, heavy);
        CombatFeedback.PlayFx(kind == Kind.Nuke ? "HitHeavy" : "HitMid", p, 1);
        // 核弹爆炸覆盖自身 → 强制 Crash → Death（设计平衡建议 2）
        if (kind == Kind.Nuke && _ownerAI != null) _ownerAI.ForceCrash();
    }

    private void DamageInRadius(float dmg, bool heavy)
    {
        Collider2D[] cols = Physics2D.OverlapCircleAll(transform.position, radius);
        for (int i = 0; i < cols.Length; i++)
        {
            Collider2D c = cols[i];
            if (c == null) continue;
            IDamageable target = c.GetComponentInParent<IDamageable>();
            if (target == null || target.IsDead) continue;
            Transform self = target.Self;
            int id = self != null ? self.gameObject.GetInstanceID() : c.gameObject.GetInstanceID();
            // 瞬发爆炸同一目标只结算一次；火场 DoT 每 tick 都要结算
            if (heavy && !_hitIds.Add(id)) continue;

            float dx = c.bounds.center.x - transform.position.x;
            float sign = Mathf.Abs(dx) < 0.01f ? 1f : Mathf.Sign(dx);
            DamageInfo info = new DamageInfo();
            info.damage = dmg;
            info.knockback = new Vector2(sign * (heavy ? 6.5f : 3.5f), heavy ? 4.5f : 2.5f);
            info.knockdown = heavy;
            info.heavy = heavy;
            info.hitstop = kind == Kind.Nuke ? 0.22f : (heavy ? 0.10f : 0.05f);
            info.poiseDamage = heavy ? 18f : 5f;
            info.source = gameObject;

            DamageResult r = target.TakeDamage(info);
            if (r == DamageResult.Applied || r == DamageResult.Killed)
                CombatFeedback.Hit(c.bounds.center, sign >= 0f ? 1 : -1, heavy ? 2 : 0);
        }
    }

    private void Finish()
    {
        if (Finished) return;
        Finished = true;
        Destroy(gameObject);
    }
}
