using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Shapes;
using Microsoft.Win32;
using Path = System.IO.Path;

namespace ImgAnno;

public partial class MainWindow : Window
{
    const string ClipboardFormat = "ImgAnno.Svg";
    static readonly string[] ImageExtensions = [".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff"];
    static readonly string[] Palette =
        ["#E53935", "#FB8C00", "#FDD835", "#43A047", "#1E88E5", "#8E24AA", "#000000", "#757575", "#FFFFFF"];

    bool _syncing;

    public MainWindow()
    {
        InitializeComponent();
        foreach (var hex in Palette) ColorPanel.Children.Add(MakeSwatch((Color)ColorConverter.ConvertFromString(hex)));
        _syncing = true;
        ThicknessBox.ItemsSource = new double[] { 1, 2, 3, 4, 6, 8, 12, 20 };
        FillBox.ItemsSource = Enum.GetValues<FillMode>();
        FontSizeBox.ItemsSource = new double[] { 10, 12, 14, 16, 20, 24, 32, 48, 72, 96 };
        _syncing = false;
        View.CurrentColor = (Color)ColorConverter.ConvertFromString(Palette[0]);
        View.Changed += UpdateUi;
        Loaded += (_, _) => View.Focus();
        UpdateUi();
    }

    Document Doc => View.Document;

    // ---- files ----

    /// <summary>Returns false if the user wants to stay with the unsaved document.</summary>
    bool ConfirmDiscard()
    {
        View.CommitText();
        if (!Doc.IsDirty) return true;
        return MessageBox.Show(this, "Save changes first?", "ImgAnno", MessageBoxButton.YesNoCancel, MessageBoxImage.Question) switch
        {
            MessageBoxResult.Yes => Save(),
            MessageBoxResult.No => true,
            _ => false
        };
    }

    void NewDocument()
    {
        if (ConfirmDiscard()) View.Document = new Document();
    }

    void OpenWithDialog()
    {
        var dialog = new OpenFileDialog
        {
            Filter = "SVG and images|*.svg;" + string.Join(";", ImageExtensions.Select(e => "*" + e)) + "|All files|*.*"
        };
        if (dialog.ShowDialog(this) == true) OpenPath(dialog.FileName);
    }

    /// <summary>Opens an SVG for editing, or starts a new document from an image.</summary>
    public void OpenPath(string path)
    {
        if (!ConfirmDiscard()) return;
        Try("open the file", () =>
        {
            path = Path.GetFullPath(path);
            if (!IsSvg(path))
            {
                var data = ReadImage(path);
                // No SvgPath, and another name: Ctrl+E must not silently replace the original picture.
                View.Document = new Document { SuggestedName = Path.GetFileNameWithoutExtension(path) + "-annotated" };
                View.AddImage(data);
                return;
            }

            var loaded = SvgFile.Read(File.ReadAllText(path));
            var doc = new Document { SuggestedName = Path.GetFileNameWithoutExtension(path) + "-annotated" };
            doc.Elements.AddRange(loaded.Elements);
            if (loaded.IsLossless) doc.SvgPath = path;
            View.Document = doc;
            if (!loaded.IsLossless)
                MessageBox.Show(this,
                    "This SVG was created or changed by another program, and some of its content may be missing or look different here.\n\n" +
                    "To protect the original, saving will ask for a new file name.",
                    "ImgAnno", MessageBoxButton.OK, MessageBoxImage.Warning);
        });
    }

    public bool Save(bool saveAs = false)
    {
        if (!EnsureContent()) return false;
        var path = Doc.SvgPath;
        if (path == null || saveAs)
        {
            path = AskPath(".svg");
            if (path == null) return false;
        }
        return Try("save", () =>
        {
            WriteFile(path, new System.Text.UTF8Encoding(false).GetBytes(SvgFile.Write(Doc.Elements)));
            Doc.SvgPath = path;
            Doc.MarkSaved();
            UpdateUi();
            StatusText.Text = "Saved " + path;
        });
    }

