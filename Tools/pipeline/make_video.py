"""成片拼装：把 11 段按排片表顺序拼成 145s，烧字幕、配 BGM，出 B 站版与 HR 版。

用法：
    python Tools/pipeline/make_video.py --bgm pad          # B 版（无版权 pad，可公开发）
    python Tools/pipeline/make_video.py --bgm "D:/spacewalk.mp3"   # A 版（Space Walk）

输入：
    Demo/clips/Sxx.mp4 有就用（S00/S03/S10 是生成的）
    否则用 Demo/frames/Sxx/f%04d.jpg 编码（S01/S02/S04/S05/S06/S07/S09）
字幕：Demo/out/subtitles.srt（烧进画面）
输出：Demo/out/2DACT_demo_<tag>.mp4
"""
import argparse
import json
import os
import subprocess

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
CLIPS = os.path.join(ROOT, "Demo", "clips")
FRAMES = os.path.join(ROOT, "Demo", "frames")
OUT = os.path.join(ROOT, "Demo", "out")
BUILD = os.path.join(OUT, "_build")
SRT = os.path.join(OUT, "subtitles.srt")

W, H, FPS = 1920, 1080, 60
SEGS = ["S00", "S01", "S02", "S03", "S04", "S05", "S06", "S07", "S08", "S09", "S10"]
# 每段的目标时长（秒），来自排片表 v2；只用来核对，不强制裁切
DUR = {"S00": 5, "S01": 7, "S02": 18, "S03": 12, "S04": 10, "S05": 20,
       "S06": 12, "S07": 20, "S08": 6, "S09": 30, "S10": 5}
SRC_FPS = {"S09": 30}          # 图卡段是 30fps 渲染的



FONT = "C\\:/Windows/Fonts/msyh.ttc"


def esc_text(t):
    return (t.replace("\\", "\\\\").replace(":", r"\:").replace(",", r"\,")
             .replace("'", r"\'").replace("%", r"\%"))


def srt_entries(path):
    """解析 SRT，返回 [(start, end, text)]。字幕只有单行，够用。"""
    with open(path, encoding="utf-8-sig") as f:
        blocks = f.read().replace("\r", "").split("\n\n")
    out = []
    for b in blocks:
        lines = [l for l in b.split("\n") if l.strip()]
        if len(lines) < 3:
            continue
        def sec(x):
            h, m, rest = x.split(":")
            s, ms = rest.split(",")
            return int(h) * 3600 + int(m) * 60 + int(s) + int(ms) / 1000.0
        a, b2 = lines[1].split(" --> ")
        out.append((sec(a.strip()), sec(b2.strip()), " ".join(lines[2:])))
    return out


def burn_subtitles(src, dst, srt_path, total):
    """这台机器的 ffmpeg 是 2013 年版：drawtext 不支持 enable，libass 又找不到字体配置。
    改成「按字幕时间轴切片 + 每片单独烧一条 + 再拼回去」，全程只用 drawtext 静态文本。"""
    entries = srt_entries(srt_path)
    marks = {0.0, total}
    for a, b, _ in entries:
        marks.add(max(0.0, min(a, total)))
        marks.add(max(0.0, min(b, total)))
    marks = sorted(marks)

    tmp = os.path.join(BUILD, "_subchunks")
    os.makedirs(tmp, exist_ok=True)
    parts = []
    for i in range(len(marks) - 1):
        a, b = marks[i], marks[i + 1]
        if b - a < 0.01:
            continue
        mid = (a + b) / 2.0
        text = None
        for ea, eb, et in entries:
            if ea <= mid < eb:
                text = et
                break
        out = os.path.join(tmp, "c%03d.mp4" % i)
        vf = "scale=%d:%d:flags=lanczos" % (W, H)
        if text:
            vf += (",drawtext=fontfile='%s':text='%s':fontsize=42:fontcolor=white:"
                   "shadowcolor=black@0.9:shadowx=2:shadowy=2:x=(w-text_w)/2:y=h-168"
                   % (FONT, esc_text(text)))
        run(["ffmpeg", "-y", "-v", "error", "-ss", "%.3f" % a, "-t", "%.3f" % (b - a),
             "-i", src, "-vf", vf,
             "-c:v", "libx264", "-preset", "veryfast", "-crf", "16",
             "-pix_fmt", "yuv420p", "-r", str(FPS), out])
        parts.append(out)

    lst = os.path.join(tmp, "list.txt")
    with open(lst, "w", encoding="utf-8") as f:
        for q in parts:
            f.write("file '%s'\n" % q.replace("\\", "/"))
    run(["ffmpeg", "-y", "-v", "error", "-f", "concat", "-safe", "0", "-i", lst,
         "-c", "copy", dst])
    print("[video] 字幕烧好：%d 片" % len(parts))

