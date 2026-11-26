using TpacToolMax.Lib;

// roundtrip <in.tpac> <out.tpac>
// 1. container: every item re-written by Pack (our own writer) from the parsed table -> must be byte-identical.
// 2. content: metadata of Metamesh / Material / Texture items and their data segments (vertex stream, edit data,
//    pixels) re-serialised by the writer library and compared with the original decompressed bytes.
// 3. compression: decompressed segment data re-compressed with our LZ4HC and compared with the stored bytes.
static class RoundTrip
{
    public static int Run(string src, string dst)
    {
        var (pg, items) = Raw.Read(src);
        Pack.Write(dst, pg, items.Select(i => new Pack.Item(i, i.Segs.Select(s => Pack.SegSource.Stored(src, s)).ToList())).ToList());
        bool same = File.ReadAllBytes(src).AsSpan().SequenceEqual(File.ReadAllBytes(dst));
        Console.WriteLine($"1. container: {items.Count} items, {items.Sum(i => i.Segs.Count)} segments -> {(same ? "BYTE-IDENTICAL" : "DIFFERENT")}");

        var pkg = new AssetPackage(src, true, true);
        var byGuid = items.ToDictionary(i => i.Guid);
        var stats = new SortedDictionary<string, (int ok, int bad)>();
        void Count(string k, bool ok) { var v = stats.GetValueOrDefault(k); stats[k] = ok ? (v.ok + 1, v.bad) : (v.ok, v.bad + 1); }
        foreach (var it in pkg.Items.Where(i => i is Metamesh || i is Material || i is Texture))
        {
            var raw = byGuid[it.Guid];
            var wm = Meta.Write(it); bool meq = wm.AsSpan().SequenceEqual(raw.Meta);
            Count($"metadata {it.GetType().Name}", meq);
            if (!meq && Environment.GetEnvironmentVariable("TPAC_DEBUG") != null)
            {
                int d = 0; while (d < Math.Min(wm.Length, raw.Meta.Length) && wm[d] == raw.Meta[d]) d++;
                Console.WriteLine($"   meta {it.Name}: mine {wm.Length} B, orig {raw.Meta.Length} B, first diff @{d}: mine {Convert.ToHexString(wm.AsSpan(Math.Max(0,d-8), Math.Min(24, wm.Length-Math.Max(0,d-8))))} orig {Convert.ToHexString(raw.Meta.AsSpan(Math.Max(0,d-8), Math.Min(24, raw.Meta.Length-Math.Max(0,d-8))))}");
            }
            var loaders = it switch
            {
                Metamesh m => m.Meshes.SelectMany(x => new AbstractExternalLoader[] { x.VertexStream, x.EditData }).Append(m.EditmodeMisc),
                Texture t => new AbstractExternalLoader[] { t.TexturePixels },
                _ => Array.Empty<AbstractExternalLoader>()
            };
            foreach (var l in loaders.Where(l => l != null))
            {
                var seg = raw.Segs.FirstOrDefault(s => s.Type == l.TypeGuid && s.Owner == l.OwnerGuid);
                if (seg == null) continue;
                var data = (ExternalData)l.GetType().GetProperty("Data").GetValue(l);
                if (data is VertexStreamData vs)   // the importer writes streams with P.Serialize, not the library
                    Count("segment VertexStreamData via P.Serialize", P.Serialize(vs).AsSpan().SequenceEqual(Raw.SegData(src, seg)));
                if (data is EditmodeMiscData em)   // and misc data with P.MakeMisc
                {
                    var mk = P.MakeMisc(em.UnknownStringPairs.Select(t => (t.Item1, t.Item2)));
                    var mm = new MemoryStream(); mk.WriteData(new BinaryWriter(mm), l.UserData);
                    Count("segment EditmodeMiscData via P.MakeMisc", mm.ToArray().AsSpan().SequenceEqual(Raw.SegData(src, seg)));
                }
                var ms = new MemoryStream();
                try { data.WriteData(new BinaryWriter(ms), l.UserData); }
                catch { Count($"segment {data.GetType().Name} (library cannot write it)", false); continue; }
                var orig = Raw.SegData(src, seg); var mine = ms.ToArray();
                bool eq = mine.AsSpan().SequenceEqual(orig);
                Count($"segment {data.GetType().Name}", eq);
                if (!eq && Environment.GetEnvironmentVariable("TPAC_DEBUG") != null)
                {
                    int d = 0; while (d < Math.Min(mine.Length, orig.Length) && mine[d] == orig[d]) d++;
                    Console.WriteLine($"   {it.Name} {data.GetType().Name}: mine {mine.Length} B, orig {orig.Length} B, first diff @{d}");
                }
            }
        }
        Console.WriteLine("2. content re-serialised by the writer library vs original:");
        foreach (var kv in stats) Console.WriteLine($"   {kv.Key}: {kv.Value.ok} identical, {kv.Value.bad} different");

        int lzSame = 0, lzTotal = 0;
        foreach (var it in items) foreach (var s in it.Segs.Where(s => s.Fmt == 1).Take(3))
        {
            lzTotal++;
            if (Pack.Lz4(Raw.SegData(src, s)).AsSpan().SequenceEqual(Pack.SegSource.Stored(src, s).Bytes)) lzSame++;
        }
        Console.WriteLine($"3. LZ4HC re-compression: {lzSame}/{lzTotal} segments give the same stored bytes");
        return same ? 0 : 1;
    }
}
