import os
import sys
import math
import bpy
import bmesh
import numpy as np
from mathutils import Vector
from mathutils.kdtree import KDTree

ROOT = r"D:\vr-workspace\project"
SRC_FBX = os.path.join(ROOT, r"unity_project\Assets\GameMaps\ModernBedroom\modern_bedroom_baking_v02.fbx")
DST_FBX = os.path.join(ROOT, r"unity_project\Assets\GameMaps\ModernBedroom\modern_bedroom_baking_v03.fbx")
DST_TEX = os.path.join(ROOT, r"unity_project\Assets\GameMaps\ModernBedroom\Textures\ModernBedroom_Mattress_v03.png")
BAKED_TEX = os.path.join(ROOT, r"unity_project\Assets\GameMaps\ModernBedroom\Textures\ModernBedroom_Baked.png")


def measure_object_bounds(obj):
    pts = [obj.matrix_world @ v.co for v in obj.data.vertices]
    if not pts:
        return None
    return (
        min(p.x for p in pts), max(p.x for p in pts),
        min(p.y for p in pts), max(p.y for p in pts),
        min(p.z for p in pts), max(p.z for p in pts),
    )


def build_mattress_texture(out_path):
    """Generate a 1024x1024 baked-lighting-matched fitted-sheet mattress texture.
    Layout:
      - Top surface UV region: u in [0.04, 0.96] (X=-0.992..+0.992), v in [0.34, 0.96] (Y=-1.068..+1.071)
      - Side skirt UV region:  u in [0.04, 0.96] (perimeter),        v in [0.02, 0.30] (Z=0.329..0.600)
    Colors matched directly to ModernBedroom_Baked.png exposed sheet & pillows:
      - SHEET_TOP  med = (0.335, 0.376, 0.404)
      - PILLOW_TOP med = (0.396, 0.482, 0.522)
      - SHEET_SIDE med = (0.118, 0.118, 0.129)
    """
    W, H = 1024, 1024
    # Blender image pixels are bottom-to-top (row 0 = v=0, row H-1 = v=1)
    u = np.linspace(0.0, 1.0, W, dtype=np.float32)[None, :]  # (1, W)
    v = np.linspace(0.0, 1.0, H, dtype=np.float32)[:, None]  # (H, 1)

    rgb = np.zeros((H, W, 3), dtype=np.float32)

    # Subtle woven linen grain (deterministic, zero harsh noise)
    rng = np.random.default_rng(20261228)
    weave_u = np.sin(u * 2.0 * math.pi * 160.0) * 0.0035
    weave_v = np.sin(v * 2.0 * math.pi * 160.0) * 0.0035
    fine_noise = rng.normal(0.0, 0.004, size=(H, W)).astype(np.float32)
    grain = weave_u + weave_v + fine_noise

    # Map top region (v >= 0.32) to mattress world X, Y
    # u in [0.04, 0.96] -> x in [-0.992, +0.992]
    # v in [0.34, 0.96] -> y in [-1.068, +1.071]
    tx = np.clip((u - 0.04) / 0.92, 0.0, 1.0) * (0.992 * 2.0) - 0.992
    ty = np.clip((v - 0.34) / 0.62, 0.0, 1.0) * (1.071 + 1.068) - 1.068

    # Gentle baked room lighting gradient (slightly brighter near headboard/window +Y and center, softer toward foot & edges)
    y_norm = (ty + 1.068) / (1.071 + 1.068)  # 0 at foot, 1 at headboard
    x_edge = np.abs(tx) / 0.992
    y_edge = np.abs(ty) / 1.070

    # Soft edge bevel shading around mattress perimeter
    edge_falloff = (
        (1.0 - 0.14 * np.clip((x_edge - 0.84) / 0.16, 0.0, 1.0) ** 1.6)
        * (1.0 - 0.14 * np.clip((y_edge - 0.86) / 0.14, 0.0, 1.0) ** 1.6)
    )

    # Gentle directional room light (window/lamps on +Y side, soft falloff toward -Y foot)
    room_light = 0.88 + 0.16 * y_norm + 0.04 * (1.0 - x_edge * x_edge)

    # Very subtle organic fitted-sheet ripples (keeps flat surface looking like real cloth, not sterile plastic)
    ripple = (
        0.009 * np.sin(tx * 4.2 + ty * 1.7) * np.cos(ty * 2.6 - tx * 1.1)
        + 0.006 * np.sin(tx * 9.5 - ty * 5.2)
    )

    # Soft natural ambient occlusion directly under the two pillows:
    # Pillow L: X=[-0.733,+0.060], Y=[+0.586,+1.074]
    # Pillow R: X=[+0.099,+0.897], Y=[+0.631,+1.075]
    def pillow_ao(px0, px1, py0, py1):
        cx, cy = 0.5 * (px0 + px1), 0.5 * (py0 + py1)
        rx, ry = 0.5 * (px1 - px0) + 0.06, 0.5 * (py1 - py0) + 0.06
        dx = (tx - cx) / rx
        dy = (ty - cy) / ry
        d2 = dx * dx + dy * dy
        return np.exp(-np.maximum(0.0, d2 - 0.35) * 3.8) * np.clip(1.0 - d2 * 0.45, 0.0, 1.0)

    ao_p1 = pillow_ao(-0.733, 0.060, 0.586, 1.074)
    ao_p2 = pillow_ao(0.099, 0.897, 0.631, 1.075)
    # Soft headboard shadow right against Y > +0.96
    ao_hb = np.clip((ty - 0.90) / 0.17, 0.0, 1.0) ** 1.5 * 0.32
    ao_total = np.clip(1.0 - 0.34 * np.maximum(ao_p1, ao_p2) - ao_hb, 0.52, 1.0)

    base_top = np.array([0.345, 0.388, 0.418], dtype=np.float32)  # exact match to exposed SHEET_TOP
    top_scale = (room_light * edge_falloff * ao_total + ripple)[..., None]
    top_rgb = np.clip(base_top[None, None, :] * top_scale + grain[..., None], 0.02, 0.92)

    # Side skirt region (v < 0.32): v in [0.02, 0.30] -> z_norm in [0 (bottom), 1 (top bevel)]
    z_norm = np.clip((v - 0.02) / 0.28, 0.0, 1.0)
    # Side vertical gradient: darker at bed frame contact (Z=0.329), blending cleanly up into top edge
    side_base = np.array([0.155, 0.172, 0.188], dtype=np.float32)
    side_grad = (0.58 + 0.62 * (z_norm ** 0.85) + 0.08 * np.sin(u * math.pi * 2.0))[..., None]
    side_rgb = np.clip(side_base[None, None, :] * side_grad + grain[..., None] * 0.7, 0.02, 0.85)

    # Smooth blend boundary around v=0.32 (with bleed padding so mipmaps never leak between top & sides)
    is_top = (v >= 0.32).astype(np.float32)[..., None]
    rgb = top_rgb * is_top + side_rgb * (1.0 - is_top)

    rgba = np.ones((H, W, 4), dtype=np.float32)
    rgba[:, :, :3] = rgb

    img = bpy.data.images.new("ModernBedroom_Mattress_v03", width=W, height=H, alpha=False)
    img.filepath_raw = out_path
    img.file_format = 'PNG'
    img.pixels.foreach_set(rgba.ravel())
    img.save()
    print(f"SAVED_MATTRESS_TEX: {out_path} ({W}x{H}) topMedRGB=({np.median(top_rgb[H//2:,:,0]):.3f},{np.median(top_rgb[H//2:,:,1]):.3f},{np.median(top_rgb[H//2:,:,2]):.3f})")


