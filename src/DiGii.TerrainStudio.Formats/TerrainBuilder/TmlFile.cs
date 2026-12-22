using System.Globalization;
using System.Numerics;
using System.Security;
using System.Text;
using System.Xml.Linq;
using DiGii.TerrainStudio.Objects;

namespace DiGii.TerrainStudio.Formats.TerrainBuilder;

/// <summary>
/// Terrain Builder template libraries (.tml, XML). <see cref="Save"/> writes the file the way Terrain
/// Builder does (CRLF, four-space indent, six decimals), so a library read and saved unchanged stays
/// byte for byte the same and Terrain Builder can still open it.
/// </summary>
public static class TmlFile
{
    public static TemplateLibrary Load(string path)
    {
        XDocument doc;
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            doc = XDocument.Load(fs);
        var lib = Parse(doc);
        lib.Path = Path.GetFullPath(path);
        return lib;
    }

    public static TemplateLibrary Parse(XDocument doc)
    {
        var lib = doc.Root ?? throw new FormatException("Empty template library.");
        var result = new TemplateLibrary
        {
            Name = (string?)lib.Attribute("name") ?? "",
            Shape = (string?)lib.Attribute("shape") ?? "rectangle",
            DefaultFill = AttrInt(lib, "default_fill", -16777216),
            DefaultOutline = AttrInt(lib, "default_outline", -65536),
            Tex = AttrInt(lib, "tex", 0),
        };
        foreach (var t in lib.Elements("Template"))
        {
            string name = (string?)t.Element("Name") ?? "";
            result.Templates.Add(new ObjectTemplate
            {
                Name = name,
                File = (string?)t.Element("File") ?? "",
                Date = (string?)t.Element("Date") ?? "",
                Archive = (string?)t.Element("Archive") ?? "",
                Fill = I(t, "Fill", -16777216),
                Outline = I(t, "Outline", -65536),
                Scale = F(t, "Scale", 1),
                Hash = t.Element("Hash") is null ? TemplateHash.Of(name) : I(t, "Hash"),
                ScaleRandMin = F(t, "ScaleRandMin"),
                ScaleRandMax = F(t, "ScaleRandMax"),
                YawRandMin = F(t, "YawRandMin"),
                YawRandMax = F(t, "YawRandMax"),
                PitchRandMin = F(t, "PitchRandMin"),
                PitchRandMax = F(t, "PitchRandMax"),
                RollRandMin = F(t, "RollRandMin"),
                RollRandMax = F(t, "RollRandMax"),
                TexLLU = F(t, "TexLLU"),
                TexLLV = F(t, "TexLLV"),
                TexURU = F(t, "TexURU", 1),
                TexURV = F(t, "TexURV", 1),
                BBRadius = F(t, "BBRadius"),
                BBHScale = F(t, "BBHScale", 1),
                AutoCenter = I(t, "AutoCenter", 1),
                XShift = F(t, "XShift"),
                YShift = F(t, "YShift"),
                ZShift = F(t, "ZShift"),
                Height = F(t, "Height"),
                BoundingMin = V(t.Element("BoundingMin")),
                BoundingMax = V(t.Element("BoundingMax")),
                BoundingCenter = V(t.Element("BoundingCenter")),
                Placement = (string?)t.Element("Placement") ?? "",
            });
        }
        return result;
    }

    public static void Save(TemplateLibrary library, string path)
        => File.WriteAllText(path, Write(library), new UTF8Encoding(false));

    public static string Write(TemplateLibrary library)
    {
        var sb = new StringBuilder();
        void Line(string s) => sb.Append(s).Append("\r\n");
        void El(string name, string value) => Line($"        <{name}>{SecurityElement.Escape(value)}</{name}>");
        void Int(string name, int value) => El(name, value.ToString(CultureInfo.InvariantCulture));
        void Fl(string name, float value) => El(name, Num(value));
        void Vec(string name, Vector3? v)
        {
            if (v is { } p)
                Line($"        <{name} X=\"{Num(p.X)}\" Y=\"{Num(p.Y)}\" Z=\"{Num(p.Z)}\" />");
        }

        Line("<?xml version=\"1.0\" ?>");
        Line($"<Library name=\"{SecurityElement.Escape(library.Name)}\" shape=\"{SecurityElement.Escape(library.Shape)}\" default_fill=\"{library.DefaultFill}\" default_outline=\"{library.DefaultOutline}\" tex=\"{library.Tex}\">");
        foreach (var t in library.Templates)
        {
            Line("    <Template>");
            El("Name", t.Name);
            El("File", t.File);
            El("Date", t.Date);
            El("Archive", t.Archive);
            Int("Fill", t.Fill);
            Int("Outline", t.Outline);
            Fl("Scale", t.Scale);
            Int("Hash", t.Hash);
            Fl("ScaleRandMin", t.ScaleRandMin);
            Fl("ScaleRandMax", t.ScaleRandMax);
            Fl("YawRandMin", t.YawRandMin);
            Fl("YawRandMax", t.YawRandMax);
            Fl("PitchRandMin", t.PitchRandMin);
            Fl("PitchRandMax", t.PitchRandMax);
            Fl("RollRandMin", t.RollRandMin);
            Fl("RollRandMax", t.RollRandMax);
            Fl("TexLLU", t.TexLLU);
            Fl("TexLLV", t.TexLLV);
            Fl("TexURU", t.TexURU);
            Fl("TexURV", t.TexURV);
            Fl("BBRadius", t.BBRadius);
            Fl("BBHScale", t.BBHScale);
            Int("AutoCenter", t.AutoCenter);
            Fl("XShift", t.XShift);
            Fl("YShift", t.YShift);
            Fl("ZShift", t.ZShift);
            Fl("Height", t.Height);
            Vec("BoundingMin", t.BoundingMin);
            Vec("BoundingMax", t.BoundingMax);
            Vec("BoundingCenter", t.BoundingCenter);
            El("Placement", t.Placement);
            Line("    </Template>");
        }
        Line("</Library>");
        return sb.ToString();
    }

    // .NET writes -0 as "-0.000000", as Terrain Builder's printf does.
    private static string Num(float v) => v.ToString("F6", CultureInfo.InvariantCulture);

    private static float F(XElement e, string name, float fallback = 0)
        => float.TryParse((string?)e.Element(name), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    private static int I(XElement e, string name, int fallback = 0)
        => int.TryParse((string?)e.Element(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    private static int AttrInt(XElement e, string name, int fallback)
        => int.TryParse((string?)e.Attribute(name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : fallback;

    private static Vector3? V(XElement? e)
    {
        if (e is null) return null;
        float A(string n) => float.TryParse((string?)e.Attribute(n), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
        return new Vector3(A("X"), A("Y"), A("Z"));
    }
}
