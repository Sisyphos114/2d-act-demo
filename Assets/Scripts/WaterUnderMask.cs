// WaterUnderMask.cs —— 浸水变色逻辑（SpriteRenderer + Tilemap 全覆盖）
//   同时处理两类物体：
//     A. 场景里所有 SpriteRenderer；
//     B. 场景里所有 Tilemap（逐格判定，每个有 tile 的 cell 独立染色）。
//   判定规则一致：包围盒/格子顶端 Y < waterLevelY → 原色 × wetColor（深蓝）；
//                 顶端 ≥ 水位线 → 恢复原色。
//   原色缓存策略（防"染色被场景保存后误当原色"）：
//     - 水上对象/格子：当前色即原色，直接缓存（水上从不改色）；
//     - 水下首次遇到：当前色 ÷ wetColor 反推原色。带染色保存也能自愈。
//   Tilemap 额外订阅 tilemapTileChanged：画/删新格子后自动重染。
//   [ExecuteAlways]：编辑模式调水位线实时预览。
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Tilemaps;

[ExecuteAlways]
public class WaterUnderMask : MonoBehaviour
{
    [Header("水位线（世界坐标 Y，与 WaterReflection 水面线一致）")]
    public float waterLevelY = -11.2f;

    [Header("浸水染色（乘法叠加在原色上，越深越蓝）")]
    public Color wetColor = new Color(0.30f, 0.55f, 0.78f, 1f);

    private readonly List<SpriteRenderer> sprites = new List<SpriteRenderer>();
    private readonly List<Tilemap> tilemaps = new List<Tilemap>();
    private readonly Dictionary<SpriteRenderer, Color> drySpriteCache = new Dictionary<SpriteRenderer, Color>();
    private readonly Dictionary<Tilemap, Dictionary<Vector3Int, Color>> dryTileCache
        = new Dictionary<Tilemap, Dictionary<Vector3Int, Color>>();
    private float lastY = float.NaN;
    private Color lastWet;
    // 重入守卫：SetColor/SetTileFlags 本身也会触发 tilemapTileChanged，
    // 批量写颜色期间必须忽略这些"回声事件"，否则 Apply→SetColor→事件→Apply 无限递归栈溢出
    private bool isApplyingTiles = false;
#if UNITY_EDITOR
    // 编辑模式合并画笔风暴：一次拖画会触发几十次 tileChanged，延迟到帧末只 Apply 一次
    private bool applyQueued = false;
#endif

    void OnEnable() { Rescan(); }
    void OnDisable()
    {
        Restore();
        UnsubscribeAll();
    }
    void OnDestroy()
    {
        Restore();
        UnsubscribeAll();
    }

    void Update()
    {
        // 水位线/染色变化才重刷（内容静态，开销极小）
        if (waterLevelY != lastY || wetColor != lastWet)
            Apply();
    }

    [ContextMenu("重新扫描场景 Sprite/Tilemap")]
    public void Rescan()
    {
        // ---- SpriteRenderer ----
        sprites.Clear();
        foreach (var sr in FindObjectsOfType<SpriteRenderer>(true))
        {
            if (sr == null || sr.sprite == null) continue;
            sprites.Add(sr);
        }
        var deadSr = new List<SpriteRenderer>();
        foreach (var kv in drySpriteCache)
            if (kv.Key == null || !sprites.Contains(kv.Key))
                deadSr.Add(kv.Key);
        foreach (var k in deadSr) drySpriteCache.Remove(k);

        // ---- Tilemap ----
        // tilemapTileChanged 是【静态事件】，全局订阅一次即可（事件参数带 Tilemap 引用）
        Tilemap.tilemapTileChanged -= OnTilesChanged; // 先退订防重复
        Tilemap.tilemapTileChanged += OnTilesChanged;
        tilemaps.Clear();
        var deadTm = new List<Tilemap>();
        foreach (var tm in FindObjectsOfType<Tilemap>(true))
        {
            if (tm == null) continue;
            tilemaps.Add(tm);
        }
        foreach (var kv in dryTileCache)
            if (kv.Key == null || !tilemaps.Contains(kv.Key))
                deadTm.Add(kv.Key);
        foreach (var k in deadTm) dryTileCache.Remove(k);

        Apply();
    }

