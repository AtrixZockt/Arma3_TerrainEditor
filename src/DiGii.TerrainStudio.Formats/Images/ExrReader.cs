using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace DiGii.TerrainStudio.Formats.Images;

/// <summary>
/// Reads OpenEXR pictures, the format many texture sites keep reliefs and heights in: scanline files with half or float channels,
/// uncompressed or packed with RLE, ZIP, PIZ, PXR24 or DWA. Large ones are made smaller while they are read.
/// </summary>
public static class ExrReader
{
    private enum Packing { None, Rle, Zips, Zip, Piz, Pxr24, B44, B44A, Dwaa, Dwab }
    private sealed record Channel(string Name, int Type, bool Linear) { public int Bytes => Type == Half ? 2 : 4; }
    private const int Half = 1, Float = 2;

    /// <summary>The colours of a picture (R, G, B), or its one channel. Row 0 is at the top.</summary>
    /// <param name="most">Its longer side has at most this many pixels; the mean of several is taken.</param>
    public static (int Width, int Height, int Channels, float[] Values) Read(string path, int most = int.MaxValue)
    {
        var file = File.ReadAllBytes(path);
        try { return Read(file, most); }
        catch (AggregateException e) when (e.InnerExceptions[0] is InvalidDataException or NotSupportedException) { throw e.InnerExceptions[0]; }
        catch (Exception e) when (e is AggregateException or IndexOutOfRangeException or ArgumentException or OverflowException) { throw new InvalidDataException(Tr("it is damaged"), e); }
    }

    private static (int, int, int, float[]) Read(byte[] file, int most)
    {
        if (file.Length < 12 || BinaryPrimitives.ReadUInt32LittleEndian(file) != 20000630) throw new InvalidDataException(Tr("it is not an EXR file"));
        uint version = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(4));
        if ((version & 0x1A00) != 0) throw new NotSupportedException(Tr("EXR files made of tiles or of several pictures cannot be read"));

        int at = 8;
        var channels = new List<Channel>();
        var packing = Packing.None;
        int left = 0, top = 0, right = -1, bottom = -1;
        while (file[at] != 0)
        {
            var name = Word(file, ref at);
            Word(file, ref at); // its type
            int size = Int(file, ref at), end = at + size;
            switch (name)
            {
                case "channels":
                    while (file[at] != 0)
                    {
                        var channel = Word(file, ref at);
                        int type = Int(file, ref at);
                        bool linear = file[at] != 0;
                        at += 4;
                        if (Int(file, ref at) != 1 | Int(file, ref at) != 1) throw new NotSupportedException(Tr("EXR files with channels of different sizes cannot be read"));
                        channels.Add(new(channel, type, linear));
                    }
                    break;
                case "compression": packing = (Packing)file[at]; break;
                case "dataWindow": (left, top, right, bottom) = (Int(file, ref at), Int(file, ref at), Int(file, ref at), Int(file, ref at)); break;
            }
            at = end;
        }
        at++;
        int width = right - left + 1, height = bottom - top + 1;
        if (width < 1 || height < 1 || (long)width * height > 1L << 29) throw new InvalidDataException(Tr("it is damaged"));

        int Find(string name) => channels.FindIndex(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && c.Type is Half or Float);
        int[] wanted = Find("R") is >= 0 and var red && Find("G") is >= 0 and var green && Find("B") is >= 0 and var blue ? [red, green, blue]
            : [Find("Y") is >= 0 and var only ? only : Math.Max(0, channels.FindIndex(c => c.Type is Half or Float))];
        if (channels.Count == 0 || channels[wanted[0]].Type is not (Half or Float)) throw new NotSupportedException(Tr("the EXR file has no channel that can be read"));

        int rows = packing switch
        {
            Packing.None or Packing.Rle or Packing.Zips => 1, Packing.Zip or Packing.Pxr24 => 16, Packing.Piz or Packing.Dwaa => 32, Packing.Dwab => 256,
            _ => throw new NotSupportedException(Tr("EXR files packed with B44 cannot be read")),
        };
        int chunks = (height + rows - 1) / rows, table = at;
        int shrink = Math.Max(1, (int)(((long)Math.Max(width, height) + most - 1) / most)), across = (width + shrink - 1) / shrink, down = (height + shrink - 1) / shrink, n = wanted.Length;
        var sums = new double[across * down * n];

