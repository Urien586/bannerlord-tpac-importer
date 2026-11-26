using System.Buffers.Binary;
using System.Numerics;

// Segment field u1 in vanilla packages = XXH64 (seed 0) of the *uncompressed* segment data (found 2026-11-16 on horse_skeleton,
// verified on whole packages with `hash-verify`). TpacToolMax writes 0 there; `FixHashes` patches it in place after Save.
static class XxHash
{
    const ulong P1 = 11400714785074694791, P2 = 14029467366897019727, P3 = 1609587929392839161, P4 = 9650029242287828579, P5 = 2870177450012600261;
    static ulong Round(ulong acc, ulong x) => BitOperations.RotateLeft(acc + x * P2, 31) * P1;
    static ulong Merge(ulong h, ulong v) => (h ^ Round(0, v)) * P1 + P4;

    public static ulong H64(ReadOnlySpan<byte> b, ulong seed = 0)
    {
        int n = b.Length, i = 0; ulong h;
        if (n >= 32)
        {
            ulong v1 = seed + P1 + P2, v2 = seed + P2, v3 = seed, v4 = seed - P1;
            for (; i + 32 <= n; i += 32)
            {
                v1 = Round(v1, BinaryPrimitives.ReadUInt64LittleEndian(b[i..])); v2 = Round(v2, BinaryPrimitives.ReadUInt64LittleEndian(b[(i + 8)..]));
                v3 = Round(v3, BinaryPrimitives.ReadUInt64LittleEndian(b[(i + 16)..])); v4 = Round(v4, BinaryPrimitives.ReadUInt64LittleEndian(b[(i + 24)..]));
            }
            h = BitOperations.RotateLeft(v1, 1) + BitOperations.RotateLeft(v2, 7) + BitOperations.RotateLeft(v3, 12) + BitOperations.RotateLeft(v4, 18);
            h = Merge(h, v1); h = Merge(h, v2); h = Merge(h, v3); h = Merge(h, v4);
        }
        else h = seed + P5;
        h += (ulong)n;
        for (; i + 8 <= n; i += 8) h = BitOperations.RotateLeft(h ^ Round(0, BinaryPrimitives.ReadUInt64LittleEndian(b[i..])), 27) * P1 + P4;
        if (i + 4 <= n) { h = BitOperations.RotateLeft(h ^ (BinaryPrimitives.ReadUInt32LittleEndian(b[i..]) * P1), 23) * P2 + P3; i += 4; }
        for (; i < n; i++) h = BitOperations.RotateLeft(h ^ (b[i] * P5), 11) * P1;
        h ^= h >> 33; h *= P2; h ^= h >> 29; h *= P3; h ^= h >> 32;
        return h;
    }

    // hash-verify <tpac>: recomputes u1 for every segment and counts matches (proof the hash is right)
    public static int Verify(string path)
    {
        int ok = 0, bad = 0, zero = 0;
        foreach (var it in Raw.Read(path).items) foreach (var s in it.Segs)
        {
            if (s.U1 == 0) { zero++; continue; }
            if (H64(Raw.SegData(path, s)) == s.U1) ok++; else { bad++; if (bad <= 5) Console.WriteLine($"  DIFF {it.Name} {s.Type}"); }
        }
        Console.WriteLine($"segment XXH64 match: {ok}, mismatch: {bad}, zero: {zero}");
        return bad == 0 ? 0 : 1;
    }

    // Segment u2 = data version the native reader is called with. The Lib writes 0 but serialises the current layout, so the
    // engine misreads it (2026-11-16 boot crash: SkeletonUserData read as v0 -> constraint string length = 1.0f -> memcpy AV).
    // Current versions from the native type table (TaleWorlds.Native.dll): every other segment type we write is 0.
    internal static readonly Dictionary<Guid, uint> SegVersion = new()
    {
        [new Guid("9b6ac06d-a546-40af-a555-40d301ab4b2f")] = 3, // "User data" (SkeletonUserData), RVA 0xae98c0
        [new Guid("bb1df897-584f-4770-abf2-663fe449f247")] = 1, // "Mesh vertex stream", RVA 0xae5d38
    };

    // Patches u1 (hash) and u2 (data version) of every segment of a package written by the Lib (in place).
    public static void FixHashes(string path)
    {
        var (_, items) = Raw.Read(path);
        var patches = new List<(long pos, ulong v)>(); var vers = new List<(long pos, uint v)>();
        using (var br = new BinaryReader(File.OpenRead(path)))
        {
            // walk the table again to know where each segment record sits
            br.BaseStream.Position = 24; uint n = br.ReadUInt32(); br.BaseStream.Position = 36;
            for (int k = 0; k < n; k++)
            {
                br.BaseStream.Position += 36; int nl = br.ReadInt32(); br.BaseStream.Position += nl;
                long ml = (long)br.ReadUInt64(); br.BaseStream.Position += ml + 8;
                int sc = br.ReadInt32();
                for (int s = 0; s < sc; s++)
                {
                    long rec = br.BaseStream.Position; var sg = items[k].Segs[s];
                    patches.Add((rec + 56, XxHash.H64(Raw.SegData(path, sg))));
                    if (SegVersion.TryGetValue(sg.Type, out var ver) && sg.U2 != ver) vers.Add((rec + 64, ver));
                    br.BaseStream.Position += 69;
                }
                int dc = br.ReadInt32(); br.BaseStream.Position += dc * 48L;
            }
        }
        using var fs = File.OpenWrite(path); var bw = new BinaryWriter(fs);
        foreach (var (pos, v) in patches) { fs.Position = pos; bw.Write(v); }
        foreach (var (pos, v) in vers) { fs.Position = pos; bw.Write(v); }
        Console.WriteLine($"  segment hashes written: {patches.Count}, data versions fixed: {vers.Count}");
    }
}
