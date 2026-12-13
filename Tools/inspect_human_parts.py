import bpy
from pathlib import Path

SOURCE_ROOT = Path("/home/hitokiri/Downloads/Models/Art_fbx_reduced/Characters_unrigged/Human/Male")
PARTS = [
    SOURCE_ROOT / "Skin/skin.fbx",
    SOURCE_ROOT / "Torso/Jacket_01/jacket_01.fbx",
    SOURCE_ROOT / "Legs/Jeans_01/jeans_01.fbx",
    SOURCE_ROOT / "Heads/Head_34/head_34.fbx",
]


for path in PARTS:
    bpy.ops.import_scene.fbx(filepath=str(path), automatic_bone_orientation=True)

for obj in bpy.context.scene.objects:
    if obj.type == "MESH":
        dimensions = tuple(round(value, 3) for value in obj.dimensions)
        location = tuple(round(value, 3) for value in obj.location)
        bounds = [tuple(round(value, 3) for value in corner) for corner in obj.bound_box]
        print(f"MESH {obj.name} location={location} dimensions={dimensions} vertices={len(obj.data.vertices)}")
        print(f"  bounds={bounds}")
        print("  materials=" + ", ".join(material.name for material in obj.data.materials if material))
    elif obj.type == "ARMATURE":
        print(f"ARMATURE {obj.name} bones={len(obj.data.bones)}")

for image in bpy.data.images:
    print(f"IMAGE {image.name} path={image.filepath}")
