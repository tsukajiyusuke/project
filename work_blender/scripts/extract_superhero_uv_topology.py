"""Extract UV island IDs, body/pelvis UV masks, and 3D UV-seam pixel pairs from Superhero_Male_FullBody.fbx.

All masks and pixel coordinates are saved in standard PIL top-down image space:
  px = int(round(u * (W - 1)))
  py = int(round((1.0 - v) * (H - 1)))
"""
import argparse
import json
import math
import os
import sys
import bpy
import bmesh
import numpy as np


def parse_args():
    argv = sys.argv[sys.argv.index("--") + 1 :] if "--" in sys.argv else []
    p = argparse.ArgumentParser()
    p.add_argument("--fbx", default="assets_raw/characters_fbx/Superhero_Male_FullBody.fbx")
    p.add_argument("--out", default="work_blender/superhero_uv_topology.npz")
    p.add_argument("--width", type=int, default=2048)
    p.add_argument("--height", type=int, default=2048)
    return p.parse_args(argv)


def rasterize_face_tris(bm_faces, uv_layer, W, H, face_island_id):
    body_mask = np.zeros((H, W), dtype=bool)
    island_map = np.full((H, W), -1, dtype=np.int16)
    pelvis_mask = np.zeros((H, W), dtype=bool)
    waist_band_mask = np.zeros((H, W), dtype=bool)
    return body_mask, island_map, pelvis_mask, waist_band_mask


