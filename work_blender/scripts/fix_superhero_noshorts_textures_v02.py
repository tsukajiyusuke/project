"""Seamless v02 texture fix for Superhero_Male_HeadlessNoShorts (Albedo, Normal, Roughness).

Root causes fixed vs v01:
  1. Albedo color mismatch & waistband stripe: v01 filled shorts with a single dark-reddish median
     [170, 116, 81] modulated by dark-shorts luminance (creating a lighter waistband band and darker
     pelvis vs surrounding tan belly/thighs [171..175, 123..128, 85..88]).
  2. Bright +14 RGB border halo ("step/ledge"): v01 dilated shorts_mask into bare skin while applying
     shade_ratio = 1 + (luma - luma_med) * 0.55, boosting the border ring to [184, 125, 87].
  3. Normal-map cliff ("step/ledge"): v01 crushed anatomical normals inside shorts to flat [128,128,255],
     creating a sharp lighting step against real curved thigh/waist normals [140, 128, 255].
  4. Waist 3D UV seam: torso (Island 0) and pelvis/legs (Islands 2 & 6) meet at a 3D UV seam.

Fix:
  - Solve a single exact 3D-seam-coupled sparse Laplace equation (L u = 0) over the shorts mask
    (dilated +6px to eat dark AA borders cleanly, with zero shade_ratio boost) across all pelvis/torso
    UV islands using exact 3D seam correspondences extracted from the mesh.
  - Dilate solved skin colors into UV padding margins (24px) to eliminate mipmap/bilinear dark bleed.
  - Add subtle bare-skin-matched micro-grain (std ~0.22/255) inside the solved region.
  - Restore real anatomical normals from raw T_Superhero_Male_Normal.png inside shorts and apply ONLY
    mask-normalized Gaussian seam smoothing along the shorts-to-skin boundary (+ high-pass de-spiking
    of any localized stitch lines) with unit-length normal renormalization.
"""
import argparse
import json
import os
import shutil
import numpy as np
from PIL import Image
from scipy import sparse
from scipy.sparse.linalg import spsolve
from scipy.ndimage import binary_dilation, distance_transform_edt, gaussian_filter, uniform_filter


def load_rgb_f32(path: str) -> np.ndarray:
    return np.asarray(Image.open(path).convert("RGB"), dtype=np.float32) / 255.0


def save_rgb_f32(arr: np.ndarray, path: str) -> None:
    os.makedirs(os.path.dirname(path), exist_ok=True)
    u8 = np.clip(np.round(arr * 255.0), 0, 255).astype(np.uint8)
    Image.fromarray(u8, mode="RGB").save(path, format="PNG")


