using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 角色名单与切换中枢：场景里**只有它**决定「现在谁被玩家操控」。
///
/// 工作方式：
///   · 启动时收集所有 <see cref="PlayableCharacter"/>（按 rosterIndex 排序，1 起），
///     默认把控权交给 currentIndex 那一个；
///   · <see cref="SwitchTo"/> 时：旧角色「让位」（恢复自己的 AI / 关掉 PlayerController），
///     新角色「接管」（压掉 AI，接收输入），并把相机目标换过去；
///   · 相机不会瞬移：CameraFollowPlayer 用一段固定速度平移过去，玩家能看清镜头飞向谁。
///
/// 快捷键（与 UI 按钮等价）：
///   1~9      直接选第 N 个
///   Tab      下一个
///   Shift+Tab 上一个
///
/// 让位语义（releaseResumesAI）：默认 true —— 你切走的角色会回到自己的 AI，
/// 场景仍然是活的（切到骷髅，哥布林照样来打你）。想做成「一次性试玩台」
/// 把 AI 都冻住的话，把它关掉即可。
/// </summary>
[DisallowMultipleComponent]
public class CharacterRoster : MonoBehaviour
{
    public static CharacterRoster Instance { get; private set; }

    [Header("名单")]
    [Tooltip("留空 = 启动时自动收集场景里所有 PlayableCharacter（推荐）")]
    public List<PlayableCharacter> characters = new List<PlayableCharacter>();
    [Tooltip("启动时默认操控第几个（0 起）。一般留 0 = 主角")]
    public int startIndex = 0;

    [Header("切换行为")]
    [Tooltip("切走的角色恢复自己的 AI。关掉则切走后原地待机（纯试玩台）")]
    public bool releaseResumesAI = true;

    [Header("快捷键")]
    public bool enableHotkeys = true;
    public bool enableTabCycle = true;

    /// <summary>切换完成（参数 = 当前索引）</summary>
    public event Action<int> OnChanged;

    private int _index = -1;
    private CameraFollowPlayer _cam;
    private bool _ready;

    public int Count { get { return characters.Count; } }
    public int CurrentIndex { get { return _index; } }
    public PlayableCharacter Current
    {
        get { return (_index >= 0 && _index < characters.Count) ? characters[_index] : null; }
    }

    private void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(this); return; }
        Instance = this;
    }

    private void Start()
    {
        if (characters.Count == 0) CollectAll();
        characters.RemoveAll(c => c == null);
        characters.Sort((a, b) => a.rosterIndex.CompareTo(b.rosterIndex));

        _cam = FindCameraFollow();
        _ready = true;

        int idx = Mathf.Clamp(startIndex, 0, Mathf.Max(0, characters.Count - 1));
        Apply(idx, false);
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    /// <summary>自动收集：包含未激活的（有些角色可能是关着的）</summary>
    public void CollectAll()
    {
        characters.Clear();
        var found = FindObjectsOfType<PlayableCharacter>(true);
        characters.AddRange(found);
    }

    private static CameraFollowPlayer FindCameraFollow()
    {
        if (Camera.main != null)
        {
            var c = Camera.main.GetComponent<CameraFollowPlayer>();
            if (c != null) return c;
        }
        return FindObjectOfType<CameraFollowPlayer>();
    }

    private void Update()
    {
        if (!_ready || !enableHotkeys || characters.Count == 0) return;

        for (int i = 0; i < 9 && i < characters.Count; i++)
        {
            if (Input.GetKeyDown(KeyCode.Alpha1 + i)) { SwitchTo(i); return; }
        }

        if (enableTabCycle && Input.GetKeyDown(KeyCode.Tab))
        {
            bool back = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            int next = (_index + (back ? -1 : 1) + characters.Count) % characters.Count;
            SwitchTo(next);
        }
    }

    /// <summary>切到第 index 个（0 起）。越界/重复会直接忽略。</summary>
    public void SwitchTo(int index)
    {
        if (!_ready || characters.Count == 0) return;
        if (index < 0 || index >= characters.Count) return;
        if (index == _index) return;
        Apply(index, true);
    }

    /// <summary>按名字切（调试/自动化用）</summary>
    public bool SwitchToName(string name)
    {
        for (int i = 0; i < characters.Count; i++)
        {
            if (characters[i] != null && characters[i].Name == name) { SwitchTo(i); return true; }
        }
        return false;
    }

    private void Apply(int index, bool animateCamera)
    {
        // 先让位旧的，再接管新的：避免两个角色同时处于「有人控制」的中间态
        if (_index >= 0 && _index < characters.Count && characters[_index] != null)
        {
            var old = characters[_index];
            if (releaseResumesAI) old.SetControlled(false);
            else
            {
                // 试玩台模式：让位但把 AI 也压住（SetControlled(false) 会恢复 AI，
                // 所以这里先切走再立刻关掉它身上的 AI —— 由 PlayableCharacter 内部状态决定）
                old.SetControlled(false);
                old.FreezeAI();
            }
        }

        _index = index;
        var cur = Current;
        if (cur == null) return;

        cur.SetControlled(true);

        if (_cam != null) _cam.Focus(cur.transform, animateCamera);

        if (OnChanged != null) OnChanged(_index);
    }

    /// <summary>供外部（自动化验收）读取：当前谁在控制</summary>
    public string CurrentName { get { return Current != null ? Current.Name : "-"; } }
}
