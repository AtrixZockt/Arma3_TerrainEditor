using System.Buffers.Binary;
using System.Text;
using DiGii.TerrainStudio.Terrain;

namespace DiGii.TerrainStudio.Formats.Textures;

/// <summary>Writes PAA textures as Bohemia's ImageToPAA does: DXT1 or DXT5 with all smaller levels down to 4 pixels.</summary>
public static class PaaWriter
{
    public static byte[] Encode(byte[] rgba, int size, bool alpha) => Encode(rgba, size, size, alpha);

    /// <param name="rgba">The picture as R, G, B, A; its sides are powers of two.</param>
    /// <param name="alpha">DXT5, with the alpha channel; else DXT1.</param>
    public static byte[] Encode(byte[] rgba, int width, int height, bool alpha) => Encode(rgba, width, height, alpha, relief: false);

    /// <summary>
    /// A relief with the height in its alpha channel (_nopx), as the game's grounds have: R points right, G down, B up. The channels
    /// are kept in another order, which the file says: the alpha of DXT5 is finer, so R lies there, turned round, and the height in R.
    /// </summary>
    public static byte[] EncodeRelief(byte[] rgba, int size) => Encode(rgba, size, size, alpha: true, relief: true);

    private static byte[] Encode(byte[] rgba, int width, int height, bool alpha, bool relief)
    {
        foreach (int side in new[] { width, height })
            if (side < 4 || (side & side - 1) != 0) throw new ArgumentException($"A texture is a power of two wide and high, not {side} pixels.");
        long r = 0, g = 0, b = 0, a = 0;
        bool seeThrough = false;
        for (int i = 0; i < rgba.Length; i += 4)
        {
            r += rgba[i]; g += rgba[i + 1]; b += rgba[i + 2]; a += rgba[i + 3];
            seeThrough |= rgba[i + 3] != 255;
        }
        long n = rgba.Length / 4;

        var made = new MemoryStream();
        made.Write([(byte)(alpha ? 5 : 1), 0xFF]);
        Tag("GGATCGVA", [(byte)(b / n), (byte)(g / n), (byte)(r / n), alpha ? (byte)(a / n) : (byte)255]);
        Tag("GGATCXAM", [255, 255, 255, 255]);
        if (alpha && seeThrough || relief) Tag("GGATGALF", [1, 0, 0, 0]);
        if (relief)
        {
            Tag("GGATZIWS", [5, 0, 2, 3]);
            var stored = new byte[rgba.Length];
            for (int i = 0; i < rgba.Length; i += 4) (stored[i], stored[i + 1], stored[i + 2], stored[i + 3]) = (rgba[i + 3], rgba[i + 1], rgba[i + 2], (byte)(255 - rgba[i]));
            rgba = stored;
        }
        int table = (int)made.Length + 12;
        Tag("GGATSFFO", new byte[64]);
        made.Write([0, 0]); // no palette

        var offsets = new List<int>();
        for (; width >= 4 && height >= 4; width /= 2, height /= 2)
        {
            offsets.Add((int)made.Length);
            var data = BlockEncoder.Encode(rgba, width, height, alpha ? BlockFormat.Bc3 : BlockFormat.Bc1);
            bool packed = width >= 256;
            if (packed) data = MiniLZO.MiniLZO.Compress(data);
            made.Write([(byte)width, (byte)(width >> 8 | (packed ? 0x80 : 0)), (byte)height, (byte)(height >> 8), (byte)data.Length, (byte)(data.Length >> 8), (byte)(data.Length >> 16)]);
            made.Write(data);
            if (width > 4 && height > 4) rgba = BlockEncoder.Half(rgba, width, height);
        }
        made.Write(new byte[6]);

        var all = made.ToArray();
        for (int i = 0; i < offsets.Count; i++) BinaryPrimitives.WriteInt32LittleEndian(all.AsSpan(table + i * 4), offsets[i]);
        return all;

        void Tag(string name, byte[] data)
        {
            made.Write(Encoding.ASCII.GetBytes(name));
            made.Write(BitConverter.GetBytes(data.Length));
            made.Write(data);
        }
    }
}
