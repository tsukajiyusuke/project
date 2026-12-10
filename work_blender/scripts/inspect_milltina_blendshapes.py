import bpy, json
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.import_scene.fbx(filepath=r"D:\vr-workspace\project\unity_project\Assets\GameCharacters\Milltina\Milltina_kisekae.fbx")
out = {}
for obj in bpy.data.objects:
    if obj.type == "MESH" and obj.data.shape_keys:
        keys = [kb.name for kb in obj.data.shape_keys.key_blocks if kb.name != "Basis"]
        if keys:
            out[obj.name] = keys
print("RESULT_JSON:" + json.dumps(out, ensure_ascii=False))
