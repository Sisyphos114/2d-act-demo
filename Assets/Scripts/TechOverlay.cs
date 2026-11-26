using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using UnityEngine;

/// <summary>
/// 展示视频用的「技术叠加层」（2026-11-21）。
///
/// 两件事：
///   1) 录制时每帧往 CSV 写一行黑匣子数据：当前 clip / 帧号 / 攻击段 / 是否在 active 帧 /
///      闪避阶段 / 武器像素偏移 / 主角坐标。后期用 Python 按这些数据在画面上叠文字与时间条
///      —— 走后期而不是 OnGUI，是因为 OnGUI 进不了相机渲染，而录制走的是 RenderTexture。
///   2) 在世界空间画判定框：红 = 主角攻击判定盒（active 帧满色、前摇半透明），青 = 敌人受击盒。
///
/// 第一版用 GL.Begin/OnRenderObject 画，实机录出来一根线都没有（Shader.Find("Hidden/Internal-Colored")
/// 在批处理下拿不到、且 GL 在 RT 渲染里不可靠）。改成 LineRenderer 走正常渲染管线，稳。
///
/// 只在 recording=true 时工作；正常游玩这些 Renderer 根本不创建。
/// </summary>
public class TechOverlay : MonoBehaviour
{
    public static TechOverlay Instance;

    [Header("开关")]
    public bool recording = false;
    public string outDir = "";
    public bool drawBoxes = true;
    /// <summary>画面底部画「无敌帧时间轴」（S04 用）：绿=无敌，红=可被打，白=当前时刻</summary>
    public bool drawTimeline = false;

    [Header("配色")]
    public Color attackColor = new Color(1f, 0.22f, 0.22f, 1f);   // active
    public Color windupColor = new Color(1f, 0.72f, 0.18f, 0.85f); // 前摇
    public Color hurtColor = new Color(0.22f, 0.86f, 1f, 0.9f);   // 受击盒

    private LightAttackCombo _atk;
    private PlayerController _pc;
    private HeroController _hero;
    private SeedanceActor _heroActor;
    private Animator _heroAnim;
    private WeaponAttach[] _weapons;
    private Collider2D[] _enemyCols = new Collider2D[0];
    private float _colRefresh = -1f;

    private FieldInfo _fAtkStep, _fAtkT, _fAtkDir, _fAtkAir, _fDodgePhase;
    private PropertyInfo _pCurStep;

    private readonly StringBuilder _sb = new StringBuilder(1 << 20);
    private int _frame;
    private bool _dirty;

    private Material _lineMat;
    private LineRenderer _attackLine;
    private readonly List<LineRenderer> _hurtLines = new List<LineRenderer>();
    private Transform _poolRoot;

    private void Awake()
    {
        Instance = this;
        var t = typeof(LightAttackCombo);
        const BindingFlags BF = BindingFlags.NonPublic | BindingFlags.Instance;
        _fAtkStep = t.GetField("_step", BF);
        _fAtkT = t.GetField("_t", BF);
        _fAtkDir = t.GetField("_dir", BF);
        _fAtkAir = t.GetField("_airStep", BF);
        _pCurStep = t.GetProperty("CurStep", BF);
        _fDodgePhase = typeof(PlayerController).GetField("_dodgePhase", BF);
    }

    public static TechOverlay Ensure()
    {
        if (Instance != null) return Instance;
        var go = new GameObject("TechOverlay");
        return go.AddComponent<TechOverlay>();
    }

    public void Rescan()
    {
        _atk = FindObjectOfType<LightAttackCombo>();
        _pc = FindObjectOfType<PlayerController>();
        _hero = FindObjectOfType<HeroController>();
        _heroActor = _hero != null ? _hero.GetComponent<SeedanceActor>() : null;
        _heroAnim = _hero != null ? _hero.GetComponent<Animator>() : null;
        _weapons = FindObjectsOfType<WeaponAttach>();
        RefreshEnemyColliders();
    }

    public void BeginRecording(string dir)
    {
        outDir = dir;
        _frame = 0;
        _sb.Length = 0;
        _sb.AppendLine("frame,time,heroClip,heroFrame,atkStep,atkActive,atkPhase,dodgePhase,weaponPxX,weaponPxY,heroX,heroY");
        Directory.CreateDirectory(dir);
        Rescan();
        BuildPool();
        recording = true;
    }

