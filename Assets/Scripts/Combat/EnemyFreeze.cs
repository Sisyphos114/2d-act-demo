using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 完美闪避的「时停」服务：**只冻结触发那一刻画面中已经存在的怪物**。
///
/// 与旧的 TimeSlow（全局 timeScale=0.35）的区别：
///   · 完全不动 Time.timeScale —— 玩家、UI、特效、HitStop 都按正常真实时间跑。
///     于是「玩家侧时间补偿 / Animator.speed 补偿 / 闪避位移速度补偿」这一整套都不再需要，
///     也不会再出现 HitStop 与慢放抢 timeScale、起手被冻结住不动之类的坑。
///   · 冻结对象是一次**快照**：Request 时抓场上所有 Enemy 层碰撞体 + 已在飞的敌方箭。
///     之后刷出来的怪、新射出的箭都不在快照里、照常行动 —— 正好是「冻结画面中已有的怪物」。
///
/// 冻结做了三件事：
///   ① 位置 / 速度钉住：AI 每帧写入的 velocity 会被清掉，transform 回拨到冻结瞬间；
///   ② 画面定格：Animator.speed = 0，且直接换 sprite 的怪也回拨到冻结那一帧；
///   ③ 攻击打不到玩家：PlayerStatusSim.TakeDamage 用 IsFrozenSource(info.source) 统一拦截。
/// 玩家仍然可以正常打怪 —— 碰撞体和 EnemyHealth 始终保持启用，没有禁用任何脚本，
/// 所以不会触发 OnDisable 里的令牌释放 / EnemyGroup 注销，也不会打断正在跑的攻击协程。
///
/// 用法：`EnemyFreeze.Request(0.45f);`  不需要配对调用，到期自动恢复。
/// </summary>
public static class EnemyFreeze
{
    /// <summary>冻结结束时刻（unscaledTime）</summary>
    private static float _endAt;
    /// <summary>被冻结对象及其所有子物体的 instanceID（info.source 可能是子物体）</summary>
    private static readonly HashSet<int> _frozenIds = new HashSet<int>();
    private static readonly List<FreezeAgent> _agents = new List<FreezeAgent>();
    /// <summary>每只怪一套冰霜表现（独立 GameObject，不进 FreezeAgent 的 SpriteRenderer 快照）</summary>
    private static readonly List<FreezeVisual> _visuals = new List<FreezeVisual>();
    private static Runner _runner;

    public static bool IsActive { get { return _endAt > 0f && Time.unscaledTime < _endAt; } }

    /// <summary>
    /// 冻结当前画面里已有的怪。duration 用真实时间（秒）。
    /// 连续触发会**重新抓一次快照**（把这段时间里新进场的怪也纳入），计时从头开始。
    /// </summary>
    public static void Request(float duration)
    {
        if (duration <= 0f) return;
        EnsureRunner();
        Release();                       // 先解冻上一批，避免叠加 agent / 残留 gravityScale

        foreach (var col in Object.FindObjectsOfType<Collider2D>())
        {
            if (col == null || col.gameObject.layer != PhysicsLayers.EnemyLayer) continue;
            Add(col.gameObject);
        }
        // 已经在飞的箭也算「画面中已有的」：一起定住，否则时停里凭空飞来一箭很割裂
        foreach (var arrow in Object.FindObjectsOfType<EnemyArrow>())
            // 只冻结「仍是敌方来箭」的：已被打落 / 弹飞 / 弹反的箭由自己的状态机接管，
            // 再钉住会出现「金箭停在半空不动」的穿帮。
            if (arrow != null && arrow.IsHostile) Add(arrow.gameObject);

        _endAt = Time.unscaledTime + duration;
    }

    /// <summary>伤害来源是否属于被冻结的那批怪（向上查父级，兼容子物体 / 箭）</summary>
    public static bool IsFrozenSource(GameObject src)
    {
        if (!IsActive || src == null) return false;
        Transform t = src.transform;
        while (t != null)
        {
            if (_frozenIds.Contains(t.gameObject.GetInstanceID())) return true;
            t = t.parent;
        }
        return false;
    }

    /// <summary>立即解冻（切场景 / 退出 Play / 调试用）</summary>
    public static void ForceReset() { Release(); }

