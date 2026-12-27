namespace ImgAnno;

public enum FillMode { None, Tint, White, Solid }

/// <summary>Anything on the canvas. Coordinates are canvas units: 1 unit = 1 exported pixel.</summary>
public abstract class Element
{
    static int _lastId;

    /// <summary>Stable across Clone(), so the selection survives undo/redo.</summary>
    public int Id { get; private set; } = ++_lastId;

    public Color Color { get; set; } = Colors.Red;
    public double Thickness { get; set; } = 3;
    public FillMode Fill { get; set; }

    /// <summary>Logical box, without stroke width.</summary>
    public abstract Rect Frame { get; }

    /// <summary>Everything the element paints; determines the exported area.</summary>
    public virtual Rect VisualBounds => Rect.Inflate(Frame, Thickness / 2, Thickness / 2);

    public abstract Point[] Handles { get; }
    public abstract void Draw(DrawingContext dc);
    public abstract bool HitTest(Point p, double tolerance);
    public abstract void MoveBy(Vector v);

    /// <summary>Resize so that handle <paramref name="handle"/> of <paramref name="original"/> lands on <paramref name="p"/>.</summary>
    public abstract void DragHandle(Element original, int handle, Point p, bool shift);

    // Fields are values or immutable references, so a shallow copy is a full copy.
    public Element Clone() => (Element)MemberwiseClone();

    public Element CloneAsNew()
    {
        var copy = Clone();
        copy.Id = ++_lastId;
        return copy;
    }

    public Brush? FillBrush => Fill switch
    {
        FillMode.Tint => new SolidColorBrush(Color) { Opacity = 0.25 },
        FillMode.White => Brushes.White,
        FillMode.Solid => new SolidColorBrush(Color),
        _ => null
    };

    protected Pen MakePen(double extraWidth = 0) => new(new SolidColorBrush(Color), Thickness + extraWidth)
    {
        StartLineCap = PenLineCap.Round,
        EndLineCap = PenLineCap.Round,
        LineJoin = PenLineJoin.Round
    };
}

/// <summary>Element resized through the 8 handles around its frame (clockwise from top-left).</summary>
public abstract class FramedElement : Element
{
    public override Point[] Handles
    {
        get
        {
            var f = Frame;
            double cx = f.X + f.Width / 2, cy = f.Y + f.Height / 2;
            return
            [
                f.TopLeft, new(cx, f.Top), f.TopRight, new(f.Right, cy),
                f.BottomRight, new(cx, f.Bottom), f.BottomLeft, new(f.Left, cy)
            ];
        }
    }

    public override void DragHandle(Element original, int handle, Point p, bool shift) =>
        FitTo(original, ResizeRect(original.Frame, handle, p, shift));

    protected abstract void FitTo(Element original, Rect frame);

    protected static Rect ResizeRect(Rect f, int handle, Point p, bool keepAspect)
    {
        double l = f.Left, t = f.Top, r = f.Right, b = f.Bottom;
        bool left = handle is 0 or 6 or 7, right = handle is 2 or 3 or 4;
        bool top = handle is 0 or 1 or 2, bottom = handle is 4 or 5 or 6;

        if (keepAspect && handle % 2 == 0 && f.Width > 0 && f.Height > 0)
        {
            var anchor = new Point(left ? r : l, top ? b : t);
            double scale = Math.Max(Math.Abs(p.X - anchor.X) / f.Width, Math.Abs(p.Y - anchor.Y) / f.Height);
            p = new Point(
                anchor.X + (p.X < anchor.X ? -1 : 1) * f.Width * scale,
                anchor.Y + (p.Y < anchor.Y ? -1 : 1) * f.Height * scale);
        }

        if (left) l = p.X;
        if (right) r = p.X;
        if (top) t = p.Y;
        if (bottom) b = p.Y;
        var result = new Rect(new Point(l, t), new Point(r, b));
        result.Width = Math.Max(1, result.Width);
        result.Height = Math.Max(1, result.Height);
        return result;
    }
}

