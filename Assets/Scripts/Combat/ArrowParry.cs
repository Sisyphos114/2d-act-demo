using UnityEngine;

/// <summary>打中箭矢的是哪一招（决定普通偏转时的去向，也决定完美率档位）。</summary>
public enum ArrowHitKind
{
    UpSlash,          // 轻攻击 L1 上挑 → 弹飞
    DownSlash,        // 轻攻击 L2 下劈 → 掉落
    HorizontalSlash,  // 轻攻击 L3 横斩 → 弹飞
    Heavy,            // 蓄力重击 → 弹飞（完美率比轻攻击高）
    YParry            // Y 主动招架 → 完美率最高
}

/// <summary>
/// 箭矢偏转 / 弹反的唯一判定入口。
///
/// 两条触发路径：
///   ① **攻击打中箭**：轻攻击三段 / 蓄力重击在判定段每帧调 TryHitBox，
///      用 x/y AABB 扫 EnemyArrow.All（箭没有 Collider2D，OverlapBoxAll 扫不到它）。
///   ② **Y 主动招架**：按 Y 起手时开一个短窗口，Runner 每帧把范围内的来箭吸过来弹反，
///      不要求攻击盒精确命中 —— 这就是「主动弹反」比挥刀碰运气更稳的原因。
///
/// 判定顺序（Resolve）：
///   完美时机 = 箭到主角的水平距离 ≤ 对应窗口（普通攻击窄 / Y 宽）
///             且通过对应档位的成功率；成功 → Reflect 打回敌人并结算伤害。
///   否则     → Deflect：下劈打落（垂直掉落），上挑 / 横斩 / 重击弹飞（斜上飞出），
///             两种都不再伤人。
///
/// 每支箭只能被结算一次：Fate 一旦离开 Incoming，后续扫描全部跳过。
/// </summary>
public static class ArrowParry
{
    private static ArrowParrySettings _cfg;
    private static Runner _runner;

    // 验证 / 调试计数（不参与逻辑）
    public static int DeflectCount { get; private set; }
    public static int ReflectCount { get; private set; }
    public static int YParryCount { get; private set; }
    public static string LastLog { get; private set; }

    private static readonly Color DeflectColor = new Color(0.26f, 0.60f, 1f, 1f);
    private static readonly Color DeflectGlow = new Color(0.74f, 0.90f, 1f, 1f);
    private static readonly Color ReflectColor = new Color(1f, 0.66f, 0.14f, 1f);
    private static readonly Color ReflectGlow = new Color(1f, 0.92f, 0.62f, 1f);

    /// <summary>由 ArrowParrySettings.Awake 注册（场景里挂的那一份）。</summary>
    public static void Configure(ArrowParrySettings s)
    {
        if (s != null) _cfg = s;
    }

    private static ArrowParrySettings Cfg
    {
        get
        {
            if (_cfg != null) return _cfg;
            // 兜底：新场景没挂组件时也能按默认值工作，不至于静默失效
            var go = new GameObject("[ArrowParrySettings]");
            _cfg = go.AddComponent<ArrowParrySettings>();
            return _cfg;
        }
    }

    // ============================================================
    // 路径①：攻击判定盒
    // ============================================================
    /// <summary>
    /// 在攻击判定段调用。center/size 与打敌人的 OverlapBox 用同一份数据，
    /// 所以「刀刃扫到箭」和「刀刃扫到怪」的空间范围完全一致。
    /// 返回本次处理了几支箭。
    /// </summary>
    public static int TryHitBox(Vector2 center, Vector2 size, ArrowHitKind kind,
                                int playerDir, Transform player)
    {
        if (player == null) return 0;
        ArrowParrySettings c = Cfg;
        float hx = size.x * 0.5f + c.arrowPad;
        float hy = size.y * 0.5f + c.arrowPad;
        int handled = 0;

        // 倒序遍历：Resolve 可能让箭进入销毁流程，虽然 OnDisable 才移除，倒序更稳
        for (int i = EnemyArrow.All.Count - 1; i >= 0; i--)
        {
            EnemyArrow a = i < EnemyArrow.All.Count ? EnemyArrow.All[i] : null;
            if (a == null || !a.IsHostile) continue;
            Vector3 p = a.transform.position;
            if (Mathf.Abs(p.x - center.x) > hx || Mathf.Abs(p.y - center.y) > hy) continue;
            if (Resolve(a, kind, playerDir, player)) handled++;
        }
        return handled;
    }

    // ============================================================
    // 路径②：Y 主动招架窗口
    // ============================================================
    /// <summary>按 Y（招架防反 / 撤步斩）起手时开窗口。</summary>
    public static void OpenYParry(Transform player, int dir)
    {
        if (player == null) return;
        ArrowParrySettings c = Cfg;
        if (c.yParryDuration <= 0f || c.yParryRange <= 0f) return;
        EnsureRunner();
        _runner.Begin(player, dir, c.yParryDuration, c.yParryRange);
    }

