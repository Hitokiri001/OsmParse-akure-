import bpy
from mathutils import Vector


MODEL = "/home/hitokiri/Documents/Projects/OsmParse/Generated/HumanVariantsTposeFinal/Human_01_Male_Tshirt.fbx"
OUTPUT = "/home/hitokiri/Documents/Projects/OsmParse/Generated/HumanVariantsTposeFinal/Human_01_Male_Tshirt_preview.png"

bpy.ops.object.select_all(action="SELECT")
bpy.ops.object.delete(use_global=False)
bpy.ops.import_scene.fbx(filepath=MODEL, automatic_bone_orientation=False, use_prepost_rot=False)

for obj in bpy.context.scene.objects:
    if obj.type == "MESH":
        for material in obj.data.materials:
            if material:
                material.diffuse_color = (0.52, 0.58, 0.70, 1.0)
    elif obj.type == "ARMATURE":
        obj.hide_render = True

bpy.ops.object.light_add(type="AREA", location=(2.5, -3.5, 4.0))
bpy.context.object.data.energy = 900
bpy.context.object.data.shape = "DISK"
bpy.context.object.data.size = 5.0
bpy.ops.object.light_add(type="AREA", location=(-3.0, -1.5, 2.0))
bpy.context.object.data.energy = 500
bpy.context.object.data.size = 3.0

bpy.ops.mesh.primitive_plane_add(size=20, location=(0.0, 0.0, 0.0))
floor = bpy.context.object
floor.data.materials.append(bpy.data.materials.new("Floor"))
floor.data.materials[0].diffuse_color = (0.08, 0.09, 0.12, 1.0)

bpy.ops.object.camera_add(location=(0.0, -6.0, 1.10))
camera = bpy.context.object
camera.data.type = "ORTHO"
camera.data.ortho_scale = 2.45
camera.rotation_euler = (Vector((0.0, 0.0, 0.95)) - camera.location).to_track_quat("-Z", "Y").to_euler()
bpy.context.scene.camera = camera
bpy.context.scene.render.engine = "BLENDER_WORKBENCH"
bpy.context.scene.display.shading.light = "STUDIO"
bpy.context.scene.display.shading.color_type = "MATERIAL"
bpy.context.scene.render.resolution_x = 600
bpy.context.scene.render.resolution_y = 600
bpy.context.scene.render.resolution_percentage = 100
bpy.context.scene.render.image_settings.file_format = "PNG"
bpy.context.scene.render.filepath = OUTPUT
bpy.context.scene.world.color = (0.025, 0.03, 0.05)
bpy.ops.render.render(write_still=True)
print(f"RENDERED {OUTPUT}")
