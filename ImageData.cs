using System.Runtime.InteropServices;

namespace ImgAnno;

/// <summary>Immutable picture: the decoded bitmap plus the encoded bytes that get embedded in the SVG.</summary>
public sealed class ImageData
{
    public BitmapSource Bitmap { get; }
    public byte[] Bytes { get; }
    public string Mime { get; }

    ImageData(BitmapSource bitmap, byte[] bytes, string mime) => (Bitmap, Bytes, Mime) = (bitmap, bytes, mime);

    public static ImageData FromBytes(byte[] bytes)
    {
        var decoder = BitmapDecoder.Create(new MemoryStream(bytes), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        BitmapSource frame = decoder.Frames[0];

        // Phone photos are often stored sideways with an EXIF hint; bake the rotation in.
        double angle = Orientation(decoder.Frames[0]) switch { 3 => 180, 6 => 90, 8 => 270, _ => 0 };
        if (angle != 0) return FromBitmap(new TransformedBitmap(frame, new RotateTransform(angle)));

        if (frame.CanFreeze) frame.Freeze();
        return decoder switch
        {
            PngBitmapDecoder => new(frame, bytes, "image/png"),
            JpegBitmapDecoder => new(frame, bytes, "image/jpeg"),
            _ => FromBitmap(frame) // bmp, gif, tiff...: re-encode to something every SVG viewer understands
        };
    }

    public static ImageData FromBitmap(BitmapSource source)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        var ms = new MemoryStream();
        encoder.Save(ms);
        return FromBytes(ms.ToArray());
    }

    /// <summary>
    /// Classic clipboard bitmaps have no meaningful alpha channel: it is often all zeros,
    /// which would show up as a fully transparent image. Force it opaque.
    /// </summary>
    public static ImageData FromClipboardBitmap(BitmapSource source)
    {
        var bgra = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        int stride = bgra.PixelWidth * 4;
        var pixels = new byte[stride * bgra.PixelHeight];
        bgra.CopyPixels(pixels, stride, 0);
        foreach (ref uint px in MemoryMarshal.Cast<byte, uint>(pixels.AsSpan())) px |= 0xFF000000;
        return FromBitmap(BitmapSource.Create(bgra.PixelWidth, bgra.PixelHeight, 96, 96, PixelFormats.Bgra32, null, pixels, stride));
    }

    static int Orientation(BitmapFrame frame)
    {
        try
        {
            return frame.Metadata is BitmapMetadata m && m.GetQuery("System.Photo.Orientation") is ushort o ? o : 1;
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or ArgumentException or COMException)
        {
            return 1; // the format has no such metadata
        }
    }
}
