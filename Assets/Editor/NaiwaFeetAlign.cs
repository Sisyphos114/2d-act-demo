using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 奶蛙脚底对齐地面（幂等）。
///
/// 背景（2026-11-14）：9.22 下移 48px（脚底 382→430）时跑过 AlignFeet，场景实例 y=4.66
/// 是按当时的碰撞盒底（局部 -1.359u）摆的；9.23 回移到 422 只改了素材像素、没重跑摆放；
/// 之后菜单 12 又对 prefab 重跑 ActorRig.Fit，把盒底刷成局部 -1.305u。于是编辑态 y=4.66
/// 对应的盒底只有 2.512，而 x=25.99 处地面**顶面**是 3.000 → 编辑态陷地 0.488u，
/// Play 时刚体被物理分离顶到 y≈5.163（脚底 3.015），每次进 Play 都会「弹一下」。
///
/// 注意：用户看到的「突然悬空」经逐帧探针证伪 —— 稳态脚底 gap 只有 0.015u，
/// 真正的离地峰值 0.657u 出现在 clip=Jump，是每 7s 一次的 realJump 自动跳。
/// 那个由 Naiwa.prefab 的 realJump=0 关掉，与本脚本无关。
///
/// 修法不猜像素、不改素材：按「当前 prefab 碰撞盒底」+「Ground 层射线（取顶面）」重算每个
/// 场景实例的 y，与 EnemyMount.AlignFeet 同一套口径（编辑模式不能信 col.bounds，
/// 必须手算 offset/size/scale）。以后只要改过脚位 / 重跑过菜单 12，再跑一次本菜单即可。
/// 零额度、可重复、只动奶蛙实例，不重摆其它敌人、不刷体型。
/// </summary>
public static class NaiwaFeetAlign
{
    private const float RayUp = 3f;
    private const float RayDown = 12f;
    private const float Epsilon = 0.001f;

    [MenuItem("Tools/奶蛙/脚底对齐地面（幂等）", false, 20)]
    private static void Menu()
    {
        Debug.Log(Run());
    }

    /// <summary>供 MCP / 命令行直调：返回完整报告，同时写 Library/naiwa_feet_align.txt。</summary>
    public static string Run()
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== 奶蛙脚底对齐（幂等） ===");

        Scene scene = EditorSceneManager.GetActiveScene();
        if (!scene.IsValid() || !scene.isLoaded)
        {
            sb.AppendLine("FAIL: 当前没有已加载的场景");
            Write(sb.ToString());
            return sb.ToString();
        }

        // 场景里所有挂 NaiwaAI 的实例（含嵌套在父节点下的）
        var all = new List<NaiwaAI>();
        foreach (GameObject root in scene.GetRootGameObjects())
            all.AddRange(root.GetComponentsInChildren<NaiwaAI>(true));

        int groundMask = LayerMask.GetMask("Ground");
        if (groundMask == 0)
        {
            sb.AppendLine("FAIL: 工程里没有 Ground 图层");
            Write(sb.ToString());
            return sb.ToString();
        }

        int moved = 0;
        foreach (NaiwaAI ai in all)
        {
            GameObject go = ai.gameObject;
            BoxCollider2D col = go.GetComponent<BoxCollider2D>();
            if (col == null) { sb.AppendLine("SKIP " + go.name + "：无 BoxCollider2D"); continue; }

            // 编辑模式下 col.bounds 可能是上一帧的旧值（EnemyMount 实测差 6 个单位），必须手算。
            float scaleY = go.transform.localScale.y;
            float boxBottomLocal = col.offset.y - col.size.y * 0.5f;
            float feet = go.transform.position.y + boxBottomLocal * scaleY;

            float x = go.transform.position.x;
            RaycastHit2D hit = Physics2D.Raycast(new Vector2(x, feet + RayUp), Vector2.down, RayDown, groundMask);
            if (hit.collider == null)
            {
                sb.AppendLine("SKIP " + go.name + "：x=" + x.ToString("F2") + " 处没找到 Ground");
                continue;
            }

            float dy = hit.point.y - feet;
            float before = go.transform.position.y;
            if (Mathf.Abs(dy) > Epsilon)
            {
                go.transform.position += new Vector3(0f, dy, 0f);
                EditorUtility.SetDirty(go.transform);
                moved++;
            }
            sb.AppendLine(go.name
                + "  x=" + x.ToString("F2")
                + "  boxBottomLocal=" + boxBottomLocal.ToString("F3")
                + "  ground=" + hit.point.y.ToString("F3")
                + "  feet " + feet.ToString("F3") + " -> " + (feet + dy).ToString("F3")
                + "  y " + before.ToString("F3") + " -> " + go.transform.position.y.ToString("F3")
                + "  dy=" + dy.ToString("F3")
                + "  " + (Mathf.Abs(dy) > Epsilon ? "ALIGNED" : "ALREADY_OK"));
        }

        if (moved > 0)
        {
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }
        sb.AppendLine("实例数=" + all.Count + "  调整=" + moved + "  场景=" + scene.path);
        sb.AppendLine("VERDICT: " + (all.Count > 0 ? "OK（脚底 = 地面碰撞体顶面）" : "SKIP（场景里没有奶蛙实例）"));
        Write(sb.ToString());
        return sb.ToString();
    }

    private static void Write(string text)
    {
        try
        {
            string lib = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "Library"));
            File.WriteAllText(Path.Combine(lib, "naiwa_feet_align.txt"), text, new UTF8Encoding(false));
        }
        catch (System.Exception e) { Debug.LogWarning("[NaiwaFeetAlign] 写日志失败：" + e.Message); }
    }
}
