using UnityEngine;

/// <summary>
/// 被奶蛙同化的「非奶蛙」目标表现层（2026-11-13）。
///
/// 设计文档明确：不要给每个角色做一套 Convert 变形素材，成本爆炸；
/// 统一用 SpriteRenderer 交叉淡入（这里用颜色渐变近似）+ 纵向 squash/stretch 做通用变形。
/// 本组件只管视觉标记，不改目标的攻击 / 血量 / 碰撞系统 →
/// 不会碰到武士连段、防反、飞行单位等已验收逻辑。
/// </summary>
[DisallowMultipleComponent]
public class NaiwaConverted : MonoBehaviour
{
    private static readonly Color NaiwaTint = new Color(1f, 0.88f, 0.48f, 1f);

    [Tooltip("变形表演时长（秒）")]
    public float morphDuration = 0.65f;

    public int Depth { get; private set; }
    public bool Done { get; private set; }

    private SpriteRenderer _sr;
    private SeedanceLocomotion _loco;
    private Color _from = Color.white;
    private Vector3 _baseScale;
    private float _t;

    public void Init(int depth)
    {
        Depth = depth;
    }

    private void Awake()
    {
        _sr = GetComponent<SpriteRenderer>();
        if (_sr != null) _from = _sr.color;
        _baseScale = transform.localScale;
        _loco = GetComponent<SeedanceLocomotion>();
        // 变形期间别让巡逻组件把 sprite / clip 抢回去；只压制，不禁用，
        // 避免禁用后 SeedanceActor 的 ExternalControl 状态残留。
        if (_loco != null) _loco.Suppress(morphDuration);
    }

    private void Update()
    {
        if (Done) return;
        _t += Time.deltaTime;
        float p = Mathf.Clamp01(_t / Mathf.Max(0.05f, morphDuration));

        if (_sr != null) _sr.color = Color.Lerp(_from, NaiwaTint, p);

        // 压扁 → 弹高 → 回正：三拍 squash/stretch，幅度随进度收敛，末帧精确回原缩放
        float sq = 1f + Mathf.Sin(p * Mathf.PI * 3f) * 0.18f * (1f - p);
        transform.localScale = new Vector3(_baseScale.x / sq, _baseScale.y * sq, _baseScale.z);

        if (p >= 1f)
        {
            transform.localScale = _baseScale;
            Done = true;
        }
    }

    private void OnDestroy()
    {
        // 组件被移除 / 场景卸载时把缩放还回去，别把 prefab 实例的体型改脏
        if (_baseScale != Vector3.zero) transform.localScale = _baseScale;
    }
}
