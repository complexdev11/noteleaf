using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Media;

[Flags]
public enum ObjectFilter { Ink = 1, Highlight = 2, Image = 4, Shape = 8, Text = 16, All = 31 }
public enum SelectionStyle { Freehand, Rectangle, Object }

public abstract class ObjectPlacement
{
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public int Layer { get; set; }
    public string Group { get; set; }
    public bool Locked { get; set; }
    public double M11 { get; set; }
    public double M12 { get; set; }
    public double M21 { get; set; }
    public double M22 { get; set; }

    public ObjectPlacement() { M11 = M22 = 1; }

    internal Matrix Matrix
    {
        get { return new Matrix(M11, M12, M21, M22, X, Y); }
        set { M11 = value.M11; M12 = value.M12; M21 = value.M21; M22 = value.M22; X = value.OffsetX; Y = value.OffsetY; }
    }
}

public sealed class PageText : ObjectPlacement
{
    public string Text { get; set; }
    public string Color { get; set; }
    public double FontSize { get; set; }
    public PageText() { Color = "#27253C"; FontSize = 24; }
    internal PageText Copy() { return (PageText)MemberwiseClone(); }
}

// Retain the native Stroke API for the pen and eraser. Completed objects draw in the shared page stack.
internal sealed class PageStroke : Stroke
{
    internal PageStroke(Stroke source) : base(source.StylusPoints.Clone(), source.DrawingAttributes.Clone())
    {
        foreach (Guid key in source.GetPropertyDataIds()) AddPropertyData(key, source.GetPropertyData(key));
    }

    protected override void DrawCore(DrawingContext context, DrawingAttributes attributes) { }
}

internal sealed class PageItem
{
    private static readonly Guid LayerProperty = new Guid("42e1d83d-a602-4c18-b080-481452bb923e");
    private static readonly Guid GroupProperty = new Guid("a268d90e-456e-43cc-8277-941ec03d154e");
    private static readonly Guid LockProperty = new Guid("ab17a5d6-b96a-44ae-b32f-2279e824f7e8");
    private static readonly Guid ShapeProperty = new Guid("ea153f68-7129-4a16-ab23-6627c5734364");
    private static readonly Typeface TextFont = new Typeface("Segoe UI");
    internal readonly Stroke Stroke;
    internal readonly FrameworkElement Element;
    internal object Key { get { return (object)Stroke ?? Element; } }
    internal ObjectPlacement Placement { get { return Element == null ? null : (ObjectPlacement)Element.Tag; } }

    internal PageItem(Stroke stroke) { Stroke = stroke; }
    internal PageItem(FrameworkElement element) { Element = element; }

    internal ObjectFilter Kind
    {
        get
        {
            if (Stroke == null) return Element is Image ? ObjectFilter.Image : ObjectFilter.Text;
            if (Stroke.ContainsPropertyData(ShapeProperty)) return ObjectFilter.Shape;
            return PenStyles.IsHighlighter(Stroke.DrawingAttributes) ? ObjectFilter.Highlight : ObjectFilter.Ink;
        }
    }

    internal int Layer
    {
        get { return Stroke == null ? Placement.Layer : (Stroke.ContainsPropertyData(LayerProperty) ? (int)Stroke.GetPropertyData(LayerProperty) : 1); }
        set { if (Stroke == null) Placement.Layer = value; else Stroke.AddPropertyData(LayerProperty, value); }
    }

    internal string Group
    {
        get { return Stroke == null ? Placement.Group : (Stroke.ContainsPropertyData(GroupProperty) ? (string)Stroke.GetPropertyData(GroupProperty) : null); }
        set
        {
            if (Stroke == null) Placement.Group = value;
            else if (!string.IsNullOrEmpty(value)) Stroke.AddPropertyData(GroupProperty, value);
            else if (Stroke.ContainsPropertyData(GroupProperty)) Stroke.RemovePropertyData(GroupProperty);
        }
    }

    internal bool Locked
    {
        get { return Stroke == null ? Placement.Locked : Stroke.ContainsPropertyData(LockProperty); }
        set
        {
            if (Stroke == null) Placement.Locked = value;
            else if (value) Stroke.AddPropertyData(LockProperty, 1);
            else if (Stroke.ContainsPropertyData(LockProperty)) Stroke.RemovePropertyData(LockProperty);
        }
    }

