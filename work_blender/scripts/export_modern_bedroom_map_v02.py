"""Export Modern Bedroom v02 FBX with added Right Wall, Front Wall (matching left white wall & ceiling),
baseboards, and a 3D recessed modern bedroom door on the right side of the front wall (as seen from the
initial camera position).

All 4 original GLB meshes (bed_room-material, light-material, rien-material, sky-material) are preserved
100% intact (49,683 verts / 46,927 polys); never modifies assets_raw/.

Coordinate verification (initial Scene_Lap Bed mode: map rotated 180 deg Y in Unity):
  - Initial camera sits on bed headboard side (+Y_b -> +Z_u) looking toward -Y_b (-Z_u).
  - Camera's LEFT  = +X_b (+3.096, existing white window wall)
  - Camera's RIGHT = -X_b (-2.586, NEW Right Wall, inward normal +X_b)
  - Camera's FRONT = -Y_b (-3.710, NEW Front Wall, inward normal +Y_b)
  - Front Wall right-side Door = x_b in [-1.90, -1.00], z_b in [0.00, 2.10] (~19 deg right of initial view)
"""
import json
import math
import os
import shutil
import bpy
import bmesh
from mathutils import Vector

GLB_PATH = os.path.abspath("assets_raw/map/modern_bedroom_-_baking.glb")
READY_FBX = os.path.abspath("assets_ready/maps/modern_bedroom_baking_v02.fbx")
UNITY_MAP_DIR = os.path.abspath("unity_project/Assets/GameMaps/ModernBedroom")
UNITY_FBX = os.path.join(UNITY_MAP_DIR, "modern_bedroom_baking_v02.fbx")
ADDED_TEX = os.path.join(UNITY_MAP_DIR, "Textures", "ModernBedroom_AddedWalls_v02.png")

os.makedirs(os.path.dirname(READY_FBX), exist_ok=True)
os.makedirs(UNITY_MAP_DIR, exist_ok=True)


def add_quad(bm, uv_layer, pts, uvs):
    """Create a quad face with explicit CCW winding (normal pointing inward) and UVs."""
    vs = [bm.verts.new(Vector(p)) for p in pts]
    f = bm.faces.new(vs)
    for loop, uv in zip(f.loops, uvs):
        loop[uv_layer].uv = uv
    return f


def add_box(bm, uv_layer, x0, x1, y0, y1, z0, z1, uv_rect, skip_faces=(), side_uv_rect=None):
    """Create an axis-aligned 3D box with outward normals and clean UV rect mapping (+Y uses uv_rect, returns use side_uv_rect)."""
    u0, u1, v0, v1 = uv_rect
    su0, su1, sv0, sv1 = side_uv_rect if side_uv_rect is not None else uv_rect
    # 6 faces with outward CCW winding
    faces = {
        "+Y": ([(x1, y1, z0), (x0, y1, z0), (x0, y1, z1), (x1, y1, z1)], [(u0, v0), (u1, v0), (u1, v1), (u0, v1)]),
        "-Y": ([(x0, y0, z0), (x1, y0, z0), (x1, y0, z1), (x0, y0, z1)], [(su0, sv0), (su1, sv0), (su1, sv1), (su0, sv1)]),
        "+X": ([(x1, y0, z0), (x1, y1, z0), (x1, y1, z1), (x1, y0, z1)], [(su0, sv0), (su1, sv0), (su1, sv1), (su0, sv1)]),
        "-X": ([(x0, y1, z0), (x0, y0, z0), (x0, y0, z1), (x0, y1, z1)], [(su0, sv0), (su1, sv0), (su1, sv1), (su0, sv1)]),
        "+Z": ([(x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1)], [(su0, sv0), (su1, sv0), (su1, sv1), (su0, sv1)]),
        "-Z": ([(x0, y1, z0), (x1, y1, z0), (x1, y0, z0), (x0, y0, z0)], [(su0, sv0), (su1, sv0), (su1, sv1), (su0, sv1)]),
    }
    for key, (pts, uvs) in faces.items():
        if key not in skip_faces:
            add_quad(bm, uv_layer, pts, uvs)