    private static void EnsureRunner()
    {
        if (_runner != null) return;
        var go = new GameObject("[ArrowParry]");
        Object.DontDestroyOnLoad(go);
        _runner = go.AddComponent<Runner>();
    }

    private class Runner : MonoBehaviour
    {
        private Transform _player;
        private int _dir;
        private float _until;
        private float _range;

        public void Begin(Transform player, int dir, float duration, float range)
        {
            _player = player;
            _dir = dir >= 0 ? 1 : -1;
            _range = range;
            _until = Time.unscaledTime + duration;
        }

        void Update()
        {
            if (_until <= 0f) return;
            if (Time.unscaledTime >= _until) { _until = 0f; _player = null; return; }
            if (_player == null) { _until = 0f; return; }
            ScanYWindow(_player, _dir, _range);
        }
    }

    private static void ScanYWindow(Transform player, int dir, float range)
    {
        for (int i = EnemyArrow.All.Count - 1; i >= 0; i--)
        {
            EnemyArrow a = i < EnemyArrow.All.Count ? EnemyArrow.All[i] : null;
            if (a == null || !a.IsHostile) continue;

            Vector3 p = a.transform.position;
            float dx = player.position.x - p.x;
            // 只接「正朝主角飞来」的箭，别把背后飞走的箭也吸回来
            if (dx * a.Dir <= 0f) continue;
            if (Mathf.Abs(dx) > range) continue;
            if (Mathf.Abs(p.y - player.position.y) > 1.8f) continue;

            Resolve(a, ArrowHitKind.YParry, dir, player);
        }
    }

    // ============================================================
    // 结算
    // ============================================================
    private static bool Resolve(EnemyArrow a, ArrowHitKind kind, int playerDir, Transform player)
    {
        if (a == null || !a.IsHostile) return false;
        ArrowParrySettings c = Cfg;

        float dist = Mathf.Abs(a.transform.position.x - player.position.x);
        float window = kind == ArrowHitKind.YParry ? c.yPerfectDistance : c.attackPerfectDistance;
        float chance;
        switch (kind)
        {
            case ArrowHitKind.YParry: chance = c.yPerfectChance; break;
            case ArrowHitKind.Heavy: chance = c.heavyPerfectChance; break;
            default: chance = c.lightPerfectChance; break;
        }

        bool inWindow = dist <= window;
        bool perfect = inWindow && (chance >= 0.999f || UnityEngine.Random.value < chance);

        Vector3 pos = a.transform.position;
        SpriteRenderer sr = a.GetComponent<SpriteRenderer>();
        int layerID = sr != null ? sr.sortingLayerID : 0;
        int order = sr != null ? sr.sortingOrder : 12;
        int awayDir = -a.Dir;

        if (perfect)
        {
            bool ok = a.Reflect(awayDir, c.reflectSpeedMul, c.reflectDamageMul,
                                c.reflectPoise, c.reflectHitstop, c.reflectLife);
            if (!ok) return false;
            ReflectCount++;
            if (kind == ArrowHitKind.YParry) YParryCount++;

            if (c.enableFx)
            {
                FxBurst.Spawn(pos, 1.35f, layerID, order + 6,
                              ReflectColor, ReflectGlow,
                              life: 0.44f, sparks: 10, sparkSprite: BuffFxAssets.Diamond,
                              ringFrom: 0.26f, ringTo: 1.65f, sparkSpeed: 2.6f, coreMul: 0.42f);
                CombatFeedback.Dodge(pos);       // 「叮」的一声 + 闪白
            }

            LastLog = "完美弹反 " + kind + " dist=" + dist.ToString("0.00") +
                      " chance=" + chance.ToString("0.00");
            if (c.logEvents) Debug.Log("[箭矢] " + LastLog);
            return true;
        }

        // ---- 普通偏转：下劈掉落，其余弹飞 ----
        bool drop = kind == ArrowHitKind.DownSlash;
        float life = drop ? c.dropLife : c.knockLife;
        bool ok2 = a.Deflect(drop, awayDir, c.deflectGravity, life,
                             c.knockSpeed, c.knockLift, c.deflectSpin);
        if (!ok2) return false;
        DeflectCount++;

        if (c.enableFx)
        {
            FxBurst.Spawn(pos, 0.78f, layerID, order + 4,
                          DeflectColor, DeflectGlow,
                          life: 0.26f, sparks: 4, sparkSprite: BuffFxAssets.Diamond,
                          ringFrom: 0.30f, ringTo: 1.30f, sparkSpeed: 1.8f, coreMul: 0.22f);
            CombatFeedback.Whoosh(pos);
        }

        LastLog = "普通偏转 " + (drop ? "掉落" : "弹飞") + " " + kind +
                  " dist=" + dist.ToString("0.00") + " inWindow=" + inWindow;
        if (c.logEvents) Debug.Log("[箭矢] " + LastLog);
        return true;
    }

    /// <summary>验证用：清零累计计数。</summary>
    public static void ResetCounters()
    {
        DeflectCount = 0;
        ReflectCount = 0;
        YParryCount = 0;
        LastLog = "";
    }
}
