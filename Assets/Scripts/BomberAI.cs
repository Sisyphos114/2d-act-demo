using UnityEngine;

/// <summary>
/// 哥布林热气球投弹手 · B 阶段玩法状态机（2026-11-14）。
/// 设计真源：Enemy/新角色动作设计_奶蛙与热气球投弹手.md §二。
///
///   IdleHover →(冷却)→ Draw → roll → Reveal(hold Draw 末帧 + 四色光) → Throw → spawn 弹药 → Recover
///   throwCount++：&lt;3 回 Draw；==3 → Descend → Rest(3s) → IdleHover
///   特例 Nuke → 金光 + 无线电预警 + 5u 警示圈 → 爆炸覆盖自身 → Crash → Dead
///
/// 与既有组件的关系（都是踩过的坑）：
///   · SeedanceBrain(fullAI=false) 只负责压住重力与翻朝向，不会挂 interceptor，互不抢；
///   · SeedanceLocomotion **全程禁用**：它的 oneShotClips={"Draw"} 每 5.5s 会抢播 Draw；
///   · SeedanceActor.SetExternalControl(true) 停掉 special 周期，clip 完全由本状态机管；
///   · 6 条角色 clip 是 A 档已接入的，B 阶段零新增出片。
///
/// 伤害口径（用户 2026-11-14 拍板「飞行期减伤，Rest 全额」）：
///   **不做飞行免伤**，飞行期受伤 ×airborneDamageMul，Rest 落地全额受伤且硬直更长。
///   倍率走 EnemyHealth.incomingDamageMul —— DamageInfo 是 struct，
///   IDamageInterceptor 按值传改不动 damage，只有扣血前的倍率钩子能改。
///
/// 素材零新增出片：4 种弹药是 06_AmmoIcons / 07_NukeIcon 切出的运行时实体 sprite，
/// 四色光 / 核弹语音早已入库，B 阶段只是把它们接上引用。
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(SeedanceActor))]
public class BomberAI : MonoBehaviour
{
    public enum State { IdleHover, Draw, Reveal, Throw, Recover, Descend, Rest, Crash, Dead }
    public enum AmmoKind { Stone = 0, Bomb = 1, Molotov = 2, Nuke = 3 }

    [Header("节奏")]
    public float attackInterval = 1.2f;
    public int shotsPerRound = 3;
    public float recoverDuration = 0.35f;
    public float descendDuration = 0.5f;
    public float restDuration = 3.0f;
    public float crashHold = 2.0f;

    [Header("弹种权重（表驱动，合计 100）")]
    public int weightStone = 50;
    public int weightBomb = 39;
    public int weightMolotov = 10;
    public int weightNuke = 1;

    [Header("Reveal 展示时长（伤害越高展示越久）")]
    public float revealStone = 0.35f;
    public float revealBomb = 0.35f;
    public float revealMolotov = 0.45f;
    public float revealNuke = 1.50f;

    [Header("飞行减伤 / Rest 全额（用户 2026-11-14 定）")]
    [Range(0f, 1f)] public float airborneDamageMul = 0.5f;

    [Header("素材引用（由 Tools/投弹手/B 阶段装配 写入 prefab）")]
    public Sprite ammoStone;
    public Sprite ammoBomb;
    public Sprite ammoMolotov;
    public Sprite ammoNuke;
    public Sprite[] revealRays = new Sprite[4];   // 0 绿 / 1 蓝 / 2 红 / 3 金
    public AudioClip nukeVoice;

    [Header("弹药 / 光效")]
    public Vector2 ammoAnchor = new Vector2(0.35f, 1.10f);
    public float groundY = 3.0f;
    public LayerMask groundMask;
    public float rayScale = 1.6f;
    public float nukeWarnRadius = 5f;

    // ---- 验收可读 ----
    public State CurState { get { return _state; } }
    public int Throws { get; private set; }
    public int Spawns { get; private set; }
    public int Rests { get; private set; }
    public int Transitions { get; private set; }
    public int LastKind { get; private set; }
    public bool ForceNextKind { get; set; }
    public AmmoKind ForcedKind { get; set; }

    private SeedanceActor _actor;
    private SeedanceLocomotion _loco;
    private EnemyHealth _hp;
    private EnemySense _sense;
    private Rigidbody2D _rb;
    private AudioSource _audio;
    private AttackTelegraph _telegraph;
    private State _state = State.IdleHover;
    private float _t;
    private int _dir = 1;
    private int _roundShots;
    private AmmoKind _kind;
    private bool _dead;
    private bool _spawnedThisThrow;
    private float _hoverBaseY;
    private GameObject _rayGo;
    private GameObject _warnGo;

