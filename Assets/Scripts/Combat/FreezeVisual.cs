using UnityEngine;

/// <summary>
/// 单只怪「被时停冻结」的冰霜表现。由 EnemyFreeze 在快照抓到对象时挂一个，
/// Release（解冻 / 重新 Request）时调 Thaw() 播碎裂淡出。
///
/// 关键设计：特效是**独立 GameObject**，不挂在怪身上。
///   FreezeAgent.Setup() 会 GetComponentsInChildren&lt;SpriteRenderer&gt;(true) 存一帧 sprite，
///   并在 LateUpdate 里把整棵子树回拨 —— 如果冰壳是怪的子物体，它会被一起回拨、
///   还会被算进冻结快照，自相矛盾。独立对象只需每帧读本体 sprite / bounds 同步即可。
///
/// 视觉四层：
///   ① 冰壳：直接复制本体当前帧 sprite，半透明冷蓝盖在怪身上 + 一层加法描边 ⇒ 精确剪影的「结冰」
///   ② 霜环：缓慢旋转的六角冰环 + 反向旋转的大雪花
///   ③ 漂浮冰晶：4 片小雪花绕怪缓慢升降
///   ④ 冻结瞬间冰爆环、解冻时碎裂环（通用 FxBurst）
/// </summary>
public class FreezeVisual : MonoBehaviour
{
    private static readonly Color IceColor = new Color(0.30f, 0.72f, 1f, 1f);
    private static readonly Color IceGlow = new Color(0.70f, 0.92f, 1f, 1f);

    private const float FadeInTime = 0.08f;
    private const float ThawTime = 0.30f;

    private GameObject _target;
    private SpriteRenderer _bodySr;              // 怪的主渲染器（bounds 最大的那个）
    private Transform _bodyTr;
    private int _layerID;
    private int _order;

    // ① 冰壳（复制本体 sprite）
    private SpriteRenderer _shellGlow;
    private SpriteRenderer _shellColor;
    // ② 霜环
    private SpriteRenderer _frostGlow, _frostColor, _snow;
    private Transform _frostGlowTr, _frostColorTr, _snowTr;
    // ③ 漂浮冰晶
    private SpriteRenderer[] _shards;
    private Transform[] _shardTrs;

    private float _fade;
    private float _size = 1f;
    private bool _thawing;
    private float _thawT;
    private Vector3 _lastCenter;

    // ============================================================
    // 对外
    // ============================================================
    /// <summary>给一只刚被冻结的怪挂上冰霜表现；返回实例供 EnemyFreeze 在解冻时通知。</summary>
    public static FreezeVisual Attach(GameObject target)
    {
        if (target == null) return null;

        var go = new GameObject("[Fx_EnemyFreeze]");
        var fx = go.AddComponent<FreezeVisual>();
        fx.Setup(target);
        return fx;
    }

    /// <summary>解冻：放一次碎裂环，然后 0.3s 内淡出所有层并自毁。可重复调用。</summary>
    public void Thaw()
    {
        if (_thawing) return;
        _thawing = true;
        _thawT = 0f;

        FxBurst.Spawn(_lastCenter, _size, _layerID, _order + 12,
                      IceColor, IceGlow,
                      life: 0.34f, sparks: 7, sparkSprite: BuffFxAssets.Diamond,
                      ringFrom: 0.55f, ringTo: 1.65f, sparkSpeed: 2.1f, coreMul: 0.22f);
    }

    private void Setup(GameObject target)
    {
        _target = target;
        _bodySr = PickMainRenderer(target);
        if (_bodySr == null)
        {
            // 没有精灵的碰撞体（纯逻辑对象）：只留一个淡霜环，别报错
            _bodySr = null;
            _layerID = 0;
            _order = 0;
            _lastCenter = target.transform.position;
            _size = 1f;
        }
        else
        {
            _bodyTr = _bodySr.transform;
            _layerID = _bodySr.sortingLayerID;
            _order = _bodySr.sortingOrder;
            Bounds b = _bodySr.bounds;
            _lastCenter = b.center;
            _size = Mathf.Max(0.6f, Mathf.Max(b.size.x, b.size.y));
        }
        transform.position = _lastCenter;

        int hi = _order + 18;

        // ---- ① 冰壳：复制本体形状的冷蓝覆盖层 + 加法描边 ----
        _shellGlow = BuffFxAssets.Make(transform, "iceShellGlow", null,
                                       BuffFxAssets.GlowMat, _layerID, hi);
        _shellColor = BuffFxAssets.Make(transform, "iceShellColor", null,
                                        BuffFxAssets.ColorMat, _layerID, hi + 1);

        // ---- ② 霜环：六角冰环双层 + 反向转的大雪花 ----
        BuffFxAssets.MakeDual(transform, "frostRing", BuffFxAssets.HexRing, _layerID, hi + 2,
                              out _frostGlow, out _frostColor);
        _frostGlowTr = _frostGlow.transform;
        _frostColorTr = _frostColor.transform;
        _snow = BuffFxAssets.Make(transform, "frostSnow", BuffFxAssets.Snowflake,
                                  BuffFxAssets.GlowMat, _layerID, hi + 4);
        _snowTr = _snow.transform;

        // ---- ③ 漂浮冰晶 ----
        _shards = new SpriteRenderer[4];
        _shardTrs = new Transform[4];
        for (int i = 0; i < 4; i++)
        {
            _shards[i] = BuffFxAssets.Make(transform, "shard" + i, BuffFxAssets.Snowflake,
                                           BuffFxAssets.GlowMat, _layerID, hi + 5);
            _shardTrs[i] = _shards[i].transform;
        }

        // ---- ④ 冻结瞬间的冰爆 ----
        FxBurst.Spawn(_lastCenter, _size, _layerID, _order + 10,
                      IceColor, IceGlow,
                      life: 0.38f, sparks: 8, sparkSprite: BuffFxAssets.Snowflake,
                      ringFrom: 0.32f, ringTo: 1.45f, sparkSpeed: 2.2f, coreMul: 0.34f);

        Apply(0f);
    }

