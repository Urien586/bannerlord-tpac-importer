using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

// Image file -> RGBA8, resized to a power of two (block-compressed textures need multiples of 4; vanilla is all POT).
static class Img
{
    public static (int w, int h, byte[] rgba) Load(Fbx.Tex t, int maxSize)
    {
        var bytes = t.Embedded ?? File.ReadAllBytes(t.Path);
        string name = (t.Path ?? t.EmbeddedName ?? "").ToLowerInvariant();
        Bitmap bmp = name.EndsWith(".tga") ? Tga(bytes) : new Bitmap(new MemoryStream(bytes));
        try
        {
            int w = Pot(bmp.Width, maxSize), h = Pot(bmp.Height, maxSize);
            if (w != bmp.Width || h != bmp.Height)
            {
                var r = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(r)) { g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality; g.DrawImage(bmp, 0, 0, w, h); }
                bmp.Dispose(); bmp = r;
            }
            var d = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var px = new byte[w * h * 4];
            for (int y = 0; y < h; y++) Marshal.Copy(d.Scan0 + y * d.Stride, px, y * w * 4, w * 4);
            bmp.UnlockBits(d);
            for (int i = 0; i < px.Length; i += 4) (px[i], px[i + 2]) = (px[i + 2], px[i]);   // BGRA -> RGBA
            return (w, h, px);
        }
        finally { bmp.Dispose(); }
    }

    // nearest power of two, capped
    static int Pot(int v, int max) { int p = 4; while (p * 2 <= max && Math.Abs(p * 2 - v) <= Math.Abs(p - v)) p *= 2; return p; }

    public static byte[] Flat(int w, int h, byte r, byte g, byte b, byte a = 255)
    {
        var px = new byte[w * h * 4];
        for (int i = 0; i < px.Length; i += 4) { px[i] = r; px[i + 1] = g; px[i + 2] = b; px[i + 3] = a; }
        return px;
    }

    // Uncompressed or RLE truecolour TGA (types 2 and 10, 24/32 bit): what texture tools export.
    static Bitmap Tga(byte[] b)
    {
        int idLen = b[0], type = b[2], w = BitConverter.ToUInt16(b, 12), h = BitConverter.ToUInt16(b, 14), bpp = b[16] / 8; bool top = (b[17] & 0x20) != 0;
        if ((type != 2 && type != 10) || (bpp != 3 && bpp != 4)) throw new Exception("TGA: only 24/32-bit truecolour is supported");
        var px = new byte[w * h * 4]; int o = 18 + idLen + BitConverter.ToUInt16(b, 5) * ((b[7] + 7) / 8), i = 0;
        void Put(int at) { px[i * 4] = b[at]; px[i * 4 + 1] = b[at + 1]; px[i * 4 + 2] = b[at + 2]; px[i * 4 + 3] = bpp == 4 ? b[at + 3] : (byte)255; i++; }
        while (i < w * h)
            if (type == 2) { Put(o); o += bpp; }
            else { int c = b[o++]; int n = (c & 0x7f) + 1; if ((c & 0x80) != 0) { for (int k = 0; k < n; k++) Put(o); o += bpp; } else for (int k = 0; k < n; k++) { Put(o); o += bpp; } }
        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        var d = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        for (int y = 0; y < h; y++) Marshal.Copy(px, (top ? y : h - 1 - y) * w * 4, d.Scan0 + y * d.Stride, w * 4);   // TGA px is BGRA already
        bmp.UnlockBits(d);
        return bmp;
    }
}
