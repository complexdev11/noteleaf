using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Media;

public enum SheetMode { Fixed, Continuous, InfiniteVertical, InfiniteCanvas }

public sealed class PaperInsets
{
    public double Left { get; set; }
    public double Top { get; set; }
    public double Right { get; set; }
    public double Bottom { get; set; }

    internal PaperInsets Copy() { return (PaperInsets)MemberwiseClone(); }

    internal Thickness Limited(Size size, double minimumBottom = 0)
    {
        double horizontal = Math.Max(0, (size.Width - 1) * .42);
        double vertical = Math.Max(0, (size.Height - 1) * .42);
        return new Thickness(PaperRenderer.Clamp(Left, 0, horizontal), PaperRenderer.Clamp(Top, 0, vertical),
            PaperRenderer.Clamp(Right, 0, horizontal), PaperRenderer.Clamp(Bottom, minimumBottom, Math.Max(minimumBottom, vertical)));
    }
}

public sealed class DocumentPaper
{
    public string Template { get; set; }
    public string Color { get; set; }
    public string GridColor { get; set; }
    public double Spacing { get; set; }
    public double Opacity { get; set; }
    public double Thickness { get; set; }
    public PaperInsets Margins { get; set; }
    public SheetMode Mode { get; set; }

    public DocumentPaper()
    {
        Template = "Ruled"; Color = "Cream"; Spacing = 31; Opacity = .7; Thickness = 1;
        Mode = SheetMode.Continuous; Margins = new PaperInsets();
    }

    internal DocumentPaper Copy()
    {
        var copy = (DocumentPaper)MemberwiseClone();
        copy.Margins = (Margins ?? new PaperInsets()).Copy();
        return copy;
    }
}

internal sealed class PaperTemplate
{
    internal readonly string Name;
    internal readonly double Spacing;
    private PaperTemplate(string name, double spacing) { Name = name; Spacing = spacing; }

    internal static readonly PaperTemplate[] All =
    {
        new PaperTemplate("Blank", 31), new PaperTemplate("Ruled", 31), new PaperTemplate("Narrow ruled", 23),
        new PaperTemplate("Wide ruled", 41), new PaperTemplate("Square grid", 24), new PaperTemplate("Dot grid", 23),
        new PaperTemplate("Graph", 16), new PaperTemplate("Engineering grid", 18), new PaperTemplate("Isometric grid", 28),
        new PaperTemplate("Cornell notes", 31)
    };

    internal static PaperTemplate Find(string name)
    {
        if (name == "Plain") return All[0];
        return All.FirstOrDefault(item => item.Name == name) ?? All[1];
    }
}

internal struct PaperRule
{
    internal Point Start;
    internal Point End;
    internal Color Color;
    internal double Width;
    internal bool Dot;
}

internal static class PaperRenderer
{
    internal static double Clamp(double value, double minimum, double maximum)
    {
        return double.IsNaN(value) ? minimum : Math.Max(minimum, Math.Min(maximum, value));
    }

    private static PaperRule Line(double x, double y, double endX, double endY, Color color, double width)
    {
        return new PaperRule { Start = new Point(x, y), End = new Point(endX, endY), Color = color, Width = width };
    }

