using System.Xml;
using System.Xml.Linq;

namespace ImgAnno;

/// <summary>Reads and writes documents as plain SVG. data-* attributes carry what SVG itself cannot express.</summary>
public static class SvgFile
{
    static readonly XNamespace Svg = "http://www.w3.org/2000/svg";
    static readonly XNamespace XLink = "http://www.w3.org/1999/xlink";

    /// <param name="IsLossless">False when the file has content this app would drop on saving.</param>
    public sealed record LoadResult(List<Element> Elements, bool IsLossless);

    // ---- write ----

    public static string Write(IReadOnlyList<Element> elements)
    {
        var b = Renderer.OutputBounds(elements);
        var root = new XElement(Svg + "svg",
            new XAttribute(XNamespace.Xmlns + "xlink", XLink),
            A("width", b.Width), A("height", b.Height),
            new XAttribute("viewBox", $"{Num.S(b.X)} {Num.S(b.Y)} {Num.S(b.Width)} {Num.S(b.Height)}"),
            new XAttribute("data-app", "img-anno"), "\n",
            new XElement(Svg + "rect", new XAttribute("data-anno", "background"),
                A("x", b.X), A("y", b.Y), A("width", b.Width), A("height", b.Height), new XAttribute("fill", "white")), "\n");
        foreach (var e in elements) root.Add(ToXml(e), "\n");
        // No auto-formatting: whitespace is significant inside <text>.
        return root.ToString(SaveOptions.DisableFormatting);
    }

    static XAttribute A(string name, double value) => new(name, Num.S(value));

    static XElement ToXml(Element e)
    {
        switch (e)
        {
            case ImageElement i:
                return new XElement(Svg + "image", BoxAttrs(i.Box),
                    new XAttribute("preserveAspectRatio", "none"),
                    new XAttribute(XLink + "href", $"data:{i.Data.Mime};base64,{Convert.ToBase64String(i.Data.Bytes)}"));
            case ShapeElement { IsEllipse: true } s:
                return new XElement(Svg + "ellipse",
                    A("cx", s.Box.X + s.Box.Width / 2), A("cy", s.Box.Y + s.Box.Height / 2),
                    A("rx", s.Box.Width / 2), A("ry", s.Box.Height / 2), StrokeAttrs(s), FillAttrs(s));
            case ShapeElement s:
                return new XElement(Svg + "rect", BoxAttrs(s.Box), StrokeAttrs(s), FillAttrs(s));
            case LineElement { IsArrow: true } l:
                return new XElement(Svg + "path", new XAttribute("data-anno", "arrow"),
                    new XAttribute("data-start", Num.Pt(l.Start)), new XAttribute("data-end", Num.Pt(l.End)),
                    new XAttribute("d", l.PathData), new XAttribute("fill", Hex(l.Color)), StrokeAttrs(l), RoundAttrs());
            case LineElement l:
                return new XElement(Svg + "line", A("x1", l.Start.X), A("y1", l.Start.Y), A("x2", l.End.X), A("y2", l.End.Y),
                    StrokeAttrs(l), RoundAttrs());
            case PenElement p:
                return new XElement(Svg + "polyline", new XAttribute("points", string.Join(" ", p.Points.Select(Num.Pt))),
                    new XAttribute("fill", "none"), StrokeAttrs(p), RoundAttrs());
            case TextElement t:
                double y = t.Position.Y + t.Baseline;
                return new XElement(Svg + "text",
                    new XAttribute(XNamespace.Xml + "space", "preserve"),
                    A("x", t.Position.X), A("y", y), A("font-size", t.FontSize),
                    new XAttribute("font-family", "Segoe UI, Arial, sans-serif"), new XAttribute("fill", Hex(t.Color)),
                    t.Lines.Select((line, i) => new XElement(Svg + "tspan",
                        A("x", t.Position.X), A("y", y + i * t.LineHeight), line)));
            default:
                throw new NotSupportedException(e.GetType().Name);
        }
    }

    static object[] BoxAttrs(Rect r) => [A("x", r.X), A("y", r.Y), A("width", r.Width), A("height", r.Height)];
    static object[] StrokeAttrs(Element e) => [new XAttribute("stroke", Hex(e.Color)), A("stroke-width", e.Thickness)];
    static object[] RoundAttrs() => [new XAttribute("stroke-linecap", "round"), new XAttribute("stroke-linejoin", "round")];