def solve_3d_coupled_laplace(
    img: np.ndarray,
    unknown_mask: np.ndarray,
    known_mask: np.ndarray,
    body_mask: np.ndarray,
    island_map: np.ndarray,
    seam_pairs: np.ndarray,
    seam_weight: float = 2.0,
) -> np.ndarray:
    """Solve exact 3D-seam-coupled harmonic inpainting L u = 0 for all channels of img (H, W, C)."""
    H, W, C = img.shape
    ys, xs = np.where(unknown_mask)
    n_unk = len(ys)
    if n_unk == 0:
        return img.copy()

    idx_map = np.full((H, W), -1, dtype=np.int32)
    idx_map[ys, xs] = np.arange(n_unk, dtype=np.int32)

    rows = []
    cols = []
    vals = []
    diag = np.zeros(n_unk, dtype=np.float64)
    rhs = np.zeros((n_unk, C), dtype=np.float64)

    # 1. Standard 4-neighbor connections strictly within the same UV island (Neumann at UV cuts)
    for dy, dx in ((-1, 0), (1, 0), (0, -1), (0, 1)):
        ny = ys + dy
        nx = xs + dx
        inb = (ny >= 0) & (ny < H) & (nx >= 0) & (nx < W)
        valid_i = np.where(inb)[0]
        y0 = ys[valid_i]
        x0 = xs[valid_i]
        y1 = ny[valid_i]
        x1 = nx[valid_i]
        same_isl = body_mask[y1, x1] & (island_map[y1, x1] == island_map[y0, x0])
        valid_i = valid_i[same_isl]
        y1 = y1[same_isl]
        x1 = x1[same_isl]

        nb_idx = idx_map[y1, x1]
        is_unk_nb = nb_idx >= 0
        is_kno_nb = (~is_unk_nb) & known_mask[y1, x1]

        # Unknown -> Unknown edge
        u_src = valid_i[is_unk_nb]
        u_dst = nb_idx[is_unk_nb]
        diag[u_src] += 1.0
        rows.append(u_src)
        cols.append(u_dst)
        vals.append(np.full(len(u_src), -1.0, dtype=np.float64))

        # Unknown -> Known Dirichlet boundary edge
        k_src = valid_i[is_kno_nb]
        k_y1 = y1[is_kno_nb]
        k_x1 = x1[is_kno_nb]
        diag[k_src] += 1.0
        rhs[k_src] += img[k_y1, k_x1].astype(np.float64)

    # 2. 3D UV-seam coupling edges across island cuts (waist seam + pelvis midline seam)
    if len(seam_pairs) > 0:
        ya, xa, yb, xb = seam_pairs[:, 0], seam_pairs[:, 1], seam_pairs[:, 2], seam_pairs[:, 3]
        ia = idx_map[ya, xa]
        ib = idx_map[yb, xb]

        # Both sides unknown
        both_unk = (ia >= 0) & (ib >= 0) & (ia != ib)
        if np.any(both_unk):
            a_i = ia[both_unk]
            b_i = ib[both_unk]
            np.add.at(diag, a_i, seam_weight)
            np.add.at(diag, b_i, seam_weight)
            rows.extend([a_i, b_i])
            cols.extend([b_i, a_i])
            w_arr = np.full(len(a_i), -seam_weight, dtype=np.float64)
            vals.extend([w_arr, w_arr])

        # Side A unknown, Side B known
        a_unk_b_kno = (ia >= 0) & (ib < 0) & known_mask[yb, xb]
        if np.any(a_unk_b_kno):
            a_i = ia[a_unk_b_kno]
            np.add.at(diag, a_i, seam_weight)
            np.add.at(rhs, a_i, seam_weight * img[yb[a_unk_b_kno], xb[a_unk_b_kno]].astype(np.float64))

        # Side B unknown, Side A known
        b_unk_a_kno = (ib >= 0) & (ia < 0) & known_mask[ya, xa]
        if np.any(b_unk_a_kno):
            b_i = ib[b_unk_a_kno]
            np.add.at(diag, b_i, seam_weight)
            np.add.at(rhs, b_i, seam_weight * img[ya[b_unk_a_kno], xa[b_unk_a_kno]].astype(np.float64))

    # Safeguard: any isolated unknown pixel with zero neighbors gets anchored to global known median
    isolated = diag < 1e-9
    if np.any(isolated):
        med = np.median(img[known_mask], axis=0).astype(np.float64)
        diag[isolated] = 1.0
        rhs[isolated] = med

    # Tiny Tikhonov stabilization (1e-9) in case a tiny disconnected pocket has no known neighbor
    med_global = np.median(img[known_mask], axis=0).astype(np.float64)
    eps = 1e-8
    diag += eps
    rhs += eps * med_global

    rows.append(np.arange(n_unk, dtype=np.int32))
    cols.append(np.arange(n_unk, dtype=np.int32))
    vals.append(diag)

    A = sparse.coo_matrix(
        (np.concatenate(vals), (np.concatenate(rows), np.concatenate(cols))),
        shape=(n_unk, n_unk),
    ).tocsc()

    out = img.copy()
    for c in range(C):
        sol = spsolve(A, rhs[:, c])
        out[ys, xs, c] = np.clip(sol, 0.0, 1.0).astype(np.float32)
    return out


def dilate_into_uv_margin(img: np.ndarray, valid_body_mask: np.ndarray, edit_region_mask: np.ndarray, margin_px: int = 24) -> np.ndarray:
    """Fill UV background padding near edited regions from nearest valid body pixels (prevents mipmap dark seams)."""
    pad_zone = (distance_transform_edt(~edit_region_mask) <= margin_px) & (~valid_body_mask)
    if not np.any(pad_zone):
        return img
    _, (iy, ix) = distance_transform_edt(~valid_body_mask, return_indices=True)
    out = img.copy()
    out[pad_zone] = img[iy[pad_zone], ix[pad_zone]]
    return out


