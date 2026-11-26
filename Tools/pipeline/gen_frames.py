# -*- coding: utf-8 -*-
"""82 frames via img2img + OpenPose CN. Every frame from base.png (no drift).
Reads poses from project pipeline folder; writes frames alongside."""
import base64, json, os, sys, time, urllib.request

API = "http://127.0.0.1:7860"
SEED = 20260906
ROOT = r"E:\Unity\Project\2D ACT Demo\Art\_PipelineGen"
POS = os.path.join(ROOT, "poses")
OUT = os.path.join(ROOT, "frames")

BASE_PROMPT = ("(masterpiece, best quality:1.2), <lora:8Bit:0.85>, 1girl, solo, full body, "
               "(side view, profile, facing right:1.3), "
               "game character sprite, pixel art, slender beautiful girl, blonde hair in a loose bun, "
               "short cloak, white blouse, purple dress, black boots, "
               "sharp silhouette, muted low saturation colors, "
               "hard pixel edges, no anti-aliasing, (simple background:1.2), centered, strong contrast")
NEG = ("(front view:1.3), (three-quarter view:1.2), looking at viewer, facing viewer, "
       "close-up, portrait, cropped feet, cropped legs, "
       "skull, skeleton, old man, faceless, hidden face, covering face, "
       "scenery, environment, landscape, architecture, buildings, platforms, castle, "
       "multiple characters, 2girls, no humans, out of frame, "
       "blurry, gradient shading, smooth render, anti-aliasing, photorealistic, "
       "3d render, text, watermark, logo, deformed limbs, extra limbs, floating parts, "
       "colorful bright saturation, glowing, anime shiny skin, messy pixels, "
       "inconsistent face, distorted body, multiple views, split panel")

ANIM_WORDS = {
    "idle": "standing idle, relaxed arms at sides, breathing",
    "walk": "walking cycle, mid-stride, one leg forward",
    "run": "running dash, leaning forward, dynamic run pose",
    "jump": "jumping upward, arms raised, legs tucked",
    "fall": "falling in air, arms spread, legs bent",
    "dash": "super dash streak, extreme forward lean, horizontal motion",
    "light_attack": "unarmed slash attack, combat strike, energy arc",
    "heavy_attack": "overhead heavy strike, big windup, powerful smash",
    "hit": "hurt reaction, knocked back, flinching",
    "knockdown": "falling to ground, collapsing",
    "death": "lying on ground, defeated, motionless",
}

def b64(p):
    with open(p, "rb") as f:
        return base64.b64encode(f.read()).decode()

def get(path):
    with urllib.request.urlopen(API + path, timeout=10) as r:
        return json.loads(r.read())

def post(path, payload, timeout=900):
    req = urllib.request.Request(API + path, data=json.dumps(payload).encode(),
                                 headers={"Content-Type": "application/json"})
    with urllib.request.urlopen(req, timeout=timeout) as r:
        return json.loads(r.read())

def main(only=None):
    for _ in range(360):
        try:
            get("/sdapi/v1/options"); break
        except Exception:
            time.sleep(5)
    base = b64(os.path.join(ROOT, "base.png"))
    with open(os.path.join(POS, "index.json")) as f:
        index = json.load(f)
    for anim, n in index.items():
        if only and anim != only:
            continue
        outdir = os.path.join(OUT, anim)
        os.makedirs(outdir, exist_ok=True)
        for i in range(n):
            dst = os.path.join(outdir, f"{anim}_{i}.png")
            if os.path.exists(dst):
                continue
            payload = {
                "init_images": [base],
                "resize_mode": 0,
                "denoising_strength": 0.8,
                "prompt": BASE_PROMPT + ", " + ANIM_WORDS[anim],
                "negative_prompt": NEG,
                "seed": SEED, "sampler_name": "Euler a", "steps": 25,
                "cfg_scale": 7, "width": 512, "height": 512,
                "batch_size": 1, "n_iter": 1,
                "send_images": True, "save_images": False,
                "alwayson_scripts": {"controlnet": {"args": [
                    {
                        "input_image": b64(os.path.join(POS, anim, f"{anim}_{i}.png")),
                        "module": "none",
                        "model": "control_v11p_sd15_openpose",
                        "weight": 0.9,
                        "resize_mode": "Just Resize",
                        "control_mode": "ControlNet is more important",
                        "guidance_start": 0.0, "guidance_end": 1.0,
                        "pixel_perfect": False,
                    },
                    {
                        "input_image": base,
                        "module": "none",
                        "model": "ip-adapter_sd15",
                        "weight": 0.55,
                        "resize_mode": "Just Resize",
                        "control_mode": "Balanced",
                        "guidance_start": 0.0, "guidance_end": 1.0,
                        "pixel_perfect": False,
                    },
                ]}},
            }
            for attempt in range(3):
                try:
                    resp = post("/sdapi/v1/img2img", payload)
                    with open(dst, "wb") as f:
                        f.write(base64.b64decode(resp["images"][0]))
                    print(f"{anim}_{i} OK", flush=True)
                    break
                except Exception as e:
                    print(f"{anim}_{i} retry{attempt}: {e}", flush=True)
                    time.sleep(10)
    print("ALL FRAMES DONE")

if __name__ == "__main__":
    main(sys.argv[1] if len(sys.argv) > 1 else None)
