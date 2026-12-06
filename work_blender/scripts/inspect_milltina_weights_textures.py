import json, bpy, os

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=os.path.abspath("assets_raw/characters/Milltina.fbx"))

images = [{"name": img.name, "filepath": img.filepath, "packed": img.packed_file is not None, "size": list(img.size)} for img in bpy.data.images]
mats = []
for m in bpy.data.materials:
    texs = []
    if m.use_nodes and m.node_tree:
        for n in m.node_tree.nodes:
            if n.type == "TEX_IMAGE" and n.image:
                texs.append(n.image.filepath or n.image.name)
    mats.append({"name": m.name, "textures": texs})

weight_summary = {}
for obj in bpy.data.objects:
    if obj.type != "MESH":
        continue
    if obj.name not in ("Milltina_body", "Milltina_cloth_dress", "Milltina_cloth_apron", "Milltina_cloth_bra"):
        continue
    vg_names = {vg.index: vg.name for vg in obj.vertex_groups}
    counts = {}
    for v in obj.data.vertices:
        for g in v.groups:
            nm = vg_names.get(g.group, "")
            if "breast" in nm.lower() and g.weight > 0.01:
                counts[nm] = counts.get(nm, 0) + 1
    weight_summary[obj.name] = counts

print("RESULT_JSON:" + json.dumps({
    "image_count": len(images),
    "images_sample": images[:10],
    "material_count": len(mats),
    "materials_sample": mats[:10],
    "breast_vertex_weights": weight_summary
}, ensure_ascii=False))
