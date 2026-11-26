using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// M07-6：城镇可交互道具的【接口预留】。
///
/// 【本组件只留接口，不含任何交互 / 交易 / 升级 / 修理逻辑】——与 M04 的 TerrainFeature 同一思路：
///   · 场景线负责「外观 + 摆位 + 碰撞 + 标注 kind + 交互半径」
///   · 后续模块（M08 城镇 Demo / 基地经济 / NPC）负责读取这些字段并实现行为
///
/// 外观与逻辑分离（本预制体的结构约定，见 Plan/Building_Module_Guide.md §4）：
///   INT_<Name>            ← 根：本组件 + 实体碰撞 BoxCollider2D（Layer = Ground）+ InteractZone（isTrigger）
///     ├─ Art              ← 外观：仅为 SpriteRenderer；换皮/换图只动这一层，不动逻辑
///     └─ InteractZone     ← 交互触发区：CircleCollider2D(isTrigger)，半径 = interactRadius
/// </summary>
public enum TownPropKind
{
    None = 0,
    MarketStall = 1,    // 摊位（商人区）
    Blacksmith = 2,     // 铁匠铺（锻造 / 强化）
    RepairShop = 3,     // 修车棚（载具维修）
    NoticeBoard = 4,    // 告示牌（任务 / 提示）
    StreetLamp = 5,     // 路灯（纯装饰，可发光）
    Well = 6,           // 水井（补给 / 存档点预留）
    Fountain = 7,       // 喷泉（广场地标）
    Tent = 8,           // 帐篷（临时营地）
    Storage = 9,        // 木箱 / 木桶（物资）
}

public class TownProp : MonoBehaviour
{
    [Tooltip("道具类型。后续模块按此分派行为；场景线只负责标注。")]
    public TownPropKind kind = TownPropKind.None;

    [Header("外观 / 逻辑分离")]
    [Tooltip("外观根节点。换皮只替换该节点的 SpriteRenderer，不影响本组件的逻辑字段。")]
    public Transform artRoot;

    [Header("交互（接口，本组件不实现行为）")]
    [Tooltip("交互提示文案，例如「查看摊位」")]
    public string promptText = "交互";

    [Tooltip("交互触发半径（与 InteractZone 的 CircleCollider2D.radius 保持一致）")]
    public float interactRadius = 1.2f;

    [Tooltip("交互作用点（气泡 / 提示图标挂点）；可留空")]
    public Transform interactionAnchor;

    [Tooltip("由后续模块挂接；场景线不实现任何交互逻辑")]
    public UnityEvent onInteract;

    /// <summary>是否属于「有行为」的道具（路灯等纯装饰为 false）。</summary>
    public bool IsInteractable
    {
        get
        {
            return kind != TownPropKind.None
                && kind != TownPropKind.StreetLamp;
        }
    }

    /// <summary>某个位置是否落在交互区内（供后续模块做就近判定）。</summary>
    public bool IsActorInRange(Vector2 actorPosition)
    {
        Vector2 p = interactionAnchor != null
            ? (Vector2)interactionAnchor.position
            : (Vector2)transform.position;
        return Vector2.Distance(p, actorPosition) <= interactRadius;
    }

    /// <summary>由后续模块调用；本组件只广播事件，不实现任何业务。</summary>
    public virtual void Interact(GameObject actor)
    {
        onInteract.Invoke();
    }

#if UNITY_EDITOR
    void OnDrawGizmosSelected()
    {
        Vector3 p = interactionAnchor != null ? interactionAnchor.position : transform.position;
        Gizmos.color = new Color(0.35f, 0.85f, 1f, 0.9f);
        Gizmos.DrawWireSphere(p, interactRadius);
    }
#endif
}
