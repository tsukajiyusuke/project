import bpy
import json
import math
import os
import sys
import mathutils
from mathutils.bvhtree import BVHTree

SURF_DIR = r"D:\vr-workspace\project\work_blender\kneelb_inspect\unity_surfaces"
OUT_DIR = r"D:\vr-workspace\project\work_blender\kneelb_inspect\baked_fbx"
os.makedirs(OUT_DIR, exist_ok=True)

MHWITCH_SRC = r"D:\vr-workspace\project\unity_project\Assets\GameCharacters\Milltina\Outfits\MhWitch\MhWitch_Milltina_Fitted_v01.fbx"
NUTSBUNNY_SRC = r"D:\vr-workspace\project\unity_project\Assets\GameCharacters\Milltina\Outfits\NutsBunny\NutsBunny_Milltina_Fitted_v01.fbx"

APPLY_IN_PLACE = "--apply" in sys.argv


def unity_to_blender_pt(ux, uy, uz):
    return mathutils.Vector((-ux, -uz, uy))


def unity_mat_to_blender(flat16):
    C = mathutils.Matrix((
        (-1, 0, 0, 0),
        (0, 0, -1, 0),
        (0, 1, 0, 0),
        (0, 0, 0, 1),
    ))
    Mu = mathutils.Matrix((
        flat16[0:4],
        flat16[4:8],
        flat16[8:12],
        flat16[12:16],
    ))
    return C @ Mu @ C.inverted()


def load_obj_b(path):
    verts, tris = [], []
    with open(path, "r", encoding="utf-8") as f:
        for line in f:
            if line.startswith("v "):
                p = line.split()
                verts.append(unity_to_blender_pt(float(p[1]), float(p[2]), float(p[3])))
            elif line.startswith("f "):
                p = line.split()
                tris.append((
                    int(p[1].split("/")[0]) - 1,
                    int(p[2].split("/")[0]) - 1,
                    int(p[3].split("/")[0]) - 1,
                ))
    return verts, tris


def load_body_variant(tag):
    verts, tris = load_obj_b(os.path.join(SURF_DIR, f"body_{tag}.obj"))
    front_y = {}
    for v in verts:
        if 0.70 <= v.z <= 0.96 and abs(v.x) <= 0.17 and v.y < 0.0:
            key = (round(v.x / 0.015), round(v.z / 0.015))
            if key not in front_y or v.y < front_y[key]:
                front_y[key] = v.y

    apex_l = min(
        (v for v in verts if 0.01 <= v.x <= 0.18 and 0.70 <= v.z <= 0.94 and v.y < -0.07),
        key=lambda v: v.y,
    )
    apex_r = mathutils.Vector((-apex_l.x, apex_l.y, apex_l.z))

    kept_tris = []
    tri_norms = []
    apex_ny_samples = []
    for (i0, i1, i2) in tris:
        a, b, c = verts[i0], verts[i1], verts[i2]
        cent = (a + b + c) / 3.0
        if abs(cent.x) > 0.22 or cent.z < 0.55 or cent.z > 1.05 or cent.y > 0.06:
            continue
        if 0.72 <= cent.z <= 0.94 and 0.02 <= abs(cent.x) <= 0.14 and cent.y > -0.095:
            key = (round(cent.x / 0.015), round(cent.z / 0.015))
            if key in front_y and cent.y > front_y[key] + 0.028:
                continue
        n = (b - a).cross(c - a)
        if n.length > 1e-9:
            nn = n.normalized()
            kept_tris.append((i0, i1, i2))
            tri_norms.append(nn)
            if (cent - apex_l).length < 0.018:
                apex_ny_samples.append(nn.y)

    if apex_ny_samples and (sum(apex_ny_samples) / len(apex_ny_samples)) > 0.0:
        tri_norms = [-n for n in tri_norms]
        kept_tris = [(a, c, b) for (a, b, c) in kept_tris]

    bvh = BVHTree.FromPolygons(verts, kept_tris)

    # Fit horizontal breast circle center (cx_l, cy_l, rad_l) around z = apex_l.z
    slice_pts = [
        v for v in verts
        if v.x > 0.015 and abs(v.z - apex_l.z) <= 0.018 and v.y < -0.055
    ]
    max_x_l = max(v.x for v in slice_pts)
    rad_est = max(0.042, min(0.085, (max_x_l - apex_l.x) * 1.12))
    cx_l = apex_l.x * 0.90 + (max_x_l - rad_est) * 0.10
    cy_l = apex_l.y + rad_est
    arc_pts = [v for v in slice_pts if v.x >= apex_l.x - 0.020]
    if len(arc_pts) >= 12:
        cx, cy, r = cx_l, cy_l, rad_est
        for _ in range(8):
            r = sum(math.hypot(v.x - cx, v.y - cy) for v in arc_pts) / len(arc_pts)
            gx = sum(((cx - v.x) / max(1e-6, math.hypot(v.x - cx, v.y - cy))) * (math.hypot(v.x - cx, v.y - cy) - r) for v in arc_pts) / len(arc_pts)
            gy = sum(((cy - v.y) / max(1e-6, math.hypot(v.x - cx, v.y - cy))) * (math.hypot(v.x - cx, v.y - cy) - r) for v in arc_pts) / len(arc_pts)
            cx -= gx * 0.6
            cy -= gy * 0.6
        cx_l = max(apex_l.x - 0.025, min(apex_l.x + 0.015, cx))
        cy_l = max(apex_l.y + 0.042, min(apex_l.y + 0.095, cy))
        rad_est = max(0.042, min(0.095, r))

    return {
        "tag": tag,
        "verts": verts,
        "tris": kept_tris,
        "norms": tri_norms,
        "bvh": bvh,
        "apex_l": apex_l,
        "apex_r": apex_r,
        "max_x_l": max_x_l,
        "cx_l": cx_l,
        "cy_l": cy_l,
        "rad_l": rad_est,
    }


