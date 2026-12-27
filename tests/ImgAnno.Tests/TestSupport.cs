using System.Windows.Controls;
using System.Windows.Threading;

[assembly: DoNotParallelize]

namespace ImgAnno.Tests;

static class Pictures
{
    /// <summary>A patterned bitmap with a non-96 DPI and, like many clipboard bitmaps, an all-zero alpha channel.</summary>
    public static BitmapSource Screenshot(int width = 640, int height = 400)
    {
        var px = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int i = (y * width + x) * 4;
            px[i] = (byte)(200 + x % 50);
            px[i + 1] = (byte)(180 + y % 70);
            px[i + 2] = (byte)(200 + (x / 16 + y / 16) % 2 * 40);
        }
        return BitmapSource.Create(width, height, 144, 144, PixelFormats.Bgra32, null, px, width * 4);
    }

    public static byte[] Pixels(BitmapSource bitmap)
    {
        var bgr = new FormatConvertedBitmap(bitmap, PixelFormats.Bgr24, null, 0);
        var pixels = new byte[bgr.PixelWidth * 3 * bgr.PixelHeight];
        bgr.CopyPixels(pixels, bgr.PixelWidth * 3, 0);
        return pixels;
    }
}

/// <summary>
/// The real main window, placed off-screen and driven through the same methods the mouse and keyboard handlers call.
/// Never touches the user's clipboard.
/// </summary>
sealed class AppDriver : IDisposable
{
    public MainWindow Window { get; }
    public CanvasView View { get; }
    public List<Element> Elements => View.Document.Elements;

    public AppDriver()
    {
        Window = new MainWindow
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = -10000, Top = -10000, ShowActivated = false, ShowInTaskbar = false
        };
        Window.Show();
        View = (CanvasView)Window.FindName("View");
        Pump();
    }

    public static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);

    /// <summary>Pastes a 640x400 picture into the canvas; it ends up at (0,0).</summary>
    public ImageElement PasteScreenshot()
    {
        var data = new DataObject();
        data.SetImage(Pictures.Screenshot());
        Assert.IsTrue(Window.PasteData(data));
        return (ImageElement)Elements[^1];
    }

    /// <summary>Canvas to view coordinates. Valid while the pasted screenshot is centered by ZoomToFit.</summary>
    Point ToScreen(double x, double y)
    {
        double scale = View.Zoom / VisualTreeHelper.GetDpi(View).DpiScaleX;
        return new Point(View.ActualWidth / 2 + (x - 320) * scale, View.ActualHeight / 2 + (y - 200) * scale);
    }

    public void Down(double x, double y, ModifierKeys mods = ModifierKeys.None) => View.PointerDown(ToScreen(x, y), 1, mods);
    public void Move(double x, double y, ModifierKeys mods = ModifierKeys.None) => View.PointerMove(ToScreen(x, y), mods);

    public void Click(double x, double y, ModifierKeys mods = ModifierKeys.None)
    {
        Down(x, y, mods);
        View.PointerUp();
    }

    public void Drag(double x1, double y1, double x2, double y2, ModifierKeys mods = ModifierKeys.None)
    {
        Down(x1, y1, mods);
        Move((x1 + x2) / 2, (y1 + y2) / 2, mods);
        Move(x2, y2, mods);
        View.PointerUp();
    }

    public Element Draw(Tool tool, double x1, double y1, double x2, double y2, ModifierKeys mods = ModifierKeys.None)
    {
        View.Tool = tool;
        Drag(x1, y1, x2, y2, mods);
        return Elements[^1];
    }

    public void Type(double x, double y, string text)
    {
        View.Tool = Tool.Text;
        Click(x, y);
        View.Children.OfType<TextBox>().Single().Text = text;
        View.CommitText();
    }

    public void Dispose()
    {
        View.CommitText();
        View.Document.MarkSaved(); // otherwise closing would ask to save
        Window.Close();
        Dispatcher.CurrentDispatcher.InvokeShutdown();
    }
}
