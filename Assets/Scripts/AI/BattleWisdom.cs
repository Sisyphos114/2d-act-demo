using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 「战斗智慧」评分器：把每一种意图换算成一个 0~1.5 的分数，谁高就干谁。
///
/// 这就是"更聪明"的全部秘密 —— 不是更复杂的 if-else，而是把
/// 「距离 / 破绽 / 威胁 / 冷却 / 令牌 / 群体人数 / 自身状态」
/// 折算成分数，再用人格权重决定每一项的分量。
///
/// 举例（同一场景：玩家正在挥空，我在 3 米外）：
///   莽夫（aggression .85 / patience .25）→ 直接冲进去吃破绽；
///   老练（aggression .62 / patience .62 / caution .55）→ 先侧移一步确认，再进去；
///   群狼（teamwork .92）→ 没拿到令牌就先绕到玩家背后等。
/// </summary>
public class BattleWisdom
{
    private readonly EnemyPersonality p;
    private readonly List<EnemyIntent> _buffer = new List<EnemyIntent>(12);

    public BattleWisdom(EnemyPersonality personality)
    {
        p = personality ?? new EnemyPersonality();
    }

    public EnemyPersonality Personality { get { return p; } }

    // ============================================================
    // 各项评分
    // ============================================================

    /// <summary>进攻：距离对 + 冷却好 + 有令牌，再看破绽和胆量</summary>
    public float ScoreAttack(AttackSpec spec, EnemySense s, float cdLeft, bool tokenOk, float hp01, float damageMul = 1f)
    {
        if (spec == null || cdLeft > 0f || !tokenOk) return -1f;
        if (!s.InRange(spec)) return -1f;

        // 基线要明显高于"迂回"：不然怪会一直绕圈不敢打（实测过：
        // 基类 0.42 + 迂回 1.08 → 两个怪围着玩家转圈，把玩家顶着走，一下都不出）。
        float score = 0.55f + 0.30f * p.aggression;
        score += 0.55f * s.Vulnerability;                        // 抓破绽
        score += 0.16f * Mathf.Clamp(spec.weight, 0f, 2f);       // 招式偏好
        score -= 0.40f * p.caution * s.Threat;                   // 怕被反打
        score -= 0.30f * p.patience * (1f - s.Vulnerability);    // 有耐心就等破绽
        score += 0.22f * (1f - hp01) * p.aggression;             // 残血反扑

        // 位移招（冲撞 / 跳劈）的本职就是"从远处拉近"。
        // 不加这条，远距离时 Approach(≈0.90) 会一直压过冲撞(≈0.73)，
        // 结果怪只会一路小跑过来，冲撞永远用不上（2026-10-22 实测 7.5m 处 7 秒 0 次冲撞）。
        if (spec.IsGapCloser && Mathf.Abs(s.Dx) > p.preferredGap + 1.2f) score += 0.30f;

        // 重招在玩家被击倒时额外加分：这是"处决窗口"
        if (s.PlayerDown && spec.damage >= 20f) score += 0.25f;

        return Mathf.Clamp(score, 0f, 1.5f);
    }

    /// <summary>闪避：只在玩家真的起手且朝我时才有意义；谨慎度越高越容易触发</summary>
    public float ScoreDodge(EnemySense s, float hp01, bool ready)
    {
        if (!ready) return -1f;
        if (s.PlayerDodging || s.PlayerDown) return -1f;         // 打不到我的时候不用闪
        if (!s.PlayerAttacking) return -1f;

        // 前摇里闪最有效；判定段还能闪（只是已经贴脸，收益低一些）。
        // 注意：不能只认前摇 —— 玩家轻攻击前摇只有 0.2s，比杂兵的反应延迟还短，
        // 只认前摇会导致"永远来不及闪"（实测 13 秒 0 次闪避）。
        float urgency = s.PlayerStartup ? Mathf.Max(0.45f, s.IncomingUrgency) : 0.3f;
        if (!s.PlayerFacingMe) urgency *= 0.25f;

        float score = p.caution * (0.35f + 0.85f * urgency) + p.dodgeChance * 0.55f * urgency;
        score += (1f - hp01) * 0.15f * p.caution;                // 血少更惜命
        return Mathf.Clamp(score, 0f, 1.4f);
    }