def compute_skin_matrices(obj, meta, tag):
    cow0_bones = meta["variants"]["cow0"]["bones"]
    var_bones = meta["variants"][tag]["bones"]
    bone_delta = {}
    for bn, m_u in var_bones.items():
        if bn in cow0_bones:
            bone_delta[bn] = unity_mat_to_blender(m_u) @ unity_mat_to_blender(cow0_bones[bn]).inverted()

    vg_names = [vg.name for vg in obj.vertex_groups]
    mats, inv_mats = [], []
    ident = mathutils.Matrix.Identity(4)
    for v in obj.data.vertices:
        ws = [(vg_names[g.group], g.weight) for g in v.groups if g.weight > 1e-6]
        s = sum(w for _, w in ws)
        if s <= 1e-6:
            mats.append(ident.copy())
            inv_mats.append(ident.copy())
            continue
        M = mathutils.Matrix(((0, 0, 0, 0), (0, 0, 0, 0), (0, 0, 0, 0), (0, 0, 0, 0)))
        w_acc = 0.0
        for bn, w in ws:
            wn = w / s
            bm = bone_delta.get(bn)
            if bm is not None:
                M += bm * wn
                w_acc += wn
        if w_acc < 0.9999:
            M += ident * (1.0 - w_acc)
        mats.append(M)
        inv_mats.append(M.inverted())
    return mats, inv_mats


def signed_dist_and_normal(binfo, p, max_d=0.10):
    loc, _, idx, _ = binfo["bvh"].find_nearest(p, max_d)
    if loc is None:
        return None, None, None
    tn = binfo["norms"][idx]
    return (p - loc).dot(tn), loc, tn


def smoothstep(edge0, edge1, x):
    if edge1 <= edge0:
        return 1.0 if x >= edge1 else 0.0
    t = max(0.0, min(1.0, (x - edge0) / (edge1 - edge0)))
    return t * t * (3.0 - 2.0 * t)


def build_vertex_adjacency(mesh):
    n = len(mesh.vertices)
    adj = [[] for _ in range(n)]
    for e in mesh.edges:
        a, b = e.vertices[0], e.vertices[1]
        adj[a].append(b)
        adj[b].append(a)
    return adj