    private void Awake()
    {
        _actor = GetComponent<SeedanceActor>();
        _loco = GetComponent<SeedanceLocomotion>();
        _hp = GetComponent<EnemyHealth>();
        _sense = GetComponent<EnemySense>();
        _rb = GetComponent<Rigidbody2D>();
        _audio = GetComponent<AudioSource>();
        if (_audio == null) _audio = gameObject.AddComponent<AudioSource>();
        _audio.playOnAwake = false;
        _audio.spatialBlend = 0f;

        if (_hp != null)
        {
            _hp.OnDamaged += HandleDamaged;
            _hp.OnDeath += HandleDeath;
        }

        // 攻击提示（2026-11-27 补）：Draw（掏弹）→ Reveal（显示弹种）这一整段亮星辉，
        // 到 Throw 起手收掉。之前投弹手只有「篮子里托着东西」的动作，隔屏读不出要砸下来，
        // 高处的 Nuke 更是毫无预兆 —— 现在重弹（炸弹 / 核弹）亮红、石头 / 火瓶亮蓝。
        _telegraph = AttackTelegraph.Ensure(gameObject);
        if (_telegraph != null)
        {
            // 尺寸按「角色可见身高倍数」算，而投弹手的轮廓包含整颗热气球，用默认 1.4/1.85
            // 会得到一颗 4u 的巨型光斑把画面糊住（2026-11-27 实机截图验证）。
            _telegraph.Configure(new Vector2(0.86f, 0.60f), 0.55f, 0.72f,
                                 new Color(0.45f, 0.88f, 1f, 1f));
            // 绝对尺寸封顶：气球在场时按倍数算不可控，直接给 1.5u 上限
            _telegraph.maxWorldSpan = 1.50f;
        }
    }

    private void OnDestroy()
    {
        if (_hp == null) return;
        _hp.OnDamaged -= HandleDamaged;
        _hp.OnDeath -= HandleDeath;
    }

    private void Start()
    {
        if (_actor != null)
        {
            _actor.SetExternalControl(true);
            _actor.Play(_actor.idleClip, true);
        }
        // Locomotion 全程交出控制权：它的 oneShot Draw 会抢状态机的 clip
        if (_loco != null) _loco.enabled = false;
        if (_rb != null) _rb.gravityScale = 0f;
        _hoverBaseY = _rb != null ? _rb.position.y : transform.position.y;
        if (groundMask.value == 0) groundMask = LayerMask.GetMask("Ground");
        if (_hp != null && _actor != null)
            _hp.SetDeathHold(Mathf.Max(1.5f, _actor.DurationOf("Crash")));
        Enter(State.IdleHover);
    }

    private void Update()
    {
        if (_hp != null && _hp.IsDead && !_dead) { HandleDeath(); return; }
        if (_dead || _actor == null) return;
        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        // 每帧写：域重载 / 组件重挂会把 NonSerialized 字段重置回 1f
        if (_hp != null)
            _hp.incomingDamageMul = (_state == State.Rest) ? 1f : airborneDamageMul;

        // 悬浮：除了 Descend/Rest 的下降段，竖直速度钉住 0
        if (_rb != null && _state != State.Descend && _state != State.Rest)
            _rb.velocity = new Vector2(_rb.velocity.x, 0f);

        _t += dt;
        switch (_state)
        {
            case State.IdleHover:
                FaceTarget();
                if (_t >= Mathf.Max(0.2f, attackInterval)) Enter(State.Draw);
                break;

            case State.Draw:
                FaceTarget();
                if (_actor.Finished || _t >= DurationOf("Draw")) Enter(State.Reveal);
                break;

            case State.Reveal:
                if (_t >= RevealDuration(_kind)) Enter(State.Throw);
                break;

            case State.Throw:
                if (!_spawnedThisThrow && _t >= ThrowSpawnAt()) SpawnAmmoFor(_kind);
                if (_actor.Finished || _t >= DurationOf("Throw")) Enter(State.Recover);
                break;

            case State.Recover:
                if (_t >= recoverDuration)
                {
                    _roundShots++;
                    Enter(_roundShots >= Mathf.Max(1, shotsPerRound) ? State.Descend : State.Draw);
                }
                break;

            case State.Descend:
                if (_rb != null)
                    _rb.position = new Vector2(_rb.position.x,
                        Mathf.MoveTowards(_rb.position.y, _hoverBaseY - 0.4f, 1.2f * dt));
                if (_t >= descendDuration) Enter(State.Rest);
                break;

            case State.Rest:
                // Rest 硬直更长、全额受伤；被打了也不提前起身（输出窗口要可预期）
                if (_t >= Mathf.Max(0.5f, restDuration))
                {
                    _roundShots = 0;
                    Rests++;
                    if (_rb != null) _rb.position = new Vector2(_rb.position.x, _hoverBaseY);
                    Enter(State.IdleHover);
                }
                break;

            case State.Crash:
                if (_t >= crashHold) Enter(State.Dead);
                break;
        }
    }

