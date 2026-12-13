import bpy
from mathutils import Matrix
from pathlib import Path


SOURCE_ROOT = Path("/home/hitokiri/Downloads/Models/Art_fbx_reduced/Characters_unrigged/Human")
OUTPUT_ROOT = Path("/home/hitokiri/Documents/Projects/OsmParse/Assets/Characters/UnriggedMixamo")

# Combined, static A-pose people intended for Mixamo's auto-rigger.  Bags and
# extra accessories are deliberately excluded to keep the body silhouette easy
# for Mixamo to recognise.
VARIANTS = [
    ("Mixamo_Male_01", "Male", "Heads/Head_34/head_34.fbx", "Hair/Hair_01/hair_01.fbx", "Torso/Jacket_01/jacket_01.fbx", "Legs/Jeans_01/jeans_01.fbx"),
    ("Mixamo_Male_02", "Male", "Heads/Head_12/head_12.fbx", "Hair/Hair_04/hair_04.fbx", "Torso/Tshirt_01/tshirt_01.fbx", "Legs/CombatPants_01/combatpants_01.fbx"),
    ("Mixamo_Male_03", "Male", "Heads/Head_19/head_19.fbx", "Hair/Hair_05/hair_05.fbx", "Torso/Hoodie_02/hoodie_02.fbx", "Legs/Jeans_02/jeans_02.fbx"),
    ("Mixamo_Male_04", "Male", "Heads/Head_53/head_53.fbx", "Hair/Hair_06/hair_06.fbx", "Torso/Sweater_01/sweater_01.fbx", "Legs/Pants_03/pants_03.fbx"),
    ("Mixamo_Male_05", "Male", "Heads/Head_71/head_71.fbx", "Hair/Hair_10/hair_10.fbx", "Torso/Combat_01/combat_01.fbx", "Legs/Jeans_01/jeans_01.fbx"),
    ("Mixamo_Female_01", "Female", "Heads/Head_58/head_58.fbx", "Hair/Hair_03/hair_03.fbx", "Torso/Jacket_01/jacket_01.fbx", "Legs/Jeans_01/jeans_01.fbx"),
    ("Mixamo_Female_02", "Female", "Heads/Head_34/head_34.fbx", "Hair/Hair_04/hair_04.fbx", "Torso/Hoodie_04/hoodie_04.fbx", "Legs/CargoPants_01/cargo_pants_01.fbx"),
    ("Mixamo_Female_03", "Female", "Heads/Head_12/head_12.fbx", "Hair/Hair_05/hair_05.fbx", "Torso/Tshirt_01/tshirt_01.fbx", "Legs/Shorts_01/shorts_01.fbx"),
    ("Mixamo_Female_04", "Female", "Heads/Head_19/head_19.fbx", "Hair/Hair_06/hair_06.fbx", "Torso/Leather_01/leather_01.fbx", "Legs/MotoPants_01/moto_pants_01.fbx"),
    ("Mixamo_Female_05", "Female", "Heads/Head_53/head_53.fbx", "Hair/Hair_10/hair_10.fbx", "Torso/Scrubs_01/scrubs_01.fbx", "Legs/Jeans_02/jeans_02.fbx"),
]


def clear_scene():
    bpy.ops.object.select_all(action="SELECT")
    bpy.ops.object.delete(use_global=False)


def import_meshes(path):
    before = set(bpy.context.scene.objects)
    bpy.ops.import_scene.fbx(filepath=str(path), automatic_bone_orientation=False, use_prepost_rot=False)
    meshes = [
        obj for obj in bpy.context.scene.objects
        if obj not in before and obj.type == "MESH" and len(obj.data.vertices) > 8
    ]
    if not meshes:
        raise RuntimeError(f"No usable mesh in {path}")
    for mesh in meshes:
        mesh.data.transform(mesh.matrix_world)
        mesh.matrix_world = Matrix.Identity(4)
        for polygon in mesh.data.polygons:
            polygon.use_smooth = True
    return meshes


def build_variant(spec):
    name, gender, head, hair, torso, legs = spec
    clear_scene()
    source_root = SOURCE_ROOT / gender
    skin = "Skin/skin.fbx" if gender == "Male" else "Skin/Standard/skin.fbx"
    parts = [skin, torso, legs, head, hair]
    meshes = []
    for part in parts:
        meshes.extend(import_meshes(source_root / part))

    bpy.ops.object.select_all(action="DESELECT")
    for mesh in meshes:
        mesh.select_set(True)
    bpy.context.view_layer.objects.active = meshes[0]
    bpy.ops.object.join()
    combined = bpy.context.object
    combined.name = name
    combined.data.name = name

    output = OUTPUT_ROOT / f"{name}.fbx"
    bpy.ops.export_scene.fbx(
        filepath=str(output),
        use_selection=True,
        object_types={"MESH"},
        bake_anim=False,
        add_leaf_bones=False,
        mesh_smooth_type="FACE",
        axis_forward="-Z",
        axis_up="Y",
    )
    print(f"EXPORTED {output} vertices={len(combined.data.vertices)}")


OUTPUT_ROOT.mkdir(parents=True, exist_ok=True)
for variant in VARIANTS:
    build_variant(variant)
print("COMPLETED 10 unrigged Mixamo characters")
