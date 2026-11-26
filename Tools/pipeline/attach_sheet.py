# -*- coding: utf-8 -*-
"""
把 _outbox 里已出片的 sheet_R.png 接进 Assets/Art/Enemy/<角色>/<动作>/，
并生成/重建 .meta 的 spriteSheet.sprites 切片块（2022 里 TextureImporter.spritesheet
的 setter 是静默 no-op，改 meta 最稳）。

布局以**图像实际像素**为准：cols = w/cellW、rows = h/cellH，空格子自动跳过。
（2026-11-27 实测石像魔 Idle 的 build.json 写 cols=7/rows=1，图像其实是 4x2 共 8 格
  其中 7 格有内容 —— 信 build.json 会切错。）

用法：
  E:/anaconda3/python.exe Tools/pipeline/attach_sheet.py \
      --role 骷髅法师 --src 骷髅法师 --prefix SkeletonMage --actions Hurt,Death
  ... --dry   只打印将要写入的切片，不落盘
"""
import argparse
import hashlib
import json
import os
import re
import uuid

import numpy as np
from PIL import Image

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), "..", ".."))
ART = os.path.join(ROOT, "Assets", "Art", "Enemy")
OUTBOX = os.path.join(ROOT, "Enemy", "_outbox")
DEF = json.load(open(os.path.join(ROOT, "Tools", "pipeline", "spec_defaults.json"), encoding="utf-8"))
CW = DEF["sprite"]["cellW"]
CH = DEF["sprite"]["cellH"]
PPU = DEF["sprite"]["ppu"]