    /// <summary>挑 bounds 面积最大的可见精灵作为「本体」（避开武器 / 阴影之类的小渲染器）</summary>
    private static SpriteRenderer PickMainRenderer(GameObject target)
    {
        SpriteRenderer best = null;
        float bestArea = 0f;
        foreach (var sr in target.GetComponentsInChildren<SpriteRenderer>(true))
        {
            if (sr == null || !sr.enabled || sr.sprite == null) continue;
            Bounds b = sr.bounds;
            float area = b.size.x * b.size.y;
            if (area > bestArea) { bestArea = area; best = sr; }
        }
        return best;
    }

    // ============================================================
    // 每帧（真实时间）
    // ============================================================
    private void Update()
    {
        float dt = Time.unscaledDeltaTime;
        float now = Time.unscaledTime;

        if (_thawing)
        {
            _thawT += dt;
            _fade = Mathf.Clamp01(1f - _thawT / ThawTime);
            Apply(_fade);
            if (_thawT >= ThawTime) { Destroy(gameObject); return; }
            return;
        }

        // 目标被销毁（玩家在时停里把怪打死了）→ 自己解冻，别留下悬空的冰壳
        if (_target == null) { Thaw(); return; }
        if (_fade < 1f) _fade = Mathf.Clamp01(_fade + dt / FadeInTime);

        // 同步本体：位置 / 尺寸 / sprite / 翻转（冻结期间 AI 仍会写，回拨由 FreezeAgent 负责）
        if (_bodySr != null)
        {
            Bounds b = _bodySr.bounds;
            _lastCenter = b.center;
            _size = Mathf.Max(0.6f, Mathf.Max(b.size.x, b.size.y));
            _layerID = _bodySr.sortingLayerID;
            _order = _bodySr.sortingOrder;

            for (int i = 0; i < 2; i++)
            {
                SpriteRenderer sh = i == 0 ? _shellGlow : _shellColor;
                sh.sprite = _bodySr.sprite;
                sh.flipX = _bodySr.flipX;
                sh.flipY = _bodySr.flipY;
                sh.transform.position = b.center;
                sh.transform.rotation = _bodyTr.rotation;
                sh.transform.localScale = _bodyTr.lossyScale;
                sh.sortingLayerID = _layerID;
                sh.sortingOrder = _order + 18 + i;
            }
        }
        else
        {
            _lastCenter = _target.transform.position;
        }
        transform.position = _lastCenter;

        Apply(_fade);
    }

    private void Apply(float a)
    {
        // ---- ① 冰壳 ----
        if (_shellGlow != null)
        {
            _shellGlow.color = new Color(IceGlow.r, IceGlow.g, IceGlow.b, a * 0.20f);
            _shellColor.color = new Color(IceColor.r, IceColor.g, IceColor.b, a * 0.44f);
        }

        // ---- ② 霜环 ----
        float rot = Time.unscaledTime * 14f;
        float fs = _size * (1.20f + 0.04f * Mathf.Sin(rot * 0.4f));
        var fscale = new Vector3(fs, fs, 1f);
        Quaternion fq = Quaternion.Euler(0f, 0f, rot);
        _frostGlowTr.rotation = fq; _frostColorTr.rotation = fq;
        _frostGlowTr.localScale = fscale; _frostColorTr.localScale = fscale;
        _frostGlow.color = new Color(IceGlow.r, IceGlow.g, IceGlow.b, a * 0.32f);
        _frostColor.color = new Color(IceColor.r, IceColor.g, IceColor.b, a * 0.60f);

        float ss = _size * 0.88f;
        _snowTr.localScale = new Vector3(ss, ss, 1f);
        _snowTr.rotation = Quaternion.Euler(0f, 0f, -rot * 0.7f);
        _snow.color = new Color(IceGlow.r, IceGlow.g, IceGlow.b, a * 0.24f);

        // ---- ③ 漂浮冰晶 ----
        for (int i = 0; i < _shards.Length; i++)
        {
            float ang = i * 90f + rot * 0.9f;
            float rad = ang * Mathf.Deg2Rad;
            float r = _size * 0.62f;
            float bob = Mathf.Sin(Time.unscaledTime * 2.3f + i * 1.7f) * _size * 0.08f;
            _shardTrs[i].localPosition = new Vector3(Mathf.Cos(rad) * r,
                                                      Mathf.Sin(rad) * r + bob, 0f);
            _shardTrs[i].rotation = Quaternion.Euler(0f, 0f, ang * 0.5f);
            float s = _size * 0.20f;
            _shardTrs[i].localScale = new Vector3(s, s, 1f);
            _shards[i].color = new Color(IceGlow.r, IceGlow.g, IceGlow.b, a * 0.70f);
        }
    }
}
