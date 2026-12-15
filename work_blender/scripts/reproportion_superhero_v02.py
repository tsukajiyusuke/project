"""Permanent Blender mesh & rig re-proportioning for Superhero_Male_HeadlessNoShorts_v02.fbx.

Re-proportions Superhero_Male_HeadlessNoShorts_v01.fbx cleanly in rest space so:
  - Overall body (everything except hands) is permanently scaled to body_scale = 0.75
    (with object scales strictly (1, 1, 1) for standard Unity Humanoid import).
  - Both hands & all finger bones/geometry are permanently scaled to hand_scale = 0.601
    (matching socket.vmd ExternalTwoHandBreastGrabRig uniform hand length ~12.8cm).
  - The distal forearm (s in [0.35, 1.0] from elbow to wrist) uses a C1 smoothstep radial
    taper from 1.0 down to (hand_scale / body_scale) = 0.801333 so the forearm flows into
    the wrist with zero step, pinch, or skinning tear.
"""
import argparse
import json
import math
import os
import sys
import bpy
from mathutils import Vector


def smoothstep(t: float) -> float:
    t = max(0.0, min(1.0, t))
    return t * t * (3.0 - 2.0 * t)


def collect_descendants(edit_bones, root_name: str) -> set:
    result = set()
    root = edit_bones.get(root_name)
    if root is None:
        return result
    stack = [root]
    while stack:
        b = stack.pop()
        if b.name in result:
            continue
        result.add(b.name)
        for ch in b.children:
            stack.append(ch)
    return result


def parse_args():
    argv = sys.argv[sys.argv.index("--") + 1 :] if "--" in sys.argv else []
    parser = argparse.ArgumentParser(
        description="Re-proportion Humanoid male partner FBX body & hand/forearm taper cleanly in rest space."
    )
    parser.add_argument(
        "--input",
        default="assets_ready/characters/Superhero_Male_HeadlessNoShorts_v01.fbx",
        help="Input FBX path (falls back to unity_project/Assets/GameCharacters/SuperheroMale/Superhero_Male_HeadlessNoShorts_v01.fbx when default is missing).",
    )
    parser.add_argument(
        "--output",
        default="assets_ready/characters/Superhero_Male_HeadlessNoShorts_v02.fbx",
        help="Output FBX path (must not write into assets_raw/ or overwrite --input).",
    )
    parser.add_argument("--body-scale", type=float, default=0.75, help="Overall body uniform rest scale (default: 0.75).")
    parser.add_argument("--hand-scale", type=float, default=0.601, help="Hand & finger uniform rest scale (default: 0.601).")
    parser.add_argument(
        "--taper-start",
        type=float,
        default=0.35,
        help="Forearm radial taper start fraction s in [0.0, 1.0) from elbow to wrist (default: 0.35).",
    )
    return parser.parse_args(argv)


