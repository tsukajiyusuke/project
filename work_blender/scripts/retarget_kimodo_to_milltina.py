"""
Deterministic Blender headless (bpy) script to retarget Kimodo SOMA BVH motions
onto Milltina_kisekae.fbx, apply 3-second trim & seamless loop, grounding (Z=0.0),
numeric verification, Unity FBX export, and Workbench preview MP4 rendering.
"""

import json
import math
import os
import sys
import bpy
from mathutils import Matrix, Quaternion, Vector


# Core Kimodo SOMA -> Milltina bone mapping (parent-before-child topological order)
BONE_MAP = [
    ("Hips", "Hips"),
    ("Spine1", "Spine"),
    ("Chest", "Chest"),
    ("Neck1", "Neck"),
    ("Head", "Head"),
    ("LeftShoulder", "Shoulder_L"),
    ("LeftArm", "Upper_arm_L"),
    ("LeftForeArm", "Lower_arm_L"),
    ("LeftHand", "Hand_L"),
    ("LeftHandThumb1", "Thumb Proximal_L"),
    ("LeftHandThumb2", "Thumb Intermediate_L"),
    ("LeftHandThumb3", "Thumb Distal_L"),
    ("LeftHandIndex1", "Index Proximal_L"),
    ("LeftHandIndex2", "Index Intermediate_L"),
    ("LeftHandIndex3", "Index Distal_L"),
    ("LeftHandMiddle1", "Middle Proximal_L"),
    ("LeftHandMiddle2", "Middle Intermediate_L"),
    ("LeftHandMiddle3", "Middle Distal_L"),
    ("LeftHandRing1", "Ring Proximal_L"),
    ("LeftHandRing2", "Ring Intermediate_L"),
    ("LeftHandRing3", "Ring Distal_L"),
    ("RightShoulder", "Shoulder_R"),
    ("RightArm", "Upper_arm_R"),
    ("RightForeArm", "Lower_arm_R"),
    ("RightHand", "Hand_R"),
    ("RightHandThumb1", "Thumb Proximal_R"),
    ("RightHandThumb2", "Thumb Intermediate_R"),
    ("RightHandThumb3", "Thumb Distal_R"),
    ("RightHandIndex1", "Index Proximal_R"),
    ("RightHandIndex2", "Index Intermediate_R"),
    ("RightHandIndex3", "Index Distal_R"),
    ("RightHandMiddle1", "Middle Proximal_R"),
    ("RightHandMiddle2", "Middle Intermediate_R"),
    ("RightHandMiddle3", "Middle Distal_R"),
    ("RightHandRing1", "Ring Proximal_R"),
    ("RightHandRing2", "Ring Intermediate_R"),
    ("RightHandRing3", "Ring Distal_R"),
    ("LeftLeg", "Upper_leg_L"),
    ("LeftShin", "lower_leg_L"),
    ("LeftFoot", "Foot_L"),
    ("LeftToeBase", "Toe_L"),
    ("RightLeg", "Upper_leg_R"),
    ("RightShin", "lower_leg_R"),
    ("RightFoot", "Foot_R"),
    ("RightToeBase", "Toe_R"),
]