public abstract class BoxElement : FramedElement
{
    public Rect Box { get; set; }
    public override Rect Frame => Box;
    public override void MoveBy(Vector v) => Box = Rect.Offset(Box, v);
    protected override void FitTo(Element original, Rect frame) => Box = frame;
}

/// <summary>Rectangle or ellipse.</summary>
public sealed class ShapeElement : BoxElement
{
    public bool IsEllipse { get; init; }

    Geometry Outline => IsEllipse ? new EllipseGeometry(Box) : new RectangleGeometry(Box);

    Pen OutlinePen(double extra = 0)
    {
        var pen = MakePen(extra);
        pen.LineJoin = PenLineJoin.Miter;
        return pen;
    }

    public override void Draw(DrawingContext dc) => dc.DrawGeometry(FillBrush, OutlinePen(), Outline);

    public override bool HitTest(Point p, double tolerance)
    {
        var g = Outline;
        return g.StrokeContains(OutlinePen(2 * tolerance), p) || (Fill != FillMode.None && g.FillContains(p));
    }
}

public sealed class ImageElement : BoxElement
{
    public required ImageData Data { get; init; }
    public override Rect VisualBounds => Box;
    public override void Draw(DrawingContext dc) => dc.DrawImage(Data.Bitmap, Box);
    public override bool HitTest(Point p, double tolerance) => Box.Contains(p);

    // Screenshots should not get distorted by accident: corners keep the proportions unless Shift is held.
    public override void DragHandle(Element original, int handle, Point p, bool shift) =>
        base.DragHandle(original, handle, p, !shift);
}

/// <summary>Straight line, optionally with an arrowhead at <see cref="End"/>.</summary>
public sealed class LineElement : Element
{
    public Point Start { get; set; }
    public Point End { get; set; }
    public bool IsArrow { get; init; }

    public override Rect Frame => new(Start, End);
    public override Point[] Handles => [Start, End];

    public override Rect VisualBounds
    {
        get
        {
            var r = Frame;
            if (IsArrow)
            {
                var (_, a, b) = Head();
                r.Union(a);
                r.Union(b);
            }
            return Rect.Inflate(r, Thickness / 2, Thickness / 2);
        }
    }

    (Point Base, Point A, Point B) Head()
    {
        var d = Start - End;
        if (d.Length < 0.001) return (End, End, End);
        double length = Math.Min(d.Length, Math.Max(10, Thickness * 4));
        d.Normalize();
        var basePoint = End + d * length;
        var side = new Vector(-d.Y, d.X) * length * 0.5;
        return (basePoint, basePoint + side, basePoint - side);
    }

    /// <summary>Path data, valid both as SVG and as WPF geometry. Used for arrows.</summary>
    public string PathData
    {
        get
        {
            var (c, a, b) = Head();
            return $"M{Num.Pt(Start)} L{Num.Pt(c)} M{Num.Pt(End)} L{Num.Pt(a)} L{Num.Pt(b)} Z";
        }
    }

    Geometry Shape => IsArrow ? Geometry.Parse(PathData) : new LineGeometry(Start, End);

    public override void Draw(DrawingContext dc) =>
        dc.DrawGeometry(IsArrow ? new SolidColorBrush(Color) : null, MakePen(), Shape);

    public override bool HitTest(Point p, double tolerance) => Shape.StrokeContains(MakePen(2 * tolerance), p);

    public override void MoveBy(Vector v)
    {
        Start += v;
        End += v;
    }

    public override void DragHandle(Element original, int handle, Point p, bool shift)
    {
        if (handle == 0) Start = shift ? SnapAngle(End, p) : p;
        else End = shift ? SnapAngle(Start, p) : p;
    }

    /// <summary>Snaps the direction from <paramref name="from"/> to <paramref name="to"/> to multiples of 45 degrees.</summary>
    static Point SnapAngle(Point from, Point to)
    {
        var d = to - from;
        double angle = Math.Round(Math.Atan2(d.Y, d.X) / (Math.PI / 4)) * (Math.PI / 4);
        return from + new Vector(Math.Cos(angle), Math.Sin(angle)) * d.Length;
    }
}

