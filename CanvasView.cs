using System.Windows.Controls;
using System.Windows.Threading;

namespace ImgAnno;

public enum Tool { Select, Line, Arrow, Rectangle, Ellipse, Pen, Text }

/// <summary>Infinite canvas: shows the document and turns mouse input into edits.</summary>
public sealed class CanvasView : Canvas
{
    enum DragKind { None, Pan, Move, Resize, Draw, Marquee }

    const double HandleSize = 8;
    static readonly Brush Workspace = Frozen(new SolidColorBrush(Color.FromRgb(0xD4, 0xD7, 0xDC)));
    static readonly Brush Accent = Frozen(new SolidColorBrush(Color.FromRgb(0x1A, 0x73, 0xE8)));
    static readonly Brush HintBrush = Frozen(new SolidColorBrush(Color.FromRgb(0x5F, 0x66, 0x70)));

    Document _doc = new();
    Tool _tool;
    double _zoom = 1;
    Vector _offset;

    DragKind _drag;
    Point _downScreen, _lastScreen, _downDoc;
    Vector _moved;
    bool _pastThreshold;
    int _handle;
    Element? _target, _targetOriginal;
    Document.State? _before;
    Rect _marquee = Rect.Empty;

    TextBox? _editor;
    TextElement? _editing;
    bool _editingIsNew;

    /// <summary>Document, selection, tool or zoom changed.</summary>
    public event Action? Changed;

    public CanvasView()
    {
        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;
    }

    // Style for new elements.
    public Color CurrentColor { get; set; } = Colors.Red;
    public double CurrentThickness { get; set; } = 3;
    public FillMode CurrentFill { get; set; }
    public double CurrentFontSize { get; set; } = 20;

    public List<Element> Selection { get; private set; } = [];
    public double Zoom => _zoom;
    public bool IsEditingText => _editor != null;

    public Document Document
    {
        get => _doc;
        set
        {
            CancelText();
            CancelDrag();
            _doc = value;
            Selection = [];
            ZoomToFit();
        }
    }

    public Tool Tool
    {
        get => _tool;
        set
        {
            CommitText();
            _tool = value;
            Cursor = value switch { Tool.Select => Cursors.Arrow, Tool.Text => Cursors.IBeam, _ => Cursors.Cross };
            if (value != Tool.Select) Selection = [];
            Refresh();
        }
    }

    // ---- coordinates ----

    // At 100% one canvas unit is one physical screen pixel, so screenshots stay sharp on scaled displays.
    double Dpi => VisualTreeHelper.GetDpi(this).DpiScaleX;
    double Scale => _zoom / Dpi;
    Point ToDoc(Point screen) => (Point)((screen - _offset - new Point()) / Scale);
    Point ToScreen(Point doc) => (Point)((Vector)doc * Scale + _offset);
    Rect ToScreen(Rect r) => new(ToScreen(r.TopLeft), ToScreen(r.BottomRight));

    void SetOffset(Vector v) => _offset = new Vector(Math.Round(v.X * Dpi) / Dpi, Math.Round(v.Y * Dpi) / Dpi);

    public void SetZoom(double zoom, Point? fixedScreenPoint = null)
    {
        var anchor = fixedScreenPoint ?? new Point(ActualWidth / 2, ActualHeight / 2);
        var doc = ToDoc(anchor);
        _zoom = Math.Clamp(zoom, 0.05, 16);
        SetOffset((Vector)anchor - (Vector)doc * Scale);
        Refresh();
    }

    /// <summary>Centers the content, shrinking it to fit but never enlarging above 100%.</summary>
    public void ZoomToFit()
    {
        var b = Renderer.OutputBounds(_doc.Elements);
        _zoom = 1;
        if (b.IsEmpty)
        {
            SetOffset(new Vector());
        }
        else
        {
            const double margin = 30;
            double w = Math.Max(50, ActualWidth - 2 * margin), h = Math.Max(50, ActualHeight - 2 * margin);
            _zoom = Math.Clamp(Math.Min(1, Math.Min(w / b.Width, h / b.Height) * Dpi), 0.05, 1);
            var center = new Vector(b.X + b.Width / 2, b.Y + b.Height / 2);
            SetOffset(new Vector(ActualWidth / 2, ActualHeight / 2) - center * Scale);
        }
        Refresh();
    }