    internal static IEnumerable<PaperRule> Rules(DocumentPaper paper, Rect sheet, Rect region)
    {
        if (paper.Template == "Blank" || paper.Opacity <= 0 || sheet.IsEmpty || region.IsEmpty) yield break;
        var margins = (paper.Margins ?? new PaperInsets()).Limited(sheet.Size);
        var frame = new Rect(sheet.X + margins.Left, sheet.Y + margins.Top,
            Math.Max(.01, sheet.Width - margins.Left - margins.Right), Math.Max(.01, sheet.Height - margins.Top - margins.Bottom));
        var seen = Rect.Intersect(frame, region);
        if (seen.IsEmpty) yield break;
        double spacing = Clamp(paper.Spacing, 8, 120);
        double width = Clamp(paper.Thickness, .25, 6);
        string pattern = paper.Template;
        var background = PaperAppearance.Background(paper.Color);
        Color source;
        if (!AppearanceMath.TryColor(paper.GridColor, out source))
            source = PaperAppearance.IsDark(background) ? Color.FromRgb(108, 121, 142) : Color.FromRgb(154, 175, 208);
        double opacity = Clamp(paper.Opacity, 0, 1);
        var normal = AppearanceMath.Mix(background, source, opacity);
        var bold = AppearanceMath.Mix(background, source, Math.Min(1, opacity * 1.35));
        bool major = pattern == "Graph" || pattern == "Engineering grid";
        bool grid = major || pattern == "Square grid";
        if (pattern == "Engineering grid" || pattern == "Cornell notes")
        {
            double x = frame.Left + Math.Min(24, frame.Width * .06);
            double y = frame.Top + Math.Min(22, frame.Height * .04);
            double right = frame.Right - Math.Min(24, frame.Width * .06);
            double bottom = frame.Bottom - Math.Min(22, frame.Height * .04);
            double header = y + Math.Min(52, (bottom - y) * .17);
            double summary = bottom - Math.Min(104, (bottom - y) * .22);
            yield return Line(x, y, right, y, bold, width * 1.55);
            yield return Line(x, y, x, bottom, bold, width * 1.55);
            yield return Line(right, y, right, bottom, bold, width * 1.55);
            yield return Line(x, bottom, right, bottom, bold, width * 1.55);
            yield return Line(x, header, right, header, bold, width * 1.55);
            if (pattern == "Cornell notes")
            {
                double cue = x + (right - x) * .28;
                yield return Line(x, summary, right, summary, bold, width * 1.55);
                yield return Line(cue, header, cue, summary, bold, width * 1.55);
                frame = new Rect(cue, header, right - cue, summary - header);
            }
            else frame = new Rect(x, header, right - x, bottom - header);
            seen = Rect.Intersect(frame, region);
            if (seen.IsEmpty) yield break;
        }

        double yOrigin = frame.Top + (pattern == "Dot grid" ? spacing * .5 : spacing);
        double xOrigin = frame.Left + (pattern == "Dot grid" ? spacing * .5 : spacing);
        for (int i = FirstIndex(seen.Top, yOrigin, spacing); yOrigin + i * spacing < seen.Bottom + width; i++)
        {
            double y = yOrigin + i * spacing;
            if (y >= frame.Bottom) break;
            if (pattern == "Dot grid")
            {
                for (int j = FirstIndex(seen.Left, xOrigin, spacing); xOrigin + j * spacing < seen.Right + width; j++)
                {
                    double x = xOrigin + j * spacing;
                    if (x >= frame.Right) break;
                    yield return new PaperRule { Start = new Point(x, y), Dot = true, Color = bold, Width = width * 1.9 };
                }
            }
            else
            {
                bool axis = major && (i + 1) % 5 == 0;
                yield return Line(seen.Left, y, seen.Right, y, axis ? bold : normal, width * (axis ? 1.55 : 1));
            }
        }
        if (grid)
        {
            for (int i = FirstIndex(seen.Left, xOrigin, spacing); xOrigin + i * spacing < seen.Right + width; i++)
            {
                double x = xOrigin + i * spacing;
                if (x >= frame.Right) break;
                bool axis = major && (i + 1) % 5 == 0;
                yield return Line(x, seen.Top, x, seen.Bottom, axis ? bold : normal, width * (axis ? 1.55 : 1));
            }
        }
        if (pattern == "Isometric grid")
        {
            foreach (double slope in new[] { Math.Sqrt(3), -Math.Sqrt(3) })
            {
                double near = slope > 0 ? seen.Right : seen.Left;
                double far = slope > 0 ? seen.Left : seen.Right;
                double first = frame.Top + Math.Floor((seen.Top - frame.Top - slope * (near - frame.Left)) / spacing) * spacing;
                double end = seen.Bottom - slope * (far - frame.Left);
                for (double intercept = first; intercept <= end + width; intercept += spacing)
                {
                    double leftY = intercept + slope * (seen.Left - frame.Left);
                    double minX = seen.Left + ((slope > 0 ? seen.Top : seen.Bottom) - leftY) / slope;
                    double maxX = seen.Left + ((slope > 0 ? seen.Bottom : seen.Top) - leftY) / slope;
                    double startX = Math.Max(seen.Left, minX);
                    double endX = Math.Min(seen.Right, maxX);
                    if (startX < endX)
                        yield return Line(startX, leftY + slope * (startX - seen.Left), endX, leftY + slope * (endX - seen.Left), normal, width);
                }
            }
        }
    }

    private static int FirstIndex(double visible, double origin, double spacing)
    {
        return Math.Max(0, (int)Math.Floor((visible - origin) / spacing));
    }

