import bpy
import json
import os
import shutil
from mathutils import Vector

GLB_PATH = r"D:\vr-workspace\project\assets_raw\map\modern_bedroom_-_baking.glb"
READY_FBX = r"D:\vr-workspace\project\assets_ready\maps\modern_bedroom_baking_v01.fbx"
UNITY_MAP_DIR = r"D:\vr-workspace\project\unity_project\Assets\GameMaps\ModernBedroom"
UNITY_TEX_DIR = os.path.join(UNITY_MAP_DIR, "Textures")
UNITY_FBX = os.path.join(UNITY_MAP_DIR, "modern_bedroom_baking_v01.fbx")
METRICS_JSON = r"D:\vr-workspace\project\work_blender\modern_bedroom_metrics.json"

os.makedirs(os.path.dirname(READY_FBX), exist_ok=True)
os.makedirs(UNITY_TEX_DIR, exist_ok=True)
os.makedirs(os.path.dirname(METRICS_JSON), exist_ok=True)

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.gltf(filepath=GLB_PATH)

depsgraph = bpy.context.evaluated_depsgraph_get()

# 1. Measure precise room walls, bed mattress surface (excluding pillows), bed foot, and floor clearance
room_obj = bpy.data.objects.get("bed_room-material")
if room_obj is None:
    raise RuntimeError("Missing 'bed_room-material' mesh in GLB.")

eval_obj = room_obj.evaluated_get(depsgraph)
mesh = eval_obj.to_mesh()
mesh.calc_loop_triangles()
mat_w = room_obj.matrix_world

mattress_z_samples = []
bed_x_vals = []
bed_y_vals = []
pillow_y_vals = []
floor_z_samples = []
front_wall_y_vals = []
back_wall_y_vals = []

for lt in mesh.loop_triangles:
    p0 = mat_w @ mesh.vertices[lt.vertices[0]].co
    p1 = mat_w @ mesh.vertices[lt.vertices[1]].co
    p2 = mat_w @ mesh.vertices[lt.vertices[2]].co
    c = (p0 + p1 + p2) / 3.0
    n = (p1 - p0).cross(p2 - p0)
    area = n.length * 0.5
    if area < 1e-6:
        continue
    n.normalize()

    # Floor surface (near z = 0)
    if n.z > 0.90 and abs(c.z) < 0.04:
        floor_z_samples.append((c.z, area))

    # Bed mattress flat center region (X in [-0.70, 0.70], Y in [-1.10, 0.35], upward facing, z in [0.45, 0.78])
    if n.z > 0.75 and -0.75 <= c.x <= 0.75 and -1.15 <= c.y <= 0.35 and 0.45 <= c.z <= 0.78:
        mattress_z_samples.append((c.z, area))

    # Full bed footprint (X in [-1.15, 1.15], Y in [-1.55, 1.05], z in [0.35, 0.85])
    if -1.15 <= c.x <= 1.15 and -1.55 <= c.y <= 1.05 and 0.35 <= c.z <= 0.85:
        bed_x_vals.append(c.x)
        bed_y_vals.append(c.y)

    # Pillows / headboard transition (X in [-0.95, 0.95], Y in [0.30, 1.25], z in [0.72, 1.20])
    if -0.95 <= c.x <= 0.95 and 0.30 <= c.y <= 1.25 and 0.72 <= c.z <= 1.20:
        pillow_y_vals.append(c.y)

    # Interior vertical wall along -Y (room front/window wall, X in [-1.5, 2.0], z in [0.5, 2.5], y < -1.8)
    if abs(n.y) > 0.85 and -1.5 <= c.x <= 2.0 and 0.5 <= c.z <= 2.5 and c.y < -1.8:
        front_wall_y_vals.append(c.y)

    # Interior vertical wall along +Y (headboard wall, X in [-1.5, 1.5], z in [1.2, 2.5], y > 0.8)
    if abs(n.y) > 0.85 and -1.5 <= c.x <= 1.5 and 1.2 <= c.z <= 2.5 and c.y > 0.8:
        back_wall_y_vals.append(c.y)

eval_obj.to_mesh_clear()

def weighted_median(samples):
    if not samples:
        return 0.0
    s = sorted(samples, key=lambda kv: kv[0])
    total = sum(w for _, w in s)
    acc = 0.0
    for val, w in s:
        acc += w
        if acc >= total * 0.5:
            return val
    return s[-1][0]

def weighted_percentile(samples, pct):
    if not samples:
        return 0.0
    s = sorted(samples, key=lambda kv: kv[0])
    total = sum(w for _, w in s)
    acc = 0.0
    for val, w in s:
        acc += w
        if acc >= total * pct:
            return val
    return s[-1][0]

floor_z = weighted_median(floor_z_samples)
mattress_z_median = weighted_median(mattress_z_samples)
mattress_z_p75 = weighted_percentile(mattress_z_samples, 0.75)
mattress_z_p25 = weighted_percentile(mattress_z_samples, 0.25)

