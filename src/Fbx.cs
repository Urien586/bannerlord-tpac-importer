using System.IO.Compression;
using System.Numerics;
using System.Text;

// Minimal binary FBX (7.x) reader: static meshes, their materials and texture file paths (or embedded images).
// Output geometry is in "game space": Z up, metres, the same frame Blender shows (Bannerlord uses it too).
static class Fbx
{
    public class Node
    {
        public string Name; public List<object> Props = new(); public List<Node> Kids = new();
        public Node this[string n] => Kids.FirstOrDefault(k => k.Name == n);
        public IEnumerable<Node> All(string n) => Kids.Where(k => k.Name == n);
    }

    public class Tex { public string Path; public byte[] Embedded; public string EmbeddedName; }
    public class Mat { public string Name; public Tex Diffuse, Normal, Specular; }
    public class Part { public Mat Material; public List<Vector3> Pos = new(), Nrm = new(); public List<Vector2> Uv = new(); public List<int> Idx = new(); }
    public class Scene { public List<Part> Parts = new(); public List<string> Warnings = new(); }

    // ------------------------------------------------------------------ binary parsing
    public static Node Parse(byte[] b)
    {
        if (b.Length < 27 || Encoding.ASCII.GetString(b, 0, 18) != "Kaydara FBX Binary")
            throw new Exception(b.Length > 5 && Encoding.ASCII.GetString(b, 0, 5) == "; FBX" ? "ASCII FBX is not supported: export as binary FBX (Blender: the default)" : "not an FBX file");
        uint ver = BitConverter.ToUInt32(b, 23);
        bool wide = ver >= 7500;
        var root = new Node { Name = "" }; int o = 27;
        while (true) { var n = ReadNode(b, ref o, wide); if (n == null) break; root.Kids.Add(n); }
        return root;
    }

    static Node ReadNode(byte[] b, ref int o, bool wide)
    {
        long end = wide ? (long)BitConverter.ToUInt64(b, o) : BitConverter.ToUInt32(b, o);
        long np = wide ? (long)BitConverter.ToUInt64(b, o + 8) : BitConverter.ToUInt32(b, o + 4);
        o += wide ? 24 : 12;
        int nl = b[o++];
        if (end == 0) return null;
        var n = new Node { Name = Encoding.ASCII.GetString(b, o, nl) }; o += nl;
        for (long i = 0; i < np; i++) n.Props.Add(ReadProp(b, ref o));
        while (o < end) { var k = ReadNode(b, ref o, wide); if (k == null) break; n.Kids.Add(k); }
        o = (int)end;
        return n;
    }

    static object ReadProp(byte[] b, ref int o)
    {
        char t = (char)b[o++];
        switch (t)
        {
            case 'Y': o += 2; return (long)BitConverter.ToInt16(b, o - 2);
            case 'C': o += 1; return (long)b[o - 1];
            case 'I': o += 4; return (long)BitConverter.ToInt32(b, o - 4);
            case 'F': o += 4; return (double)BitConverter.ToSingle(b, o - 4);
            case 'D': o += 8; return BitConverter.ToDouble(b, o - 8);
            case 'L': o += 8; return BitConverter.ToInt64(b, o - 8);
            case 'S': case 'R':
            {
                int len = BitConverter.ToInt32(b, o); o += 4;
                var raw = b.AsSpan(o, len).ToArray(); o += len;
                return t == 'S' ? Encoding.UTF8.GetString(raw) : raw;
            }
            case 'f': case 'd': case 'l': case 'i': case 'b':
            {
                int count = BitConverter.ToInt32(b, o), enc = BitConverter.ToInt32(b, o + 4), clen = BitConverter.ToInt32(b, o + 8); o += 12;
                byte[] data = b.AsSpan(o, clen).ToArray(); o += clen;
                if (enc == 1) { using var z = new ZLibStream(new MemoryStream(data), CompressionMode.Decompress); var ms = new MemoryStream(); z.CopyTo(ms); data = ms.ToArray(); }
                return t switch
                {
                    'f' => Enumerable.Range(0, count).Select(i => (double)BitConverter.ToSingle(data, i * 4)).ToArray(),
                    'd' => Enumerable.Range(0, count).Select(i => BitConverter.ToDouble(data, i * 8)).ToArray(),
                    'l' => Enumerable.Range(0, count).Select(i => BitConverter.ToInt64(data, i * 8)).ToArray(),
                    'i' => Enumerable.Range(0, count).Select(i => (long)BitConverter.ToInt32(data, i * 4)).ToArray(),
                    _ => data.Select(x => (long)x).ToArray(),
                };
            }
            default: throw new Exception($"FBX: unknown property type '{t}'");
        }
    }

