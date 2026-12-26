"""Generate baked 2048x2048 texture for ModernBedroom added Right Wall, Front Wall, Baseboard & 3D Door.

Directly extracts the real white plaster wall texture from ModernBedroom_Baked.png (left white wall
patches uv=[0.848..0.884, 0.418..0.485] & [0.848..0.884, 0.642..0.710]) so the new Right Wall and
Front Wall share the exact white plaster look & grain of the left wall and white ceiling, plus
natural baked corner/ceiling/floor AO and a realistic modern bedroom door on the right side of the
front wall.
"""
import json
import os
import shutil
import numpy as np
from PIL import Image
from scipy.ndimage import gaussian_filter


def tile_mirrored(patch: np.ndarray, out_h: int, out_w: int) -> np.ndarray:
    """Seamlessly tile a texture patch using mirror-reflection (zero seam edges)."""
    # Build 2x2 mirrored tile block
    p = patch
    top = np.concatenate([p, p[:, ::-1, :]], axis=1)
    blk = np.concatenate([top, top[::-1, :, :]], axis=0)
    bh, bw, _ = blk.shape
    reps_y = (out_h + bh - 1) // bh
    reps_x = (out_w + bw - 1) // bw
    tiled = np.tile(blk, (reps_y, reps_x, 1))
    return tiled[:out_h, :out_w, :].copy()


def smoothstep(edge0: float, edge1: float, x: np.ndarray) -> np.ndarray:
    t = np.clip((x - edge0) / max(1e-6, edge1 - edge0), 0.0, 1.0)
    return t * t * (3.0 - 2.0 * t)