    /// <summary>Writes the flattened picture next to the SVG, replacing an earlier export.</summary>
    public bool Export(string extension)
    {
        if (!EnsureContent()) return false;
        var path = Doc.SvgPath != null ? Path.ChangeExtension(Doc.SvgPath, extension) : AskPath(extension);
        if (path == null) return false;
        return Try("export", () =>
        {
            WriteFile(path, Renderer.Encode(Renderer.Render(Doc.Elements), extension));
            Doc.SvgPath ??= Path.ChangeExtension(path, ".svg"); // the name was asked once; Ctrl+S now uses it too
            UpdateUi();
            StatusText.Text = "Exported " + path;
        });
    }

    bool EnsureContent()
    {
        View.CommitText();
        if (Doc.Elements.Count > 0) return true;
        StatusText.Text = "The canvas is empty";
        return false;
    }

    string? AskPath(string extension)
    {
        var dialog = new SaveFileDialog
        {
            Filter = $"{extension[1..].ToUpperInvariant()} file|*{extension}",
            DefaultExt = extension,
            FileName = (Doc.SvgPath != null ? Path.GetFileNameWithoutExtension(Doc.SvgPath) : Doc.SuggestedName) + extension
        };
        if (dialog.ShowDialog(this) != true) return null;
        return dialog.FileName.EndsWith(extension, StringComparison.OrdinalIgnoreCase) ? dialog.FileName : dialog.FileName + extension;
    }

    /// <summary>Writes to a temporary file first, so a failure cannot destroy the existing one.</summary>
    static void WriteFile(string path, byte[] bytes)
    {
        var temp = path + ".tmp~";
        try
        {
            File.WriteAllBytes(temp, bytes);
            File.Move(temp, path, true);
        }
        catch
        {
            File.Delete(temp);
            throw;
        }
    }

    static bool IsSvg(string path) => Path.GetExtension(path).Equals(".svg", StringComparison.OrdinalIgnoreCase);

    static ImageData ReadImage(string path)
    {
        try
        {
            return ImageData.FromBytes(File.ReadAllBytes(path));
        }
        catch (Exception ex) when (ex is NotSupportedException or FileFormatException)
        {
            throw new InvalidDataException($"{Path.GetFileName(path)} is not a supported image.", ex);
        }
    }

    bool Try(string what, Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Could not {what}.\n\n{ex.Message}", "ImgAnno", MessageBoxButton.OK, MessageBoxImage.Error);
            return false;
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (!ConfirmDiscard()) e.Cancel = true;
    }