    // 画/删 tile 后自动重染（静态事件：只处理本组件跟踪的 Tilemap）
    private void OnTilesChanged(Tilemap tm, Tilemap.SyncTile[] syncTiles)
    {
        if (isApplyingTiles) return;          // 自己 SetColor 触发的回声事件，忽略
        if (tm == null || !tilemaps.Contains(tm)) return;
        if (dryTileCache.TryGetValue(tm, out var cache))
        {
            foreach (var s in syncTiles)
                cache.Remove(s.position); // 新画/删除的格子清掉旧原色缓存
        }
#if UNITY_EDITOR
        // 编辑模式：画笔拖拽会连发大量事件，合并到帧末只跑一次，省 CPU 也避免撤销记录膨胀
        if (!Application.isPlaying)
        {
            if (!applyQueued)
            {
                applyQueued = true;
                UnityEditor.EditorApplication.delayCall += QueuedApply;
            }
            return;
        }
#endif
        Apply();
    }

#if UNITY_EDITOR
    private void QueuedApply()
    {
        applyQueued = false;
        if (this != null) Apply();
    }
#endif

    [ContextMenu("恢复全部原色")]
    public void Restore()
    {
        foreach (var kv in drySpriteCache)
            if (kv.Key != null)
                kv.Key.color = kv.Value;

        isApplyingTiles = true;
        try
        {
            foreach (var kv in dryTileCache)
            {
                var tm = kv.Key;
                if (tm == null) continue;
                foreach (var t in kv.Value)
                {
                    tm.SetTileFlags(t.Key, TileFlags.None); // 解锁颜色后才能写回
                    tm.SetColor(t.Key, t.Value);
                }
            }
        }
        finally { isApplyingTiles = false; }
        lastY = float.NaN;
    }

    // 一键修复：把场景里所有 Tilemap 格子颜色重置为不透明白（地形格子的原色），
    // 清空原色缓存后按当前水位线重新染色。
    // 用途：旧版 Divide 不反推 alpha，导致水下格子 alpha 被反复累乘衰减到近乎全透明时复原。
    [ContextMenu("修复：重置所有格子原色并重染")]
    public void ResetAllTilesToOpaque()
    {
        int count = 0;
        isApplyingTiles = true; // 屏蔽重置期间的 tileChanged 回声
        try
        {
            foreach (var tm in FindObjectsOfType<Tilemap>(true))
            {
                if (tm == null) continue;
                foreach (var pos in tm.cellBounds.allPositionsWithin)
                {
                    if (!tm.HasTile(pos)) continue;
                    tm.SetTileFlags(pos, TileFlags.None); // 解锁后才写得进颜色
                    tm.SetColor(pos, Color.white);
                    count++;
                }
            }
        }
        finally { isApplyingTiles = false; }

        dryTileCache.Clear(); // 丢掉被污染的"原色"缓存，让 Apply 从白色重新推
        Apply();
        Debug.Log("[浸水染色] 已重置 " + count + " 个格子的颜色为不透明白并重染。记得 Ctrl+S 保存场景。");
    }

    private void Apply()
    {
        ApplySprites();
        ApplyTilemaps();
        lastY = waterLevelY;
        lastWet = wetColor;
    }