    internal static void MarkShape(Stroke stroke, string shape) { stroke.AddPropertyData(ShapeProperty, shape); }

    internal static void CopyObjectTags(Stroke from, Stroke to)
    {
        foreach (var tag in new[] { LayerProperty, GroupProperty, LockProperty, ShapeProperty })
            if (from.ContainsPropertyData(tag)) to.AddPropertyData(tag, from.GetPropertyData(tag));
    }

    internal Rect LocalRectangle
    {
        get { return new Rect(0, 0, Element.Width, Element.Height); }
    }

    internal Matrix Transform
    {
        get
        {
            var matrix = Element.RenderTransform.Value;
            matrix.Translate(InkCanvas.GetLeft(Element), InkCanvas.GetTop(Element));
            return matrix;
        }
        set
        {
            var placement = Placement;
            placement.Matrix = value;
            InkCanvas.SetLeft(Element, value.OffsetX);
            InkCanvas.SetTop(Element, value.OffsetY);
            value.OffsetX = value.OffsetY = 0;
            Element.RenderTransform = new MatrixTransform(value);
        }
    }

    internal Rect Bounds { get { return Stroke == null ? new MatrixTransform(Transform).TransformBounds(LocalRectangle) : Stroke.GetBounds(); } }

    internal Point[] Outline()
    {
        var bounds = Stroke == null ? LocalRectangle : Stroke.GetBounds();
        var corners = new[] { bounds.TopLeft, bounds.TopRight, bounds.BottomRight, bounds.BottomLeft };
        if (Stroke != null) return corners;
        var matrix = Transform;
        return corners.Select(point => matrix.Transform(point)).ToArray();
    }

    internal bool Hit(Point point, double radius)
    {
        if (Stroke != null) return Stroke.HitTest(point, radius * 2);
        var matrix = Transform;
        if (!matrix.HasInverse) return false;
        matrix.Invert();
        return LocalRectangle.Contains(matrix.Transform(point));
    }

    internal bool InSelection(List<Point> path, Geometry region)
    {
        if (!Bounds.IntersectsWith(region.Bounds)) return false;
        if (Stroke != null) return Stroke.HitTest(path, 55);
        var geometry = Polygon(Outline(), true);
        return Geometry.Combine(geometry, region, GeometryCombineMode.Intersect, null).GetArea() >= geometry.GetArea() * .48;
    }

    internal static StreamGeometry Polygon(IEnumerable<Point> contour, bool closed)
    {
        var line = new StreamGeometry();
        var points = contour.ToArray();
        if (points.Length == 0) return line;
        using (var context = line.Open())
        {
            context.BeginFigure(points[0], closed, closed);
            context.PolyLineTo(points.Skip(1).ToArray(), true, false);
        }
        line.Freeze();
        return line;
    }

    internal Picture PictureCopy()
    {
        var data = ((Picture)Placement).Copy();
        data.Width = Element.Width;
        data.Height = Element.Height;
        data.Matrix = Transform;
        return data;
    }

    internal PageText TextCopy()
    {
        var data = ((PageText)Placement).Copy();
        data.Width = Element.Width;
        data.Height = Element.Height;
        data.Matrix = Transform;
        return data;
    }

    internal static FormattedText FormatText(PageText data, Brush brush)
    {
        var text = new FormattedText(data.Text ?? "", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            TextFont, Math.Max(8, Math.Min(144, data.FontSize)), brush, 1);
        text.MaxTextWidth = Math.Max(1, data.Width);
        return text;
    }

    internal Color DisplayColor(string tone)
    {
        if (Stroke == null)
            return PaperAppearance.DisplayInk((Color)ColorConverter.ConvertFromString(((PageText)Placement).Color), tone, false);
        var attributes = Stroke.DrawingAttributes;
        var color = PaperAppearance.DisplayInk(attributes.Color, tone, PenStyles.IsHighlighter(attributes));
        if (attributes.IsHighlighter) color.A = 128;
        return color;
    }

    internal Geometry VectorGeometry()
    {
        if (Stroke != null) return Stroke.GetGeometry();
        var glyphs = FormatText((PageText)Placement, Brushes.Black).BuildGeometry(new Point());
        var combined = new GeometryGroup { Transform = new MatrixTransform(Transform) };
        combined.Children.Add(glyphs);
        return combined;
    }