def run(cmd):
    subprocess.run(cmd, check=True)


def probe(path):
    out = subprocess.run(["ffprobe", "-v", "error", "-select_streams", "v:0",
                          "-show_entries", "stream=nb_frames,r_frame_rate",
                          "-show_entries", "format=duration",
                          "-of", "json", path], capture_output=True, text=True).stdout
    return json.loads(out)


def seg_source(seg):
    mp4 = os.path.join(CLIPS, seg + ".mp4")
    if os.path.exists(mp4):
        return ("clip", mp4)
    d = os.path.join(FRAMES, seg)
    if os.path.isdir(d):
        return ("frames", d)
    return (None, None)


def build_seg(seg, tag):
    kind, src = seg_source(seg)
    if kind is None:
        raise SystemExit("[video] 缺素材：%s" % seg)
    dst = os.path.join(BUILD, seg + ".mp4")
    if kind == "clip":
        run(["ffmpeg", "-y", "-v", "error", "-i", src,
             "-vf", "scale=%d:%d:flags=lanczos,fps=%d" % (W, H, FPS),
             "-c:v", "libx264", "-preset", "medium", "-crf", "16",
             "-pix_fmt", "yuv420p", "-r", str(FPS), dst])
    else:
        infps = SRC_FPS.get(seg, FPS)
        run(["ffmpeg", "-y", "-v", "error", "-framerate", str(infps),
             "-i", os.path.join(src, "f%04d.jpg"),
             "-vf", "scale=%d:%d:flags=lanczos,fps=%d" % (W, H, FPS),
             "-c:v", "libx264", "-preset", "medium", "-crf", "16",
             "-pix_fmt", "yuv420p", "-r", str(FPS), dst])
    info = probe(dst)
    dur = float(info["format"]["duration"])
    print("[video] %s  %.3fs (目标 %ds)  来自 %s" % (seg, dur, DUR[seg], kind))
    return dst, dur


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--bgm", default="pad", help="pad 或音频文件路径")
    ap.add_argument("--tag", default="", help="输出文件名后缀")
    ap.add_argument("--no-subs", action="store_true")
    ap.add_argument("--skip-encode", action="store_true", help="复用 _build/silent.mp4，只重烧字幕与混音")
    args = ap.parse_args()

    os.makedirs(BUILD, exist_ok=True)
    total = 0.0
    parts = []
    silent = os.path.join(BUILD, "silent.mp4")
    if args.skip_encode and os.path.exists(silent):
        total = float(probe(silent)["format"]["duration"])
        print("[video] 复用 silent.mp4，时长 %.3fs" % total)
        parts = [silent]
    for seg in ([] if args.skip_encode else SEGS):
        if seg == "S08" and not os.path.isdir(os.path.join(FRAMES, "S08")) \
                and not os.path.exists(os.path.join(CLIPS, "S08.mp4")):
            print("[video] 跳过缺素材的", seg)
            continue
        p, d = build_seg(seg, args.tag)
        parts.append(p)
        total += d

    print("[video] 合计 %.3fs" % total)

    if not args.skip_encode:
        lst = os.path.join(BUILD, "list.txt")
        with open(lst, "w", encoding="utf-8") as f:
            for p in parts:
                f.write("file '%s'\n" % p.replace("\\", "/"))
        run(["ffmpeg", "-y", "-v", "error", "-f", "concat", "-safe", "0", "-i", lst,
             "-c", "copy", silent])

    # 字幕烧进画面（libass + 微软雅黑）
    with_subs = silent
    if not args.no_subs and os.path.exists(SRT):
        with_subs = os.path.join(BUILD, "subs.mp4")
        burn_subtitles(silent, with_subs, SRT, total)

    # BGM
    if args.bgm == "pad":
        bgm = os.path.join(ROOT, "Demo", "bgm", "noCopyright_pad.wav")
        tag = args.tag or "Bilibili"
    else:
        bgm = args.bgm
        tag = args.tag or "HR"

    final = os.path.join(OUT, "2DACT_demo_%s.mp4" % tag)
    af = ("[1:a]volume=6.0,afade=t=in:st=0:d=1.2,afade=t=out:st=%.2f:d=2.0[a]" % (total - 2.0))
    run(["ffmpeg", "-y", "-v", "error", "-i", with_subs, "-i", bgm,
         "-filter_complex", af, "-map", "0:v", "-map", "[a]",
         "-c:v", "copy", "-c:a", "aac", "-strict", "-2", "-b:a", "192k", "-shortest", final])
    print("[video] 完成 ->", final)


if __name__ == "__main__":
    main()
