using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// M04-3 / M04-4：特殊可交互地形的接口预留。
///
/// 【本组件只留接口，不含任何触发 / 伤害 / 破坏逻辑】——场景线负责摆放与标注，
/// 战斗线与后续模块负责读取这些字段并实现行为（避免场景线越界实现战斗逻辑）。
///
/// 三类地形的落地方式（详见 Plan/Highland_Platform_Setup.md §4）：
///   · 普通地形        → 不挂本组件；就是 Grid/Ground 上的 TilemapCollider2D
///   · 单向平台        → 实体机制由 PlatformEffector2D 提供；本组件只作归档标记（kind=OneWayPlatform）
///   · 特殊可交互地形  → 挂本组件标注 kind，配合 isTrigger Collider 或纯空物体占位
/// </summary>
public enum TerrainFeatureKind
{
    Plain = 0,           // 普通可站立地形（无需挂本组件）
    OneWayPlatform = 1,  // 单向平台（实体机制由 PlatformEffector2D 提供）
    BreakableRock = 2,   // 可破坏岩石（破坏后露出通道 / 掉落物）
    CaveMouth = 3,       // 洞口 / 通道入口
    VineAnchor = 4,      // 藤蔓锚点（攀爬 / 荡摆）
}

public class TerrainFeature : MonoBehaviour
{
    [Tooltip("地形类型。OneWayPlatform 仅作归档标记，实体行为由 PlatformEffector2D 提供。")]
    public TerrainFeatureKind kind = TerrainFeatureKind.Plain;

    [Header("可破坏岩石（供战斗线读取，本组件不实现）")]
    [Tooltip("破坏所需条件，例如 HeavyStrike / Explosive / Key_XXX")]
    public string requiredTool = "HeavyStrike";
    [Tooltip("所需命中次数")]
    public int hitPoints = 3;
    [Tooltip("破坏后呈现的状态对象（可留空）")]
    public GameObject brokenState;

    [Header("洞口 / 藤蔓（供后续模块读取）")]
    [Tooltip("目标落点 / 目标场景对象")]
    public Transform linkTarget;

    [Header("回调")]
    [Tooltip("由战斗线或后续模块挂接；场景线不实现任何触发逻辑")]
    public UnityEvent onActivated;

    /// <summary>是否需要交互行为（普通地形与单向平台为 false）。</summary>
    public bool IsInteractable
    {
        get { return kind == TerrainFeatureKind.BreakableRock
                  || kind == TerrainFeatureKind.CaveMouth
                  || kind == TerrainFeatureKind.VineAnchor; }
    }
}
