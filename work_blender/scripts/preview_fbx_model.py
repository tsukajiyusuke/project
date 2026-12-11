import json
import math
import os
import sys
import bpy
from mathutils import Vector


def parse_args():
    argv = sys.argv
    if "--" in argv:
        argv = argv[argv.index("--") + 1 :]
    else:
        argv = []
    opts = {
        "fbx": "",
        "tex_dir": "",
        "out": "",
        "inspect_only": False,
        "tile_size": 512,
    }
    i = 0
    while i < len(argv):
        a = argv[i]
        if a == "--fbx" and i + 1 < len(argv):
            opts["fbx"] = argv[i + 1]
            i += 2
        elif a == "--tex-dir" and i + 1 < len(argv):
            opts["tex_dir"] = argv[i + 1]
            i += 2
        elif a == "--out" and i + 1 < len(argv):
            opts["out"] = argv[i + 1]
            i += 2
        elif a == "--tile-size" and i + 1 < len(argv):
            opts["tile_size"] = int(argv[i + 1])
            i += 2
        elif a == "--inspect-only":
            opts["inspect_only"] = True
            i += 1
        else:
            i += 1
    return opts


def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def relink_textures(tex_dir):
    if not tex_dir or not os.path.isdir(tex_dir):
        return 0
    # Prefer top-level textures/ (OpenGL normals for Blender) over subfolders
    tex_map = {}
    for fn in os.listdir(tex_dir):
        fp = os.path.join(tex_dir, fn)
        if os.path.isfile(fp):
            tex_map[fn.lower()] = fp
    relinked = 0
    for mat in bpy.data.materials:
        if not (mat.use_nodes and mat.node_tree):
            continue
        bsdf = None
        for node in mat.node_tree.nodes:
            if node.type == "BSDF_PRINCIPLED":
                bsdf = node
            elif node.type == "TEX_IMAGE" and node.image is not None:
                img = node.image
                base = os.path.basename(img.filepath.replace("\\", "/")) if img.filepath else img.name
                key = base.lower()
                # Handle Blender .001 suffix if filepath was empty
                if key not in tex_map and "." in key:
                    parts = key.rsplit(".", 1)
                    if parts[1].isdigit() and parts[0] in tex_map:
                        key = parts[0]
                if key in tex_map:
                    img.filepath = tex_map[key]
                    img.reload()
                    relinked += 1
        # Ensure Base Color image texture node is active for Workbench TEXTURE shading
        if bsdf is not None:
            bc_input = bsdf.inputs.get("Base Color")
            if bc_input and bc_input.is_linked:
                src_node = bc_input.links[0].from_node
                if src_node.type == "TEX_IMAGE":
                    mat.node_tree.nodes.active = src_node
    return relinked


def inspect_materials():
    mat_reports = []
    missing_textures = []
    has_any_texture = False
    for mat in bpy.data.materials:
        info = {
            "name": mat.name,
            "use_nodes": bool(mat.use_nodes),
            "base_color": None,
            "textures": [],
        }
        if mat.use_nodes and mat.node_tree:
            for node in mat.node_tree.nodes:
                if node.type == "BSDF_PRINCIPLED":
                    bc = node.inputs["Base Color"].default_value
                    info["base_color"] = [round(float(c), 3) for c in bc]
                elif node.type == "TEX_IMAGE":
                    has_any_texture = True
                    img = node.image
                    if img is None:
                        info["textures"].append({"node": node.name, "status": "empty_image"})
                        missing_textures.append(f"{mat.name}:{node.name}(empty)")
                    else:
                        packed = img.packed_file is not None
                        abs_path = bpy.path.abspath(img.filepath) if img.filepath else ""
                        exists = bool(abs_path and os.path.isfile(abs_path))
                        has_pixels = bool(img.size[0] > 0 and img.size[1] > 0)
                        status = "packed" if packed else ("file_ok" if exists else ("memory_ok" if has_pixels else "missing"))
                        if status == "missing":
                            missing_textures.append(f"{mat.name}:{img.name}({img.filepath})")
                        info["textures"].append({
                            "name": img.name,
                            "filepath": img.filepath,
                            "size": [int(img.size[0]), int(img.size[1])],
                            "status": status,
                        })
        else:
            info["base_color"] = [round(float(c), 3) for c in mat.diffuse_color]
        mat_reports.append(info)
    return mat_reports, missing_textures, has_any_texture


def compute_world_bounds(mesh_objs):
    bmin = Vector((1e9, 1e9, 1e9))
    bmax = Vector((-1e9, -1e9, -1e9))
    depsgraph = bpy.context.evaluated_depsgraph_get()
    for obj in mesh_objs:
        ev = obj.evaluated_get(depsgraph)
        me = ev.to_mesh()
        mw = obj.matrix_world
        for v in me.vertices:
            wp = mw @ v.co
            bmin.x = min(bmin.x, wp.x)
            bmin.y = min(bmin.y, wp.y)
            bmin.z = min(bmin.z, wp.z)
            bmax.x = max(bmax.x, wp.x)
            bmax.y = max(bmax.y, wp.y)
            bmax.z = max(bmax.z, wp.z)
        ev.to_mesh_clear()
    return bmin, bmax


def setup_render(scene, width, height, has_textures):
    # Use Workbench with STUDIO lighting + TEXTURE/MATERIAL color for clean fast headless rendering without GPU issues
    scene.render.engine = "BLENDER_WORKBENCH"
    scene.display.shading.light = "STUDIO"
    scene.display.shading.studio_light = "Default"
    scene.display.shading.color_type = "TEXTURE" if has_textures else "MATERIAL"
    scene.display.shading.show_shadows = True
    scene.display.shading.show_cavity = True
    scene.display.shading.cavity_type = "BOTH"
    scene.display.shading.show_object_outline = False
    scene.display.render_aa = "8"

    # Neutral dark-blue studio background
    if scene.world is None:
        scene.world = bpy.data.worlds.new("PreviewWorld")
    scene.world.color = (0.14, 0.16, 0.20)

    scene.render.resolution_x = width
    scene.render.resolution_y = height
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = "PNG"
    scene.render.image_settings.color_mode = "RGB"
    scene.view_settings.view_transform = "Standard"


