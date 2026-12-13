import bpy
from mathutils import Vector
from pathlib import Path


SOURCE_ROOT = Path("/home/hitokiri/Downloads/Models/Art_fbx_reduced/Characters_unrigged/Human")
OUTPUT_ROOT = Path("/home/hitokiri/Documents/Projects/OsmParse/Generated/HumanVariants")

# Five masculine and five feminine combinations.  All paths point to the LOD0 meshes.
VARIANTS = [
    ("Human_01_Male_Jacket", "Male", "Heads/Head_34/head_34.fbx", "Hair/Hair_01/hair_01.fbx", "Torso/Jacket_01/jacket_01.fbx", "Legs/Jeans_01/jeans_01.fbx"),
    ("Human_02_Male_Tshirt", "Male", "Heads/Head_12/head_12.fbx", "Hair/Hair_04/hair_04.fbx", "Torso/Tshirt_01/tshirt_01.fbx", "Legs/CombatPants_01/combatpants_01.fbx"),
    ("Human_03_Male_Hoodie", "Male", "Heads/Head_19/head_19.fbx", "Hair/Hair_05/hair_05.fbx", "Torso/Hoodie_02/hoodie_02.fbx", "Legs/Jeans_02/jeans_02.fbx"),
    ("Human_04_Male_Sweater", "Male", "Heads/Head_53/head_53.fbx", "Hair/Hair_06/hair_06.fbx", "Torso/Sweater_01/sweater_01.fbx", "Legs/Pants_03/pants_03.fbx"),
    ("Human_05_Male_Combat", "Male", "Heads/Head_71/head_71.fbx", "Hair/Hair_10/hair_10.fbx", "Torso/Combat_01/combat_01.fbx", "Legs/Jeans_01/jeans_01.fbx"),
    ("Human_06_Female_Jacket", "Female", "Heads/Head_58/head_58.fbx", "Hair/Hair_03/hair_03.fbx", "Torso/Jacket_01/jacket_01.fbx", "Legs/Jeans_01/jeans_01.fbx"),
    ("Human_07_Female_Hoodie", "Female", "Heads/Head_34/head_34.fbx", "Hair/Hair_04/hair_04.fbx", "Torso/Hoodie_04/hoodie_04.fbx", "Legs/CargoPants_01/cargo_pants_01.fbx"),
    ("Human_08_Female_Tshirt", "Female", "Heads/Head_12/head_12.fbx", "Hair/Hair_05/hair_05.fbx", "Torso/Tshirt_01/tshirt_01.fbx", "Legs/Shorts_01/shorts_01.fbx"),
    ("Human_09_Female_Leather", "Female", "Heads/Head_19/head_19.fbx", "Hair/Hair_06/hair_06.fbx", "Torso/Leather_01/leather_01.fbx", "Legs/MotoPants_01/moto_pants_01.fbx"),
    ("Human_10_Female_Scrubs", "Female", "Heads/Head_53/head_53.fbx", "Hair/Hair_10/hair_10.fbx", "Torso/Scrubs_01/scrubs_01.fbx", "Legs/Jeans_02/jeans_02.fbx"),
]

# A compact biped skeleton using Unity Humanoid naming.  It is deliberately limited
# to the core deform bones needed for mobile NPC animation.
BONE_SPECS = [
    ("Hips", None, (0.0, 0.03, 1.00), (0.0, 0.03, 1.16)),
    ("Spine", "Hips", (0.0, 0.03, 1.16), (0.0, 0.03, 1.34)),
    ("Chest", "Spine", (0.0, 0.03, 1.34), (0.0, 0.03, 1.53)),
    ("Neck", "Chest", (0.0, 0.03, 1.53), (0.0, 0.03, 1.67)),
    ("Head", "Neck", (0.0, 0.03, 1.67), (0.0, 0.03, 1.89)),
    ("LeftUpperLeg", "Hips", (0.11, 0.03, 1.02), (0.11, 0.03, 0.59)),
    ("LeftLowerLeg", "LeftUpperLeg", (0.11, 0.03, 0.59), (0.11, 0.03, 0.13)),
    ("LeftFoot", "LeftLowerLeg", (0.11, 0.03, 0.13), (0.11, 0.18, 0.04)),
    ("RightUpperLeg", "Hips", (-0.11, 0.03, 1.02), (-0.11, 0.03, 0.59)),
    ("RightLowerLeg", "RightUpperLeg", (-0.11, 0.03, 0.59), (-0.11, 0.03, 0.13)),
    ("RightFoot", "RightLowerLeg", (-0.11, 0.03, 0.13), (-0.11, 0.18, 0.04)),
    ("LeftUpperArm", "Chest", (0.18, 0.03, 1.52), (0.42, 0.03, 1.50)),
    ("LeftLowerArm", "LeftUpperArm", (0.42, 0.03, 1.50), (0.62, 0.03, 1.48)),
    ("LeftHand", "LeftLowerArm", (0.62, 0.03, 1.48), (0.70, 0.03, 1.47)),
    ("RightUpperArm", "Chest", (-0.18, 0.03, 1.52), (-0.42, 0.03, 1.50)),
    ("RightLowerArm", "RightUpperArm", (-0.42, 0.03, 1.50), (-0.62, 0.03, 1.48)),
    ("RightHand", "RightLowerArm", (-0.62, 0.03, 1.48), (-0.70, 0.03, 1.47)),
]