    private void Enter(State s)
    {
        if (_dead && s != State.Dead) return;
        // 状态切换先收光：只让「Draw → Throw」这一段亮着，出手 / 落地 / 休息都该灭
        if (_telegraph != null) _telegraph.Stop();
        _state = s;
        Transitions++;
        _t = 0f;
        _spawnedThisThrow = false;
        ClearRevealRay();

        switch (s)
        {
            case State.IdleHover:
                _actor.Play(_actor.idleClip, true);
                break;
            case State.Draw:
                FaceTarget();
                _actor.Play("Draw", true);
                _kind = RollKind();
                LastKind = (int)_kind;
                // 提示时长 = 掏弹 + 展示弹种，正好到 Throw 起手（命中时刻再往后由弹药自己飞）
                if (_telegraph != null)
                    _telegraph.Begin(DurationOf("Draw") + RevealDuration(_kind),
                                     _kind == AmmoKind.Bomb || _kind == AmmoKind.Nuke, _dir);
                break;
            case State.Reveal:
                _actor.HoldLastFrame("Draw");   // 末帧本来就是空手托举姿势，不新出片
                ShowReveal(_kind);
                break;
            case State.Throw:
                _actor.Play("Throw", true);
                break;
            case State.Recover:
                _actor.Play(_actor.idleClip, true);
                break;
            case State.Descend:
                break;                          // 保持 IdleHover，位移在 Update 里降
            case State.Rest:
                _actor.Play("Rest", true);
                break;
            case State.Crash:
                _actor.Play("Crash", true);
                break;
            case State.Dead:
                _actor.HoldLastFrame("Crash");  // Death 复用 Crash 末段，不新增 clip
                break;
        }
    }

    private float DurationOf(string clip)
    {
        float d = _actor != null ? _actor.DurationOf(clip) : 0f;
        return d > 0.01f ? d : 1.0f;
    }

    /// <summary>手离开篮沿那一帧 spawn 弹药：按 Throw 的真实帧数 / fps 折算，不写死秒数。</summary>
    private float ThrowSpawnAt()
    {
        float fps = _actor != null ? _actor.FpsOf("Throw") : 0f;
        int n = _actor != null ? _actor.FrameCountOf("Throw") : 0;
        if (fps <= 0.01f || n <= 0) return 0.40f;
        int f = Mathf.Clamp(Mathf.RoundToInt(n * 0.42f), 0, n - 1);
        return (f + 0.5f) / fps;
    }

    private float RevealDuration(AmmoKind k)
    {
        switch (k)
        {
            case AmmoKind.Bomb: return revealBomb;
            case AmmoKind.Molotov: return revealMolotov;
            case AmmoKind.Nuke: return revealNuke;
            default: return revealStone;
        }
    }

    private AmmoKind RollKind()
    {
        if (ForceNextKind) { ForceNextKind = false; return ForcedKind; }
        int total = Mathf.Max(1, weightStone + weightBomb + weightMolotov + weightNuke);
        int r = Random.Range(0, total);
        if (r < weightStone) return AmmoKind.Stone;
        r -= weightStone;
        if (r < weightBomb) return AmmoKind.Bomb;
        r -= weightBomb;
        if (r < weightMolotov) return AmmoKind.Molotov;
        return AmmoKind.Nuke;
    }

    private Sprite AmmoSprite(AmmoKind k)
    {
        switch (k)
        {
            case AmmoKind.Bomb: return ammoBomb;
            case AmmoKind.Molotov: return ammoMolotov;
            case AmmoKind.Nuke: return ammoNuke;
            default: return ammoStone;
        }
    }

    private Vector3 RevealAnchor()
    {
        return transform.position + new Vector3(_dir * ammoAnchor.x, ammoAnchor.y, 0f);
    }

    private void FaceTarget()
    {
        if (_sense == null || !_sense.HasTarget) return;
        float dx = _sense.Player != null
            ? _sense.Player.position.x - transform.position.x
            : _sense.PlayerPos.x - transform.position.x;
        if (Mathf.Abs(dx) < 0.15f) return;
        int want = dx >= 0f ? 1 : -1;
        if (want == _dir) return;
        _dir = want;
        _actor.SetDir(_dir);
    }