bed_min_x = min(bed_x_vals) if bed_x_vals else -1.0
bed_max_x = max(bed_x_vals) if bed_x_vals else 1.0
bed_min_y = min(bed_y_vals) if bed_y_vals else -1.45
bed_max_y = max(bed_y_vals) if bed_y_vals else 1.0
bed_center_x = 0.5 * (bed_min_x + bed_max_x)
pillow_front_y = min(pillow_y_vals) if pillow_y_vals else 0.55
headboard_wall_y = min(back_wall_y_vals) if back_wall_y_vals else 1.20
front_wall_y = max(front_wall_y_vals) if front_wall_y_vals else -3.60

print(f"MAP_METRICS: floorZ={floor_z:.4f}m mattressZ=(p25:{mattress_z_p25:.4f}, med:{mattress_z_median:.4f}, p75:{mattress_z_p75:.4f})m")
print(f"MAP_METRICS: bedX=[{bed_min_x:.3f},{bed_max_x:.3f}] (center={bed_center_x:.3f}) bedY=[{bed_min_y:.3f},{bed_max_y:.3f}] pillowFrontY={pillow_front_y:.3f}")
print(f"MAP_METRICS: headboardWallY={headboard_wall_y:.3f} frontWallY={front_wall_y:.3f} openFloorDepthY={bed_min_y - front_wall_y:.3f}m")

# 2. Extract packed textures cleanly (never modifying assets_raw/)
extracted_textures = []
for img in bpy.data.images:
    if img.size[0] == 0 or img.size[1] == 0:
        continue
    if img.name == "Image_0":
        out_path = os.path.join(UNITY_TEX_DIR, "ModernBedroom_Baked.png")
        img.file_format = 'PNG'
    elif img.name == "Image_1":
        out_path = os.path.join(UNITY_TEX_DIR, "ModernBedroom_Sky.jpg")
        img.file_format = 'JPEG'
    else:
        ext = "png" if img.file_format == 'PNG' else "jpg"
        out_path = os.path.join(UNITY_TEX_DIR, f"ModernBedroom_{img.name}.{ext}")

    img.filepath_raw = out_path
    img.save()
    sz = os.path.getsize(out_path)
    extracted_textures.append({"name": img.name, "path": out_path, "size": [img.size[0], img.size[1]], "bytes": sz})
    print(f"MAP_EXPORT_TEX: {img.name} -> {out_path} ({img.size[0]}x{img.size[1]}, {sz} bytes)")

# 3. Clean up hierarchy: unparent with keep-transform & bake location/rotation/scale into vertices
#    so Unity gets clean identity transforms, exact frustum culling bounds, and zero non-uniform scale!
bpy.ops.object.select_all(action='DESELECT')
mesh_objs = [o for o in bpy.context.scene.objects if o.type == 'MESH']
for o in mesh_objs:
    o.select_set(True)
if mesh_objs:
    bpy.context.view_layer.objects.active = mesh_objs[0]
    bpy.ops.object.parent_clear(type='CLEAR_KEEP_TRANSFORM')
    bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

bpy.ops.export_scene.fbx(
    filepath=READY_FBX,
    use_selection=True,
    object_types={'MESH'},
    use_mesh_modifiers=True,
    mesh_smooth_type='FACE',
    add_leaf_bones=False,
    bake_anim=False,
    apply_unit_scale=True,
    apply_scale_options='FBX_SCALE_ALL',
    axis_forward='-Z',
    axis_up='Y',
    path_mode='AUTO',
    embed_textures=False
)

shutil.copy2(READY_FBX, UNITY_FBX)
fbx_bytes = os.path.getsize(UNITY_FBX)

metrics = {
    "ok": True,
    "sourceGlb": GLB_PATH,
    "readyFbx": "assets_ready/maps/modern_bedroom_baking_v01.fbx",
    "unityFbx": "unity_project/Assets/GameMaps/ModernBedroom/modern_bedroom_baking_v01.fbx",
    "fbxBytes": fbx_bytes,
    "meshCount": len(mesh_objs),
    "textures": extracted_textures,
    "blenderCoords": {
        "floorZ": round(floor_z, 4),
        "mattressZMedian": round(mattress_z_median, 4),
        "mattressZP25": round(mattress_z_p25, 4),
        "mattressZP75": round(mattress_z_p75, 4),
        "bedMinX": round(bed_min_x, 3),
        "bedMaxX": round(bed_max_x, 3),
        "bedCenterX": round(bed_center_x, 3),
        "bedMinY": round(bed_min_y, 3),
        "bedMaxY": round(bed_max_y, 3),
        "pillowFrontY": round(pillow_front_y, 3),
        "headboardWallY": round(headboard_wall_y, 3),
        "frontWallY": round(front_wall_y, 3),
        "openFloorDepthY": round(bed_min_y - front_wall_y, 3)
    }
}

with open(METRICS_JSON, "w", encoding="utf-8") as f:
    json.dump(metrics, f, ensure_ascii=False, indent=2)

print("RESULT_JSON:" + json.dumps(metrics, ensure_ascii=False))
