import bpy
from math import radians
from mathutils import Matrix, Vector
from pathlib import Path


SOURCE_ROOT = Path("/home/hitokiri/Downloads/Models/Art_fbx_reduced/Characters_unrigged/Human")
OUTPUT_ROOT = Path("/home/hitokiri/Documents/Projects/OsmParse/Generated/HumanVariantsTposeFinal")

# Start with one validated model.  Set BUILD_ALL to True only after the staged
# character has been checked in Blender/Unity.
BUILD_ALL = True

VARIANTS = [
    ("Human_01_Male_Tshirt", "Male", "Heads/Head_34/head_34.fbx", "Hair/Hair_01/hair_01.fbx", "Torso/Tshirt_01/tshirt_01.fbx", "Legs/Jeans_01/jeans_01.fbx"),
    ("Human_02_Male_Tshirt", "Male", "Heads/Head_12/head_12.fbx", "Hair/Hair_04/hair_04.fbx", "Torso/Tshirt_01/tshirt_01.fbx", "Legs/CombatPants_01/combatpants_01.fbx"),
    ("Human_03_Male_Casual", "Male", "Heads/Head_19/head_19.fbx", "Hair/Hair_05/hair_05.fbx", "Torso/Tshirt_01/tshirt_01.fbx", "Legs/Jeans_02/jeans_02.fbx"),
    ("Human_04_Male_Combat", "Male", "Heads/Head_53/head_53.fbx", "Hair/Hair_06/hair_06.fbx", "Torso/Tshirt_01/tshirt_01.fbx", "Legs/Pants_03/pants_03.fbx"),
    ("Human_05_Male_Street", "Male", "Heads/Head_71/head_71.fbx", "Hair/Hair_10/hair_10.fbx", "Torso/Tshirt_01/tshirt_01.fbx", "Legs/CombatPants_01/combatpants_01.fbx"),
    ("Human_06_Female_Tshirt", "Female", "Heads/Head_58/head_58.fbx", "Hair/Hair_03/hair_03.fbx", "Torso/Tshirt_01/tshirt_01.fbx", "Legs/Jeans_01/jeans_01.fbx"),
    ("Human_07_Female_Casual", "Female", "Heads/Head_34/head_34.fbx", "Hair/Hair_04/hair_04.fbx", "Torso/Tshirt_01/tshirt_01.fbx", "Legs/CargoPants_01/cargo_pants_01.fbx"),
    ("Human_08_Female_Shorts", "Female", "Heads/Head_12/head_12.fbx", "Hair/Hair_05/hair_05.fbx", "Torso/Tshirt_01/tshirt_01.fbx", "Legs/Shorts_01/shorts_01.fbx"),
    ("Human_09_Female_Moto", "Female", "Heads/Head_19/head_19.fbx", "Hair/Hair_06/hair_06.fbx", "Torso/Tshirt_01/tshirt_01.fbx", "Legs/MotoPants_01/moto_pants_01.fbx"),
    ("Human_10_Female_Street", "Female", "Heads/Head_53/head_53.fbx", "Hair/Hair_10/hair_10.fbx", "Torso/Tshirt_01/tshirt_01.fbx", "Legs/Jeans_02/jeans_02.fbx"),
]

