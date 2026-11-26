# -*- coding: utf-8 -*-
"""rembg -> crop -> 128px align -> Unity Assets. Reads/writes inside project only."""
import os, sys, shutil
from io import BytesIO
from PIL import Image
from rembg import remove, new_session

ROOT = r"E:\Unity\Project\2D ACT Demo\Art\_PipelineGen"
FRAMES = os.path.join(ROOT, "frames")
FINAL = os.path.join(ROOT, "final")
UNITY = r"E:\Unity\Project\2D ACT Demo\Assets\Art\Player"

TARGET = 128
BASELINE = 112

os.environ["U2NET_HOME"] = os.path.join(ROOT, "u2net_models")
session = new_session("u2net")

def process(src_path, dst_path):
    with open(src_path, "rb") as f:
        raw = f.read()
    cut = remove(raw, session=session)
    img = Image.open(BytesIO(cut)).convert("RGBA")
    bbox = img.getbbox()
    if not bbox:
        return False
    img = img.crop(bbox)
    w, h = img.size
    scale = (TARGET - 16) / h
    img = img.resize((max(1, round(w * scale)), TARGET - 16), Image.BOX)
    w2, _ = img.size
    canvas = Image.new("RGBA", (TARGET, TARGET), (0, 0, 0, 0))
    canvas.paste(img, ((TARGET - w2) // 2, BASELINE - (TARGET - 16)), img)
    px = canvas.load()
    for yy in range(TARGET):
        for xx in range(TARGET):
            r, g, b, a = px[xx, yy]
            px[xx, yy] = (r, g, b, 255 if a >= 128 else 0)
    canvas.save(dst_path)
    return True

def main(only=None):
    total, done = 0, 0
    for anim in sorted(os.listdir(FRAMES)):
        if only and anim != only:
            continue
        adir = os.path.join(FRAMES, anim)
        if not os.path.isdir(adir):
            continue
        udir = os.path.join(UNITY, anim)
        os.makedirs(udir, exist_ok=True)
        for name in sorted(os.listdir(adir)):
            if not name.endswith(".png"):
                continue
            total += 1
            dst = os.path.join(FINAL, anim, name)
            os.makedirs(os.path.dirname(dst), exist_ok=True)
            try:
                if process(os.path.join(adir, name), dst):
                    shutil.copy2(dst, os.path.join(udir, name))
                    done += 1
                else:
                    print(f"EMPTY {anim}/{name}", flush=True)
            except Exception as e:
                print(f"ERR {anim}/{name}: {e}", flush=True)
    print(f"POSTPROCESS DONE {done}/{total}")

if __name__ == "__main__":
    main(sys.argv[1] if len(sys.argv) > 1 else None)