def look_at(cam_obj, target):
    direction = target - cam_obj.location
    rot_quat = direction.to_track_quat("-Z", "Y")
    cam_obj.rotation_euler = rot_quat.to_euler()


def main():
    opts = parse_args()
    fbx_path = os.path.abspath(opts["fbx"])
    if not os.path.isfile(fbx_path):
        raise FileNotFoundError(f"FBX not found: {fbx_path}")

    clear_scene()
    bpy.ops.import_scene.fbx(filepath=fbx_path)

    tex_dir = os.path.abspath(opts["tex_dir"]) if opts["tex_dir"] else ""
    relinked_count = relink_textures(tex_dir)

    meshes = [o for o in bpy.data.objects if o.type == "MESH"]
    armatures = [o for o in bpy.data.objects if o.type == "ARMATURE"]

    mesh_summaries = []
    total_verts = 0
    total_polys = 0
    for m in meshes:
        v_cnt = len(m.data.vertices)
        p_cnt = len(m.data.polygons)
        total_verts += v_cnt
        total_polys += p_cnt
        sk_cnt = len(m.data.shape_keys.key_blocks) if m.data.shape_keys else 0
        mesh_summaries.append({
            "name": m.name,
            "verts": v_cnt,
            "polys": p_cnt,
            "shape_keys": sk_cnt,
            "materials": [slot.material.name if slot.material else None for slot in m.material_slots],
        })

    arm_summaries = []
    for a in armatures:
        bone_names = [b.name for b in a.data.bones]
        arm_summaries.append({
            "name": a.name,
            "bone_count": len(bone_names),
            "sample_bones": bone_names[:20],
        })

    mat_reports, missing_textures, has_any_texture = inspect_materials()
    bmin, bmax = compute_world_bounds(meshes)
    size = bmax - bmin
    center = (bmin + bmax) * 0.5

    result = {
        "fbx": fbx_path,
        "mesh_count": len(meshes),
        "total_verts": total_verts,
        "total_polys": total_polys,
        "armature_count": len(armatures),
        "meshes": mesh_summaries,
        "armatures": arm_summaries,
        "materials": mat_reports,
        "relinked_textures": relinked_count,
        "missing_textures": missing_textures,
        "has_any_texture": has_any_texture,
        "bounds_min": [round(float(v), 4) for v in bmin],
        "bounds_max": [round(float(v), 4) for v in bmax],
        "size_m": [round(float(v), 4) for v in size],
    }

    if opts["inspect_only"]:
        print("RESULT_JSON:" + json.dumps(result, ensure_ascii=False))
        return

    if missing_textures:
        raise RuntimeError(f"Asset completeness gate failed: missing textures = {missing_textures}")

    out_dir = os.path.abspath(opts["out"])
    os.makedirs(out_dir, exist_ok=True)
    tile = opts["tile_size"]

    # Ensure untextured materials have pleasant visible studio grey/skin albedo if default black/null
    for m in meshes:
        if len(m.material_slots) == 0:
            mat = bpy.data.materials.new("DefaultClay")
            mat.diffuse_color = (0.72, 0.74, 0.78, 1.0)
            m.data.materials.append(mat)

    scene = bpy.context.scene
    setup_render(scene, tile, int(tile * 1.25), has_any_texture)

    cam_data = bpy.data.cameras.new("PreviewCam")
    cam_data.lens = 50.0
    cam_obj = bpy.data.objects.new("PreviewCam", cam_data)
    scene.collection.objects.link(cam_obj)
    scene.camera = cam_obj

    # Compute framing distance (Blender Z-up, FBX front is typically -Y)
    aspect = tile / float(int(tile * 1.25))
    fov_v = 2.0 * math.atan((cam_data.sensor_width / aspect) / (2.0 * cam_data.lens))
    fov_h = 2.0 * math.atan(cam_data.sensor_width / (2.0 * cam_data.lens))
    half_v = max(0.25, size.z * 0.5) * 1.18
    half_h = max(0.25, max(size.x, size.y) * 0.5) * 1.20
    dist = max(half_v / math.tan(fov_v * 0.5), half_h / math.tan(fov_h * 0.5)) + max(size.x, size.y) * 0.5

    # 4 views: Front (-Y), Front-3/4, Right Side (+X), Back (+Y)
    views = [
        ("front",     0.0,   6.0),
        ("front34",  38.0,  10.0),
        ("side",     90.0,   6.0),
        ("back",    180.0,   8.0),
    ]
    rendered_paths = []
    for tag, az_deg, el_deg in views:
        az = math.radians(az_deg)
        el = math.radians(el_deg)
        # az=0 -> -Y (front in Blender), az=90 -> +X (right side)
        offset = Vector((
            math.sin(az) * math.cos(el),
            -math.cos(az) * math.cos(el),
            math.sin(el),
        )) * dist
        cam_obj.location = center + offset
        look_at(cam_obj, center)
        p = os.path.join(out_dir, f"view_{tag}.png")
        scene.render.filepath = p
        bpy.ops.render.render(write_still=True)
        rendered_paths.append(p)

    result["rendered_views"] = rendered_paths
    print("RESULT_JSON:" + json.dumps(result, ensure_ascii=False))


if __name__ == "__main__":
    main()
