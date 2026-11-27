using System.Numerics;
using System.Text;
using TpacToolMax.Lib;

// FBX (+ textures) -> <out>/AssetPackages/<name>.tpac + <out>/Prefabs/<name>.xml, static props only.
// Templates come from the user's own game install (nothing from TaleWorlds is shipped with the tool):
//   mesh     archhitecture_shared.tpac  european_castle_ladder (static, non-skinned, vlayout bumpmap)
//   material materials.tpac             roman_column_a (pbr_shading cea0b671, opaque, use_specular; 0 = diffuse, 2 = normal, 4 = specular)
//   textures core_game.tpac             the three textures roman_column_a uses (DXT1 / BC5 / DXT1 metadata)
static class Importer
{
    public class Options
    {
        public string Fbx, Name, Out, Game, Diffuse, Normal, Specular;
        public int MaxSize = 2048; public bool FlipGreen; public float Scale = 1; public bool Compress = true;
    }

    // Every *.fbx directly in o.Fbx (a folder) -> its own .tpac + prefab in o.Out, named after the file.
    // A failing file is reported and skipped; texture overrides do not apply (they would hit every model).
    public static int RunBatch(Options o)
    {
        var files = Directory.GetFiles(o.Fbx, "*.fbx").OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
        if (files.Count == 0) throw new Exception("no .fbx files in " + o.Fbx);
        var names = files.GroupBy(f => Safe(Path.GetFileNameWithoutExtension(f))).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (names.Count > 0) throw new Exception("these files would get the same asset name: " + string.Join(", ", names));
        var failed = new List<string>();
        for (int i = 0; i < files.Count; i++)
        {
            Console.WriteLine($"\n=== [{i + 1}/{files.Count}] {Path.GetFileName(files[i])}");
            var one = new Options { Fbx = files[i], Out = o.Out, Game = o.Game, MaxSize = o.MaxSize, FlipGreen = o.FlipGreen, Scale = o.Scale, Compress = o.Compress };
            try { if (Run(one) != 0) failed.Add(Path.GetFileName(files[i])); }
            catch (Exception e) { Console.WriteLine("error: " + e.Message); failed.Add(Path.GetFileName(files[i])); }
        }
        Console.WriteLine($"\n{files.Count - failed.Count} of {files.Count} imported into {o.Out}" + (failed.Count > 0 ? "; failed: " + string.Join(", ", failed) : ""));
        return failed.Count == 0 ? 0 : 1;
    }

    const string MeshPkg ="archhitecture_shared.tpac", MeshTpl = "european_castle_ladder", MatTpl = "roman_column_a";

