# blender -b --factory-startup -P samples/make_crate.py -- <out dir>
# Test asset: a 1 x 0.8 x 0.6 m crate standing on z=0, rotated 30 deg, with diffuse/normal/specular PNGs.
import bpy, sys, os, math
out = os.path.abspath(sys.argv[sys.argv.index("--") + 1]); os.makedirs(out, exist_ok=True)
bpy.ops.wm.read_factory_settings(use_empty=True)
bpy.ops.mesh.primitive_cube_add(size=1, location=(0.5, 0.2, 0.3))
o = bpy.context.object; o.name = "tpi_test_crate"; o.scale = (1.0, 0.8, 0.6); o.rotation_euler = (0, 0, math.radians(30))
bpy.ops.object.shade_flat()
def img(name, fn):
    im = bpy.data.images.new(name, 256, 256, alpha=False); px = []
    for y in range(256):
        for x in range(256): px += fn(x, y)
    im.pixels = px; im.filepath_raw = os.path.join(out, name + ".png"); im.file_format = "PNG"; im.save(); return im
d = img("tpi_test_crate_d", lambda x, y: [0.55, 0.35, 0.15, 1] if (x // 32 + y // 32) % 2 else [0.9, 0.75, 0.4, 1])
n = img("tpi_test_crate_n", lambda x, y: [0.5, 0.5 + 0.3 * math.sin(x / 8), 1, 1])
s = img("tpi_test_crate_s", lambda x, y: [0.12, 0.35, 0.86, 1])
m = bpy.data.materials.new("tpi_test_crate"); m.use_nodes = True; nt = m.node_tree; bsdf = nt.nodes["Principled BSDF"]
td = nt.nodes.new("ShaderNodeTexImage"); td.image = d; nt.links.new(td.outputs[0], bsdf.inputs["Base Color"])
tn = nt.nodes.new("ShaderNodeTexImage"); tn.image = n; n.colorspace_settings.name = "Non-Color"
nm = nt.nodes.new("ShaderNodeNormalMap"); nt.links.new(tn.outputs[0], nm.inputs["Color"]); nt.links.new(nm.outputs[0], bsdf.inputs["Normal"])
ts = nt.nodes.new("ShaderNodeTexImage"); ts.image = s; nt.links.new(ts.outputs[0], bsdf.inputs[13 if "Specular IOR Level" not in bsdf.inputs else "Specular IOR Level"])
o.data.materials.append(m)
bpy.ops.export_scene.fbx(filepath=os.path.join(out, "tpi_test_crate.fbx"), path_mode="RELATIVE")
bpy.ops.export_scene.fbx(filepath=os.path.join(out, "tpi_test_crate_embedded.fbx"), path_mode="COPY", embed_textures=True)
dg = bpy.context.evaluated_depsgraph_get(); me = o.evaluated_get(dg).to_mesh()
ws = [o.matrix_world @ v.co for v in me.vertices]
print("BBOX", [round(min(w[i] for w in ws), 4) for i in range(3)], [round(max(w[i] for w in ws), 4) for i in range(3)], "verts", len(me.vertices), "polys", len(me.polygons))
