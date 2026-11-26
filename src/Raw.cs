using System.Security.Cryptography;
using System.Text;

// Independent raw tpac reader (format notes in README). Used to byte-compare
// what TpacToolMax writes against what TaleWorlds wrote, without trusting the Lib's own reader.
static class Raw
{
    public static bool names_log = false;
    public record Seg(ulong Off, ulong Size, ulong Stored, Guid Owner, Guid Type, ulong U1, uint U2, byte Fmt);
    public record Item(Guid Type, Guid Guid, uint Ver, string Name, byte[] Meta, long Check, List<Seg> Segs, int Deps) { public byte[] DepBytes; }

    public static (Guid pkg, List<Item> items) Read(string path)
    {
        using var br = new BinaryReader(File.OpenRead(path));
        if (br.ReadUInt32() != 0x43415054) throw new Exception("not TPAC");
        uint ver = br.ReadUInt32(); var pg = new Guid(br.ReadBytes(16)); uint n = br.ReadUInt32(); br.ReadUInt32(); br.ReadUInt32();
        var items = new List<Item>();
        for (int i = 0; i < n; i++)
        {
            var tg = new Guid(br.ReadBytes(16)); var g = new Guid(br.ReadBytes(16)); uint v = br.ReadUInt32();
            string name = Encoding.UTF8.GetString(br.ReadBytes(br.ReadInt32()));
            var meta = br.ReadBytes((int)br.ReadUInt64()); long chk = br.ReadInt64();
            int sc = br.ReadInt32(); var segs = new List<Seg>();
            for (int s = 0; s < sc; s++) segs.Add(new Seg(br.ReadUInt64(), br.ReadUInt64(), br.ReadUInt64(), new Guid(br.ReadBytes(16)), new Guid(br.ReadBytes(16)), br.ReadUInt64(), br.ReadUInt32(), br.ReadByte()));
            int dc = br.ReadInt32(); var db = br.ReadBytes(dc * 48);
            items.Add(new Item(tg, g, v, name, meta, chk, segs, dc) { DepBytes = db });
        }
        return (pg, items);
    }

    // item table only, without metadata-heavy work (same as Read; kept separate for intent)
    public static List<Item> ReadTable(string path) => Read(path).items;

    public static byte[] SegData(string path, Seg s)
    {
        using var fs = File.OpenRead(path); fs.Position = (long)s.Off;
        var buf = new byte[s.Stored]; fs.ReadExactly(buf);
        return s.Fmt == 1 ? LZ4.LZ4Codec.Decode(buf, 0, buf.Length, (int)s.Size) : buf;
    }

    // extract <src.tpac> <out.tpac> <name> [name...]: raw copy of the named items (all items with that name) into a small package
    public static int Extract(string src, string dst, string[] names) => ExtractWhere(src, dst, i => names.Contains(i.Name));

    public static int ExtractWhere(string src, string dst, Func<Item, bool> keep)
    {
        var (pg, items) = Read(src);
        var pick = items.Where(keep).ToList();
        if (pick.Count == 0) throw new Exception($"nothing to extract from {Path.GetFileName(src)}");
        var datas = pick.Select(i => i.Segs.Select(sg => { using var fs = File.OpenRead(src); fs.Position = (long)sg.Off; var b = new byte[sg.Stored]; fs.ReadExactly(b); return b; }).ToList()).ToList();
        var table = new MemoryStream(); var tw = new BinaryWriter(table);
        // first pass to know table size: offsets are fixed width so size does not depend on values
        void WriteTable(long dataStart)
        {
            table.SetLength(0); long off = dataStart;
            for (int k = 0; k < pick.Count; k++)
            {
                var it = pick[k]; tw.Write(it.Type.ToByteArray()); tw.Write(it.Guid.ToByteArray()); tw.Write(it.Ver);
                var nb = Encoding.UTF8.GetBytes(it.Name); tw.Write(nb.Length); tw.Write(nb);
                tw.Write((ulong)it.Meta.Length); tw.Write(it.Meta); tw.Write(it.Check); tw.Write(it.Segs.Count);
                for (int s = 0; s < it.Segs.Count; s++)
                {
                    var sg = it.Segs[s]; tw.Write((ulong)off); tw.Write(sg.Size); tw.Write(sg.Stored); tw.Write(sg.Owner.ToByteArray()); tw.Write(sg.Type.ToByteArray()); tw.Write(sg.U1); tw.Write(sg.U2); tw.Write(sg.Fmt);
                    off += (long)sg.Stored;
                }
                tw.Write(it.Deps); tw.Write(it.DepBytes);
            }
            tw.Flush();
        }
        WriteTable(0); long tableLen = table.Length; WriteTable(36 + tableLen);
        using var o = new BinaryWriter(File.Create(dst));
        o.Write(0x43415054u); o.Write(2u); o.Write(Guid.NewGuid().ToByteArray()); o.Write(pick.Count); o.Write((uint)tableLen); o.Write(0u);
        o.Write(table.ToArray());
        foreach (var d in datas) foreach (var b in d) o.Write(b);
        if (names_log) Console.WriteLine($"extracted {pick.Count} items -> {dst} ({o.BaseStream.Length} bytes)");
        return 0;
    }

    static string H(byte[] b) => Convert.ToHexString(SHA256.HashData(b))[..12];

    // rawinfo <tpac> [nameFilter]
    public static int Info(string path, string filter)
    {
        var (pg, items) = Read(path);
        Console.WriteLine($"package {pg} items={items.Count}");
        foreach (var it in items.Where(i => filter == null || i.Name.Contains(filter, StringComparison.OrdinalIgnoreCase)))
        {
            Console.WriteLine($"{it.Type} {it.Name} ver={it.Ver} meta={it.Meta.Length}B sha={H(it.Meta)} check={it.Check:X} deps={it.Deps}");
            foreach (var s in it.Segs) { var d = SegData(path, s); Console.WriteLine($"   seg type={s.Type} size={s.Size} stored={s.Stored} fmt={s.Fmt} u1={s.U1:X} u2={s.U2} sha={H(d)}"); }
        }
        return 0;
    }

    // rawcmp <tpacA> <nameA> <tpacB> <nameB>: compares metadata and decompressed segments of one item in two packages
    public static int Cmp(string pa, string na, string pb, string nb)
    {
        var a = Read(pa).items.First(i => i.Name == na); var b = Read(pb).items.First(i => i.Name == nb);
        bool ok = true;
        void Rep(string what, byte[] x, byte[] y)
        {
            int diff = -1; for (int i = 0; i < Math.Min(x.Length, y.Length); i++) if (x[i] != y[i]) { diff = i; break; }
            bool same = x.Length == y.Length && diff < 0; ok &= same;
            Console.WriteLine($"  {what}: A={x.Length}B B={y.Length}B {(same ? "IDENTICAL" : $"DIFFER first@{diff}")}");
        }
        Console.WriteLine($"type A={a.Type} B={b.Type} ver A={a.Ver} B={b.Ver} segs A={a.Segs.Count} B={b.Segs.Count}");
        Rep("metadata", a.Meta, b.Meta);
        for (int s = 0; s < Math.Min(a.Segs.Count, b.Segs.Count); s++) Rep($"seg{s} {a.Segs[s].Type}", SegData(pa, a.Segs[s]), SegData(pb, b.Segs[s]));
        Console.WriteLine(ok ? "RAWCMP OK" : "RAWCMP DIFF");
        return ok ? 0 : 1;
    }
}
