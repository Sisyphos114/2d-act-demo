"""合成一段无版权 ambient 铺底 BGM（145s），给发到 B 站的版本用。

为什么自己合成：B 站那版不能放《太空漫步 Space Walk》（HOYO-MiX 版权，会 Content ID
匹配），而素材库里现成的音乐也有授权风险。这里用纯数学合成一段极简 pad：
  · 和弦进行 Am → F → C → G，每 8 秒一换
  · 每个音三个微失谐声部（chorus），慢起慢收，不留硬点
  · 一阶低通 + 多抽头延迟做空间感
  · 整体压到 -22 dBFS，只做背景垫，不抢音效

用法：
  python make_bgm.py --dur 145 --out Demo/bgm/noCopyright_pad.wav
"""
import argparse
import wave

import numpy as np

SR = 44100

CHORDS = [
    ("Am", [220.00, 261.63, 329.63]),
    ("F",  [174.61, 220.00, 261.63]),
    ("C",  [130.81, 164.81, 196.00]),
    ("G",  [196.00, 246.94, 293.66]),
]
BAR = 8.0          # 每个和弦 8 秒
DETUNE = [-0.0035, 0.0, 0.0035]
VOICE_GAIN = [0.5, 1.0, 0.5]


def env(n, sr=SR, attack=1.6, release=2.8):
    """余弦梯形包络：慢进慢出，避免爆音。"""
    t = np.arange(n) / sr
    dur = n / sr
    a = np.clip(t / attack, 0, 1)
    r = np.clip((dur - t) / release, 0, 1)
    # 余弦过渡比线性更柔
    a = 0.5 - 0.5 * np.cos(np.pi * a)
    r = 0.5 - 0.5 * np.cos(np.pi * r)
    return (a * r).astype(np.float32)


def one_pole_lowpass(x, cutoff):
    a = np.exp(-2.0 * np.pi * cutoff / SR)
    y = np.empty_like(x)
    acc = 0.0
    for i in range(len(x)):
        acc = a * acc + (1 - a) * x[i]
        y[i] = acc
    return y


def lowpass_fast(x, cutoff):
    """用 FFT 做一阶低通（比逐样本循环快几百倍，效果对 pad 够用）。"""
    n = len(x)
    spec = np.fft.rfft(x)
    freqs = np.fft.rfftfreq(n, 1.0 / SR)
    spec *= 1.0 / (1.0 + (freqs / cutoff) ** 2) ** 0.5
    return np.fft.irfft(spec, n).astype(np.float32)


def build(dur):
    n = int(SR * dur)
    out = np.zeros(n, dtype=np.float32)
    drums = np.zeros(n, dtype=np.float32)

    bar_len = int(BAR * SR)
    idx = 0
    ci = 0
    while idx < n:
        name, freqs = CHORDS[ci % len(CHORDS)]
        seg_n = min(bar_len, n - idx)
        seg = np.zeros(seg_n, dtype=np.float32)
        e = env(seg_n)
        for f in freqs:
            for dt, g in zip(DETUNE, VOICE_GAIN):
                ff = f * (1.0 + dt)
                ph = np.random.rand() * 2 * np.pi
                wave_ = np.sin(2 * np.pi * ff * np.arange(seg_n) / SR + ph)
                # 加一点二次谐波，避免纯正弦太"电子"
                wave_ += 0.18 * np.sin(2 * np.pi * 2 * ff * np.arange(seg_n) / SR + ph)
                seg += (g * wave_).astype(np.float32)
        out[idx:idx + seg_n] += seg * e * 0.16

        # 低频脉冲：每 2 秒一次，像远处的机械心跳，压在 -30dB 左右
        for k in range(0, seg_n, int(2.0 * SR)):
            L = min(int(0.55 * SR), seg_n - k)
            if L <= 0:
                break
            tt = np.arange(L) / SR
            thump = np.sin(2 * np.pi * 55.0 * tt) * np.exp(-tt * 9.0)
            drums[idx + k: idx + k + L] += (thump * 0.05).astype(np.float32)

        idx += seg_n
        ci += 1

    mix = lowpass_fast(out, 1200.0) * 0.9 + lowpass_fast(drums, 220.0) * 0.7

    # 多抽头延迟当混响：间距取不整除的数，避免金属感
    wet = np.zeros_like(mix)
    for dly, g in ((0.037, 0.30), (0.061, 0.22), (0.113, 0.15), (0.191, 0.09)):
        d = int(dly * SR)
        wet[d:] += mix[:-d] * g
    mix = mix + lowpass_fast(wet, 2400.0) * 0.5

    # 首尾各 2.5s 淡入淡出（对片子：开头不突兀，结尾能直接截断）
    fi = int(2.5 * SR)
    mix[:fi] *= np.linspace(0, 1, fi, dtype=np.float32)
    mix[-fi:] *= np.linspace(1, 0, fi, dtype=np.float32)

    peak = np.max(np.abs(mix)) or 1.0
    mix = mix / peak * 0.079          # ≈ -22 dBFS
    return mix


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--dur", type=float, default=145.0)
    ap.add_argument("--out", required=True)
    a = ap.parse_args()

    mono = build(a.dur)
    # 轻微立体声展宽：右声道延迟 11ms
    d = int(0.011 * SR)
    right = np.concatenate([np.zeros(d, dtype=np.float32), mono[:-d]])
    st = np.stack([mono, right * 0.85 + mono * 0.15], axis=1)
    pcm = np.clip(st, -1, 1)
    pcm16 = (pcm * 32767).astype(np.int16)

    with wave.open(a.out, "wb") as w:
        w.setnchannels(2)
        w.setsampwidth(2)
        w.setframerate(SR)
        w.writeframes(pcm16.tobytes())
    print("written", a.out, f"{a.dur}s", "peak", float(np.max(np.abs(pcm))))


if __name__ == "__main__":
    main()
