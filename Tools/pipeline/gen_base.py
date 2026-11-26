# -*- coding: utf-8 -*-
"""Generate base character (fixed seed). Output -> Unity project pipeline folder."""
import base64, json, time, urllib.request, os

API = "http://127.0.0.1:7860"
SEED = 20260906
ROOT = r"E:\Unity\Project\2D ACT Demo\Art\_PipelineGen"

PROMPT = ("(masterpiece, best quality:1.2), <lora:8Bit:0.85>, 1girl, solo, full body, standing, side view, "
          "game character sprite, pixel art, slender beautiful girl, blonde hair in a loose bun, short cloak, "
          "beautiful detailed eyes, cute face, sharp silhouette, muted low saturation colors, "
          "hard pixel edges, no anti-aliasing, (simple background:1.3), centered, strong contrast")
NEG = ("close-up, portrait, cropped feet, cropped legs, "
       "skull, skeleton, old man, faceless, hidden face, covering face, "
       "scenery, environment, landscape, architecture, buildings, platforms, castle, "
       "multiple characters, 2girls, no humans, out of frame, "
       "blurry, gradient shading, smooth render, anti-aliasing, photorealistic, "
       "3d render, text, watermark, logo, deformed limbs, extra limbs, floating parts, "
       "colorful bright saturation, glowing, anime shiny skin, messy pixels, "
       "inconsistent face, distorted body, multiple views, split panel")

def get(path):
    with urllib.request.urlopen(API + path, timeout=10) as r:
        return json.loads(r.read())

def post(path, payload, timeout=600):
    req = urllib.request.Request(API + path, data=json.dumps(payload).encode(),
                                 headers={"Content-Type": "application/json"})
    with urllib.request.urlopen(req, timeout=timeout) as r:
        return json.loads(r.read())

for _ in range(360):
    try:
        get("/sdapi/v1/options"); break
    except Exception:
        time.sleep(5)

import sys
seed = int(sys.argv[1]) if len(sys.argv) > 1 else SEED
H = int(sys.argv[2]) if len(sys.argv) > 2 else 512
payload = {
    "prompt": PROMPT, "negative_prompt": NEG,
    "seed": seed, "sampler_name": "Euler a", "steps": 25,
    "cfg_scale": 7, "width": 512, "height": H,
    "batch_size": 1, "n_iter": 1, "send_images": True, "save_images": False,
}
resp = post("/sdapi/v1/txt2img", payload)
os.makedirs(ROOT, exist_ok=True)
with open(os.path.join(ROOT, f"base_{seed}_{H}.png"), "wb") as f:
    f.write(base64.b64decode(resp["images"][0]))
print(f"BASE OK seed={seed} h={H}")
