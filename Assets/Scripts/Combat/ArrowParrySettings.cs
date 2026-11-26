using UnityEngine;

/// <summary>
/// 箭矢偏转 / 弹反的全部可调数值。挂在主角物体上（场景里已序列化一份），
/// 静态服务 ArrowParry 在 Awake 时读它，所以 Inspector 里改完立刻生效、不用改代码。
///
/// 三档「完美弹反」成功率是刻意分开的：
///   轻攻击 / 重击在完美窗口内也只是「有机会」打回去，Y 主动招架才是稳定手段。
///   想把随机性去掉，把三个 chance 全设 1 就变成纯「窗口判定」。
/// </summary>
[DisallowMultipleComponent]
public class ArrowParrySettings : MonoBehaviour
{
    [Header("完美时机 · 窗口（箭到主角的水平距离，世界单位）")]
    [Tooltip("普通攻击 / 重击打中箭时，距离 ≤ 此值才算「完美时机」")]
    public float attackPerfectDistance = 1.40f;
    [Tooltip("Y 主动招架的完美窗口更宽 —— 这就是「Y 更容易达成完美弹反」的主要来源")]
    public float yPerfectDistance = 3.00f;

    [Header("完美弹反 · 成功率（0~1，1 = 窗口内必定弹反）")]
    [Range(0f, 1f)] public float lightPerfectChance = 0.35f;
    [Range(0f, 1f)] public float heavyPerfectChance = 0.50f;
    [Range(0f, 1f)] public float yPerfectChance = 1.00f;

    [Header("判定")]
    [Tooltip("箭没有碰撞体，按点做 AABB；这个容差约等于半支箭长")]
    public float arrowPad = 0.28f;

    [Header("完美弹反 · 反射箭")]
    [Tooltip("反射速度 = 原箭速 × 此值")]
    public float reflectSpeedMul = 1.6f;
    [Tooltip("反射伤害 = 原箭伤害 × 此值")]
    public float reflectDamageMul = 1.8f;
    [Tooltip("反射箭的削韧（能打断霸体蓄力招）")]
    public float reflectPoise = 20f;
    [Tooltip("反射箭命中敌人的卡肉（秒）")]
    public float reflectHitstop = 0.10f;
    [Tooltip("反射箭最长存活（秒）")]
    public float reflectLife = 2.5f;

    [Header("普通偏转")]
    [Tooltip("下劈打落：坠落存活时长")]
    public float dropLife = 0.75f;
    [Tooltip("弹飞存活时长")]
    public float knockLife = 0.65f;
    [Tooltip("弹飞水平初速")]
    public float knockSpeed = 9f;
    [Tooltip("弹飞上抛初速")]
    public float knockLift = 6f;
    [Tooltip("偏转后的重力加速度（取绝对值，向下）")]
    public float deflectGravity = 16f;
    [Tooltip("偏转后箭的自转角速度（度/秒）")]
    public float deflectSpin = 420f;

    [Header("Y 主动招架窗口")]
    [Tooltip("按 Y（招架防反 / 撤步斩）起手后，主动吸附并弹反来箭的持续时长")]
    public float yParryDuration = 0.32f;
    [Tooltip("Y 招架能吸到多远的来箭")]
    public float yParryRange = 3.00f;

    [Header("表现 / 调试")]
    public bool enableFx = true;
    public bool logEvents = true;

    void Awake()
    {
        ArrowParry.Configure(this);
    }
}
