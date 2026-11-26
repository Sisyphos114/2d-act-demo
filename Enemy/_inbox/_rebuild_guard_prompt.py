# -*- coding: utf-8 -*-
"""用 03 Idle 那条**已验证出片成功**的 prompt 做骨架，只把动作段换成「举盾」，
重新生成 w1_03_guard.txt。

为什么这么干：2026-11-15 23:10 第一版 Guard 是自己重写外观锚点的，出片造型漂移
（头骨变面具、盾变浅色圆盘、剑变白色长条、角色整体变小）。而 Idle 那条的
「外观锚点 / 唯一造型真源 / 画风锁定」三段已被实机验证能稳定复现造型，
所以 Guard 必须原文沿用，只替换动作段 —— 一致性优先于文采。
"""
import os

HERE = os.path.dirname(os.path.abspath(__file__))
IDLE = os.path.join(HERE, "prompts", "w1_03_idle.txt")
OUT = os.path.join(HERE, "prompts", "w1_03_guard.txt")

GUARD_ACTION = (
    "【动作 · 举盾防御循环】保持参考图这个持剑持盾的站姿，把圆木盾收进到身体正前方："
    "盾面朝向前方、上缘抬到与头骨下颌齐平，盾身遮住胸口与头骨下半；持盾的手臂屈肘内收、肩膀向前顶住承力；"
    "短剑收到盾的内侧后方，只露出斜向的剑尖，全程不挥动、不举高、不指向任何方向；"
    "双膝深屈、重心下沉，躯干略微前倾压向盾牌，双脚原地不迈步。"
    "整个循环只有两件事：胸腔随呼吸极缓慢地起伏一次，盾面因发力产生极轻微的颤抖；"
    "盾的位置、角度与大小全程不变。角色始终保持在原地，不产生水平位移，不改变镜头角度和人物大小，首尾姿态一致可循环。"
)

GUARD_BANS = (
    "【最高优先级禁令——无护盾光效】绝对不许出现任何形式的护盾特效：禁止盾面辉光、护盾光圈、能量护罩、"
    "半透明光幕、金色光墙、符文光纹、发光边框、盾面反射闪光、粒子护盾或任何发光物体；盾必须是一面普通的木盾，"
    "只有木纹、金属包边与中心凸起，不发光、不透明、不投射光圈。"
    "【最高优先级禁令——无箭与其他飞来物】画面中绝对不许出现箭、箭杆、箭羽、箭头、箭袋、弩矢、投射物、飞行物、"
    "飞来物、抛射物或任何暗示攻击来源的元素；也不许出现第二个角色、敌人、动物、道具、文字、图标或任何背景道具。"
)

SEP_STYLE = "【画风与比例锁定"
SEP_NOFX = "【最高优先级禁令——无特效与其他物体"


def main():
    s = open(IDLE, encoding="utf-8").read()
    i_appear = s.find("【外观锚点")
    i_ref = s.find("【最高优先级禁令——唯一造型真源")
    i_act = s.find("【动作")
    i_style = s.find(SEP_STYLE)
    i_nofx = s.find(SEP_NOFX)
    for name, i in (("外观锚点", i_appear), ("造型真源", i_ref), ("动作", i_act),
                    ("画风", i_style), ("无特效", i_nofx)):
        assert i > 0, "切分失败：" + name

    head = s[:i_appear]                                  # 构图 / 固定远景
    appear = s[i_appear:i_ref]                           # 外观锚点（原文）
    ref = s[i_ref:i_act].replace("Idle 参考图", "Guard 参考图")   # 唯一造型真源（原文）
    style = s[i_style:i_nofx]                            # 画风与比例锁定（原文）
    nofx = s[i_nofx:]                                    # 无特效 + 单角色尾巴（原文）

    txt = head + appear + ref + GUARD_ACTION + GUARD_BANS + style + nofx
    txt = txt.replace("首尾姿态一致可循环。全程无攻击特效、无其他物体、无翻滚倒地",
                      "首尾姿态一致可循环。全程无攻击特效、无护盾光效、无其他物体、无翻滚倒地")
    with open(OUT, "w", encoding="utf-8") as f:
        f.write(txt)
    print("w1_03_guard.txt 重写完成：%d 字" % len(txt))


if __name__ == "__main__":
    main()
