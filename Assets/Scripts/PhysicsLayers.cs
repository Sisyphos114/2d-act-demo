using UnityEngine;

/// <summary>
/// 战斗碰撞策略的唯一入口（层号约定见 Assets/Editor/CombatCollisionSetup.cs）。
///
/// 两条规则（2026-11-06 需求变更：主角与怪之间不再有物理碰撞）：
///   ① Enemy × Enemy  **永远不碰**：怪物可以重叠在一起，不再互相顶开、
///      不再把队友挤下平台。AI 自己有用令牌 / 侧翼槽位保持分散，所以不会全叠成一个点。
///   ② Player × Enemy **永远不碰**：玩家走动 / 跑动 / 闪避都能直接从怪身体里穿过去，
///      怪也不会被玩家挡住、顶开或推挤。
///
/// **关掉的是「物理碰撞」，不是「攻击判定」**：
///   敌人打玩家走 InHitBox（AABB 判定盒）/ EnemyArrow.HitsPlayer（坐标相交）→ status.TakeDamage；
///   玩家打敌人走 OverlapBoxAll(..., enemyMask) → target.TakeDamage。
///   两边都是显式几何查询，不依赖 OnCollision / OnTrigger 回调，
///   所以 IgnoreLayerCollision 对命中完全没有影响 —— 怪照样能攻击主角。
///
/// 为什么不用 Collider2D.excludeLayers 逐个改：那要每帧维护"这帧有谁在附近"，
/// 而且新冲进来的怪会漏。层对层的开关是 O(1)、即时生效、对场上所有实例一视同仁。
///
/// 注意：Project Settings → Physics 2D 的 Layer Collision Matrix 里 Player×Enemy 仍显示为勾选，
/// 这里在 BeforeSceneLoad 用 API 强制忽略（运行时状态，不写资产，也不会被矩阵覆盖）。
/// 需要编辑器矩阵也一致时，手动取消该勾选即可，效果相同。
/// </summary>
public static class PhysicsLayers
{
    /// <summary>与 CombatCollisionSetup.PlayerLayer 保持一致（0~31 的层号，不是 mask）</summary>
    public const int PlayerLayer = 9;
    /// <summary>与 CombatCollisionSetup.EnemyLayer 保持一致</summary>
    public const int EnemyLayer = 10;
    /// <summary>TagManager 里 Ground = 第 8 层（TilemapCollider2D 都在这一层）</summary>
    public const int GroundLayer = 8;

    /// <summary>跳跃穿台沿窗口是否正开着（只给调试 / 断言用，别拿它当业务开关）。</summary>
    public static bool PlayerTilePassthroughActive { get; private set; }

    /// <summary>
    /// JumpTilePassthrough 的唯一入口：临时忽略 / 恢复 Player × Ground。
    /// 只动这一对层，Enemy 相关的两条常驻规则完全不受影响。
    /// 物理层开关是全局运行时状态，所以所有调用都必须经过这里，便于集中复位与断言。
    /// </summary>
    public static void SetPlayerTilePassthrough(bool on)
    {
        // 不做 "值没变就 return" 的优化：物理层开关是全局运行时状态，
        // 一旦某次调用被跳过就可能和实际碰撞状态不同步（表现为「窗口明明开了却还是被墙挡」）。
        // 每帧一次 O(1) 调用，成本可忽略。
        Physics2D.IgnoreLayerCollision(PlayerLayer, GroundLayer, on);
        PlayerTilePassthroughActive = on;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    private static void Init()
    {
        // 进 Play / 换场景时先复位：上一次 Play 若在穿透窗口中被强行停止，
        // 运行时物理状态可能残留（编辑器面板矩阵不会告诉你是关着的）。
        Physics2D.IgnoreLayerCollision(PlayerLayer, GroundLayer, false);
        PlayerTilePassthroughActive = false;

        if (PlayerLayer == EnemyLayer)
        {
            Debug.LogError("[物理] Player / Enemy 层号相同，碰撞策略会失效（检查 Tools/物理/1）");
            return;
        }
        if (LayerMask.NameToLayer("Enemy") != EnemyLayer || LayerMask.NameToLayer("Player") != PlayerLayer)
        {
            Debug.LogWarning("[物理] 层名与约定不一致（Player=9 / Enemy=10）。" +
                             "请在编辑器里跑一次 Tools/物理/1 - 碰撞分层，否则怪物重叠 / 主角穿怪都不会生效。");
        }

        // ① 怪物之间不碰撞：可以重叠
        Physics2D.IgnoreLayerCollision(EnemyLayer, EnemyLayer, true);
        // ② 主角与怪常驻穿透：走动、跑动、闪避都直接穿过，双方互不推挤。
        //    这是一次性的全局设置（不再随闪避开关反复切换），攻击判定见类注释。
        Physics2D.IgnoreLayerCollision(PlayerLayer, EnemyLayer, true);
        // ③ 玩家方之间不碰撞：召唤物（2026-12-15）与主角同层，若互相挡路会把主角卡住。
        //    攻击判定不依赖层碰撞，关掉它不影响任何命中。
        Physics2D.IgnoreLayerCollision(PlayerLayer, PlayerLayer, true);
    }

    /// <summary>把玩家碰撞体的层校正到 Player（场景里旧实例可能还是 Default）</summary>
    public static void EnsurePlayerLayer(GameObject player)
    {
        if (player == null || player.layer == PlayerLayer) return;
        player.layer = PlayerLayer;
    }
}