    // ------------------------------------------------------------------ helpers
    static double[] D(Node n) => n?.Props[0] switch { double[] d => d, long[] l => l.Select(x => (double)x).ToArray(), _ => null };
    static long[] L(Node n) => n?.Props[0] switch { long[] l => l, double[] d => d.Select(x => (long)x).ToArray(), _ => null };
    static string S(Node n, int i = 0) => n?.Props.Count > i ? n.Props[i] as string : null;
    static string Clean(string s) => s?.Split('\0')[0];   // "Name\0\u0001Model" -> "Name"

    // Properties70 lookup: P: "name", "type", "label", "flags", values...
    static List<object> P70(Node n, string name) => n?["Properties70"]?.All("P").FirstOrDefault(p => S(p) == name)?.Props;
    static Vector3 V3(Node n, string name, Vector3 def)
    {
        var p = P70(n, name); if (p == null || p.Count < 7) return def;
        return new Vector3((float)Convert.ToDouble(p[4]), (float)Convert.ToDouble(p[5]), (float)Convert.ToDouble(p[6]));
    }
    static double Num(Node n, string name, double def) { var p = P70(n, name); return p == null || p.Count < 5 ? def : Convert.ToDouble(p[4]); }

    // ------------------------------------------------------------------ scene
    public static Scene Load(string path)
    {
        var root = Parse(File.ReadAllBytes(path));
        var sc = new Scene();
        var gs = root["GlobalSettings"];
        // file axes -> game axes (game/Blender: X right, Z up, front = -Y)
        int up = (int)Num(gs, "UpAxis", 1), upS = (int)Num(gs, "UpAxisSign", 1), fr = (int)Num(gs, "FrontAxis", 2), frS = (int)Num(gs, "FrontAxisSign", 1), co = (int)Num(gs, "CoordAxis", 0), coS = (int)Num(gs, "CoordAxisSign", 1);
        double unit = Num(gs, "UnitScaleFactor", 1) / 100.0;   // FBX unit is centimetres
        var axis = new Matrix4x4();
        void Put(int fileAxis, Vector3 game) { axis[fileAxis, 0] = game.X; axis[fileAxis, 1] = game.Y; axis[fileAxis, 2] = game.Z; }
        Put(co, new Vector3(coS, 0, 0)); Put(up, new Vector3(0, 0, upS)); Put(fr, new Vector3(0, -frS, 0)); axis.M44 = 1;
        var toGame = axis * Matrix4x4.CreateScale((float)unit);

        var objs = root["Objects"]; var byId = new Dictionary<long, Node>();
        foreach (var k in objs.Kids) if (k.Props.Count > 0 && k.Props[0] is long id) byId[id] = k;
        var conns = root["Connections"].All("C").Select(c => (kind: S(c), child: (long)c.Props[1], parent: (long)c.Props[2], prop: S(c, 3))).ToList();
        Node Parent(long id, string type) => conns.Where(c => c.child == id && c.kind == "OO" && byId.TryGetValue(c.parent, out var p) && p.Name == type).Select(c => byId[c.parent]).FirstOrDefault();

        string dir = Path.GetDirectoryName(Path.GetFullPath(path));
        var matCache = new Dictionary<long, Mat>();
        Mat MatOf(long id)
        {
            if (matCache.TryGetValue(id, out var m)) return m;
            m = new Mat { Name = Clean(S(byId[id], 1)) };
            foreach (var c in conns.Where(c => c.parent == id && c.kind == "OP" && byId.TryGetValue(c.child, out var t) && t.Name == "Texture"))
            {
                var tn = byId[c.child];
                var tex = new Tex { Path = ResolveTex(dir, S(tn["FileName"]), S(tn["RelativeFilename"])) };
                var video = conns.Where(v => v.parent == c.child && byId.TryGetValue(v.child, out var vn) && vn.Name == "Video").Select(v => byId[v.child]).FirstOrDefault();
                if (video?["Content"]?.Props.FirstOrDefault() is byte[] emb && emb.Length > 0) { tex.Embedded = emb; tex.EmbeddedName = S(video["RelativeFilename"]) ?? S(video["Filename"]); }
                if (tex.Path == null && tex.Embedded == null) { sc.Warnings.Add($"texture not found: {S(tn["FileName"]) ?? S(tn["RelativeFilename"])}"); continue; }
                string p = c.prop ?? "";
                if (p is "DiffuseColor" or "Maya|baseColor" or "3dsMax|Parameters|base_color_map") m.Diffuse ??= tex;
                else if (p is "NormalMap" or "Bump" or "Maya|normalCamera" or "3dsMax|Parameters|bump_map") m.Normal ??= tex;
                else if (p.Contains("Specular", StringComparison.OrdinalIgnoreCase)) m.Specular ??= tex;
                else sc.Warnings.Add($"material {m.Name}: texture on '{p}' ignored ({Path.GetFileName(tex.Path ?? tex.EmbeddedName)})");
            }
            return matCache[id] = m;
        }

        foreach (var geo in objs.All("Geometry").Where(g => S(g, 2) == "Mesh"))
        {
            long gid = (long)geo.Props[0];
            var model = Parent(gid, "Model");
            if (model == null) { sc.Warnings.Add($"geometry {Clean(S(geo, 1))} has no model, skipped"); continue; }
            if (conns.Any(c => c.parent == gid && byId.TryGetValue(c.child, out var d) && d.Name == "Deformer")) sc.Warnings.Add($"{Clean(S(model, 1))}: skinning/blend shapes ignored (static import)");
            var world = GeoMatrix(model) * WorldMatrix(model, Parent, byId) * toGame;
            Matrix4x4.Invert(world, out var inv); var nrmM = Matrix4x4.Transpose(inv);
            bool flip = world.GetDeterminant() < 0;

            var mats = conns.Where(c => c.child != gid && c.parent == (long)model.Props[0] && byId.TryGetValue(c.child, out var mm) && mm.Name == "Material").Select(c => MatOf(c.child)).ToList();
            if (mats.Count == 0) mats.Add(new Mat { Name = Clean(S(model, 1)) });

            var v = D(geo["Vertices"]); var pvi = L(geo["PolygonVertexIndex"]);
            var ln = geo.All("LayerElementNormal").FirstOrDefault(); var lu = geo.All("LayerElementUV").FirstOrDefault(); var lm = geo.All("LayerElementMaterial").FirstOrDefault();
            if (lu == null) sc.Warnings.Add($"{Clean(S(model, 1))}: no UVs");
            double[] nd = D(ln?["Normals"]); long[] ni = L(ln?["NormalsIndex"]); string nMap = S(ln?["MappingInformationType"]), nRef = S(ln?["ReferenceInformationType"]);
            double[] ud = D(lu?["UV"]); long[] ui = L(lu?["UVIndex"]); string uMap = S(lu?["MappingInformationType"]), uRef = S(lu?["ReferenceInformationType"]);
            long[] mi = L(lm?["Materials"]); string mMap = S(lm?["MappingInformationType"]);

            var parts = new Dictionary<int, (Part part, Dictionary<(int, Vector3, Vector2), int> map)>();
            int poly = 0, start = 0;
            for (int k = 0; k < pvi.Length; k++)
            {
                if (pvi[k] >= 0) continue;
                int count = k - start + 1;
                int mIdx = mi == null || mMap == "AllSame" ? (int)(mi?.FirstOrDefault() ?? 0) : (int)mi[poly];
                mIdx = Math.Clamp(mIdx, 0, mats.Count - 1);
                if (!parts.TryGetValue(mIdx, out var pm)) parts[mIdx] = pm = (new Part { Material = mats[mIdx] }, new());
                var corner = new int[count];
                for (int c = 0; c < count; c++)
                {
                    int pv = start + c; int vi = (int)(pvi[pv] < 0 ? ~pvi[pv] : pvi[pv]);
                    var pos = Vector3.Transform(new Vector3((float)v[3 * vi], (float)v[3 * vi + 1], (float)v[3 * vi + 2]), world);
                    var n = Attr3(nd, ni, nMap, nRef, pv, vi, poly);
                    n = Vector3.Normalize(Vector3.TransformNormal(n, nrmM) + new Vector3(0, 0, 1e-9f));
                    var uv = Attr2(ud, ui, uMap, uRef, pv, vi, poly);
                    var key = (vi, n, uv);
                    if (!pm.map.TryGetValue(key, out int idx)) { idx = pm.part.Pos.Count; pm.map[key] = idx; pm.part.Pos.Add(pos); pm.part.Nrm.Add(n); pm.part.Uv.Add(uv); }
                    corner[c] = idx;
                }
                for (int c = 1; c + 1 < count; c++)   // fan triangulation (convex polygons)
                    if (flip) pm.part.Idx.AddRange(new[] { corner[0], corner[c + 1], corner[c] });
                    else pm.part.Idx.AddRange(new[] { corner[0], corner[c], corner[c + 1] });
                poly++; start = k + 1;
            }
            if (nd == null) foreach (var (p, _) in parts.Values) SmoothNormals(p);
            sc.Parts.AddRange(parts.OrderBy(x => x.Key).Select(x => x.Value.part));
        }
        if (sc.Parts.Count == 0) throw new Exception("no mesh geometry in the FBX");
        return sc;
    }