    public void EndRecording()
    {
        recording = false;
        HideAll();
        Flush(true);
    }

    public void Flush(bool force = false)
    {
        if (!force && !_dirty) return;
        if (string.IsNullOrEmpty(outDir)) return;
        try
        {
            File.AppendAllText(Path.Combine(outDir, "log.csv"), _sb.ToString(), Encoding.UTF8);
            _sb.Length = 0;
            _dirty = false;
        }
        catch (Exception e) { Debug.LogWarning("[TechOverlay] 写 CSV 失败：" + e.Message); }
    }

    // ==================== 框池 ====================

    private void BuildPool()
    {
        if (_lineMat == null)
        {
            Shader sh = Shader.Find("Sprites/Default");
            if (sh == null) sh = Shader.Find("Unlit/Color");
            if (sh != null) _lineMat = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
        }
        if (_poolRoot == null)
        {
            var go = new GameObject("TechOverlayBoxes");
            _poolRoot = go.transform;
        }
        if (_attackLine == null)
            _attackLine = NewLine("AttackBox", 200);
    }

    private LineRenderer NewLine(string name, int order)
    {
        var go = new GameObject(name);
        go.transform.SetParent(_poolRoot, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = true;
        lr.loop = true;
        lr.positionCount = 4;
        lr.startWidth = lr.endWidth = 0.045f;
        lr.numCapVertices = 0;
        lr.alignment = LineAlignment.View;
        lr.textureMode = LineTextureMode.Stretch;
        lr.material = _lineMat;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.sortingLayerName = "Gameplay";
        lr.sortingOrder = order;
        lr.enabled = false;
        return lr;
    }

    private LineRenderer HurtLineAt(int i)
    {
        while (_hurtLines.Count <= i)
            _hurtLines.Add(NewLine("HurtBox" + _hurtLines.Count, 199));
        return _hurtLines[i];
    }

    private void HideAll()
    {
        if (_attackLine != null) _attackLine.enabled = false;
        for (int i = 0; i < _tlSlots.Count; i++)
            if (_tlSlots[i] != null) _tlSlots[i].enabled = false;
        if (_tlPlayhead != null) _tlPlayhead.enabled = false;
        for (int i = 0; i < _hurtLines.Count; i++)
            if (_hurtLines[i] != null) _hurtLines[i].enabled = false;
    }

    // ==================== 每帧 ====================

    private void LateUpdate()
    {
        if (!recording) return;
        if (_atk == null || _pc == null) Rescan();
        if (_atk == null) return;

        string clip = "";
        int hf = -1;
        if (_heroActor != null)
        {
            clip = _heroActor.CurrentClip;
            hf = _heroActor.CurrentFrame;
        }
        else if (_heroAnim != null && _heroAnim.isActiveAndEnabled)
        {
            AnimatorClipInfo[] ci = _heroAnim.GetCurrentAnimatorClipInfo(0);
            if (ci.Length > 0 && ci[0].clip != null)
            {
                clip = ci[0].clip.name;
                AnimatorStateInfo si = _heroAnim.GetCurrentAnimatorStateInfo(0);
                float total = ci[0].clip.frameRate * ci[0].clip.length;
                hf = Mathf.FloorToInt((si.normalizedTime % 1f) * total);
            }
        }

        int step = -1, active = 0; float phase = 0f;
        var cs = GetCurStep(out int rawStep, out float t, out bool air);
        if (cs != null && rawStep >= 0)
        {
            step = rawStep;
            bool inActive = t >= cs.startup && t <= cs.startup + cs.active;
            active = inActive ? 1 : 0;
            phase = t < cs.startup ? 0f : (inActive ? 1f : 2f);
        }

        string dodge = "";
        if (_fDodgePhase != null && _pc != null)
        {
            var v = _fDodgePhase.GetValue(_pc);
            if (v != null) dodge = v.ToString();
        }

        Vector2 wp = Vector2.zero;
        if (_weapons != null && _weapons.Length > 0 && _weapons[0] != null)
        {
            try { wp = _weapons[0].EffectivePx(); } catch { }
        }

        Vector3 hp = _hero != null ? _hero.transform.position : Vector3.zero;
        _sb.Append(_frame).Append(',')
           .Append(Time.time.ToString("0.0000")).Append(',')
           .Append(clip).Append(',')
           .Append(hf).Append(',')
           .Append(step).Append(',')
           .Append(active).Append(',')
           .Append(phase.ToString("0")).Append(',')
           .Append(dodge).Append(',')
           .Append(wp.x.ToString("0.0")).Append(',')
           .Append(wp.y.ToString("0.0")).Append(',')
           .Append(hp.x.ToString("0.00")).Append(',')
           .Append(hp.y.ToString("0.00")).AppendLine();

        _frame++;
        _dirty = true;
        if ((_frame & 63) == 0) Flush();

        if (drawBoxes) UpdateBoxes(cs, rawStep, t, air);
        if (drawTimeline) UpdateTimelineBar();
    }

    // ==================== 无敌帧时间轴（S04） ====================

    private const int TlSlots = 12;            // 12×0.25s = 3 秒历史窗口
    private const float TlSlotSec = 0.25f;
    private readonly System.Collections.Generic.List<float> _tlTime = new System.Collections.Generic.List<float>();
    private readonly System.Collections.Generic.List<bool> _tlInv = new System.Collections.Generic.List<bool>();
    private readonly System.Collections.Generic.List<LineRenderer> _tlSlots = new System.Collections.Generic.List<LineRenderer>();
    private LineRenderer _tlPlayhead;

    private void UpdateTimelineBar()
    {
        if (_pc == null) return;
        if (_lineMat == null) BuildPool();
        if (_lineMat == null) return;
        Camera cam = Camera.main;
        if (cam == null) return;

        // 采样：每帧记一条「此刻是否无敌」
        _tlTime.Add(Time.unscaledTime);
        _tlInv.Add(_pc.IsInvincible);
        float now = Time.unscaledTime;
        while (_tlTime.Count > 0 && now - _tlTime[0] > TlSlots * TlSlotSec + 0.2f)
        {
            _tlTime.RemoveAt(0);
            _tlInv.RemoveAt(0);
        }

        // 条的位置：视口左 6% ~ 右 6%，高度压在下沿 8%
        float y = cam.ViewportToWorldPoint(new Vector3(0f, 0.11f, -cam.transform.position.z)).y;
        float x0 = cam.ViewportToWorldPoint(new Vector3(0.06f, 0f, -cam.transform.position.z)).x;
        float x1 = cam.ViewportToWorldPoint(new Vector3(0.94f, 0f, -cam.transform.position.z)).x;
        float slotW = (x1 - x0) / TlSlots;

        while (_tlSlots.Count < TlSlots) _tlSlots.Add(NewLine("TlSlot" + _tlSlots.Count, 205));
        if (_tlPlayhead == null) _tlPlayhead = NewLine("TlPlayhead", 206);

        for (int i = 0; i < TlSlots; i++)
        {
            // 第 i 格覆盖 [now - (TlSlots-i)*slot, now - (TlSlots-i-1)*slot)
            float a = now - (TlSlots - i) * TlSlotSec;
            float b = a + TlSlotSec;
            bool inv = false;
            for (int k = _tlTime.Count - 1; k >= 0; k--)
            {
                if (_tlTime[k] < a) break;
                if (_tlTime[k] <= b && _tlInv[k]) { inv = true; break; }
            }
            float sx = x0 + i * slotW + slotW * 0.08f;
            float ex = x0 + (i + 1) * slotW - slotW * 0.08f;
            LineRenderer lr = _tlSlots[i];
            lr.loop = false;
            lr.positionCount = 2;
            lr.SetPosition(0, new Vector3(sx, y, 0f));
            lr.SetPosition(1, new Vector3(ex, y, 0f));
            lr.startWidth = lr.endWidth = slotW * 0.42f;
            Color c = inv ? new Color(0.25f, 1f, 0.45f, 0.95f) : new Color(0.85f, 0.18f, 0.18f, 0.75f);
            lr.startColor = c;
            lr.endColor = c;
            lr.enabled = true;
        }

        // 播放头：白竖线，标出「此刻」
        _tlPlayhead.loop = false;
        _tlPlayhead.positionCount = 2;
        float px = x1 + slotW * 0.15f;
        _tlPlayhead.SetPosition(0, new Vector3(px, y - 0.18f, 0f));
        _tlPlayhead.SetPosition(1, new Vector3(px, y + 0.18f, 0f));
        _tlPlayhead.startWidth = _tlPlayhead.endWidth = slotW * 0.08f;
        _tlPlayhead.startColor = Color.white;
        _tlPlayhead.endColor = Color.white;
        _tlPlayhead.enabled = true;
    }

    private void UpdateBoxes(LightAttackCombo.Step cs, int step, float t, bool air)
    {
        if (_attackLine == null) BuildPool();
        if (_attackLine == null) return;

        // 攻击框
        bool showAtk = cs != null && step >= 0 && _hero != null;
        _attackLine.enabled = showAtk;
        if (showAtk)
        {
            bool inActive = t >= cs.startup && t <= cs.startup + cs.active;
            int dir = 1;
            try { dir = (int)_fAtkDir.GetValue(_atk); } catch { }
            if (dir == 0) dir = 1;

            Vector2 ctr = cs.hitboxCenter;
            Vector2 size = cs.hitboxSize;
            if (air)
            {
                ctr.y += _atk.airHitboxDropY;
                size.y += _atk.airHitboxExtraH;
            }
            if (step == 1 && air && _atk.enableAirCombo)
            {
                ctr.y += _atk.airComboHitboxUpY;
                size.y += _atk.airComboHitboxExtraH;
            }
            Vector3 o = _hero.transform.position;
            Vector3 c = new Vector3(o.x + ctr.x * dir, o.y + ctr.y, 0f);
            SetBox(_attackLine, c, size);
            Color col = inActive ? attackColor : windupColor;
            _attackLine.startColor = col;
            _attackLine.endColor = col;
        }

        // 受击框
        if (Time.unscaledTime - _colRefresh > 0.5f) RefreshEnemyColliders();
        int used = 0;
        for (int i = 0; i < _enemyCols.Length && used < 12; i++)
        {
            Collider2D col = _enemyCols[i];
            if (col == null || !col.enabled || !col.isActiveAndEnabled) continue;
            Bounds b = col.bounds;
            LineRenderer lr = HurtLineAt(used++);
            lr.enabled = true;
            SetBox(lr, b.center, new Vector2(b.size.x, b.size.y));
            lr.startColor = hurtColor;
            lr.endColor = hurtColor;
        }
        for (int i = used; i < _hurtLines.Count; i++)
            if (_hurtLines[i] != null) _hurtLines[i].enabled = false;
    }

    private static void SetBox(LineRenderer lr, Vector3 c, Vector2 size)
    {
        float hx = size.x * 0.5f, hy = size.y * 0.5f;
        lr.SetPosition(0, new Vector3(c.x - hx, c.y - hy, 0f));
        lr.SetPosition(1, new Vector3(c.x + hx, c.y - hy, 0f));
        lr.SetPosition(2, new Vector3(c.x + hx, c.y + hy, 0f));
        lr.SetPosition(3, new Vector3(c.x - hx, c.y + hy, 0f));
    }

    private LightAttackCombo.Step GetCurStep(out int step, out float t, out bool air)
    {
        step = -1; t = 0f; air = false;
        if (_atk == null) return null;
        try
        {
            step = (int)_fAtkStep.GetValue(_atk);
            t = (float)_fAtkT.GetValue(_atk);
            air = (bool)_fAtkAir.GetValue(_atk);
            if (!_atk.IsAttacking) return null;
            return (LightAttackCombo.Step)_pCurStep.GetValue(_atk, null);
        }
        catch { return null; }
    }

    private void RefreshEnemyColliders()
    {
        _colRefresh = Time.unscaledTime;
        var list = new List<Collider2D>(16);
        foreach (Collider2D c in FindObjectsOfType<Collider2D>())
        {
            if (c == null) continue;
            if (c.gameObject.layer != PhysicsLayers.EnemyLayer) continue;
            if (c.isTrigger) continue;
            list.Add(c);
        }
        _enemyCols = list.ToArray();
    }

    private void OnDestroy()
    {
        if (_lineMat != null) DestroyImmediate(_lineMat);
        if (Instance == this) Instance = null;
    }
}