def main():
    args = parse_args()
    fbx_in = os.path.abspath(args.fbx)
    out_npz = os.path.abspath(args.out)
    W, H = args.width, args.height
    os.makedirs(os.path.dirname(out_npz), exist_ok=True)

    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=fbx_in)

    body = bpy.data.objects["SuperHero_Male"]
    me = body.data
    mw = body.matrix_world

    bm = bmesh.new()
    bm.from_mesh(me)
    bm.verts.ensure_lookup_table()
    bm.edges.ensure_lookup_table()
    bm.faces.ensure_lookup_table()
    uv_layer = bm.loops.layers.uv.active

    # 1. Partition faces into UV-continuous islands
    def uv_continuous(e):
        if len(e.link_faces) != 2:
            return False
        f0, f1 = e.link_faces[0], e.link_faces[1]
        u0 = {l.vert.index: l[uv_layer].uv for l in f0.loops if l.vert in e.verts}
        u1 = {l.vert.index: l[uv_layer].uv for l in f1.loops if l.vert in e.verts}
        return all((u0[vi] - u1[vi]).length < 1e-3 for vi in u0)

    face_island = {}
    visited = set()
    next_island = 0
    for f in bm.faces:
        if f.index in visited:
            continue
        stack = [f]
        visited.add(f.index)
        while stack:
            cur = stack.pop()
            face_island[cur.index] = next_island
            for e in cur.edges:
                if uv_continuous(e):
                    for nf in e.link_faces:
                        if nf.index not in visited:
                            visited.add(nf.index)
                            stack.append(nf)
        next_island += 1

    # 2. Rasterize body_mask, island_map, pelvis_mask in PIL top-down coordinates
    body_mask = np.zeros((H, W), dtype=bool)
    pelvis_mask = np.zeros((H, W), dtype=bool)
    island_map = np.full((H, W), -1, dtype=np.int16)

    for f in bm.faces:
        cz = sum((mw @ v.co).z for v in f.verts) / len(f.verts)
        in_pelvis = (0.76 <= cz <= 1.15)
        isl = face_island[f.index]
        # Convert UV to PIL pixel coords (x = u*(W-1), y = (1-v)*(H-1))
        pts = [
            (float(l[uv_layer].uv.x) * (W - 1), (1.0 - float(l[uv_layer].uv.y)) * (H - 1))
            for l in f.loops
        ]
        for k in range(1, len(pts) - 1):
            (x0, y0), (x1, y1), (x2, y2) = pts[0], pts[k], pts[k + 1]
            min_x = max(0, int(math.floor(min(x0, x1, x2))))
            max_x = min(W - 1, int(math.ceil(max(x0, x1, x2))))
            min_y = max(0, int(math.floor(min(y0, y1, y2))))
            max_y = min(H - 1, int(math.ceil(max(y0, y1, y2))))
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
            inside = (w0 >= -1e-3) & (w1 >= -1e-3) & (w2 >= -1e-3)
            sub_b = body_mask[min_y : max_y + 1, min_x : max_x + 1]
            sub_b |= inside
            sub_i = island_map[min_y : max_y + 1, min_x : max_x + 1]
            sub_i[inside] = isl
            if in_pelvis:
                pelvis_mask[min_y : max_y + 1, min_x : max_x + 1] |= inside

    # 3. Extract dense 3D UV-seam pixel pairs in pelvis/waist/thigh zone (0.72 <= z <= 1.20)
    # Each pair links an interior pixel just inside face f0 to its 3D-identical partner just inside face f1!
    seam_pairs = []
    seam_edge_count = 0
    for e in bm.edges:
        if len(e.link_faces) != 2:
            continue
        cz = 0.5 * ((mw @ e.verts[0].co).z + (mw @ e.verts[1].co).z)
        if not (0.72 <= cz <= 1.20):
            continue
        f0, f1 = e.link_faces[0], e.link_faces[1]
        v0, v1 = e.verts[0], e.verts[1]
        u0_map = {l.vert.index: l[uv_layer].uv.copy() for l in f0.loops}
        u1_map = {l.vert.index: l[uv_layer].uv.copy() for l in f1.loops}
        a0, a1 = u0_map[v0.index], u0_map[v1.index]
        b0, b1 = u1_map[v0.index], u1_map[v1.index]
        if (a0 - b0).length < 1e-3 and (a1 - b1).length < 1e-3:
            continue
        seam_edge_count += 1

        # Compute face UV centroids so we nudge sampled seam points 0.5px inward into each face
        c_a = sum((l[uv_layer].uv for l in f0.loops), a0 * 0.0) / len(f0.loops)
        c_b = sum((l[uv_layer].uv for l in f1.loops), b0 * 0.0) / len(f1.loops)

        def to_px(uv_pt):
            return np.array([uv_pt.x * (W - 1), (1.0 - uv_pt.y) * (H - 1)], dtype=np.float32)

        pa0, pa1, pca = to_px(a0), to_px(a1), to_px(c_a)
        pb0, pb1, pcb = to_px(b0), to_px(b1), to_px(c_b)
        len_px = max(float(np.linalg.norm(pa1 - pa0)), float(np.linalg.norm(pb1 - pb0)))
        steps = max(4, int(math.ceil(len_px * 2.0)))

        # Unit inward nudge perpendicular to edge toward face centroid
        mid_a = 0.5 * (pa0 + pa1)
        in_a = pca - mid_a
        na = float(np.linalg.norm(in_a))
        in_a = (in_a / na * 0.75) if na > 1e-4 else np.zeros(2, dtype=np.float32)

        mid_b = 0.5 * (pb0 + pb1)
        in_b = pcb - mid_b
        nb = float(np.linalg.norm(in_b))
        in_b = (in_b / nb * 0.75) if nb > 1e-4 else np.zeros(2, dtype=np.float32)

        for s in range(steps + 1):
            t = s / float(steps)
            qa = pa0 * (1.0 - t) + pa1 * t + in_a
            qb = pb0 * (1.0 - t) + pb1 * t + in_b
            xa = max(0, min(W - 1, int(round(float(qa[0])))))
            ya = max(0, min(H - 1, int(round(float(qa[1])))))
            xb = max(0, min(W - 1, int(round(float(qb[0])))))
            yb = max(0, min(H - 1, int(round(float(qb[1])))))
            if body_mask[ya, xa] and body_mask[yb, xb]:
                seam_pairs.append((ya, xa, yb, xb))

    # Deduplicate seam pairs
    seam_pairs_arr = np.unique(np.asarray(seam_pairs, dtype=np.int32), axis=0) if seam_pairs else np.zeros((0, 4), dtype=np.int32)

    bm.free()
    np.savez_compressed(
        out_npz,
        body_mask=body_mask,
        pelvis_mask=pelvis_mask,
        island_map=island_map,
        seam_pairs=seam_pairs_arr,
    )
    print(
        "RESULT_JSON:"
        + json.dumps(
            {
                "status": "ok",
                "out_npz": out_npz,
                "body_pixels": int(np.sum(body_mask)),
                "pelvis_pixels": int(np.sum(pelvis_mask)),
                "uv_islands": next_island,
                "seam_edges": seam_edge_count,
                "seam_pixel_pairs": int(len(seam_pairs_arr)),
            },
            ensure_ascii=False,
        )
    )


if __name__ == "__main__":
    main()