def parse_args():
    argv = sys.argv
    if "--" in argv:
        argv = argv[argv.index("--") + 1 :]
    else:
        argv = []
    opts = {
        "bvh": "",
        "character_fbx": r"D:\vr-workspace\project\unity_project\Assets\GameCharacters\Milltina\Milltina_kisekae.fbx",
        "tex_dir": r"D:\vr-workspace\project\unity_project\Assets\GameCharacters\Milltina\Materials\Texture",
        "out_fbx": "",
        "out_mp4": "",
        "mode": "pingpong",  # "pingpong" or "trim_loop"
        "src_start": 95,
        "src_end": 140,
        "out_frames": 90,
        "fps": 30,
        "blend_frames": 10,
        "verify_only": False,
        "action_name": "grind_v01",
    }
    i = 0
    while i < len(argv):
        a = argv[i]
        if a == "--bvh" and i + 1 < len(argv):
            opts["bvh"] = argv[i + 1]; i += 2
        elif a == "--character-fbx" and i + 1 < len(argv):
            opts["character_fbx"] = argv[i + 1]; i += 2
        elif a == "--tex-dir" and i + 1 < len(argv):
            opts["tex_dir"] = argv[i + 1]; i += 2
        elif a == "--out-fbx" and i + 1 < len(argv):
            opts["out_fbx"] = argv[i + 1]; i += 2
        elif a == "--out-mp4" and i + 1 < len(argv):
            opts["out_mp4"] = argv[i + 1]; i += 2
        elif a == "--mode" and i + 1 < len(argv):
            opts["mode"] = argv[i + 1]; i += 2
        elif a == "--src-start" and i + 1 < len(argv):
            opts["src_start"] = int(argv[i + 1]); i += 2
        elif a == "--src-end" and i + 1 < len(argv):
            opts["src_end"] = int(argv[i + 1]); i += 2
        elif a == "--out-frames" and i + 1 < len(argv):
            opts["out_frames"] = int(argv[i + 1]); i += 2
        elif a == "--fps" and i + 1 < len(argv):
            opts["fps"] = int(argv[i + 1]); i += 2
        elif a == "--blend-frames" and i + 1 < len(argv):
            opts["blend_frames"] = int(argv[i + 1]); i += 2
        elif a == "--action-name" and i + 1 < len(argv):
            opts["action_name"] = argv[i + 1]; i += 2
        elif a == "--verify-only":
            opts["verify_only"] = True; i += 1
        else:
            i += 1
    return opts


def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def relink_milltina_textures(tex_dir):
    if not tex_dir or not os.path.isdir(tex_dir):
        return 0
    tex_map = {}
    for fn in os.listdir(tex_dir):
        fp = os.path.join(tex_dir, fn)
        if os.path.isfile(fp):
            tex_map[fn.lower()] = fp

    # Heuristic mapping from material name -> diffuse png
    mat_rules = [
        ("face", "milltina_face.png"),
        ("eye", "milltina_face.png"),
        ("hair", "milltina_hair.png"),
        ("body", "milltina_body.png"),
        ("skin", "milltina_body.png"),
        ("bra", "milltina_costume.png"),
        ("pant", "milltina_costume.png"),
        ("cloth", "milltina_costume.png"),
        ("costume", "milltina_costume.png"),
        ("ribbon", "milltina_costume.png"),
        ("cow", "milltina_body.png"),
    ]
    relinked = 0
    for mat in bpy.data.materials:
        mat.use_nodes = True
        nt = mat.node_tree
        if not nt:
            continue
        # Check if an image node already has a valid image
        existing_img = None
        for node in nt.nodes:
            if node.type == "TEX_IMAGE" and node.image:
                bn = os.path.basename(node.image.filepath).lower()
                if bn in tex_map:
                    node.image.filepath = tex_map[bn]
                    try:
                        node.image.reload()
                    except Exception:
                        pass
                    existing_img = node.image
                    relinked += 1
        if existing_img is None:
            mlow = mat.name.lower()
            chosen = None
            for kw, fn in mat_rules:
                if kw in mlow and fn in tex_map:
                    chosen = tex_map[fn]
                    break
            if chosen:
                img = bpy.data.images.load(chosen, check_existing=True)
                bsdf = next((n for n in nt.nodes if n.type == "BSDF_PRINCIPLED"), None)
                if bsdf is None:
                    bsdf = nt.nodes.new("ShaderNodeBsdfPrincipled")
                tex_node = nt.nodes.new("ShaderNodeTexImage")
                tex_node.image = img
                nt.links.new(tex_node.outputs["Color"], bsdf.inputs["Base Color"])
                relinked += 1
    return relinked


