using TpacToolMax.Lib;

// Metadata bytes for the items we write. The library is right except one field (round trip on vanilla packages).
static class Meta
{
    // Each mesh record in Metamesh metadata carries a u32 version just before the mesh GUID: vanilla 2, library 1.
    // Same layout (lengths match, every other byte identical), so only the number is patched.
    public static byte[] Write(AssetItem it)
    {
        var b = it.WriteMetadata();
        if (it is Metamesh m)
            foreach (var mesh in m.Meshes)
            {
                int i = b.AsSpan().IndexOf(mesh.Guid.ToByteArray());
                if (i < 4 || BitConverter.ToUInt32(b, i - 4) != 1) throw new Exception($"mesh version field not found for {mesh.Name}");
                BitConverter.TryWriteBytes(b.AsSpan(i - 4), 2u);
            }
        return b;
    }
}