def clear_scene():
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete(use_global=False)
    for datablock in (bpy.data.meshes, bpy.data.armatures, bpy.data.materials):
        for item in list(datablock):
            if item.users == 0:
                datablock.remove(item)


def import_part(path, part_type):
    before = set(bpy.context.scene.objects)
    bpy.ops.import_scene.fbx(filepath=str(path), automatic_bone_orientation=False, use_prepost_rot=False)
    imported_meshes = [obj for obj in bpy.context.scene.objects if obj not in before and obj.type == "MESH"]
    if not imported_meshes:
        raise RuntimeError(f"No mesh found in {path}")
    for obj in imported_meshes:
        obj["part_type"] = part_type
        obj.name = f"{part_type}_{obj.name}"
        obj.data.name = f"{part_type}_{obj.data.name}"
    return imported_meshes


def create_armature(name):
    bpy.ops.object.armature_add(enter_editmode=True, location=(0.0, 0.0, 0.0))
    armature = bpy.context.object
    armature.name = f"{name}_Rig"
    armature.data.name = f"{name}_Rig"
    armature.show_in_front = True
    edit_bones = armature.data.edit_bones
    edit_bones.remove(edit_bones[0])
    created = {}
    for bone_name, parent_name, head, tail in BONE_SPECS:
        bone = edit_bones.new(bone_name)
        bone.head = head
        bone.tail = tail
        if parent_name:
            bone.parent = created[parent_name]
        created[bone_name] = bone
    bpy.ops.object.mode_set(mode="OBJECT")
    return armature


def distance_to_segment(point, start, end):
    segment = end - start
    length_sq = segment.length_squared
    if length_sq == 0:
        return (point - start).length
    ratio = max(0.0, min(1.0, (point - start).dot(segment) / length_sq))
    return (point - (start + ratio * segment)).length


def assign_weights(obj, armature, part_type):
    for vertex_group in list(obj.vertex_groups):
        obj.vertex_groups.remove(vertex_group)
    groups = {bone.name: obj.vertex_groups.new(name=bone.name) for bone in armature.data.bones}

    if part_type in {"head", "hair"}:
        for vertex in obj.data.vertices:
            groups["Head"].add([vertex.index], 1.0, "REPLACE")
        return

    segments = [(bone.name, bone.head_local.copy(), bone.tail_local.copy()) for bone in armature.data.bones]
    for vertex in obj.data.vertices:
        position = obj.matrix_world @ vertex.co
        nearest = sorted(
            (distance_to_segment(position, head, tail), bone_name)
            for bone_name, head, tail in segments
        )[:2]
        inverse_distances = [1.0 / max(distance, 0.025) ** 2 for distance, _ in nearest]
        total = sum(inverse_distances)
        for (distance, bone_name), inverse_distance in zip(nearest, inverse_distances):
            groups[bone_name].add([vertex.index], inverse_distance / total, "REPLACE")


def build_variant(variant):
    name, gender, head, hair, torso, legs = variant
    output_path = OUTPUT_ROOT / f"{name}.fbx"
    if output_path.exists():
        raise RuntimeError(f"Refusing to overwrite existing output: {output_path}")

    clear_scene()
    gender_root = SOURCE_ROOT / gender
    skin = "Skin/skin.fbx" if gender == "Male" else "Skin/Standard/skin.fbx"
    sources = [("skin", skin), ("torso", torso), ("legs", legs), ("head", head), ("hair", hair)]
    meshes = []
    for part_type, relative_path in sources:
        meshes.extend(import_part(gender_root / relative_path, part_type))

    armature = create_armature(name)
    for mesh in meshes:
        assign_weights(mesh, armature, mesh["part_type"])
        for polygon in mesh.data.polygons:
            polygon.use_smooth = True

    bpy.ops.object.select_all(action="DESELECT")
    for mesh in meshes:
        mesh.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    bpy.ops.object.join()
    combined = bpy.context.object
    combined.name = f"{name}_Mesh"
    combined.data.name = f"{name}_Mesh"
    bpy.ops.object.vertex_group_normalize_all(lock_active=False)
    modifier = combined.modifiers.new(name="HumanoidRig", type="ARMATURE")
    modifier.object = armature
    combined.parent = armature

    bpy.ops.object.select_all(action="DESELECT")
    armature.select_set(True)
    combined.select_set(True)
    bpy.context.view_layer.objects.active = armature
    bpy.ops.export_scene.fbx(
        filepath=str(output_path),
        use_selection=True,
        object_types={"ARMATURE", "MESH"},
        use_armature_deform_only=True,
        add_leaf_bones=False,
        bake_anim=False,
        mesh_smooth_type="FACE",
        path_mode="AUTO",
        axis_forward="-Z",
        axis_up="Y",
    )
    print(f"EXPORTED {output_path} vertices={len(combined.data.vertices)} bones={len(armature.data.bones)}")


OUTPUT_ROOT.mkdir(parents=True, exist_ok=True)
for variant_spec in VARIANTS:
    build_variant(variant_spec)

print("COMPLETED 10 human variants")