    /// <summary>推进：贴到理想间距</summary>
    public float ScoreApproach(EnemySense s, float currentGap)
    {
        float dx = Mathf.Abs(s.Dx);
        float tooFar = Mathf.Clamp01((dx - p.preferredGap) / 4f);
        float score = 0.34f + 0.55f * p.aggression * tooFar;

        // 2026-10-22 修：站在"理想间距之外"却等冷却 = 干瞪眼。
        // 实测掠夺者在 3 米处 Hold(0.40) 赢过 Approach(0.36)，就那么站着不动，
        // 看起来像"行为没接上"。所以在够不到的距离外强制给推进加分。
        if (dx > p.preferredGap + 0.3f) score += 0.22f;

        score -= 0.28f * p.caution * s.Threat;
        if (s.PlayerDead) score = 0f;
        return Mathf.Clamp(score, 0f, 1.2f);
    }

    /// <summary>保持距离（等冷却 / 等令牌 / 观察）</summary>
    public float ScoreHold(EnemySense s, float hp01)
    {
        float score = 0.18f + 0.35f * p.patience;
        score += 0.25f * p.caution * s.Threat;
        score += 0.2f * (1f - hp01) * p.caution;
        if (s.PlayerDown) score -= 0.2f;      // 破绽在前，别站着了
        // 离得远还"保持距离" = 站着不动，减分（同上：这是"看起来没 AI"的元凶）
        if (Mathf.Abs(s.Dx) > p.preferredGap + 1.2f) score -= 0.25f;
        return Mathf.Clamp(score, 0f, 1.1f);
    }

    /// <summary>迂回包夹：同伴多 / 拿不到令牌 / 爱走位 时加分</summary>
    /// <param name="tokenFree">此刻是否还有攻击令牌空位。有令牌时不该绕圈 —— 迂回只是"排队时的礼貌"。</param>
    public float ScoreFlank(EnemySense s, int allyCount, bool hasToken, bool tokenFree)
    {
        if (allyCount <= 0) return -0.1f;

        // 有令牌空位：迂回只保留极低的吸引（避免"两个怪谁也不打、对着绕圈"）
        float score = tokenFree ? 0.12f : 0.45f;
        score += 0.35f * p.teamwork + 0.20f * p.mobility;
        if (!tokenFree) score += 0.10f;                       // 抢不到位置 → 绕侧给压力
        score += 0.10f * Mathf.Clamp01(allyCount / 3f);

        // 距离衰减：迂回只在"已经混战在一起"时才有意义。
        // 离得远就老老实实推进 —— 否则会出现"在 4 米外绕大圈、永远进不了攻击距离"（实测过）。
        score *= Mathf.Clamp01(1.15f - Mathf.Abs(s.Dx) / 6f);

        if (s.PlayerDead) score = 0f;
        return Mathf.Clamp(score, 0f, 1.3f);
    }

    /// <summary>脱离接触（血少且被压）</summary>
    public float ScoreRetreat(EnemySense s, float hp01, bool underPressure)
    {
        float score = 0f;
        if (hp01 < 0.35f) score += (0.35f - hp01) * 1.6f * p.caution;
        if (underPressure) score += 0.30f * p.caution;
        if (s.PlayerDown) score -= 0.3f;
        return Mathf.Max(0f, Mathf.Min(score, 1.1f));
    }

    // ============================================================
    // 选择
    // ============================================================
    public void Add(List<EnemyIntent> list, EnemyIntent intent)
    {
        if (intent.score > 0f) list.Add(intent);
    }

    /// <summary>取分数最高的意图；分数都太低时退回 Idle</summary>
    public EnemyIntent PickBest(List<EnemyIntent> candidates, EnemyIntent fallback)
    {
        EnemyIntent best = fallback;
        for (int i = 0; i < candidates.Count; i++)
        {
            if (candidates[i].score > best.score) best = candidates[i];
        }
        return best;
    }

    public static List<EnemyIntent> NewList() { return new List<EnemyIntent>(12); }
}