def build_added_walls_and_door_mesh():
    me = bpy.data.meshes.new("added_walls_door-material")
    obj = bpy.data.objects.new("added_walls_door-material", me)
    bpy.context.collection.objects.link(obj)

    bm = bmesh.new()
    uv_layer = bm.loops.layers.uv.new("UVMap")

    # Exact room coordinates measured from modern_bedroom_-_baking.glb
    X_RIGHT = -2.586       # 5mm inside outer rien shell (-2.591)
    X_LEFT = 3.105         # meets existing left window wall (+3.096) cleanly
    X_SLOPE_START = 1.872  # where flat ceiling (4.286) begins sloping down to 3.099 at X_LEFT
    Y_FRONT = -3.710       # 23mm inside outer rien shell (-3.733), leaving space for 16mm recessed door leaf!
    Y_BACK = 1.035         # meets existing headboard back wall (+1.025) cleanly
    Z_FLOOR = -0.005       # 5mm below floor (0.000) for zero light leak
    Z_CEIL = 4.296         # 10mm above flat ceiling (4.286) for zero light leak
    Z_LEFT_TOP = 3.105     # meets sloped skylight ceiling at X_LEFT (3.099)

    # Door geometry on Front Wall (right side from initial camera: x_b in [-1.90, -1.00], z_b in [0.00, 2.10])
    D_X0 = -1.900          # right edge of door leaf (hinge side)
    D_X1 = -1.000          # left edge of door leaf (handle side, closer to room center)
    D_Z0 = 0.000
    D_Z1 = 2.100
    F_W = 0.070            # door casing width (7cm)
    F_Y_PROUD = Y_FRONT + 0.022  # casing projects 2.2cm inward into room
    D_Y_LEAF = Y_FRONT - 0.016   # door leaf recessed 1.6cm behind wall (still 7mm inside rien at -3.733!)

    # UV helper for Front Wall (u in [0.02, 0.54], v in [0.52, 0.98])
    def fw_uv(x, z):
        # u=0.02 at X_LEFT (+3.105), u=0.54 at X_RIGHT (-2.586)
        u = 0.02 + 0.52 * ((X_LEFT - x) / (X_LEFT - X_RIGHT))
        v = 0.52 + 0.46 * ((z - 0.0) / (Z_CEIL - 0.0))
        return (u, v)

    # UV helper for Right Wall (u in [0.02, 0.48], v in [0.02, 0.48])
    def rw_uv(y, z):
        # u=0.02 at Y_FRONT (-3.710), u=0.48 at Y_BACK (+1.035)
        u = 0.02 + 0.46 * ((y - Y_FRONT) / (Y_BACK - Y_FRONT))
        v = 0.02 + 0.46 * ((z - 0.0) / (Z_CEIL - 0.0))
        return (u, v)

    # Helper to compute exact front-wall ceiling Z at any X
    def front_ceil_z(x):
        if x <= X_SLOPE_START:
            return Z_CEIL
        t = (x - X_SLOPE_START) / (X_LEFT - X_SLOPE_START)
        return Z_CEIL * (1.0 - t) + Z_LEFT_TOP * t

    # =========================================================================
    # 1. RIGHT WALL (x = X_RIGHT, normal = +X inward)
    #    Subdivided 4x4 grid for crisp interpolation
    # =========================================================================
    ny, nz = 4, 4
    ys_rw = [Y_FRONT + (Y_BACK - Y_FRONT) * i / ny for i in range(ny + 1)]
    zs_rw = [Z_FLOOR + (Z_CEIL - Z_FLOOR) * j / nz for j in range(nz + 1)]
    for i in range(ny):
        for j in range(nz):
            y0, y1 = ys_rw[i], ys_rw[i + 1]
            z0, z1 = zs_rw[j], zs_rw[j + 1]
            # Normal +X: (y0,z0)->(y1,z0)->(y1,z1)->(y0,z1) => (0,dy,0)x(0,0,dz)=(+dy*dz,0,0) = +X!
            pts = [(X_RIGHT, y0, z0), (X_RIGHT, y1, z0), (X_RIGHT, y1, z1), (X_RIGHT, y0, z1)]
            uvs = [rw_uv(y0, z0), rw_uv(y1, z0), rw_uv(y1, z1), rw_uv(y0, z1)]
            add_quad(bm, uv_layer, pts, uvs)

    # =========================================================================
    # 2. FRONT WALL (y = Y_FRONT, normal = +Y inward) WITH CLEAN DOOR CUTOUT!
    #    Normal +Y: (x1,z0)->(x0,z0)->(x0,z1)->(x1,z1) where x1 > x0 => (-dx,0,0)x(0,0,dz)=(0,+dx*dz,0) = +Y!
    # =========================================================================
    def add_fw_quad(xa, xb, za, zb, za_top=None, zb_top=None):
        """xa < xb; quad facing +Y inward."""
        z_a1 = zb if za_top is None else za_top
        z_b1 = zb if zb_top is None else zb_top
        pts = [(xb, Y_FRONT, za), (xa, Y_FRONT, za), (xa, Y_FRONT, z_a1), (xb, Y_FRONT, z_b1)]
        uvs = [fw_uv(xb, za), fw_uv(xa, za), fw_uv(xa, z_a1), fw_uv(xb, z_b1)]
        add_quad(bm, uv_layer, pts, uvs)

    # 2a..2d: Cut the Front Wall opening strictly BEHIND the outer door casing (tucked 10mm inside casing!)
    #         so the white wall NEVER touches or Z-fights with the inner jamb faces (D_X0, D_X1, D_Z1)!
    CUT_X0 = D_X0 - F_W + 0.010   # -1.960 (60mm outside right inner jamb -1.900!)
    CUT_X1 = D_X1 + F_W - 0.010   # -0.940 (60mm outside left inner jamb -1.000!)
    CUT_Z1 = D_Z1 + F_W - 0.010   # +2.160 (60mm above top inner header +2.100!)

    # 2a. Right strip beside door: x in [X_RIGHT, CUT_X0], z in [Z_FLOOR, Z_CEIL]
    add_fw_quad(X_RIGHT, CUT_X0, Z_FLOOR, CUT_Z1)
    add_fw_quad(X_RIGHT, CUT_X0, CUT_Z1, Z_CEIL)
    # 2b. Above door header: x in [CUT_X0, CUT_X1], z in [CUT_Z1, Z_CEIL]
    add_fw_quad(CUT_X0, CUT_X1, CUT_Z1, Z_CEIL)
    # 2c. Center-left section up to slope start: x in [CUT_X1, X_SLOPE_START]
    xm = 0.5 * (CUT_X1 + X_SLOPE_START)
    add_fw_quad(CUT_X1, xm, Z_FLOOR, CUT_Z1)
    add_fw_quad(CUT_X1, xm, CUT_Z1, Z_CEIL)
    add_fw_quad(xm, X_SLOPE_START, Z_FLOOR, CUT_Z1)
    add_fw_quad(xm, X_SLOPE_START, CUT_Z1, Z_CEIL)
    # 2d. Sloped left section under skylight: x in [X_SLOPE_START, X_LEFT]
    add_fw_quad(X_SLOPE_START, X_LEFT, Z_FLOOR, CUT_Z1)
    add_fw_quad(X_SLOPE_START, X_LEFT, CUT_Z1, Z_CEIL, za_top=front_ceil_z(X_SLOPE_START), zb_top=front_ceil_z(X_LEFT))

    # =========================================================================
    # 3. 3D ARCHITECTURAL DOOR (Recessed Leaf + Seamless Casing/Jambs + Lever Handle + Hinges)
    # =========================================================================
    UV_DOOR = (0.58, 0.78, 0.04, 0.50)
    # Pinpoint UV boxes (0.002 x 0.002 = 4 texels) in the dead center of each solid-color atlas patch
    # so grazing-angle 4cm jamb/header return faces NEVER trigger high mip levels or bleed into white wall/metal!
    UV_FRAME_FRONT = (0.844, 0.846, 0.259, 0.261)
    UV_FRAME_SIDE = (0.934, 0.936, 0.259, 0.261)
    UV_BASE = (0.678, 0.682, 0.55, 0.71)
    UV_METAL = (0.888, 0.892, 0.74, 0.76)

    # 3a. Recessed Door Leaf: overlaps 6mm cleanly behind jambs/header so ZERO open air gap or white bleed!
    add_box(
        bm, uv_layer,
        D_X0 - 0.006, D_X1 + 0.006,
        D_Y_LEAF - 0.010, D_Y_LEAF,
        Z_FLOOR, D_Z1 + 0.006,
        UV_DOOR, skip_faces=("-Y", "-Z", "+Z", "+X", "-X"),
    )

    # 3b. Clean non-overlapping 3D Door Frame & Jambs (full-width top header resting squarely on left & right jambs!)
    #     Front face (+Y) uses uniform UV_FRAME_FRONT; side returns & inner reveal faces use darker UV_FRAME_SIDE!
    #     Right jamb (x in [D_X0 - F_W, D_X0], z in [Z_FLOOR, D_Z1])
    add_box(
        bm, uv_layer,
        D_X0 - F_W, D_X0,
        D_Y_LEAF - 0.002, F_Y_PROUD,
        Z_FLOOR, D_Z1,
        UV_FRAME_FRONT, skip_faces=("-Y", "-Z", "+Z"), side_uv_rect=UV_FRAME_SIDE,
    )
    #     Left jamb (x in [D_X1, D_X1 + F_W], z in [Z_FLOOR, D_Z1])
    add_box(
        bm, uv_layer,
        D_X1, D_X1 + F_W,
        D_Y_LEAF - 0.002, F_Y_PROUD,
        Z_FLOOR, D_Z1,
        UV_FRAME_FRONT, skip_faces=("-Y", "-Z", "+Z"), side_uv_rect=UV_FRAME_SIDE,
    )
    #     Full-width top header (x in [D_X0 - F_W, D_X1 + F_W], z in [D_Z1, D_Z1 + F_W]) — zero corner step/Z-fight!
    add_box(
        bm, uv_layer,
        D_X0 - F_W, D_X1 + F_W,
        D_Y_LEAF - 0.002, F_Y_PROUD,
        D_Z1, D_Z1 + F_W,
        UV_FRAME_FRONT, skip_faces=("-Y",), side_uv_rect=UV_FRAME_SIDE,
    )
    #     Subtle threshold strip at floor under door (z in [0, 0.006])
    add_box(
        bm, uv_layer,
        D_X0, D_X1,
        D_Y_LEAF - 0.002, Y_FRONT + 0.008,
        Z_FLOOR, 0.006,
        UV_FRAME_SIDE, skip_faces=("-Y", "-Z"), side_uv_rect=UV_FRAME_SIDE,
    )

    # 3c. Sleek Modern Lever Handle + Rose Plate + Keyhole Escutcheon (on left edge D_X1 - 0.075, z = 1.00m)
    hx = D_X1 - 0.075
    hz = 1.000
    # Rose backplate (5.2cm x 5.2cm x 0.9cm)
    add_box(bm, uv_layer, hx - 0.026, hx + 0.026, D_Y_LEAF, D_Y_LEAF + 0.009, hz - 0.026, hz + 0.026, UV_METAL, skip_faces=("-Y",))
    # Lever neck / shank (projecting 5.2cm toward +Y)
    add_box(bm, uv_layer, hx - 0.010, hx + 0.010, D_Y_LEAF + 0.009, D_Y_LEAF + 0.056, hz - 0.010, hz + 0.010, UV_METAL, skip_faces=("-Y",))
    # Horizontal lever grip (12.5cm pointing toward door center -X from hx)
    add_box(bm, uv_layer, hx - 0.125, hx + 0.012, D_Y_LEAF + 0.044, D_Y_LEAF + 0.062, hz - 0.011, hz + 0.011, UV_METAL)
    # Small lower lock/thumb-turn escutcheon (z = 0.915m)
    add_box(bm, uv_layer, hx - 0.018, hx + 0.018, D_Y_LEAF, D_Y_LEAF + 0.007, hz - 0.095, hz - 0.060, UV_METAL, skip_faces=("-Y",))

    # 3d. Two subtle satin-metal hinge barrels on right edge (D_X0 + 0.002)
    for hgz in (0.35, 1.75):
        add_box(bm, uv_layer, D_X0 - 0.004, D_X0 + 0.010, D_Y_LEAF, D_Y_LEAF + 0.016, hgz - 0.045, hgz + 0.045, UV_METAL, skip_faces=("-Y",))

    # =========================================================================
    # 4. 3D ARCHITECTURAL BASEBOARDS (8cm tall x 1.2cm thick along both new walls)
    # =========================================================================
    BB_H = 0.080
    BB_T = 0.012
    UV_BASE_SIDE = (0.678, 0.682, 0.628, 0.632)
    # Right Wall baseboard
    add_box(bm, uv_layer, X_RIGHT, X_RIGHT + BB_T, Y_FRONT, Y_BACK, Z_FLOOR, BB_H, UV_BASE_SIDE, skip_faces=("-X", "-Z"), side_uv_rect=UV_BASE_SIDE)
    # Front Wall baseboard (right of door)
    add_box(bm, uv_layer, X_RIGHT + BB_T, D_X0 - F_W, Y_FRONT, Y_FRONT + BB_T, Z_FLOOR, BB_H, UV_BASE, skip_faces=("-Y", "-Z"), side_uv_rect=UV_BASE_SIDE)
    # Front Wall baseboard (left of door)
    add_box(bm, uv_layer, D_X1 + F_W, X_LEFT, Y_FRONT, Y_FRONT + BB_T, Z_FLOOR, BB_H, UV_BASE, skip_faces=("-Y", "-Z"), side_uv_rect=UV_BASE_SIDE)

    bm.to_mesh(me)
    me.update()
    v_cnt = len(me.vertices)
    p_cnt = len(me.polygons)
    bm.free()

    # Assign clean material referencing ModernBedroom_AddedWalls_v02.png
    mat = bpy.data.materials.new("ModernBedroom_AddedWalls")
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = next((n for n in nt.nodes if n.type == "BSDF_PRINCIPLED"), None)
    if bsdf and os.path.isfile(ADDED_TEX):
        tex_node = nt.nodes.new("ShaderNodeTexImage")
        tex_node.image = bpy.data.images.load(ADDED_TEX, check_existing=False)
        nt.links.new(tex_node.outputs["Color"], bsdf.inputs["Base Color"])
        nt.nodes.active = tex_node
    obj.data.materials.append(mat)
    return obj, v_cnt, p_cnt