    void Refresh()
    {
        LayoutEditor();
        InvalidateVisual();
        Changed?.Invoke();
    }

    // ---- edits ----

    /// <summary>Runs a change to the document as one undo step.</summary>
    public void Edit(Action change)
    {
        CommitText();
        var before = _doc.Capture();
        change();
        _doc.Commit(before);
        Refresh();
    }

    public void AddElements(IReadOnlyList<Element> elements)
    {
        CancelDrag();
        Tool = Tool.Select;
        bool wasEmpty = _doc.Elements.Count == 0;
        Edit(() => _doc.Elements.AddRange(elements));
        Selection = [.. elements];
        if (wasEmpty) ZoomToFit();
        else Refresh();
    }

    public void AddImage(ImageData data)
    {
        var size = new Size(data.Bitmap.PixelWidth, data.Bitmap.PixelHeight);
        AddElements([new ImageElement { Data = data, Box = new Rect(PlaceInView(size), size) }]);
    }

    public void AddText(string text)
    {
        text = CleanText(text);
        if (text.Length == 0) return;
        var t = new TextElement { Text = text, Color = CurrentColor, FontSize = CurrentFontSize };
        t.Position = PlaceInView(t.Frame.Size);
        AddElements([t]);
    }

    /// <summary>Whole-pixel position that centers something in the visible area (or the origin of an empty canvas).</summary>
    Point PlaceInView(Size size)
    {
        if (_doc.Elements.Count == 0) return new Point();
        var c = ToDoc(new Point(ActualWidth / 2, ActualHeight / 2));
        return new Point(Math.Round(c.X - size.Width / 2), Math.Round(c.Y - size.Height / 2));
    }

    public void DeleteSelection()
    {
        if (Selection.Count == 0) return;
        Edit(() => _doc.Elements.RemoveAll(Selection.Contains));
        Selection = [];
        Refresh();
    }

    public void SelectAll()
    {
        Tool = Tool.Select;
        Selection = [.. _doc.Elements];
        Refresh();
    }

    public void Nudge(Vector v)
    {
        if (Selection.Count > 0) Edit(() => Selection.ForEach(e => e.MoveBy(v)));
    }

    public void Reorder(bool toFront)
    {
        if (Selection.Count == 0) return;
        Edit(() =>
        {
            var moved = _doc.Elements.Where(Selection.Contains).ToList();
            _doc.Elements.RemoveAll(Selection.Contains);
            _doc.Elements.InsertRange(toFront ? _doc.Elements.Count : 0, moved);
        });
    }

    /// <summary>Applies a style change to the selected elements that support it.</summary>
    public void StyleSelection(Action<Element> apply, Func<Element, bool> supports)
    {
        CommitText();
        var targets = Selection.Where(supports).ToList();
        if (targets.Count > 0) Edit(() => targets.ForEach(apply));
    }

    public void Undo()
    {
        if (_drag != DragKind.None) CancelDrag();
        else if (_doc.CanUndo) Travel(_doc.Undo);
    }

    public void Redo()
    {
        if (_drag == DragKind.None && _doc.CanRedo) Travel(_doc.Redo);
    }

    void Travel(Action step)
    {
        step();
        Reselect();
        Refresh();
    }

    /// <summary>After a restore the element objects are different; find the selected ones again.</summary>
    void Reselect()
    {
        var ids = Selection.Select(e => e.Id).ToHashSet();
        Selection = [.. _doc.Elements.Where(e => ids.Contains(e.Id))];
    }

    /// <summary>Esc: step back from whatever is going on.</summary>
    public void Escape()
    {
        if (IsEditingText) CommitText();
        else if (_drag != DragKind.None) CancelDrag();
        else if (Tool != Tool.Select) Tool = Tool.Select;
        else
        {
            Selection = [];
            Refresh();
        }
    }

    // ---- mouse ----

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (_editor is { IsMouseOver: true } || _drag != DragKind.None) return;
        var p = e.GetPosition(this);
        bool pan = e.ChangedButton == MouseButton.Middle || (e.ChangedButton == MouseButton.Left && Keyboard.IsKeyDown(Key.Space));
        if (!pan && e.ChangedButton != MouseButton.Left) return;