    public static int Run(Options o)
    {
        string native = Path.Combine(o.Game, "Modules", "Native", "AssetPackages");
        if (!File.Exists(Path.Combine(native, "materials.tpac"))) throw new Exception($"game not found at {o.Game} (use --game <Bannerlord folder>)");
        string name = Safe(o.Name ?? Path.GetFileNameWithoutExtension(o.Fbx));
        // official modules ship with <Official value="true"/>; never write into them
        var sub = Path.Combine(o.Out, "SubModule.xml");
        if (File.Exists(sub) && File.ReadAllText(sub).Contains("<Official value=\"true\"", StringComparison.OrdinalIgnoreCase)) throw new Exception("refusing to write into an official module: " + o.Out);

        var scene = Fbx.Load(o.Fbx);
        foreach (var w in scene.Warnings) Console.WriteLine("  warning: " + w);
        if (o.Scale != 1) foreach (var p in scene.Parts) for (int i = 0; i < p.Pos.Count; i++) p.Pos[i] *= o.Scale;
        // command-line textures override the FBX ones (single-material case)
        if (o.Diffuse != null || o.Normal != null || o.Specular != null)
            foreach (var p in scene.Parts)
            {
                if (o.Diffuse != null) p.Material.Diffuse = new Fbx.Tex { Path = Path.GetFullPath(o.Diffuse) };
                if (o.Normal != null) p.Material.Normal = new Fbx.Tex { Path = Path.GetFullPath(o.Normal) };
                if (o.Specular != null) p.Material.Specular = new Fbx.Tex { Path = Path.GetFullPath(o.Specular) };
            }

        // textures the FBX does not link: match image files next to it by material / file name
        string fbxName = Path.GetFileNameWithoutExtension(o.Fbx);
        foreach (var m in scene.Parts.Select(p => p.Material).Distinct())
        {
            m.Diffuse ??= AutoTex(o.Fbx, m.Name, fbxName, "Diffuse", "d", "diffuse", "basecolor", "base_color", "albedo", "color", "col");
            m.Normal ??= AutoTex(o.Fbx, m.Name, fbxName, "Normal", "n", "normal", "nrm", "nor", "normalgl", "normaldx");
            m.Specular ??= AutoTex(o.Fbx, m.Name, fbxName, "Specular", "s", "spec", "specular");
        }

        // ---- templates
        var tmp = Path.Combine(Path.GetTempPath(), "tpacimporter_tpl"); Directory.CreateDirectory(tmp);
        var matTpl = new AssetPackage(Path.Combine(native, "materials.tpac"), true, false).Items.OfType<Material>().First(m => m.Name == MatTpl);
        Raw.ExtractWhere(Path.Combine(native, MeshPkg), Path.Combine(tmp, "mesh.tpac"), i => i.Name == MeshTpl && i.Type == Metamesh.TYPE_GUID);
        var meshTplMeta = new AssetPackage(Path.Combine(tmp, "mesh.tpac"), true, true).Items.OfType<Metamesh>().First();
        var meshTpl = meshTplMeta.Meshes.First(m => m.Lod == 0);
        var texGuids = new[] { 0, 2, 4 }.Select(k => matTpl.Textures[k].Guid).ToList();
        // the template textures sit in one of the pack_N.tpac files; only the item tables are read to find them
        var texFile = Path.Combine(tmp, "tex.tpac"); var found = new List<string>();
        foreach (var f in Directory.GetFiles(native, "*.tpac").OrderBy(f => !Path.GetFileName(f).StartsWith("pack_")))
        {
            if (found.Count == 3) break;
            List<Raw.Item> its; try { its = Raw.ReadTable(f); } catch { continue; }
            foreach (var it in its.Where(i => texGuids.Contains(i.Guid)))
            {
                Raw.ExtractWhere(f, Path.Combine(tmp, $"tex{found.Count}.tpac"), i => i.Guid == it.Guid); found.Add(Path.Combine(tmp, $"tex{found.Count}.tpac"));
            }
        }
        if (found.Count < 3) throw new Exception("template textures of " + MatTpl + " not found in Modules/Native/AssetPackages");
        var texTpl = found.SelectMany(f => new AssetPackage(f, true, false).Items.OfType<Texture>()).ToDictionary(t => t.Guid);
        Texture TT(int slot) => texTpl[matTpl.Textures[slot].Guid];

        // ---- build items
        var items = new List<AssetItem>();
        var meta = new Metamesh(); P.Copy(meshTplMeta, meta, "Guid", "Name", "Meshes", "EditmodeMisc", "Variations");
        meta.Guid = Guid.NewGuid(); meta.Name = name; meta.Material = Guid.NewGuid();
        P.Set(meta, "Version", meshTplMeta.Version);
        var matByFbx = new Dictionary<Fbx.Mat, Material>();
        bool single = scene.Parts.Select(p => p.Material).Distinct().Count() == 1;
        int meshNo = 0;
        foreach (var part in scene.Parts)
        {
            if (part.Pos.Count > 65535) throw new Exception($"{part.Material.Name}: {part.Pos.Count} vertices, the limit per material is 65535 (split the mesh)");
            if (!matByFbx.TryGetValue(part.Material, out var mat))
            {
                string mname = single ? name : $"{name}_{Safe(part.Material.Name)}";
                Texture Tex(Fbx.Tex src, string suf, int slot, TextureFormat fmt, Func<byte[]> flat)
                {
                    var (w, h, px) = src != null ? Img.Load(src, o.MaxSize) : (4, 4, flat());
                    if (src == null) Console.WriteLine($"  {mname}{suf}: no texture, using a flat 4x4 one");
                    if (fmt == TextureFormat.BC5 && o.FlipGreen) for (int i = 1; i < px.Length; i += 4) px[i] = (byte)(255 - px[i]);
                    var t = P.MakeTexture(TT(slot), mname + suf, w, h, px, src?.Path ?? "", fmt);
                    items.Add(t); return t;
                }
                var td = Tex(part.Material.Diffuse, "_d", 0, TextureFormat.DXT1, () => Img.Flat(4, 4, 200, 200, 200));
                var tn = Tex(part.Material.Normal, "_n", 2, TextureFormat.BC5, () => Img.Flat(4, 4, 128, 128, 255));
                var ts = Tex(part.Material.Specular, "_s", 4, TextureFormat.DXT1, () => Img.Flat(4, 4, 31, 90, 220));
                mat = new Material(); P.Copy(matTpl, mat, "Guid", "Name", "Textures", "ExtraMaterialSettings");
                var extra = new Material.ExtraMaterialSetting(); P.Copy(matTpl.ExtraMaterialSettings, extra); mat.ExtraMaterialSettings = extra;
                mat.Guid = Guid.NewGuid(); mat.Name = mname; mat.Textures.Clear();
                mat.Textures[0] = new AssetDependence<Texture>(td.Guid); mat.Textures[2] = new AssetDependence<Texture>(tn.Guid); mat.Textures[4] = new AssetDependence<Texture>(ts.Guid);
                items.Add(mat); matByFbx[part.Material] = mat;
            }
            meta.Meshes.Add(MakeMesh(meshTpl, meshNo++ == 0 ? name : $"{name}.{meshNo - 1}", part, mat));
        }
        meta.EditmodeMisc = new ExternalLoader<EditmodeMiscData>(P.MakeMisc(meta.Meshes.Select(m => (m.Name, meta.Name)))) { OwnerGuid = meta.Guid };
        meta.RegisterMeshDataSegments(); meta.TypelessDataSegments.Clear();
        foreach (var m in meta.Meshes) meta.TypelessDataSegments.Add(m.EditData);
        meta.TypelessDataSegments.Add(meta.EditmodeMisc);
        foreach (var m in meta.Meshes) meta.TypelessDataSegments.Add(m.VertexStream);
        items.Add(meta);

        // ---- write
        string pkgDir = Path.Combine(o.Out, "AssetPackages"), prefabDir = Path.Combine(o.Out, "Prefabs");
        Directory.CreateDirectory(pkgDir); Directory.CreateDirectory(prefabDir);
        string tpac = Path.Combine(pkgDir, name + ".tpac");
        Pack.Write(tpac, Guid.NewGuid(), Pack.FromItems(items), o.Compress);
        File.WriteAllText(Path.Combine(prefabDir, name + ".xml"),
            $"<prefabs>\n\t<game_entity name=\"{name}\" old_prefab_name=\"\">\n\t\t<transform position=\"0.000, 0.000, 0.000\" rotation_euler=\"0.000, 0.000, 0.000\"/>\n\t\t<components>\n\t\t\t<meta_mesh_component name=\"{name}\"/>\n\t\t</components>\n\t</game_entity>\n</prefabs>\n", new UTF8Encoding(false));
        Console.WriteLine($"wrote {tpac} ({new FileInfo(tpac).Length} bytes)");
        Console.WriteLine($"wrote {Path.Combine(prefabDir, name + ".xml")} (prefab '{name}', no collision)");
        return Verify(tpac, scene);
    }

