import json
import math
import os
import bpy
import bmesh
import numpy as np
from mathutils import Vector


def rasterize_uv_triangles(uv_tris, width, height):
    """Rasterize list of ((u0,v0),(u1,v1),(u2,v2)) into a boolean (H, W) mask."""
    mask = np.zeros((height, width), dtype=bool)
    for (u0, v0), (u1, v1), (u2, v2) in uv_tris:
        x0, y0 = u0 * (width - 1), v0 * (height - 1)
        x1, y1 = u1 * (width - 1), v1 * (height - 1)
        x2, y2 = u2 * (width - 1), v2 * (height - 1)
        min_x = max(0, int(math.floor(min(x0, x1, x2))))
        max_x = min(width - 1, int(math.ceil(max(x0, x1, x2))))
        min_y = max(0, int(math.floor(min(y0, y1, y2))))
        max_y = min(height - 1, int(math.ceil(max(y0, y1, y2))))
        if min_x > max_x or min_y > max_y:
            continue
        xs = np.arange(min_x, max_x + 1, dtype=np.float32)
        ys = np.arange(min_y, max_y + 1, dtype=np.float32)
        gx, gy = np.meshgrid(xs, ys)
        denom = (y1 - y2) * (x0 - x2) + (x2 - x1) * (y0 - y2)
        if abs(denom) < 1e-8:
            continue
        w0 = ((y1 - y2) * (gx - x2) + (x2 - x1) * (gy - y2)) / denom
        w1 = ((y2 - y0) * (gx - x2) + (x0 - x2) * (gy - y2)) / denom
        w2 = 1.0 - w0 - w1
        inside = (w0 >= -1e-4) & (w1 >= -1e-4) & (w2 >= -1e-4)
        mask[min_y : max_y + 1, min_x : max_x + 1] |= inside
    return mask


def dilate_mask(mask, radius):
    m = mask.copy()
    for _ in range(radius):
        p = np.pad(m, 1, mode="edge")
        m = (
            p[1:-1, 1:-1] | p[:-2, 1:-1] | p[2:, 1:-1] | p[1:-1, :-2] | p[1:-1, 2:]
            | p[:-2, :-2] | p[:-2, 2:] | p[2:, :-2] | p[2:, 2:]
        )
    return m


def box_blur_float(arr, radius, passes=2):
    out = arr.astype(np.float32)
    for _ in range(passes):
        # Horizontal pass
        p = np.pad(out, ((0, 0), (radius, radius)) + ((0, 0),) * (out.ndim - 2), mode="edge")
        cs = np.cumsum(p, axis=1)
        cs = np.pad(cs, ((0, 0), (1, 0)) + ((0, 0),) * (out.ndim - 2), mode="constant")
        out = (cs[:, 2 * radius + 1 :] - cs[:, : -(2 * radius + 1)]) / float(2 * radius + 1)
        # Vertical pass
        p = np.pad(out, ((radius, radius), (0, 0)) + ((0, 0),) * (out.ndim - 2), mode="edge")
        cs = np.cumsum(p, axis=0)
        cs = np.pad(cs, ((1, 0), (0, 0)) + ((0, 0),) * (out.ndim - 2), mode="constant")
        out = (cs[2 * radius + 1 :, :] - cs[: -(2 * radius + 1), :]) / float(2 * radius + 1)
    return out


def load_rgba_np(path):
    img = bpy.data.images.load(path, check_existing=False)
    w, h = img.size[0], img.size[1]
    arr = np.empty(w * h * 4, dtype=np.float32)
    img.pixels.foreach_get(arr)
    bpy.data.images.remove(img)
    return arr.reshape((h, w, 4))


def save_rgba_np(arr, out_path, is_non_color=False):
    h, w, _ = arr.shape
    os.makedirs(os.path.dirname(out_path), exist_ok=True)
    img = bpy.data.images.new("TmpSaveImg", width=w, height=h, alpha=True, float_buffer=False)
    if is_non_color:
        img.colorspace_settings.name = "Non-Color"
    clipped = np.clip(arr, 0.0, 1.0).astype(np.float32)
    img.pixels.foreach_set(clipped.ravel())
    img.filepath_raw = out_path
    img.file_format = "PNG"
    img.save()
    bpy.data.images.remove(img)


