// Lossless .tpac shrinking: the plain data of every segment stays bit-identical (checked by XXH64 after writing).
static class Compress
{
    public static int Analyze(string path)
    {
        var items = Raw.ReadTable(path);
        long total = new FileInfo(path).Length, raw0 = 0, dup = 0; int n0 = 0;
        var byType = new Dictionary<Guid, (long stored, long plain, int n)>();
        var seen = new HashSet<(ulong, ulong)>();
        foreach (var s in items.SelectMany(i => i.Segs))
        {
            var t = byType.GetValueOrDefault(s.Type); byType[s.Type] = (t.stored + (long)s.Stored, t.plain + (long)s.Size, t.n + 1);
            if (s.Fmt == 0) { raw0 += (long)s.Stored; n0++; }
            if (!seen.Add((s.U1, s.Size))) dup += (long)s.Stored;
        }
        Console.WriteLine($"{Path.GetFileName(path)}: {total / 1048576.0:F1} MB, {items.Count} items; uncompressed segs {n0} = {raw0 / 1048576.0:F1} MB; duplicate data {dup / 1048576.0:F1} MB");
        foreach (var (k, v) in byType.OrderByDescending(p => p.Value.stored))
            Console.WriteLine($"  {k}  n={v.n,6}  stored {v.stored / 1048576.0,9:F1} MB  plain {v.plain / 1048576.0,9:F1} MB");
        return 0;
    }

    // Writes a copy where identical segment data is stored once and every segment pointing at it shares the offset.
    // Nothing is re-encoded: each segment's stored bytes, size, hash, version and format stay exactly as they were.
    public static readonly Guid MeshEditData = new("3d41985f-24d2-4fc1-82e4-6a6e0da3f4e2");

