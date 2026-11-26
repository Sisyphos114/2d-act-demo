using System;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 企鹅 Boss 行为诊断（`Tools/敌人/12`）。
///
/// 为什么需要它：「Boss 不过来打我 / 要贴得很近才攻击」这类问题，
/// 光看截图分不清是
///   (a) 探测/移动被场景装饰挡住（deco 挡路），
///   (b) 它自己觉得「已经到位了」在等飞踢冷却（_runHold 静立），
///   (c) 状态压根没进 Run（_player 为空 / 受击硬直 / 催眠等状态独占 return），
///   (d) 体型不对导致碰撞盒悬空、IsGrounded 判错。
/// 这四个的处理方式完全不同，猜一次就浪费一轮。所以把判据一次性打全。
///
/// 用法：Play 状态下在 Hierarchy 选中那只企鹅（或场景里任意一只 PenguinNPCAI），
///       点菜单；没选中就自动找场景里第一个带 PenguinNPCAI 的。
///       **不写任何文件**，纯读 + 打日志。
///
/// 菜单：Tools/敌人/12 - 诊断企鹅 Boss 行为
/// </summary>
public static class PenguinBossDiagnose
{
    private const BindingFlags ALL = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    [MenuItem("Tools/敌人/12 - 诊断企鹅 Boss 行为", false, 12)]
    public static void Run()
    {
        PenguinNPCAI ai = ResolveTarget();
        if (ai == null)
        {
            Debug.LogWarning("[企鹅诊断] 场景里没有 PenguinNPCAI（也没选中）。" +
                             "先跑 `Tools/敌人/11` 生成 prefab、`Tools/敌人/9` 摆进场景。");
            return;
        }

        var sb = new StringBuilder();
        sb.AppendLine("========== 企鹅 Boss 行为诊断 ==========");
        sb.AppendLine("目标：" + GameObjectPath(ai.transform) + "   (Play=" + Application.isPlaying + ")");

        // ---------- 1. 体型 ----------
        var npc = ai.GetComponent<PenguinNPC>();
        var sb2 = new StringBuilder();
        sb2.AppendLine("--- 体型 ---");
        if (npc != null)
        {
            sb2.AppendLine("  PenguinNPC.baseScale = " + npc.baseScale.ToString("0.0000")
                + "   action=" + npc.action + " dir=" + npc.dir);
            sb2.AppendLine("  transform.localScale = " + ai.transform.localScale.ToString("0.0000"));
            sb2.AppendLine("  ⚠️ 注意：localScale 由 PenguinNPC.Apply() 每次 SetAction 重写，" +
                           "它必须 = baseScale × 动作归一化系数（Idle1 系数为 1）。");
            if (Mathf.Abs(ai.transform.localScale.x - npc.baseScale) > 0.02f)
                sb2.AppendLine("     → 当前动作不是 Idle1，差值是动作归一化带来的（正常）");
        }
        else sb2.AppendLine("  ❌ 没有 PenguinNPC 组件");
        sb.Append(sb2);

        // ---------- 2. 碰撞箱 / 地面 ----------
        var col = ai.GetComponent<BoxCollider2D>();
        var rb = ai.GetComponent<Rigidbody2D>();
        sb.AppendLine("--- 碰撞与物理 ---");
        if (col != null)
        {
            Bounds b = col.bounds;
            sb.AppendLine("  collider size=" + col.size.ToString("0.00") + " offset=" + col.offset.ToString("0.00"));
            sb.AppendLine("  bounds 底边 y=" + b.min.y.ToString("0.000") + " 顶边 y=" + b.max.y.ToString("0.000")
                + "  x∈[" + b.min.x.ToString("0.00") + ", " + b.max.x.ToString("0.00") + "]");
        }
        else sb.AppendLine("  ❌ 没有 BoxCollider2D");
        if (rb != null)
            sb.AppendLine("  rigidbody velocity=" + rb.velocity.ToString("0.00")
                + " gravityScale=" + rb.gravityScale.ToString("0.00")
                + " simulated=" + rb.simulated);

        // ---------- 3. 感知参数 ----------
        sb.AppendLine("--- 感知 / 招式参数 ---");
        sb.AppendLine("  groundMask.value = " + ai.groundMask.value
            + "   (Ground 层 = " + LayerMask.GetMask("Ground") + "，相等才算只探地面)");
        sb.AppendLine("  chaseRadius=" + ai.chaseRadius + "  chaseLoseExtra=" + ai.chaseLoseExtra);
        sb.AppendLine("  kickRadius=" + ai.kickRadius + "  kickCooldown=" + ai.kickCooldown
            + "  kickDamage=" + ai.kickDamage);
        sb.AppendLine("  runSpeed=" + ai.runSpeed + "  patrolHalfRange=" + ai.patrolHalfRange);
        sb.AppendLine("  wallProbeLength=" + ai.wallProbeLength + "  edgeProbeForward=" + ai.edgeProbeForward
            + "  groundProbeLength=" + ai.groundProbeLength);

        // ---------- 4. 运行时内部状态（反射读私有字段）----------
        sb.AppendLine("--- 运行时状态（私有字段，反射读取）---");
        object st = GetField(ai, "_state");
        sb.AppendLine("  _state = " + (st != null ? st.ToString() : "?"));
        sb.AppendLine("  _runHold = " + GetField(ai, "_runHold")
            + "    ← true 表示「已进踢击范围，站着等冷却」，此时水平速度被清零");
        sb.AppendLine("  _kickCooldownTimer = " + F(GetField(ai, "_kickCooldownTimer")).ToString("0.00"));
        sb.AppendLine("  _hasRoared = " + GetField(ai, "_hasRoared")
            + "  _hasCried = " + GetField(ai, "_hasCried")
            + "  _contactBlocked = " + GetField(ai, "_contactBlocked"));
        sb.AppendLine("  _hypnoCooldownTimer = " + F(GetField(ai, "_hypnoCooldownTimer")).ToString("0.00")
            + "  _stuckTime = " + F(GetField(ai, "_stuckTime")).ToString("0.00"));

        // ---------- 5. 与玩家的距离 ----------
        sb.AppendLine("--- 与玩家的距离 ---");
        Transform player = GetField(ai, "_player") as Transform;
        if (player == null)
        {
            var tagged = GameObject.FindGameObjectWithTag("Player");
            sb.AppendLine("  _player = null  ❌" + (tagged != null
                ? "（但场景里有 Tag=Player 的物体「" + tagged.name + "」，说明 Start 时的查找失败或还没跑）"
                : "（场景里也找不到 Tag=Player 的物体）"));
        }
        else
        {
            float dx = player.position.x - ai.transform.position.x;
            float dist = Mathf.Abs(dx);
            sb.AppendLine("  player = " + player.name + "  pos=" + player.position.ToString("0.00"));
            sb.AppendLine("  |dx| = " + dist.ToString("0.000")
                + "   dx=" + dx.ToString("0.000") + "  dy=" + (player.position.y - ai.transform.position.y).ToString("0.000"));
            sb.AppendLine("  判定：chase=" + (dist <= ai.chaseRadius ? "✅在追击圈内" : "❌圈外（不会追）")
                + " / kick=" + (dist <= ai.kickRadius ? "✅可踢" : "❌够不着")
                + " / runHold=" + (dist <= ai.kickRadius * 0.95f ? "✅会站着等冷却" : "否"));
            sb.AppendLine("  ⚠️ dist 只算 x 距离，不看 y —— 玩家站在它头顶一层也会被判定「已到位」。");
        }

        // ---------- 6. 前方射线：到底被谁挡了 ----------
        sb.AppendLine("--- 前方探墙射线（看 deco 到底挡没挡）---");
        if (col != null)
        {
            int dir = npc != null && npc.dir != 0 ? npc.dir : 1;
            Bounds b = col.bounds;
            // 复刻 BlockedOrCliff 的探墙射线
            Vector2 wallOrigin = new Vector2(
                b.center.x + Mathf.Sign(dir) * (b.extents.x + 0.05f), b.min.y + b.size.y * 0.25f);
            sb.AppendLine("  探墙射线：起点 " + wallOrigin.ToString("0.00") + "  dir=" + dir
                + "  len=" + ai.wallProbeLength + "  mask=Ground");
            RaycastHit2D wh = Physics2D.Raycast(wallOrigin, new Vector2(dir, 0f), ai.wallProbeLength, ai.groundMask);
            sb.AppendLine("    → " + (wh.collider != null
                ? "命中「" + wh.collider.name + "」距离 " + wh.distance.ToString("0.00")
                : "未命中（前方 " + ai.wallProbeLength + " 内没有 Ground 层障碍）"));

            // 加长射线：看看更远处都有谁（这才是判断 deco 是否真挡路的关键）
            float probe = 8f;
            RaycastHit2D[] far = Physics2D.RaycastAll(wallOrigin, new Vector2(dir, 0f), probe, ai.groundMask);
            sb.AppendLine("  加长探测（" + probe + "m，mask=Ground）：" + far.Length + " 个命中");
            foreach (var h in far)
                sb.AppendLine("    · " + h.collider.name.PadRight(28) + " 距离 " + h.distance.ToString("0.00")
                    + "  层=" + LayerMask.LayerToName(h.collider.gameObject.layer));

            // 不分图层扫一遍：看看有没有非 Ground 层的东西挡路（那些企鹅的射线根本看不到）
            RaycastHit2D[] any = Physics2D.RaycastAll(wallOrigin, new Vector2(dir, 0f), probe);
            var others = new System.Collections.Generic.List<string>();
            foreach (var h in any)
                if (h.collider.gameObject.layer != LayerMask.NameToLayer("Ground"))
                    others.Add(h.collider.name + "(" + LayerMask.LayerToName(h.collider.gameObject.layer) + ")");
            sb.AppendLine("  不分图层（" + probe + "m）："
                + (others.Count == 0 ? "只有 Ground 层的东西" : "还有 → " + string.Join("、", others)));
        }

        // ---------- 6.5 脚底向下的落地射线：到底悬空没有 ----------
        sb.AppendLine("--- 脚底向下探测（悬空判定）---");
        if (col != null)
        {
            Bounds b = col.bounds;
            Vector2 downOrigin = new Vector2(b.center.x, b.min.y + 0.02f);
            sb.AppendLine("  射线起点（脚底上方 2cm）" + downOrigin.ToString("0.00"));

            RaycastHit2D dg = Physics2D.Raycast(downOrigin, Vector2.down, 20f, ai.groundMask);
            sb.AppendLine("  mask=Ground → " + (dg.collider != null
                ? "命中「" + dg.collider.name + "」  脚下间隙 = " + dg.distance.ToString("0.000")
                  + "  (" + (dg.distance > 0.12f ? "⚠️ 悬空/半空，落地会掉下去或踩空" : "✅ 贴地")
                  + ")  命中点 y=" + dg.point.y.ToString("0.000")
                : "❌ 下方 20m 内没有 Ground —— 它在虚空上方"));

            RaycastHit2D da = Physics2D.Raycast(downOrigin, Vector2.down, 20f);
            if (da.collider != null)
                sb.AppendLine("  不分图层 → 最近的是「" + da.collider.name + "」层="
                    + LayerMask.LayerToName(da.collider.gameObject.layer)
                    + " 距离 " + da.distance.ToString("0.000"));

            // 顺带看看它自己脚下有没有别的怪/装饰（会互相挤）
            Collider2D[] near = Physics2D.OverlapBoxAll(
                new Vector2(b.center.x, b.center.y), new Vector2(3f, 3f), 0f);
            var list = new System.Collections.Generic.List<string>();
            foreach (var c in near)
                if (c.gameObject != ai.gameObject)
                    list.Add(c.name + "(" + LayerMask.LayerToName(c.gameObject.layer) + ")");
            sb.AppendLine("  周围 3×3 内还有：" + (list.Count == 0 ? "无" : string.Join("、", list)));
        }

        // ---------- 7. 血量 ----------
        var hp = ai.GetComponent<EnemyHealth>();
        if (hp != null)
            sb.AppendLine("--- 血量 ---  " + hp.displayName + " " + hp.hp.ToString("0") + "/" + hp.maxHp
                + "  (" + (hp.Hp01 * 100f).ToString("0") + "%)  showTopBar=" + hp.showTopBar
                + "  invincible=" + hp.IsInvincible);
        else sb.AppendLine("--- 血量 ---  ❌ 没有 EnemyHealth");

        sb.AppendLine("======================================");
        Debug.Log(sb.ToString());
    }

    // ----------------------------------------------------------------

    private static PenguinNPCAI ResolveTarget()
    {
        GameObject sel = Selection.activeGameObject;
        if (sel != null)
        {
            var a = sel.GetComponent<PenguinNPCAI>();
            if (a != null) return a;
        }
#if UNITY_2021_2_OR_NEWER
        return UnityEngine.Object.FindFirstObjectByType<PenguinNPCAI>();
#else
        return UnityEngine.Object.FindObjectOfType<PenguinNPCAI>();
#endif
    }

    private static object GetField(object target, string name)
    {
        if (target == null) return null;
        Type t = target.GetType();
        while (t != null)
        {
            FieldInfo f = t.GetField(name, ALL);
            if (f != null) return f.GetValue(target);
            t = t.BaseType;
        }
        return null;
    }

    private static float F(object o) { return o is float ? (float)o : 0f; }

    private static string GameObjectPath(Transform t)
    {
        string p = t.name;
        while (t.parent != null) { t = t.parent; p = t.name + "/" + p; }
        return p;
    }
}
