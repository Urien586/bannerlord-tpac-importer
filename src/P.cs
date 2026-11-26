// Helpers for vertex streams, edit data, textures (DXT1 / DXT5 / BC5 with mips) and template copying.
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using TpacToolMax.Lib;
using VS = TpacToolMax.Lib.VertexStreamData;

static class P
{
    // ------------------------------------------------------------------ vertex stream
    public class RawStream : VertexStreamData
    {
        public byte[] Raw;
        public override void WriteData(BinaryWriter stream, IDictionary<object, object> userdata) => stream.Write(Raw);
    }

    static byte[] Bytes<T>(T[] a) where T : unmanaged => MemoryMarshal.AsBytes(a.AsSpan()).ToArray();

    public static byte[] Serialize(VertexStreamData v)
    {
        var ms = new MemoryStream(); var bw = new BinaryWriter(ms);
        bw.Write(v.Indices.Length);
        foreach (var i in v.Indices) bw.Write((ushort)i);
        var arrays = new[] {
            Bytes(v.Colors1), Bytes(v.Colors2), Bytes(v.Uv1), Bytes(v.Uv2), Bytes(v.Positions), Bytes(v.UnknownAnotherPositions), Bytes(v.Normals), Bytes(v.Tangents),
            Bytes(v.BoneWeights), Bytes(v.BoneIndices), Bytes(v.CompressedNormals), Bytes(v.CompressedPositions), Bytes(v.CompressedTangents), Bytes(v.TangentTransform) };
        long off = arrays.Length * 16;
        foreach (var a in arrays) { bw.Write((ulong)off); bw.Write((ulong)a.Length); off += a.Length; }
        foreach (var a in arrays) bw.Write(a);
        return ms.ToArray();
    }

    static T Cast<T, U>(U value) where T : unmanaged where U : unmanaged => MemoryMarshal.Cast<U, T>(new[] { value })[0];

    static uint Quant(float v, int max) => (uint)Math.Clamp((int)Math.Floor((v * 0.5f + 0.5f) * max), 0, max);

    /// <summary>Fills tangents and every packed array from positions / normals / uv / skinning / indices (all in game space).</summary>
    public static void Derive(VertexStreamData v, bool keepTangents = false)
    {
        int n = v.Positions.Length;
        var T = new Vector3[n]; var B = new Vector3[n];
        for (int f = 0; f + 2 < v.Indices.Length; f += 3)
        {
            int a = v.Indices[f], b = v.Indices[f + 1], c = v.Indices[f + 2];
            var e1 = v.Positions[b] - v.Positions[a]; var e2 = v.Positions[c] - v.Positions[a];
            var d1 = v.Uv1[b] - v.Uv1[a]; var d2 = v.Uv1[c] - v.Uv1[a];
            float det = d1.X * d2.Y - d2.X * d1.Y;
            if (Math.Abs(det) < 1e-12f) continue;
            float r = 1f / det;
            var t = (e1 * d2.Y - e2 * d1.Y) * r; var bt = (e2 * d1.X - e1 * d2.X) * r;
            foreach (var i in new[] { a, b, c }) { T[i] += t; B[i] += bt; }
        }
        var keptTan = keepTangents ? v.Tangents : null;
        v.Tangents = new Vector4[n]; v.CompressedPositions = new VS.Half4[n]; v.CompressedNormals = new VS.X11Y11Z10[n];
        v.CompressedTangents = new VS.X10Y11Z10W1[n]; v.TangentTransform = new VS.SnormShort4[n];
        v.UnknownAnotherPositions = (Vector3[])v.Positions.Clone();
        for (int i = 0; i < n; i++)
        {
            var N = Vector3.Normalize(v.Normals[i]);
            var t = T[i] - N * Vector3.Dot(N, T[i]);
            if (t.LengthSquared() < 1e-12f) { t = Math.Abs(N.X) < 0.9f ? Vector3.Cross(N, Vector3.UnitX) : Vector3.Cross(N, Vector3.UnitY); }
            t = Vector3.Normalize(t);
            float w = Vector3.Dot(Vector3.Cross(N, t), B[i]) < 0 ? -1f : 1f;
            if (keptTan != null) { var kt = keptTan[i]; t = new Vector3(kt.X, kt.Y, kt.Z); w = kt.W; }
            v.Tangents[i] = new Vector4(t, w);
            var p = v.Positions[i];
            v.CompressedPositions[i] = Cast<VS.Half4, ulong>(
                (ulong)BitConverter.HalfToUInt16Bits((Half)p.X) | ((ulong)BitConverter.HalfToUInt16Bits((Half)p.Y) << 16) |
                ((ulong)BitConverter.HalfToUInt16Bits((Half)p.Z) << 32) | ((ulong)BitConverter.HalfToUInt16Bits((Half)1f) << 48));
            v.CompressedNormals[i] = Cast<VS.X11Y11Z10, uint>(Quant(N.Z, 1023) | (Quant(N.Y, 2047) << 10) | (Quant(N.X, 2047) << 21));
            v.CompressedTangents[i] = Cast<VS.X10Y11Z10W1, uint>(Quant(t.Z, 1023) | (Quant(t.Y, 2047) << 10) | (Quant(t.X, 1023) << 21) | (w < 0 ? 1u << 31 : 0u));
            var bn = Vector3.Cross(N, t);
            var q = Quaternion.Normalize(Quaternion.CreateFromRotationMatrix(new Matrix4x4(N.X, N.Y, N.Z, 0, t.X, t.Y, t.Z, 0, bn.X, bn.Y, bn.Z, 0, 0, 0, 0, 1)));
            bool wantNegW = w > 0;
            if ((q.W < 0) != wantNegW) q = new Quaternion(-q.X, -q.Y, -q.Z, -q.W);
            VS.SnormShort4 s = q; v.TangentTransform[i] = s;
        }
    }

