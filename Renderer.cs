namespace ImgAnno;

public static class Renderer
{
    /// <summary>Smallest whole-pixel rectangle containing everything drawn. Empty for no elements.</summary>
    public static Rect OutputBounds(IEnumerable<Element> elements)
    {
        var r = Rect.Empty;
        foreach (var e in elements) r.Union(e.VisualBounds);
        if (r.IsEmpty) return r;
        return new Rect(
            new Point(Math.Floor(r.Left), Math.Floor(r.Top)),
            new Point(Math.Ceiling(r.Right), Math.Ceiling(r.Bottom)));
    }

    /// <summary>Flattens the elements onto white.</summary>
    public static BitmapSource Render(IReadOnlyList<Element> elements)
    {
        var b = OutputBounds(elements);
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new TranslateTransform(-b.X, -b.Y));
            dc.DrawRectangle(Brushes.White, null, b);
            foreach (var e in elements) e.Draw(dc);
        }
        var target = new RenderTargetBitmap((int)b.Width, (int)b.Height, 96, 96, PixelFormats.Pbgra32);
        target.Render(visual);
        var opaque = new FormatConvertedBitmap(target, PixelFormats.Bgr24, null, 0);
        opaque.Freeze();
        return opaque;
    }

    /// <summary>Encodes as JPG or PNG, depending on the extension.</summary>
    public static byte[] Encode(BitmapSource bitmap, string extension)
    {
        BitmapEncoder encoder = extension.ToLowerInvariant() is ".jpg" or ".jpeg"
            ? new JpegBitmapEncoder { QualityLevel = 92 }
            : new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        var ms = new MemoryStream();
        encoder.Save(ms);
        return ms.ToArray();
    }
}
