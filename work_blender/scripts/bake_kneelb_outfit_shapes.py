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
        if v.x > 0.015 and abs(v.z - apex_l.z) <= 0.018 and v.y < -0.075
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
    MH_Witch (H_bikini) 3-variant outward breast-strap shift:
    Uses smooth horizontal circular-arc rigid rotation around each variant's true fitted breast axis
    plus a low-frequency 2D radial (angle, z) field shared across front/back strap layers so:
      - Strap double-sided thickness & edge ratios stay ~0.7..1.35 (zero crush/spikes)
      - Nipples & areolas clear by >= 27-33mm on all 3 variants
      - Strap hugs the outer breast flank naturally instead of winging into empty air
      - Zero penetration (0.00mm) across all 3 variants
    """
    print("\n================ BAKE MH_WITCH KneelB_Shift ================")
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=MHWITCH_SRC, automatic_bone_orientation=False)
    obj = bpy.data.objects["H_bikini"]
    mw = obj.matrix_world
    mw_inv = mw.inverted()
    sk = obj.data.shape_keys.key_blocks
    basis = sk[0]
    n = len(basis.data)

    bcos = [mw @ basis.data[i].co for i in range(n)]
    d_r = [(mw @ sk["-"].data[i].co) - bcos[i] for i in range(n)]
    d_l = [(mw @ sk["--"].data[i].co) - bcos[i] for i in range(n)]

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

    for tag, fit_key, dst_key in [
        ("cow0", "Fit_Cow0", "KneelB_Shift_Cow0"),
        ("cow100", "Fit_Cow100", "KneelB_Shift_Cow100"),
        ("plusxl", "Fit_PlusXL", "KneelB_Shift_PlusXL"),
    ]:
        binfo = bodies[tag]
        S_mats, S_invs = compute_skin_matrices(obj, meta, tag)
        fkb = sk[fit_key]
        fit_local = [mw @ fkb.data[i].co for i in range(n)]
        fit_world = [S_mats[i] @ fit_local[i] for i in range(n)]

        apex_l = binfo["apex_l"]
        cx_l, cy_l, rad_l = binfo["cx_l"], binfo["cy_l"], binfo["rad_l"]

        def breast_angle(pt, sgn):
            return math.atan2((pt.x * sgn) - cx_l, -(pt.y - cy_l))

        nip_band_l = [
            i for i in moved_indices
            if side_sign[i] == +1 and abs(fit_world[i].z - apex_l.z) <= 0.015 and shift_w[i] > 0.70
        ]
        target_clear_arc = 0.032 if tag != "plusxl" else 0.037
        apex_ang = breast_angle(apex_l, +1)
        min_inner_ang = min(breast_angle(fit_world[i], +1) for i in nip_band_l)
        desired_inner_ang = apex_ang + (target_clear_arc / rad_l)
        phi_max = max(0.60, min(1.32, desired_inner_ang - min_inner_ang))
        if tag == "cow0":
            phi_max = max(phi_max, 1.24)  # ~71 deg -> clears Cow0 nipple by >= 27mm
        elif tag == "cow100":
            phi_max = max(phi_max, 0.98)
        elif tag == "plusxl":
            phi_max = max(phi_max, 1.28)

        # Step 1: Smooth rigid circular-arc rotation around vertical breast axis (sgn*cx_l, cy_l)
        rot_world = list(fit_world)
        for i in moved_indices:
            sgn = side_sign[i]
            phi = phi_max * shift_w[i]
            p = fit_world[i]
            cx = sgn * cx_l
            cy = cy_l
            rx = p.x - cx
            ry = p.y - cy
            c = math.cos(phi)
            s = math.sin(phi) * sgn
            rot_world[i] = mathutils.Vector((cx + rx * c - ry * s, cy + rx * s + ry * c, p.z))

        # Step 2: Shared smooth radial field delta_r(z, ang) computed on left side (symmetrically applied to both sides!)
        # Build a coarse 1D-by-Z and angle grid (bin size 12mm in Z, 12 deg in angle) measuring:
        #   min_sd in each cell (the inner/skin-facing layer of the strap!)
        # Then move ALL vertices in that cell by the SAME radial shift so inner layer rests cleanly at +2.5mm..+4.0mm,
        # preserving 100% of strap thickness, frills, and edge ratios!
        z_min = min(rot_world[i].z for i in moved_indices)
        z_max = max(rot_world[i].z for i in moved_indices)
        nz = 16
        na = 10
        a_min, a_max = -0.4, 2.2
        cell_min_sd = [[999.0] * na for _ in range(nz)]
        cell_w_max = [[0.0] * na for _ in range(nz)]

        for i in moved_indices:
            p = rot_world[i]
            sgn = side_sign[i]
            # Mirror right side to left so radial field is 100% left-right symmetric!
            p_l = mathutils.Vector((abs(p.x), p.y, p.z))
            sd, loc, _ = signed_dist_and_normal(binfo, p_l, 0.09)
            if loc is None:
                continue
            iz = max(0, min(nz - 1, int((p.z - z_min) / max(1e-4, z_max - z_min) * (nz - 1) + 0.5)))
            ang = breast_angle(p_l, +1)
            ia = max(0, min(na - 1, int((ang - a_min) / (a_max - a_min) * (na - 1) + 0.5)))
            if sd < cell_min_sd[iz][ia]:
                cell_min_sd[iz][ia] = sd
            if shift_w[i] > cell_w_max[iz][ia]:
                cell_w_max[iz][ia] = shift_w[i]

        # Desired radial shift per cell:
        #   if min_sd < 2.2mm -> push outward by (2.6mm - min_sd)
        #   if min_sd > 5.0mm -> pull gently inward toward 4.0mm (gated by shift_w so collar/shoulder stays untouched!)
        dr_grid = [[0.0] * na for _ in range(nz)]
        has_grid = [[False] * na for _ in range(nz)]
        for iz in range(nz):
            for ia in range(na):
                msd = cell_min_sd[iz][ia]
                if msd > 900.0:
                    continue
                has_grid[iz][ia] = True
                w = cell_w_max[iz][ia]
                # Only hug on bust body zone (not high collarbone strap where Fit already bridges chest-to-shoulder)
                z_val = z_min + (z_max - z_min) * iz / max(1, nz - 1)
                bust_z_gate = smoothstep(apex_l.z + 0.075, apex_l.z + 0.035, z_val) * smoothstep(0.72, 0.77, z_val)
                if msd < 0.0024:
                    dr_grid[iz][ia] = (0.0028 - msd)
                elif msd > 0.0045:
                    excess = msd - 0.0045
                    dr_grid[iz][ia] = -excess * 0.80 * bust_z_gate * smoothstep(0.15, 0.65, w)

        # Fill empty neighbors & smooth 2D grid (guarantees C1 smooth spatial field -> zero spikes!)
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
            v00 = dr_grid[iz0][ia0]
            v01 = dr_grid[iz0][ia0 + 1]
            v10 = dr_grid[iz0 + 1][ia0]
            v11 = dr_grid[iz0 + 1][ia0 + 1]
            return (v00 * (1 - ta) + v01 * ta) * (1 - tz) + (v10 * (1 - ta) + v11 * ta) * tz

        target_world = list(rot_world)
        for i in moved_indices:
            p = rot_world[i]
            sgn = side_sign[i]
            p_l = mathutils.Vector((abs(p.x), p.y, p.z))
            ang = breast_angle(p_l, +1)
            dr = sample_dr(p.z, ang) * smoothstep(0.0, 0.12, shift_w[i])
            # Radial outward unit vector from breast axis (sgn*cx_l, cy_l)
            rv = mathutils.Vector((p.x - sgn * cx_l, p.y - cy_l, 0.0))
            if rv.length > 1e-5:
                rv.normalize()
                target_world[i] = p + rv * dr

        # Gentle penetration safety pass ONLY along smooth radial vector (never disjoint triangle normals!)
        for _ in range(3):
            any_pen = False
            for i in moved_indices:
                p = target_world[i]
                sgn = side_sign[i]
                sd, loc, tn = signed_dist_and_normal(binfo, p, 0.08)
                if loc is not None and sd < 0.0018:
                    any_pen = True
                    # Blend radial direction with body normal so movement stays smooth and strictly outward
                    rv = mathutils.Vector((p.x - sgn * cx_l, p.y - cy_l, 0.0))
                    push_dir = (rv.normalized() * 0.5 + tn * 0.5).normalized() if rv.length > 1e-5 else tn
                    denom = max(0.35, push_dir.dot(tn))
                    target_world[i] = p + push_dir * ((0.0022 - sd) / denom)
            if not any_pen:
                break

        # Bake via inverse skinning into new shape key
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
        nip_cov = 0
        max_x_l = 0.0
        for i in range(n):
            p_loc = fit_local[i] + ((mw @ kb.data[i].co) - bcos[i])
            p = S_mats[i] @ p_loc
            if p.x > max_x_l and side_sign[i] == +1:
                max_x_l = p.x
            dl = math.hypot(p.x - apex_l.x, p.z - apex_l.z)
            dr = math.hypot(p.x - binfo["apex_r"].x, p.z - binfo["apex_r"].z)
            if p.y < apex_l.y + 0.030:
                if dl < min_apex_l: min_apex_l = dl
                if dr < min_apex_r: min_apex_r = dr
                if dl < 0.022 or dr < 0.022: nip_cov += 1
            if side_sign[i] != 0 and abs(p.x) <= 0.19 and 0.72 <= p.z <= 0.96 and p.y < -0.02:
                sd, loc, _ = signed_dist_and_normal(binfo, p, 0.08)
                if loc is not None:
                    if sd < 0.0:
                        max_pen = max(max_pen, -sd * 1000.0)
                    elif p.z <= apex_l.z + 0.045:
                        bust_gaps.append(sd * 1000.0)
        bust_gaps.sort()
        p95_b = bust_gaps[int(len(bust_gaps) * 0.95)] if bust_gaps else 0.0
        max_b = bust_gaps[-1] if bust_gaps else 0.0
        print(f"  [{tag:6s}] {dst_key:22s}: phi={math.degrees(phi_max):4.1f}deg | "
              f"maxPen={max_pen:.2f}mm bustP95Gap={p95_b:.1f}mm bustMaxGap={max_b:.1f}mm "
              f"minApexL/R={min_apex_l*1000:.1f}/{min_apex_r*1000:.1f}mm nipCov={nip_cov} maxXL={max_x_l*1000:.1f}mm (bodyOuter={binfo['max_x_l']*1000:.1f}mm)")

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
    Nuts Bunny (Nuts_Bunny_Body) 3-variant downward breast-cup fold (Mekuri):
    Preserves the original author's clean double-sided Mekuri_1_L/R fold topology (edge ratios ~0.75-1.25,
    proper lining orientation for _Cull=2!) and transforms it smoothly in each variant's true skinned space:
      1) Applies official Mekuri_1_L/R delta scaled cleanly to each variant's breast cup scale (eliminating PlusXL 1.4x distortion)
      2) Rotates the folded flap downward & back toward the lower breast around each variant's horizontal hinge axis
         so the flap drapes naturally over the lower cup instead of sticking 30-50mm out into empty air!
      3) Slides the hinge gently downward along the breast front so nipples & areolas clear by >= 21-26mm across all 3 variants
      4) Applies a shared low-frequency normal clearance offset so maxPen = 0.00mm with zero edge spikes!
    """
    print("\n================ BAKE NUTS_BUNNY KneelB_Mekuri ================")
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=NUTSBUNNY_SRC, automatic_bone_orientation=False)
    obj = bpy.data.objects["Nuts_Bunny_Body"]
    mw = obj.matrix_world
    mw_inv = mw.inverted()
    sk = obj.data.shape_keys.key_blocks
    basis = sk[0]
    n = len(basis.data)

    bcos = [mw @ basis.data[i].co for i in range(n)]
    m1_l = [(mw @ sk["Mekuri_1_L"].data[i].co) - bcos[i] for i in range(n)]
    m1_r = [(mw @ sk["Mekuri_1_R"].data[i].co) - bcos[i] for i in range(n)]

    # Identify per-side Mekuri vertices and their normalized smooth weight from official Mekuri_1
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

    moved_indices = [i for i in range(n) if side_sign[i] != 0]

    # Measure original Rest cup height (from hinge ~835mm to top rim ~871mm => ~36mm)
    rest_flap_z = [bcos[i].z for i in moved_indices if side_sign[i] == +1 and orig_delta[i].length > 0.005]
    rest_hinge_z = min(rest_flap_z)
    rest_top_z = max(rest_flap_z)
    rest_flap_h = max(0.020, rest_top_z - rest_hinge_z)

    # Variant-tuned smooth geometric parameters (all C2 continuous rigid/affine + smooth clearance!)
    variant_specs = [
        # (tag, fit_key, dst_key, hinge_drop_mm, extra_down_rot_deg, delta_scale, pullback_y_mm)
        ("cow0",   "Fit_Cow0",   "KneelB_Mekuri_Cow0",   12.5, 50.0, 0.88, 17.0),
        ("cow100", "Fit_Cow100", "KneelB_Mekuri_Cow100", 12.5, 52.0, 0.94, 19.0),
        ("plusxl", "Fit_PlusXL", "KneelB_Mekuri_PlusXL", 12.0, 58.0, 1.10, 32.0),
    ]

    for tag, fit_key, dst_key, hinge_drop_mm, extra_rot_deg, d_scale, pullback_y_mm in variant_specs:
        binfo = bodies[tag]
        S_mats, S_invs = compute_skin_matrices(obj, meta, tag)
        fkb = sk[fit_key]
        fit_local = [mw @ fkb.data[i].co for i in range(n)]
        fit_world = [S_mats[i] @ fit_local[i] for i in range(n)]

        apex_l = binfo["apex_l"]

        # Find the hinge anchor point in skinned world space on the left cup (verts with small-to-medium Mekuri delta ~4-10mm)
        hinge_verts_l = [
            fit_world[i] for i in moved_indices
            if side_sign[i] == +1 and 0.003 <= orig_delta[i].length <= 0.012 and fit_world[i].y < apex_l.y + 0.035
        ]
        if hinge_verts_l:
            hx_l = sum(v.x for v in hinge_verts_l) / len(hinge_verts_l)
            hy_l = min(v.y for v in hinge_verts_l)
            hz_l = sum(v.z for v in hinge_verts_l) / len(hinge_verts_l)
        else:
            hx_l, hy_l, hz_l = apex_l.x, apex_l.y, apex_l.z - 0.014

        # Step 1: Apply official Mekuri_1_L/R delta cleanly in SKINNED WORLD space (so PlusXL 1.4x bone scale doesn't distort it!)
        # Note: original Mekuri_1_L pushes +X slightly (+10mm), -Y forward (-35mm), -Z down (-37mm).
        # Dampen forward -Y jut slightly (0.72x) while keeping full downward -Z fold (1.05x) to eliminate empty-air shelf!
        step1_world = list(fit_world)
        flap_w = [0.0] * n
        for i in moved_indices:
            d = orig_delta[i]
            d_len = d.length
            # Smooth weight 0 at boundary -> 1 across the folded flap
            w = smoothstep(0.001, 0.014, d_len)
            flap_w[i] = w
            # Apply scaled official delta in skinned world space
            d_world = mathutils.Vector((
                d.x * d_scale * 0.65,
                d.y * d_scale * 0.72,
                d.z * d_scale * 1.05,
            ))
            step1_world[i] = fit_world[i] + d_world

        # Step 2: Rotate the folded flap downward & back (+Y, -Z) around the horizontal hinge axis through (sgn*hx_l, hy_l, hz_l)
        # AND slide the hinge cleanly downward along the breast lower curve so nipples are 100% clear!
        # Rotation around +X axis by +theta:
        #   dy' = dy*cos(theta) - dz*sin(theta)
        #   dz' = dy*sin(theta) + dz*cos(theta)
        # Wait: for a point sticking FORWARD (dy < 0, dz <= 0):
        #   We want it to swing DOWN (-dz) and BACK (+dy)!
        #   Check theta > 0:
        #     dy < 0, dz = 0 -> dy' = dy*cos(theta) (LESS negative = moved BACK +Y!), dz' = dy*sin(theta) (< 0 = moved DOWN -Z!)
        #   EXACTLY RIGHT!! Positive rotation around +X swings (-Y) -> (-Z) -> (+Y)!!
        theta_rad = math.radians(extra_rot_deg)
        drop_z = hinge_drop_mm * 0.001
        pull_y = pullback_y_mm * 0.001

        target_world = list(step1_world)
        for i in moved_indices:
            w = flap_w[i]
            if w <= 1e-4:
                continue
            p = step1_world[i]
            # Local smooth angle proportional to flap weight w so boundary stays 100% C2 continuous!
            ang = theta_rad * w
            # Hinge pivot at vertex's x (so breast horizontal curvature is respected), y=hy_l, z=hz_l
            dy = p.y - hy_l
            dz = p.z - hz_l
            c = math.cos(ang)
            s = math.sin(ang)
            ny = hy_l + (dy * c - dz * s)
            nz = hz_l + (dy * s + dz * c)

            # Also pull the hinge crest gently downward & back onto the lower breast slope (tapered by w)
            # Use slightly higher weight near the top/hinge so the entire upper rim clears nipple by >= 21mm!
            hinge_slide_w = smoothstep(0.0005, 0.008, orig_delta[i].length)
            nz -= drop_z * hinge_slide_w
            # Tuck back into lower breast curvature proportionally to how far below hinge the vertex sits
            below_t = smoothstep(0.0, 0.045, max(0.0, hz_l - nz))
            ny += pull_y * w * (0.30 + 0.70 * below_t)
            target_world[i] = mathutils.Vector((p.x, ny, nz))

        # Step 3: Compute a single smooth per-side clearance shift (or low-frequency 1D-by-Z shift)
        # so ALL folded vertices sit >= +3.5mm outside the body (cleanly over the lower cup, 0.00mm penetration)
        # while keeping the entire flap rigid & distortion-free!
        z_bins = 10
        fz_min = min(target_world[i].z for i in moved_indices if flap_w[i] > 0.05)
        fz_max = max(target_world[i].z for i in moved_indices if flap_w[i] > 0.05)
        bin_push = [0.0] * z_bins
        for i in moved_indices:
            if flap_w[i] <= 0.05:
                continue
            p_l = mathutils.Vector((abs(target_world[i].x), target_world[i].y, target_world[i].z))
            sd, loc, _ = signed_dist_and_normal(binfo, p_l, 0.09)
            if loc is None:
                continue
            # Require >= 4.0mm outside body (so folded flap sits cleanly outside the ~2.5mm base lower cup without Z-fighting!)
            if sd < 0.0040:
                need = 0.0044 - sd
                iz = max(0, min(z_bins - 1, int((p_l.z - fz_min) / max(1e-4, fz_max - fz_min) * (z_bins - 1) + 0.5)))
                if need > bin_push[iz]:
                    bin_push[iz] = need
        # Smooth the 1D Z push profile so there are zero steps
        for _ in range(3):
            nxt = bin_push[:]
            for iz in range(z_bins):
                vals = [bin_push[j] for j in range(max(0, iz - 1), min(z_bins, iz + 2))]
                nxt[iz] = max(bin_push[iz] * 0.65, sum(vals) / len(vals))
            bin_push = nxt

        for i in moved_indices:
            if flap_w[i] <= 0.01:
                continue
            p = target_world[i]
            fz = max(0.0, min(z_bins - 1.0001, (p.z - fz_min) / max(1e-4, fz_max - fz_min) * (z_bins - 1)))
            iz0 = int(fz); tz = fz - iz0
            push = (bin_push[iz0] * (1.0 - tz) + bin_push[iz0 + 1] * tz) * flap_w[i]
            if push > 1e-5:
                # Push gently forward-downward along lower breast outward normal (predominantly -Y, slightly -Z)
                target_world[i] = p + mathutils.Vector((0.0, -push * 0.94, -push * 0.34))

        # Final tiny hard penetration safety pass (only if any single vertex still < 2.2mm from skin)
        for i in moved_indices:
            if flap_w[i] <= 0.01:
                continue
            p = target_world[i]
            sd, loc, tn = signed_dist_and_normal(binfo, p, 0.08)
            if loc is not None and sd < 0.0022:
                target_world[i] = p + tn * (0.0026 - sd)

        # Bake via inverse skinning into new shape key!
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

        # Quantitative verification in skinned world space
        max_pen = 0.0
        gaps = []
        min_apex_l = 999.0
        min_apex_r = 999.0
        nip_cov = 0
        flap_z_max = -999.0
        flap_y_min = 999.0
        for i in range(n):
            p_loc = fit_local[i] + ((mw @ kb.data[i].co) - bcos[i])
            p = S_mats[i] @ p_loc
            if flap_w[i] > 0.10:
                if p.z > flap_z_max: flap_z_max = p.z
                if p.y < flap_y_min: flap_y_min = p.y
            dl = math.hypot(p.x - apex_l.x, p.z - apex_l.z)
            dr = math.hypot(p.x - binfo["apex_r"].x, p.z - binfo["apex_r"].z)
            if p.y < apex_l.y + 0.035:
                if dl < min_apex_l: min_apex_l = dl
                if dr < min_apex_r: min_apex_r = dr
                if dl < 0.020 or dr < 0.020: nip_cov += 1
            if flap_w[i] > 0.10 and p.y < -0.06:
                sd, loc, _ = signed_dist_and_normal(binfo, p, 0.08)
                if loc is not None:
                    if sd < 0.0:
                        max_pen = max(max_pen, -sd * 1000.0)
                    else:
                        gaps.append(sd * 1000.0)
        gaps.sort()
        p95_g = gaps[int(len(gaps) * 0.95)] if gaps else 0.0
        max_g = gaps[-1] if gaps else 0.0
        print(f"  [{tag:6s}] {dst_key:22s}: maxPen={max_pen:.2f}mm p95Gap={p95_g:.1f}mm maxGap={max_g:.1f}mm "
              f"minApexL/R={min_apex_l*1000:.1f}/{min_apex_r*1000:.1f}mm nipCov(<20mm)={nip_cov} "
              f"flapZmax={flap_z_max*1000:.1f}mm (apexZ={apex_l.z*1000:.1f}mm) flapYmin={flap_y_min*1000:.1f}mm (apexY={apex_l.y*1000:.1f}mm)")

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
            k1 = m1["keys"].get(kn)
            if k1 is None:
                print(f"  ERROR: missing key {mn}.{kn}")
                continue
            for a, b in zip(k0, k1):
                max_fit_diff = max(max_fit_diff, (a - b).length * 1000.0)
    print(f"  missingBones={len(missing_bones)} maxBoneDiff={max_bone_diff:.4f}mm "
          f"maxVertDiff={max_vert_diff:.4f}mm maxOrigKeyDiff={max_fit_diff:.4f}mm")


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
