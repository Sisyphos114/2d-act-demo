using UnityEngine;

/// <summary>
/// 机甲的「激光点阵」—— 在机体前方铺一片会逐列扫亮的激光点，把穿过格点的飞行物烧掉。
///
/// 同样是「出体物件不进精灵帧」的落地：点阵是纯代码特效 + 纯代码判定，
/// 精灵侧只有机体姿态（挥斩 / 膝击 / 驻立），不会出现第二把武器、炮口、光束实体。
///
/// 为什么用「点阵」而不是一道连续光束：
///   · 连续光束需要两端锚点（机体 + 落点），在横版 2D 里很容易被读成「多了一把武器」；
///   · 点阵是离散的，天然不会被误认成机体部件，且能明确表达「拦截网」的语义；
///   · 逐列扫亮自带节奏，玩家能看出这是一次技能而不是背景装饰。
///
/// 判定：每列点亮时调 ProjectileRegistry.Intercept(...)，只打指定阵营的飞行物。
/// 不碰近战、不碰玩家本体（damage 默认 0），拦截成功由被拦截物自己播火花。
/// </summary>
[DisallowMultipleComponent]
public class MechaLaserGrid : MonoBehaviour
{
    [Header("网格")]
    public int cols = 6;
    public int rows = 3;
    public float colGap = 0.42f;
    public float rowGap = 0.34f;
    [Tooltip("网格整体相对发射点的前后偏移（世界单位），正值向角色正前方）")]
    public float forwardOffset = 0.55f;
    [Tooltip("整体高度偏移（世界单位），0 = 以发射点为纵向中心")]
    public float heightOffset = 0.30f;

    [Header("扫描")]
    public float scanTime = 0.85f;
    public float pointFade = 0.22f;

    [Header("拦截")]
    public float interceptRadius = 0.46f;
    public ProjectileTeam interceptTeam = ProjectileTeam.Player;
    [Tooltip("对玩家的直接伤害。0 = 纯拦截，不伤人（默认）")]
    public float damage = 0f;

    public static readonly Color GridColor = new Color(0.55f, 0.95f, 1f, 1f);
    public static readonly Color GridHot = new Color(1f, 1f, 1f, 1f);

    private struct Node
    {
        public Vector2 pos;
        public int col;
        public float litAt;      // <0 表示还没亮过
        public SpriteRenderer glow;
        public SpriteRenderer core;
    }

    private Node[] _nodes;
    private float _t;
    private float _dur;
    private int _lastCol = -1;
    private int _dir = 1;
    private Vector2 _origin;
    private PlayerStatusSim _player;
    private int _intercepted;

    public int Intercepted { get { return _intercepted; } }

    /// <summary>
    /// 在 owner 身前铺一片点阵。dir = 1 右 / -1 左（只影响网格向哪一侧展开）。
    /// 生成的 GameObject 用完自毁，不需要外部管理。
    /// forwardOffset &lt; 0 表示沿用组件默认值（必须在 Build 之前生效，否则格点已经排好了）。
    /// </summary>
    public static MechaLaserGrid Spawn(Transform owner, int dir, float duration = 0.9f,
                                      float forwardOffset = -1f)
    {
        GameObject go = new GameObject("MechaLaserGrid");
        MechaLaserGrid g = go.AddComponent<MechaLaserGrid>();
        g._dir = dir >= 0 ? 1 : -1;
        g._dur = Mathf.Max(0.2f, duration);
        g._origin = owner != null ? (Vector2)owner.position : Vector2.zero;
        if (forwardOffset >= 0f) g.forwardOffset = forwardOffset;
        g.Build();
        return g;
    }

