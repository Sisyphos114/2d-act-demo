# -*- coding: utf-8 -*-
"""出片时长闸门：扫描成片 mp4，任何 >6s 的片子一律报警（默认应为 4s / 最多 5s）。

用法：
    E:/anaconda3/python.exe _dur_check.py                # 扫 _outbox/武士 全部
    E:/anaconda3/python.exe _dur_check.py <目录或mp4...>  # 指定目标

为什么需要：豆包参数面板默认「自动 · 10s」，手工 CDP 驱动出片时
若漏设滑块就会静默出 10s 片子（2026-11-12 Hurt/Death/Tsuki 实测 10.04s），
条数额度照扣但片子白白多出 5s 无效空拍。此脚本用于出片后立即复核。
"""
import sys, os, glob
import cv2

LIMIT = 6.0   # 秒，超过即判定「误用 10s/15s」
ROOT = r"E:/Unity/Project/2D ACT Demo/Enemy/_inbox/_outbox"

def probe(p):
    c = cv2.VideoCapture(p)
    if not c.isOpened():
        return None
    n, fps = c.get(7), c.get(5)
    c.release()
    if not fps:
        return None
    return n / fps

def main():
    targets = sys.argv[1:]
    files = []
    if targets:
        for t in targets:
            files += glob.glob(os.path.join(t, "**", "*.mp4"), recursive=True) if os.path.isdir(t) else [t]
    else:
        files = glob.glob(os.path.join(ROOT, "**", "*.mp4"), recursive=True)
    if not files:
        print("没找到 mp4")
        return 1
    bad = 0
    for f in sorted(files):
        d = probe(f)
        if d is None:
            print(f"  ??  {os.path.basename(f):<28} 解不开")
            continue
        tag = "OK  " if d <= LIMIT else "!! 超时"
        if d > LIMIT:
            bad += 1
        print(f"  {tag} {d:5.2f}s  {os.path.relpath(f, ROOT)}")
    print(f"\n共 {len(files)} 条，超 {LIMIT}s 的 {bad} 条")
    return 1 if bad else 0

if __name__ == "__main__":
    sys.exit(main())