def main():
    src_baked = os.path.abspath("unity_project/Assets/GameMaps/ModernBedroom/Textures/ModernBedroom_Baked.png")
    out_unity = os.path.abspath("unity_project/Assets/GameMaps/ModernBedroom/Textures/ModernBedroom_AddedWalls_v02.png")
    out_ready = os.path.abspath("assets_ready/maps/ModernBedroom_AddedWalls_v02.png")
    os.makedirs(os.path.dirname(out_unity), exist_ok=True)
    os.makedirs(os.path.dirname(out_ready), exist_ok=True)

    baked = np.asarray(Image.open(src_baked).convert("RGB"), dtype=np.float32) / 255.0
    BH, BW, _ = baked.shape

    # Extract clean left-wall white plaster patch (PIL y = (1 - v) * (H - 1))
    # left_white_wall_1: u in [0.850, 0.882], v in [0.422, 0.482]
    def crop_uv(u0, u1, v0, v1):
        y0 = int(round((1.0 - v1) * (BH - 1)))
        y1 = int(round((1.0 - v0) * (BH - 1)))
        x0 = int(round(u0 * (BW - 1)))
        x1 = int(round(u1 * (BW - 1)))
        return baked[y0:y1, x0:x1, :].copy()

    w1 = crop_uv(0.850, 0.882, 0.422, 0.482)
    w2 = crop_uv(0.850, 0.882, 0.646, 0.706)
    # Extract pure high-pass plaster micro-grain + subtle Cycles shading variation from left white wall
    # Remove low-frequency ramp from w1 so tiling has zero checkerboard banding!
    w1_low = np.stack([gaussian_filter(w1[:, :, c], sigma=18.0) for c in range(3)], axis=-1)
    w1_med = np.median(w1.reshape(-1, 3), axis=0)
    plaster_tile = np.clip(w1_med[None, None, :] + (w1 - w1_low) * 0.85, 0.0, 1.0)
    # Also compute exact median plaster base color from left wall (cool-white ~ [192, 206, 222]/255)
    left_wall_rgb = 0.5 * (np.median(w1.reshape(-1, 3), axis=0) + np.median(w2.reshape(-1, 3), axis=0))

    # Build 2048x2048 atlas (PIL top-down; UV v=1 at row 0, v=0 at row 2047)
    H, W = 2048, 2048
    atlas = np.zeros((H, W, 3), dtype=np.float32)
    # Fill default background with clean wall white so mipmaps never bleed black
    atlas[:, :, :] = left_wall_rgb[None, None, :] * 0.86

    def uv_to_px_rect(u0, u1, v0, v1):
        x0 = int(round(u0 * W))
        x1 = int(round(u1 * W))
        y0 = int(round((1.0 - v1) * H))
        y1 = int(round((1.0 - v0) * H))
        return x0, x1, y0, y1

    # =========================================================================
    # REGION 1: FRONT WALL (u in [0.02, 0.54], v in [0.52, 0.98])
    #   u=0.02 -> x_b=+3.105 (Left window wall side, bright daylight)
    #   u=0.54 -> x_b=-2.591 (Right corner, slightly softer bounce)
    #   v=0.52 -> z_b=0.000 (Floor), v=0.98 -> z_b=4.296 (Ceiling)
    # =========================================================================
    x0, x1, y0, y1 = uv_to_px_rect(0.01, 0.55, 0.51, 0.99)  # include 1% bleed margin
    rh, rw = y1 - y0, x1 - x0
    fw_tex = tile_mirrored(plaster_tile, rh, rw)
    # Normalize tile median to 1.0 so we apply exact room-matched baked lighting smoothly
    fw_grain = fw_tex / np.maximum(w1_med[None, None, :], 1e-4)

    # Normalized local coords matching exact FBX wall UV mapping:
    #   Front wall u in [0.02, 0.54] -> lx in [0, 1] (x_b: +3.105 -> -2.586, span 5.691m)
    #   Front wall v in [0.52, 0.98] -> lz in [0, 1] (z_b: 0.000 -> 4.296, span 4.296m)
    u_px = (np.arange(x0, x1, dtype=np.float32) + 0.5) / float(W)
    v_px = 1.0 - (np.arange(y0, y1, dtype=np.float32) + 0.5) / float(H)
    gx = ((u_px - 0.02) / 0.52)[None, :]
    gz = ((v_px - 0.52) / 0.46)[:, None]

    # Baked daylight gradient matching left white wall [192,206,222] -> right corner [164,175,196]
    # and matching flat ceiling [124,134,162] at top edge!
    c_left = np.array([196.0, 209.0, 224.0], dtype=np.float32) / 255.0
    c_right = np.array([164.0, 175.0, 195.0], dtype=np.float32) / 255.0
    c_ceil = np.array([124.0, 134.0, 160.0], dtype=np.float32) / 255.0

    horiz = smoothstep(0.0, 1.0, gx)[:, :, None]
    wall_col = c_left[None, None, :] * (1.0 - horiz) + c_right[None, None, :] * horiz
    # Soft ceiling-junction AO & indirect shadow near top (z > 3.2m -> gz > 0.74)
    ceil_blend = smoothstep(0.68, 1.0, gz)[:, :, None] * 0.68
    wall_col = wall_col * (1.0 - ceil_blend) + c_ceil[None, None, :] * ceil_blend
    # Subtle concave corner AO at left (lx~0), right (lx~1), floor (lz~0), ceiling (lz~1)
    ao = (
        (0.84 + 0.16 * smoothstep(0.0, 0.07, gz))        # floor contact AO
        * (0.87 + 0.13 * smoothstep(0.0, 0.06, 1.0 - gz)) # ceiling crease AO
        * (0.90 + 0.10 * smoothstep(0.0, 0.05, gx))       # left wall corner AO
        * (0.88 + 0.12 * smoothstep(0.0, 0.06, 1.0 - gx)) # right wall corner AO
    )

    # Baked soft contact shadow around the 3D door casing on Front Wall!
    # Front wall spans x_b in [+3.105 .. -2.586] (width 5.691m), z_b in [0 .. 4.296m]
    # Door outer casing: x_b in [-1.970 .. -0.930], z_b in [0 .. 2.170]
    d_x0, d_x1 = (3.105 - (-0.930)) / 5.691, (3.105 - (-1.970)) / 5.691
    d_z1 = 2.170 / 4.296
    dx_door = np.maximum(0.0, np.maximum(d_x0 - gx, gx - d_x1))
    dz_door = np.maximum(0.0, gz - d_z1)
    dist_door = np.hypot(dx_door * 5.691, dz_door * 4.296)  # meters from casing edge
    door_ao = 0.84 + 0.16 * smoothstep(0.0, 0.12, dist_door)
    ao *= door_ao

    atlas[y0:y1, x0:x1, :] = np.clip(wall_col * fw_grain * ao[:, :, None], 0.0, 1.0)

    # =========================================================================
    # REGION 2: RIGHT WALL (u in [0.02, 0.48], v in [0.02, 0.48])
    #   u=0.02 -> y_b=-3.726 (Front corner, meets Front Wall right edge!)
    #   u=0.48 -> y_b=+1.035 (Back headboard corner, subtle warm LED bounce)
    #   v=0.02 -> z_b=0.000 (Floor), v=0.48 -> z_b=4.296 (Ceiling)
    # =========================================================================
    x0, x1, y0, y1 = uv_to_px_rect(0.01, 0.49, 0.01, 0.49)
    rh, rw = y1 - y0, x1 - x0
    rw_tex = tile_mirrored(plaster_tile, rh, rw)
    rw_grain = rw_tex / np.maximum(w1_med[None, None, :], 1e-4)

    gx = np.linspace(-0.02, 1.02, rw, dtype=np.float32)[None, :]
    gz = np.linspace(1.02, -0.02, rh, dtype=np.float32)[:, None]

    # Exact match to c_right at front corner (gx=0), gently warmer/softer near headboard LED (gx=1)
    c_rw_front = c_right
    c_rw_back = np.array([156.0, 162.0, 176.0], dtype=np.float32) / 255.0
    hb = smoothstep(0.0, 1.0, gx)[:, :, None]
    rw_col = c_rw_front[None, None, :] * (1.0 - hb) + c_rw_back[None, None, :] * hb
    # Subtle warm glow on lower-mid wall near the headboard indirect light (gx > 0.75, gz in [0.2, 0.65])
    warm_glow = np.exp(-((gx - 0.96) / 0.22) ** 2 - ((gz - 0.42) / 0.28) ** 2)[:, :, None]
    rw_col = rw_col + warm_glow * np.array([0.055, 0.042, 0.020], dtype=np.float32)[None, None, :]

    ceil_blend_r = smoothstep(0.68, 1.0, gz)[:, :, None] * 0.68
    rw_col = rw_col * (1.0 - ceil_blend_r) + c_ceil[None, None, :] * ceil_blend_r
    ao_r = (
        (0.84 + 0.16 * smoothstep(0.0, 0.07, gz))
        * (0.87 + 0.13 * smoothstep(0.0, 0.06, 1.0 - gz))
        * (0.88 + 0.12 * smoothstep(0.0, 0.06, gx))       # front-right corner AO (matches Front Wall!)
        * (0.85 + 0.15 * smoothstep(0.0, 0.07, 1.0 - gx)) # back headboard wall corner AO
    )
    atlas[y0:y1, x0:x1, :] = np.clip(rw_col * rw_grain * ao_r[:, :, None], 0.0, 1.0)

    # =========================================================================
    # REGION 3: MODERN BEDROOM DOOR LEAF (u in [0.58, 0.78], v in [0.04, 0.50])
    #   Sleek modern warm walnut/ash-brown architectural flush door with vertical woodgrain,
    #   3 subtle recessed minimalist horizontal inlay lines, and soft perimeter shadow!
    # =========================================================================
    x0, x1, y0, y1 = uv_to_px_rect(0.57, 0.79, 0.03, 0.51)
    rh, rw = y1 - y0, x1 - x0
    du = np.linspace(0.0, 1.0, rw, dtype=np.float32)[None, :]
    dv = np.linspace(1.0, 0.0, rh, dtype=np.float32)[:, None]

    # Procedural fine vertical woodgrain (deterministic seed)
    rng = np.random.default_rng(101)
    noise_x = rng.normal(0.0, 1.0, size=(1, rw)).astype(np.float32)
    noise_xy = rng.normal(0.0, 1.0, size=(rh, rw)).astype(np.float32)
    grain_v = gaussian_filter(noise_x, sigma=(0.0, 2.2)) * 0.65 + gaussian_filter(noise_xy, sigma=(28.0, 1.4)) * 0.45
    grain_v = np.clip(grain_v * 0.035, -0.06, 0.06)

    # Modern muted warm oak-walnut door color harmonizing with ModernBedroom floor & white walls
    door_base = np.array([122.0, 102.0, 90.0], dtype=np.float32) / 255.0
    # Subtle top-to-bottom skylight falloff + recessed perimeter reveal shadow inside jamb
    door_lit = 0.88 + 0.18 * dv - 0.05 * du
    door_edge_ao = (
        (0.68 + 0.32 * smoothstep(0.0, 0.045, du))
        * (0.68 + 0.32 * smoothstep(0.0, 0.045, 1.0 - du))
        * (0.62 + 0.38 * smoothstep(0.0, 0.035, dv))
        * (0.72 + 0.28 * smoothstep(0.0, 0.045, 1.0 - dv))
    )
    door_col = door_base[None, None, :] * (door_lit * door_edge_ao + grain_v)[:, :, None]

    # Add 4 sleek minimalist horizontal architectural reveal grooves + vertical stile accent
    for gv in (0.22, 0.42, 0.62, 0.82):
        groove = np.exp(-((dv - gv) / 0.0032) ** 2)
        hi = np.exp(-((dv - (gv - 0.0045)) / 0.0030) ** 2)
        door_col = door_col * (1.0 - 0.38 * groove[:, :, None]) + hi[:, :, None] * 0.025
    # Subtle vertical recessed panel border inset (modern flush-panel look)
    in_inset = (du > 0.11) & (du < 0.89) & (dv > 0.08) & (dv < 0.92)
    inset_line = (
        np.exp(-((du - 0.11) / 0.004) ** 2) * ((dv > 0.08) & (dv < 0.92))
        + np.exp(-((du - 0.89) / 0.004) ** 2) * ((dv > 0.08) & (dv < 0.92))
    )
    door_col = door_col * (1.0 - 0.16 * inset_line[:, :, None])
    # Subtle shadow cast around the lever handle location (du ~ 0.10, dv ~ 0.476)
    h_shadow = np.exp(-((du - 0.12) / 0.065) ** 2 - ((dv - 0.465) / 0.035) ** 2)
    door_col *= (1.0 - 0.18 * h_shadow[:, :, None])

    atlas[y0:y1, x0:x1, :] = np.clip(door_col, 0.0, 1.0)

    # =========================================================================
    # REGION 4A: DOOR FRAME / CASING (u in [0.80, 0.98], v in [0.03, 0.49])
    #   Split cleanly into TWO uniform architectural tones (zero curved-tube or corner step mismatch!):
    #     - Left half  u in [0.80, 0.89]: Front casing face (+Y), crisp flat dark-walnut trim
    #     - Right half u in [0.89, 0.98]: Inner jamb reveal & outer side returns (+X/-X/-Z/+Z), darker depth shade
    # =========================================================================
    x0, x1, y0, y1 = uv_to_px_rect(0.80, 0.89, 0.03, 0.49)
    frame_front = np.array([76.0, 64.0, 58.0], dtype=np.float32) / 255.0
    atlas[y0:y1, x0:x1, :] = frame_front[None, None, :]

    x0, x1, y0, y1 = uv_to_px_rect(0.89, 0.98, 0.03, 0.49)
    frame_side = np.array([54.0, 45.0, 41.0], dtype=np.float32) / 255.0
    atlas[y0:y1, x0:x1, :] = frame_side[None, None, :]

    # =========================================================================
    # REGION 4B: BASEBOARD / SKIRTING (u in [0.58, 0.78], v in [0.54, 0.72])
    #   Sleek matte off-white/slate baseboard matching lower wall trim
    # =========================================================================
    x0, x1, y0, y1 = uv_to_px_rect(0.57, 0.79, 0.53, 0.73)
    rh, rw = y1 - y0, x1 - x0
    bv = np.linspace(1.0, 0.0, rh, dtype=np.float32)[:, None]
    base_col = np.array([138.0, 146.0, 160.0], dtype=np.float32) / 255.0
    # Subtle top bevel highlight + bottom floor shadow
    base_shade = 0.78 + 0.24 * smoothstep(0.0, 0.85, bv) + 0.08 * np.exp(-((bv - 0.92) / 0.06) ** 2)
    atlas[y0:y1, x0:x1, :] = np.clip(base_col[None, None, :] * base_shade[:, :, None], 0.0, 1.0)

    # =========================================================================
    # REGION 5: BRUSHED SATIN NICKEL / CHROME HARDWARE (u in [0.80, 0.98], v in [0.53, 0.97])
    #   Lever handle, rose escutcheon, keyhole, and hinges
    # =========================================================================
    x0, x1, y0, y1 = uv_to_px_rect(0.79, 0.99, 0.52, 0.98)
    rh, rw = y1 - y0, x1 - x0
    mv = np.linspace(1.0, 0.0, rh, dtype=np.float32)[:, None]
    mu = np.linspace(0.0, 1.0, rw, dtype=np.float32)[None, :]
    metal_base = np.array([204.0, 210.0, 220.0], dtype=np.float32) / 255.0
    # Satin cylindrical specular band across vertical coordinate
    spec = 0.72 + 0.34 * np.exp(-((mv - 0.68) / 0.22) ** 2) - 0.14 * (1.0 - mv)
    brushed = rng.normal(0.0, 0.012, size=(rh, 1)).astype(np.float32)
    atlas[y0:y1, x0:x1, :] = np.clip(metal_base[None, None, :] * (spec + brushed)[:, :, None], 0.0, 1.0)

    # Save PNG cleanly
    u8 = np.clip(np.round(atlas * 255.0), 0, 255).astype(np.uint8)
    Image.fromarray(u8, mode="RGB").save(out_unity, format="PNG")
    shutil.copy2(out_unity, out_ready)

    res = {
        "status": "ok",
        "out_unity": out_unity,
        "out_ready": out_ready,
        "bytes": os.path.getsize(out_unity),
        "left_wall_ref_rgb": [round(float(x * 255.0), 1) for x in left_wall_rgb],
        "front_wall_med_rgb": [round(float(x * 255.0), 1) for x in np.median(atlas[40:980, 40:1100].reshape(-1, 3), axis=0)],
        "right_wall_med_rgb": [round(float(x * 255.0), 1) for x in np.median(atlas[1060:2000, 40:980].reshape(-1, 3), axis=0)],
    }
    print("RESULT_JSON:" + json.dumps(res, ensure_ascii=False))


if __name__ == "__main__":
    main()
