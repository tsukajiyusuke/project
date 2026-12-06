import bpy, json

bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=r"D:\vr-workspace\tools\uv\tmp\Milltina_kisekae.fbx")
obj = bpy.data.objects["Milltina_body"]
deps = bpy.context.evaluated_depsgraph_get()

combos = [
    ("Default (No_bra Big: Small=0, Cow=0)", {}),
    ("No_bra Small=0, Cow=100", {"(No bra)Breasts_Cow": 1.0}),
    ("No_bra Small=100, Cow=0", {"(No bra)Breasts_Small": 1.0}),
    ("No_bra Small=100, Cow=100", {"(No bra)Breasts_Small": 1.0, "(No bra)Breasts_Cow": 1.0}),
    ("Wear_bra Big=100, Cow=0", {"(Wear bra)Breasts_Big": 1.0}),
    ("Wear_bra Big=0, Cow=100", {"(Wear bra)Breasts_Cow": 1.0}),
    ("Wear_bra Big=100, Cow=100", {"(Wear bra)Breasts_Big": 1.0, "(Wear bra)Breasts_Cow": 1.0}),
]

# Measure min Y (most forward protrusion in Blender -Y forward) in chest Z range [0.72, 0.92]
out = []
sk = obj.data.shape_keys.key_blocks
for label, weights in combos:
    for k in sk:
        k.value = 0.0
    for name, val in weights.items():
        if name in sk:
            sk[name].value = val
    deps.update()
    eval_obj = obj.evaluated_get(deps)
    mesh = eval_obj.to_mesh()
    ys = [v.co.y for v in mesh.vertices if 0.72 <= v.co.z <= 0.92 and abs(v.co.x) < 0.14]
    zs = [v.co.z for v in mesh.vertices if v.co.y < -0.10 and abs(v.co.x) < 0.14]
    out.append({"label": label, "max_forward_cm": round(-min(ys)*100, 2) if ys else 0, "lowest_z_cm": round(min(zs)*100, 2) if zs else 0})
    eval_obj.to_mesh_clear()

print("RESULT_JSON:" + json.dumps(out, ensure_ascii=False))