/// <summary>Freehand stroke.</summary>
public sealed class PenElement : FramedElement
{
    /// <summary>Never mutated in place; always replaced.</summary>
    public required Point[] Points { get; set; }

    public override Rect Frame
    {
        get
        {
            var r = Rect.Empty;
            foreach (var p in Points) r.Union(p);
            return r;
        }
    }

    Geometry Stroke
    {
        get
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(Points[0], false, false);
                c.PolyLineTo(Points[1..], true, true);
            }
            return g;
        }
    }

    public override void Draw(DrawingContext dc) => dc.DrawGeometry(null, MakePen(), Stroke);
    public override bool HitTest(Point p, double tolerance) => Stroke.StrokeContains(MakePen(2 * tolerance), p);
    public override void MoveBy(Vector v) => Points = [.. Points.Select(p => p + v)];

    protected override void FitTo(Element original, Rect to)
    {
        var from = original.Frame;
        double sx = from.Width > 0 ? to.Width / from.Width : 1;
        double sy = from.Height > 0 ? to.Height / from.Height : 1;
        Points = [.. ((PenElement)original).Points.Select(p =>
            new Point(to.X + (p.X - from.X) * sx, to.Y + (p.Y - from.Y) * sy))];
    }
}

public sealed class TextElement : FramedElement
{
    public static readonly FontFamily Font = new("Segoe UI");
    static readonly Typeface Face = new(Font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    public Point Position { get; set; }
    public string Text { get; set; } = "";
    public double FontSize { get; set; } = 20;

    public string[] Lines => Text.Split('\n');
    public double LineHeight => FontSize * Font.LineSpacing;

    /// <summary>Distance from the top of the first line to its baseline (SVG positions text by baseline).</summary>
    public double Baseline => Format("X").Baseline;

    FormattedText Format(string line) =>
        new(line, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, FontSize, new SolidColorBrush(Color), 1.0);

    public override Rect Frame
    {
        get
        {
            var lines = Lines;
            return new Rect(Position, new Size(
                Math.Max(1, lines.Max(l => Format(l).WidthIncludingTrailingWhitespace)),
                lines.Length * LineHeight));
        }
    }

    public override Rect VisualBounds => Rect.Inflate(Frame, 1, 0);

    public override Point[] Handles
    {
        get
        {
            var f = Frame;
            return [f.TopLeft, f.TopRight, f.BottomRight, f.BottomLeft];
        }
    }

    public override void Draw(DrawingContext dc)
    {
        double baseline = Baseline, y = Position.Y;
        foreach (var line in Lines)
        {
            // Align on the baseline: a fallback font (emoji, CJK) may have a different ascent.
            var ft = Format(line);
            dc.DrawText(ft, new Point(Position.X, y + baseline - ft.Baseline));
            y += LineHeight;
        }
    }

    public override bool HitTest(Point p, double tolerance) => Rect.Inflate(Frame, tolerance, tolerance).Contains(p);
    public override void MoveBy(Vector v) => Position += v;

    /// <summary>Resizing text changes its font size and keeps the opposite corner in place.</summary>
    public override void DragHandle(Element original, int handle, Point p, bool shift)
    {
        var from = original.Frame;
        var to = ResizeRect(from, handle * 2, p, true);
        FontSize = Math.Round(Math.Clamp(((TextElement)original).FontSize * to.Height / from.Height, 6, 500), 1);
        var size = Frame.Size;
        Position = new Point(
            handle is 0 or 3 ? from.Right - size.Width : from.Left,
            handle is 0 or 1 ? from.Bottom - size.Height : from.Top);
    }

    protected override void FitTo(Element original, Rect frame) => throw new NotSupportedException();
}

/// <summary>Culture-independent number formatting for SVG.</summary>
public static class Num
{
    public static string S(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
    public static string Pt(Point p) => $"{S(p.X)},{S(p.Y)}";
    public static double Parse(string s) => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
}
