import bpy
from pathlib import Path


SOURCE_ROOT = Path("/home/hitokiri/Downloads/Models")
OUTPUT_MODEL = Path("/home/hitokiri/Documents/Projects/OsmParse/Assets/Characters/Testvis/Testvis.fbx")
OUTPUT_ANIMATIONS = Path("/home/hitokiri/Documents/Projects/OsmParse/Assets/Characters/Animations/Testvis")
ANIMATIONS = [
    "Testvis@Idle.fbx",
    "Testvis@Standard Walk.fbx",
    "Testvis@Fast Run.fbx",
    "Testvis@Jumping Up.fbx",
]


def import_clean(path, include_mesh):
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete(use_global=False)
    bpy.ops.import_scene.fbx(
        filepath=str(path),
        automatic_bone_orientation=False,
        use_prepost_rot=False,
    )
    armatures = [obj for obj in bpy.context.scene.objects if obj.type == "ARMATURE"]
    meshes = [obj for obj in bpy.context.scene.objects if obj.type == "MESH" and len(obj.data.vertices) > 8]
    if not armatures:
        raise RuntimeError(f"No armature in {path}")
    keep = set(armatures + (meshes if include_mesh else []))
    for obj in list(bpy.context.scene.objects):
        if obj not in keep:
            bpy.data.objects.remove(obj, do_unlink=True)
    return armatures, meshes


def export_selected(path, armatures, meshes):
    bpy.ops.object.select_all(action="DESELECT")
    for obj in armatures + meshes:
        obj.select_set(True)
    bpy.context.view_layer.objects.active = armatures[0]
    bpy.ops.export_scene.fbx(
        filepath=str(path),
        use_selection=True,
        object_types={"ARMATURE", "MESH"} if meshes else {"ARMATURE"},
        use_armature_deform_only=True,
        add_leaf_bones=False,
        bake_anim=True,
        bake_anim_use_all_actions=False,
        bake_anim_use_nla_strips=False,
        bake_anim_force_startend_keying=False,
        mesh_smooth_type="FACE",
        axis_forward="-Z",
        axis_up="Y",
    )


OUTPUT_MODEL.parent.mkdir(parents=True, exist_ok=True)
OUTPUT_ANIMATIONS.mkdir(parents=True, exist_ok=True)
armatures, meshes = import_clean(SOURCE_ROOT / "Testvis.fbx", include_mesh=True)
export_selected(OUTPUT_MODEL, armatures, meshes)
print(f"EXPORTED PLAYER {OUTPUT_MODEL}")

for name in ANIMATIONS:
    armatures, _ = import_clean(SOURCE_ROOT / name, include_mesh=False)
    output = OUTPUT_ANIMATIONS / name
    export_selected(output, armatures, [])
    print(f"EXPORTED ANIMATION {output}")

print("COMPLETED cleaned Testvis player and animations")