    static Vector3 Attr3(double[] d, long[] idx, string map, string rf, int pv, int vi, int poly)
    {
        if (d == null) return Vector3.UnitZ;
        int i = map switch { "ByPolygonVertex" => pv, "ByVertex" or "ByVertice" => vi, "ByPolygon" => poly, _ => 0 };
        if (rf == "IndexToDirect" && idx != null) i = (int)idx[i];
        return new Vector3((float)d[3 * i], (float)d[3 * i + 1], (float)d[3 * i + 2]);
    }
    static Vector2 Attr2(double[] d, long[] idx, string map, string rf, int pv, int vi, int poly)
    {
        if (d == null) return Vector2.Zero;
        int i = map switch { "ByPolygonVertex" => pv, "ByVertex" or "ByVertice" => vi, "ByPolygon" => poly, _ => 0 };
        if (rf == "IndexToDirect" && idx != null) i = (int)idx[i];
        return new Vector2((float)d[2 * i], (float)d[2 * i + 1]);
    }

    static void SmoothNormals(Part p)
    {
        var acc = new Vector3[p.Pos.Count];
        for (int f = 0; f < p.Idx.Count; f += 3)
        {
            var n = Vector3.Cross(p.Pos[p.Idx[f + 1]] - p.Pos[p.Idx[f]], p.Pos[p.Idx[f + 2]] - p.Pos[p.Idx[f]]);
            for (int k = 0; k < 3; k++) acc[p.Idx[f + k]] += n;
        }
        for (int i = 0; i < acc.Length; i++) p.Nrm[i] = Vector3.Normalize(acc[i] + new Vector3(0, 0, 1e-9f));
    }

