import json
import os
import sys
import bpy


def main():
    argv = sys.argv
    fbx_path = argv[argv.index("--") + 1] if "--" in argv else os.path.abspath("assets_raw/characters/Milltina.fbx")

    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=fbx_path)

    armatures = [obj for obj in bpy.data.objects if obj.type == "ARMATURE"]
    meshes = [obj for obj in bpy.data.objects if obj.type == "MESH"]

    arm_info = []
    for arm in armatures:
        bones = arm.data.bones
        breast_bones = []
        for b in bones:
            low = b.name.lower()
            if any(k in low for k in ["breast", "bust", "chest", "spine", "hips", "upper_arm", "upper_leg", "lower_arm", "hand", "head", "hair", "skirt"]):
                parent_name = b.parent.name if b.parent else None
                children = [c.name for c in b.children]
                head_world = arm.matrix_world @ b.head_local
                tail_world = arm.matrix_world @ b.tail_local
                breast_bones.append({
                    "name": b.name,
                    "parent": parent_name,
                    "children": children[:8],
                    "head": [round(v, 4) for v in head_world],
                    "tail": [round(v, 4) for v in tail_world],
                    "length": round(b.length, 4),
                })
        arm_info.append({
            "name": arm.name,
            "bone_count": len(bones),
            "key_bones": breast_bones,
        })

    mesh_info = []
    for m in meshes:
        sk = m.data.shape_keys
        keys = [kb.name for kb in sk.key_blocks] if sk else []
        breast_keys = [k for k in keys if any(w in k.lower() for w in ["breast", "bust", "cow", "big", "small", "bra", "chest"])]
        mesh_info.append({
            "name": m.name,
            "vertex_count": len(m.data.vertices),
            "shape_key_count": len(keys),
            "breast_shape_keys": breast_keys,
        })

    result = {
        "fbx_path": fbx_path,
        "armatures": arm_info,
        "meshes": mesh_info,
    }
    print("RESULT_JSON:" + json.dumps(result, ensure_ascii=False))


if __name__ == "__main__":
    main()