def bake_mhwitch(meta, bodies):
    """
    MH_Witch (H_bikini) 3-variant outward breast-strap shift (v2 — Nipple_ON Flattened + Full Outer-Base Shift):
      1) Removes the baked +10-11.5mm nipple protrusion inside Fit_Cow0/Cow100/PlusXL via harmonic smoothing
         (preserving front/back cloth thickness!) so the shifted strap is 100% smooth/flat (Nipple_ON OFF).
      2) Rotates the top strap all the way around each variant's outer breast curve until the strap rests
         cleanly at the OUTER BREAST BASE (ribcage/side boundary, exposing the entire breast mound!).
      3) Shared 2D radial (angle, z) clearance field preserves double-sided thickness, zero penetration (0.00mm),
         and snug wrap along the outer base with clean edge ratios.
    """
    print("\n================ BAKE MH_WITCH KneelB_Shift (v2 FLAT + OUTER BASE) ================")
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=MHWITCH_SRC, automatic_bone_orientation=False)
    obj = bpy.data.objects["H_bikini"]
    mw = obj.matrix_world
    mw_inv = mw.inverted()
    sk = obj.data.shape_keys.key_blocks
    basis = sk[0]
    n = len(basis.data)
    adj = build_vertex_adjacency(obj.data)

    bcos = [mw @ basis.data[i].co for i in range(n)]
    d_r = [(mw @ sk["-"].data[i].co) - bcos[i] for i in range(n)]
    d_l = [(mw @ sk["--"].data[i].co) - bcos[i] for i in range(n)]
    nip_d = [(mw @ sk["(No bra)Nipple_ON"].data[i].co) - bcos[i] for i in range(n)]

    max_dx_l = max((abs(d.x) for d in d_l), default=1e-4)
    max_dx_r = max((abs(d.x) for d in d_r), default=1e-4)

    side_sign = [0] * n
    shift_w = [0.0] * n
    for i in range(n):
        wl = abs(d_l[i].x) / max_dx_l
        wr = abs(d_r[i].x) / max_dx_r
        if wl > 1e-4 and wl >= wr:
            side_sign[i] = +1
            shift_w[i] = wl
        elif wr > 1e-4:
            side_sign[i] = -1
            shift_w[i] = wr

    moved_indices = [i for i in range(n) if side_sign[i] != 0]

    # Identify nipple protrusion region (official (No bra)Nipple_ON vertices + 3-ring halo around the nipple cone)
    # AND classify front vs back shell faces so harmonic flattening removes the +11mm nipple bump cleanly
    # without collapsing the front/back thickness of the strap!
    v_ny = [0.0] * n
    v_pc = [0] * n
    for p in obj.data.polygons:
        ny = (mw.to_3x3() @ p.normal).y
        for v in p.vertices:
            v_ny[v] += ny
            v_pc[v] += 1
    is_front_vert = [(v_ny[i] / max(1, v_pc[i])) < 0.0 for i in range(n)]

    nip_core = {i for i in range(n) if nip_d[i].length > 1e-4}
    # Grow 5 rings on the SAME shell so the entire areola/nipple bump baked into Fit_* flattens smoothly!
    nip_region = set(nip_core)
    frontier = set(nip_core)
    for _ in range(5):
        nxt = set()
        for i in frontier:
            for j in adj[i]:
                if j not in nip_region and side_sign[j] == side_sign[i] and is_front_vert[j] == is_front_vert[i]:
                    nxt.add(j)
        nip_region |= nxt
        frontier = nxt

    same_shell_adj = [
        [j for j in adj[i] if is_front_vert[j] == is_front_vert[i] and side_sign[j] == side_sign[i]]
        for i in range(n)
    ]

    # Variant-tuned outer-base shift parameters:
    # Rotate around each variant's breast center until the top strap rests right at the OUTER BREAST BASE
    # (the lateral ribcage/breast crease behind the outer breast crest, exposing 100% of the breast mound!).
    variant_specs = [
        # (tag, fit_key, dst_key, target_phi_deg, cx_override_mm, cy_override_mm, wrap_pull_gain)
        ("cow0",   "Fit_Cow0",   "KneelB_Shift_Cow0",   132.0, 56.0,  -92.0, 0.92),
        ("cow100", "Fit_Cow100", "KneelB_Shift_Cow100", 134.0, 46.0, -100.0, 0.92),
        ("plusxl", "Fit_PlusXL", "KneelB_Shift_PlusXL", 138.0, 70.0, -124.0, 0.94),
    ]

    for tag, fit_key, dst_key, target_phi_deg, cx_mm, cy_mm, wrap_pull_gain in variant_specs:
        binfo = bodies[tag]
        S_mats, S_invs = compute_skin_matrices(obj, meta, tag)
        fkb = sk[fit_key]
        fit_local = [mw @ fkb.data[i].co for i in range(n)]
        fit_world = [S_mats[i] @ fit_local[i] for i in range(n)]

        apex_l = binfo["apex_l"]
        cx_l = cx_mm * 0.001
        cy_l = cy_mm * 0.001
        phi_max = math.radians(target_phi_deg)

        # Step 0: Completely remove the baked nipple protrusion (Nipple_ON OFF!) on the strap BEFORE rotating!
        nip_flat_set = set(nip_region)
        for i in moved_indices:
            p = fit_world[i]
            ax = apex_l.x * side_sign[i]
            if math.hypot(p.x - ax, p.z - apex_l.z) < 0.032 and p.y < apex_l.y + 0.030:
                nip_flat_set.add(i)

        ring_out = {j for i in nip_flat_set for j in same_shell_adj[i] if j not in nip_flat_set}
        nip_l_verts = [i for i in nip_flat_set if side_sign[i] == +1 and is_front_vert[i]]
        ring_l_verts = [i for i in ring_out if side_sign[i] == +1 and is_front_vert[i]]
        bump_before = (sum(fit_world[i].y for i in ring_l_verts) / max(1, len(ring_l_verts)) - min(fit_world[i].y for i in nip_l_verts)) * 1000.0

        # Harmonic flattening (80 iters) on front shell -> smoothly removes the entire nipple bump while keeping strap curvature!
        flat_world = list(fit_world)
        for _ in range(80):
            nxt = list(flat_world)
            for i in nip_flat_set:
                if not is_front_vert[i]:
                    continue
                nbs = same_shell_adj[i]
                if not nbs:
                    continue
                avg_p = sum((flat_world[j] for j in nbs), mathutils.Vector((0, 0, 0))) / len(nbs)
                nxt[i] = mathutils.Vector((
                    flat_world[i].x * 0.78 + avg_p.x * 0.22,
                    avg_p.y,
                    flat_world[i].z * 0.78 + avg_p.z * 0.22,
                ))
            flat_world = nxt

        # Propagate the smooth front-shell flattening delta to back-shell vertices via smooth mesh diffusion
        # (prevents any single-vertex nearest-neighbor jump so strap thickness & edges stay 100% clean!)
        flat_delta = [flat_world[i] - fit_world[i] for i in range(n)]
        front_moved_nip = [i for i in nip_flat_set if is_front_vert[i] and flat_delta[i].length > 1e-5]
        for i in moved_indices:
            if not is_front_vert[i] and front_moved_nip:
                # Inverse-distance weighted average of nearby front-shell flattening deltas (radius 18mm)
                p0 = fit_world[i]
                wsum = 0.0
                dsum = mathutils.Vector((0, 0, 0))
                for j in front_moved_nip:
                    if side_sign[j] != side_sign[i]:
                        continue
                    dist = (p0 - fit_world[j]).length
                    if dist < 0.020:
                        wt = 1.0 / ((dist + 0.002) ** 2)
                        dsum += flat_delta[j] * wt
                        wsum += wt
                if wsum > 0.0:
                    flat_world[i] = fit_world[i] + (dsum / wsum)

        bump_after = (sum(flat_world[i].y for i in ring_l_verts) / max(1, len(ring_l_verts)) - min(flat_world[i].y for i in nip_l_verts)) * 1000.0

        def breast_angle(pt, sgn):
            return math.atan2((pt.x * sgn) - cx_l, -(pt.y - cy_l))

        # Step 1: Rotate the flattened strap smoothly all the way to the outer breast base around (sgn*cx_l, cy_l)!
        # Slightly broaden the vertical bell curve (shift_w ** 0.85) so the whole vertical cup band moves cleanly
        # to the outer base while shoulder & underbust roots stay 100% anchored at 0!
        rot_world = list(flat_world)
        for i in moved_indices:
            sgn = side_sign[i]
            w = shift_w[i]
            w_broad = w ** 0.85 if w > 0.0 else 0.0
            phi = phi_max * w_broad
            p = flat_world[i]
            cx = sgn * cx_l
            cy = cy_l
            rx = p.x - cx
            ry = p.y - cy
            c = math.cos(phi)
            s = math.sin(phi) * sgn
            rot_world[i] = mathutils.Vector((cx + rx * c - ry * s, cy + rx * s + ry * c, p.z))

        # Step 2: Shared smooth 2D radial field delta_r(z, angle) hugging the outer breast flank & ribcage base!
        # Covers full angle range [-0.4 .. +3.2 rad] so it smoothly wraps onto the outer breast base crease!
        z_min = min(rot_world[i].z for i in moved_indices)
        z_max = max(rot_world[i].z for i in moved_indices)
        nz, na = 16, 14
        a_min, a_max = -0.4, 3.2
        cell_min_sd = [[999.0] * na for _ in range(nz)]
        cell_w_max = [[0.0] * na for _ in range(nz)]

        for i in moved_indices:
            p = rot_world[i]
            p_l = mathutils.Vector((abs(p.x), p.y, p.z))
            sd, loc, _ = signed_dist_and_normal(binfo, p_l, 0.11)
            if loc is None:
                continue
            iz = max(0, min(nz - 1, int((p.z - z_min) / max(1e-4, z_max - z_min) * (nz - 1) + 0.5)))
            ang = breast_angle(p_l, +1)
            ia = max(0, min(na - 1, int((ang - a_min) / (a_max - a_min) * (na - 1) + 0.5)))
            if sd < cell_min_sd[iz][ia]:
                cell_min_sd[iz][ia] = sd
            if shift_w[i] > cell_w_max[iz][ia]:
                cell_w_max[iz][ia] = shift_w[i]

        dr_grid = [[0.0] * na for _ in range(nz)]
        has_grid = [[False] * na for _ in range(nz)]
        for iz in range(nz):
            for ia in range(na):
                msd = cell_min_sd[iz][ia]
                if msd > 900.0:
                    continue
                has_grid[iz][ia] = True
                w = cell_w_max[iz][ia]
                z_val = z_min + (z_max - z_min) * iz / max(1, nz - 1)
                bust_z_gate = smoothstep(apex_l.z + 0.085, apex_l.z + 0.040, z_val) * smoothstep(0.71, 0.77, z_val)
                if msd < 0.0024:
                    dr_grid[iz][ia] = (0.0030 - msd)
                elif msd > 0.0040:
                    excess = msd - 0.0040
                    dr_grid[iz][ia] = -excess * wrap_pull_gain * bust_z_gate * smoothstep(0.10, 0.55, w)

        # Smooth 2D radial grid
        for _ in range(4):
            nxt = [row[:] for row in dr_grid]
            for iz in range(nz):
                for ia in range(na):
                    vals = []
                    for dz in (-1, 0, 1):
                        for da in (-1, 0, 1):
                            jz, ja = iz + dz, ia + da
                            if 0 <= jz < nz and 0 <= ja < na and (has_grid[jz][ja] or abs(dr_grid[jz][ja]) > 1e-6):
                                wt = 2.0 if (dz == 0 and da == 0) else 1.0
                                vals.append((dr_grid[jz][ja], wt))
                    if vals:
                        nxt[iz][ia] = sum(v * wt for v, wt in vals) / sum(wt for _, wt in vals)
            dr_grid = nxt

        def sample_dr(z_val, ang):
            fz = max(0.0, min(nz - 1.0001, (z_val - z_min) / max(1e-4, z_max - z_min) * (nz - 1)))
            fa = max(0.0, min(na - 1.0001, (ang - a_min) / (a_max - a_min) * (na - 1)))
            iz0 = int(fz); tz = fz - iz0
            ia0 = int(fa); ta = fa - ia0
            v00 = dr_grid[iz0][ia0];     v01 = dr_grid[iz0][ia0 + 1]
            v10 = dr_grid[iz0 + 1][ia0]; v11 = dr_grid[iz0 + 1][ia0 + 1]
            return (v00 * (1 - ta) + v01 * ta) * (1 - tz) + (v10 * (1 - ta) + v11 * ta) * tz

        target_world = list(rot_world)
        for i in moved_indices:
            p = rot_world[i]
            sgn = side_sign[i]
            p_l = mathutils.Vector((abs(p.x), p.y, p.z))
            ang = breast_angle(p_l, +1)
            dr = sample_dr(p.z, ang) * smoothstep(0.0, 0.10, shift_w[i])
            rv = mathutils.Vector((p.x - sgn * cx_l, p.y - cy_l, 0.0))
            if rv.length > 1e-5:
                rv.normalize()
                target_world[i] = p + rv * dr

        # Smooth mesh-diffused penetration safety pass (shared across front/back thickness pairs -> zero edge spikes & 0.00mm pen!)
        for _ in range(4):
            raw_push = [0.0] * n
            for i in moved_indices:
                p = target_world[i]
                sd, loc, _ = signed_dist_and_normal(binfo, p, 0.09)
                if loc is not None and sd < 0.0020:
                    raw_push[i] = 0.0026 - sd
            if max(raw_push) <= 1e-5:
                break
            sm_push = list(raw_push)
            for _s in range(5):
                nxt_p = list(sm_push)
                for i in moved_indices:
                    nbs = adj[i]
                    if not nbs:
                        continue
                    nxt_p[i] = max(sm_push[i] * 0.82, sum(sm_push[j] for j in nbs) / len(nbs))
                sm_push = nxt_p
            for i in moved_indices:
                if sm_push[i] > 1e-5:
                    p = target_world[i]
                    sgn = side_sign[i]
                    rv = mathutils.Vector((p.x - sgn * cx_l, p.y - cy_l, 0.0))
                    if rv.length > 1e-5:
                        target_world[i] = p + rv.normalized() * sm_push[i]

        # Bake via inverse skinning into KneelB_Shift_* shape key
        if dst_key in sk:
            obj.shape_key_remove(sk[dst_key])
        kb = obj.shape_key_add(name=dst_key, from_mix=False)
        for i in range(n):
            if side_sign[i] == 0:
                kb.data[i].co = basis.data[i].co.copy()
            else:
                p_loc_target = S_invs[i] @ target_world[i]
                delta_w = p_loc_target - fit_local[i]
                kb.data[i].co = mw_inv @ (bcos[i] + delta_w)

        # Quantitative verification
        max_pen = 0.0
        bust_gaps = []
        min_apex_l = 999.0
        min_apex_r = 999.0
        band_xs, band_ys = [], []
        for i in range(n):
            p_loc = fit_local[i] + ((mw @ kb.data[i].co) - bcos[i])
            p = S_mats[i] @ p_loc
            if side_sign[i] == +1 and abs(p.z - apex_l.z) <= 0.015 and shift_w[i] > 0.75:
                band_xs.append(p.x * 1000.0)
                band_ys.append(p.y * 1000.0)
            dl = (p - apex_l).length
            dr = (p - binfo["apex_r"]).length
            if dl < min_apex_l: min_apex_l = dl
            if dr < min_apex_r: min_apex_r = dr
            if side_sign[i] != 0 and abs(p.x) <= 0.19 and 0.72 <= p.z <= 0.96 and p.y < 0.01:
                sd, loc, _ = signed_dist_and_normal(binfo, p, 0.09)
                if loc is not None:
                    if sd < 0.0:
                        max_pen = max(max_pen, -sd * 1000.0)
                    elif p.z <= apex_l.z + 0.045:
                        bust_gaps.append(sd * 1000.0)
        bust_gaps.sort()
        p95_b = bust_gaps[int(len(bust_gaps) * 0.95)] if bust_gaps else 0.0
        print(f"  [{tag:6s}] {dst_key:22s}: phi={target_phi_deg:5.1f}deg nipBump={bump_before:+.1f}->{bump_after:+.1f}mm | "
              f"maxPen={max_pen:.2f}mm bustP95Gap={p95_b:.1f}mm minApex3D={min_apex_l*1000:.1f}/{min_apex_r*1000:.1f}mm "
              f"strapAtApexZ: X=[{min(band_xs):.1f},{max(band_xs):.1f}] Y=[{min(band_ys):.1f},{max(band_ys):.1f}]mm")

    out_path = MHWITCH_SRC if APPLY_IN_PLACE else os.path.join(OUT_DIR, "MhWitch_Milltina_Fitted_v01.fbx")
    bpy.ops.export_scene.fbx(
        filepath=out_path,
        use_selection=False,
        apply_scale_options="FBX_SCALE_ALL",
        axis_forward="-Z",
        axis_up="Y",
        use_mesh_modifiers=False,
        add_leaf_bones=False,
        bake_anim=False,
        path_mode="AUTO",
    )
    print("  Exported:", out_path)
    return out_path