# Coordinates come from the source mesh.  The arms are horizontal in the final
# rest pose.  The short foot bones keep the entire leg-foot chain straight,
# exactly as requested for the simple mobile rig.
BONE_SPECS = [
    ("Hips", None, (0.0, 0.03, 1.00), (0.0, 0.03, 1.16)),
    ("Spine", "Hips", (0.0, 0.03, 1.16), (0.0, 0.03, 1.34)),
    ("Chest", "Spine", (0.0, 0.03, 1.34), (0.0, 0.03, 1.53)),
    ("Neck", "Chest", (0.0, 0.03, 1.53), (0.0, 0.03, 1.67)),
    ("Head", "Neck", (0.0, 0.03, 1.67), (0.0, 0.03, 1.89)),
    ("LeftUpperLeg", "Hips", (0.11, 0.03, 1.02), (0.11, 0.03, 0.59)),
    ("LeftLowerLeg", "LeftUpperLeg", (0.11, 0.03, 0.59), (0.11, 0.03, 0.13)),
    ("LeftFoot", "LeftLowerLeg", (0.11, 0.03, 0.13), (0.11, 0.03, 0.03)),
    ("RightUpperLeg", "Hips", (-0.11, 0.03, 1.02), (-0.11, 0.03, 0.59)),
    ("RightLowerLeg", "RightUpperLeg", (-0.11, 0.03, 0.59), (-0.11, 0.03, 0.13)),
    ("RightFoot", "RightLowerLeg", (-0.11, 0.03, 0.13), (-0.11, 0.03, 0.03)),
    ("LeftUpperArm", "Chest", (0.18, 0.03, 1.52), (0.46, 0.03, 1.52)),
    ("LeftLowerArm", "LeftUpperArm", (0.46, 0.03, 1.52), (0.74, 0.03, 1.52)),
    ("LeftHand", "LeftLowerArm", (0.74, 0.03, 1.52), (0.91, 0.03, 1.52)),
    ("RightUpperArm", "Chest", (-0.18, 0.03, 1.52), (-0.46, 0.03, 1.52)),
    ("RightLowerArm", "RightUpperArm", (-0.46, 0.03, 1.52), (-0.74, 0.03, 1.52)),
    ("RightHand", "RightLowerArm", (-0.74, 0.03, 1.52), (-0.91, 0.03, 1.52)),
]


def clear_scene():
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete(use_global=False)


def is_placeholder_mesh(obj):
    # Each source FBX carries an unneeded default Cube alongside its real mesh.
    return obj.type != "MESH" or len(obj.data.vertices) <= 8


def import_part(path, part_type):
    before = set(bpy.context.scene.objects)
    bpy.ops.import_scene.fbx(filepath=str(path), automatic_bone_orientation=False, use_prepost_rot=False)
    meshes = [obj for obj in bpy.context.scene.objects if obj not in before and not is_placeholder_mesh(obj)]
    if not meshes:
        raise RuntimeError(f"No usable mesh found in {path}")
    for obj in meshes:
        # Bake the FBX object transform into its vertices so all selected parts
        # share the same coordinate system before the pose conversion.
        obj.data.transform(obj.matrix_world)
        obj.matrix_world = Matrix.Identity(4)
        obj["part_type"] = part_type
    return meshes


def rotate_about_y(point, pivot, angle):
    local = point - pivot
    cosine = __import__("math").cos(angle)
    sine = __import__("math").sin(angle)
    return pivot + Vector((cosine * local.x + sine * local.z, local.y, -sine * local.x + cosine * local.z))


def a_pose_to_t_pose(obj):
    """Bake the source's down-angled arms into a horizontal T rest pose."""
    if obj["part_type"] not in {"skin", "torso"}:
        return
    for vertex in obj.data.vertices:
        point = vertex.co
        side = 1.0 if point.x >= 0.0 else -1.0
        distance_from_center = abs(point.x)
        # Only follow the source A-pose arm line.  The earlier broad selection
        # also caught the bottom side panels of loose jackets and turned those
        # into the spurious "wings" visible in the preview.
        arm_axis_z = 1.52 - 1.90 * (distance_from_center - 0.18)
        is_arm = distance_from_center >= 0.22 and point.z >= arm_axis_z - 0.18
        if not is_arm:
            continue
        pivot = Vector((0.18 * side, 0.03, 1.52))
        # The A pose is approximately 58 degrees below horizontal.  Rotate each
        # side as one section in the opposite direction to make a genuine T
        # pose.  A gradient here pulls the loose jacket into a false "wing".
        vertex.co = rotate_about_y(point, pivot, radians(-58.0 * side))