    internal static void Draw(DrawingContext drawing, DocumentPaper paper, Rect region, SheetLayout layout, bool ruling)
    {
        if (region.IsEmpty) return;
        drawing.DrawRectangle(new SolidColorBrush(PaperAppearance.Background(paper.Color)), null, region);
        if (!ruling) return;
        if (layout == null) DrawSheet(drawing, paper, region, region);
        else foreach (int index in layout.InRegion(region)) DrawSheet(drawing, paper, layout.Sheet(index), region);
    }

    internal static void DrawSheet(DrawingContext drawing, DocumentPaper paper, Rect sheet, Rect region)
    {
        var area = Rect.Intersect(sheet, region);
        if (area.IsEmpty || area.Width <= 0 || area.Height <= 0) return;
        drawing.PushClip(new RectangleGeometry(area));
        foreach (var group in Rules(paper, sheet, area).GroupBy(rule => Tuple.Create(rule.Color, rule.Width, rule.Dot)))
        {
            var geometry = new StreamGeometry();
            using (var path = geometry.Open())
            {
                foreach (var rule in group)
                {
                    if (rule.Dot)
                    {
                        double radius = rule.Width / 2;
                        var start = new Point(rule.Start.X - radius, rule.Start.Y - radius);
                        path.BeginFigure(start, true, true);
                        path.LineTo(new Point(start.X + rule.Width, start.Y), false, false);
                        path.LineTo(new Point(start.X + rule.Width, start.Y + rule.Width), false, false);
                        path.LineTo(new Point(start.X, start.Y + rule.Width), false, false);
                    }
                    else
                    {
                        path.BeginFigure(rule.Start, false, false);
                        path.LineTo(rule.End, true, false);
                    }
                }
            }
            geometry.Freeze();
            var brush = new SolidColorBrush(group.Key.Item1);
            drawing.DrawGeometry(group.Key.Item3 ? brush : null, group.Key.Item3 ? null : new Pen(brush, group.Key.Item2), geometry);
        }
        drawing.Pop();
    }

    internal static void DrawGuides(DrawingContext drawing, Rect region, SheetLayout layout, PagePrintSettings settings, Color paper, double zoom, double gap = 0)
    {
        drawing.PushClip(new RectangleGeometry(region));
        var accent = new SolidColorBrush(AppearanceMath.Legible(Color.FromRgb(65, 123, 190), paper, 3.2));
        var textBrush = new SolidColorBrush(AppearanceMath.Legible(Color.FromRgb(65, 123, 190), paper, 5));
        var pen = new Pen(accent, Clamp(settings.BoundaryThickness, 1, 12) / zoom);
        var manualPen = new Pen(accent, pen.Thickness + 1.5 / zoom);
        double labelInset = 9 / zoom;
        double labelPadding = 4 / zoom;
        if (settings.Dashed) pen.DashStyle = DashStyles.Dash;
        foreach (int index in layout.InRegion(region))
        {
            var sheet = layout.Sheet(index);
            double labelTop = sheet.Top + labelInset + (sheet.Top > 0 ? gap / 2 : 0);
            if (settings.Guides && sheet.Bottom < layout.Bottom - .00001)
            {
                bool manual = settings.Breaks != null && settings.Breaks.Any(cut => Math.Abs(cut - sheet.Bottom) < .01);
                drawing.DrawLine(manual ? manualPen : pen, new Point(sheet.Left, sheet.Bottom), new Point(sheet.Right, sheet.Bottom));
            }
            if (settings.Guides && index % layout.Columns < layout.Columns - 1)
                drawing.DrawLine(pen, new Point(sheet.Right, sheet.Top), new Point(sheet.Right, sheet.Bottom));
            if (settings.PageNumbers && labelTop >= region.Top - 20 / zoom && labelTop < region.Bottom)
            {
                var label = new FormattedText("Page " + (index + 1), CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                    new Typeface("Segoe UI"), 13 / zoom, textBrush, 1);
                var position = new Point(sheet.Right - label.Width - labelInset - labelPadding, labelTop);
                drawing.DrawRoundedRectangle(new SolidColorBrush(paper), null,
                    new Rect(position.X - labelPadding, position.Y - labelPadding / 2,
                        label.Width + labelPadding * 2, label.Height + labelPadding), labelPadding, labelPadding);
                drawing.DrawText(label, position);
            }
        }
        drawing.Pop();
    }
}
