import bpy


PATH = "/home/hitokiri/Documents/Projects/OsmParse/Generated/HumanVariants/Human_01_Male_Jacket.fbx"
bpy.ops.import_scene.fbx(filepath=PATH, automatic_bone_orientation=False, use_prepost_rot=False)

for obj in bpy.context.scene.objects:
    if obj.type == "ARMATURE":
        print("ARMATURE", obj.name, "bones=", len(obj.data.bones))
        print("BONES", ",".join(bone.name for bone in obj.data.bones))
    elif obj.type == "MESH":
        print("MESH", obj.name, "vertices=", len(obj.data.vertices), "groups=", len(obj.vertex_groups))
        print("GROUPS", ",".join(group.name for group in obj.vertex_groups))