    private void Build()
    {
        int layerID = SortingLayer.NameToID("Gameplay");
        _nodes = new Node[cols * rows];

        float halfH = (rows - 1) * rowGap * 0.5f;

        int i = 0;
        for (int c = 0; c < cols; c++)
        {
            for (int r = 0; r < rows; r++)
            {
                // 从机体侧向外展开：col 0 贴机体，col cols-1 最远
                float x = _origin.x + _dir * (forwardOffset + c * colGap);
                float y = _origin.y + heightOffset + (r * rowGap - halfH);

                SpriteRenderer glow = BuffFxAssets.Make(transform, "g" + i, BuffFxAssets.Dot,
                                                       BuffFxAssets.GlowMat, layerID, 16);
                glow.color = new Color(GridColor.r, GridColor.g, GridColor.b, 0f);
                glow.transform.position = new Vector3(x, y, 0f);
                glow.transform.localScale = Vector3.one * 0.30f;

                SpriteRenderer core = BuffFxAssets.Make(transform, "c" + i, BuffFxAssets.Dot,
                                                       BuffFxAssets.ColorMat, layerID, 17);
                core.color = new Color(GridHot.r, GridHot.g, GridHot.b, 0f);
                core.transform.position = new Vector3(x, y, 0f);
                core.transform.localScale = Vector3.one * 0.10f;

                _nodes[i] = new Node
                {
                    pos = new Vector2(x, y),
                    col = c,
                    litAt = -1f,
                    glow = glow,
                    core = core,
                };
                i++;
            }
        }
    }

    private void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        _t += dt;

        // 扫描头：0 → cols-1 走完 scanTime，然后整片一起淡出
        float scanDur = Mathf.Max(0.05f, scanTime);
        int head = Mathf.Clamp(Mathf.FloorToInt(_t / scanDur * cols), 0, cols - 1);
        if (head != _lastCol)
        {
            _lastCol = head;
            Ignite(head);
        }

        for (int i = 0; i < _nodes.Length; i++)
        {
            Node n = _nodes[i];
            if (n.litAt < 0f) continue;
            float k = Mathf.Clamp01((_t - n.litAt) / pointFade);
            float a = 1f - k;
            if (n.glow != null)
            {
                n.glow.color = new Color(GridColor.r, GridColor.g, GridColor.b, a * 0.85f);
                n.glow.transform.localScale = Vector3.one * Mathf.Lerp(0.30f, 0.52f, k);
            }
            if (n.core != null)
            {
                n.core.color = new Color(GridHot.r, GridHot.g, GridHot.b, a);
                n.core.transform.localScale = Vector3.one * Mathf.Lerp(0.12f, 0.26f, k);
            }
        }

        if (_t >= scanDur + pointFade + 0.05f) Destroy(gameObject);
    }

    /// <summary>点亮一整列，并在这一列每个格点上做一次拦截判定。</summary>
    private void Ignite(int col)
    {
        for (int i = 0; i < _nodes.Length; i++)
        {
            if (_nodes[i].col != col) continue;
            _nodes[i].litAt = _t;
            _nodes[i].glow.enabled = true;
            _nodes[i].core.enabled = true;

            int killed = ProjectileRegistry.Intercept(_nodes[i].pos, interceptRadius, interceptTeam);
            if (killed > 0) _intercepted += killed;
        }

        if (damage > 0.01f) DamagePlayerInColumn(col);
    }

    private void DamagePlayerInColumn(int col)
    {
        if (_player == null)
        {
            GameObject hero = GameObject.FindGameObjectWithTag("Player");
            if (hero != null) _player = hero.GetComponent<PlayerStatusSim>();
        }
        if (_player == null || _player.IsDead) return;

        Collider2D col2 = _player.GetComponent<Collider2D>();
        if (col2 == null) return;

        Bounds b = col2.bounds;
        for (int i = 0; i < _nodes.Length; i++)
        {
            if (_nodes[i].col != col) continue;
            Vector2 p = _nodes[i].pos;
            if (p.x < b.min.x || p.x > b.max.x || p.y < b.min.y || p.y > b.max.y) continue;

            DamageInfo info = DamageInfo.Basic(damage, _dir, 1.2f, 0.6f, 0.06f);
            info.source = gameObject;
            _player.TakeDamage(info);
            return;
        }
    }
}