    // stripEdit (experimental, unsafe): drop mesh edit data. The game draws from the vertex stream, but it also reads edit
    // data when merging the last LOD of spawned agents (Mission.BuildAgent -> BatchLastLodMeshes) with no null check.
    public static (long before, long after) Run(string src, string dst, Action<string> log = null, bool stripEdit = false)
    {
        if (Path.GetFullPath(src).Equals(Path.GetFullPath(dst), StringComparison.OrdinalIgnoreCase)) throw new Exception("output must be a different file than the input");
        var (pg, items) = Raw.Read(src);
        if (stripEdit) items = items.Select(i => i with { Segs = i.Segs.Where(s => s.Type != MeshEditData).ToList() }).ToList();
        var segs = items.SelectMany(i => i.Segs).ToList();
        var keys = new string[segs.Count];
        using (var fs = File.OpenRead(src))
            for (int k = 0; k < segs.Count; k++) keys[k] = Key(fs, segs[k]);

        // table size does not depend on offset values, so measure it first
        var table = new MemoryStream(); var tw = new BinaryWriter(table);
        var blobOff = new Dictionary<string, long>(); var order = new List<int>();
        void Table(long dataStart)
        {
            table.SetLength(0); blobOff.Clear(); order.Clear(); long off = dataStart; int k = 0;
            foreach (var it in items)
            {
                tw.Write(it.Type.ToByteArray()); tw.Write(it.Guid.ToByteArray()); tw.Write(it.Ver);
                var nb = System.Text.Encoding.UTF8.GetBytes(it.Name); tw.Write(nb.Length); tw.Write(nb);
                tw.Write((ulong)it.Meta.Length); tw.Write(it.Meta); tw.Write(it.Check); tw.Write(it.Segs.Count);
                foreach (var s in it.Segs)
                {
                    if (!blobOff.TryGetValue(keys[k], out long at)) { blobOff[keys[k]] = at = off; off += (long)s.Stored; order.Add(k); }
                    tw.Write((ulong)at); tw.Write(s.Size); tw.Write(s.Stored); tw.Write(s.Owner.ToByteArray()); tw.Write(s.Type.ToByteArray());
                    tw.Write(s.U1); tw.Write(s.U2); tw.Write(s.Fmt); k++;
                }
                tw.Write(it.Deps); tw.Write(it.DepBytes);
            }
            tw.Flush();
        }
        Table(0); long len = table.Length; Table(36 + len);

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(dst)));
        string tmp = dst + ".part";
        using (var inp = File.OpenRead(src))
        using (var o = new BinaryWriter(File.Create(tmp)))
        {
            o.Write(0x43415054u); o.Write(2u); o.Write(pg.ToByteArray()); o.Write(items.Count); o.Write((uint)len); o.Write(0u);
            o.Write(table.ToArray());
            foreach (int k in order) { inp.Position = (long)segs[k].Off; CopyN(inp, o.BaseStream, (long)segs[k].Stored); }
        }
        Check(src, tmp, stripEdit);
        File.Move(tmp, dst, true);
        long a = new FileInfo(src).Length, b = new FileInfo(dst).Length;
        log?.Invoke($"{Path.GetFileName(src)}: {Mb(a)} -> {Mb(b)} ({100.0 * (a - b) / a:F1}% smaller, {segs.Count - order.Count} duplicate segments merged)");
        return (a, b);
    }

    // folder or single file; output keeps the file names
    public static int RunAll(string input, string outDir, Action<string> log, bool stripEdit = false)
    {
        var files = Directory.Exists(input) ? Directory.GetFiles(input, "*.tpac").OrderBy(f => f).ToArray() : new[] { input };
        if (files.Length == 0) throw new Exception("no .tpac files in " + input);
        long a = 0, b = 0;
        foreach (var f in files) { var (x, y) = Run(f, Path.Combine(outDir, Path.GetFileName(f)), log, stripEdit); a += x; b += y; }
        if (files.Length > 1) log($"total: {Mb(a)} -> {Mb(b)} ({100.0 * (a - b) / a:F1}% smaller)");
        log("output: " + outDir);
        return 0;
    }

    static string Mb(long n) => $"{n / 1048576.0:F1} MB";

    static string Key(FileStream fs, Raw.Seg s)
    {
        fs.Position = (long)s.Off;
        using var h = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        var buf = new byte[1 << 20]; long left = (long)s.Stored;
        while (left > 0) { int r = fs.Read(buf, 0, (int)Math.Min(buf.Length, left)); if (r <= 0) throw new EndOfStreamException(); h.AppendData(buf, 0, r); left -= r; }
        return $"{s.Fmt}:{s.Size}:{s.Stored}:{Convert.ToHexString(h.GetHashAndReset())}";
    }

    static void CopyN(Stream i, Stream o, long n)
    {
        var buf = new byte[1 << 20];
        while (n > 0) { int r = i.Read(buf, 0, (int)Math.Min(buf.Length, n)); if (r <= 0) throw new EndOfStreamException(); o.Write(buf, 0, r); n -= r; }
    }

    // every item/segment field except the offset must match, and every segment's stored bytes must be identical
    static void Check(string a, string b, bool stripEdit = false)
    {
        var (ga, ia) = Raw.Read(a);
        if (stripEdit) ia = ia.Select(i => i with { Segs = i.Segs.Where(s => s.Type != MeshEditData).ToList() }).ToList(); var (gb, ib) = Raw.Read(b);
        if (ga != gb || ia.Count != ib.Count) throw new Exception("check failed: item table differs");
        using var fa = File.OpenRead(a); using var fb = File.OpenRead(b);
        for (int i = 0; i < ia.Count; i++)
        {
            var (x, y) = (ia[i], ib[i]);
            if (x.Type != y.Type || x.Guid != y.Guid || x.Ver != y.Ver || x.Name != y.Name || x.Check != y.Check || !x.Meta.AsSpan().SequenceEqual(y.Meta)
                || x.Segs.Count != y.Segs.Count || !x.DepBytes.AsSpan().SequenceEqual(y.DepBytes)) throw new Exception($"check failed: item {x.Name}");
            for (int s = 0; s < x.Segs.Count; s++)
                if (x.Segs[s] with { Off = 0 } != y.Segs[s] with { Off = 0 } || Key(fa, x.Segs[s]) != Key(fb, y.Segs[s])) throw new Exception($"check failed: {x.Name} segment {s}");
        }
    }
}