META_TEMPLATE = """fileFormatVersion: 2
guid: {guid}
TextureImporter:
  internalIDToNameTable: []
  externalObjects: {{}}
  serializedVersion: 13
  mipmaps:
    mipMapMode: 0
    enableMipMap: 0
    sRGBTexture: 1
    linearTexture: 0
    fadeOut: 0
    borderMipMap: 0
    mipMapsPreserveCoverage: 0
    alphaTestReferenceValue: 0.5
    mipMapFadeDistanceStart: 1
    mipMapFadeDistanceEnd: 3
  bumpmap:
    convertToNormalMap: 0
    externalNormalMap: 0
    heightScale: 0.25
    normalMapFilter: 0
    flipGreenChannel: 0
  isReadable: 0
  streamingMipmaps: 0
  streamingMipmapsPriority: 0
  vTOnly: 0
  ignoreMipmapLimit: 0
  grayScaleToAlpha: 0
  generateCubemap: 6
  cubemapConvolution: 0
  seamlessCubemap: 0
  textureFormat: 1
  maxTextureSize: 4096
  textureSettings:
    serializedVersion: 2
    filterMode: 0
    aniso: 1
    mipBias: 0
    wrapU: 1
    wrapV: 1
    wrapW: 1
  nPOTScale: 0
  lightmap: 0
  compressionQuality: 50
  spriteMode: 2
  spriteExtrude: 1
  spriteMeshType: 1
  alignment: 0
  spritePivot: {{x: 0.5, y: 0.5}}
  spritePixelsToUnits: {ppu}
  spriteBorder: {{x: 0, y: 0, z: 0, w: 0}}
  spriteGenerateFallbackPhysicsShape: 1
  alphaUsage: 1
  alphaIsTransparency: 1
  spriteTessellationDetail: -1
  textureType: 8
  textureShape: 1
  singleChannelComponent: 0
  flipbookRows: 1
  flipbookColumns: 1
  maxTextureSizeSet: 0
  compressionQualitySet: 0
  textureFormatSet: 0
  ignorePngGamma: 0
  applyGammaDecoding: 0
  swizzle: 50462976
  cookieLightType: 0
  platformSettings:
  - serializedVersion: 3
    buildTarget: DefaultTexturePlatform
    maxTextureSize: 4096
    resizeAlgorithm: 0
    textureFormat: -1
    textureCompression: 0
    compressionQuality: 50
    crunchedCompression: 0
    allowsAlphaSplitting: 0
    overridden: 0
    ignorePlatformSupport: 0
    androidETC2FallbackOverride: 0
    forceMaximumCompressionQuality_BC6H_BC7: 0
  spriteSheet:
    serializedVersion: 2
    sprites:
{sprites}
    outline: []
    physicsShape: []
    bones: []
    spriteID: 
    internalID: 0
    vertices: []
    indices: 
    edges: []
    weights: []
    secondaryTextures: []
    nameFileIdTable:
{nametable}
  mipmapLimitGroupName: 
  pSDRemoveMatte: 0
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""


def sprite_id(name):
    return hashlib.md5(name.encode("utf-8")).hexdigest()


def internal_id(name):
    h = int(hashlib.md5(("iid:" + name).encode("utf-8")).hexdigest()[:8], 16)
    v = h & 0x7FFFFFFF
    return v - 0x100000000 if v & 0x40000000 else v


def sprite_entry(name, x, y):
    return (
        "    - serializedVersion: 2\n"
        "      name: %s\n"
        "      rect:\n"
        "        serializedVersion: 2\n"
        "        x: %d\n"
        "        y: %d\n"
        "        width: %d\n"
        "        height: %d\n"
        "      alignment: 0\n"
        "      pivot: {x: 0.5, y: 0.5}\n"
        "      border: {x: 0, y: 0, z: 0, w: 0}\n"
        "      outline: []\n"
        "      physicsShape: []\n"
        "      tessellationDetail: 0\n"
        "      bones: []\n"
        "      spriteID: %s\n"
        "      internalID: %d\n"
        "      vertices: []\n"
        "      indices: \n"
        "      edges: []\n"
        "      weights: []" % (name, x, y, CW, CH, sprite_id(name), internal_id(name))
    )


def cell_occupied(arr, r, c):
    cell = arr[r * CH:(r + 1) * CH, c * CW:(c + 1) * CW, 3]
    return bool((cell > 16).any())


def write_meta(meta_path, img_path, prefix):
    im = Image.open(img_path)
    w, h = im.size
    if w % CW or h % CH:
        raise SystemExit("尺寸不是 %dx%d 的整数倍: %s -> %s" % (CW, CH, img_path, im.size))
    cols, rows = w // CW, h // CH
    arr = np.array(im.convert("RGBA"))

    entries, table, names = [], [], []
    idx = 0
    for r in range(rows):
        for c in range(cols):
            if not cell_occupied(arr, r, c):
                continue
            idx += 1
            nm = "%s_%02d" % (prefix, idx)
            x = c * CW
            y = h - (r + 1) * CH          # PIL 顶行 → Unity 左下原点
            entries.append(sprite_entry(nm, x, y))
            table.append("      %s: %d" % (nm, internal_id(nm)))
            names.append(nm)

    guid = hashlib.md5(("sheet:" + img_path.replace("\\", "/")).encode("utf-8")).hexdigest()
    body = META_TEMPLATE.format(
        guid=guid,
        ppu=PPU,
        sprites="\n".join(entries),
        nametable="\n".join(table) if table else "    {}",
    )
    if meta_path:
        with open(meta_path, "w", encoding="utf-8", newline="\n") as f:
            f.write(body)
    return cols, rows, names


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--role", required=True, help="Assets/Art/Enemy 下的角色目录名")
    ap.add_argument("--src", default="", help="_outbox 下的目录名，默认同 --role")
    ap.add_argument("--prefix", required=True, help="sprite 名前缀，如 SkeletonMageHurt")
    ap.add_argument("--actions", required=True, help="逗号分隔，如 Hurt,Death")
    ap.add_argument("--dry", action="store_true")
    a = ap.parse_args()

    src_role = a.src or a.role
    for act in [x.strip() for x in a.actions.split(",") if x.strip()]:
        src = os.path.join(OUTBOX, src_role, act, "sheet_R.png")
        if not os.path.exists(src):
            print("MISS %s (无 sheet_R.png)" % src)
            continue
        dst_dir = os.path.join(ART, a.role, act)
        dst = os.path.join(dst_dir, "sheet_R.png")
        if not a.dry:
            os.makedirs(dst_dir, exist_ok=True)
            with open(src, "rb") as fi, open(dst, "wb") as fo:
                fo.write(fi.read())
        cols, rows, names = write_meta(None if a.dry else (dst + ".meta"), src, a.prefix + act)
        print("OK %s/%s  %dx%d grid  -> %d sprites (%s .. %s)"
              % (a.role, act, cols, rows, len(names), names[0], names[-1]))


if __name__ == "__main__":
    main()
