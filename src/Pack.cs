using System.Text;

// Our own .tpac v2 container writer (layout notes in README). Segment offsets count from the
// start of the file; u1 = XXH64 of the uncompressed data; u2 = data version (see XxHash.SegVersion).
static class Pack
{
    public record SegSource(Raw.Seg Seg, byte[] Bytes)
    {
        // original stored bytes, copied as they are
        public static SegSource Stored(string path, Raw.Seg s) { using var fs = File.OpenRead(path); fs.Position = (long)s.Off; var b = new byte[s.Stored]; fs.ReadExactly(b); return new(s, b); }
    }
    public record Item(Raw.Item Head, List<SegSource> Segs);

    // Items built with the writer library -> container records: metadata via Meta.Write, every data segment serialised,
    // LZ4HC-compressed (fmt 1, like vanilla), u1 = XXH64 of the plain data, u2 = data version. Item 'check' stays 0
    // (unknown hash; 0 loads fine in game).
    public static List<Item> FromItems(IEnumerable<TpacToolMax.Lib.AssetItem> assets)
    {
        var list = new List<Item>();
        foreach (var a in assets)
        {
            var segs = new List<SegSource>();
            foreach (var l in a.TypelessDataSegments)
            {
                var data = (TpacToolMax.Lib.ExternalData)l.GetType().GetProperty("Data").GetValue(l);
                var ms = new MemoryStream(); data.WriteData(new BinaryWriter(ms), l.UserData);
                var plain = ms.ToArray(); var packed = Lz4(plain);
                var seg = new Raw.Seg(0, (ulong)plain.Length, (ulong)packed.Length, l.OwnerGuid, l.TypeGuid, XxHash.H64(plain), XxHash.SegVersion.GetValueOrDefault(l.TypeGuid), 1);
                segs.Add(new SegSource(seg, packed));
            }
            var head = new Raw.Item(a.Type, a.Guid, a.Version, a.Name, Meta.Write(a), 0, segs.Select(s => s.Seg).ToList(), 0) { DepBytes = Array.Empty<byte>() };
            list.Add(new Item(head, segs));
        }
        return list;
    }

    public static byte[] Lz4(byte[] data) => LZ4.LZ4Codec.EncodeHC(data, 0, data.Length);

    // share: identical segment data is written once and every segment using it points at the same offset
    // (lossless, the game loads it; see Compress)
    public static void Write(string path, Guid pkgGuid, List<Item> items, bool share = false)
    {
        var table = new MemoryStream(); var tw = new BinaryWriter(table);
        var blobOff = new Dictionary<string, long>(); var unique = new List<byte[]>();
        void Table(long dataStart)
        {
            table.SetLength(0); blobOff.Clear(); unique.Clear(); long off = dataStart;
            foreach (var (it, segs) in items)
            {
                tw.Write(it.Type.ToByteArray()); tw.Write(it.Guid.ToByteArray()); tw.Write(it.Ver);
                var nb = Encoding.UTF8.GetBytes(it.Name); tw.Write(nb.Length); tw.Write(nb);
                tw.Write((ulong)it.Meta.Length); tw.Write(it.Meta); tw.Write(it.Check); tw.Write(segs.Count);
                foreach (var (s, bytes) in segs)
                {
                    string key = share ? $"{s.Fmt}:{s.Size}:{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes))}" : (unique.Count).ToString();
                    if (!blobOff.TryGetValue(key, out long at)) { blobOff[key] = at = off; off += bytes.Length; unique.Add(bytes); }
                    tw.Write((ulong)at); tw.Write(s.Size); tw.Write((ulong)bytes.Length); tw.Write(s.Owner.ToByteArray()); tw.Write(s.Type.ToByteArray());
                    tw.Write(s.U1); tw.Write(s.U2); tw.Write(s.Fmt);
                }
                tw.Write(it.Deps); tw.Write(it.DepBytes);
            }
            tw.Flush();
        }
        Table(0); long len = table.Length; Table(36 + len);   // record sizes do not depend on offset values
        using var o = new BinaryWriter(File.Create(path));
        o.Write(0x43415054u); o.Write(2u); o.Write(pkgGuid.ToByteArray()); o.Write(items.Count); o.Write((uint)len); o.Write(0u);
        o.Write(table.ToArray());
        foreach (var b in unique) o.Write(b);
    }
}