def main():
    fbx_in = os.path.abspath("assets_raw/characters_fbx/Superhero_Male_FullBody.fbx")
    tex_in_dir = os.path.abspath("assets_raw/characters_fbx/textures")
    out_dir = os.path.abspath("assets_ready/characters")
    tex_out_dir = os.path.join(out_dir, "textures")
    tex_out_unity_nrm_dir = os.path.join(tex_out_dir, "Normals_Unity")
    fbx_out = os.path.join(out_dir, "Superhero_Male_HeadlessNoShorts_v01.fbx")
    os.makedirs(tex_out_dir, exist_ok=True)
    os.makedirs(tex_out_unity_nrm_dir, exist_ok=True)

    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=fbx_in)

    # 1. Remove Eyes and Eyebrows meshes completely
    removed_objs = []
    for name in ("Eyes", "Eyebrows"):
        o = bpy.data.objects.get(name)
        if o is not None:
            removed_objs.append(name)
            bpy.data.objects.remove(o, do_unlink=True)

    body = bpy.data.objects["SuperHero_Male"]
    me = body.data
    mw = body.matrix_world

    # 2. Collect UV triangles in the pelvis/thigh region BEFORE editing so we can remove shorts from textures accurately
    bm = bmesh.new()
    bm.from_mesh(me)
    bm.verts.ensure_lookup_table()
    bm.faces.ensure_lookup_table()
    uv_layer = bm.loops.layers.uv.active

    shorts_region_uv_tris = []
    skin_sample_uvs = []
    for f in bm.faces:
        cz = sum((mw @ v.co).z for v in f.verts) / len(f.verts)
        if 0.78 <= cz <= 1.14:
            uvs = [(float(l[uv_layer].uv.x), float(l[uv_layer].uv.y)) for l in f.loops]
            for k in range(1, len(uvs) - 1):
                shorts_region_uv_tris.append((uvs[0], uvs[k], uvs[k + 1]))
        elif (0.65 <= cz < 0.78) or (1.14 < cz <= 1.32):
            u = sum(float(l[uv_layer].uv.x) for l in f.loops) / len(f.loops)
            v_uv = sum(float(l[uv_layer].uv.y) for l in f.loops) / len(f.loops)
            skin_sample_uvs.append((u, v_uv))

    # 3. Remove Head vertices cleanly at upper-mid neck (world Z >= 1.565m) and cap the neck opening
    # Keep Armature's Head bone intact for Unity Humanoid Avatar compatibility!
    neck_cut_z = 1.565
    head_verts = [v for v in bm.verts if (mw @ v.co).z >= neck_cut_z]
    removed_head_verts = len(head_verts)
    bmesh.ops.delete(bm, geom=head_verts, context="VERTS")

    # Find open boundary edges near the neck cut and cap smoothly
    bm.edges.ensure_lookup_table()
    neck_boundary_edges = [
        e for e in bm.edges
        if e.is_boundary and all((mw @ v.co).z >= 1.48 for v in e.verts)
    ]
    cap_faces_created = 0
    if neck_boundary_edges:
        # Collect boundary verts and compute average UV & centroid for a clean cap
        bverts = list({v for e in neck_boundary_edges for v in e.verts})
        center_co = sum((v.co for v in bverts), Vector((0.0, 0.0, 0.0))) / len(bverts)
        # Slightly lower center by 3mm so cap looks clean and flat
        center_co.z -= 0.002
        # Average UV from neighboring loops on boundary verts
        u_sum, v_sum, uv_cnt = 0.0, 0.0, 0
        for v in bverts:
            for l in v.link_loops:
                u_sum += l[uv_layer].uv.x
                v_sum += l[uv_layer].uv.y
                uv_cnt += 1
        cap_uv = (u_sum / max(1, uv_cnt), v_sum / max(1, uv_cnt))

        center_v = bm.verts.new(center_co)
        # Assign neck_01 deform weight = 1.0 on cap center vertex
        dvert_layer = bm.verts.layers.deform.active
        neck_vg = body.vertex_groups.get("neck_01")
        if dvert_layer is not None and neck_vg is not None:
            center_v[dvert_layer][neck_vg.index] = 1.0

        for e in neck_boundary_edges:
            v1, v2 = e.verts[0], e.verts[1]
            try:
                f = bm.faces.new((v1, v2, center_v))
                for l in f.loops:
                    if l.vert == center_v:
                        l[uv_layer].uv = cap_uv
                    else:
                        # Copy UV from existing adjacent loop
                        copied = False
                        for ol in l.vert.link_loops:
                            if ol.face != f:
                                l[uv_layer].uv = ol[uv_layer].uv.copy()
                                copied = True
                                break
                        if not copied:
                            l[uv_layer].uv = cap_uv
                cap_faces_created += 1
            except ValueError:
                pass
        bmesh.ops.recalc_face_normals(bm, faces=bm.faces)

    # Also clean up 2 stray isolated 1-vert artifacts if any exist
    stray = [v for v in bm.verts if len(v.link_faces) == 0]
    if stray:
        bmesh.ops.delete(bm, geom=stray, context="VERTS")

    bm.to_mesh(me)
    me.update()
    remaining_verts = len(me.vertices)
    remaining_polys = len(me.polygons)
    bm.free()

    # 4. Remove shorts from BaseColor, Roughness, and Normal textures (only inside pelvis/thigh UV region!)
    albedo_in = os.path.join(tex_in_dir, "T_Superhero_Male_Dark.png")
    rough_in = os.path.join(tex_in_dir, "T_Superhero_Male_Roughness.png")
    nrm_ogl_in = os.path.join(tex_in_dir, "T_Superhero_Male_Normal.png")
    nrm_unity_in = os.path.join(tex_in_dir, "Normals Unity - Godot", "T_Superhero_Male_Normal.png")

    albedo = load_rgba_np(albedo_in)
    h, w, _ = albedo.shape

    region_mask = rasterize_uv_triangles(shorts_region_uv_tris, w, h)
    # Dilate region mask slightly to cover UV seam padding around shorts
    region_mask_pad = dilate_mask(region_mask, 8)

    # Detect shorts pixels strictly inside pelvis/thigh UV region:
    # Skin has warm chroma (R - B > 0.09 and R > 0.30); shorts are neutral dark grey (R - B < 0.08 or R < 0.38)
    r, g, b = albedo[:, :, 0], albedo[:, :, 1], albedo[:, :, 2]
    is_shorts_raw = region_mask_pad & ((r - b < 0.11) | (r < 0.38))
    # Expand shorts mask by 6px to cleanly eat anti-aliased dark borders & waistband shadow
    shorts_mask = dilate_mask(is_shorts_raw, 6)
    shorts_pixel_count = int(np.sum(shorts_mask))

    # Measure natural adjacent skin tone from skin pixels right outside shorts_mask
    skin_ring = dilate_mask(shorts_mask, 24) & (~shorts_mask) & ((r - b) > 0.12) & (r > 0.35)
    if np.sum(skin_ring) > 100:
        skin_rgb = np.median(albedo[skin_ring, :3], axis=0)
    else:
        skin_rgb = np.array([0.666, 0.460, 0.318], dtype=np.float32)

    # Create smooth alpha feather (radius 10px) for seamless skin blend
    soft_alpha = box_blur_float(shorts_mask.astype(np.float32), radius=8, passes=2)
    soft_alpha = np.clip(np.maximum(soft_alpha, shorts_mask.astype(np.float32)), 0.0, 1.0)
    # Preserve very subtle shading variation from shorts luminance so body contour stays natural (not flat plastic)
    luma = 0.299 * r + 0.587 * g + 0.114 * b
    luma_med = float(np.median(luma[shorts_mask])) if shorts_pixel_count > 0 else 0.20
    shade_ratio = np.clip(1.0 + (luma - luma_med) * 0.55, 0.88, 1.08)

    albedo_out = albedo.copy()
    for c in range(3):
        replacement = np.clip(skin_rgb[c] * shade_ratio, 0.0, 1.0)
        albedo_out[:, :, c] = albedo[:, :, c] * (1.0 - soft_alpha) + replacement * soft_alpha

    albedo_out_path = os.path.join(tex_out_dir, "T_Superhero_Male_Dark_NoShorts_v01.png")
    save_rgba_np(albedo_out, albedo_out_path, is_non_color=False)

    # Roughness: replace shorts roughness with surrounding skin median roughness
    rough = load_rgba_np(rough_in)
    skin_rough = np.median(rough[skin_ring, :3], axis=0) if np.sum(skin_ring) > 100 else np.array([0.55, 0.55, 0.55], dtype=np.float32)
    rough_out = rough.copy()
    for c in range(3):
        rough_out[:, :, c] = rough[:, :, c] * (1.0 - soft_alpha) + skin_rough[c] * soft_alpha
    rough_out_path = os.path.join(tex_out_dir, "T_Superhero_Male_Roughness_NoShorts_v01.png")
    save_rgba_np(rough_out, rough_out_path, is_non_color=True)

    # Normals (both OpenGL and Unity): flatten shorts seam/waistband bumps cleanly to neutral normal (0.5, 0.5, 1.0)
    def clean_normal_map(in_p, out_p):
        nrm = load_rgba_np(in_p)
        # Soften seam border (boundary band around shorts edge) and gently smooth interior shorts folds
        edge_band = dilate_mask(shorts_mask, 8) & (~dilate_mask(~shorts_mask, 8))
        nrm_alpha = np.clip(
            box_blur_float(edge_band.astype(np.float32), radius=6, passes=2) * 0.95
            + soft_alpha * 0.65,
            0.0, 0.95
        )
        neutral = np.array([0.5, 0.5, 1.0], dtype=np.float32)
        nrm_out = nrm.copy()
        for c in range(3):
            nrm_out[:, :, c] = nrm[:, :, c] * (1.0 - nrm_alpha) + neutral[c] * nrm_alpha
        save_rgba_np(nrm_out, out_p, is_non_color=True)

    nrm_ogl_out_path = os.path.join(tex_out_dir, "T_Superhero_Male_Normal_NoShorts_v01.png")
    clean_normal_map(nrm_ogl_in, nrm_ogl_out_path)
    nrm_unity_out_path = os.path.join(tex_out_unity_nrm_dir, "T_Superhero_Male_Normal_NoShorts_v01.png")
    if os.path.isfile(nrm_unity_in):
        clean_normal_map(nrm_unity_in, nrm_unity_out_path)

    # 5. Reassign cleaned textures to MI_Superhero_Male & purge unused materials
    mat = bpy.data.materials.get("MI_Superhero_Male")
    if mat and mat.use_nodes and mat.node_tree:
        for node in mat.node_tree.nodes:
            if node.type == "TEX_IMAGE" and node.image is not None:
                nm = node.image.name.lower()
                if "normal" in nm:
                    node.image.filepath = nrm_ogl_out_path
                    node.image.colorspace_settings.name = "Non-Color"
                    node.image.reload()
                elif "rough" in nm:
                    node.image.filepath = rough_out_path
                    node.image.colorspace_settings.name = "Non-Color"
                    node.image.reload()
                else:
                    node.image.filepath = albedo_out_path
                    node.image.reload()
                    mat.node_tree.nodes.active = node

    for m in list(bpy.data.materials):
        if m.users == 0:
            bpy.data.materials.remove(m)

    # 6. Export Unity-ready FBX (preserve Armature + edited Mesh, no leaf bones)
    bpy.ops.object.select_all(action="DESELECT")
    arm = bpy.data.objects.get("Armature")
    if arm:
        arm.select_set(True)
    body.select_set(True)
    bpy.context.view_layer.objects.active = arm if arm else body

    bpy.ops.export_scene.fbx(
        filepath=fbx_out,
        use_selection=True,
        object_types={"ARMATURE", "MESH"},
        bake_anim=False,
        add_leaf_bones=False,
        apply_unit_scale=True,
        path_mode="RELATIVE",
    )

    # Compute final bounds
    bmin = Vector((1e9, 1e9, 1e9))
    bmax = Vector((-1e9, -1e9, -1e9))
    for v in me.vertices:
        wp = mw @ v.co
        bmin.x = min(bmin.x, wp.x); bmin.y = min(bmin.y, wp.y); bmin.z = min(bmin.z, wp.z)
        bmax.x = max(bmax.x, wp.x); bmax.y = max(bmax.y, wp.y); bmax.z = max(bmax.z, wp.z)

    res = {
        "fbx_out": fbx_out,
        "textures_out": [albedo_out_path, rough_out_path, nrm_ogl_out_path, nrm_unity_out_path],
        "removed_objects": removed_objs,
        "removed_head_verts": removed_head_verts,
        "cap_faces_created": cap_faces_created,
        "remaining_verts": remaining_verts,
        "remaining_polys": remaining_polys,
        "shorts_pixels_cleaned": shorts_pixel_count,
        "skin_rgb_median": [round(float(x), 3) for x in skin_rgb],
        "bounds_min": [round(float(v), 4) for v in bmin],
        "bounds_max": [round(float(v), 4) for v in bmax],
        "size_m": [round(float(v), 4) for v in (bmax - bmin)],
        "armature_bones": len(arm.data.bones) if arm else 0,
        "file_size_bytes": os.path.getsize(fbx_out),
    }
    print("RESULT_JSON:" + json.dumps(res, ensure_ascii=False))


if __name__ == "__main__":
    main()