    // FBX node transform (row-vector convention, so local * parent):  S * Rpost^-1 * R * Rpre * T
    static Matrix4x4 Local(Node m)
    {
        static Matrix4x4 Euler(Vector3 deg, int order)
        {
            var x = Matrix4x4.CreateRotationX(deg.X * MathF.PI / 180); var y = Matrix4x4.CreateRotationY(deg.Y * MathF.PI / 180); var z = Matrix4x4.CreateRotationZ(deg.Z * MathF.PI / 180);
            return order switch { 1 => x * z * y, 2 => y * z * x, 3 => y * x * z, 4 => z * x * y, 5 => z * y * x, _ => x * y * z }; // eEulerXYZ = 0: X first
        }
        int order = (int)Num(m, "RotationOrder", 0);
        var post = Euler(V3(m, "PostRotation", Vector3.Zero), 0); Matrix4x4.Invert(post, out var postInv);
        return Matrix4x4.CreateScale(V3(m, "Lcl Scaling", Vector3.One)) * postInv * Euler(V3(m, "Lcl Rotation", Vector3.Zero), order)
             * Euler(V3(m, "PreRotation", Vector3.Zero), 0) * Matrix4x4.CreateTranslation(V3(m, "Lcl Translation", Vector3.Zero));
    }
    static Matrix4x4 GeoMatrix(Node m)
    {
        var r = V3(m, "GeometricRotation", Vector3.Zero) * MathF.PI / 180;
        return Matrix4x4.CreateScale(V3(m, "GeometricScaling", Vector3.One)) * Matrix4x4.CreateRotationX(r.X) * Matrix4x4.CreateRotationY(r.Y) * Matrix4x4.CreateRotationZ(r.Z)
             * Matrix4x4.CreateTranslation(V3(m, "GeometricTranslation", Vector3.Zero));
    }
    static Matrix4x4 WorldMatrix(Node m, Func<long, string, Node> parent, Dictionary<long, Node> byId)
    {
        var w = Local(m);
        for (var p = parent((long)m.Props[0], "Model"); p != null; p = parent((long)p.Props[0], "Model")) w *= Local(p);
        return w;
    }

    static string ResolveTex(string dir, params string[] names)
    {
        foreach (var n in names.Where(n => !string.IsNullOrEmpty(n)))
        {
            var cands = new[] { n, Path.Combine(dir, n), Path.Combine(dir, Path.GetFileName(n)), Path.Combine(dir, "textures", Path.GetFileName(n)) };
            var hit = cands.FirstOrDefault(File.Exists);
            if (hit != null) return Path.GetFullPath(hit);
        }
        return null;
    }
}