def bake_nutsbunny(meta, bodies):
    """
    Nuts Bunny (Nuts_Bunny_Body) 3-variant downward breast-cup fold (v4 — v1 Mekuri look calibrated to exact 3.0cm below nipple apex!):
    Preserves the exact v1 visual style the user liked (official Mekuri_1_L/R clean double-sided fold-over flap,
    untouched center cleavage heart-line, crisp edge ratios ~0.5-1.5), while smoothly dipping the upper front cup rim
    just enough (3-12mm) so the top crease sits cleanly 30.0mm (3.0cm) below each variant's breast apex!
    """
    print("\n================ BAKE NUTS_BUNNY KneelB_Mekuri (v4 — v1 STYLE @ 3.0cm BELOW APEX) ================")
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=NUTSBUNNY_SRC, automatic_bone_orientation=False)
    obj = bpy.data.objects["Nuts_Bunny_Body"]
    mw = obj.matrix_world
    mw_inv = mw.inverted()
    sk = obj.data.shape_keys.key_blocks
    basis = sk[0]
    n = len(basis.data)
    adj = build_vertex_adjacency(obj.data)

    bcos = [mw @ basis.data[i].co for i in range(n)]
    m1_l = [(mw @ sk["Mekuri_1_L"].data[i].co) - bcos[i] for i in range(n)]
    m1_r = [(mw @ sk["Mekuri_1_R"].data[i].co) - bcos[i] for i in range(n)]

    side_sign = [0] * n
    orig_delta = [mathutils.Vector((0, 0, 0)) for _ in range(n)]
    for i in range(n):
        dl = m1_l[i].length
        dr = m1_r[i].length
        if dl > 1e-4 and dl >= dr:
            side_sign[i] = +1
            orig_delta[i] = m1_l[i].copy()
        elif dr > 1e-4:
            side_sign[i] = -1
            orig_delta[i] = m1_r[i].copy()

    moved_m1 = [i for i in range(n) if side_sign[i] != 0]

    # Variant specs calibrated so topRimZ = apexZ - 30.0mm (+-1.5mm) with exact v1 fold look!
    # (tag, fit_key, dst_key, rim_dip_mm, rim_z_lo_mm, y_front_gate_mm, hinge_drop_mm, extra_rot_deg, d_scale, pullback_y_mm)
    variant_specs = [
        ("cow0",   "Fit_Cow0",   "KneelB_Mekuri_Cow0",   11.0, 785.0, -110.0, 12.0, 50.0, 0.88, 17.0),
        ("cow100", "Fit_Cow100", "KneelB_Mekuri_Cow100", 20.5, 772.0, -116.0, 12.5, 52.0, 0.94, 20.0),
        ("plusxl", "Fit_PlusXL", "KneelB_Mekuri_PlusXL",  3.5, 725.0, -140.0, 13.5, 58.0, 1.06, 32.0),
    ]

    for (tag, fit_key, dst_key, rim_dip_mm, rim_z_lo_mm, y_front_gate_mm,
         hinge_drop_mm, extra_rot_deg, d_scale, pullback_y_mm) in variant_specs:
        binfo = bodies[tag]
        S_mats, S_invs = compute_skin_matrices(obj, meta, tag)
        fkb = sk[fit_key]
        fit_local = [mw @ fkb.data[i].co for i in range(n)]
        fit_world = [S_mats[i] @ fit_local[i] for i in range(n)]

        apex_l = binfo["apex_l"]
        rim_dip = rim_dip_mm * 0.001
        rim_z_lo = rim_z_lo_mm * 0.001
        y_gate = y_front_gate_mm * 0.001

        # Stage 0: Gentle localized rim dip (3-14mm) ONLY on the front cup band around & above apexZ-30mm,
        # leaving center cleavage V-line and waist/sides 100% untouched (keeps exact v1 silhouette!)
        dip_w_raw = [0.0] * n
        for i in range(n):
            p = fit_world[i]
            if p.z <= rim_z_lo or p.y >= y_gate + 0.018:
                continue
            wz = smoothstep(rim_z_lo, apex_l.z - 0.032, p.z)
            wy = smoothstep(-(y_gate + 0.018), -(y_gate - 0.015), -p.y)
            # Keep center cleavage (|x| < 18mm) intact so the bunny sweetheart neckline keeps its v1 look!
            wx = smoothstep(0.018, 0.036, abs(p.x))
            dip_w_raw[i] = wz * wy * wx

        # Diffuse dip_w across mesh edges (10 passes) so 0.5mm front/back shell pairs ALWAYS move identically!
        dip_w = list(dip_w_raw)
        for _ in range(10):
            nxt = list(dip_w)
            for i in range(n):
                nbs = adj[i]
                if not nbs:
                    continue
                nxt[i] = dip_w[i] * 0.45 + (sum(dip_w[j] for j in nbs) / len(nbs)) * 0.55
            dip_w = nxt
        for i in range(n):
            if fit_world[i].z < rim_z_lo - 0.008:
                dip_w[i] = 0.0

        # Apply gentle downward slide along breast slope (for vertices dipped by 3-14mm, small tuck +Y follows lower breast!)
        base_world = list(fit_world)
        for i in range(n):
            w = dip_w[i]
            if w <= 1e-4:
                continue
            p = fit_world[i]
            dz_s = -rim_dip * w
            # Gentle tangent follow along lower-front breast curvature (+0.20*rim_dip in +Y)
            dy_s = +rim_dip * 0.22 * w
            base_world[i] = mathutils.Vector((p.x, p.y + dy_s, p.z + dz_s))

        # Stage 1: Exact v1 official Mekuri_1_L/R fold applied cleanly on top of base_world!
        hinge_verts_l = [
            base_world[i] for i in moved_m1
            if side_sign[i] == +1 and 0.003 <= orig_delta[i].length <= 0.012 and fit_world[i].y < apex_l.y + 0.035
        ]
        if hinge_verts_l:
            hy_l = min(v.y for v in hinge_verts_l)
            hz_l = sum(v.z for v in hinge_verts_l) / len(hinge_verts_l)
        else:
            hy_l, hz_l = apex_l.y, apex_l.z - 0.025

        step1_world = list(base_world)
        flap_w = [0.0] * n
        for i in moved_m1:
            d = orig_delta[i]
            w = smoothstep(0.001, 0.014, d.length)
            flap_w[i] = w
            d_world = mathutils.Vector((
                d.x * d_scale * 0.65,
                d.y * d_scale * 0.72,
                d.z * d_scale * 1.05,
            ))
            step1_world[i] = base_world[i] + d_world

        # Stage 2: Exact v1 downward hinge fold rotation + pullback tuck!
        theta_rad = math.radians(extra_rot_deg)
        drop_z = hinge_drop_mm * 0.001
        pull_y = pullback_y_mm * 0.001

        target_world = list(step1_world)
        for i in moved_m1:
            w = flap_w[i]
            if w <= 1e-4:
                continue
            p = step1_world[i]
            ang = theta_rad * w
            dy = p.y - hy_l
            dz = p.z - hz_l
            c = math.cos(ang)
            s = math.sin(ang)
            ny = hy_l + (dy * c - dz * s)
            nz = hz_l + (dy * s + dz * c)
            hinge_slide_w = smoothstep(0.0005, 0.008, orig_delta[i].length)
            nz -= drop_z * hinge_slide_w
            below_t = smoothstep(0.0, 0.045, max(0.0, hz_l - nz))
            ny += pull_y * w * (0.30 + 0.70 * below_t)
            target_world[i] = mathutils.Vector((p.x, ny, nz))

        # Stage 3: Smooth diffused clearance push on exterior moved vertices (front & back share identical push -> 0.00mm pen, zero spikes!)
        moved_all = [i for i in range(n) if dip_w[i] > 1e-4 or flap_w[i] > 1e-4]
        for _iter in range(3):
            raw_push = [0.0] * n
            for i in moved_all:
                p = target_world[i]
                if p.y > y_gate + 0.025:
                    continue
                sd, loc, _ = signed_dist_and_normal(binfo, p, 0.08)
                if loc is None:
                    continue
                min_clr = 0.0040 if flap_w[i] > 0.25 else 0.0024
                if sd < min_clr:
                    raw_push[i] = (min_clr + 0.0004) - sd
            if max(raw_push) <= 1e-5:
                break
            sm_push = list(raw_push)
            for _ in range(5):
                nxt = list(sm_push)
                for i in moved_all:
                    nbs = adj[i]
                    if not nbs:
                        continue
                    nxt[i] = max(sm_push[i] * 0.80, sum(sm_push[j] for j in nbs) / len(nbs))
                sm_push = nxt
            for i in moved_all:
                if sm_push[i] > 1e-5:
                    # Uniform smooth outward push along lower-front breast normal (-Y, slight -Z)
                    target_world[i] = target_world[i] + mathutils.Vector((0.0, -sm_push[i] * 0.94, -sm_push[i] * 0.34))

        # Bake via inverse skinning into KneelB_Mekuri_* shape key!
        if dst_key in sk:
            obj.shape_key_remove(sk[dst_key])
        kb = obj.shape_key_add(name=dst_key, from_mix=False)
        for i in range(n):
            if dip_w[i] <= 1e-4 and flap_w[i] <= 1e-4:
                kb.data[i].co = basis.data[i].co.copy()
            else:
                p_loc_target = S_invs[i] @ target_world[i]
                delta_w = p_loc_target - fit_local[i]
                kb.data[i].co = mw_inv @ (bcos[i] + delta_w)

        # Quantitative verification in skinned world space
        max_pen = 0.0
        gaps = []
        min_apex_l = 999.0
        min_apex_r = 999.0
        top_rim_z = -999.0
        flap_z_max = -999.0
        flap_y_min = 999.0
        for i in range(n):
            p_loc = fit_local[i] + ((mw @ kb.data[i].co) - bcos[i])
            p = S_mats[i] @ p_loc
            dl = math.hypot(p.x - apex_l.x, p.z - apex_l.z)
            dr = math.hypot(p.x - binfo["apex_r"].x, p.z - binfo["apex_r"].z)
            if p.y < apex_l.y + 0.055:
                if dl < min_apex_l: min_apex_l = dl
                if dr < min_apex_r: min_apex_r = dr
            # Measure true visible upper rim directly beneath the nipple column (|x - apex_x| <= 22mm, front half)
            if abs(abs(p.x) - apex_l.x) <= 0.022 and p.y < apex_l.y + 0.045:
                if p.z > top_rim_z: top_rim_z = p.z
            if flap_w[i] > 0.15:
                if p.z > flap_z_max: flap_z_max = p.z
                if p.y < flap_y_min: flap_y_min = p.y
            if (dip_w[i] > 0.10 or flap_w[i] > 0.10) and p.y <= y_gate + 0.020:
                sd, loc, _ = signed_dist_and_normal(binfo, p, 0.09)
                if loc is not None:
                    if sd < 0.0:
                        max_pen = max(max_pen, -sd * 1000.0)
                    elif flap_w[i] > 0.15:
                        gaps.append(sd * 1000.0)
        gaps.sort()
        p95_g = gaps[int(len(gaps) * 0.95)] if gaps else 0.0
        max_g = gaps[-1] if gaps else 0.0
        drop_mm = (apex_l.z - top_rim_z) * 1000.0
        print(f"  [{tag:6s}] {dst_key:22s}: maxPen={max_pen:.2f}mm p95Gap={p95_g:.1f}mm maxGap={max_g:.1f}mm "
              f"minApexL/R={min_apex_l*1000:.1f}/{min_apex_r*1000:.1f}mm "
              f"topRimZ={top_rim_z*1000:.1f}mm (apexZ={apex_l.z*1000:.1f}mm -> drop={drop_mm:.1f}mm, target=30.0mm) "
              f"flapZmax={flap_z_max*1000:.1f}mm flapYmin={flap_y_min*1000:.1f}mm (apexY={apex_l.y*1000:.1f}mm)")

    out_path = NUTSBUNNY_SRC if APPLY_IN_PLACE else os.path.join(OUT_DIR, "NutsBunny_Milltina_Fitted_v01.fbx")
    bpy.ops.export_scene.fbx(
        filepath=out_path,
        use_selection=False,
        apply_scale_options="FBX_SCALE_ALL",
        axis_forward="-Z",
        axis_up="Y",
        use_mesh_modifiers=False,
        add_leaf_bones=False,
        bake_anim=False,
        path_mode="AUTO",
    )
    print("  Exported:", out_path)
    return out_path