        Focus();
        if (pan)
        {
            _drag = DragKind.Pan;
            _lastScreen = p;
        }
        else
        {
            PointerDown(p, e.ClickCount, Keyboard.Modifiers);
        }
        if (_drag != DragKind.None) CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        PointerMove(e.GetPosition(this), Keyboard.Modifiers);
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (_drag == DragKind.None) return;
        if (e.ChangedButton != MouseButton.Left && !(_drag == DragKind.Pan && e.ChangedButton == MouseButton.Middle)) return;
        PointerUp();
        ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_drag != DragKind.None) PointerUp(); // e.g. Alt+Tab during a drag: keep what was done
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            SetZoom(_zoom * Math.Pow(1.2, e.Delta / 120.0), e.GetPosition(this));
        }
        else
        {
            double d = e.Delta * 0.5;
            SetOffset(_offset + (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? new Vector(d, 0) : new Vector(0, d)));
            Refresh();
        }
        e.Handled = true;
    }

    public void PointerDown(Point screen, int clicks, ModifierKeys mods)
    {
        CommitText();
        _downScreen = _lastScreen = screen;
        _downDoc = ToDoc(screen);
        _pastThreshold = false;
        _moved = new Vector();

        if (Tool == Tool.Select) SelectDown(screen, clicks, mods);
        else if (Tool == Tool.Text)
        {
            if (HitTest(_downDoc) is TextElement t) BeginText(t, false);
            else
            {
                var fresh = new TextElement { Color = CurrentColor, FontSize = CurrentFontSize };
                fresh.Position = new Point(Math.Round(_downDoc.X), Math.Round(_downDoc.Y - fresh.LineHeight / 2));
                BeginText(fresh, true);
            }
        }
        else
        {
            var p = Round(_downDoc);
            _before = _doc.Capture();
            _target = Tool switch
            {
                Tool.Pen => new PenElement { Points = [_downDoc, _downDoc] },
                Tool.Line or Tool.Arrow => new LineElement { Start = p, End = p, IsArrow = Tool == Tool.Arrow },
                _ => new ShapeElement { Box = new Rect(p, p), IsEllipse = Tool == Tool.Ellipse, Fill = CurrentFill }
            };
            _target.Color = CurrentColor;
            _target.Thickness = CurrentThickness;
            _targetOriginal = _target.Clone();
            _doc.Elements.Add(_target);
            _drag = DragKind.Draw;
        }
        Refresh();
    }

    void SelectDown(Point screen, int clicks, ModifierKeys mods)
    {
        int handle = HandleAt(screen);
        if (handle >= 0)
        {
            _before = _doc.Capture();
            _target = Selection[0];
            _targetOriginal = _target.Clone();
            _handle = handle;
            _drag = DragKind.Resize;
            return;
        }

        bool toggle = (mods & (ModifierKeys.Shift | ModifierKeys.Control)) != 0;
        var hit = HitTest(_downDoc);

        // The inside of a selected outline belongs to it, rather than to the screenshot underneath.
        if (!toggle && hit is null or ImageElement)
            hit = Selection.Find(s => s is ShapeElement && s.Frame.Contains(_downDoc)) ?? hit;

        if (hit == null)
        {
            if (!toggle) Selection = [];
            _marquee = new Rect(screen, screen);
            _drag = DragKind.Marquee;
            return;
        }
        if (clicks == 2 && hit is TextElement t)
        {
            BeginText(t, false);
            return;
        }
        if (toggle)
        {
            if (!Selection.Remove(hit)) Selection.Add(hit);
            if (!Selection.Contains(hit)) return;
        }
        else if (!Selection.Contains(hit))
        {
            Selection = [hit];
        }
        _before = _doc.Capture();
        _drag = DragKind.Move;
    }

    public void PointerMove(Point screen, ModifierKeys mods)
    {
        if (_drag == DragKind.None)
        {
            if (Tool == Tool.Select) UpdateHoverCursor(screen);
            return;
        }
        if (_drag == DragKind.Pan)
        {
            SetOffset(_offset + (screen - _lastScreen));
            _lastScreen = screen;
            Refresh();
            return;
        }

        // Ignore jitter, so that a plain click never shifts anything.
        if (!_pastThreshold && (screen - _downScreen).Length < 3) return;
        _pastThreshold = true;

        bool shift = mods.HasFlag(ModifierKeys.Shift);
        var p = ToDoc(screen);
        switch (_drag)
        {
            case DragKind.Move:
                var d = p - _downDoc;
                if (shift) d = Math.Abs(d.X) > Math.Abs(d.Y) ? new Vector(d.X, 0) : new Vector(0, d.Y);
                d = (Vector)Round((Point)d); // whole pixels keep screenshots sharp
                foreach (var e in Selection) e.MoveBy(d - _moved);
                _moved = d;
                break;
            case DragKind.Resize:
                _target!.DragHandle(_targetOriginal!, _handle, Round(p), shift);
                break;
            case DragKind.Draw when _target is PenElement pen:
                if ((ToScreen(pen.Points[^1]) - screen).Length >= 1.5) pen.Points = [.. pen.Points, p];
                break;
            case DragKind.Draw when _target is LineElement line:
                line.DragHandle(_targetOriginal!, 1, Round(p), shift);
                break;
            case DragKind.Draw when _target is ShapeElement shape:
                var end = Round(p);
                if (shift)
                {
                    var v = end - _targetOriginal!.Frame.TopLeft;
                    double side = Math.Max(Math.Abs(v.X), Math.Abs(v.Y));
                    end = _targetOriginal.Frame.TopLeft + new Vector(v.X < 0 ? -side : side, v.Y < 0 ? -side : side);
                }
                shape.Box = new Rect(_targetOriginal!.Frame.TopLeft, end);
                break;
            case DragKind.Marquee:
                _marquee = new Rect(_downScreen, screen);
                break;
        }
        Refresh();
    }

    public void PointerUp()
    {
        var kind = _drag;
        var target = _target;
        var before = _before;
        EndDrag();

        switch (kind)
        {
            case DragKind.Marquee when _pastThreshold:
                Selection = [.. Selection.Union(_doc.Elements.Where(e => _marquee.Contains(ToScreen(e.Frame))))];
                break;
            case DragKind.Move or DragKind.Resize when _pastThreshold:
                _doc.Commit(before!);
                break;
            case DragKind.Draw when !_pastThreshold:
                _doc.Restore(before!);
                Reselect();
                break;
            case DragKind.Draw:
                _doc.Commit(before!);
                // The pen stays active, since handwriting takes many strokes.
                if (target is not PenElement)
                {
                    Tool = Tool.Select;
                    Selection = [target!];
                }
                break;
        }
        _marquee = Rect.Empty;
        Refresh();
    }

    void CancelDrag()
    {
        if (_drag == DragKind.None) return;
        if (_before != null) _doc.Restore(_before);
        EndDrag();
        _marquee = Rect.Empty;
        ReleaseMouseCapture();
        Reselect();
        Refresh();
    }

    void EndDrag()
    {
        _drag = DragKind.None;
        _before = null;
        _target = _targetOriginal = null;
    }

    Element? HitTest(Point doc) => _doc.Elements.FindLast(e => e.HitTest(doc, 4 / Scale));

    int HandleAt(Point screen)
    {
        if (Selection.Count != 1) return -1;
        return Array.FindIndex(Selection[0].Handles, h =>
        {
            var d = ToScreen(h) - screen;
            return Math.Max(Math.Abs(d.X), Math.Abs(d.Y)) <= HandleSize / 2 + 2;
        });
    }

    void UpdateHoverCursor(Point screen)
    {
        int h = HandleAt(screen);
        if (h >= 0)
        {
            int direction = Selection[0] switch { LineElement => -1, TextElement => h * 2 % 4, _ => h % 4 };
            Cursor = direction switch
            {
                0 => Cursors.SizeNWSE, 1 => Cursors.SizeNS, 2 => Cursors.SizeNESW, 3 => Cursors.SizeWE, _ => Cursors.Cross
            };
        }
        else
        {
            Cursor = HitTest(ToDoc(screen)) != null ? Cursors.SizeAll : Cursors.Arrow;
        }
    }

    static Point Round(Point p) => new(Math.Round(p.X), Math.Round(p.Y));

    // ---- text editing ----

    void BeginText(TextElement element, bool isNew)
    {
        _editing = element;
        _editingIsNew = isNew;
        Selection = isNew ? [] : [element];
        _editor = new TextBox
        {
            Text = element.Text,
            AcceptsReturn = true,
            FontFamily = TextElement.Font,
            Foreground = new SolidColorBrush(element.Color),
            CaretBrush = Accent,
            Background = Brushes.Transparent,
            BorderBrush = Accent,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(0),
            MinWidth = 24,
            ContextMenu = null
        };
        _editor.LostKeyboardFocus += (_, _) => CommitText();
        Children.Add(_editor);
        LayoutEditor();
        // Focus once the current mouse click is fully processed.
        var editor = _editor;
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            editor.Focus();
            editor.CaretIndex = editor.Text.Length;
        });
        Refresh();
    }

    void LayoutEditor()
    {
        if (_editor == null) return;
        var p = ToScreen(_editing!.Position);
        _editor.FontSize = _editing.FontSize * Scale;
        SetLeft(_editor, p.X - 3); // border + the TextBox's built-in text margin
        SetTop(_editor, p.Y - 1);
    }

    public void CommitText()
    {
        if (_editor == null) return;
        var (editor, element, isNew) = (_editor, _editing!, _editingIsNew);
        CancelText();

        string text = CleanText(editor.Text);
        if (text != element.Text)
        {
            var before = _doc.Capture();
            element.Text = text;
            if (text.Length == 0) _doc.Elements.Remove(element);
            else if (isNew) _doc.Elements.Add(element);
            _doc.Commit(before);
        }
        _tool = Tool.Select;
        Cursor = Cursors.Arrow;
        Selection = _doc.Elements.Contains(element) ? [element] : [];
        Refresh();
    }

    void CancelText()
    {
        if (_editor == null) return;
        var editor = _editor;
        // Clear the fields first: removing the box raises LostKeyboardFocus.
        _editor = null;
        _editing = null;
        bool hadFocus = editor.IsKeyboardFocusWithin;
        Children.Remove(editor);
        if (hadFocus) Focus();
    }

    /// <summary>Normalizes line breaks and drops characters that cannot be stored in XML.</summary>
    static string CleanText(string s)
    {
        s = s.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\t", "    ");
        s = string.Concat(s.EnumerateRunes().Where(r => r.Value == '\n' || (r.Value >= 0x20 && r.Value is not (0xFFFE or 0xFFFF))));
        return string.IsNullOrWhiteSpace(s) ? "" : s.TrimEnd();
    }

    // ---- drawing ----

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Workspace, null, new Rect(RenderSize));
        RenderOptions.SetBitmapScalingMode(this, _zoom >= 2 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);

        // The white page is exactly what gets exported; it grows and shrinks with the content.
        var page = Renderer.OutputBounds(_doc.Elements);
        if (!page.IsEmpty)
        {
            dc.DrawRectangle(Brushes.White, null, ToScreen(page));
            dc.PushTransform(new MatrixTransform(Scale, 0, 0, Scale, _offset.X, _offset.Y));
            foreach (var e in _doc.Elements)
                if (e != _editing) e.Draw(dc);
            dc.Pop();
        }
        else if (!IsEditingText)
        {
            DrawHint(dc);
        }

        var outline = new Pen(Accent, 1);
        if (!IsEditingText)
        {
            foreach (var e in Selection)
                if (e is not LineElement || Selection.Count > 1) dc.DrawRectangle(null, outline, ToScreen(e.Frame));
            if (Selection.Count == 1 && _drag != DragKind.Draw)
                foreach (var h in Selection[0].Handles)
                {
                    var p = ToScreen(h);
                    dc.DrawRectangle(Brushes.White, outline,
                        new Rect(p.X - HandleSize / 2, p.Y - HandleSize / 2, HandleSize, HandleSize));
                }
        }
        if (_drag == DragKind.Marquee)
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x22, 0x1A, 0x73, 0xE8)), outline, _marquee);
    }

    void DrawHint(DrawingContext dc)
    {
        var ft = new FormattedText("Paste a screenshot with Ctrl+V, drop an image here, or just start drawing",
            CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 16, HintBrush, Dpi)
        {
            MaxTextWidth = Math.Max(100, ActualWidth - 40),
            TextAlignment = TextAlignment.Center
        };
        dc.DrawText(ft, new Point(20, (ActualHeight - ft.Height) / 2));
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        InvalidateVisual();
    }

    static Brush Frozen(Brush b)
    {
        b.Freeze();
        return b;
    }
}
