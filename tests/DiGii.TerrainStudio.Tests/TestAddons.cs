using System.Numerics;
using System.Text;

namespace DiGii.TerrainStudio.Tests;

/// <summary>Writes small addon files and binarized configs, as the game's tools make them.</summary>
internal static class TestAddons
{
    /// <summary>A binarized config: classes with a base, texts, and classes inside.</summary>
    internal sealed record Node(string Name, string Base, (string Key, object Value)[] Values, params Node[] Inside);

    internal static byte[] Binarize(Node root)
    {
        var s = new MemoryStream();
        var w = new BinaryWriter(s);
        void Text(string t) { w.Write(Encoding.UTF8.GetBytes(t)); w.Write((byte)0); }
        void Body(Node n)
        {
            Text(n.Base);
            w.Write((byte)(n.Values.Length + n.Inside.Length));
            foreach (var (key, value) in n.Values)
                switch (value)
                {
                    case string t: w.Write((byte)1); w.Write((byte)0); Text(key); Text(t); break;
                    case float f: w.Write((byte)1); w.Write((byte)1); Text(key); w.Write(f); break;
                    case int i: w.Write((byte)1); w.Write((byte)2); Text(key); w.Write(i); break;
                    case int[] a: w.Write((byte)2); Text(key); w.Write((byte)a.Length); foreach (int i in a) { w.Write((byte)2); w.Write(i); } break;
                }
            var at = new List<long>();
            foreach (var c in n.Inside) { w.Write((byte)0); Text(c.Name); at.Add(s.Position); w.Write(0); }
            for (int i = 0; i < n.Inside.Length; i++)
            {
                long here = s.Position;
                s.Position = at[i]; w.Write((int)here); s.Position = here;
                Body(n.Inside[i]);
            }
        }
        w.Write("\0raP"u8); w.Write(0); w.Write(8); w.Write(0);
        Body(root);
        return s.ToArray();
    }

    internal static void Pbo(string path, params (string Name, byte[] Data)[] files) => Pbo(path, @"z\test", files);

    /// <summary>An addon file whose files appear in the game under a prefix.</summary>
    internal static void Pbo(string path, string prefix, (string Name, byte[] Data)[] files)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var w = new BinaryWriter(File.Create(path));
        void Entry(string name, uint kind, int size) { w.Write(Encoding.UTF8.GetBytes(name)); w.Write((byte)0); w.Write(kind); w.Write(0); w.Write(0L); w.Write(size); }
        Entry("", 0x56657273, 0); w.Write(Encoding.UTF8.GetBytes($"prefix\0{prefix}\0\0"));
        foreach (var (name, data) in files) Entry(name, 0, data.Length);
        Entry("", 0, 0);
        foreach (var (_, data) in files) w.Write(data);
        w.Write(new byte[21]); // its checksum
    }

    internal static Node Class(string name, string parent = "", string? model = null) => new(name, parent, model is null ? [] : [("model", model)]);
    internal static byte[] Config(string addon, params Node[] vehicles) =>
        Binarize(new("", "", [], new Node("CfgPatches", "", [], new Node(addon, "", [("requiredVersion", 0.1f), ("units", 3)])), new Node("CfgWeapons", "", [], Class("Rifle", "", @"\x\rifle.p3d")), new Node("CfgVehicles", "", [], vehicles)));

    /// <summary>An encrypted addon: its folder can be read, the rest is noise.</summary>
    internal static void Ebo(string path, string prefix)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var w = new BinaryWriter(File.Create(path));
        w.Write((byte)0); w.Write(0x56657273); w.Write(new byte[16]);
        w.Write(Encoding.UTF8.GetBytes($"prefix\0{prefix}\0version\01\0\0"));
        w.Write(Enumerable.Range(0, 300).Select(i => (byte)(i * 73 + 5)).ToArray());
    }

    /// <summary>A box as an editable model, standing on its zero point, with a texture and a material; more can be named after it.</summary>
    internal static byte[] Box(float width, float height, float length, string texture = "", string material = "", params string[] more) => Box(width, height, length, texture, material, more, []);

    /// <summary>The same with other models as parts of it, each marked with a triangle.</summary>
    internal static byte[] Box(float width, float height, float length, string texture, string material, string[] more, (string Name, Vector3 At, Vector3 Up, Vector3 Forward)[] parts)
    {
        var s = new MemoryStream();
        var w = new BinaryWriter(s);
        w.Write("MLOD"u8); w.Write(257); w.Write(1);
        w.Write("P3DM"u8); w.Write(28); w.Write(0x100); w.Write(8 + 3 * parts.Length); w.Write(6); w.Write(6 + parts.Length); w.Write(0);
        for (int i = 0; i < 8; i++) { w.Write((i & 1) == 0 ? -width / 2 : width / 2); w.Write((i & 2) == 0 ? 0 : height); w.Write((i & 4) == 0 ? -length / 2 : length / 2); w.Write(0); }
        foreach (var p in parts)
            foreach (var q in new[] { p.At + p.Up * 2, p.At, p.At + p.Forward }) { w.Write(q.X); w.Write(q.Y); w.Write(q.Z); w.Write(0); }
        foreach (var (x, y, z) in new[] { (-1f, 0f, 0f), (1f, 0f, 0f), (0f, -1f, 0f), (0f, 1f, 0f), (0f, 0f, -1f), (0f, 0f, 1f) }) { w.Write(x); w.Write(y); w.Write(z); }
        int side = 0;
        foreach (var face in new[] { new[] { 0, 4, 6, 2 }, [1, 3, 7, 5], [0, 1, 5, 4], [2, 6, 7, 3], [0, 2, 3, 1], [4, 5, 7, 6] })
        {
            w.Write(4);
            for (int k = 0; k < 4; k++) { w.Write(face[k]); w.Write(side); w.Write(k is 1 or 2 ? 1f : 0f); w.Write(k is 2 or 3 ? 1f : 0f); }
            w.Write(0); w.Write(Text(texture, "")); w.Write(Text(material, ""));
            side++;
        }
        for (int i = 0; i < parts.Length; i++)
        {
            w.Write(3);
            for (int k = 0; k < 4; k++) { w.Write(k < 3 ? 8 + 3 * i + k : 0); w.Write(0); w.Write(0f); w.Write(0f); }
            w.Write(0); w.Write((byte)0); w.Write((byte)0);
        }
        w.Write("TAGG"u8);
        for (int i = 0; i < parts.Length; i++)
        {
            int points = 8 + 3 * parts.Length, faces = 6 + parts.Length;
            w.Write(true); w.Write(Text("proxy:" + parts[i].Name, "")); w.Write(points + faces);
            for (int k = 0; k < points; k++) w.Write((byte)(k >= 8 + 3 * i && k < 11 + 3 * i ? 1 : 0));
            for (int k = 0; k < faces; k++) w.Write((byte)(k == 6 + i ? 1 : 0));
        }
        w.Write(true); w.Write("#EndOfFile#\0"u8); w.Write(0);
        w.Write(0f);
        w.Write(Text(["", .. more, ""]));
        return s.ToArray();
    }

    internal static byte[] Text(params string[] parts) => Encoding.Latin1.GetBytes(string.Join('\0', parts));
}
