"""S00 片头卡 / S10 片尾卡：纯 ffmpeg 渲染（不占 Unity 帧预算）。

用法：
    python Tools/pipeline/make_cards.py

输出：Demo/clips/S00.mp4、Demo/clips/S10.mp4
     1920×1080 / 60fps / H.264 CRF 16，长度严格 5.000s（300 帧），与排片表对齐。

字体用系统的微软雅黑（msyh.ttc），中文才不出豆腐块。
"""
import os
import subprocess

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
OUT = os.path.join(ROOT, "Demo", "clips")
FONT = "C\\:/Windows/Fonts/msyh.ttc"
FONT_B = "C\\:/Windows/Fonts/msyhbd.ttc"

W, H, FPS, DUR = 1920, 1080, 60, 5.0
BG = "0x0d1117"


def esc(s):
    """drawtext 的文本转义：冒号、逗号、单引号、百分号都要躲开。"""
    return (s.replace("\\", "\\\\")
             .replace(":", r"\:")
             .replace(",", r"\,")
             .replace("'", r"\'")
             .replace("%", r"\%"))


def line(text, size, y, color="white", bold=True, alpha=1.0):
    font = FONT_B if bold else FONT
    return ("drawtext=fontfile='%s':text='%s':fontsize=%d:fontcolor=%s@%.2f:"
            "x=(w-text_w)/2:y=%d" % (font, esc(text), size, color, alpha, y))


def render(name, layers, out_name):
    vf = ",".join(layers + ["fade=t=in:st=0:d=0.45", "fade=t=out:st=%.2f:d=0.35" % (DUR - 0.35)])
    cmd = [
        "ffmpeg", "-y", "-v", "error",
        "-f", "lavfi", "-i", "color=c=%s:s=%dx%d:d=%.3f:r=%d" % (BG, W, H, DUR, FPS),
        "-vf", vf,
        "-c:v", "libx264", "-preset", "medium", "-crf", "16",
        "-pix_fmt", "yuv420p", "-r", str(FPS),
        os.path.join(OUT, out_name),
    ]
    print("[cards]", name)
    subprocess.run(cmd, check=True)


def main():
    os.makedirs(OUT, exist_ok=True)

    # S00 片头：项目名 + 一句话定调 + 版本
    render("S00", [
        line("2D ACT Demo", 132, 360),
        line("Unity 2D · 自研战斗框架 · AI 驱动素材管线", 46, 540, color="0xC9D1D9", bold=False),
        line("技术展示  v1.0   2026-11", 30, 640, color="0x8B949E", bold=False),
    ], "S00.mp4")

    # S10 片尾：技术栈 / 代码位置 / 致谢
    render("S10", [
        line("技术栈", 54, 300, color="0x8B949E", bold=False),
        line("Unity 2022.3 · C# · 自研判定/状态机 · Python 素材管线", 58, 390),
        line("战斗与 AI：Assets/Scripts　装配与录制：Assets/Editor　出片与抽帧：Tools/pipeline", 34, 520,
             color="0xC9D1D9", bold=False),
        line("Thanks", 72, 760, color="0x58A6FF"),
    ], "S10.mp4")


if __name__ == "__main__":
    main()