def build_source_frame_schedule(mode, src_start, src_end, out_frames):
    """Return list of fractional source frames (1-based Blender frames) of length out_frames + 1
    where schedule[0] == schedule[-1] for exact closed-loop continuity."""
    span = src_end - src_start
    if mode == "pingpong":
        # Smooth cosine ping-pong: u in [0, 1] -> phase = 0.5 * (1 - cos(2*pi*u))
        # At u=0 -> src_start (vel=0), u=0.5 -> src_end (vel=0), u=1.0 -> src_start (vel=0)
        sched = []
        for k in range(out_frames + 1):
            u = k / float(out_frames)
            w = 0.5 * (1.0 - math.cos(2.0 * math.pi * u))
            sched.append(float(src_start) + w * float(span))
        return sched
    else:
        # Linear trim from src_start to src_end over out_frames
        sched = []
        for k in range(out_frames + 1):
            u = k / float(out_frames)
            sched.append(float(src_start) + u * float(span))
        return sched


def get_armature_scale_and_facing(src_arm, dst_arm):
    """Compute height scale ratio and yaw alignment so src rest facing matches dst rest facing."""
    # Dst (Milltina): Left is +X, Right is -X, Forward is -Y, Up is +Z
    dst_l = dst_arm.matrix_world @ dst_arm.data.bones["Upper_leg_L"].head_local
    dst_r = dst_arm.matrix_world @ dst_arm.data.bones["Upper_leg_R"].head_local
    dst_hips = dst_arm.matrix_world @ dst_arm.data.bones["Hips"].head_local
    dst_left_dir = (dst_l - dst_r).normalized()

    src_l = src_arm.matrix_world @ src_arm.data.bones["LeftLeg"].head_local
    src_r = src_arm.matrix_world @ src_arm.data.bones["RightLeg"].head_local
    src_hips = src_arm.matrix_world @ src_arm.data.bones["Hips"].head_local
    src_left_dir = (src_l - src_r).normalized()

    # Compute yaw angle in XY plane to align src_left_dir -> dst_left_dir
    ang_src = math.atan2(src_left_dir.y, src_left_dir.x)
    ang_dst = math.atan2(dst_left_dir.y, dst_left_dir.x)
    yaw_align = ang_dst - ang_src
    rot_align = Matrix.Rotation(yaw_align, 3, "Z")

    # Scale ratio from rest hip height
    dst_foot_z = min(
        (dst_arm.matrix_world @ dst_arm.data.bones["Foot_L"].tail_local).z,
        (dst_arm.matrix_world @ dst_arm.data.bones["Toe_L"].tail_local).z,
    )
    src_foot_z = min(
        (src_arm.matrix_world @ src_arm.data.bones["LeftFoot"].tail_local).z,
        (src_arm.matrix_world @ src_arm.data.bones["LeftToeBase"].tail_local).z,
    )
    dst_leg_h = max(0.2, dst_hips.z - dst_foot_z)
    src_leg_h = max(0.2, src_hips.z - src_foot_z)
    scale_ratio = dst_leg_h / src_leg_h
    return rot_align, scale_ratio, math.degrees(yaw_align), dst_leg_h, src_leg_h


def sample_src_pose_at_subframe(scene, src_arm, mapped_src_bones, sub_frame):
    """Evaluate src_arm at fractional frame via linear/slerp interpolation between floor/ceil frames."""
    f0 = int(math.floor(sub_frame))
    f1 = int(math.ceil(sub_frame))
    alpha = sub_frame - f0
    # Blender BVH frames are 1-based; clamp to >= 1
    f0 = max(1, f0 + 1)
    f1 = max(1, f1 + 1)

    def eval_at(fr):
        scene.frame_set(fr)
        bpy.context.view_layer.update()
        rots = {}
        for sname in mapped_src_bones:
            pb = src_arm.pose.bones[sname]
            m = (src_arm.matrix_world @ pb.matrix).to_3x3().normalized()
            rots[sname] = m.to_quaternion()
        hips_pos = (src_arm.matrix_world @ src_arm.pose.bones["Hips"].head).copy()
        return rots, hips_pos

    rots0, pos0 = eval_at(f0)
    if f1 == f0 or alpha <= 1e-6:
        return rots0, pos0
    rots1, pos1 = eval_at(f1)
    rots = {k: rots0[k].slerp(rots1[k], alpha) for k in mapped_src_bones}
    pos = pos0.lerp(pos1, alpha)
    return rots, pos