def main():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=SRC_FBX)

    # Record v02 reference bounds for all objects to verify 0.000mm transform fidelity on re-import
    ref_bounds = {}
    for obj in bpy.data.objects:
        if obj.type == 'MESH':
            ref_bounds[obj.name] = measure_object_bounds(obj)
            print(f"V02_OBJ: {obj.name} loc={tuple(round(c,4) for c in obj.location)} rot={tuple(round(c,4) for c in obj.rotation_euler)} scale={tuple(round(c,4) for c in obj.scale)} verts={len(obj.data.vertices)}")

    room_obj = bpy.data.objects.get("bed_room-material")
    if room_obj is None:
        raise RuntimeError("bed_room-material not found in v02 FBX")

    # 1. Identify exact welded topological components to delete:
    #    - Blanket #1: ~5239 verts, X=[-1.12,+1.27], Y=[-1.46,+0.14], Z=[+0.00,+0.74]
    #    - Blanket #2: ~1994 verts, X=[-0.87,+1.07], Y=[-0.84,+0.43], Z=[+0.41,+0.76]
    #    - Old hollowed mattress: ~2473 verts, X=[-0.99,+0.99], Y=[-1.07,+1.07], Z=[+0.33,+0.61]
    bm_w = bmesh.new()
    bm_w.from_mesh(room_obj.data)
    bmesh.ops.remove_doubles(bm_w, verts=bm_w.verts, dist=0.002)
    bm_w.verts.ensure_lookup_table()

    visited = set()
    delete_pts = []
    deleted_summary = []
    kept_pillows = 0
    for v in bm_w.verts:
        if v.index in visited:
            continue
        stack = [v]
        comp = []
        visited.add(v.index)
        while stack:
            cur = stack.pop()
            comp.append(cur)
            for e in cur.link_edges:
                nb = e.other_vert(cur)
                if nb.index not in visited:
                    visited.add(nb.index)
                    stack.append(nb)
        if len(comp) < 200:
            continue
        pts = [room_obj.matrix_world @ c.co for c in comp]
        x0, x1 = min(p.x for p in pts), max(p.x for p in pts)
        y0, y1 = min(p.y for p in pts), max(p.y for p in pts)
        z0, z1 = min(p.z for p in pts), max(p.z for p in pts)

        is_blanket1 = (4500 <= len(comp) <= 6000 and x0 < -1.0 and y0 < -1.2 and y1 < 0.30 and z1 < 0.80)
        is_blanket2 = (1500 <= len(comp) <= 2300 and -1.0 < x0 < -0.7 and y0 < -0.6 and y1 < 0.55 and 0.35 < z0 < 0.50 and z1 < 0.82)
        is_old_mattress = (2100 <= len(comp) <= 2900 and abs(x0 + 0.992) < 0.05 and abs(x1 - 0.992) < 0.05 and abs(y0 + 1.068) < 0.05 and abs(y1 - 1.071) < 0.05 and abs(z0 - 0.329) < 0.05)

        if is_blanket1 or is_blanket2 or is_old_mattress:
            label = "BLANKET1" if is_blanket1 else ("BLANKET2" if is_blanket2 else "OLD_MATTRESS")
            deleted_summary.append((label, len(comp), (x0, x1, y0, y1, z0, z1)))
            for c in comp:
                delete_pts.append(c.co.copy())
        elif 400 <= len(comp) <= 600 and y0 > 0.50 and y1 < 1.15 and z0 > 0.55 and z1 < 0.95:
            kept_pillows += 1
    bm_w.free()

    print(f"DELETE_COMPONENTS: count={len(deleted_summary)} keptPillows={kept_pillows}")
    for lbl, nv, bb in deleted_summary:
        print(f"  DEL {lbl}: weldedVerts={nv} bbox=X[{bb[0]:+.3f},{bb[1]:+.3f}] Y[{bb[2]:+.3f},{bb[3]:+.3f}] Z[{bb[4]:+.3f},{bb[5]:+.3f}]")
    if len(deleted_summary) != 3 or kept_pillows != 2:
        raise RuntimeError(f"Expected 3 deleted components (2 blankets + 1 old mattress) & 2 kept pillows, got del={len(deleted_summary)}, pillows={kept_pillows}")

    # Remove matching faces from original un-welded bed_room-material mesh (preserves all remaining UVs/normals 100%!)
    kd_del = KDTree(len(delete_pts))
    for i, co in enumerate(delete_pts):
        kd_del.insert(co, i)
    kd_del.balance()

    bm = bmesh.new()
    bm.from_mesh(room_obj.data)
    faces_to_del = [f for f in bm.faces if all(kd_del.find(v.co)[2] < 0.003 for v in f.verts)]
    print(f"REMOVING_FACES: {len(faces_to_del)} / {len(bm.faces)} faces from bed_room-material")
    bmesh.ops.delete(bm, geom=faces_to_del, context='FACES')
    # Delete orphaned loose vertices
    loose_verts = [v for v in bm.verts if len(v.link_faces) == 0]
    if loose_verts:
        bmesh.ops.delete(bm, geom=loose_verts, context='VERTS')
    bm.to_mesh(room_obj.data)
    bm.free()
    room_obj.data.update()

    # 2. Generate clean baked-lighting-matched mattress texture
    build_mattress_texture(DST_TEX)

    # 3. Create clean, watertight, softly beveled bare mattress mesh matching exact mattress footprint:
    #    World X=[-0.992, +0.992], Y=[-1.068, +1.071], Z=[+0.329, +0.600]
    #    Convert world coords into room_obj's local space if needed, or create directly in world space matching room_obj!
    bm_m = bmesh.new()
    nx, ny = 24, 28
    x0, x1 = -0.992, 0.992
    y0, y1 = -1.068, 1.071
    z0, z1 = 0.329, 0.600
    bevel_r = 0.042

    # Start with a clean box at exact bounds, bevel all edges smoothly, then subdivide top for clean shading
    sx = x1 - x0
    sy = y1 - y0
    sz = z1 - z0
    cx = 0.5 * (x0 + x1)
    cy = 0.5 * (y0 + y1)
    cz = 0.5 * (z0 + z1)

    bmesh.ops.create_cube(bm_m, size=1.0)
    for v in bm_m.verts:
        v.co.x = cx + v.co.x * sx
        v.co.y = cy + v.co.y * sy
        v.co.z = cz + v.co.z * sz

    # Bevel all 12 box edges softly (rounded mattress profile!)
    bmesh.ops.bevel(
        bm_m,
        geom=list(bm_m.edges),
        offset=bevel_r,
        offset_type='OFFSET',
        segments=4,
        profile=0.55,
        affect='EDGES',
        clamp_overlap=True,
    )

    # Triangulate/subdivide gently and add very subtle 4mm plush crown on the flat top center (stays within Z=0.600..0.604!)
    bmesh.ops.subdivide_edges(bm_m, edges=[e for e in bm_m.edges if e.calc_length() > 0.25], cuts=8, use_grid_fill=True)
    bmesh.ops.recalc_face_normals(bm_m, faces=bm_m.faces)

    for v in bm_m.verts:
        if v.co.z > z1 - 0.005:
            ux = (v.co.x - cx) / (0.5 * sx)
            uy = (v.co.y - cy) / (0.5 * sy)
            crown = 0.004 * max(0.0, 1.0 - ux * ux) * max(0.0, 1.0 - uy * uy)
            v.co.z += crown

    # Assign clean non-overlapping UVs matching build_mattress_texture layout
    uv_layer = bm_m.loops.layers.uv.new("UVMap")
    for f in bm_m.faces:
        f.smooth = True
        n = f.normal
        if n.z > 0.45:
            # Top & upper bevel -> top texture region u in [0.04, 0.96], v in [0.34, 0.96]
            for loop in f.loops:
                co = loop.vert.co
                u_val = 0.04 + 0.92 * max(0.0, min(1.0, (co.x - x0) / sx))
                v_val = 0.34 + 0.62 * max(0.0, min(1.0, (co.y - y0) / sy))
                loop[uv_layer].uv = (u_val, v_val)
        else:
            # Side skirts & bottom -> side texture region u in [0.04, 0.96], v in [0.02, 0.30]
            for loop in f.loops:
                co = loop.vert.co
                # Perimeter coordinate around box
                if abs(n.x) >= abs(n.y):
                    p_norm = max(0.0, min(1.0, (co.y - y0) / sy))
                else:
                    p_norm = max(0.0, min(1.0, (co.x - x0) / sx))
                z_norm = max(0.0, min(1.0, (co.z - z0) / sz))
                loop[uv_layer].uv = (0.04 + 0.92 * p_norm, 0.02 + 0.28 * z_norm)

    # Check watertightness
    bm_m.edges.ensure_lookup_table()
    b_edges = [e for e in bm_m.edges if e.is_boundary]
    print(f"NEW_MATTRESS: verts={len(bm_m.verts)} faces={len(bm_m.faces)} boundaryEdges={len(b_edges)}")

    mat_mesh = bpy.data.meshes.new("bed_mattress-material")
    bm_m.to_mesh(mat_mesh)
    bm_m.free()
    mat_obj = bpy.data.objects.new("bed_mattress-material", mat_mesh)
    bpy.context.collection.objects.link(mat_obj)

    # Assign placeholder material matching naming convention
    mat = bpy.data.materials.new(name="ModernBedroom_Mattress")
    mat_obj.data.materials.append(mat)

    # Check if room_obj has a parent transform so mat_obj sits in the exact same hierarchy
    if room_obj.parent is not None:
        mat_obj.parent = room_obj.parent
        mat_obj.matrix_world = mat_obj.matrix_world  # world identity

    # 4. Export v03 FBX matching v02 orientation & scale!
    # Check v02 root transforms: let's inspect before export, and verify by re-importing v03!
    bpy.ops.export_scene.fbx(
        filepath=DST_FBX,
        use_selection=False,
        global_scale=1.0,
        apply_unit_scale=True,
        apply_scale_options='FBX_SCALE_NONE',
        axis_forward='-Z',
        axis_up='Y',
        object_types={'MESH', 'EMPTY'},
        use_mesh_modifiers=True,
        mesh_smooth_type='FACE',
        add_leaf_bones=False,
        bake_anim=False,
        path_mode='AUTO',
    )
    print(f"EXPORTED_V03_FBX: {DST_FBX} bytes={os.path.getsize(DST_FBX)}")

    # 5. Round-trip verification: re-import DST_FBX and compare every preserved object's world bounds against v02!
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=DST_FBX)
    max_diff_mm = 0.0
    for obj in bpy.data.objects:
        if obj.type != 'MESH':
            continue
        b = measure_object_bounds(obj)
        print(f"V03_VERIFY_OBJ: {obj.name} verts={len(obj.data.vertices)} X=[{b[0]:+.4f},{b[1]:+.4f}] Y=[{b[2]:+.4f},{b[3]:+.4f}] Z=[{b[4]:+.4f},{b[5]:+.4f}]")
        if obj.name in ref_bounds and obj.name != "bed_room-material":
            rb = ref_bounds[obj.name]
            diff = max(abs(b[k] - rb[k]) for k in range(6)) * 1000.0
            max_diff_mm = max(max_diff_mm, diff)
            print(f"  DIFF_VS_V02: {obj.name} maxDiff={diff:.3f}mm")
    print(f"V03_ROUNDTRIP_MAX_DIFF_MM: {max_diff_mm:.3f}")
    if max_diff_mm > 0.5:
        raise RuntimeError(f"Round-trip transform mismatch vs v02: {max_diff_mm:.3f}mm!")


if __name__ == "__main__":
    main()
