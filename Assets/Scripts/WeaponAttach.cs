using UnityEngine;

/// <summary>
/// 独立武装件挂载：把「刀/鞘/盾」这类**不画在角色帧里**的精灵件贴到角色身上，
/// 并跟随本体的朝向镜像。
///
/// 为什么需要它（而不是直接把 SpriteRenderer 拖成子节点）：
/// 1) SeedanceActor 的左右朝向靠 `SpriteRenderer.flipX` 实现（不是翻 transform，
///    理由见 GoblinNPC 注释：flipX 不改变脚底 pivot 的左右不对称）。flipX 只镜像
///    自己那一个 SpriteRenderer，**子节点完全不动** —— 角色一转身，刀就掉在原地。
/// 2) `ActorSorting.Apply` 会把角色 prefab 里**所有**子 SpriteRenderer 刷成同一个
///    Order in Layer（敌人统一 =1），刀和身体同 order 会随距离抖出深度冲突。
///    所以 order 必须每帧按「本体 order + orderOffset」重算，不能只在装配时写一次。
///
/// 零对位的前提（务必保持）：武装件贴图与角色帧**同画布尺寸、同轴心、同 PPU**
/// （浣熊那把刀是 512x512 / pivot 0.5,0.5 / PPU 128，与 sheet 切片完全一致）。
/// 这样 basePx=0 就是精确贴合，且 flipX 镜像时两边绕的是同一根竖轴。
/// 换角色/换动作只要调 clipOffsets 的像素偏移，不需要重做美术件。
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(50)]
public class WeaponAttach : MonoBehaviour
{
    [System.Serializable]
    public class ClipOffset
    {
        public string clip;
        [Tooltip("该 clip 相对基准挂点的像素偏移（Unity 方向：x 向右为正、y 向上为正）。\n" +
                 "蹲下/前倾的动作腰线会整体下移，靠这个逐条回正。")]
        public Vector2 px;
    }

    [System.Serializable]
    public class FrameOffset
    {
        public string clip;
        [Tooltip("帧索引（SeedanceActor.CurrentFrame，0 基）")]
        public int frame;
        [Tooltip("该帧相对 clip 中位偏移的修正量（Unity 方向：x 右正、y 上正）")]
        public Vector2 px;
    }

    [Header("引用（留空自动从父节点解析）")]
    [Tooltip("角色本体渲染器（朝向真源）。留空 = 父节点上的 SpriteRenderer")]
    public SpriteRenderer body;
    [Tooltip("武装件渲染器。留空 = 本 GameObject 上的 SpriteRenderer")]
    public SpriteRenderer weapon;

    [Header("挂点（像素）")]
    [Tooltip("基准偏移：相对同格画布轴心的像素偏移。美术件按同格坐标画好时可留 0")]
    public Vector2 basePx = Vector2.zero;
    [Tooltip("逐 clip 偏移。没列到的 clip 用 basePx")]
    public ClipOffset[] clipOffsets = new ClipOffset[0];
    [Tooltip("逐帧偏移（只给大幅腾空/下蹲的 clip 用）。frame = 帧索引，px = 相对该 clip 中位的修正。\n" +
             "Jump/Attack3 这种腾空动作腰线逐帧跨度 47~70px，单个 clip 偏移贴不住，必须逐帧回正。\n" +
             "同一帧有多条时取第一条。留空 = 只用 clip 偏移。")]
    public FrameOffset[] frameOffsets = new FrameOffset[0];
    [Tooltip("必须与贴图的 Pixels Per Unit 一致，否则像素偏移换算出来的位移会偏")]
    public float pixelsPerUnit = 128f;

    [Header("渲染")]
    [Tooltip("相对本体的 Order in Layer 偏移。>0 = 刀压在身上（挂在近侧），<0 = 藏在身后")]
    public int orderOffset = 1;
    [Tooltip("整体开关（比如拔刀/收刀时临时收起）")]
    public bool visible = true;
    [Tooltip("整段隐藏武装件的 clip（如趴地/倒地动作：身体横过来，静态刀无法跟着旋转，干脆不显示）。\n" +
             "命中当前 clip 时武器Renderer直接关闭，不参与挂点和排序。")]
    public string[] hiddenClips = new string[0];

    private SeedanceActor _actor;
    private SpriteRenderer _bodySr;
    private bool _resolved;

    private void Awake() { Resolve(true); }

