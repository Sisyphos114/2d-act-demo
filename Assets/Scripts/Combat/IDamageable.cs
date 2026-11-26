using UnityEngine;

/// <summary>
/// 通用受击接口。**玩家和敌人共用一条伤害管线**。
///
/// 为什么要这个接口：以前玩家的轻攻击是 `GetComponentInParent&lt;PenguinNPCAI&gt;()`，
/// 等于把"能打谁"写死在具体敌人类型上；每加一个新敌人就得改一次玩家代码。
/// 现在玩家只认 IDamageable，任何实现者（敌人 / 玩家 / 可破坏物）自动可打。
///
/// 实现者：
///   EnemyHealth      —— 所有敌人（血量 + 事件 + 死亡流程）
///   PlayerStatusSim  —— 主角自己（无敌帧 / 受击硬直 / 死亡重生）
///
/// DamageInfo 复用同一份结构：damage / knockback / knockdown / hitstop / source。
/// </summary>
public interface IDamageable
{
    /// <summary>已死亡（死亡后不再结算伤害）</summary>
    bool IsDead { get; }

    /// <summary>血量比例 0~1</summary>
    float Hp01 { get; }

    /// <summary>受击者自身 Transform（取位置放特效 / 算击退方向用）</summary>
    Transform Self { get; }

    /// <summary>结算一次伤害</summary>
    DamageResult TakeDamage(DamageInfo info);
}

/// <summary>
/// 伤害前置拦截：在扣血 / 无敌帧判定**之前**给受击者一次改变结算结果的机会。
///
/// 为什么需要它：格挡（武士防反）不是无敌帧，也不是简单的减伤 ——
/// 它要"伤害归零 + 挡住这一下 + 发起反击"，而这三件事必须发生在扣血之前。
/// 如果放在 OnDamaged 事件里，血已经掉了，再补回来会出现血条闪一下、
/// 削韧/卡肉/受击硬直也已经被触发。
///
/// 返回 null = 不拦截、走正常结算；返回其它值 = 直接作为 TakeDamage 的结果
/// （通常返回 DamageResult.Blocked）。
///
/// 实现者：SeedanceBrain（武士）。挂在同一个 GameObject 上，由 EnemyHealth 持有引用。
/// </summary>
public interface IDamageInterceptor
{
    DamageResult? InterceptDamage(DamageInfo info);
}
