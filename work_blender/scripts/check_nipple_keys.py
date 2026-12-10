import bpy, json
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=r"D:\vr-workspace\project\unity_project\Assets\GameCharacters\Milltina\Milltina_kisekae.fbx")
obj = bpy.data.objects["Milltina_body"]
sk = obj.data.shape_keys.key_blocks
basis = sk["Basis"]

def stats(name):
    kb = sk[name]
    diffs = [(i, (kb.data[i].co - basis.data[i].co).length, basis.data[i].co, kb.data[i].co)
             for i in range(len(basis.data)) if (kb.data[i].co - basis.data[i].co).length > 1e-5]
    if not diffs:
        return {"count": 0}
    max_d = max(d[1] for d in diffs)
    xs = [d[3].x for d in diffs]
    ys = [d[3].y for d in diffs]
    zs = [d[3].z for d in diffs]
    return {"count": len(diffs), "max_delta": round(max_d, 5),
            "avg_delta_xyz": [
                round(sum(d[3].x - d[2].x for d in diffs)/len(diffs), 5),
                round(sum(d[3].y - d[2].y for d in diffs)/len(diffs), 5),
                round(sum(d[3].z - d[2].z for d in diffs)/len(diffs), 5),
            ],
            "moved_verts_sample": [d[0] for d in diffs[:5]]}

out = {
    "(No bra)Nipple_ON": stats("(No bra)Nipple_ON"),
    "(Wear bra)Nipple_ON": stats("(Wear bra)Nipple_ON"),
    "(Wear bra)Breasts_Big": stats("(Wear bra)Breasts_Big"),
    "(Wear bra)Breasts_Cow": stats("(Wear bra)Breasts_Cow"),
    "(No bra)Breasts_Cow": stats("(No bra)Breasts_Cow"),
}
# Check overlap of vertex indices between (No bra)Nipple_ON and (Wear bra)Nipple_ON
s_nb = set(i for i in range(len(basis.data)) if (sk["(No bra)Nipple_ON"].data[i].co - basis.data[i].co).length > 1e-5)
s_wb = set(i for i in range(len(basis.data)) if (sk["(Wear bra)Nipple_ON"].data[i].co - basis.data[i].co).length > 1e-5)
out["overlap_count"] = len(s_nb & s_wb)
print("RESULT_JSON:" + json.dumps(out, ensure_ascii=False))
