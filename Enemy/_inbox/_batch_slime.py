# -*- coding: utf-8 -*-
"""
史莱姆补拍：Walk / Attack / Hurt / Death 四个动作，走豆包 AI 创作入口（每日免费额度）。

为什么要一个批处理脚本而不是一条条手敲：
  1. Chrome 的调试端口是**子进程**，Bash 一结束整棵进程树就被杀（踩过好几次），
     所以「拉起 Chrome + 跑完所有生成」必须待在同一个进程里。
  2. 四个动作共用同一张参考图、同一套提示词参数，串起来跑省得重复对齐。
  3. 任一个失败就立刻停，不要把后面的额度白白烧掉。

用法：
    E:/anaconda3/python.exe _batch_slime.py            # 全跑
    E:/anaconda3/python.exe _batch_slime.py walk hurt  # 只跑指定动作
"""
import os
import sys
import subprocess

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, "..", ".."))
PY = sys.executable

ENSURE = os.path.join(ROOT, "Tools", "pipeline", "ensure_chrome.py")
GEN = os.path.join(HERE, "_gen_ai.py")
# 用 _slime_recover.py 而不是老的 _recover_video.py：
# 老脚本是"就地找 video"，实测在 _gen_ai 取直链失败后页面已被乱点过，video 永远 0 条；
# 新脚本会**重新加载会话页**再点封面，实测一次就拿到（2026-11-06）。
RECOVER = os.path.join(HERE, "_slime_recover.py")
REF = os.path.join(HERE, "_greenscreen", "ref_pad", "05_小型史莱姆_p1_pad.png")
OUTDIR = os.path.join(HERE, "史莱姆")

# 2026-11-06：默认 waits=20（5 分钟）不够。第一版 Walk 在 12:23:31 发出，
# 12:28:31 超时，而页面当时仍在"三点跳动"生成中。豆包现在排队明显变慢，
# 拉到 40（10 分钟）再判超时。
WAITS = "40"

JOBS = [("walk", "Walk"), ("attack", "Attack"), ("hurt", "Hurt"), ("death", "Death")]


def main():
    want = [a.lower() for a in sys.argv[1:]]
    jobs = [j for j in JOBS if not want or j[0] in want]
    if not jobs:
        print("没有匹配的动作名，可用：" + ", ".join(k for k, _ in JOBS))
        return 2

    print("[batch] 步骤 0：确保 Chrome 调试端口就绪", flush=True)
    r = subprocess.run([PY, ENSURE, "--minimized"])
    if r.returncode != 0:
        print("[batch] ❌ Chrome 起不来，退出（不烧额度）", flush=True)
        return r.returncode

    os.makedirs(OUTDIR, exist_ok=True)
    ok, fail = [], []
    for key, name in jobs:
        prompt = os.path.join(HERE, "prompts", "_rendered", "slime_%s.green.txt" % key)
        out = os.path.join(OUTDIR, name + ".mp4")
        if not os.path.exists(prompt):
            print("[batch] ❌ 缺提示词 %s" % prompt, flush=True)
            fail.append(key)
            break
        print("\n[batch] ===== %s 开始（out=%s）=====" % (name, out), flush=True)
        r = subprocess.run([PY, GEN, "--ref", REF, "--prompt", prompt,
                            "--out", out, "--sec", "5", "--waits", WAITS,
                            "--tag", "slime_" + key])
        size = os.path.getsize(out) if os.path.exists(out) else 0
        if size < 50000:
            # 生成可能其实成功了、只是取直链那步超时/崩溃（豆包排队变慢时常见）。
            # 这时页面还停在那条会话上，直接抓 <video> 的 CDN 直链，不重新生成、不重烧额度。
            print("[batch] 回退：尝试从当前会话页直接取回视频", flush=True)
            subprocess.run([PY, RECOVER, "--out", out])
            size = os.path.getsize(out) if os.path.exists(out) else 0
        if r.returncode == 0 or size > 50000:
            if size <= 0:
                fail.append(name)
                print("[batch] ❌ %s 无产物，停止" % name, flush=True)
                break
            ok.append(name)
            print("[batch] ✅ %s 完成 %.2f MB" % (name, size / 1024 / 1024), flush=True)
        else:
            fail.append(name)
            print("[batch] ❌ %s 失败（rc=%s），停止后续动作" % (name, r.returncode), flush=True)
            break

    print("\n[batch] 汇总：成功 %s / 失败 %s" % (ok, fail), flush=True)
    return 0 if not fail else 1


if __name__ == "__main__":
    sys.exit(main())