def main():
    args = parse_args()
    body_scale = args.body_scale
    hand_scale = args.hand_scale
    taper_start_s = args.taper_start
    if body_scale <= 0.0 or hand_scale <= 0.0:
        raise ValueError(f"--body-scale ({body_scale}) and --hand-scale ({hand_scale}) must be > 0.")
    if not (0.0 <= taper_start_s < 1.0):
        raise ValueError(f"--taper-start ({taper_start_s}) must satisfy 0.0 <= taper_start < 1.0.")

    rel_hand_scale = hand_scale / body_scale  # 0.801333...

    default_in = "assets_ready/characters/Superhero_Male_HeadlessNoShorts_v01.fbx"
    fbx_in = os.path.abspath(args.input)
    if not os.path.isfile(fbx_in) and args.input == default_in:
        fbx_in = os.path.abspath("unity_project/Assets/GameCharacters/SuperheroMale/Superhero_Male_HeadlessNoShorts_v01.fbx")
    if not os.path.isfile(fbx_in):
        raise FileNotFoundError(f"Input FBX not found: {fbx_in}")

    fbx_out = os.path.abspath(args.output)
    norm_out_parts = [p.lower() for p in os.path.normpath(fbx_out).split(os.sep)]
    if "assets_raw" in norm_out_parts:
        raise ValueError(f"Refusing to write into protected assets_raw/ directory: {fbx_out}")
    if os.path.normcase(os.path.normpath(fbx_in)) == os.path.normcase(os.path.normpath(fbx_out)):
        raise ValueError(f"Refusing to overwrite input FBX in place (--input == --output): {fbx_out}")

    os.makedirs(os.path.dirname(fbx_out), exist_ok=True)

    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=fbx_in)

    arms = [o for o in bpy.data.objects if o.type == "ARMATURE"]
    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    if not arms or not meshes:
        raise RuntimeError(f"Expected Armature and Mesh in {fbx_in}, found arms={len(arms)} meshes={len(meshes)}")

    arm = arms[0]
    body = meshes[0]
    me = body.data

    # Capture original hand length & wrist edge lengths BEFORE editing for verification
    arm_mw = arm.matrix_world.copy()
    arm_inv = arm_mw.inverted()
    body_mw = body.matrix_world.copy()
    body_inv = body_mw.inverted()

    def bone_world_pos(bname, end="head"):
        b = arm.data.bones[bname]
        return arm_mw @ (b.head_local if end == "head" else b.tail_local)

    orig_hand_l = (bone_world_pos("middle_03_l", "tail") - bone_world_pos("hand_l", "head")).length
    orig_hand_r = (bone_world_pos("middle_03_r", "tail") - bone_world_pos("hand_r", "head")).length

    # Measure original mesh height
    orig_zs = [(body_mw @ v.co).z for v in me.vertices]
    orig_height = max(orig_zs) - min(orig_zs)

    # Record scaled-0.75 reference edge lengths in forearm/wrist zone before radial taper
    e_l_orig = bone_world_pos("lowerarm_l", "head")
    w_l_orig = bone_world_pos("hand_l", "head")
    e_r_orig = bone_world_pos("lowerarm_r", "head")
    w_r_orig = bone_world_pos("hand_r", "head")

    # Scaled (0.75) elbow & wrist positions in world space
    e_l = e_l_orig * body_scale
    w_l = w_l_orig * body_scale
    e_r = e_r_orig * body_scale
    w_r = w_r_orig * body_scale

    # --- STEP 1 & 2: Re-proportion Armature EditBones ---
    bpy.ops.object.select_all(action="DESELECT")
    bpy.context.view_layer.objects.active = arm
    arm.select_set(True)
    bpy.ops.object.mode_set(mode="EDIT")
    ebones = arm.data.edit_bones

    left_hand_bones = collect_descendants(ebones, "hand_l")
    right_hand_bones = collect_descendants(ebones, "hand_r")
    if not left_hand_bones or not right_hand_bones:
        raise RuntimeError(f"Failed to locate hand_l / hand_r bone trees: L={len(left_hand_bones)}, R={len(right_hand_bones)}")
    left_arm_bones = collect_descendants(ebones, "lowerarm_l") | left_hand_bones
    right_arm_bones = collect_descendants(ebones, "lowerarm_r") | right_hand_bones

    # Preserve exact bone rolls and snapshot world head/tail BEFORE editing (prevents use_connect double-scaling!)
    saved_rolls = {b.name: b.roll for b in ebones}
    orig_bone_w = {b.name: ((arm_mw @ b.head).copy(), (arm_mw @ b.tail).copy()) for b in ebones}

    # Compute exact target world (head, tail) from snapshots
    target_bone_w = {}
    for bname, (h0, t0) in orig_bone_w.items():
        h1 = h0 * body_scale
        t1 = t0 * body_scale
        if bname in left_hand_bones:
            h1 = w_l + (h1 - w_l) * rel_hand_scale
            t1 = w_l + (t1 - w_l) * rel_hand_scale
        elif bname in right_hand_bones:
            h1 = w_r + (h1 - w_r) * rel_hand_scale
            t1 = w_r + (t1 - w_r) * rel_hand_scale
        target_bone_w[bname] = (h1, t1)

    # Apply in topological order (parents before children) with use_connect temporarily preserved cleanly
    def depth(b):
        d = 0
        p = b.parent
        while p is not None:
            d += 1
            p = p.parent
        return d

    for b in sorted(list(ebones), key=depth):
        h_w, t_w = target_bone_w[b.name]
        b.head = arm_inv @ h_w
        b.tail = arm_inv @ t_w

    # Restore bone rolls
    for b in ebones:
        b.roll = saved_rolls[b.name]

    bpy.ops.object.mode_set(mode="OBJECT")

    # --- STEP 3: Re-proportion Mesh Vertices with C1 Smooth Forearm-to-Wrist Taper ---
    # Collect vertex group indices for lowerarm+hand+finger trees so A-pose inputs never catch thigh/hip vertices
    arm_l_vg_ids = {body.vertex_groups[n].index for n in left_arm_bones if n in body.vertex_groups}
    arm_r_vg_ids = {body.vertex_groups[n].index for n in right_arm_bones if n in body.vertex_groups}

    axis_l = w_l - e_l
    len_l = axis_l.length
    dir_l = axis_l / len_l

    axis_r = w_r - e_r
    len_r = axis_r.length
    dir_r = axis_r / len_r

    # Store uniformly-0.75-scaled world positions first to compute wrist edge deformation ratio
    pos_uniform_75 = [None] * len(me.vertices)
    pos_final_w = [None] * len(me.vertices)
    tapered_vert_count = 0
    hand_vert_count = 0

    for i, v in enumerate(me.vertices):
        p = (body_mw @ v.co) * body_scale
        pos_uniform_75[i] = p.copy()

        # Check Left forearm/hand (dir_l points toward -X)
        handled = False
        for (e_pt, w_pt, d_vec, seg_len, vg_ids) in (
            (e_l, w_l, dir_l, len_l, arm_l_vg_ids),
            (e_r, w_r, dir_r, len_r, arm_r_vg_ids),
        ):
            if vg_ids and not any(g.group in vg_ids and g.weight > 1e-4 for g in v.groups):
                continue
            rel = p - e_pt
            proj = rel.dot(d_vec)
            s = proj / seg_len
            if s < taper_start_s:
                continue
            axis_pt = e_pt + d_vec * proj
            radial = p - axis_pt
            # Only affect vertices actually belonging to this arm/hand cylinder (generous radius 0.16m)
            if radial.length > 0.16:
                continue

            if s >= 1.0:
                # Strictly on hand / fingers: rigid uniform scale around wrist center W
                p_new = w_pt + (p - w_pt) * rel_hand_scale
                hand_vert_count += 1
            else:
                # Forearm taper zone s in [taper_start_s, 1.0]: smooth C1 radial taper from 1.0 -> rel_hand_scale
                u = smoothstep((s - taper_start_s) / (1.0 - taper_start_s))
                rad_scale = 1.0 + (rel_hand_scale - 1.0) * u
                p_new = axis_pt + radial * rad_scale
                tapered_vert_count += 1

            pos_final_w[i] = p_new
            handled = True
            break

        if not handled:
            pos_final_w[i] = p

    # Ground exact min_z = 0.0000m across both Mesh and Armature
    min_z = min(p.z for p in pos_final_w)
    if abs(min_z) > 1e-6:
        z_fix = Vector((0.0, 0.0, -min_z))
        for i in range(len(pos_final_w)):
            pos_final_w[i] = pos_final_w[i] + z_fix
        bpy.ops.object.select_all(action="DESELECT")
        bpy.context.view_layer.objects.active = arm
        arm.select_set(True)
        bpy.ops.object.mode_set(mode="EDIT")
        for b in arm.data.edit_bones:
            b.head = arm_inv @ ((arm_mw @ b.head) + z_fix)
            b.tail = arm_inv @ ((arm_mw @ b.tail) + z_fix)
        bpy.ops.object.mode_set(mode="OBJECT")

    # Apply final vertex positions to mesh
    for i, v in enumerate(me.vertices):
        v.co = body_inv @ pos_final_w[i]
    me.update()

    # Measure edge length ratio in the forearm-wrist taper region to verify zero pinching/tearing
    min_edge_ratio = 999.0
    max_edge_ratio = 0.0
    for edge in me.edges:
        i0, i1 = edge.vertices[0], edge.vertices[1]
        # Check if edge touches the wrist taper band
        p0 = pos_uniform_75[i0]
        p1 = pos_uniform_75[i1]
        in_band = False
        for (e_pt, d_vec, seg_len) in ((e_l, dir_l, len_l), (e_r, dir_r, len_r)):
            s0 = (p0 - e_pt).dot(d_vec) / seg_len
            s1 = (p1 - e_pt).dot(d_vec) / seg_len
            if (taper_start_s <= s0 <= 1.05 or taper_start_s <= s1 <= 1.05):
                if (p0 - (e_pt + d_vec * (s0 * seg_len))).length < 0.14:
                    in_band = True
                    break
        if in_band:
            l_before = (p1 - p0).length
            l_after = (pos_final_w[i1] - pos_final_w[i0]).length
            if l_before > 1e-5:
                ratio = l_after / l_before
                min_edge_ratio = min(min_edge_ratio, ratio)
                max_edge_ratio = max(max_edge_ratio, ratio)

    # Measure final verification metrics
    new_hand_l = (bone_world_pos("middle_03_l", "tail") - bone_world_pos("hand_l", "head")).length
    new_hand_r = (bone_world_pos("middle_03_r", "tail") - bone_world_pos("hand_r", "head")).length
    bmin = Vector((1e9, 1e9, 1e9))
    bmax = Vector((-1e9, -1e9, -1e9))
    for v in me.vertices:
        wp = body_mw @ v.co
        bmin.x = min(bmin.x, wp.x); bmin.y = min(bmin.y, wp.y); bmin.z = min(bmin.z, wp.z)
        bmax.x = max(bmax.x, wp.x); bmax.y = max(bmax.y, wp.y); bmax.z = max(bmax.z, wp.z)

    # Export clean Unity FBX (same exact flags as edit_superhero_headless_noshorts.py)
    bpy.ops.object.select_all(action="DESELECT")
    arm.select_set(True)
    body.select_set(True)
    bpy.context.view_layer.objects.active = arm

    bpy.ops.export_scene.fbx(
        filepath=fbx_out,
        use_selection=True,
        object_types={"ARMATURE", "MESH"},
        bake_anim=False,
        add_leaf_bones=False,
        apply_unit_scale=True,
        path_mode="RELATIVE",
    )

    res = {
        "status": "ok",
        "fbx_in": fbx_in,
        "fbx_out": fbx_out,
        "body_scale": body_scale,
        "hand_scale": hand_scale,
        "rel_hand_scale": round(rel_hand_scale, 4),
        "orig_height_m": round(orig_height, 4),
        "new_height_m": round(bmax.z - bmin.z, 4),
        "orig_hand_len_m": [round(orig_hand_l, 4), round(orig_hand_r, 4)],
        "new_hand_len_m": [round(new_hand_l, 4), round(new_hand_r, 4)],
        "tapered_verts": tapered_vert_count,
        "hand_verts": hand_vert_count,
        "wrist_edge_ratio": [round(min_edge_ratio, 3), round(max_edge_ratio, 3)],
        "min_foot_z": round(bmin.z, 5),
        "bounds_min": [round(v, 4) for v in bmin],
        "bounds_max": [round(v, 4) for v in bmax],
        "verts": len(me.vertices),
        "polys": len(me.polygons),
        "bones": len(arm.data.bones),
        "file_size_bytes": os.path.getsize(fbx_out),
    }
    print("RESULT_JSON:" + json.dumps(res, ensure_ascii=False))


if __name__ == "__main__":
    main()
