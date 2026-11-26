# blender -b --factory-startup -P samples/make_batch.py -- <out dir>
# Batch test folder: barrel.fbx whose material "barrel_wood" links NO textures; its maps sit in textures\ named
# barrel_wood_basecolor.png / barrel_wood_normal.png (auto-match by material name), and table.fbx with
# table_albedo.jpg next to it (auto-match by FBX file name).
import bpy, sys, os
out = os.path.abspath(sys.argv[sys.argv.index("--") + 1]); os.makedirs(os.path.join(out, "textures"), exist_ok=True)
def img(path, fn, size=128):
    im = bpy.data.images.new(os.path.basename(path), size, size); px = []
    for y in range(size):
        for x in range(size): px += fn(x, y)
    im.pixels = px; im.filepath_raw = path; im.file_format = "JPEG" if path.endswith(".jpg") else "PNG"; im.save()
img(os.path.join(out, "textures", "barrel_wood_basecolor.png"), lambda x, y: [0.4 + 0.3 * ((x // 8) % 2), 0.25, 0.1, 1])
img(os.path.join(out, "textures", "barrel_wood_normal.png"), lambda x, y: [0.5, 0.5, 1, 1])
img(os.path.join(out, "table_albedo.jpg"), lambda x, y: [0.2, 0.5 + 0.4 * ((y // 16) % 2), 0.3, 1])
def export(name, add, mat):
    bpy.ops.wm.read_factory_settings(use_empty=True); add(); o = bpy.context.object; o.name = name
    o.data.materials.append(bpy.data.materials.new(mat))
    bpy.ops.export_scene.fbx(filepath=os.path.join(out, name + ".fbx"))
export("barrel", lambda: bpy.ops.mesh.primitive_cylinder_add(radius=0.4, depth=1.0, location=(0, 0, 0.5)), "barrel_wood")
export("table", lambda: bpy.ops.mesh.primitive_cube_add(size=1, location=(0, 0, 0.4)), "Material")
open(os.path.join(out, "broken.fbx"), "w").write("; FBX 7.4.0 project file\n")   # ASCII: must fail alone, rest continues
print("BATCH OK")