    internal void Draw(DrawingContext context, string tone)
    {
        var image = Element as Image;
        if (image != null)
        {
            context.PushTransform(new MatrixTransform(Transform));
            context.DrawImage(image.Source, LocalRectangle);
            context.Pop();
        }
        else context.DrawGeometry(new SolidColorBrush(DisplayColor(tone)), null, VectorGeometry());
    }
}

internal sealed class PageArt : FrameworkElement
{
    private const int TileSize = 512;
    private sealed class Entry
    {
        internal DrawingGroup Art;
        internal DrawingGroup Content;
        internal Rect Bounds;
        internal int Order;
        internal object Key;
        internal PageItem Item;
    }

    private readonly DrawingGroup stack = new DrawingGroup();
    private readonly Dictionary<object, Entry> drawings = new Dictionary<object, Entry>();
    private readonly Dictionary<long, List<Entry>> tiles = new Dictionary<long, List<Entry>>();
    private readonly List<Entry> wideItems = new List<Entry>();
    private readonly HashSet<Entry> shown = new HashSet<Entry>();
    private Rect viewport = Rect.Empty;
    private Rect covered = Rect.Empty;
    private Geometry overview;
    private Rect overviewPaper;
    private int nextOrder;
    internal Rect OccupiedBounds { get; private set; }

    internal PageArt() { IsHitTestVisible = false; ClipToBounds = true; OccupiedBounds = Rect.Empty; }
    internal int VisibleDrawingCount { get { return stack.Children.Count; } }

    internal PageItem Find(object key)
    {
        Entry entry;
        return drawings.TryGetValue(key, out entry) ? entry.Item : null;
    }

    internal void Rebuild(IEnumerable<PageItem> items, string tone)
    {
        Build(items, tone, false);
    }

    internal void ReconcileErasure(IEnumerable<PageItem> items, string tone)
    {
        Build(items, tone, true);
    }

    private void Build(IEnumerable<PageItem> items, string tone, bool reuse)
    {
        var old = reuse ? new Dictionary<object, Entry>(drawings) : null;
        stack.Children.Clear();
        shown.Clear();
        previews.Clear();
        drawings.Clear();
        tiles.Clear();
        wideItems.Clear();
        overview = null;
        nextOrder = 0;
        OccupiedBounds = Rect.Empty;
        foreach (var item in items)
        {
            Entry entry;
            if (old == null || !old.TryGetValue(item.Key, out entry)) entry = CreateEntry(item, tone);
            Index(entry);
        }
        covered = Rect.Empty;
        ShowRegion(viewport);
    }

    private static Entry CreateEntry(PageItem item, string tone)
    {
        var drawing = new DrawingGroup();
        using (var context = drawing.Open()) item.Draw(context, tone);
        drawing.Freeze();
        var wrapper = new DrawingGroup();
        wrapper.Children.Add(drawing);
        return new Entry { Key = item.Key, Bounds = drawing.Bounds, Art = wrapper, Content = drawing, Item = item };
    }

    private static int Tile(double coordinate) { return (int)Math.Floor(coordinate / TileSize); }

    private static long TileKey(int x, int y) { return ((long)x << 32) | (uint)y; }

    private static double TileCount(Rect bounds)
    {
        return (Tile(bounds.Right) - (double)Tile(bounds.Left) + 1) * (Tile(bounds.Bottom) - (double)Tile(bounds.Top) + 1);
    }

    private void Index(Entry entry)
    {
        entry.Order = nextOrder++;
        drawings.Add(entry.Key, entry);
        var bounds = entry.Bounds;
        if (bounds.IsEmpty) return;
        OccupiedBounds = Rect.Union(OccupiedBounds, bounds);
        if (TileCount(bounds) > 128)
        {
            wideItems.Add(entry);
            return;
        }
        for (int x = Tile(bounds.Left); x <= Tile(bounds.Right); x++)
            for (int y = Tile(bounds.Top); y <= Tile(bounds.Bottom); y++)
            {
                long key = TileKey(x, y);
                List<Entry> bucket;
                if (!tiles.TryGetValue(key, out bucket)) tiles.Add(key, bucket = new List<Entry>());
                bucket.Add(entry);
            }
    }