def retarget_motion(scene, src_arm, dst_arm, opts):
    # Filter BONE_MAP to bones present in both rigs
    valid_map = [
        (s, d) for (s, d) in BONE_MAP
        if s in src_arm.data.bones and d in dst_arm.data.bones
    ]
    mapped_src = [s for (s, _) in valid_map]

    rot_align, scale_ratio, yaw_deg, dst_leg_h, src_leg_h = get_armature_scale_and_facing(src_arm, dst_arm)
    rot_align_q = rot_align.to_quaternion()

    # Precompute rest world rotations (aligned for src)
    src_rest_w = {}
    for s in mapped_src:
        rm = (src_arm.matrix_world @ src_arm.data.bones[s].matrix_local).to_3x3().normalized()
        src_rest_w[s] = (rot_align @ rm).to_quaternion()

    dst_rest_w = {}
    dst_rest_local = {}
    dst_parent_name = {}
    for _, d in valid_map:
        b = dst_arm.data.bones[d]
        rm = (dst_arm.matrix_world @ b.matrix_local).to_3x3().normalized()
        dst_rest_w[d] = rm.to_quaternion()
        dst_parent_name[d] = b.parent.name if b.parent else None
        if b.parent:
            pm = (dst_arm.matrix_world @ b.parent.matrix_local).to_3x3().normalized()
            dst_rest_local[d] = (pm.inverted() @ rm).to_quaternion()
        else:
            dst_rest_local[d] = rm.to_quaternion()

    # Prepare dst action
    if dst_arm.animation_data is None:
        dst_arm.animation_data_create()
    action = bpy.data.actions.new(name=opts["action_name"])
    dst_arm.animation_data.action = action

    # Ensure quaternion rotation mode on all mapped dst bones
    for _, d in valid_map:
        pb = dst_arm.pose.bones[d]
        pb.rotation_mode = "QUATERNION"
        pb.rotation_quaternion = Quaternion((1, 0, 0, 0))
        pb.location = Vector((0, 0, 0))

    schedule = build_source_frame_schedule(
        opts["mode"], opts["src_start"], opts["src_end"], opts["out_frames"]
    )

    # First pass: sample all source poses and compute dst local rotations & raw hips world positions
    frames_dst_quats = []  # list of dict[dst_name -> Quaternion]
    frames_hips_w = []     # list of Vector (aligned & scaled)

    for sub_f in schedule:
        src_rots, src_hips_pos = sample_src_pose_at_subframe(scene, src_arm, mapped_src, sub_f)

        # World-space delta rotation retargeting (top-down)
        dst_solved_w = {}
        dst_local_q = {}
        for s, d in valid_map:
            src_pose_w_q = rot_align_q @ src_rots[s]
            delta_w_q = src_pose_w_q @ src_rest_w[s].inverted()
            target_w_q = delta_w_q @ dst_rest_w[d]
            dst_solved_w[d] = target_w_q

            pname = dst_parent_name[d]
            if pname and pname in dst_solved_w:
                parent_w_q = dst_solved_w[pname]
            elif pname and pname in dst_arm.data.bones:
                # Unmapped intermediate parent stays at rest
                pm = (dst_arm.matrix_world @ dst_arm.data.bones[pname].matrix_local).to_3x3().normalized()
                parent_w_q = pm.to_quaternion()
            else:
                parent_w_q = Quaternion((1, 0, 0, 0))

            # pb.matrix_basis rotation: rest_local_inv * parent_w_inv * target_w
            local_q = dst_rest_local[d].inverted() @ parent_w_q.inverted() @ target_w_q
            local_q.normalize()
            dst_local_q[d] = local_q

        # Aligned and scaled hips position
        hips_aligned = (rot_align @ src_hips_pos) * scale_ratio
        frames_dst_quats.append(dst_local_q)
        frames_hips_w.append(hips_aligned)

    # Optional crossfade loop smoothing for trim_loop mode
    if opts["mode"] == "trim_loop":
        bf = min(opts["blend_frames"], len(frames_dst_quats) // 4)
        if bf > 1:
            n = len(frames_dst_quats)
            # Blend tail into head so frame 0 == frame n-1
            for k in range(bf):
                t = k / float(bf)
                # smoothstep
                w = t * t * (3.0 - 2.0 * t)
                idx_tail = n - bf + k
                for _, d in valid_map:
                    q_tail = frames_dst_quats[idx_tail][d]
                    q_head = frames_dst_quats[0][d]
                    if q_tail.dot(q_head) < 0:
                        q_head = -q_head
                    frames_dst_quats[idx_tail][d] = q_tail.slerp(q_head, w)
                frames_hips_w[idx_tail] = frames_hips_w[idx_tail].lerp(frames_hips_w[0], w)
            # Exact closure at last frame
            frames_dst_quats[-1] = {d: frames_dst_quats[0][d].copy() for _, d in valid_map}
            frames_hips_w[-1] = frames_hips_w[0].copy()

    # Center XY around frame 0 hips so character stays near world origin (0, 0)
    xy_origin = Vector((frames_hips_w[0].x, frames_hips_w[0].y, 0.0))
    for k in range(len(frames_hips_w)):
        frames_hips_w[k] -= xy_origin

    # Ensure quaternion hemisphere continuity across frames to avoid 360-deg flips
    for k in range(1, len(frames_dst_quats)):
        for _, d in valid_map:
            if frames_dst_quats[k][d].dot(frames_dst_quats[k - 1][d]) < 0.0:
                frames_dst_quats[k][d] = -frames_dst_quats[k][d]

    # Write keyframes to dst_arm (frames 1 .. out_frames+1)
    hips_rest_mat = dst_arm.matrix_world @ dst_arm.data.bones["Hips"].matrix_local
    hips_rest_inv = hips_rest_mat.inverted()

    for k in range(len(frames_dst_quats)):
        fr = k + 1
        # Hips pose location in Hips bone local space
        hips_pb = dst_arm.pose.bones["Hips"]
        hips_pb.location = hips_rest_inv @ frames_hips_w[k]
        hips_pb.keyframe_insert(data_path="location", frame=fr)
        for _, d in valid_map:
            pb = dst_arm.pose.bones[d]
            pb.rotation_quaternion = frames_dst_quats[k][d]
            pb.keyframe_insert(data_path="rotation_quaternion", frame=fr)

    # Grounding pass: evaluate actual Milltina body mesh across all frames
    # and shift Hips Z per-frame so the lowest floor contact sits cleanly at Z = 0.0
    depsgraph = bpy.context.evaluated_depsgraph_get()
    body_meshes = [
        o for o in bpy.data.objects
        if o.type == "MESH" and o.name in ("Milltina_body", "Body")
    ]
    contact_bones = [
        "Foot_L", "Foot_R", "Toe_L", "Toe_R",
        "lower_leg_L", "lower_leg_R", "Hand_L", "Hand_R",
    ]
    contact_bones = [b for b in contact_bones if b in dst_arm.pose.bones]

    per_frame_min_z = []
    for k in range(len(frames_dst_quats)):
        scene.frame_set(k + 1)
        bpy.context.view_layer.update()
        f_min_z = 1e9
        for mobj in body_meshes:
            eval_obj = mobj.evaluated_get(depsgraph)
            mesh = eval_obj.to_mesh()
            mw = eval_obj.matrix_world
            for v in mesh.vertices:
                wz = (mw @ v.co).z
                if wz < f_min_z:
                    f_min_z = wz
            eval_obj.to_mesh_clear()
        if f_min_z >= 1e8:
            for bname in contact_bones:
                pb = dst_arm.pose.bones[bname]
                f_min_z = min(
                    f_min_z,
                    (dst_arm.matrix_world @ pb.head).z,
                    (dst_arm.matrix_world @ pb.tail).z,
                )
        per_frame_min_z.append(f_min_z)

    # Apply per-frame grounding so every frame's lowest body contact rests cleanly on Z = 0.0
    # (periodic wrap keeps frame 0 == frame -1 exact!)
    z_shifts = [-mz for mz in per_frame_min_z]
    z_shift = sum(z_shifts) / len(z_shifts)
    for k in range(len(frames_hips_w)):
        fr = k + 1
        frames_hips_w[k].z += z_shifts[k]
        hips_pb = dst_arm.pose.bones["Hips"]
        hips_pb.location = hips_rest_inv @ frames_hips_w[k]
        hips_pb.keyframe_insert(data_path="location", frame=fr)

    # Set linear/bezier clean handles & compute final verification metrics
    scene.render.fps = opts["fps"]
    scene.frame_start = 1
    scene.frame_end = opts["out_frames"]  # 1..90 (90 frames = 3.0s; frame 91 == frame 1 for loop)

    final_min_mesh_z = 1e9
    final_min_foot_z = 1e9
    hand_positions = []
    knee_positions = []
    chest_positions = []
    hips_z_list = []

    for k in range(opts["out_frames"] + 1):
        scene.frame_set(k + 1)
        bpy.context.view_layer.update()
        hips_z_list.append((dst_arm.matrix_world @ dst_arm.pose.bones["Hips"].head).z)
        chest_positions.append((dst_arm.matrix_world @ dst_arm.pose.bones["Chest"].head).copy())
        lh = (dst_arm.matrix_world @ dst_arm.pose.bones["Hand_L"].head).copy()
        rh = (dst_arm.matrix_world @ dst_arm.pose.bones["Hand_R"].head).copy()
        lk = (dst_arm.matrix_world @ dst_arm.pose.bones["lower_leg_L"].head).copy()
        rk = (dst_arm.matrix_world @ dst_arm.pose.bones["lower_leg_R"].head).copy()
        hand_positions.append((lh, rh))
        knee_positions.append((lk, rk))
        for bname in ("Foot_L", "Foot_R", "Toe_L", "Toe_R"):
            if bname in dst_arm.pose.bones:
                pb = dst_arm.pose.bones[bname]
                final_min_foot_z = min(
                    final_min_foot_z,
                    (dst_arm.matrix_world @ pb.head).z,
                    (dst_arm.matrix_world @ pb.tail).z,
                )
        for mobj in body_meshes:
            eval_obj = mobj.evaluated_get(depsgraph)
            mesh = eval_obj.to_mesh()
            mw = eval_obj.matrix_world
            for v in mesh.vertices:
                wz = (mw @ v.co).z
                if wz < final_min_mesh_z:
                    final_min_mesh_z = wz
            eval_obj.to_mesh_clear()

    # Compute loop closure error between frame 1 and frame out_frames+1
    scene.frame_set(1)
    bpy.context.view_layer.update()
    p0 = {d: (dst_arm.matrix_world @ dst_arm.pose.bones[d].head).copy() for _, d in valid_map}
    scene.frame_set(opts["out_frames"] + 1)
    bpy.context.view_layer.update()
    p1 = {d: (dst_arm.matrix_world @ dst_arm.pose.bones[d].head).copy() for _, d in valid_map}
    loop_max_mm = max((p0[d] - p1[d]).length for _, d in valid_map) * 1000.0

    # Chest horizontal travel & height range
    chest_y_vals = [c.y for c in chest_positions]
    chest_z_vals = [c.z for c in chest_positions]
    lh_mean = sum((h[0] for h in hand_positions), Vector()) / len(hand_positions)
    rh_mean = sum((h[1] for h in hand_positions), Vector()) / len(hand_positions)
    hand_drift_max = max(
        max((h[0] - lh_mean).length for h in hand_positions),
        max((h[1] - rh_mean).length for h in hand_positions),
    )

    metrics = {
        "mapped_bones": len(valid_map),
        "scale_ratio": round(scale_ratio, 4),
        "yaw_align_deg": round(yaw_deg, 2),
        "z_shift_applied_m": round(z_shift, 4),
        "min_mesh_z": round(final_min_mesh_z, 4),
        "min_foot_z": round(final_min_foot_z, 4),
        "hips_z_min": round(min(hips_z_list), 4),
        "hips_z_max": round(max(hips_z_list), 4),
        "chest_z_min": round(min(chest_z_vals), 4),
        "chest_z_max": round(max(chest_z_vals), 4),
        "chest_glide_y_m": round(max(chest_y_vals) - min(chest_y_vals), 4),
        "hand_drift_max_m": round(hand_drift_max, 4),
        "loop_closure_max_mm": round(loop_max_mm, 3),
        "fps": opts["fps"],
        "frame_start": 1,
        "frame_end": opts["out_frames"],
        "duration_sec": round(opts["out_frames"] / float(opts["fps"]), 3),
    }
    return metrics


def add_floor_grid():
    bpy.ops.mesh.primitive_plane_add(size=4.0, location=(0.0, 0.0, 0.0))
    plane = bpy.context.active_object
    plane.name = "_PreviewFloor"
    mat = bpy.data.materials.new("_FloorMat")
    mat.diffuse_color = (0.18, 0.20, 0.23, 1.0)
    plane.data.materials.append(mat)
    return plane


def render_workbench_preview(scene, dst_arm, out_mp4, fps, frame_start, frame_end):
    import shutil
    import subprocess
    import tempfile

    os.makedirs(os.path.dirname(os.path.abspath(out_mp4)), exist_ok=True)
    floor = add_floor_grid()

    # Compute center of Milltina over the clip for framing
    scene.frame_set(frame_start)
    bpy.context.view_layer.update()
    center = (dst_arm.matrix_world @ dst_arm.pose.bones["Chest"].head).copy()
    center.z = max(0.22, center.z * 0.7)

    # Front-3/4 low camera suited for floor-skimming all-fours motion
    cam_data = bpy.data.cameras.new("_PreviewCam")
    cam_data.lens = 45.0
    cam_obj = bpy.data.objects.new("_PreviewCam", cam_data)
    scene.collection.objects.link(cam_obj)
    cam_obj.location = Vector((center.x + 1.15, center.y - 1.25, center.z + 0.55))
    direction = center - cam_obj.location
    cam_obj.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()
    scene.camera = cam_obj

    scene.render.engine = "BLENDER_WORKBENCH"
    scene.display.shading.light = "STUDIO"
    scene.display.shading.color_type = "TEXTURE"
    scene.render.resolution_x = 512
    scene.render.resolution_y = 512
    scene.render.resolution_percentage = 100
    scene.render.fps = fps
    scene.frame_start = frame_start
    scene.frame_end = frame_end
    scene.render.image_settings.file_format = "PNG"

    tmp_dir = tempfile.mkdtemp(prefix="blender_wb_")
    try:
        scene.render.filepath = os.path.join(tmp_dir, "frame_")
        bpy.ops.render.render(animation=True)

        ffmpeg_exe = r"D:\vr-workspace\tools\ffmpeg\bin\ffmpeg.exe"
        if not os.path.isfile(ffmpeg_exe):
            ffmpeg_exe = "ffmpeg"
        cmd = [
            ffmpeg_exe, "-y",
            "-framerate", str(fps),
            "-start_number", str(frame_start),
            "-i", os.path.join(tmp_dir, "frame_%04d.png"),
            "-c:v", "libx264",
            "-pix_fmt", "yuv420p",
            "-crf", "20",
            "-movflags", "+faststart",
            os.path.abspath(out_mp4),
        ]
        subprocess.run(cmd, check=True, stdout=subprocess.DEVNULL, stderr=subprocess.PIPE)
    finally:
        shutil.rmtree(tmp_dir, ignore_errors=True)
        bpy.data.objects.remove(floor, do_unlink=True)
        bpy.data.objects.remove(cam_obj, do_unlink=True)


def export_unity_fbx(dst_arm, out_fbx):
    os.makedirs(os.path.dirname(os.path.abspath(out_fbx)), exist_ok=True)
    bpy.ops.object.select_all(action="DESELECT")
    dst_arm.select_set(True)
    bpy.context.view_layer.objects.active = dst_arm
    for obj in bpy.data.objects:
        if obj.type == "MESH" and obj.parent == dst_arm:
            obj.select_set(True)

    bpy.ops.export_scene.fbx(
        filepath=os.path.abspath(out_fbx),
        use_selection=True,
        object_types={"ARMATURE", "MESH"},
        bake_anim=True,
        bake_anim_use_all_bones=True,
        bake_anim_use_nla_strips=False,
        bake_anim_use_all_actions=False,
        add_leaf_bones=False,
        apply_unit_scale=True,
        axis_forward="-Z",
        axis_up="Y",
    )


def main():
    opts = parse_args()
    if not opts["bvh"] or not os.path.isfile(opts["bvh"]):
        raise FileNotFoundError(f"BVH not found: {opts['bvh']}")
    if not os.path.isfile(opts["character_fbx"]):
        raise FileNotFoundError(f"Character FBX not found: {opts['character_fbx']}")

    clear_scene()
    scene = bpy.context.scene

    # Import Milltina
    bpy.ops.import_scene.fbx(filepath=os.path.abspath(opts["character_fbx"]))
    dst_arm = next(o for o in bpy.data.objects if o.type == "ARMATURE")
    relinked = relink_milltina_textures(opts["tex_dir"])

    # Import Kimodo BVH (Kimodo exports SOMA in meters, Y-up)
    bpy.ops.import_anim.bvh(
        filepath=os.path.abspath(opts["bvh"]),
        global_scale=1.0,
        axis_forward="-Z",
        axis_up="Y",
        use_fps_scale=False,
    )
    src_arm = next(o for o in bpy.data.objects if o.type == "ARMATURE" and o != dst_arm)

    metrics = retarget_motion(scene, src_arm, dst_arm, opts)
    metrics["relinked_textures"] = relinked
    metrics["source_bvh"] = opts["bvh"]
    metrics["mode"] = opts["mode"]
    metrics["src_window"] = [opts["src_start"], opts["src_end"]]

    # Remove source BVH armature before export/render
    bpy.data.objects.remove(src_arm, do_unlink=True)

    if not opts["verify_only"]:
        if opts["out_fbx"]:
            export_unity_fbx(dst_arm, opts["out_fbx"])
            metrics["output_fbx"] = opts["out_fbx"]
            metrics["file_size_bytes"] = os.path.getsize(opts["out_fbx"])
        if opts["out_mp4"]:
            render_workbench_preview(
                scene, dst_arm, opts["out_mp4"],
                opts["fps"], metrics["frame_start"], metrics["frame_end"]
            )
            metrics["preview_mp4"] = opts["out_mp4"]
            metrics["preview_size_bytes"] = os.path.getsize(opts["out_mp4"])

    print("RESULT_JSON:" + json.dumps(metrics, ensure_ascii=False))


if __name__ == "__main__":
    main()