    private static void Add(GameObject go)
    {
        if (go == null) return;
        if (_frozenIds.Contains(go.GetInstanceID())) return;

        foreach (var t in go.GetComponentsInChildren<Transform>(true))
            _frozenIds.Add(t.gameObject.GetInstanceID());

        var agent = go.GetComponent<FreezeAgent>();
        if (agent == null) agent = go.AddComponent<FreezeAgent>();
        agent.Setup();
        _agents.Add(agent);

        // 冰霜表现：先 setup 冻结代理再挂特效，顺序上保证快照里不含任何特效渲染器。
        var vis = FreezeVisual.Attach(go);
        if (vis != null) _visuals.Add(vis);
    }

    private static void Release()
    {
        for (int i = 0; i < _agents.Count; i++)
        {
            var a = _agents[i];
            if (a == null) continue;
            a.Restore();
            Object.Destroy(a);
        }
        _agents.Clear();

        // 解冻：让每套冰霜播碎裂环并淡出（不是硬 Destroy，否则冰壳会「啪」地消失）。
        // 特效自己会在 0.3s 后自毁，这里只负责通知，之后不再持有引用。
        for (int i = 0; i < _visuals.Count; i++)
        {
            var v = _visuals[i];
            if (v != null) v.Thaw();
        }
        _visuals.Clear();
        _frozenIds.Clear();
        _endAt = 0f;
    }

    private static void EnsureRunner()
    {
        if (_runner != null) return;
        GameObject go = new GameObject("[EnemyFreeze]");
        Object.DontDestroyOnLoad(go);
        _runner = go.AddComponent<Runner>();
    }

    private class Runner : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap() { EnsureRunner(); }

        void Update()
        {
            if (_endAt > 0f && Time.unscaledTime >= _endAt) Release();
        }
    }

    /// <summary>
    /// 挂在每只被冻结的怪身上。LateUpdate 在 AI 的 Update 之后执行，
    /// 正好把这一帧 AI 刚写进去的位移 / 速度 / sprite 全部压回去。
    /// </summary>
    private class FreezeAgent : MonoBehaviour
    {
        private Transform _t;
        private Vector3 _frozenPos;
        private Rigidbody2D _rb;
        private float _savedGravity;
        private Animator[] _anims;
        private float[] _savedSpeeds;
        private SpriteRenderer[] _srs;
        private Sprite[] _savedSprites;
        private bool _restored;

        public void Setup()
        {
            _t = transform;
            _frozenPos = _t.position;

            _rb = GetComponent<Rigidbody2D>();
            if (_rb != null)
            {
                _savedGravity = _rb.gravityScale;
                _rb.gravityScale = 0f;
                _rb.velocity = Vector2.zero;
            }

            _anims = GetComponentsInChildren<Animator>(true);
            _savedSpeeds = new float[_anims.Length];
            for (int i = 0; i < _anims.Length; i++)
            {
                _savedSpeeds[i] = _anims[i].speed;
                _anims[i].speed = 0f;
            }

            _srs = GetComponentsInChildren<SpriteRenderer>(true);
            _savedSprites = new Sprite[_srs.Length];
            for (int i = 0; i < _srs.Length; i++) _savedSprites[i] = _srs[i].sprite;
        }

        void LateUpdate()
        {
            if (!IsActive || _restored) return;
            _t.position = _frozenPos;
            if (_rb != null) _rb.velocity = Vector2.zero;
            for (int i = 0; i < _anims.Length; i++)
                if (_anims[i] != null) _anims[i].speed = 0f;
            for (int i = 0; i < _srs.Length; i++)
                if (_srs[i] != null) _srs[i].sprite = _savedSprites[i];
        }

        public void Restore()
        {
            if (_restored) return;
            _restored = true;
            if (_rb != null) _rb.gravityScale = _savedGravity;
            if (_anims != null)
                for (int i = 0; i < _anims.Length; i++)
                    if (_anims[i] != null) _anims[i].speed = _savedSpeeds[i];
            // sprite 不强行还原：下一帧 AI / Animator 会自己接上当前姿势
        }

        void OnDestroy() { Restore(); }
    }
}
