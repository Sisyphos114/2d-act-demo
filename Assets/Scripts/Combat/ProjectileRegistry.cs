using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 投射物阵营。拦截逻辑只按阵营判敌我，不关心具体是导弹、炸弹还是箭。
/// </summary>
public enum ProjectileTeam
{
    None = 0,
    Enemy = 1,
    Player = 2,
}

/// <summary>
/// 能被「激光点阵」打掉的东西实现这个接口。
/// Intercept() 由拦截方调用，返回 true 表示本体已销毁（拦截成功）。
/// </summary>
public interface IInterceptable
{
    bool Intercept();
    ProjectileTeam Team { get; }
    Vector2 InterceptPoint { get; }
}

/// <summary>
/// 全局投射物登记表。
///
/// 为什么需要它：机甲的点阵激光要在「飞行物经过格点」的瞬间把它打掉，
/// 但投射物是各自 Update 里直线推进的（EnemyArrow / EnemyBolt / EnemyMissile / 投弹手的炸弹），
/// 让每个投射物自己去检测「有没有激光点」会把判定逻辑散到四个脚本里。
/// 反过来，让激光去查「附近有哪些飞行物」只需要一张表。
///
/// 约束：
///   · 登记/注销必须成对；对象被 Destroy 时靠 Purge() 兜底清理（Unity 的伪 null 不能直接判 == null）
///   · 表只在主线程读写（本工程所有投射物都在 Update 里跑），不加锁
/// </summary>
public static class ProjectileRegistry
{
    private static readonly List<MonoBehaviour> _items = new List<MonoBehaviour>();

    public static int Count { get { return _items.Count; } }

    public static void Add(MonoBehaviour projectile)
    {
        if (projectile == null) return;
        if (!_items.Contains(projectile)) _items.Add(projectile);
    }

    public static void Remove(MonoBehaviour projectile)
    {
        if (projectile == null) return;
        _items.Remove(projectile);
    }

    /// <summary>清掉已被销毁的引用，返回清理数量。拦截扫描前调一次即可。</summary>
    public static int Purge()
    {
        int n = 0;
        for (int i = _items.Count - 1; i >= 0; i--)
        {
            if (_items[i] == null) { _items.RemoveAt(i); n++; }
        }
        return n;
    }

    /// <summary>
    /// 找出「中心点落在 center + radius 圆内、阵营属于 hitTeam」的投射物并逐一把它打掉。
    /// 返回打掉的数量。radius 用平方比较，不做开方。
    ///
    /// ⚠ 必须先做快照再遍历：Intercept() 内部会触发投射物自毁，自毁里又会调 Remove(this)，
    /// 边遍历边删会把索引打乱，导致漏掉后面的目标或越界。
    /// </summary>
    public static int Intercept(Vector2 center, float radius, ProjectileTeam hitTeam)
    {
        Purge();
        if (_items.Count == 0) return 0;

        MonoBehaviour[] snap = _items.ToArray();
        float r2 = radius * radius;
        int killed = 0;
        for (int i = 0; i < snap.Length; i++)
        {
            MonoBehaviour mb = snap[i];
            if (mb == null) continue;

            IInterceptable it = mb as IInterceptable;
            if (it == null) continue;
            if (hitTeam != ProjectileTeam.None && it.Team != hitTeam) continue;

            Vector2 p = it.InterceptPoint;
            if ((p - center).sqrMagnitude > r2) continue;

            if (it.Intercept())
            {
                killed++;
                Remove(mb);        // 幂等：自毁里已经 Remove 过也不会出错
            }
        }
        return killed;
    }

    /// <summary>只问「附近有没有」，不改动任何东西（给「要不要放拦截」这类判断用）。</summary>
    public static bool AnyWithin(Vector2 center, float radius, ProjectileTeam team)
    {
        Purge();
        float r2 = radius * radius;
        for (int i = 0; i < _items.Count; i++)
        {
            IInterceptable it = _items[i] as IInterceptable;
            if (it == null) continue;
            if (team != ProjectileTeam.None && it.Team != team) continue;
            if ((it.InterceptPoint - center).sqrMagnitude <= r2) return true;
        }
        return false;
    }

    /// <summary>调试用：统计某阵营还剩几发在空中。</summary>
    public static int CountOf(ProjectileTeam team)
    {
        Purge();
        int n = 0;
        for (int i = 0; i < _items.Count; i++)
        {
            IInterceptable it = _items[i] as IInterceptable;
            if (it != null && it.Team == team) n++;
        }
        return n;
    }
}