def create_armature(name):
    bpy.ops.object.armature_add(enter_editmode=True, location=(0.0, 0.0, 0.0))
    armature = bpy.context.object
    armature.name = f"{name}_Rig"
    armature.data.name = f"{name}_Rig"
    armature.show_in_front = True
    bones = armature.data.edit_bones
    bones.remove(bones[0])
    made = {}
    for bone_name, parent_name, head, tail in BONE_SPECS:
        bone = bones.new(bone_name)
        bone.head, bone.tail = head, tail
        if parent_name:
            bone.parent = made[parent_name]
        made[bone_name] = bone
    bpy.ops.object.mode_set(mode="OBJECT")
    return armature


def distance_to_segment(point, start, end):
    segment = end - start
    length_sq = segment.length_squared
    if length_sq == 0.0:
        return (point - start).length
    ratio = max(0.0, min(1.0, (point - start).dot(segment) / length_sq))
    return (point - (start + ratio * segment)).length


def candidates_for_vertex(point, part_type):
    if part_type in {"head", "hair"}:
        return ["Head", "Neck"]
    x = point.x
    z = point.z
    # T-pose arms are well separated from the body, so keep weights within one
    # chain rather than allowing a nearby leg or opposite arm to win.
    if abs(x) > 0.24 and z > 0.85:
        prefix = "Left" if x > 0.0 else "Right"
        return ["Chest", f"{prefix}UpperArm", f"{prefix}LowerArm", f"{prefix}Hand"]
    if z < 1.08 and abs(x) > 0.02:
        prefix = "Left" if x > 0.0 else "Right"
        return ["Hips", f"{prefix}UpperLeg", f"{prefix}LowerLeg", f"{prefix}Foot"]
    if z > 1.66:
        return ["Chest", "Neck", "Head"]
    return ["Hips", "Spine", "Chest", "Neck"]


def assign_weights(obj, armature):
    for group in list(obj.vertex_groups):
        obj.vertex_groups.remove(group)
    groups = {bone.name: obj.vertex_groups.new(name=bone.name) for bone in armature.data.bones}
    bones = {bone.name: bone for bone in armature.data.bones}
    part_type = obj["part_type"]
    for vertex in obj.data.vertices:
        point = vertex.co
        candidates = candidates_for_vertex(point, part_type)
        distances = []
        for name in candidates:
            bone = bones[name]
            distances.append((distance_to_segment(point, bone.head_local, bone.tail_local), name))
        nearest = sorted(distances)[:2]
        inverses = [1.0 / max(distance, 0.015) ** 2 for distance, _ in nearest]
        total = sum(inverses)
        for (_, name), inverse in zip(nearest, inverses):
            groups[name].add([vertex.index], inverse / total, "REPLACE")


def build_variant(spec):
    name, gender, head, hair, torso, legs = spec
    output_path = OUTPUT_ROOT / f"{name}.fbx"
    if output_path.exists():
        raise RuntimeError(f"Refusing to overwrite staged output: {output_path}")
    clear_scene()
    root = SOURCE_ROOT / gender
    skin = "Skin/skin.fbx" if gender == "Male" else "Skin/Standard/skin.fbx"
    sources = [("skin", skin), ("torso", torso), ("legs", legs), ("head", head), ("hair", hair)]
    meshes = []
    for part_type, relative_path in sources:
        meshes.extend(import_part(root / relative_path, part_type))
    for mesh in meshes:
        a_pose_to_t_pose(mesh)
        for polygon in mesh.data.polygons:
            polygon.use_smooth = True
    armature = create_armature(name)
    for mesh in meshes:
        assign_weights(mesh, armature)
    bpy.ops.object.select_all(action="DESELECT")
    for mesh in meshes:
        mesh.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    bpy.ops.object.join()
    combined = bpy.context.object
    combined.name = f"{name}_Mesh"
    combined.data.name = combined.name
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
for variant in VARIANTS if BUILD_ALL else [VARIANTS[1]]:
    build_variant(variant)
print("COMPLETED staged T-pose human export")