def masked_gaussian_2d(field: np.ndarray, mask: np.ndarray, sigma: float) -> np.ndarray:
    """Normalized Gaussian convolution strictly inside mask so UV background never leaks in."""
    w = mask.astype(np.float32)
    num = gaussian_filter(field * w, sigma=sigma, mode="nearest")
    den = gaussian_filter(w, sigma=sigma, mode="nearest")
    return np.where(den > 1e-5, num / np.maximum(den, 1e-5), field)


def clean_normal_map_preserve_anatomy(
    raw_nrm_path: str,
    out_nrm_path: str,
    body_mask: np.ndarray,
    shorts_core: np.ndarray,
    shorts_raw: np.ndarray,
) -> np.ndarray:
    """Preserve real high-poly anatomy curvature inside shorts; smooth ONLY the shorts border ridge & sharp stitch spikes."""
    raw = load_rgb_f32(raw_nrm_path)
    # Convert [0, 1] -> [-1, 1]
    nx = raw[:, :, 0] * 2.0 - 1.0
    ny = raw[:, :, 1] * 2.0 - 1.0

    # 1. Identify exact skin-to-shorts boundary (ONLY where shorts meets bare skin inside body_mask, NOT UV background)
    bare_skin = body_mask & (~shorts_raw)
    d_to_skin = distance_transform_edt(~bare_skin)
    d_to_shorts = distance_transform_edt(~shorts_raw)
    # Distance to the exact interface curve between shorts and bare skin
    d_interface = np.where(shorts_raw, d_to_skin, d_to_shorts)

    # Smooth Gaussian bell weight centered on interface (sigma = 7.5 px)
    w_seam = np.exp(-0.5 * (d_interface / 7.5) ** 2).astype(np.float32)
    w_seam *= body_mask.astype(np.float32)
    # Zero out far away from interface (> 22 px) so bare skin far from shorts is bit-identical
    w_seam[d_interface > 22.0] = 0.0

    # 2. Compute mask-normalized smooth anatomical normals (sigma = 6.5 px preserves curvature, removes 2..6px seam ridge!)
    nx_smooth = masked_gaussian_2d(nx, body_mask, sigma=6.5)
    ny_smooth = masked_gaussian_2d(ny, body_mask, sigma=6.5)

    # 3. Also detect any localized sharp high-pass normal spike inside shorts_core (e.g., fabric stitch > 7/255),
    #    keeping 100% of smooth anatomical hip/glute/thigh curvature intact!
    hp_mag = np.hypot(nx - nx_smooth, ny - ny_smooth) * 127.5
    # Smoothly damp only spikes > 5.5 units inside shorts_core
    w_spike = np.clip((hp_mag - 5.5) / 6.0, 0.0, 0.85) * shorts_core.astype(np.float32)

    w_blend = np.clip(np.maximum(w_seam * 0.92, w_spike), 0.0, 0.95)
    nx_out = nx * (1.0 - w_blend) + nx_smooth * w_blend
    ny_out = ny * (1.0 - w_blend) + ny_smooth * w_blend

    # Re-normalize tangent-space normal vector so nx^2 + ny^2 + nz^2 == 1
    xy2 = nx_out * nx_out + ny_out * ny_out
    over = xy2 > 0.98
    if np.any(over):
        scale = np.sqrt(0.98 / xy2[over])
        nx_out[over] *= scale
        ny_out[over] *= scale
        xy2[over] = 0.98
    nz_out = np.sqrt(np.maximum(0.02, 1.0 - xy2))

    nrm_out = np.stack([nx_out * 0.5 + 0.5, ny_out * 0.5 + 0.5, nz_out * 0.5 + 0.5], axis=-1).astype(np.float32)
    # Preserve exact original outside the edited zone
    untouched = (~body_mask) | ((w_blend < 1e-4) & (~shorts_core))
    nrm_out[untouched] = raw[untouched]

    # Dilate clean normal pixels into UV background padding around shorts_core
    nrm_out = dilate_into_uv_margin(nrm_out, body_mask, shorts_core, margin_px=20)
    save_rgb_f32(nrm_out, out_nrm_path)
    return nrm_out


