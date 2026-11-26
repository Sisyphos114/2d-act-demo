using UnityEngine;

/// <summary>
/// 战斗模拟操纵台（临时件）：主角血量 / 主角攻击 / 敌方受击都还没有正式实现，
/// 用这个组件把「伤害事件」注入进去，先让三套新动作（奔跑 / 战吼 / 催眠）能在游戏里跑起来。
///
/// 按键：
///   1  主角受击：扣 playerHitDamage 点血（看企鹅「玩家血量 <50% → 概率催眠」）
///   2  主角被击倒：必定触发催眠（看「玩家被击倒 → 必催眠」）
///   3  主角回满血
///   4  所有企鹅受击：扣 enemyHitDamage 点血（看「受击 + 血量 ≤60% → 战吼，仅一次」）
///   5  全部重置（主角满血 + 企鹅满血、恢复未战吼）
///
/// 左下角 HUD 实时显示主角血量与每只企鹅的血量 / 状态 / 动作。
/// 正式战斗系统接入后：删掉这个脚本，把 PenguinNPCAI.TakeDamage / PlayerStatusSim.TakeDamage
/// 接到真正的伤害结算即可（AI 侧不需要改）。
/// </summary>
public class CombatSimDebug : MonoBehaviour
{
    [Header("模拟伤害")]
    [Tooltip("按 1 时主角一次受击扣的血")]
    public float playerHitDamage = 20f;
    [Tooltip("按 4 时企鹅一次受击扣的血（默认 25 → 第 4 下血量 0，途中越过 60% 触发战吼）")]
    public float enemyHitDamage = 25f;

    [Header("显示")]
    public bool showHud = true;
    [Tooltip("每隔多久重新收集一次场景中的企鹅（允许运行时新增 NPC）")]
    public float refreshInterval = 2f;

    private PlayerStatusSim _player;
    private PenguinNPCAI[] _penguins;
    private float _refreshTimer;
    private GUIStyle _label, _title;

    private void Start()
    {
        Refresh();
    }

    private void Update()
    {
        _refreshTimer -= Time.deltaTime;
        if (_refreshTimer <= 0f) Refresh();

        if (Input.GetKeyDown(KeyCode.Alpha1))
        {
            if (_player != null) _player.TakeDamage(playerHitDamage);
            else Debug.LogWarning("[CombatSim] 没找到 PlayerStatusSim（主角上没有挂该组件）");
        }

        if (Input.GetKeyDown(KeyCode.Alpha2))
        {
            if (_player != null) _player.Knockdown();
        }

        if (Input.GetKeyDown(KeyCode.Alpha3))
        {
            if (_player != null) _player.ResetFull();
        }

        if (Input.GetKeyDown(KeyCode.Alpha4))
        {
            foreach (var p in _penguins)
                if (p != null) p.TakeDamage(enemyHitDamage);
        }

        if (Input.GetKeyDown(KeyCode.Alpha5))
        {
            if (_player != null) _player.ResetFull();
            foreach (var p in _penguins)
                if (p != null) p.ResetCombat();
        }
    }

    private void Refresh()
    {
        _refreshTimer = Mathf.Max(0.2f, refreshInterval);
        if (_player == null) _player = GetComponent<PlayerStatusSim>();
        if (_player == null) _player = FindObjectOfType<PlayerStatusSim>();
        _penguins = FindObjectsOfType<PenguinNPCAI>();
    }

    private void OnGUI()
    {
        if (!showHud) return;

        if (_label == null)
        {
            _label = new GUIStyle(GUI.skin.label) { fontSize = 13, richText = true };
            _title = new GUIStyle(GUI.skin.label) { fontSize = 14, fontStyle = FontStyle.Bold, richText = true };
        }

        const float w = 330f, h = 210f;
        GUILayout.BeginArea(new Rect(10f, Screen.height - h - 10f, w, h), GUI.skin.box);

        GUILayout.Label("=== 战斗模拟 (1~5) ===", _title);

        if (_player != null)
        {
            string knock = _player.IsKnockedDown ? "<color=#ff6060>  ·  击倒中</color>" : "";
            GUILayout.Label($"主角  HP {_player.hp:0.#}/{_player.maxHp:0.#} ({_player.Hp01 * 100f:0}%){knock}", _label);
        }
        else
        {
            GUILayout.Label("主角  <color=#ffcc44>未找到 PlayerStatusSim</color>", _label);
        }

        GUILayout.Label($"1 主角受击 -{playerHitDamage:0}   2 主角被击倒   3 回满血", _label);
        GUILayout.Label($"4 企鹅受击 -{enemyHitDamage:0}   5 全部重置", _label);

        if (_penguins != null && _penguins.Length > 0)
        {
            GUILayout.Label("— 企鹅 —", _label);
            foreach (var p in _penguins)
            {
                if (p == null) continue;
                string roar = p.HasRoared ? "已战吼" : "未战吼";
                GUILayout.Label($"{p.name}: HP {p.hp:0}/{p.maxHp:0}  {p.StateName}  {p.action}  {roar}", _label);
            }
        }

        GUILayout.EndArea();
    }
}
