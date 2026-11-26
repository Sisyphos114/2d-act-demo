using UnityEngine;

/// <summary>
/// 臭企鹅 NPC 外观控制：把 Action / Dir 同步到 PenguinNPC.controller 的同名 Int 参数。
///   Action: 0=待机1, 1=待机2, 2=走路, 3=飞踢, 4=奔跑, 5=战吼, 6=催眠, 7=死亡, 8=哭泣,
///           9=疑惑（发现玩家）, 10=受击（普通受击与重击击退共用）
///   Dir:    1=朝右, -1=朝左（动画为预翻转的双向表，按参数切状态）
/// 未来 NPC AI（巡逻 / 对话）改这两个字段或调 SetAction/SetDir 即可。
/// </summary>
public class PenguinNPC : MonoBehaviour
{
    public enum ActionId
    {
        Idle1 = 0,
        Idle2 = 1,
        Walk = 2,
        Kick = 3,
        Run = 4,      // 发现玩家后奔跑到 kick 距离
        Roar = 5,     // 战吼（加 buff，受击且血量 ≤60% 触发一次）
        Hypno = 6,    // 催眠（玩家血量 <50% 概率触发 / 玩家被击倒必触发）
        Death = 7,    // 死亡（倒地，终态：播完保持最后一帧）
        Cry = 8,      // 哭泣（悲伤 debuff：自身血量 ≤30% 触发一次，释放全程无敌）
        Alert = 9,    // 疑惑（发现玩家：甩头警觉 1.6s，进入追击前的起手反应）
        Hurt = 10     // 受击（挨打后仰 1.07s；重击击退复用同一套，靠硬直时长/击退力度区分）
    }

    public ActionId action = ActionId.Idle1;
    [Range(-1, 1)] public int dir = 1;

    [Header("体型归一化")]
    [Tooltip("基准缩放（Idle1 为基准体型）")]
    public float baseScale = 0.7f;

    [Header("飞踢横向收窄")]
    [Tooltip("只对 Kick 生效的横向（X）压缩：1 = 不变，0.90 = 窄 10%。\n" +
             "★ 2026-10-16 飞踢重新生成后，新原画的比例已经正常：\n" +
             "  剪影 宽/高  Idle1 = 0.683，新 Kick = 0.658（反而更瘦），\n" +
             "  头宽/身高  Idle1 = 0.476，新 Kick = 0.498（仅 +4.7%）。\n" +
             "  因此默认回到 1（不收窄）。若之后觉得偏粗，可在 Inspector 里拖滑块。")]
    [Range(0.70f, 1.00f)] public float kickWidthScale = 1.00f;

    // ───── 下面这张表是「统一缩放」，与上面的 kickWidthScale（只压 X）互不影响 ─────
    // 各动作相对 Idle1 的「角色实际像素尺度比」（>1 = 该表画得更大，需缩小）。
    // 实测（PenguinSpritePipeline/newkick_measure.py，只取站姿帧，单位 px）：
    //          头内切圆R   头宽    身高    内容宽    头R比   身高比   几何平均
    //   Idle1   51.1     117.0   246.0   168.0    1.000   1.000   1.000   ← 基准
    //   Idle2   52.0     121.0   257.0   161.0    1.018   1.045   1.031
    //   Walk    53.2     123.0   250.0   151.5    1.042   1.016   1.029
    //   Kick    53.4     121.0   243.0   160.0    1.045   0.988   1.016
    //
    // 说明：头内切圆半径 R 用 distance_transform_edt 取内容上 45% 带的最大值，
    //       不受姿势 / 旋转 / 伸腿影响，是目前最可靠的「刚性尺度」尺子。
    //
    // ★ Kick 这一项 2026-10-16 从 1/1.280 改为 1/1.016：
    //   旧的飞踢原画「头大身小」（头 +48%、身高仅 +11%），才需要压到 1.28；
    //   重新生成后新原画与 Idle1 已基本同尺度（头 +4.5%、身高 -1.2%），
    //   取几何平均 1.016，头与身体各偏不到 3%。
    //
    // 注意：sprite pivot 已在各表 meta 里设为「脚底对齐碰撞盒底面」，
    //       因此这里缩放不会导致浮空/陷地（见 PenguinSpritePipeline/newkick_build.py）。
    //
    // ★ 2026-10-17 新增 Run / Roar / Hypno 三套动作：
    //   这三套原画是分别生成的，镜头比例不同（头内切圆 R：Idle1 51.2 / Run 61.4 /
    //   Roar 53.0 / Hypno 93.6）。这次不在这里补偿，而是先在纹理空间把它们缩放到
    //   Idle1 的尺度再切进 512 格（PenguinSpritePipeline/newact_build.py，
    //   指标 = 头内切圆 R 与身高 H90 的几何平均），产物自身就是「和 Idle1 同一大小」，
    //   所以这里全部填 1。运行时不再做缩放，pivot / 脚底线也天然对齐。
    private static readonly float[] ActionNormalizeScale =
    {
        1f,              // Idle1（基准）
        1f / 1.035f,     // Idle2
        1f / 1.030f,     // Walk（略偏身高：之前偏小）
        1f / 1.016f,     // Kick（新原画；头/身几何平均）
        1f,              // Run    —— 纹理已归一化
        1f,              // Roar   —— 纹理已归一化
        1f,              // Hypno  —— 纹理已归一化（原图 1.86 倍，已在 PNG 里缩掉）
        1f,              // Death  —— 实测身高 243px vs Idle1 246px（-1.2%），无需缩放
        1f,              // Cry    —— 纹理已归一化（cry_build.py，头 R 53.6 / 身高 235）
        1f / 1.033f,     // Alert  —— alert_hurt_build.py 归一化后头 R 52.9（Idle1 51.2，+3.3%）
        1f / 1.045f      // Hurt   —— 同上，头 R 53.5（+4.5%）；与 Idle1 同屏对比才看得出来，故精修
    };

    private static readonly int ActionHash = Animator.StringToHash("Action");
    private static readonly int DirHash = Animator.StringToHash("Dir");

    private Animator _anim;

    private void Awake()
    {
        _anim = GetComponent<Animator>();
        Apply();
    }

    public void SetAction(ActionId a)
    {
        action = a;
        Apply();
    }

    public void SetDir(int d)
    {
        dir = d;
        Apply();
    }

    private void Apply()
    {
        if (_anim == null) return;
        _anim.SetInteger(ActionHash, (int)action);
        _anim.SetInteger(DirHash, dir);

        // 体型归一化：不同动作的精灵图角色像素高度不同，按比例缩放保持视觉一致。
        // 另外飞踢额外做一次「只压 X、不压 Y」的横向收窄（见 kickWidthScale）：
        //   pivot.x 为 0.5（居中），所以 X 缩放是围绕格子中线对称收窄，不会左右偏移。
        //   高度保持不变，脚底线仍落在碰撞盒底面。
        float s = baseScale * ActionNormalizeScale[(int)action];
        float w = (action == ActionId.Kick) ? kickWidthScale : 1f;
        transform.localScale = new Vector3(s * w, s, s);
    }

#if UNITY_EDITOR
    // 运行中在 Inspector 改 Action/Dir 即时生效（测试用）
    private void OnValidate()
    {
        if (Application.isPlaying && _anim != null) Apply();
    }
#endif
}
