using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 群体作战协调器（静态，无需场景配置）。
///
/// 解决三个只在"多打一"时才出现的问题：
///   ① 叠人：所有怪同时扑上来，挤在同一个点上互相顶（还会把玩家推走）；
///      → 攻击令牌：同屏同时出手的敌人有上限，其余的保持距离 / 迂回 / 等破绽；
///   ② 排队：一个怪正在出招时，其他怪只能傻站着；
///      → 侧翼槽位：让后来者绕到目标两侧，形成包夹而不是排队；
///   ③ 割裂：远处待机的怪对队友的遭遇毫无反应。
///      → 呼救：交战的怪会广播目标位置，附近的同伴被叫醒。
///
/// 用法：EnemyAgentBase 在 OnEnable 注册、OnDisable 注销，其余由基类自动调用。
/// </summary>
public static class EnemyGroup
{
    /// <summary>同屏同时出招的敌人上限（超过的会 Hold / 迂回）</summary>
    public static int maxConcurrentAttackers = 2;

    /// <summary>包夹时每个人离目标的水平槽位距离</summary>
    public static float flankSlotOffset = 1.9f;

    private static readonly List<EnemyAgentBase> _agents = new List<EnemyAgentBase>();
    private static readonly HashSet<int> _tokens = new HashSet<int>();

    public static int AliveCount
    {
        get
        {
            int n = 0;
            for (int i = 0; i < _agents.Count; i++)
                if (_agents[i] != null && _agents[i].IsAlive) n++;
            return n;
        }
    }

    public static void Register(EnemyAgentBase a)
    {
        if (a == null) return;
        if (!_agents.Contains(a)) _agents.Add(a);
    }

    public static void Unregister(EnemyAgentBase a)
    {
        if (a == null) return;
        _agents.Remove(a);
        _tokens.Remove(a.AgentId);
    }

    /// <summary>某个点附近还活着的同伴数量（不含自己）</summary>
    public static int AliveCountNear(Vector3 pos, float radius, EnemyAgentBase except)
    {
        int n = 0;
        float r2 = radius * radius;
        for (int i = 0; i < _agents.Count; i++)
        {
            EnemyAgentBase a = _agents[i];
            if (a == null || a == except || !a.IsAlive) continue;
            if ((a.transform.position - pos).sqrMagnitude <= r2) n++;
        }
        return n;
    }

    // ============================================================
    // 攻击令牌
    // ============================================================
    public static bool HasToken(EnemyAgentBase a) { return a != null && _tokens.Contains(a.AgentId); }

    /// <summary>当前是否还有空位（不占位，只查询）</summary>
    public static bool TokenAvailable(EnemyAgentBase a)
    {
        if (a == null) return false;
        if (_tokens.Contains(a.AgentId)) return true;
        return _tokens.Count < Mathf.Max(1, maxConcurrentAttackers);
    }

    public static bool TryAcquireToken(EnemyAgentBase a)
    {
        if (a == null) return false;
        if (_tokens.Contains(a.AgentId)) return true;
        if (_tokens.Count >= Mathf.Max(1, maxConcurrentAttackers)) return false;
        _tokens.Add(a.AgentId);
        return true;
    }

    public static void ReleaseToken(EnemyAgentBase a)
    {
        if (a == null) return;
        _tokens.Remove(a.AgentId);
    }

    // ============================================================
    // 包夹槽位
    // ============================================================
    /// <summary>
    /// 建议我该站到目标的哪一侧（-1 左 / +1 右 / 0 不用挪）。
    /// 规则：挑同伴更少的一侧；两侧人数相同则优先"从正面绕到侧面"的那一侧。
    /// </summary>
    public static int SuggestFlankSide(EnemyAgentBase self, float targetX)
    {
        if (self == null) return 0;

        float myX = self.transform.position.x;
        int mySide = myX >= targetX ? 1 : -1;

        int left = 0, right = 0;
        for (int i = 0; i < _agents.Count; i++)
        {
            EnemyAgentBase a = _agents[i];
            if (a == null || a == self || !a.IsAlive) continue;
            float ax = a.transform.position.x;
            if (Mathf.Abs(ax - targetX) > flankSlotOffset * 3f) continue;   // 太远不算占位
            if (ax >= targetX) right++; else left++;
        }

        // 已经贴到目标身边（2.2 以内）就不要再横穿玩家换边 —— 2D 没有寻路，
        // 横穿只会把玩家一路顶着走（实测：两个怪左右换位，玩家被铲出地图边缘）。
        if (Mathf.Abs(myX - targetX) < 2.2f) return mySide;

        if (left == right) return mySide;           // 一样多：留在自己这一侧
        int crowded = left > right ? -1 : 1;
        return -crowded;                            // 去人少的那侧
    }

    /// <summary>包夹目标点（在目标左右 flankSlotOffset 处）</summary>
    public static float FlankPointX(float targetX, int side)
    {
        return targetX + Mathf.Sign(side) * flankSlotOffset;
    }

    // ============================================================
    // 呼救
    // ============================================================
    /// <summary>把目标位置广播给附近同伴，让它们进入交战</summary>
    public static void AlertAllies(Vector3 pos, float radius, EnemyAgentBase except)
    {
        float r2 = radius * radius;
        for (int i = 0; i < _agents.Count; i++)
        {
            EnemyAgentBase a = _agents[i];
            if (a == null || a == except || !a.IsAlive) continue;
            if ((a.transform.position - pos).sqrMagnitude <= r2) a.ReceiveAlert(pos);
        }
    }
}