    // ---- A. SpriteRenderer：整块包围盒顶边判定 ----
    private void ApplySprites()
    {
        for (int i = 0; i < sprites.Count; i++)
        {
            var sr = sprites[i];
            if (sr == null || sr.sprite == null) continue;

            if (sr.bounds.max.y >= waterLevelY)
            {
                Color dry;
                if (drySpriteCache.TryGetValue(sr, out dry))
                    sr.color = dry;
                else
                    drySpriteCache[sr] = sr.color;
            }
            else
            {
                Color dry;
                if (!drySpriteCache.TryGetValue(sr, out dry))
                {
                    dry = Divide(sr.color, wetColor);
                    drySpriteCache[sr] = dry;
                }
                sr.color = dry * wetColor;
            }
        }
    }

    // ---- B. Tilemap：逐格按 cell 世界顶边判定 ----
    private void ApplyTilemaps()
    {
        isApplyingTiles = true; // 屏蔽自己写颜色触发的回声事件
        try
        {
            foreach (var tm in tilemaps)
            {
                if (tm == null) continue;

                Dictionary<Vector3Int, Color> cache;
                if (!dryTileCache.TryGetValue(tm, out cache))
                {
                    cache = new Dictionary<Vector3Int, Color>();
                    dryTileCache[tm] = cache;
                }

                Grid grid = tm.layoutGrid;
                float cellH = (grid != null ? grid.cellSize.y : 1f) * tm.transform.lossyScale.y;

#if UNITY_EDITOR
                // 批量写颜色前登记一次撤销，避免逐格 SetColor 生成大量 Undo 记录吃内存
                bool undoRecorded = false;
#endif
                BoundsInt bounds = tm.cellBounds;
                foreach (var pos in bounds.allPositionsWithin)
                {
                    if (!tm.HasTile(pos)) continue;

                    // cell 中心 + 半格高 = 该格世界顶边
                    float topY = tm.GetCellCenterWorld(pos).y + cellH * 0.5f;
                    Color dry;
                    bool has = cache.TryGetValue(pos, out dry);
                    Color target;

                    if (topY >= waterLevelY)
                    {
                        if (has) target = dry;
                        else { cache[pos] = tm.GetColor(pos); continue; } // 水上当前色即原色
                    }
                    else
                    {
                        if (!has) cache[pos] = dry = Divide(tm.GetColor(pos), wetColor);
                        target = dry * wetColor;
                    }

                    // 颜色没变就不写（避免无意义事件与脏标记）
                    if (tm.GetColor(pos) == target) continue;
#if UNITY_EDITOR
                    if (!undoRecorded)
                    {
                        UnityEditor.Undo.RecordObject(tm, "浸水变色");
                        undoRecorded = true;
                    }
#endif
                    tm.SetTileFlags(pos, TileFlags.None); // LockColor 时 SetColor 不生效
                    tm.SetColor(pos, target);
                }
            }
        }
        finally { isApplyingTiles = false; }
    }

    private void UnsubscribeAll()
    {
        // 静态事件用类型名退订
        Tilemap.tilemapTileChanged -= OnTilesChanged;
    }

    // 反推原色 = 当前色 ÷ wetColor。
    // 【注意】alpha 必须一起反推：原实现只反推 RGB、把 alpha 原样带过，
    // 而染色是 dry*wet 写回 Tilemap 保存的，缓存又只存在内存里（域重载即丢），
    // 于是每次重载 alpha 都被再乘一次 wetColor.a（0.9725），累计上百次后
    // 衰减到 ≈0.017（近乎全透明）——水下地形就这么"消失"了。
    private static Color Divide(Color c, Color d)
    {
        return new Color(
            d.r > 0.001f ? Mathf.Min(1f, c.r / d.r) : c.r,
            d.g > 0.001f ? Mathf.Min(1f, c.g / d.g) : c.g,
            d.b > 0.001f ? Mathf.Min(1f, c.b / d.b) : c.b,
            d.a > 0.001f ? Mathf.Min(1f, c.a / d.a) : c.a);
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0.2f, 0.6f, 1f, 0.9f);
        Gizmos.DrawLine(new Vector3(-160, waterLevelY, 0), new Vector3(160, waterLevelY, 0));
    }
}
