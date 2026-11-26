# -*- coding: utf-8 -*-
"""接入班素材专项检查：透明率 / 四角 / 残留幕色 / Unity 侧一致性"""
import json, os, hashlib
import numpy as np
from PIL import Image

ROOT = r"E:/Unity/Project/2D ACT Demo"
OB = os.path.join(ROOT, "Enemy/_outbox")
UA = os.path.join(ROOT, "Assets/Art/Enemy")

TARGET = {
    "哥布林": ["Idle", "Walk", "Attack", "Hurt", "Death"],
    "掠夺者": ["Idle", "Walk", "Attack1", "Attack2", "Attack3", "Hurt", "Stagger", "Death", "Backstep", "JumpSlam"],
    "哥布林弓手": ["Idle", "Walk", "Attack", "Hurt", "Death"],
}


def md5(p):
    h = hashlib.md5()
    with open(p, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


rows = []
for role, acts in TARGET.items():
    for act in acts:
        bp = os.path.join(OB, role, act, "build.json")
        sp = os.path.join(OB, role, act, "status.json")
        chroma = "green"
        cols = None
        state = ""
        if os.path.exists(sp):
            try:
                with open(sp, encoding="utf-8") as f:
                    sd = json.load(f)
                state = (sd.get("state") or sd.get("status") or "").strip()
            except Exception:
                pass
        if state in ("failed", "rework", "rejected"):
            rows.append((role, act, "-", "-", "SKIP:%s" % state, "", "", "", ""))
            continue
        if os.path.exists(bp):
            with open(bp, encoding="utf-8") as f:
                d = json.load(f)
            chroma = d.get("chroma") or "green"
            cols = d.get("cols")
        for side in ("R", "L"):
            p = os.path.join(OB, role, act, "sheet_%s.png" % side)
            if not os.path.exists(p):
                rows.append((role, act, side, chroma, "MISSING", "", "", "", ""))
                continue
            im = Image.open(p).convert("RGBA")
            arr = np.array(im)
            A = arr[:, :, 3]
            H, W = A.shape
            opacity = (A >= 16)
            trans = float((A < 16).mean() * 100.0)
            corners = [int(A[0, 0]), int(A[0, W - 1]), int(A[H - 1, 0]), int(A[H - 1, W - 1])]
            R = arr[:, :, 0].astype(np.int16)
            G = arr[:, :, 1].astype(np.int16)
            B = arr[:, :, 2].astype(np.int16)
            if chroma == "green":
                resid = (G > 90) & ((G - np.maximum(R, B)) > 40) & opacity
            else:
                resid = (B > 90) & ((B - np.maximum(R, G)) > 40) & opacity
            nop = max(int(opacity.sum()), 1)
            rp = float(resid.sum()) / nop * 100.0
            up = os.path.join(UA, role, act + ("Right" if side == "R" else "Left") + ".png")
            match = "NOFILE"
            if os.path.exists(up):
                match = "SAME" if md5(up) == md5(p) else "DIFF"
            rows.append((role, act, side, chroma, "%dx%d" % (W, H), "%.2f" % trans,
                         str(corners), "%.3f" % rp, match))

print("%-5s %-8s %-2s %-5s %-11s %7s %-22s %8s %6s" % ("role", "act", "sd", "chroma", "size", "trans%", "corners", "resid%", "unity"))
bad = []
for r in rows:
    print("%-5s %-8s %-2s %-5s %-11s %7s %-22s %8s %6s" % r)
    try:
        trans = float(r[5]); resid = float(r[7])
        if trans < 80 or trans > 92.5 or resid >= 2.0 or r[6] != "[0, 0, 0, 0]" or r[8] != "SAME":
            bad.append(r)
    except Exception:
        if not str(r[4]).startswith("SKIP:"):
            bad.append(r)
print("\nFAIL rows:", len(bad))
for r in bad:
    print("  !", r)
