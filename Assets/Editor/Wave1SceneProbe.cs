using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// 只读场景探针（2026-11-17）：接入新角色后核对「摆位是否在相机视野内 / 脚底是否真贴地」。
/// 不做任何修改，批处理与 GUI 菜单都能跑。
///
/// 为什么需要它：EnemyMount.AlignFeet 在射线打空时会退回 place.y（画面看是「对齐了」，
/// 实际是悬空/陷地）；而相机位置在历次地形改动里漂过，记忆里的 x∈[-1.5,13.5] 可能已过期。
/// 这个探针直接读当前场景的真实数值，不靠记忆。
///
/// 菜单：Tools/敌人/14 - 场景摆位探针（只读）
/// 批处理：-executeMethod Wave1SceneProbe.Run
/// </summary>
public static class Wave1SceneProbe
{
    private static readonly string[] Targets =
    {
        "Naiwa", "Bomber", "Samurai", "Skeleton", "Raccoon",
        // 2026-12-05 Wave1 14-17（摆在台地右侧 x=35.5~46，验收要逐只核脚底与地面）
        "Bear", "RockGiant", "Wyvern", "ForestGuardian",
    };

    [MenuItem("Tools/敌人/14 - 场景摆位探针（只读）", false, 14)]
    public static void Run()
    {
        const string scenePath = "Assets/Scenes/World_Demo.unity";
        if (EditorSceneManager.GetActiveScene().path != scenePath)
            EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Single);

        var sb = new StringBuilder();
        sb.AppendLine("=== 场景摆位探针 " + scenePath + " ===");

        Camera cam = Camera.main;
        if (cam == null)
        {
            sb.AppendLine("!! 找不到 Main Camera");
        }
        else
        {
            float halfH = cam.orthographicSize;
            float halfW = halfH * cam.aspect;
            Vector3 c = cam.transform.position;
            sb.AppendLine(string.Format("相机 pos=({0:0.00},{1:0.00}) ortho={2:0.00} aspect={3:0.00} → 可见 x∈[{4:0.00},{5:0.00}] y∈[{6:0.00},{7:0.00}]",
                c.x, c.y, halfH, cam.aspect, c.x - halfW, c.x + halfW, c.y - halfH, c.y + halfH));
        }

        GameObject player = GameObject.FindWithTag("Player");
        float px = 0f;
        if (player != null)
        {
            px = player.transform.position.x;
            BoxCollider2D pc = player.GetComponent<BoxCollider2D>();
            float pFeet = pc != null ? pc.bounds.min.y : player.transform.position.y;
            sb.AppendLine(string.Format("Player pos=({0:0.00},{1:0.00}) 脚底y={2:0.000}", px, player.transform.position.y, pFeet));
            // 相机在 Play 时会跟到玩家 X → 这里按玩家的 X 算「实机可见区」
            if (cam != null)
            {
                float hw = cam.orthographicSize * cam.aspect;
                sb.AppendLine(string.Format("→ Play 时可见 x∈[{0:0.00},{1:0.00}]", px - hw, px + hw));
            }
        }
        else sb.AppendLine("Player：没找到 tag=Player 的对象");

        foreach (string n in Targets)
        {
            GameObject go = FindInScene(n);
            if (go == null)
            {
                sb.AppendLine(n + "：场景中不存在");
                continue;
            }
            Vector3 p = go.transform.position;
            float feetY = p.y;
            BoxCollider2D col = go.GetComponent<BoxCollider2D>();
            if (col != null)
            {
                Physics2D.SyncTransforms();       // 改完 transform 当帧读 bounds 是旧值
                feetY = col.bounds.min.y;
            }
            // 脚底下方 1.5u 内有没有地面（真贴地判据，不信任 place.y）
            RaycastHit2D hit = Physics2D.Raycast(
                new Vector2(p.x, feetY + 0.35f), Vector2.down, 1.6f,
                1 << LayerMask.NameToLayer("Ground"));
            string ground = hit.collider != null
                ? string.Format("地面 {0} 顶 y={1:0.000} 间距 {2:+0.000;-0.000}", hit.collider.name, hit.point.y, feetY - hit.point.y)
                : "!! 脚下 1.6u 内没有 Ground 层的碰撞体";

            float a = go.transform.lossyScale.x;
            sb.AppendLine(string.Format("{0}：pos=({1:0.00},{2:0.00}) scale={3:0.000} 脚底y={4:0.000} {5}",
                n, p.x, p.y, a, feetY, ground));
        }

        // 相机视野里各 x 的地面高度（摆位决策用）—— 覆盖玩家两侧各 12u
        if (cam != null || player != null)
        {
            sb.AppendLine("--- 地面高度扫描（x = 18~72，步长 0.5；新角色 21.5~46 全在台地上）---");
            var row = new StringBuilder();
            float lo = 18f, hi = 72f;
            for (float x = lo; x <= hi; x += 0.5f)
            {
                RaycastHit2D h = Physics2D.Raycast(new Vector2(x, 12f), Vector2.down, 26f,
                    1 << LayerMask.NameToLayer("Ground"));
                row.Append(h.collider != null ? string.Format(" {0:0.0}:{1:0.0}", x, h.point.y) : string.Format(" {0:0.0}:无", x));
            }
            sb.AppendLine(row.ToString());
        }

        Debug.Log(sb.ToString());
    }

    private static GameObject FindInScene(string name)
    {
        foreach (GameObject go in Resources.FindObjectsOfTypeAll<GameObject>())
        {
            if (go.name != name) continue;
            if (go.scene.IsValid() && go.scene.isLoaded) return go;
        }
        return null;
    }
}