def main():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.gltf(filepath=GLB_PATH)

    # Preserve all 4 original meshes cleanly (same exact unparent + transform_apply as v01!)
    bpy.ops.object.select_all(action="DESELECT")
    orig_meshes = [o for o in bpy.context.scene.objects if o.type == "MESH"]
    for o in orig_meshes:
        o.select_set(True)
    if orig_meshes:
        bpy.context.view_layer.objects.active = orig_meshes[0]
        bpy.ops.object.parent_clear(type="CLEAR_KEEP_TRANSFORM")
        bpy.ops.object.transform_apply(location=True, rotation=True, scale=True)

    orig_verts = sum(len(o.data.vertices) for o in orig_meshes)
    orig_polys = sum(len(o.data.polygons) for o in orig_meshes)

    # Build and add the new Right Wall + Front Wall + 3D Door mesh
    added_obj, added_verts, added_polys = build_added_walls_and_door_mesh()

    all_meshes = orig_meshes + [added_obj]
    bpy.ops.object.select_all(action="DESELECT")
    for o in all_meshes:
        o.select_set(True)
    bpy.context.view_layer.objects.active = all_meshes[0]

    bpy.ops.export_scene.fbx(
        filepath=READY_FBX,
        use_selection=True,
        object_types={"MESH"},
        use_mesh_modifiers=True,
        mesh_smooth_type="FACE",
        add_leaf_bones=False,
        bake_anim=False,
        apply_unit_scale=True,
        apply_scale_options="FBX_SCALE_ALL",
        axis_forward="-Z",
        axis_up="Y",
        path_mode="AUTO",
        embed_textures=False,
    )

    shutil.copy2(READY_FBX, UNITY_FBX)

    res = {
        "ok": True,
        "ready_fbx": READY_FBX,
        "unity_fbx": UNITY_FBX,
        "fbx_bytes": os.path.getsize(UNITY_FBX),
        "orig_meshes": len(orig_meshes),
        "orig_verts": orig_verts,
        "orig_polys": orig_polys,
        "added_mesh": added_obj.name,
        "added_verts": added_verts,
        "added_polys": added_polys,
        "total_meshes": len(all_meshes),
    }
    print("RESULT_JSON:" + json.dumps(res, ensure_ascii=False))


if __name__ == "__main__":
    main()