def compute_metrics(
    raw_alb: np.ndarray,
    v01_alb: np.ndarray,
    v02_alb: np.ndarray,
    raw_nrm: np.ndarray,
    v01_nrm: np.ndarray,
    v02_nrm: np.ndarray,
    body_mask: np.ndarray,
    shorts_raw: np.ndarray,
    seam_pairs: np.ndarray,
) -> dict:
    d_out = distance_transform_edt(~shorts_raw)
    d_in = distance_transform_edt(shorts_raw)
    sd = np.where(shorts_raw, -d_in, d_out)

    def nrm_step6(nrm):
        n = nrm * 255.0
        dx = np.hypot(n[:, 6:, 0] - n[:, :-6, 0], n[:, 6:, 1] - n[:, :-6, 1])
        dy = np.hypot(n[6:, :, 0] - n[:-6, :, 0], n[6:, :, 1] - n[:-6, :, 1])
        o = np.zeros(n.shape[:2], dtype=np.float32)
        o[:, 3:-3] = np.maximum(o[:, 3:-3], dx)
        o[3:-3, :] = np.maximum(o[3:-3, :], dy)
        return o

    def nrm_hp(nrm):
        n = nrm * 255.0
        b0 = uniform_filter(n[:, :, 0], size=11)
        b1 = uniform_filter(n[:, :, 1], size=11)
        return np.hypot(n[:, :, 0] - b0, n[:, :, 1] - b1)

    st_v01, st_v02 = nrm_step6(v01_nrm), nrm_step6(v02_nrm)
    hp_raw, hp_v01, hp_v02 = nrm_hp(raw_nrm), nrm_hp(v01_nrm), nrm_hp(v02_nrm)

    bands = []
    for d0, d1 in [(-30, -10), (-10, -3), (-3, 0), (0, 6), (6, 12), (12, 24), (24, 40)]:
        m = body_mask & (sd >= d0) & (sd < d1)
        if np.sum(m) < 50:
            continue
        bands.append({
            "dist": [d0, d1],
            "v01_rgb": [round(float(x * 255.0), 1) for x in np.median(v01_alb[m], axis=0)],
            "v02_rgb": [round(float(x * 255.0), 1) for x in np.median(v02_alb[m], axis=0)],
            "v01_nrm_step6_med": round(float(np.median(st_v01[m])), 2),
            "v02_nrm_step6_med": round(float(np.median(st_v02[m])), 2),
            "raw_nrm_hp_p90": round(float(np.percentile(hp_raw[m], 90)), 2),
            "v01_nrm_hp_p90": round(float(np.percentile(hp_v01[m], 90)), 2),
            "v02_nrm_hp_p90": round(float(np.percentile(hp_v02[m], 90)), 2),
        })

    # Border halo metric: compare dist [0, 6] vs adjacent bare skin [12, 24]
    m_border = body_mask & (sd >= 0) & (sd < 6)
    m_inside = body_mask & (sd >= -30) & (sd < -6)
    m_skin = body_mask & (sd >= 12) & (sd < 28)

    def rgb_diff(a, b):
        return round(float(np.linalg.norm((np.median(a, axis=0) - np.median(b, axis=0)) * 255.0)), 2)

    # 3D UV seam continuity across waist & pelvis midline seam pairs
    ya, xa, yb, xb = seam_pairs[:, 0], seam_pairs[:, 1], seam_pairs[:, 2], seam_pairs[:, 3]
    in_pelvis_seam = (sd[ya, xa] < 15.0) | (sd[yb, xb] < 15.0)
    seam_diff_v01 = np.linalg.norm((v01_alb[ya[in_pelvis_seam], xa[in_pelvis_seam]] - v01_alb[yb[in_pelvis_seam], xb[in_pelvis_seam]]) * 255.0, axis=-1)
    seam_diff_v02 = np.linalg.norm((v02_alb[ya[in_pelvis_seam], xa[in_pelvis_seam]] - v02_alb[yb[in_pelvis_seam], xb[in_pelvis_seam]]) * 255.0, axis=-1)

    return {
        "bands": bands,
        "inside_vs_skin_rgb_dist": {
            "v01": rgb_diff(v01_alb[m_inside], v01_alb[m_skin]),
            "v02": rgb_diff(v02_alb[m_inside], v02_alb[m_skin]),
        },
        "border_halo_vs_skin_rgb_dist": {
            "v01": rgb_diff(v01_alb[m_border], v01_alb[m_skin]),
            "v02": rgb_diff(v02_alb[m_border], v02_alb[m_skin]),
        },
        "seam_3d_rgb_diff_med_p95": {
            "v01": [round(float(np.median(seam_diff_v01)), 2), round(float(np.percentile(seam_diff_v01, 95)), 2)],
            "v02": [round(float(np.median(seam_diff_v02)), 2), round(float(np.percentile(seam_diff_v02, 95)), 2)],
        },
    }


