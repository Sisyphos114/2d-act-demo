using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// 史莱姆「跳起来撞向人」增量装配（2026-11-14）。
///
/// 为什么单独一个菜单而不重跑 Tools/敌人/9：菜单 9 会把 Idle 之外的 4 张旧表连同
/// .meta 全部重切、重写 sprite GUID，属于「已验收素材大动」；这里只切新的 AttackHop 表、
/// 只 upsert 一条 clip、只改 attacks[0] 的动作/时序/位移字段，其余一律保留。
///
/// 为什么必须同步 prefab：SlimeBrain.attacks 是**序列化字段**，EnsureDefaultAttacks()
/// 只在 attacks 为空时才用代码默认值；只改 MakeDefaultAttacks() 对现有 prefab 完全无效
/// （与 NaiwaAI 那次同一个坑）。
///
/// 菜单：Tools/敌人/10 - 接入史莱姆跳扑攻击（幂等）
/// 前置：Enemy/_outbox/史莱姆/AttackHop/sheet_R.png 已拷到 Assets/Art/Enemy/史莱姆/AttackHop/
/// </summary>
public static class SlimeHopSetup
{
    const string PNG    = "Assets/Art/Enemy/史莱姆/AttackHop/sheet_R.png";
    const string PREFAB = "Assets/Prefabs/Slime.prefab";
    const float  FPS    = 12f;   // 12 帧 / 1.0s，命中在 f6 = 起播后 0.50s

    [MenuItem("Tools/敌人/10 - 接入史莱姆跳扑攻击（幂等）", false, 10)]
    public static void Run()
    {
        AssetDatabase.Refresh();
        if (!File.Exists(PNG))
        {
            Debug.LogError("[史莱姆跳扑] 缺 " + PNG + "（先把出库表拷进来）");
            return;
        }

        int cols, rows;
        Sprite[] frames = SlimeActionSetup.SliceAndImport(PNG, "AttackHop", out cols, out rows);
        if (frames == null || frames.Length == 0)
        {
            Debug.LogError("[史莱姆跳扑] 切图失败：" + PNG);
            return;
        }
        Debug.Log(string.Format("[史莱姆跳扑] 切图 {0} 帧（{1}×{2} 格）", frames.Length, cols, rows));

        GameObject root = PrefabUtility.LoadPrefabContents(PREFAB);
        if (root == null)
        {
            Debug.LogError("[史莱姆跳扑] 打不开 " + PREFAB);
            return;
        }

        SlimeNPC npc = root.GetComponent<SlimeNPC>();
        SlimeBrain brain = root.GetComponent<SlimeBrain>();
        if (npc == null || brain == null)
        {
            Debug.LogError("[史莱姆跳扑] prefab 缺 SlimeNPC / SlimeBrain");
            PrefabUtility.UnloadPrefabContents(root);
            return;
        }

        // ---- clip upsert ----
        var list = new List<SlimeNPC.Clip>(npc.clips ?? new SlimeNPC.Clip[0]);
        SlimeNPC.Clip hop = null;
        foreach (var c in list)
            if (c != null && c.action == SlimeNPC.ActionId.AttackHop) { hop = c; break; }
        if (hop == null)
        {
            hop = new SlimeNPC.Clip { action = SlimeNPC.ActionId.AttackHop };
            list.Add(hop);
        }
        hop.frames = frames;
        hop.fps = FPS;
        hop.loop = false;          // 播完停在落地回弹的末帧
        npc.clips = list.ToArray();
        EditorUtility.SetDirty(npc);

        // ---- 攻击参数：动作/时序/位移以代码为真源，平衡数值沿用 prefab ----
        AttackSpec fresh = SlimeBrain.MakeDefaultAttacks()[0];
        if (brain.attacks != null && brain.attacks.Length > 0 && brain.attacks[0] != null)
        {
            AttackSpec old = brain.attacks[0];
            fresh.minRange = old.minRange;         fresh.maxRange = old.maxRange;
            fresh.cooldown = old.cooldown;         fresh.damage = old.damage;
            fresh.poiseDamage = old.poiseDamage;   fresh.knockback = old.knockback;
            fresh.hitstop = old.hitstop;
            fresh.hitOffsetX = old.hitOffsetX;     fresh.hitWidth = old.hitWidth;
            fresh.hitHeight = old.hitHeight;       fresh.hitOffsetY = old.hitOffsetY;
            fresh.needsToken = old.needsToken;     fresh.weight = old.weight;
            brain.attacks[0] = fresh;
        }
        else
        {
            brain.attacks = SlimeBrain.MakeDefaultAttacks();
        }
        brain.suppressHopInAttack = true;   // 关掉物理双跳，腾空只在精灵帧里
        EditorUtility.SetDirty(brain);

        PrefabUtility.SaveAsPrefabAsset(root, PREFAB);
        PrefabUtility.UnloadPrefabContents(root);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        AttackSpec s = brain.attacks[0];
        Debug.Log(string.Format(
            "[史莱姆跳扑] OK clips={0} hopFrames={1} fps={2} actionId={3} HitTime={4:0.00}s Total={5:0.00}s lunge={6:0.0}u/s suppressHop={7}",
            npc.clips.Length, frames.Length, FPS, s.actionId, s.HitTime, s.TotalTime,
            s.lungeSpeed, brain.suppressHopInAttack));
    }
}
