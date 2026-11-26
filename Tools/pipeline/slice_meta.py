# -*- coding: utf-8 -*-
"""
直接改写 Unity 精灵表 .meta 的 spriteSheet.sprites 块（2022 里
TextureImporter.spritesheet setter 是静默 no-op，ISpriteEditorDataProvider
在 execute_code 的 CodeDom 里解析不到 —— 改 meta 文件最稳）。

用法：
    E:/anaconda3/python.exe Tools/pipeline/slice_meta.py --role 哥布林
    E:/anaconda3/python.exe Tools/pipeline/slice_meta.py --role 哥布林 --actions Idle,Walk
参数读 spec_defaults.json，禁止临场改。
"""
import argparse
import hashlib
import json
import os
import re

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
DEF = json.load(open(os.path.join(ROOT, "Tools", "pipeline", "spec_defaults.json"), encoding="utf-8"))
CW = DEF["sprite"]["cellW"]
CH = DEF["sprite"]["cellH"]
PPU = DEF["sprite"]["ppu"]
FEET = DEF["sprite"]["feetPx"]
PIVOT_Y = FEET / CH
COLS = DEF["extract"]["cols"]
ROWS = 4


def sprite_entry(name, x, y, i):
    sid = hashlib.md5(name.encode("utf-8")).hexdigest()
    return f"""    - serializedVersion: 2
      name: {name}
      rect:
        serializedVersion: 2
        x: {x}
        y: {y}
        width: {CW}
        height: {CH}
      alignment: 9
      pivot: {{x: 0.5, y: {PIVOT_Y}}}
      border: {{x: 0, y: 0, z: 0, w: 0}}
      outline: []
      physicsShape: []
      tessellationDetail: 0
      bones: []
      spriteID: {sid}
      internalID: 0
      vertices: []
      indices: 
      edges: []
      weights: []"""


def patch(meta_path, prefix):
    src = open(meta_path, encoding="utf-8").read()
    # 顶层 maxTextureSize（2 空格缩进那个）
    src = re.sub(r"(?m)^  maxTextureSize: \d+$", "  maxTextureSize: 4096", src)
    src = re.sub(r"(?m)^  filterMode: \d+$", "  filterMode: 0", src)
    src = re.sub(r"(?m)^  spriteMode: \d+$", "  spriteMode: 2", src)
    src = re.sub(r"(?m)^  spritePixelsToUnits: [\d.]+$", f"  spritePixelsToUnits: {PPU}", src)
    src = re.sub(r"(?m)^  alignment: \d+$", "  alignment: 9", src)
    src = re.sub(r"(?m)^  spritePivot: \{[^}]*\}$",
                 f"  spritePivot: {{x: 0.5, y: {PIVOT_Y}}}", src)
    src = re.sub(r"(?m)^  textureType: \d+$", "  textureType: 8", src)

    n = COLS * ROWS
    entries = []
    for idx in range(n):
        r, c = divmod(idx, COLS)
        x = c * CW
        y = ROWS * CH - (r + 1) * CH     # PIL 第 0 行在顶部，Unity rect 原点在左下
        entries.append(sprite_entry(f"{prefix}_{idx:02d}", x, y, idx))
    block = "    sprites:\n" + "\n".join(entries)

    if re.search(r"(?m)^    sprites: \[\]$", src):
        src = re.sub(r"(?m)^    sprites: \[\]$", block, src, count=1)
    else:
        # 已有切片（可能有重复/残留）→ 从 `    sprites:` 行到 `    outline:` 行之间整段重建
        lines = src.split("\n")
        i0 = next(i for i, l in enumerate(lines) if l.rstrip() == "    sprites:")
        i1 = next(i for i, l in enumerate(lines) if i > i0 and re.match(r"^    outline:", l))
        lines = lines[:i0] + block.split("\n") + [""] + lines[i1:]
        src = "\n".join(lines)
    # 名字 → fileID 表清空，让 Unity 重新生成
    src = re.sub(r"(?m)^    nameFileIdTable: \{\}$", "    nameFileIdTable: {}", src)
    open(meta_path, "w", encoding="utf-8", newline="\n").write(src)
    return n


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--role", required=True)
    ap.add_argument("--actions", default="")
    a = ap.parse_args()
    art = os.path.join(ROOT, "Assets", "Art", "Enemy", a.role)
    acts = a.actions.split(",") if a.actions else sorted(
        {f[:-3].rstrip("Left").rstrip("Right") for f in os.listdir(art) if f.endswith(".png")}
    )
    for act in acts:
        for side in ("Right", "Left"):
            p = os.path.join(art, f"{act}{side}.png.meta")
            if not os.path.exists(p):
                print(f"SKIP {act}{side} (无 meta)")
                continue
            n = patch(p, f"Goblin_{act}_{side}")
            print(f"OK {act}{side}.png.meta -> {n} sprites")


if __name__ == "__main__":
    main()