def verify_roundtrip_integrity(orig_path, new_path):
    print(f"\n=== ROUNDTRIP INTEGRITY CHECK: {os.path.basename(orig_path)} ===")
    def snapshot(path):
        bpy.ops.wm.read_factory_settings(use_empty=True)
        bpy.ops.import_scene.fbx(filepath=path, automatic_bone_orientation=False)
        snap = {"meshes": {}, "bones": {}}
        for o in bpy.data.objects:
            if o.type == "ARMATURE":
                for b in o.data.bones:
                    snap["bones"][b.name] = (o.matrix_world @ b.head_local).copy()
            elif o.type == "MESH":
                sk_data = {}
                if o.data.shape_keys:
                    for kb in o.data.shape_keys.key_blocks:
                        sk_data[kb.name] = [(o.matrix_world @ v.co).copy() for v in kb.data]
                snap["meshes"][o.name] = {
                    "verts": [(o.matrix_world @ v.co).copy() for v in o.data.vertices],
                    "polys": len(o.data.polygons),
                    "mats": [m.name if m else None for m in o.data.materials],
                    "keys": sk_data,
                }
        return snap

    s0 = snapshot(orig_path)
    s1 = snapshot(new_path)
    max_bone_diff = 0.0
    missing_bones = [bn for bn in s0["bones"] if bn not in s1["bones"]]
    for bn, p0 in s0["bones"].items():
        if bn in s1["bones"]:
            max_bone_diff = max(max_bone_diff, (p0 - s1["bones"][bn]).length * 1000.0)
    max_vert_diff = 0.0
    max_fit_diff = 0.0
    for mn, m0 in s0["meshes"].items():
        m1 = s1["meshes"].get(mn)
        if m1 is None:
            print(f"  ERROR: missing mesh {mn}")
            continue
        for a, b in zip(m0["verts"], m1["verts"]):
            max_vert_diff = max(max_vert_diff, (a - b).length * 1000.0)
        for kn, k0 in m0["keys"].items():
            if kn.startswith("KneelB_"):
                continue
            k1 = m1["keys"].get(kn)
            if k1 is None:
                print(f"  ERROR: missing key {mn}.{kn}")
                continue
            for a, b in zip(k0, k1):
                max_fit_diff = max(max_fit_diff, (a - b).length * 1000.0)
    print(f"  missingBones={len(missing_bones)} maxBoneDiff={max_bone_diff:.4f}mm "
          f"maxVertDiff={max_vert_diff:.4f}mm maxOrigFitKeyDiff={max_fit_diff:.4f}mm")


def main():
    with open(os.path.join(SURF_DIR, "body_variants_meta.json"), "r", encoding="utf-8") as f:
        meta = json.load(f)
    bodies = {tag: load_body_variant(tag) for tag in ("cow0", "cow100", "plusxl")}
    mh_out = bake_mhwitch(meta, bodies)
    nb_out = bake_nutsbunny(meta, bodies)
    if not APPLY_IN_PLACE:
        verify_roundtrip_integrity(MHWITCH_SRC, mh_out)
        verify_roundtrip_integrity(NUTSBUNNY_SRC, nb_out)


if __name__ == "__main__":
    main()