        Parallel.For(0, chunks, chunk =>
        {
            int from = checked((int)BinaryPrimitives.ReadInt64LittleEndian(file.AsSpan(table + chunk * 8)));
            int first = Int(file, ref from) - top, size = Int(file, ref from), count = Math.Min(rows, height - first);
            var planes = Unpack(file.AsSpan(from, size), packing, channels, width, count, wanted);
            int y0 = first / shrink, y1 = (first + count - 1) / shrink;
            var part = new double[(y1 - y0 + 1) * across * n];
            for (int y = 0; y < count; y++)
                for (int k = 0; k < n; k++)
                {
                    int to = ((first + y) / shrink - y0) * across * n + k;
                    for (int x = 0; x < width; x++) if (float.IsFinite(planes[k][y * width + x])) part[to + x / shrink * n] += planes[k][y * width + x];
                }
            lock (sums) for (int i = 0; i < part.Length; i++) sums[y0 * across * n + i] += part[i];
        });

        var values = new float[sums.Length];
        for (int y = 0; y < down; y++)
            for (int x = 0; x < across; x++)
            {
                int pixels = (Math.Min(width, (x + 1) * shrink) - x * shrink) * (Math.Min(height, (y + 1) * shrink) - y * shrink);
                for (int k = 0; k < n; k++) values[(y * across + x) * n + k] = (float)(sums[(y * across + x) * n + k] / pixels);
            }
        return (across, down, n, values);
    }

    private static string Word(byte[] file, ref int at)
    {
        int end = Array.IndexOf(file, (byte)0, at);
        var word = Encoding.UTF8.GetString(file, at, end - at);
        at = end + 1;
        return word;
    }

    private static int Int(byte[] file, ref int at) => BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan((at += 4) - 4, 4));

    // ---- One piece of the picture ----

    private static float[][] Unpack(ReadOnlySpan<byte> data, Packing packing, List<Channel> channels, int width, int rows, int[] wanted)
    {
        int line = channels.Sum(c => c.Bytes) * width;
        if (data.Length >= line * rows || packing == Packing.None) return Planes(data); // what does not get smaller is left as it is
        switch (packing)
        {
            case Packing.Rle: return Planes(Undo(RunLengths(data, line * rows)));
            case Packing.Zips or Packing.Zip: return Planes(Undo(Inflate(data, line * rows)));
            case Packing.Pxr24: return Planes(Pxr24(Inflate(data, line * rows), channels, width, rows));
            case Packing.Piz: return Planes(Piz(data, channels, width, rows));
            default: return Dwa(data, channels, width, rows, wanted);
        }

        float[][] Planes(ReadOnlySpan<byte> raw)
        {
            var made = new float[wanted.Length][];
            for (int k = 0; k < wanted.Length; k++)
            {
                var c = channels[wanted[k]];
                int before = channels.Take(wanted[k]).Sum(x => x.Bytes) * width;
                var plane = made[k] = new float[width * rows];
                for (int y = 0; y < rows; y++)
                {
                    var from = raw.Slice(y * line + before, width * c.Bytes);
                    for (int x = 0; x < width; x++) plane[y * width + x] = c.Type == Half ? (float)BinaryPrimitives.ReadHalfLittleEndian(from[(x * 2)..]) : BinaryPrimitives.ReadSingleLittleEndian(from[(x * 4)..]);
                }
            }
            return made;
        }
    }

    private static byte[] Inflate(ReadOnlySpan<byte> data, int size)
    {
        using var zip = new ZLibStream(new MemoryStream(data.ToArray()), CompressionMode.Decompress);
        var made = new byte[size];
        zip.ReadAtLeast(made, size, throwOnEndOfStream: false);
        return made;
    }

    /// <summary>ZIP and RLE keep each byte as the difference to the one before, and the two halves of the numbers apart.</summary>
    private static byte[] Undo(byte[] data)
    {
        for (int i = 1; i < data.Length; i++) data[i] = (byte)(data[i - 1] + data[i] - 128);
        var made = new byte[data.Length];
        int half = (data.Length + 1) / 2;
        for (int i = 0; i < data.Length; i++) made[i] = data[i % 2 == 0 ? i / 2 : half + i / 2];
        return made;
    }

    private static byte[] RunLengths(ReadOnlySpan<byte> data, int size)
    {
        var made = new byte[size];
        for (int i = 0, o = 0; i < data.Length && o < size;)
        {
            int count = (sbyte)data[i++];
            if (count < 0) { data.Slice(i, -count).CopyTo(made.AsSpan(o)); i -= count; o -= count; }
            else { made.AsSpan(o, count + 1).Fill(data[i++]); o += count + 1; }
        }
        return made;
    }

    private static byte[] Pxr24(byte[] data, List<Channel> channels, int width, int rows)
    {
        var made = new byte[channels.Sum(c => c.Bytes) * width * rows];
        int at = 0, to = 0;
        for (int y = 0; y < rows; y++)
            foreach (var c in channels)
            {
                int kept = c.Type == Half ? 2 : c.Type == Float ? 3 : 4; // floats lose their last byte
                uint value = 0;
                for (int x = 0; x < width; x++, to += c.Bytes)
                {
                    uint step = 0;
                    for (int k = 0; k < kept; k++) step = step << 8 | data[at + k * width + x];
                    value += c.Type == Float ? step << 8 : step;
                    if (c.Type == Half) BinaryPrimitives.WriteUInt16LittleEndian(made.AsSpan(to), (ushort)value);
                    else BinaryPrimitives.WriteUInt32LittleEndian(made.AsSpan(to), value);
                }
                at += kept * width;
            }
        return made;
    }

    // ---- PIZ: a wavelet over 16-bit numbers, then Huffman ----

    private static byte[] Piz(ReadOnlySpan<byte> data, List<Channel> channels, int width, int rows)
    {
        int lowest = BinaryPrimitives.ReadUInt16LittleEndian(data), highest = BinaryPrimitives.ReadUInt16LittleEndian(data[2..]), at = 4;
        var there = new byte[8192];
        if (lowest <= highest) { data.Slice(at, highest - lowest + 1).CopyTo(there.AsSpan(lowest)); at += highest - lowest + 1; }
        var values = new ushort[65536];
        int count = 0;
        for (int i = 0; i < 65536; i++) if (i == 0 || (there[i >> 3] & 1 << (i & 7)) != 0) values[count++] = (ushort)i;
        int size = BinaryPrimitives.ReadInt32LittleEndian(data[at..]);
        int words = channels.Sum(c => c.Bytes / 2) * width * rows;
        var all = Huffman(data.Slice(at + 4, size), words);

        int from = 0;
        foreach (var c in channels)
        {
            int parts = c.Bytes / 2;
            for (int k = 0; k < parts; k++) Wavelet(all, from + k, width, parts, rows, width * parts, count - 1);
            from += width * rows * parts;
        }
        for (int i = 0; i < all.Length; i++) all[i] = values[all[i]];

        var made = new byte[words * 2];
        for (int y = 0, to = 0; y < rows; y++)
        {
            int start = 0;
            foreach (var c in channels)
            {
                int one = width * c.Bytes / 2;
                for (int x = 0; x < one; x++, to += 2) BinaryPrimitives.WriteUInt16LittleEndian(made.AsSpan(to), all[start + y * one + x]);
                start += one * rows;
            }
        }
        return made;
    }

    private static void Wavelet(ushort[] d, int start, int nx, int ox, int ny, int oy, int max)
    {
        bool small = max < 1 << 14;
        int n = Math.Min(nx, ny), p = 1;
        while (p <= n) p <<= 1;
        p >>= 1;
        int p2 = p;
        p >>= 1;
        for (; p >= 1; p2 = p, p >>= 1)
        {
            int ox1 = ox * p, ox2 = ox * p2, oy1 = oy * p, oy2 = oy * p2, py = start, endY = start + oy * (ny - p2);
            for (; py <= endY; py += oy2)
            {
                int px = py, endX = py + ox * (nx - p2);
                for (; px <= endX; px += ox2)
                {
                    var (i00, i10) = Pair(d[px], d[px + oy1]);
                    var (i01, i11) = Pair(d[px + ox1], d[px + ox1 + oy1]);
                    (d[px], d[px + ox1]) = Pair(i00, i01);
                    (d[px + oy1], d[px + ox1 + oy1]) = Pair(i10, i11);
                }
                if ((nx & p) != 0) (d[px], d[px + oy1]) = Pair(d[px], d[px + oy1]);
            }
            if ((ny & p) != 0)
                for (int px = py, endX = py + ox * (nx - p2); px <= endX; px += ox2) (d[px], d[px + ox1]) = Pair(d[px], d[px + ox1]);
        }

        (ushort, ushort) Pair(ushort l, ushort h)
        {
            if (small)
            {
                int hi = (short)h, a = (short)l + (hi & 1) + (hi >> 1);
                return ((ushort)a, (ushort)(a - hi));
            }
            int b = l - (h >> 1) & 0xFFFF;
            return ((ushort)(h + b - 0x8000), (ushort)b);
        }
    }

    /// <summary>The Huffman code PIZ and DWA share: codes up to 58 bits, and one that repeats what came before.</summary>
    private static ushort[] Huffman(ReadOnlySpan<byte> data, int count)
    {
        var made = new ushort[count];
        if (count == 0 || data.Length < 20) return made;
        int first = BinaryPrimitives.ReadInt32LittleEndian(data), last = BinaryPrimitives.ReadInt32LittleEndian(data[4..]);
        long left = BinaryPrimitives.ReadUInt32LittleEndian(data[12..]);
        if ((uint)first > 65536 || (uint)last > 65536) throw new InvalidDataException(Tr("it is damaged"));

        // How long the code of each number is; stretches of unused ones are kept as their length.
        var lengths = new byte[65537];
        ulong bits = 0;
        int have = 0, at = 20;
        int Take(ReadOnlySpan<byte> from, int n)
        {
            while (have < n) { bits = bits << 8 | from[at++]; have += 8; }
            have -= n;
            return (int)(bits >> have & (1u << n) - 1);
        }
        for (int i = first; i <= last;)
        {
            int l = Take(data, 6);
            if (l == 63) i += Take(data, 8) + 6;
            else if (l >= 59) i += l - 59 + 2;
            else lengths[i++] = (byte)l;
        }

        // Codes of one length follow each other; the longer ones come before the shorter.
        var starts = new long[60];
        var counts = new int[60];
        foreach (var l in lengths) counts[l]++;
        long code = 0;
        for (int l = 58; l > 0; l--) { starts[l] = code; code = code + counts[l] >> 1; }
        var offsets = new int[60];
        for (int l = 1, sum = 0; l < 60; l++) { offsets[l] = sum; sum += counts[l]; }
        var symbols = new int[65537];
        var next = (int[])offsets.Clone();
        for (int i = 0; i < lengths.Length; i++) if (lengths[i] > 0) symbols[next[lengths[i]]++] = i;

        // Short codes are looked up at once.
        const int Fast = 12;
        var quick = new int[1 << Fast]; // number << 6 | length
        for (int l = 1; l <= Fast; l++)
            for (int k = 0; k < counts[l]; k++)
            {
                long c = starts[l] + k << Fast - l;
                for (int f = 0; f < 1 << Fast - l && c + f < quick.Length; f++) quick[c + f] = symbols[offsets[l] + k] << 6 | l;
            }

        int o = 0;
        (bits, have) = (0, 0);
        while (left > 0 && o < count)
        {
            while (have <= 48 && at < data.Length) { bits = bits << 8 | data[at++]; have += 8; }
            int symbol = -1, used = 0;
            int peek = (int)(have >= Fast ? bits >> have - Fast : bits << Fast - have) & (1 << Fast) - 1;
            if (quick[peek] is not 0 and var q && (q & 63) <= have) (symbol, used) = (q >> 6, q & 63);
            else
                for (int l = Fast + 1; l <= Math.Min(58, have); l++)
                {
                    long c = (long)(bits >> have - l & (1UL << l) - 1);
                    if (counts[l] > 0 && c >= starts[l] && c - starts[l] < counts[l]) { (symbol, used) = (symbols[offsets[l] + (int)(c - starts[l])], l); break; }
                }
            if (symbol < 0) throw new InvalidDataException(Tr("it is damaged"));
            have -= used;
            left -= used;
            if (symbol != last) { made[o++] = (ushort)symbol; continue; }
            while (have < 8) { bits = bits << 8 | (at < data.Length ? data[at++] : (byte)0); have += 8; }
            have -= 8;
            left -= 8;
            int again = (int)(bits >> have & 255);
            if (o == 0 || o + again > count) throw new InvalidDataException(Tr("it is damaged"));
            made.AsSpan(o, again).Fill(made[o - 1]);
            o += again;
        }
        return made;
    }

    // ---- DWA: like a JPEG, blocks of 8 x 8 as cosine waves ----

    private static readonly byte[] ZigZag =
    [
        0, 1, 8, 16, 9, 2, 3, 10, 17, 24, 32, 25, 18, 11, 4, 5, 12, 19, 26, 33, 40, 48, 41, 34, 27, 20, 13, 6, 7, 14, 21, 28,
        35, 42, 49, 56, 57, 50, 43, 36, 29, 22, 15, 23, 30, 37, 44, 51, 58, 59, 52, 45, 38, 31, 39, 46, 53, 60, 61, 54, 47, 55, 62, 63,
    ];
    private static readonly float[] Waves = [.. from k in Enumerable.Range(0, 8) from x in Enumerable.Range(0, 8) select (float)(Math.Cos((2 * x + 1) * k * Math.PI / 16) * (k == 0 ? Math.Sqrt(1 / 8.0) : 0.5))];
    private static readonly Lazy<float[]> Straight = new(() =>
    {
        // Numbers are kept closer to how the eye sees them.
        var made = new float[65536];
        for (int i = 0; i < made.Length; i++)
        {
            double v = (double)BitConverter.UInt16BitsToHalf((ushort)i), a = Math.Abs(v);
            made[i] = !double.IsFinite(v) ? 0 : (float)(Math.Sign(v) * (a <= 1 ? Math.Pow(a, 2.2) : Math.Pow(Math.Exp(2.2), a - 1)));
        }
        return made;
    });

    private static float[][] Dwa(ReadOnlySpan<byte> data, List<Channel> channels, int width, int rows, int[] wanted)
    {
        var sizes = new long[11];
        for (int i = 0; i < 11; i++) sizes[i] = BinaryPrimitives.ReadInt64LittleEndian(data[(i * 8)..]);
        var (version, unknown, waves, means, waveCount, meanCount, deflated) = (sizes[0], (int)sizes[2], (int)sizes[3], (int)sizes[4], (int)sizes[8], (int)sizes[9], sizes[10] == 1);
        int at = 88;

        // Which channels are kept as waves, and which three of them together as brightness and colour.
        var rules = new List<(string End, int Part, int Scheme, bool AnyCase, int Type)>();
        if (version < 2)
        {
            foreach (var type in new[] { Half, Float })
            {
                string[][] parts = [["r", "red"], ["g", "grn", "green"], ["b", "blu", "blue"], ["y", "by", "ry"]];
                for (int p = 0; p < 4; p++) foreach (var end in parts[p]) rules.Add((end, p < 3 ? p : -1, 1, true, type));
            }
        }
        else
        {
            int end = at + BinaryPrimitives.ReadUInt16LittleEndian(data[at..]);
            at += 2;
            while (at < end)
            {
                int zero = data[at..].IndexOf((byte)0);
                var name = Encoding.UTF8.GetString(data.Slice(at, zero));
                at += zero + 1;
                rules.Add((name, (data[at] >> 4) - 1, data[at] >> 2 & 3, (data[at] & 1) != 0, data[at + 1]));
                at += 2;
            }
        }
        var kinds = channels.Select(c =>
        {
            var end = c.Name[(c.Name.LastIndexOf('.') + 1)..];
            var rule = rules.FirstOrDefault(r => r.Type == c.Type && r.End.Equals(end, r.AnyCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal));
            return rule.End is null ? (Part: -1, Scheme: 0) : (rule.Part, rule.Scheme);
        }).ToArray();
        if (wanted.Any(w => kinds[w].Scheme != 1)) throw new NotSupportedException(Tr("the EXR file is packed in a way that cannot be read"));

        at += unknown;
        var packed = data.Slice(at, waves);
        ushort[] ac = deflated ? Words(Inflate(packed, waveCount * 2)) : Huffman(packed, waveCount);
        ushort[] dc = meanCount == 0 ? [] : Words(Undo(Inflate(data.Slice(at + waves, means), meanCount * 2)));
        static ushort[] Words(byte[] from) => System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ushort>(from).ToArray();

        // The groups of three come first, then the single ones, each with its means one channel after the other.
        var groups = new List<int[]>();
        var taken = new HashSet<int>();
        foreach (var set in Enumerable.Range(0, channels.Count).Where(i => kinds[i] is { Part: >= 0, Scheme: 1 }).GroupBy(i => channels[i].Name[..(channels[i].Name.LastIndexOf('.') + 1)]))
        {
            int[] three = [.. Enumerable.Range(0, 3).Select(p => set.Where(i => kinds[i].Part == p).DefaultIfEmpty(-1).First())];
            if (three.Contains(-1) || three.Select(i => channels[i].Type).Distinct().Count() > 1) continue;
            groups.Add(three);
            taken.UnionWith(three);
        }
        groups.AddRange(Enumerable.Range(0, channels.Count).Where(i => !taken.Contains(i) && kinds[i].Scheme == 1).Select(i => new[] { i }));

        int across = (width + 7) / 8, down = (rows + 7) / 8, wave = 0, mean = 0;
        var planes = new float[channels.Count][];
        var straight = Straight.Value;
        Span<float> block = stackalloc float[64], half = stackalloc float[64];
        foreach (var group in groups)
        {
            int n = group.Length;
            foreach (int c in group) planes[c] = new float[width * rows];
            var parts = new float[n][];
            for (int k = 0; k < n; k++) parts[k] = new float[64];
            for (int by = 0; by < down; by++)
                for (int bx = 0; bx < across; bx++)
                {
                    for (int k = 0; k < n; k++)
                    {
                        block.Clear();
                        block[0] = (float)BitConverter.UInt16BitsToHalf(dc[mean + k * across * down + by * across + bx]);
                        for (int i = 1; i < 64;)
                        {
                            ushort v = ac[wave++];
                            if (v == 0xFF00) break;
                            if (v >> 8 == 0xFF) i += v & 255;
                            else block[ZigZag[i++]] = (float)BitConverter.UInt16BitsToHalf(v);
                        }
                        // Lines first, then columns.
                        for (int y = 0; y < 8; y++)
                            for (int x = 0; x < 8; x++)
                            {
                                float sum = 0;
                                for (int u = 0; u < 8; u++) sum += block[y * 8 + u] * Waves[u * 8 + x];
                                half[y * 8 + x] = sum;
                            }
                        for (int y = 0; y < 8; y++)
                            for (int x = 0; x < 8; x++)
                            {
                                float sum = 0;
                                for (int u = 0; u < 8; u++) sum += half[u * 8 + x] * Waves[u * 8 + y];
                                parts[k][y * 8 + x] = sum;
                            }
                    }
                    if (n == 3)
                        for (int i = 0; i < 64; i++)
                        {
                            float y = parts[0][i], cb = parts[1][i], cr = parts[2][i];
                            (parts[0][i], parts[1][i], parts[2][i]) = (y + 1.5747f * cr, y - 0.1873f * cb - 0.4682f * cr, y + 1.8556f * cb);
                        }
                    for (int k = 0; k < n; k++)
                    {
                        var plane = planes[group[k]];
                        bool linear = channels[group[k]].Linear;
                        for (int y = 0; y < 8 && by * 8 + y < rows; y++)
                            for (int x = 0; x < 8 && bx * 8 + x < width; x++)
                            {
                                var v = (System.Half)parts[k][y * 8 + x];
                                plane[(by * 8 + y) * width + bx * 8 + x] = linear ? (float)v : straight[BitConverter.HalfToUInt16Bits(v)];
                            }
                    }
                }
            mean += n * across * down;
        }
        return [.. wanted.Select(w => planes[w])];
    }
}
