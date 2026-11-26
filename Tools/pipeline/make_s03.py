"""S03「打击感是三件事」= 12s，三段拼起来：
  ① 原速 4s   —— S02 里挑一个完整三连
  ② 0.25× 4s  —— 同一个终结技命中窗口放慢 4 倍（看顿帧与击退位移）
  ③ 关特效 4s —— Demo/frames/S03（DemoDirector 用 CombatFeedback.fxMuted 录的那 4s）

用法：python Tools/pipeline/make_s03.py
输出：Demo/clips/S03.mp4（1920×1080 / 60fps / 12.000s）

挑选规则：从 S02 的 log.csv 找第一处「atkStep 变 0（起手）」且 4 秒内能走完 0→1→2 的位置，
取那一段当 ①；② 取第 3 段（终结技）active 帧前 0.4s 起、共 1s 源帧。
"""
import csv
import os
import subprocess

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
S02 = os.path.join(ROOT, "Demo", "frames", "S02")
S03F = os.path.join(ROOT, "Demo", "frames", "S03")
OUT = os.path.join(ROOT, "Demo", "clips")
TMP = os.path.join(ROOT, "Demo", "clips", "_s03tmp")
FPS = 60
FONT = "C\\:/Windows/Fonts/msyh.ttc"


def read_log():
    with open(os.path.join(S02, "log.csv"), encoding="utf-8-sig") as f:
        return list(csv.DictReader(f))


def pick_combo(rows):
    """返回 (起手帧, 终结技 active 帧)；找不到就抛错，别默默出一段废片。"""
    start = None
    for i, r in enumerate(rows):
        step = int(r["atkStep"])
        if step == 0:
            # 起手帧：要求后面 4 秒（240 帧）内 0/1/2 都出现过
            window = rows[i:i + 240]
            seen = {int(x["atkStep"]) for x in window}
            if {0, 1, 2} <= seen:
                start = i
                break
    if start is None:
        raise SystemExit("[S03] S02 日志里找不到 4 秒内的完整三连")

    fin = None
    for r in rows[start:]:
        if int(r["atkStep"]) == 2 and r["atkActive"] == "1":
            fin = int(r["frame"])
            break
    if fin is None:
        raise SystemExit("[S03] 找不到终结技 active 帧")

    fin = max(fin, start + 30)      # 别让 ② 的窗口越过 ① 的开头
    return start, fin


def seg(name, src, start_frame, count, label, speed=1.0):
    out = os.path.join(TMP, name + ".mp4")
    vf = []
    if speed != 1.0:
        vf.append("setpts=PTS*%.4f" % speed)
        vf.append("fps=%d" % FPS)
    vf.append("drawtext=fontfile='%s':text='%s':fontsize=34:fontcolor=white@0.92:"
              "x=64:y=54:box=1:boxcolor=0x000000@0.45" % (FONT, label))
    cmd = [
        "ffmpeg", "-y", "-v", "error",
        "-start_number", str(start_frame), "-framerate", str(FPS),
        "-i", os.path.join(src, "f%04d.jpg"),
        "-frames:v", str(int(round(count * speed))),
        "-vf", ",".join(vf),
        "-c:v", "libx264", "-preset", "medium", "-crf", "16", "-pix_fmt", "yuv420p",
        "-r", str(FPS), out,
    ]
    subprocess.run(cmd, check=True)
    print("[S03]", name, "->", os.path.basename(out), "源帧", start_frame, "共", count)
    return out


def main():
    os.makedirs(OUT, exist_ok=True)
    os.makedirs(TMP, exist_ok=True)

    rows = read_log()
    start, fin = pick_combo(rows)
    print("[S03] 三连起手帧 =", start, "终结技 active 帧 =", fin)

    a = seg("a_speed1", S02, start, 240, "① 原速  1.0×")
    b = seg("b_slow", S02, max(0, fin - 24), 60, "② 慢放  0.25×", speed=4.0)
    c = seg("c_nofx", S03F, 0, 240, "③ 关特效  只留判定框")

    lst = os.path.join(TMP, "list.txt")
    with open(lst, "w", encoding="utf-8") as f:
        for p in (a, b, c):
            f.write("file '%s'\n" % p.replace("\\", "/"))

    final = os.path.join(OUT, "S03.mp4")
    subprocess.run([
        "ffmpeg", "-y", "-v", "error", "-f", "concat", "-safe", "0", "-i", lst,
        "-c:v", "libx264", "-preset", "medium", "-crf", "16", "-pix_fmt", "yuv420p",
        "-r", str(FPS), final,
    ], check=True)
    print("[S03] 完成 ->", final)


if __name__ == "__main__":
    main()