def main():
    p = argparse.ArgumentParser()
    p.add_argument("--uv-npz", default="work_blender/superhero_uv_topology.npz")
    p.add_argument("--raw-tex-dir", default="assets_raw/characters_fbx/textures")
    p.add_argument("--ready-tex-dir", default="assets_ready/characters/textures")
    p.add_argument("--unity-tex-dir", default="unity_project/Assets/GameCharacters/SuperheroMale/Textures")
    p.add_argument("--dilate-px", type=float, default=6.0)
    args = p.parse_args()

    topo = np.load(os.path.abspath(args.uv_npz))
    body_mask = topo["body_mask"].astype(bool)
    pelvis_mask = topo["pelvis_mask"].astype(bool)
    island_map = topo["island_map"].astype(np.int16)
    seam_pairs = topo["seam_pairs"].astype(np.int32)

    raw_alb_path = os.path.abspath(os.path.join(args.raw_tex_dir, "T_Superhero_Male_Dark.png"))
    raw_rgh_path = os.path.abspath(os.path.join(args.raw_tex_dir, "T_Superhero_Male_Roughness.png"))
    raw_nrm_ogl_path = os.path.abspath(os.path.join(args.raw_tex_dir, "T_Superhero_Male_Normal.png"))
    raw_nrm_unity_path = os.path.abspath(os.path.join(args.raw_tex_dir, "Normals Unity - Godot", "T_Superhero_Male_Normal.png"))

    v01_alb_path = os.path.abspath(os.path.join(args.unity_tex_dir, "T_Superhero_Male_Dark_NoShorts_v01.png"))
    v01_nrm_path = os.path.abspath(os.path.join(args.unity_tex_dir, "T_Superhero_Male_Normal_NoShorts_v01.png"))

    raw_alb = load_rgb_f32(raw_alb_path)
    raw_rgh = load_rgb_f32(raw_rgh_path)
    v01_alb = load_rgb_f32(v01_alb_path)
    v01_nrm = load_rgb_f32(v01_nrm_path)
    raw_nrm_unity = load_rgb_f32(raw_nrm_unity_path)

    # 1. Build clean shorts mask strictly inside pelvis/thigh UV region
    pelvis_pad = distance_transform_edt(~pelvis_mask) <= 10.0
    r, g, b = raw_alb[:, :, 0], raw_alb[:, :, 1], raw_alb[:, :, 2]
    is_shorts_raw = body_mask & pelvis_pad & ((r - b < 0.115) | (r < 0.40))

    # Dilate by args.dilate_px inside body_mask to cleanly absorb AA grey & waistband AO fringe
    shorts_core = body_mask & (distance_transform_edt(~is_shorts_raw) <= args.dilate_px)
    # Valid known skin: body pixels outside shorts_core that are clean warm skin (no dark grey bleed)
    known_skin = body_mask & (~shorts_core) & ((r - b) > 0.105) & (r > 0.44)

    # 2. Solve exact 3D-seam-coupled Laplace harmonic inpainting for Albedo
    alb_solved = solve_3d_coupled_laplace(
        raw_alb, shorts_core, known_skin, body_mask, island_map, seam_pairs, seam_weight=2.0
    )

    # Add subtle deterministic bare-skin-matched micro-grain inside shorts_core (std = 0.22/255)
    rng = np.random.default_rng(42)
    grain = rng.normal(0.0, 0.22 / 255.0, size=alb_solved.shape).astype(np.float32)
    # Smoothly feather grain inward from boundary (0 at edge -> 1 at >=4px inside)
    d_in_core = distance_transform_edt(shorts_core)
    grain_w = np.clip(d_in_core / 4.0, 0.0, 1.0)[:, :, None]
    alb_solved = np.clip(alb_solved + grain * grain_w, 0.0, 1.0)

    # Dilate solved skin into UV padding margins (24px) to eliminate mipmap dark grey bleed
    alb_v02 = dilate_into_uv_margin(alb_solved, body_mask, shorts_core, margin_px=24)

    # 3. Solve exact 3D-seam-coupled Laplace harmonic inpainting for Roughness
    rgh_solved = solve_3d_coupled_laplace(
        raw_rgh, shorts_core, known_skin, body_mask, island_map, seam_pairs, seam_weight=2.0
    )
    rgh_v02 = dilate_into_uv_margin(rgh_solved, body_mask, shorts_core, margin_px=24)

    # 4. Save v02 outputs to assets_ready/ and unity_project/ (NEVER touch assets_raw/)
    ready_dir = os.path.abspath(args.ready_tex_dir)
    ready_nrm_u_dir = os.path.join(ready_dir, "Normals_Unity")
    unity_dir = os.path.abspath(args.unity_tex_dir)

    out_alb_ready = os.path.join(ready_dir, "T_Superhero_Male_Dark_NoShorts_v02.png")
    out_rgh_ready = os.path.join(ready_dir, "T_Superhero_Male_Roughness_NoShorts_v02.png")
    out_nrm_ogl_ready = os.path.join(ready_dir, "T_Superhero_Male_Normal_NoShorts_v02.png")
    out_nrm_unity_ready = os.path.join(ready_nrm_u_dir, "T_Superhero_Male_Normal_NoShorts_v02.png")

    save_rgb_f32(alb_v02, out_alb_ready)
    save_rgb_f32(rgh_v02, out_rgh_ready)
    clean_normal_map_preserve_anatomy(raw_nrm_ogl_path, out_nrm_ogl_ready, body_mask, shorts_core, is_shorts_raw)
    nrm_unity_v02 = clean_normal_map_preserve_anatomy(
        raw_nrm_unity_path, out_nrm_unity_ready, body_mask, shorts_core, is_shorts_raw
    )

    out_alb_unity = os.path.join(unity_dir, "T_Superhero_Male_Dark_NoShorts_v02.png")
    out_rgh_unity = os.path.join(unity_dir, "T_Superhero_Male_Roughness_NoShorts_v02.png")
    out_nrm_unity = os.path.join(unity_dir, "T_Superhero_Male_Normal_NoShorts_v02.png")
    os.makedirs(unity_dir, exist_ok=True)
    shutil.copy2(out_alb_ready, out_alb_unity)
    shutil.copy2(out_rgh_ready, out_rgh_unity)
    shutil.copy2(out_nrm_unity_ready, out_nrm_unity)

    # 5. Quantitative verification metrics (v01 vs v02)
    metrics = compute_metrics(
        raw_alb, v01_alb, alb_v02, raw_nrm_unity, v01_nrm, nrm_unity_v02, body_mask, is_shorts_raw, seam_pairs
    )
    res = {
        "status": "ok",
        "shorts_raw_pixels": int(np.sum(is_shorts_raw)),
        "shorts_core_pixels": int(np.sum(shorts_core)),
        "outputs_ready": [out_alb_ready, out_rgh_ready, out_nrm_ogl_ready, out_nrm_unity_ready],
        "outputs_unity": [out_alb_unity, out_rgh_unity, out_nrm_unity],
        "metrics": metrics,
    }
    print("RESULT_JSON:" + json.dumps(res, ensure_ascii=False))


if __name__ == "__main__":
    main()