    internal void Append(PageItem item, string tone)
    {
        if (drawings.ContainsKey(item.Key)) return;
        var entry = CreateEntry(item, tone);
        Index(entry);
        overview = null;
        if (!covered.IsEmpty && covered.IntersectsWith(entry.Bounds))
        {
            shown.Add(entry);
            stack.Children.Add(entry.Art);
        }
    }

    internal Drawing[] Snapshot(Rect region)
    {
        IEnumerable<Entry> entries = !covered.IsEmpty && covered.Contains(region) ? shown : (IEnumerable<Entry>)drawings.Values;
        return entries.Where(entry => entry.Bounds.IntersectsWith(region)).OrderBy(entry => entry.Order)
            .Select(entry => (Drawing)entry.Content).ToArray();
    }

    internal void ShowRegion(Rect region)
    {
        viewport = region;
        if (region.IsEmpty) return;
        if (!covered.IsEmpty && covered.Contains(region)) return;
        covered = region;
        covered.Inflate(Math.Min(900, region.Width / 2), Math.Min(900, region.Height / 2));
        shown.Clear();
        if (TileCount(covered) > Math.Max(64, tiles.Count * 2.0))
        {
            foreach (var entry in drawings.Values) Include(entry);
        }
        else
        {
            foreach (var entry in wideItems) Include(entry);
            for (int x = Tile(covered.Left); x <= Tile(covered.Right); x++)
                for (int y = Tile(covered.Top); y <= Tile(covered.Bottom); y++)
                {
                    List<Entry> bucket;
                    if (tiles.TryGetValue(TileKey(x, y), out bucket))
                        foreach (var entry in bucket) Include(entry);
                }
        }
        // Keep an in-progress selection transform visible across viewport changes.
        foreach (var entry in previews) shown.Add(entry);
        UpdateStack();
    }

    private void Include(Entry entry)
    {
        if (!entry.Bounds.IsEmpty && entry.Bounds.IntersectsWith(covered)) shown.Add(entry);
    }

    private void UpdateStack()
    {
        stack.Children.Clear();
        foreach (var entry in shown.OrderBy(entry => entry.Order)) stack.Children.Add(entry.Art);
    }

    private readonly HashSet<Entry> previews = new HashSet<Entry>();

    internal void Preview(IEnumerable<PageItem> items, Matrix matrix)
    {
        bool changed = false;
        foreach (var item in items)
        {
            Entry entry;
            if (!drawings.TryGetValue(item.Key, out entry)) continue;
            entry.Art.Transform = matrix.IsIdentity ? Transform.Identity : new MatrixTransform(matrix);
            if (matrix.IsIdentity)
            {
                previews.Remove(entry);
                if (covered.IsEmpty || !entry.Bounds.IntersectsWith(covered)) changed |= shown.Remove(entry);
            }
            else
            {
                previews.Add(entry);
                changed |= shown.Add(entry);
            }
        }
        if (changed) UpdateStack();
    }

    internal void DrawOverview(DrawingContext context, Rect paper, double scale, Brush brush)
    {
        if (overview == null || overviewPaper != paper)
        {
            var geometry = new StreamGeometry();
            using (var path = geometry.Open())
            {
                int stride = Math.Max(1, drawings.Count / 800);
                int ordinal = 0;
                foreach (var entry in drawings.Values)
                {
                    var bounds = entry.Bounds;
                    if (bounds.IsEmpty || ordinal++ % stride != 0) continue;
                    double x = paper.X + bounds.X * scale, y = paper.Y + bounds.Y * scale;
                    double right = x + Math.Max(1, bounds.Width * scale), bottom = y + Math.Max(1, bounds.Height * scale);
                    path.BeginFigure(new Point(x, y), true, true);
                    path.LineTo(new Point(right, y), false, false);
                    path.LineTo(new Point(right, bottom), false, false);
                    path.LineTo(new Point(x, bottom), false, false);
                }
            }
            geometry.FillRule = FillRule.Nonzero;
            geometry.Freeze();
            overview = geometry;
            overviewPaper = paper;
        }
        context.DrawGeometry(brush, null, overview);
    }

    protected override void OnRender(DrawingContext drawing)
    {
        drawing.DrawDrawing(stack);
    }
}