    // ============================================================
    // Reveal：四色放射光 + 核弹语音 / 警示圈
    // ============================================================
    private void ShowReveal(AmmoKind k)
    {
        int idx = (int)k;
        if (revealRays == null || revealRays.Length <= idx || revealRays[idx] == null) return;

        Vector3 at = RevealAnchor();
        _rayGo = new GameObject("BomberRevealRay");
        _rayGo.transform.position = at;
        SpriteRenderer sr = _rayGo.AddComponent<SpriteRenderer>();
        sr.sprite = revealRays[idx];
        sr.sortingLayerName = "Gameplay";
        sr.sortingOrder = 20;                    // 角色 +2 之上、UI 之下
        _rayGo.transform.localScale = Vector3.one * rayScale;

        if (k == AmmoKind.Nuke)
        {
            if (nukeVoice != null && _audio != null) _audio.PlayOneShot(nukeVoice);
            ShowNukeWarning(at);
        }
    }

    /// <summary>核弹：半径 5u 的金色地面警示圈，程序生成的 RGBA 圆（不进抠像流水线）。</summary>
    private void ShowNukeWarning(Vector3 at)
    {
        const int size = 64;
        Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
        Color[] px = new Color[size * size];
        float c = (size - 1) * 0.5f;
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = x - c, dy = y - c;
                float d = Mathf.Sqrt(dx * dx + dy * dy) / c;
                float a = d > 0.86f && d <= 1f ? 0.78f : (d <= 0.86f ? 0.10f : 0f);
                px[y * size + x] = new Color(1f, 0.84f, 0.31f, a);
            }
        tex.SetPixels(px);
        tex.filterMode = FilterMode.Point;
        tex.Apply();
        float ppu = size / Mathf.Max(0.1f, nukeWarnRadius * 2f);
        Sprite sp = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), ppu);

        _warnGo = new GameObject("BomberNukeWarning");
        _warnGo.transform.position = new Vector3(at.x, groundY + 0.02f, 0f);
        SpriteRenderer wsr = _warnGo.AddComponent<SpriteRenderer>();
        wsr.sprite = sp;
        wsr.sortingLayerName = "Gameplay";
        wsr.sortingOrder = 3;
        wsr.color = new Color(1f, 0.84f, 0.31f, 0.85f);
    }

    private void ClearRevealRay()
    {
        if (_rayGo != null) { Destroy(_rayGo); _rayGo = null; }
    }

    private void ClearWarning()
    {
        if (_warnGo != null) { Destroy(_warnGo); _warnGo = null; }
    }

    // ============================================================
    // 弹药 spawn
    // ============================================================
    private void SpawnAmmoFor(AmmoKind k)
    {
        if (_spawnedThisThrow) return;
        _spawnedThisThrow = true;
        Sprite sprite = AmmoSprite(k);
        if (sprite == null) return;

        GameObject go = new GameObject("BomberAmmo_" + k);
        go.AddComponent<SpriteRenderer>();
        BomberAmmo ammo = go.AddComponent<BomberAmmo>();
        go.transform.position = RevealAnchor();

        switch (k)
        {
            case AmmoKind.Stone: ammo.damage = 8f; ammo.radius = 0.8f; break;
            case AmmoKind.Bomb: ammo.damage = 28f; ammo.radius = 1.0f; break;
            case AmmoKind.Molotov:
                ammo.damage = 4f; ammo.radius = 2.5f;
                ammo.fireDuration = 4f; ammo.fireTick = 0.5f;
                break;
            case AmmoKind.Nuke: ammo.damage = 120f; ammo.radius = 5.0f; break;
        }
        ammo.Init((BomberAmmo.Kind)k, sprite, gameObject, go.transform.position,
                  _dir, groundY, groundMask);
        Throws++;
        Spawns++;
    }

    /// <summary>核弹爆炸覆盖自身：强制 Crash → Death，不再回 IdleHover。</summary>
    public void ForceCrash()
    {
        ClearWarning();
        ClearRevealRay();
        if (_dead || _state == State.Crash || _state == State.Dead) return;
        Enter(State.Crash);
    }

    private void HandleDamaged(DamageInfo info, float hp01)
    {
        // Rest 是玩家输出窗口：被打了也不提前起身，硬直跑满 restDuration。
        // 其它状态同样不切状态机，避免一次轻击把 Reveal/Throw 掐掉导致弹药凭空消失。
    }

    private void HandleDeath()
    {
        if (_dead) return;
        _dead = true;
        ClearRevealRay();
        ClearWarning();
        if (_hp != null) _hp.incomingDamageMul = 1f;
        if (_loco != null) _loco.enabled = false;
        // Death 复用 Crash 末帧：不新出片、不新增 clip，避开 BuildOne.loaded 同名覆盖坑
        if (_actor != null && _actor.HasClip("Crash")) _actor.HoldLastFrame("Crash");
    }
}
