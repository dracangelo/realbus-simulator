#!/usr/bin/env python3
"""Builds the rain textures in Assets/_Game/Resources/Rain from the packs under
"Assets/unity models/rain".

  RoadPuddleMap.png     single channel, 1024². How deep the water stands at
                        each point of road, 0 dry .. 1 the middle of a puddle,
                        from the asphaltpuddle decal: its opacity outlines the
                        puddles and a distance transform makes them deepest in
                        the middle, so they fill from the centre outward as the
                        rain gets heavier. Sampled by RealBus/Asphalt and, on
                        the CPU, by RoadPuddles for the tyres, so it is imported
                        readable.

  WindscreenDrops.png   RGBA, 1024². Large drops for the windscreen, from
                        WaterDropletsMixedBubbled: RG = drop normal (plain
                        linear RGB), B = drop cover, A = a random number per
                        drop. The shader shows a drop once the glass has had
                        more rain since its last wipe than the drop's number, so
                        drops arrive one by one in a random order.

  WindscreenMist.png    RGBA, 1024². The fine drops between them, from the
                        raindrops pack, same layout. Its own normal map is
                        nearly flat, so the normal is taken from the opacity.

All three tile seamlessly (the sources do). Run from the project root:

    python3 tools/build_rain_textures.py
"""
import os

import numpy as np
from PIL import Image
from scipy import ndimage

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SRC = os.path.join(ROOT, "Assets", "unity models", "rain")
OUT = os.path.join(ROOT, "Assets", "_Game", "Resources", "Rain")

PUDDLE_OPACITY = os.path.join(SRC, "asphaltpuddle", "decals_0006_opacity_1k.jpg")
BUBBLED = os.path.join(SRC, "WaterDropletsMixedBubbled")
BUBBLED_MASK = os.path.join(BUBBLED, "WaterDropletsMixedBubbled001_ALPHAMASKED_2K.png")
BUBBLED_NORMAL = os.path.join(BUBBLED, "WaterDropletsMixedBubbled001_NRM_2K.jpg")
MIST_OPACITY = os.path.join(SRC, "raindrops", "others_0004_opacity_1k.jpg")

SIZE = 1024
SEED = 20261217


def load_gray(path):
    return np.asarray(Image.open(path).convert("L"), dtype=np.float64) / 255.0


def wrap_distance(mask):
    """Distance to the nearest False pixel, on a torus so it tiles."""
    tiled = np.tile(mask, (3, 3))
    distance = ndimage.distance_transform_edt(tiled)
    h, w = mask.shape
    return distance[h:2 * h, w:2 * w]


def resize(array, size, resample=Image.BILINEAR):
    image = Image.fromarray(np.clip(array * 255.0 + 0.5, 0, 255).astype(np.uint8))
    return np.asarray(image.resize((size, size), resample), dtype=np.float64) / 255.0


def wrap_blur(array, sigma):
    return ndimage.gaussian_filter(array, sigma, mode="wrap")


def puddle_map():
    opacity = load_gray(PUDDLE_OPACITY)
    inside = opacity > 0.5
    # Deepest in the middle: about 30 px (≈35 cm at the 12 m tile) to full depth.
    depth = np.clip(wrap_distance(inside) / 30.0, 0.0, 1.0)
    water = 0.45 * opacity + 0.55 * depth
    water = wrap_blur(water, 1.2)
    return resize(np.clip(water, 0.0, 1.0), SIZE)


def drop_ids(mask, rng):
    """A random number per connected drop, spread into the gaps between drops
    so texture filtering at a drop's edge never blends in a neighbour's value."""
    structure = np.ones((3, 3), dtype=bool)
    labels, count = ndimage.label(mask, structure=structure)
    values = np.concatenate([[1.0], rng.uniform(0.0, 1.0, count)])
    _, (iy, ix) = ndimage.distance_transform_edt(labels == 0, return_indices=True)
    return values[labels[iy, ix]], count


def normal_from_height(height, strength):
    gy, gx = np.gradient(wrap_blur(height, 1.0))
    nx, ny = -gx * strength, gy * strength   # +Y up in the texture (OpenGL)
    nz = np.ones_like(nx)
    length = np.sqrt(nx * nx + ny * ny + nz * nz)
    return nx / length, ny / length


def pack_rgba(nx, ny, cover, ids):
    rgba = np.stack([nx * 0.5 + 0.5, ny * 0.5 + 0.5, cover, ids], axis=-1)
    return np.clip(rgba * 255.0 + 0.5, 0, 255).astype(np.uint8)


def windscreen_drops(rng):
    rgba = np.asarray(Image.open(BUBBLED_MASK).convert("RGBA"))
    mask = rgba[..., 3] > 127
    ids, count = drop_ids(mask, rng)
    cover = wrap_blur(rgba[..., 3].astype(np.float64) / 255.0, 0.6)
    normal = np.asarray(Image.open(BUBBLED_NORMAL).convert("RGB"), dtype=np.float64) / 255.0
    nx, ny = normal[..., 0] * 2.0 - 1.0, normal[..., 1] * 2.0 - 1.0
    # Water between the drops is flat glass.
    nx, ny = nx * cover, ny * cover
    packed = pack_rgba(nx, ny, cover, ids)
    image = Image.fromarray(packed, "RGBA")
    # Halve each channel separately: ids must not be averaged across drops.
    rgb = image.convert("RGB").resize((SIZE, SIZE), Image.BOX)
    b = image.getchannel("B").resize((SIZE, SIZE), Image.BOX)
    a = image.getchannel("A").resize((SIZE, SIZE), Image.NEAREST)
    r, g, _ = rgb.split()
    return Image.merge("RGBA", (r, g, b, a)), count


def windscreen_mist(rng):
    opacity = load_gray(MIST_OPACITY)
    cover = np.clip((opacity - 0.06) / 0.4, 0.0, 1.0)
    ids, count = drop_ids(opacity > 0.12, rng)
    nx, ny = normal_from_height(cover, 6.0)
    packed = pack_rgba(nx, ny, cover, ids)
    return Image.fromarray(packed, "RGBA").resize((SIZE, SIZE), Image.NEAREST), count


def main():
    os.makedirs(OUT, exist_ok=True)
    rng = np.random.default_rng(SEED)

    puddles = puddle_map()
    Image.fromarray(np.clip(puddles * 255.0 + 0.5, 0, 255).astype(np.uint8), "L").save(
        os.path.join(OUT, "RoadPuddleMap.png"))
    print(f"RoadPuddleMap: {np.mean(puddles > 0.5) * 100:.0f}% deeper than half, max {puddles.max():.2f}")

    drops, drop_count = windscreen_drops(rng)
    drops.save(os.path.join(OUT, "WindscreenDrops.png"))
    print(f"WindscreenDrops: {drop_count} drops")

    mist, mist_count = windscreen_mist(rng)
    mist.save(os.path.join(OUT, "WindscreenMist.png"))
    print(f"WindscreenMist: {mist_count} drops")


if __name__ == "__main__":
    main()
