# blender -b --factory-startup -P samples/make_monkey.py -- <out dir>
# Test asset 2: smooth-shaded subdivided Suzanne (ngons/quads, smooth normals), two materials:
# left = textured (JPG diffuse only), right side (x > 0.25) = no textures. Exercises multi-material, missing maps, JPG.
import bpy, sys, os, math
out = os.path.abspath(sys.argv[sys.argv.index("--") + 1]); os.makedirs(out, exist_ok=True)
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.mesh.primitive_monkey_add(size=1, location=(0, 0, 0.5)); o = bpy.context.object; o.name = "tpi_test_monkey"
m = o.modifiers.new("s", "SUBSURF"); m.levels = 1; bpy.ops.object.modifier_apply(modifier="s")
bpy.ops.object.shade_smooth(); bpy.ops.mesh.uv_texture_add() if not o.data.uv_layers else None
im = bpy.data.images.new("tpi_test_monkey_d", 512, 512); px = []
for y in range(512):
    for x in range(512): px += [x / 512, y / 512, 0.3, 1]
im.pixels = px; im.filepath_raw = os.path.join(out, "tpi_test_monkey_d.jpg"); im.file_format = "JPEG"; im.save()
head = bpy.data.materials.new("head"); head.use_nodes = True; nt = head.node_tree; t = nt.nodes.new("ShaderNodeTexImage"); t.image = im; nt.links.new(t.outputs[0], nt.nodes["Principled BSDF"].inputs["Base Color"])
eyes = bpy.data.materials.new("eyes")
o.data.materials.append(head); o.data.materials.append(eyes)
bpy.ops.object.mode_set(mode="EDIT"); bpy.ops.mesh.select_all(action="DESELECT"); bpy.ops.object.mode_set(mode="OBJECT")
for p in o.data.polygons: p.material_index = 1 if p.center.x > 0.25 else 0   # right side = untextured material
bpy.ops.export_scene.fbx(filepath=os.path.join(out, "tpi_test_monkey.fbx"), path_mode="RELATIVE")
print("POLYS", len(o.data.polygons), "MAT1", sum(1 for p in o.data.polygons if p.material_index == 1), "DIMS", [round(d, 4) for d in o.dimensions], "LOC", list(o.location))