    private void OnEnable() { _resolved = false; }

    private void LateUpdate()
    {
        Resolve(false);
        if (_bodySr == null || weapon == null) return;
        if (_actor == null) _actor = GetComponentInParent<SeedanceActor>();

        // ---- 朝向：flipX 只镜像自己那一个渲染器，必须显式同步 ----
        bool flip = _bodySr.flipX;
        if (weapon.flipX != flip) weapon.flipX = flip;

        // ---- 挂点：翻到左侧时 x 偏移取反（镜像轴 = 同格画布的竖轴）----
        Vector2 px = ComputePx(out _);
        float ppu = Mathf.Max(1f, pixelsPerUnit);
        weapon.transform.localPosition = new Vector3(px.x / ppu, px.y / ppu, 0f);

        // ---- 排序：每帧压住 ActorSorting 的「子物体统一 order」----
        weapon.sortingLayerName = _bodySr.sortingLayerName;
        weapon.sortingOrder = _bodySr.sortingOrder + orderOffset;

        // ---- 显隐：本体没图、或当前 clip 属于隐藏段（趴地/倒地）时，不留孤零零的刀 ----
        string clip = _actor != null ? _actor.CurrentClip : null;
        bool hidden = false;
        if (hiddenClips != null && !string.IsNullOrEmpty(clip))
            for (int i = 0; i < hiddenClips.Length; i++)
                if (hiddenClips[i] == clip) { hidden = true; break; }
        bool on = visible && !hidden && _bodySr.enabled && _bodySr.sprite != null;
        if (weapon.enabled != on) weapon.enabled = on;
    }

    private void Resolve(bool force)
    {
        if (_resolved && !force) return;
        _resolved = true;
        if (weapon == null) weapon = GetComponent<SpriteRenderer>();
        if (body == null)
        {
            Transform p = transform.parent;
            if (p != null) body = p.GetComponent<SpriteRenderer>();
        }
        _bodySr = body;
    }

    /// <summary>临时收起/亮出武装件（拔刀斩一类「只在某几帧有刀」的表演用）。</summary>
    public void SetVisible(bool on) { visible = on; }

    /// <summary>立即重算挂点/朝向/排序/显隐（供编辑器脚本、过场切换用；平时靠 LateUpdate）。</summary>
    public void ForceSync()
    {
        Resolve(true);
        if (_bodySr == null || weapon == null) return;
        if (_actor == null) _actor = GetComponentInParent<SeedanceActor>();
        LateUpdate();
    }

    /// <summary>换贴图（鞘 ↔ 出鞘刀身）。</summary>
    public void SetSprite(Sprite s)
    {
        Resolve(true);
        if (weapon != null) weapon.sprite = s;
    }

    /// <summary>
    /// 当前实际生效的像素偏移（未做镜像取反）。out flip = 当前是否朝左。
    /// 优先级：逐帧偏移（命中则该帧完全接管 x/y）> 逐 clip 偏移 > basePx。
    /// </summary>
    private Vector2 ComputePx(out bool flip)
    {
        flip = _bodySr != null && _bodySr.flipX;
        Vector2 px = basePx;
        string clip = _actor != null ? _actor.CurrentClip : null;
        if (string.IsNullOrEmpty(clip)) return px;

        // 逐帧：命中则该帧完全接管（frameOffsets 的值是「绝对目标偏移」，不再叠加 clip 中位）
        if (frameOffsets != null)
        {
            int frame = _actor != null ? _actor.CurrentFrame : -1;
            for (int i = 0; i < frameOffsets.Length; i++)
            {
                FrameOffset fo = frameOffsets[i];
                if (fo != null && fo.clip == clip && fo.frame == frame)
                {
                    px = fo.px;
                    if (flip) px.x = -px.x;
                    return px;
                }
            }
        }
        // 逐 clip
        if (clipOffsets != null)
        {
            for (int i = 0; i < clipOffsets.Length; i++)
            {
                if (clipOffsets[i] != null && clipOffsets[i].clip == clip) { px += clipOffsets[i].px; break; }
            }
        }
        if (flip) px.x = -px.x;
        return px;
    }

    /// <summary>当前 clip 实际生效的像素偏移（自检/调试用，已含镜像取反）。</summary>
    public Vector2 EffectivePx()
    {
        bool flip;
        return ComputePx(out flip);
    }
}
