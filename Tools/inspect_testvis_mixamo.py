import bpy
from pathlib import Path


ROOT = Path("/home/hitokiri/Downloads/Models")
PATHS = [
    ROOT / "Testvis.fbx",
    ROOT / "Testvis@Idle.fbx",
    ROOT / "Testvis@Standard Walk.fbx",
    ROOT / "Testvis@Fast Run.fbx",
    ROOT / "Testvis@Jumping Up.fbx",
]

for path in PATHS:
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(
        filepath=str(path),
        automatic_bone_orientation=False,
        use_prepost_rot=False,
    )
    armatures = [obj for obj in bpy.context.scene.objects if obj.type == "ARMATURE"]
    meshes = [obj for obj in bpy.context.scene.objects if obj.type == "MESH"]
    print(
        "FILE", path.name,
        "armatures", [(obj.name, len(obj.data.bones)) for obj in armatures],
        "meshes", [(obj.name, len(obj.data.vertices)) for obj in meshes],
        "actions", [(action.name, tuple(round(value) for value in action.frame_range)) for action in bpy.data.actions],
    )
    print("BONES", ",".join(
        bone.name for armature in armatures for bone in list(armature.data.bones)[:25]
    ))
