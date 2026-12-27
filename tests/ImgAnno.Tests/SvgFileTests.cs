using System.Globalization;

namespace ImgAnno.Tests;

[STATestClass]
public class SvgFileTests
{
    static List<Element> OneOfEach() =>
    [
        new ImageElement { Data = ImageData.FromClipboardBitmap(Pictures.Screenshot(60, 40)), Box = new Rect(-20, 5, 120, 80) },
        new ShapeElement { Box = new Rect(10.5, 20, 50, 30), Color = Colors.Blue, Thickness = 4, Fill = FillMode.Tint },
        new ShapeElement { Box = new Rect(80, 20, 50, 30), IsEllipse = true, Fill = FillMode.White },
        new LineElement { Start = new(0, 0), End = new(100, 50) },
        new LineElement { Start = new(200, 90), End = new(120, 60), IsArrow = true, Thickness = 6 },
        new PenElement { Points = [new(5, 5), new(10, 12), new(20, 8)] },
        new TextElement { Position = new(30, 100), FontSize = 24, Text = "REQ-1: <must> & \"may\"\n\n  indented Привет" }
    ];

    [TestMethod]
    public void RoundTrip_KeepsElementsAndRendering()
    {
        var original = OneOfEach();
        var svg = SvgFile.Write(original);
        var loaded = SvgFile.Read(svg);

        Assert.IsTrue(loaded.IsLossless);
        CollectionAssert.AreEqual(original.Select(e => e.GetType()).ToList(), loaded.Elements.Select(e => e.GetType()).ToList());
        Assert.AreEqual(((TextElement)original[^1]).Text, ((TextElement)loaded.Elements[^1]).Text);
        Assert.AreEqual(svg, SvgFile.Write(loaded.Elements), "saving again must not change the file");

        // Coordinates are stored with 3 decimals, so allow for invisible differences.
        var a = Pictures.Pixels(Renderer.Render(original));
        var b = Pictures.Pixels(Renderer.Render(loaded.Elements));
        Assert.AreEqual(a.Length, b.Length);
        Assert.IsLessThanOrEqualTo(5, a.Zip(b).Count(p => Math.Abs(p.First - p.Second) > 8));
    }

    [TestMethod]
    public void Write_IgnoresTheSystemNumberFormat()
    {
        var elements = OneOfEach();
        var expected = SvgFile.Write(elements);
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("de-DE"); // decimal comma
            Assert.AreEqual(expected, SvgFile.Write(elements));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [TestMethod]
    [DataRow("<rect width='5' height='5' stroke='red'/>", DisplayName = "not created by this app")]
    [DataRow("<g/>", DisplayName = "unsupported element")]
    public void Read_FlagsForeignFiles(string content) =>
        Assert.IsFalse(SvgFile.Read($"<svg xmlns='http://www.w3.org/2000/svg'>{content}</svg>").IsLossless);

    [TestMethod]
    public void Read_FlagsOwnFileChangedByAnotherEditor()
    {
        var svg = SvgFile.Write(OneOfEach()).Replace("<line ", "<line transform=\"rotate(5)\" ");
        Assert.IsFalse(SvgFile.Read(svg).IsLossless);
    }

    [TestMethod]
    [DataRow("not xml")]
    [DataRow("<html/>")]
    public void Read_RejectsOtherContent(string content) =>
        Assert.ThrowsExactly<InvalidDataException>(() => SvgFile.Read(content));
}
