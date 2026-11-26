using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Tilemaps; // TilemapCollider2D 所在命名空间

/// <summary>
/// PlayerController 物理配置工具。
/// 菜单：Tools/配置Player物理跳跃
///
/// 完成：
///   1. 确保 Ground layer 存在
///   2. Hero：禁用旧 HeroController（不删除，可逆，防双控制器冲突）
///   3. 添加/配置 Rigidbody2D（动态、冻结旋转、插值）+ CapsuleCollider2D
///   4. 创建 GroundCheck 子物体（脚底）
///   5. 挂载 PlayerController，赋值 groundCheck / groundMask
///   6. Animator 补 IsMove / IsJump 参数（缺失时）
///   7. 把场景中带 TilemapCollider2D 的地面 Tilemap 自动设为 Ground 层
///      （重画地图后新 Tilemap 默认在 Default 层，会导致 GroundCheck 永远判定离地：
///        起跳走空中二段跳分支、末帧 speed=0 永久冻结在跳跃帧、L 键地面门控不通过）
/// 不动 CameraFollowPlayer / Parallax2D / Sorting Order / 场景图层。
/// </summary>
public static class SetupPlayerPhysics
{
    [MenuItem("Tools/配置Player物理跳跃")]
    public static void Setup()
    {
        EnsureGroundLayer();

        var hero = GameObject.Find("Hero");
        if (hero == null)
        {
            Debug.LogError("[SetupPlayer] 场景中未找到 Hero");
            return;
        }

        // ---- 1. 禁用旧 HeroController（不删除；两个控制器并存会抢写位移/Animator）----
        var hc = hero.GetComponent<HeroController>();
        if (hc != null && hc.enabled)
        {
            hc.enabled = false;
            Debug.Log("[SetupPlayer] 已禁用 HeroController（可随时重新启用；攻击等输入迁移完成前由它保留）");
        }

        // ---- 2. Rigidbody2D ----
        var rb = hero.GetComponent<Rigidbody2D>();
        if (rb == null) rb = hero.AddComponent<Rigidbody2D>();
        rb.bodyType = RigidbodyType2D.Dynamic;
        rb.gravityScale = 1f;
        rb.constraints = RigidbodyConstraints2D.FreezeRotation;
        rb.interpolation = RigidbodyInterpolation2D.Interpolate;
        rb.collisionDetectionMode = CollisionDetectionMode2D.Continuous;

        // ---- 3. CapsuleCollider2D（角色 pivot=Center，高约1.9u）----
        var col = hero.GetComponent<CapsuleCollider2D>();
        if (col == null) col = hero.AddComponent<CapsuleCollider2D>();
        col.direction = CapsuleDirection2D.Vertical;
        col.size = new Vector2(0.7f, 1.75f);
        col.offset = Vector2.zero;

        // ---- 4. GroundCheck 子物体（脚底 y≈-0.98）----
        var gcT = hero.transform.Find("GroundCheck");
        if (gcT == null)
        {
            var gcGo = new GameObject("GroundCheck");
            gcGo.transform.SetParent(hero.transform, false);
            gcT = gcGo.transform;
        }
        gcT.localPosition = new Vector3(0f, -0.98f, 0f);

        // ---- 5. PlayerController ----
        var pc = hero.GetComponent<PlayerController>();
        if (pc == null) pc = hero.AddComponent<PlayerController>();
        pc.groundCheck = gcT;
        pc.groundMask = LayerMask.GetMask("Ground");
        // 参数保持脚本默认（moveSpeed7/jumpForce14/coyote0.12/hold0.18/upG1/fallMul2.2）

        EnsureAnimatorParams(hero);

        // ---- 6. 地面碰撞体：把带 TilemapCollider2D 的 Tilemap 自动设为 Ground 层 ----
        // 仅处理启用了 TilemapCollider2D 的对象（即可行走地面）；无碰撞体的装饰 Tilemap 不动
        int groundLayer = LayerMask.NameToLayer("Ground");
        int fixedCount = 0;
        foreach (var tc in Object.FindObjectsOfType<TilemapCollider2D>(true))
        {
            if (!tc.enabled || tc.gameObject.layer == groundLayer) continue;
            Debug.Log($"[SetupPlayer] 地面 Tilemap「{tc.gameObject.name}」原在 layer {LayerMask.LayerToName(tc.gameObject.layer)}(索引{tc.gameObject.layer})，已改为 Ground");
            tc.gameObject.layer = groundLayer;
            fixedCount++;
        }

        // 仍无任何 Ground 层碰撞体时才警告（背景图等无碰撞体的对象不算）
        bool groundExists = false;
        foreach (var c in Object.FindObjectsOfType<Collider2D>(true))
            if (c.enabled && c.gameObject.layer == groundLayer) { groundExists = true; break; }
        if (!groundExists)
            Debug.LogWarning("[SetupPlayer] 场景中没有任何 Ground 图层的 Collider2D：角色 Play 后会坠落。请创建地面（Tilemap/方块）并把 Layer 设为 Ground。");
        else if (fixedCount > 0)
            Debug.Log($"[SetupPlayer] 已把 {fixedCount} 个地面 Tilemap 设为 Ground 层");

        EditorSceneManager.MarkSceneDirty(EditorSceneManager.GetActiveScene());
        EditorSceneManager.SaveOpenScenes();
        Debug.Log("[SetupPlayer] 配置完成。A/D 移动、Space 跳跃（土狼时间+长按高跳+下落加速）。");
    }

    private static void EnsureGroundLayer()
    {
        if (LayerMask.NameToLayer("Ground") >= 0) return;

        var tagManager = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
        var layers = tagManager.FindProperty("layers");
        for (int i = 8; i < layers.arraySize; i++)
        {
            var el = layers.GetArrayElementAtIndex(i);
            if (string.IsNullOrEmpty(el.stringValue))
            {
                el.stringValue = "Ground";
                tagManager.ApplyModifiedProperties();
                return;
            }
        }
        Debug.LogWarning("[SetupPlayer] 无空 layer 槽位，请手动创建 Ground layer");
    }

    private static void EnsureAnimatorParams(GameObject hero)
    {
        var anim = hero.GetComponent<Animator>();
        if (anim == null || anim.runtimeAnimatorController == null) return;
        string path = AssetDatabase.GetAssetPath(anim.runtimeAnimatorController);
        var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
        if (ac == null) return;

        bool hasMove = false, hasJump = false;
        foreach (var p in ac.parameters)
        {
            if (p.name == "IsMove") hasMove = true;
            if (p.name == "IsJump") hasJump = true;
        }
        if (!hasMove) ac.AddParameter("IsMove", AnimatorControllerParameterType.Bool);
        if (!hasJump) ac.AddParameter("IsJump", AnimatorControllerParameterType.Bool);
        EditorUtility.SetDirty(ac);
    }
}