    protected override void OnDragOver(DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    protected override void OnDrop(DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        Activate();
        InsertFiles(files);
    }

    void InsertFiles(string[] files)
    {
        if (files.Length == 1 && IsSvg(files[0])) OpenPath(files[0]);
        else
            Try("insert the image", () =>
            {
                foreach (var f in files) View.AddImage(ReadImage(f));
            });
    }

    // ---- clipboard ----

    void Copy()
    {
        var items = View.Selection.Count > 0
            ? Doc.Elements.Where(View.Selection.Contains).ToList()
            : Doc.Elements;
        if (items.Count == 0) return;
        Try("copy", () =>
        {
            WithClipboard(() => Clipboard.SetDataObject(MakeClipboardData(items), true));
            StatusText.Text = View.Selection.Count > 0 ? "Copied the selection" : "Copied the whole picture";
        });
    }

    /// <summary>Editable elements for this app, plus a flat picture for all others.</summary>
    public static DataObject MakeClipboardData(IReadOnlyList<Element> items)
    {
        var data = new DataObject();
        data.SetData(ClipboardFormat, SvgFile.Write(items));
        data.SetImage(Renderer.Render(items));
        return data;
    }

    void Paste() => Try("paste", () =>
    {
        IDataObject? data = null;
        WithClipboard(() => data = Clipboard.GetDataObject());
        if (data == null || !PasteData(data)) StatusText.Text = "The clipboard has no picture or text";
    });

    public bool PasteData(IDataObject data)
    {
        if (data.GetDataPresent(ClipboardFormat) && data.GetData(ClipboardFormat) is string svg)
        {
            var items = SvgFile.Read(svg).Elements;
            foreach (var e in items) e.MoveBy(new Vector(20, 20));
            View.AddElements(items);
            return true;
        }
        if (data.GetDataPresent("PNG") && data.GetData("PNG") is MemoryStream png)
        {
            View.AddImage(ImageData.FromBytes(png.ToArray()));
            return true;
        }
        if (data.GetDataPresent(DataFormats.Bitmap) && data.GetData(DataFormats.Bitmap) is BitmapSource bitmap)
        {
            View.AddImage(ImageData.FromClipboardBitmap(bitmap));
            return true;
        }
        if (data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files)
        {
            InsertFiles(files);
            return true;
        }
        if (data.GetData(DataFormats.UnicodeText) is string text && !string.IsNullOrWhiteSpace(text))
        {
            View.AddText(text);
            return true;
        }
        return false;
    }

    /// <summary>Another program may hold the clipboard for a moment; retry briefly.</summary>
    static void WithClipboard(Action action)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (COMException) when (attempt < 10)
            {
                Thread.Sleep(50);
            }
        }
    }

    // ---- keyboard ----

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (!e.Handled) e.Handled = HandleKey(e.Key, Keyboard.Modifiers);
    }

    public bool HandleKey(Key key, ModifierKeys mods)
    {
        if (key == Key.Escape)
        {
            View.Escape();
            return true;
        }

        // File commands work everywhere, even while typing a text.
        Action? action = (mods, key) switch
        {
            (ModifierKeys.Control, Key.S) => () => Save(),
            (ModifierKeys.Control | ModifierKeys.Shift, Key.S) => () => Save(true),
            (ModifierKeys.Control, Key.E) => () => Export(".png"),
            (ModifierKeys.Control | ModifierKeys.Shift, Key.E) => () => Export(".jpg"),
            (ModifierKeys.Control, Key.N) => NewDocument,
            (ModifierKeys.Control, Key.O) => OpenWithDialog,
            _ => null
        };

        if (action == null && !View.IsEditingText && Keyboard.FocusedElement is not (ComboBox or ComboBoxItem))
        {
            double step = mods == ModifierKeys.Shift ? 10 : 1;
            action = (mods, key) switch
            {
                (ModifierKeys.Control, Key.V) or (ModifierKeys.Shift, Key.Insert) => Paste,
                (ModifierKeys.Control, Key.C) => Copy,
                (ModifierKeys.Control, Key.X) => () => { if (View.Selection.Count > 0) { Copy(); View.DeleteSelection(); } },
                (ModifierKeys.Control, Key.Z) => View.Undo,
                (ModifierKeys.Control, Key.Y) or (ModifierKeys.Control | ModifierKeys.Shift, Key.Z) => View.Redo,
                (ModifierKeys.Control, Key.A) => View.SelectAll,
                (ModifierKeys.Control, Key.D0 or Key.NumPad0) => View.ZoomToFit,
                (ModifierKeys.Control, Key.D1 or Key.NumPad1) => () => View.SetZoom(1),
                (ModifierKeys.Control, Key.OemPlus or Key.Add) => () => View.SetZoom(View.Zoom * 1.2),
                (ModifierKeys.Control, Key.OemMinus or Key.Subtract) => () => View.SetZoom(View.Zoom / 1.2),
                (ModifierKeys.Shift, Key.PageUp) => () => View.Reorder(true),
                (ModifierKeys.Shift, Key.PageDown) => () => View.Reorder(false),
                (ModifierKeys.None, Key.Delete or Key.Back) => View.DeleteSelection,
                (ModifierKeys.None or ModifierKeys.Shift, Key.Left) => () => View.Nudge(new Vector(-step, 0)),
                (ModifierKeys.None or ModifierKeys.Shift, Key.Right) => () => View.Nudge(new Vector(step, 0)),
                (ModifierKeys.None or ModifierKeys.Shift, Key.Up) => () => View.Nudge(new Vector(0, -step)),
                (ModifierKeys.None or ModifierKeys.Shift, Key.Down) => () => View.Nudge(new Vector(0, step)),
                (ModifierKeys.None, Key.V) => () => View.Tool = Tool.Select,
                (ModifierKeys.None, Key.L) => () => View.Tool = Tool.Line,
                (ModifierKeys.None, Key.A) => () => View.Tool = Tool.Arrow,
                (ModifierKeys.None, Key.R) => () => View.Tool = Tool.Rectangle,
                (ModifierKeys.None, Key.C) => () => View.Tool = Tool.Ellipse,
                (ModifierKeys.None, Key.P) => () => View.Tool = Tool.Pen,
                (ModifierKeys.None, Key.T) => () => View.Tool = Tool.Text,
                _ => null
            };
            // Changing the document in the middle of a mouse drag would mix up the undo steps.
            if (action != null && View.IsMouseCaptured) return true;
        }

        if (action == null) return false;
        action();
        return true;
    }

    // ---- toolbar ----

    Button MakeSwatch(Color color)
    {
        var button = new Button
        {
            Style = (Style)FindResource("Flat"),
            Tag = color,
            ToolTip = "Color",
            Content = new Ellipse { Width = 16, Height = 16, Fill = new SolidColorBrush(color), Stroke = Brushes.Gray, StrokeThickness = 1 }
        };
        button.Click += (_, _) =>
        {
            View.CurrentColor = color;
            View.StyleSelection(e => e.Color = color, e => e is not ImageElement);
            UpdateUi();
        };
        return button;
    }

    void UpdateUi()
    {
        _syncing = true;
        var name = Doc.SvgPath != null ? Path.GetFileName(Doc.SvgPath) : "Untitled";
        Title = $"{(Doc.IsDirty ? "*" : "")}{name} - ImgAnno";
        UndoButton.IsEnabled = Doc.CanUndo;
        RedoButton.IsEnabled = Doc.CanRedo;
        FrontButton.IsEnabled = BackButton.IsEnabled = View.Selection.Count > 0;
        foreach (var radio in ToolPanel.Children.OfType<RadioButton>()) radio.IsChecked = (Tool)radio.Tag == View.Tool;

        // Show the style of the selected annotation, or else the one new elements will get.
        var e = View.Selection.Count == 1 && View.Selection[0] is not ImageElement ? View.Selection[0] : null;
        var color = e?.Color ?? View.CurrentColor;
        foreach (Button b in ColorPanel.Children)
            b.Background = (Color)b.Tag == color ? new SolidColorBrush(Color.FromRgb(0xC9, 0xDE, 0xFB)) : Brushes.Transparent;
        ThicknessBox.SelectedItem = e is null or TextElement ? View.CurrentThickness : e.Thickness;
        FillBox.SelectedItem = e is ShapeElement ? e.Fill : View.CurrentFill;
        FontSizeBox.SelectedItem = (e as TextElement)?.FontSize ?? View.CurrentFontSize;

        var size = Renderer.OutputBounds(Doc.Elements);
        InfoText.Text = (size.IsEmpty ? "" : $"{size.Width} × {size.Height} px    ") + $"{View.Zoom:P0}";
        _syncing = false;
    }

    void Thickness_Changed(object sender, SelectionChangedEventArgs args)
    {
        if (_syncing || ThicknessBox.SelectedItem is not double v) return;
        View.CurrentThickness = v;
        View.StyleSelection(e => e.Thickness = v, e => e is not TextElement);
    }

    void Fill_Changed(object sender, SelectionChangedEventArgs args)
    {
        if (_syncing || FillBox.SelectedItem is not FillMode v) return;
        View.CurrentFill = v;
        View.StyleSelection(e => e.Fill = v, e => e is ShapeElement);
    }

    void FontSize_Changed(object sender, SelectionChangedEventArgs args)
    {
        if (_syncing || FontSizeBox.SelectedItem is not double v) return;
        View.CurrentFontSize = v;
        View.StyleSelection(e => ((TextElement)e).FontSize = v, e => e is TextElement);
    }

    void Combo_Closed(object? sender, EventArgs e) => View.Focus();
    void Tool_Click(object sender, RoutedEventArgs e) => View.Tool = (Tool)((RadioButton)sender).Tag;
    void New_Click(object sender, RoutedEventArgs e) => NewDocument();
    void Open_Click(object sender, RoutedEventArgs e) => OpenWithDialog();
    void Save_Click(object sender, RoutedEventArgs e) => Save();
    void ExportPng_Click(object sender, RoutedEventArgs e) => Export(".png");
    void ExportJpg_Click(object sender, RoutedEventArgs e) => Export(".jpg");
    void Undo_Click(object sender, RoutedEventArgs e) => View.Undo();
    void Redo_Click(object sender, RoutedEventArgs e) => View.Redo();
    void Front_Click(object sender, RoutedEventArgs e) => View.Reorder(true);
    void Back_Click(object sender, RoutedEventArgs e) => View.Reorder(false);
}
