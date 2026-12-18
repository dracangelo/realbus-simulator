#!/usr/bin/env python3
"""Builds the road-surface textures in Assets/_Game/Resources/RoadSurfaces.

The road packs under "Assets/unity models/road" ship *strip* textures: a whole
two-lane road with its centre (and sometimes edge) lines painted in. The game
paints its own lane markings per OSM way, so a strip cannot be laid on a road
of a different width or lane count without doubling or misplacing lines.

This script cuts the line-free band of asphalt out of each strip, makes the band
tile seamlessly across the road (a cross-faded wrap, not a mirror, so patches
do not reflect), and writes 4:1 textures at the source's own resolution (the
source width, so a 4K scan stays 4096 pixels across) that the asphalt shader
samples in road space (along / across the ribbon):

  <Name>_Albedo.png   RGB albedo, A = smoothness (1 - roughness, or gloss)
  <Name>_Normal.png   tangent-space normal, plain RGB (imported linear)

Concrete (Concrete020) and dirt (GroundForest003) are already seamless squares
and are kept at their native size. Run from the project root:

    python3 tools/build_road_surface_textures.py
"""
import os
import sys

import numpy as np
from PIL import Image

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = os.path.join(ROOT, "Assets", "unity models", "road")
OUT = os.path.join(ROOT, "Assets", "_Game", "Resources", "RoadSurfaces")

LOW = os.path.join(SRC, "low poly roads")
WORN = os.path.join(SRC, "PBR Texture", "RoadCityWorn001", "CityStreetRoadAsphaltTwoLaneWorn001",
                    "CityStreetRoadAsphaltTwoLaneWorn001", "REGULAR", "3K")
WORN_4K = os.path.join(SRC, "Cinematic roads pack", "Semicircular road", "Textures")
FOREST = os.path.join(SRC, "PBR Texture", "GroundForest003", "GroundForest003", "REGULAR", "1K")

# name: (albedo, normal, roughness-or-gloss, is_gloss, band rows [start, end) in source pixels)
STRIPS = {
    "Asphalt_Fresh": (
        os.path.join(LOW, "New Road single line 1 1k", "TexturesCom_Pavement_RoadNew_White_1K_albedo.tif"),
        os.path.join(LOW, "New Road single line 1 1k", "TexturesCom_Pavement_RoadNew_1K_normal.tif"),
        os.path.join(LOW, "New Road single line 1 1k", "TexturesCom_Pavement_RoadNew_1K_roughness.tif"),
        False, (8, 242)),
    "Asphalt_Old": (
        os.path.join(LOW, "Old road 1 1k", "TexturesCom_Pavement_RoadOld_White_1K_albedo.tif"),
        os.path.join(LOW, "Old road 1 1k", "TexturesCom_Pavement_RoadOld_1K_normal.tif"),
        os.path.join(LOW, "Old road 1 1k", "TexturesCom_Pavement_RoadOld_1K_roughness.tif"),
        False, (8, 234)),
    "Asphalt_Cracked": (
        os.path.join(LOW, "Road Cracked single line 1 1k", "TexturesCom_Pavement_RoadCracked_White_1K_albedo.tif"),
        os.path.join(LOW, "Road Cracked single line 1 1k", "TexturesCom_Pavement_RoadCracked_1K_normal.tif"),
        os.path.join(LOW, "Road Cracked single line 1 1k", "TexturesCom_Pavement_RoadCracked_1K_roughness.tif"),
        False, (8, 248)),
    # The 4K scan of the worn road (colour and normal); the pack ships its gloss
    # map at 3K only, which is resized up to match - smoothness is low-frequency.
    "Asphalt_Worn": (
        os.path.join(WORN_4K, "CityStreetRoadAsphaltTwoLaneWorn001_COL_4K.jpg"),
        os.path.join(WORN_4K, "CityStreetRoadAsphaltTwoLaneWorn001_NRM_4K.jpg"),
        os.path.join(WORN, "CityStreetRoadAsphaltTwoLaneWorn001_GLOSS_3K.jpg"),
        True, (85, 997)),
}

SQUARES = {
    "Concrete": (
        os.path.join(LOW, "Concrete020_2K-PNG", "Concrete020_2K_Color.png"),
        os.path.join(LOW, "Concrete020_2K-PNG", "Concrete020_2K_Normal.png"),
        os.path.join(LOW, "Concrete020_2K-PNG", "Concrete020_2K_Roughness.png"),
        False),
    "Dirt": (
        os.path.join(FOREST, "GroundForest003_COL_VAR1_1K.jpg"),
        os.path.join(FOREST, "GroundForest003_NRM_1K.jpg"),
        os.path.join(FOREST, "GroundForest003_GLOSS_1K.jpg"),
        True),
}