    static Mesh MakeMesh(Mesh tpl, string meshName, Fbx.Part part, Material mat)
    {
        int nv = part.Pos.Count;
        var white = new AbstractMeshData.Color { R = 255, G = 255, B = 255, A = 255 };
        var v = new VertexStreamData
        {
            Indices = part.Idx.ToArray(), Positions = part.Pos.ToArray(), Normals = part.Nrm.ToArray(),
            Uv1 = part.Uv.Select(u => new Vector2(u.X, 1f - u.Y)).ToArray(),   // FBX v up -> engine v down
            Uv2 = Enumerable.Repeat(new Vector2(0, 1), nv).ToArray(),
            Colors1 = Enumerable.Repeat(white, nv).ToArray(), Colors2 = Enumerable.Repeat(white, nv).ToArray(),
            BoneWeights = new VertexStreamData.BoneWeight[nv], BoneIndices = new VertexStreamData.BoneIndex[nv],   // static: zeroed like vanilla
        };
        P.Derive(v);
        var raw = new P.RawStream { Raw = P.Serialize(v) };
        foreach (var f in typeof(VertexStreamData).GetProperties()) if (f.CanWrite) { try { f.SetValue(raw, f.GetValue(v)); } catch { } }

        var mesh = new Mesh(); P.Copy(tpl, mesh, "Guid", "Name", "VertexStream", "EditData", "Material", "Lod", "BoundingBox", "PositionCount", "VertexCount", "FaceCount", "SkinDataSize", "VertexKeyCount", "MaterialFlags");
        mesh.Guid = Guid.NewGuid(); mesh.Name = meshName; mesh.Lod = 0; mesh.IsCompleteMesh = true; mesh.UnknownInt2 = 0;
        mesh.Material = new AssetDependence<Material>(mat.Guid);
        P.Set(mesh, "VertexKeyCount", 0); mesh.MaterialFlags.Clear();
        var edit = P.MakeEditData(v, out int uniquePos); edit.Bones = Array.Empty<MeshEditData.Bone>();
        mesh.SetGeometryCounts(uniquePos, nv, v.Indices.Length / 3); P.Set(mesh, "SkinDataSize", 0);
        var min = new Vector3(float.MaxValue); var max = new Vector3(float.MinValue);
        foreach (var p in v.Positions) { min = Vector3.Min(min, p); max = Vector3.Max(max, p); }
        mesh.BoundingBox = new BoundingBox(min, max);
        mesh.VertexStream = new ExternalLoader<VertexStreamData>(raw) { OwnerGuid = mesh.Guid };
        mesh.VertexStream.UserData["hasqtangent"] = true;
        mesh.EditData = new ExternalLoader<MeshEditData>(edit) { OwnerGuid = mesh.Guid };
        return mesh;
    }

