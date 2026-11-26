# -*- coding: utf-8 -*-
"""
史莱姆补拍素材 → Unity 精灵表：抽帧 / 抠像 / 拼表。

关键点（都是踩过的坑）：
  · feet-px 184：Idle 单帧角色脚底在 512 格里距底 184px。新动作必须同值，
    否则进游戏脚会浮空或陷地。
  · target-height 130：Idle 角色像素身高 125~142（呼吸膨胀），取 130 做统一基准。
  · ref-height 跨动作共享：第一个动作跑完把 build.json 的 ref_h_px 传给后面三个，
    否则每个动作按自己的中位身高定标 → 四个动作之间角色大小不一致，切换时"变大变小"。
  · 绿幕：史莱姆是淡蓝灰色主体，绿幕不会吃本体（蓝幕会把身体边缘一起抠掉）。

用法：
    E:/anaconda3/python.exe _post_slime.py            # 处理全部已有视频
    E:/anaconda3/python.exe _post_slime.py Walk Death # 只处理指定动作
"""
import json
import os
import subprocess
import sys

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
PY = sys.executable
EXTRACT = os.path.join(ROOT, "Tools", "pipeline", "extract.py")

SRC_DIR = os.path.join(HERE, "史莱姆")
ART_ROOT = os.path.join(ROOT, "Assets", "Art", "Enemy", "史莱姆")

FEET_PX = 184
TARGET_H = 130
COLS = 5

# 每个动作抽多少帧：受击/死亡动作短，帧数少一点不容易糊
FRAMES = {"Walk": 10, "Attack": 10, "Hurt": 8, "Death": 10}
ORDER = ["Walk", "Attack", "Hurt", "Death"]


def main():
    want = sys.argv[1:]
    todo = [a for a in ORDER if (not want or a in want)]
    ref_h = None
    ok = []
    for name in todo:
        src = os.path.join(SRC_DIR, name + ".mp4")
        if not os.path.exists(src):
            print("[post] 跳过 %s：缺 %s" % (name, src))
            continue
        outdir = os.path.join(ART_ROOT, name)
        os.makedirs(outdir, exist_ok=True)

        cmd = [PY, EXTRACT,
               "--src", src, "--outdir", outdir,
               "--cols", str(COLS), "--target-frames", str(FRAMES.get(name, 10)),
               "--target-height", str(TARGET_H), "--feet-px", str(FEET_PX),
               "--chroma", "green"]
        if ref_h:
            cmd += ["--ref-height", str(ref_h)]
        print("\n[post] ===== %s =====" % name)
        print("  " + " ".join(cmd))
        r = subprocess.run(cmd, cwd=os.path.dirname(EXTRACT))
        if r.returncode != 0:
            print("[post] ❌ %s 抽帧失败" % name)
            continue

        bj = os.path.join(outdir, "build.json")
        if os.path.exists(bj):
            meta = json.load(open(bj, encoding="utf-8"))
            if ref_h is None:
                ref_h = meta.get("ref_h_px")
                print("[post] 基准身高 ref_h_px=%.2f（后续动作共用）" % ref_h)
            print("[post] %s: %d 帧 %dx%d 缩放 %.3f" % (
                name, meta["frames"], meta["cols"], meta["rows"], meta["scale"]))
        ok.append(name)

    print("\n[post] 完成：%s   基准身高=%s" % (ok, ref_h))


if __name__ == "__main__":
    main()