    static object[] FillAttrs(Element e) => e.Fill switch
    {
        FillMode.Tint => [new XAttribute("fill", Hex(e.Color)), A("fill-opacity", 0.25), new XAttribute("data-fill", "Tint")],
        FillMode.Solid => [new XAttribute("fill", Hex(e.Color)), new XAttribute("data-fill", "Solid")],
        FillMode.White => [new XAttribute("fill", "white"), new XAttribute("data-fill", "White")],
        _ => [new XAttribute("fill", "none")]
    };

    static string Hex(Color c) => $"#{c.R:x2}{c.G:x2}{c.B:x2}";

    // ---- read ----

    public static LoadResult Read(string xml)
    {
        XElement root;
        try
        {
            root = XElement.Parse(xml, LoadOptions.PreserveWhitespace);
        }
        catch (XmlException ex)
        {
            throw new InvalidDataException("This is not a valid SVG file: " + ex.Message, ex);
        }
        if (root.Name != Svg + "svg") throw new InvalidDataException("This is not an SVG file.");

        bool lossless = (string?)root.Attribute("data-app") == "img-anno";
        var elements = new List<Element>();
        foreach (var x in root.Elements())
        {
            if ((string?)x.Attribute("data-anno") == "background") continue;
            if (x.Name.Namespace != Svg || x.Name.LocalName is "defs" or "metadata" or "title" or "desc") continue;
            // Transforms, CSS and unknown tags come from other editors; we cannot represent them.
            if (x.Attribute("transform") != null || x.Attribute("style") != null) lossless = false;
            Element? e = null;
            try
            {
                e = FromXml(x);
            }
            catch (Exception ex) when (ex is FormatException or NotSupportedException or ArgumentException or IOException)
            {
                // malformed or unsupported: reported through IsLossless
            }
            if (e != null) elements.Add(e);
            else lossless = false;
        }
        return new LoadResult(elements, lossless);
    }

    static Element? FromXml(XElement x)
    {
        double N(string name, double fallback = 0) => x.Attribute(name) is { } a ? Num.Parse(a.Value) : fallback;
        Color C(string name) => x.Attribute(name) is { Value: not "none" } a ? (Color)ColorConverter.ConvertFromString(a.Value) : Colors.Black;
        Point P(string name)
        {
            var parts = ((string?)x.Attribute(name) ?? "").Split(',');
            return parts.Length == 2 ? new Point(Num.Parse(parts[0]), Num.Parse(parts[1])) : throw new FormatException();
        }

        Element? e = null;
        switch (x.Name.LocalName)
        {
            case "image":
                var href = (string?)x.Attribute(XLink + "href") ?? (string?)x.Attribute("href") ?? "";
                int comma = href.IndexOf(";base64,", StringComparison.Ordinal);
                if (!href.StartsWith("data:") || comma < 0) return null;
                var data = ImageData.FromBytes(Convert.FromBase64String(href[(comma + 8)..]));
                return new ImageElement
                {
                    Data = data,
                    Box = new Rect(N("x"), N("y"), N("width", data.Bitmap.PixelWidth), N("height", data.Bitmap.PixelHeight))
                };
            case "rect":
                e = new ShapeElement { Box = new Rect(N("x"), N("y"), N("width"), N("height")) };
                break;
            case "ellipse":
                double rx = N("rx"), ry = N("ry");
                e = new ShapeElement { IsEllipse = true, Box = new Rect(N("cx") - rx, N("cy") - ry, 2 * rx, 2 * ry) };
                break;
            case "line":
                e = new LineElement { Start = new(N("x1"), N("y1")), End = new(N("x2"), N("y2")) };
                break;
            case "path" when (string?)x.Attribute("data-anno") == "arrow":
                e = new LineElement { IsArrow = true, Start = P("data-start"), End = P("data-end") };
                break;
            case "polyline":
                Point[] points = [.. ((string?)x.Attribute("points") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Point.Parse)];
                if (points.Length < 2) return null;
                e = new PenElement { Points = points };
                break;
            case "text":
                var spans = x.Elements(Svg + "tspan").Select(s => s.Value).ToArray();
                var t = new TextElement
                {
                    Text = spans.Length > 0 ? string.Join("\n", spans) : x.Value,
                    FontSize = N("font-size", 16),
                    Color = C("fill")
                };
                t.Position = new Point(N("x"), N("y") - t.Baseline);
                return t;
        }
        if (e == null) return null;
        e.Color = C("stroke");
        e.Thickness = N("stroke-width", 1);
        e.Fill = Enum.TryParse<FillMode>((string?)x.Attribute("data-fill"), out var fill) ? fill : FillMode.None;
        return e;
    }
}