    // Read the package back with both readers: counts, bounds, material/texture links inside the package, hashes.
    static int Verify(string tpac, Fbx.Scene scene)
    {
        int bad = 0;
        var back = new AssetPackage(tpac, true, true);
        var mats = back.Items.OfType<Material>().ToDictionary(m => m.Guid);
        var texs = back.Items.OfType<Texture>().ToDictionary(t => t.Guid);
        var mm = back.Items.OfType<Metamesh>().Single();
        for (int i = 0; i < mm.Meshes.Count; i++)
        {
            var me = mm.Meshes[i]; var s = me.VertexStream.Data; var part = scene.Parts[i];
            bool ok = s.Positions.Length == part.Pos.Count && s.Indices.Length == part.Idx.Count && s.Indices.Max() < s.Positions.Length
                   && mats.TryGetValue(me.Material.Guid, out var m) && new[] { 0, 2, 4 }.All(k => texs.ContainsKey(m.Textures[k].Guid));
            if (!ok) bad++;
            var bb = me.BoundingBox;
            Console.WriteLine($"  verify mesh {me.Name}: verts={s.Positions.Length} tris={s.Indices.Length / 3} bbox=({bb.Min.X:F3},{bb.Min.Y:F3},{bb.Min.Z:F3})..({bb.Max.X:F3},{bb.Max.Y:F3},{bb.Max.Z:F3}) {(ok ? "OK" : "BAD")}");
        }
        foreach (var t in texs.Values) Console.WriteLine($"  verify texture {t.Name}: {t.Width}x{t.Height} {t.Format} mips={t.MipmapCount}");
        bad += XxHash.Verify(tpac);
        Console.WriteLine(bad == 0 ? "VERIFY OK" : $"VERIFY FAILED ({bad})");
        return bad == 0 ? 0 : 1;
    }

    static readonly string[] ImageExt = { ".png", ".jpg", ".jpeg", ".tga", ".bmp", ".tif", ".tiff" };

    // <base>_<suffix>.<ext> (also <base>-<suffix>, <base><Suffix>) in the FBX folder or its "textures" folder, base = material
    // name first, then the FBX file name; case-insensitive.
    static Fbx.Tex AutoTex(string fbxPath, string matName, string fbxName, string kind, params string[] suffixes)
    {
        string dir = Path.GetDirectoryName(Path.GetFullPath(fbxPath));
        var files = new[] { dir, Path.Combine(dir, "textures"), Path.Combine(dir, "Textures") }.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase)
            .SelectMany(Directory.GetFiles).Where(f => ImageExt.Contains(Path.GetExtension(f).ToLowerInvariant())).ToList();
        foreach (var b in new[] { matName, fbxName }.Where(x => !string.IsNullOrEmpty(x)))
            foreach (var suf in suffixes)
                foreach (var sep in new[] { "_", "-", "" })
                {
                    if (sep == "" && suf.Length < 3) continue;   // "boxs.png" is not box's specular
                    var hit = files.FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).Equals(b + sep + suf, StringComparison.OrdinalIgnoreCase));
                    if (hit == null) continue;
                    Console.WriteLine($"  matched {kind} for '{matName}': {Path.GetFileName(hit)}");
                    return new Fbx.Tex { Path = hit };
                }
        return null;
    }

    static string Safe(string s) => new string(s.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) && c < 128 ? c : '_').ToArray());
}