# The forest-floor set is mossy green. An unpaved road in the game's cities is
# murram: compacted red-brown laterite. Keep the texture's own light and shade
# (stones, ruts, clumps) and re-colour it toward murram.
TINTS = {"Dirt": ((0.80, 0.52, 0.36), 0.82)}

FADE_FRACTION = 0.18
MAX_SIZE = 4096  # the largest texture every target GPU (phones included) can sample


def load(path, mode):
    image = Image.open(path)
    if image.mode in ("I;16", "I;16B", "I", "F") and mode == "L":
        data = np.asarray(image, dtype=np.float64)
        data = data / max(1.0, data.max()) * 255.0
        return Image.fromarray(data.astype(np.uint8), "L")
    return image.convert(mode)


def seamless_band(array, start, end):
    """Rows [start, end) made to wrap: the first rows cross-fade into the rows
    that follow the band's end, so the last row continues into the first."""
    height = end - start
    fade = max(4, int(height * FADE_FRACTION))
    core = array[start:end - fade].astype(np.float64)
    tail = array[end - fade:end].astype(np.float64)
    out = core.copy()
    weights = (np.arange(fade, dtype=np.float64) / fade).reshape((-1,) + (1,) * (core.ndim - 1))
    # Row i of the output blends the tail (which continues past the core's end)
    # into the core's own first rows, so wrap row core[-1] -> out[0] is continuous.
    out[:fade] = tail * (1.0 - weights) + core[:fade] * weights
    return out


def strip(name, albedo, normal, rough, is_gloss, band):
    start, end = band
    a = np.asarray(load(albedo, "RGB"))
    n = np.asarray(load(normal, "RGB").resize((a.shape[1], a.shape[0]), Image.BICUBIC))
    r = np.asarray(load(rough, "L").resize((a.shape[1], a.shape[0]), Image.BICUBIC))
    smooth = r if is_gloss else 255 - r
    rgba = np.dstack([a, smooth])
    # Native resolution: as wide as the source scan, a quarter of that across.
    width = min(MAX_SIZE, a.shape[1])
    size = (width, width // 4)
    write(name, seamless_band(rgba, start, end), seamless_band(n, start, end), size)
    print(f"{name}: band {start}-{end} of {a.shape[0]} rows -> {size[0]}x{size[1]}")


def square(name, albedo, normal, rough, is_gloss):
    a = np.asarray(load(albedo, "RGB"))
    n = np.asarray(load(normal, "RGB").resize((a.shape[1], a.shape[0]), Image.BICUBIC))
    r = np.asarray(load(rough, "L").resize((a.shape[1], a.shape[0]), Image.BICUBIC))
    smooth = r if is_gloss else 255 - r
    a = a.astype(np.float64)
    if name in TINTS:
        (tr, tg, tb), amount = TINTS[name]
        luminance = a @ np.array([0.299, 0.587, 0.114])
        lift = 1.35 * luminance[..., None] * np.array([tr, tg, tb])
        a = a * (1.0 - amount) + lift * amount
    side = min(MAX_SIZE, a.shape[1], a.shape[0])
    write(name, np.dstack([a, smooth]), n.astype(np.float64), (side, side))
    print(f"{name}: {a.shape[1]}x{a.shape[0]} -> {side}")


def write(name, rgba, normal, size):
    # Colour and smoothness are resized as separate images: PIL resamples RGBA
    # with premultiplied alpha, which turns colour to noise wherever the
    # smoothness (stored in alpha) is near zero, as it is on matte concrete.
    rgba = np.clip(rgba, 0, 255).astype(np.uint8)
    colour = Image.fromarray(np.ascontiguousarray(rgba[..., :3]), "RGB").resize(size, Image.LANCZOS)
    smooth = Image.fromarray(np.ascontiguousarray(rgba[..., 3]), "L").resize(size, Image.LANCZOS)
    albedo = Image.merge("RGBA", (*colour.split(), smooth))
    normal = Image.fromarray(np.clip(normal, 0, 255).astype(np.uint8), "RGB").resize(size, Image.LANCZOS)
    albedo.save(os.path.join(OUT, f"{name}_Albedo.png"), optimize=True)
    normal.save(os.path.join(OUT, f"{name}_Normal.png"), optimize=True)


def main():
    os.makedirs(OUT, exist_ok=True)
    missing = [p for spec in list(STRIPS.values()) + list(SQUARES.values()) for p in spec[:3] if not os.path.exists(p)]
    if missing:
        sys.exit("Missing source textures:\n  " + "\n  ".join(missing))
    for name, spec in STRIPS.items():
        strip(name, *spec)
    for name, spec in SQUARES.items():
        square(name, *spec)


if __name__ == "__main__":
    main()