    // ------------------------------------------------------------------ helpers copied from the Lib's own data
    public static void Copy(object src, object dst, params string[] skip)
    {
        foreach (var p in src.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!p.CanWrite || !p.CanRead || skip.Contains(p.Name) || p.GetIndexParameters().Length > 0) continue;
            try { p.SetValue(dst, p.GetValue(src)); } catch { }
        }
    }

    public static void Set(object o, string prop, object value) { var pi = o.GetType().GetProperty(prop, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance); var sm = pi.GetSetMethod(true); sm.Invoke(o, new[] { value }); }

    public static EditmodeMiscData MakeMisc(IEnumerable<(string mesh, string meta)> pairs)
    {
        var ms = new MemoryStream(); var bw = new BinaryWriter(ms);
        var list = pairs.ToList(); bw.Write(list.Count);
        foreach (var (a, b) in list) { var ba = Encoding.UTF8.GetBytes(a); bw.Write(ba.Length); bw.Write(ba); var bb = Encoding.UTF8.GetBytes(b); bw.Write(bb.Length); bw.Write(bb); }
        var d = new EditmodeMiscData(); d.UnknownStringPairs.AddRange(list.Select(p => Tuple.Create(p.mesh, p.meta)));
        foreach (var f in typeof(ExternalData).GetFields(BindingFlags.NonPublic | BindingFlags.Instance)) if (f.FieldType == typeof(byte[])) f.SetValue(d, ms.ToArray());
        return d;
    }
    static ushort To565(int r, int g, int b) => (ushort)(((r * 31 + 127) / 255 << 11) | ((g * 63 + 127) / 255 << 5) | ((b * 31 + 127) / 255));
    static (int r, int g, int b) From565(ushort c) => ((c >> 11 & 31) * 255 / 31, (c >> 5 & 63) * 255 / 63, (c & 31) * 255 / 31);

    public static byte[] Dxt1(byte[] rgba, int w, int h)
    {
        int bw = Math.Max(1, (w + 3) / 4), bh = Math.Max(1, (h + 3) / 4);
        var res = new byte[bw * bh * 8]; int o = 0;
        var px = new (int r, int g, int b)[16];
        for (int by = 0; by < bh; by++) for (int bx = 0; bx < bw; bx++)
        {
            int minR = 255, minG = 255, minB = 255, maxR = 0, maxG = 0, maxB = 0;
            for (int i = 0; i < 16; i++)
            {
                int x = Math.Min(w - 1, bx * 4 + (i & 3)), y = Math.Min(h - 1, by * 4 + (i >> 2));
                int k = (y * w + x) * 4; px[i] = (rgba[k], rgba[k + 1], rgba[k + 2]);
                minR = Math.Min(minR, px[i].r); minG = Math.Min(minG, px[i].g); minB = Math.Min(minB, px[i].b);
                maxR = Math.Max(maxR, px[i].r); maxG = Math.Max(maxG, px[i].g); maxB = Math.Max(maxB, px[i].b);
            }
            int ir = (maxR - minR) / 16, ig = (maxG - minG) / 16, ib = (maxB - minB) / 16;
            ushort c0 = To565(maxR - ir, maxG - ig, maxB - ib), c1 = To565(minR + ir, minG + ig, minB + ib);
            if (c0 < c1) (c0, c1) = (c1, c0);
            uint bits = 0;
            if (c0 == c1) { /* flat block */ }
            else
            {
                var a = From565(c0); var b = From565(c1);
                var pal = new[] { a, b, ((2 * a.r + b.r) / 3, (2 * a.g + b.g) / 3, (2 * a.b + b.b) / 3), ((a.r + 2 * b.r) / 3, (a.g + 2 * b.g) / 3, (a.b + 2 * b.b) / 3) };
                for (int i = 0; i < 16; i++)
                {
                    int best = 0, bd = int.MaxValue;
                    for (int j = 0; j < 4; j++) { int dr = px[i].r - pal[j].Item1, dg = px[i].g - pal[j].Item2, db = px[i].b - pal[j].Item3; int d = dr * dr + dg * dg + db * db; if (d < bd) { bd = d; best = j; } }
                    bits |= (uint)best << (2 * i);
                }
            }
            res[o++] = (byte)c0; res[o++] = (byte)(c0 >> 8); res[o++] = (byte)c1; res[o++] = (byte)(c1 >> 8);
            res[o++] = (byte)bits; res[o++] = (byte)(bits >> 8); res[o++] = (byte)(bits >> 16); res[o++] = (byte)(bits >> 24);
        }
        return res;
    }

    // ------------------------------------------------------------------ textures (DXT1 / BC5 with full mip chain)
    static byte[] Bc4Block(byte[] rgba, int w, int h, int bx, int by, int ch)
    {
        var v = new int[16]; int lo = 255, hi = 0;
        for (int i = 0; i < 16; i++)
        {
            int x = Math.Min(w - 1, bx * 4 + (i & 3)), y = Math.Min(h - 1, by * 4 + (i >> 2));
            v[i] = rgba[(y * w + x) * 4 + ch]; lo = Math.Min(lo, v[i]); hi = Math.Max(hi, v[i]);
        }
        var o = new byte[8]; o[0] = (byte)hi; o[1] = (byte)lo;   // e0 >= e1 -> 8 interpolated values
        if (hi == lo) return o;
        var pal = new int[8]; pal[0] = hi; pal[1] = lo;
        for (int k = 1; k <= 6; k++) pal[k + 1] = ((7 - k) * hi + k * lo + 3) / 7;
        ulong bits = 0;
        for (int i = 0; i < 16; i++)
        {
            int best = 0, bd = int.MaxValue;
            for (int j = 0; j < 8; j++) { int d = Math.Abs(v[i] - pal[j]); if (d < bd) { bd = d; best = j; } }
            bits |= (ulong)best << (3 * i);
        }
        for (int i = 0; i < 6; i++) o[2 + i] = (byte)(bits >> (8 * i));
        return o;
    }

    // DXT5 = BC4 alpha block (channel 3) + DXT1 colour block (always decoded in 4-colour mode; Dxt1 keeps c0 >= c1)
    public static byte[] Dxt5(byte[] rgba, int w, int h)
    {
        int bw = Math.Max(1, (w + 3) / 4), bh = Math.Max(1, (h + 3) / 4);
        var col = Dxt1(rgba, w, h); var res = new byte[bw * bh * 16];
        for (int by = 0, k = 0; by < bh; by++) for (int bx = 0; bx < bw; bx++, k++)
        {
            Array.Copy(Bc4Block(rgba, w, h, bx, by, 3), 0, res, k * 16, 8);
            Array.Copy(col, k * 8, res, k * 16 + 8, 8);
        }
        return res;
    }

    static byte[] Bc5(byte[] rgba, int w, int h)
    {
        int bw = Math.Max(1, (w + 3) / 4), bh = Math.Max(1, (h + 3) / 4);
        var res = new byte[bw * bh * 16]; int o = 0;
        for (int by = 0; by < bh; by++) for (int bx = 0; bx < bw; bx++)
        {
            Array.Copy(Bc4Block(rgba, w, h, bx, by, 0), 0, res, o, 8); o += 8;
            Array.Copy(Bc4Block(rgba, w, h, bx, by, 1), 0, res, o, 8); o += 8;
        }
        return res;
    }

    static (List<byte[]> mips, int count) MipChain(byte[] rgba, int w, int h, Func<byte[], int, int, byte[]> enc)
    {
        var list = new List<byte[]>(); var cur = rgba; int cw = w, ch = h;
        while (true)
        {
            list.Add(enc(cur, cw, ch));
            if (cw == 1 && ch == 1) break;
            int nw = Math.Max(1, cw / 2), nh = Math.Max(1, ch / 2);
            var next = new byte[nw * nh * 4];
            for (int y = 0; y < nh; y++) for (int x = 0; x < nw; x++) for (int c = 0; c < 4; c++)
            {
                int sum = 0, cnt = 0;
                for (int dy = 0; dy < 2; dy++) for (int dx = 0; dx < 2; dx++) { int sx = Math.Min(cw - 1, x * 2 + dx), sy = Math.Min(ch - 1, y * 2 + dy); sum += cur[(sy * cw + sx) * 4 + c]; cnt++; }
                next[(y * nw + x) * 4 + c] = (byte)((sum + cnt / 2) / cnt);
            }
            cur = next; cw = nw; ch = nh;
        }
        return (list, list.Count);
    }

    public static Texture MakeTexture(Texture template, string name, int w, int h, byte[] rgba, string source, TextureFormat fmt)
    {
        var (list, mips) = fmt == TextureFormat.BC5 ? MipChain(rgba, w, h, Bc5) : fmt == TextureFormat.DXT5 ? MipChain(rgba, w, h, Dxt5) : MipChain(rgba, w, h, Dxt1);
        var t = new Texture(); Copy(template, t, "Guid", "Name", "TexturePixels", "Source", "Width", "Height", "MipmapCount", "Format", "GeneratedAssets", "BillboardMaterial");
        t.Guid = Guid.NewGuid(); t.Name = name; t.Source = source; t.Width = (uint)w; t.Height = (uint)h; t.MipmapCount = (byte)mips; t.Format = fmt; t.ArrayCount = 1;
        var px = new TexturePixelData { RawImage = new[] { list.ToArray() }, PrimaryRawImage = list[0] };
        var ld = new ExternalLoader<TexturePixelData>(px) { OwnerGuid = t.Guid };
        ld.UserData["width"] = w; ld.UserData["height"] = h; ld.UserData["array"] = 1; ld.UserData["mipmap"] = mips; ld.UserData["format"] = fmt.ToString();
        t.TexturePixels = ld;
        t.TypelessDataSegments.Clear(); t.TypelessDataSegments.Add(ld);
        return t;
    }

    public static (int w, int h, byte[] rgba) ReadRgba(string path)
    {
        var b = File.ReadAllBytes(path);
        return (BitConverter.ToInt32(b, 0), BitConverter.ToInt32(b, 4), b.AsSpan(8).ToArray());
    }

    public static MeshEditData MakeEditData(VertexStreamData v, out int uniquePositions)
    {
        int n = v.Positions.Length; var map = new Dictionary<(float, float, float), int>(); var pos = new List<Vector4>(); var bones = new List<MeshEditData.Bone>();
        var verts = new MeshEditData.Vertex[n];
        for (int i = 0; i < n; i++)
        {
            var pp = v.Positions[i]; var key = (pp.X, pp.Y, pp.Z);
            if (!map.TryGetValue(key, out int pi))
            {
                pi = pos.Count; map[key] = pi; pos.Add(new Vector4(pp, 1));
                var bw = v.BoneWeights[i]; var bi = v.BoneIndices[i];
                bones.Add(new MeshEditData.Bone { W0 = bw.W1 / 255f, W1 = bw.W2 / 255f, W2 = bw.W3 / 255f, W3 = bw.W4 / 255f, B0 = bi.B1, B1 = bi.B2, B2 = bi.B3, B3 = bi.B4 });
            }
            var N = Vector3.Normalize(v.Normals[i]); var t4 = v.Tangents[i]; var T = new Vector3(t4.X, t4.Y, t4.Z); var B = Vector3.Cross(N, T) * t4.W;
            verts[i] = new MeshEditData.Vertex
            {
                PositionIndex = (uint)pi, Normal = new Vector4(N, 1), Tangent = new Vector4(T, t4.W), Binormal = new Vector4(B, 1), Padding = new Vector4(N, 1),
                Uv = new Vector2(v.Uv1[i].X, 1f - v.Uv1[i].Y), SecondUv = Vector2.Zero,
                Color = new AbstractMeshData.Color { R = 255, G = 255, B = 255, A = 255 }, SecondColor = new AbstractMeshData.Color { R = 0, G = 0, B = 0, A = 0 }
            };
        }
        var faces = new MeshEditData.Face[v.Indices.Length / 3];
        for (int f = 0; f < faces.Length; f++) faces[f] = new MeshEditData.Face { V0 = v.Indices[3 * f], V1 = v.Indices[3 * f + 1], V2 = v.Indices[3 * f + 2] };
        uniquePositions = pos.Count;
        return new MeshEditData { Positions = pos.ToArray(), UnusedVec3 = new Vector4[0], Vertices = verts, Faces = faces, Bones = bones.ToArray(), FaceSmoothingGroupMasks = new int[0] };
    }
}

