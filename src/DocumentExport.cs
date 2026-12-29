using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

public sealed class PagePrintSettings
{
    public string Size { get; set; }
    public bool Landscape { get; set; }
    public bool Guides { get; set; }
    public bool Dashed { get; set; }
    public bool FitWidth { get; set; }
    public double BoundaryThickness { get; set; }
    public bool PageNumbers { get; set; }
    public PaperInsets Margins { get; set; }
    public List<double> Breaks { get; set; }
    public PagePrintSettings()
    {
        Size = "A4"; Dashed = true; BoundaryThickness = 3;
        Margins = new PaperInsets(); Breaks = new List<double>();
    }
    internal PagePrintSettings Copy()
    {
        var copy = (PagePrintSettings)MemberwiseClone();
        copy.Margins = (Margins ?? new PaperInsets()).Copy();
        copy.Breaks = new List<double>(Breaks ?? new List<double>());
        return copy;
    }
}

internal sealed class SheetLayout
{
    public const double PointsPerDip = .75;
    public static readonly string[] Formats = { "A3", "A4", "A5", "US Letter", "US Legal" };
    public readonly Size Size;
    public readonly Size Tile;
    public readonly double PrintScale;
    public readonly Thickness Margins;
    private readonly List<double> rowEdges = new List<double> { 0 };
    public readonly int Columns;
    public int Rows { get { return rowEdges.Count - 1; } }
    public int Count { get { return checked(Columns * Rows); } }

    public SheetLayout(PagePrintSettings settings, Rect content, double documentWidth, SheetMode? mode = null)
    {
        Size = Dimensions(settings);
        Margins = PrintMargins(settings);
        var printable = new Size(Size.Width - Margins.Left - Margins.Right, Size.Height - Margins.Top - Margins.Bottom);
        bool fixedSheet = mode == SheetMode.Fixed;
        bool fitWidth = !fixedSheet && (settings.FitWidth || mode == SheetMode.Continuous || mode == SheetMode.InfiniteVertical);
        PrintScale = fitWidth && documentWidth > printable.Width ? printable.Width / documentWidth : 1;
        Tile = new Size(printable.Width / PrintScale, printable.Height / PrintScale);
        Columns = fixedSheet ? 1 : CountAlong(content.IsEmpty ? 0 : content.Right, Tile.Width);
        double bottom = content.IsEmpty ? 0 : content.Bottom;
        if (!fixedSheet)
        {
            foreach (double cut in (settings.Breaks ?? new List<double>()).Where(IsValidBreak).Distinct().OrderBy(value => value))
            {
                AddAutomaticRows(cut);
                if (cut > rowEdges.Last() + .00001) rowEdges.Add(cut);
            }
        }
        double finalEdge = fixedSheet ? Tile.Height : rowEdges.Last() + CountAlong(bottom - rowEdges.Last(), Tile.Height) * Tile.Height;
        AddAutomaticRows(finalEdge);
        rowEdges.Add(finalEdge);
    }

    internal static bool IsValidBreak(double value) { return !double.IsNaN(value) && value > 0 && value <= 10000000; }

    private void AddAutomaticRows(double end)
    {
        for (double next = rowEdges.Last() + Tile.Height; next < end - .00001; next += Tile.Height)
            rowEdges.Add(next);
    }

    internal static Thickness PrintMargins(PagePrintSettings settings)
    {
        var size = Dimensions(settings);
        var insets = settings.Margins ?? new PaperInsets();
        return insets.Limited(size, settings.PageNumbers ? 24 : 0);
    }

    public static Size Dimensions(PagePrintSettings settings)
    {
        Size portrait;
        switch (settings.Size)
        {
            case "A3": portrait = Millimeters(297, 420); break;
            case "A5": portrait = Millimeters(148, 210); break;
            case "US Letter": portrait = new Size(8.5 * 96, 11 * 96); break;
            case "US Legal": portrait = new Size(8.5 * 96, 14 * 96); break;
            default: portrait = Millimeters(210, 297); break;
        }
        return settings.Landscape ? new Size(portrait.Height, portrait.Width) : portrait;
    }

    private static Size Millimeters(double width, double height)
    {
        return new Size(width * 96 / 25.4, height * 96 / 25.4);
    }

    private static int CountAlong(double end, double interval)
    {
        return Math.Max(1, checked((int)Math.Ceiling((end - .00001) / interval)));
    }

    public Rect Sheet(int index)
    {
        int row = index / Columns;
        return new Rect(index % Columns * Tile.Width, rowEdges[row], Tile.Width, rowEdges[row + 1] - rowEdges[row]);
    }

    public double Bottom { get { return rowEdges.Last(); } }

    private int RowAt(double y)
    {
        int index = rowEdges.BinarySearch(y);
        return Math.Max(0, Math.Min(Rows - 1, index >= 0 ? index : ~index - 1));
    }

    public IEnumerable<int> InRegion(Rect region)
    {
        if (region.IsEmpty || region.Bottom < 0 || region.Top > Bottom || region.Right < 0 || region.Left > Columns * Tile.Width)
            yield break;
        int first = Math.Max(0, (int)Math.Floor(region.Left / Tile.Width));
        int last = Math.Min(Columns - 1, (int)Math.Floor(region.Right / Tile.Width));
        int bottom = RowAt(region.Bottom);
        for (int row = RowAt(Math.Max(0, region.Top - .00001)); row <= bottom; row++)
            for (int col = first; col <= last; col++) yield return row * Columns + col;
    }

    public bool Crosses(Rect bounds)
    {
        if (bounds.IsEmpty) return false;
        return Math.Floor(Math.Max(0, bounds.Left) / Tile.Width) != Math.Floor(Math.Max(0, bounds.Right - .001) / Tile.Width) ||
               RowAt(Math.Max(0, bounds.Top)) != RowAt(Math.Max(0, bounds.Bottom - .001));
    }
}

internal sealed class PrintGuides : FrameworkElement
{
    private readonly FrameworkElement page;
    private readonly Func<Rect> visibleRegion;
    private readonly Func<SheetLayout> layout;
    private readonly Func<PagePrintSettings> settings;
    private readonly Func<Color> paper;
    private readonly Func<double> zoom;
    private readonly Func<double> gap;

    public PrintGuides(FrameworkElement page, Func<Rect> visibleRegion, Func<SheetLayout> layout,
        Func<PagePrintSettings> settings, Func<Color> paper, Func<double> zoom, Func<double> gap)
    {
        this.page = page;
        this.visibleRegion = visibleRegion;
        this.settings = settings;
        this.layout = layout;
        this.paper = paper;
        this.zoom = zoom;
        this.gap = gap;
        IsHitTestVisible = false;
        ClipToBounds = true;
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        var options = settings();
        if (!options.Guides && !options.PageNumbers) return;
        Rect region = visibleRegion();
        if (region.IsEmpty) return;
        Point origin = page.TranslatePoint(new Point(), this);
        double scale = zoom();
        drawingContext.PushTransform(new MatrixTransform(scale, 0, 0, scale, origin.X, origin.Y));
        PaperRenderer.DrawGuides(drawingContext, region, layout(), options, paper(), scale, gap());
        drawingContext.Pop();
    }
}

internal abstract class ExportObject
{
    public int Layer;
    public abstract Rect Extent { get; }
}

internal sealed class ExportInk : ExportObject
{
    public PathGeometry Outline;
    public Color Color;
    public bool Highlight;
    public override Rect Extent { get { return Outline.Bounds; } }
    public ExportInk() { Layer = 1; }
}

internal sealed class ExportImage : ExportObject
{
    public BitmapSource Source;
    public Rect Bounds;
    public Matrix? ImageMap;
    public override Rect Extent { get { return Bounds; } }
}

internal sealed class ExportPage
{
    public DocumentPaper Paper = new DocumentPaper();
    public readonly List<ExportInk> Ink = new List<ExportInk>();
    public readonly List<ExportImage> Images = new List<ExportImage>();
    public IEnumerable<ExportObject> Objects { get { return Images.Cast<ExportObject>().Concat(Ink).OrderBy(item => item.Layer); } }
    public IEnumerable<Rect> Bounds { get { return Objects.Select(item => item.Extent); } }
    public Rect Extent
    {
        get
        {
            Rect result = Rect.Empty;
            foreach (var bounds in Bounds) result.Union(bounds);
            return result;
        }
    }
}

// One notebook page inside a PDF, and the sheets of it to write
internal sealed class PdfPart
{
    public ExportPage Page;
    public SheetLayout Layout;
    public IList<int> Sheets;
    // Numbers printed on the sheets. Without them each sheet has its place in the document.
    public IList<int> Numbers;
    public bool Grid = true;
    public bool PageNumbers;
    public bool Transparent;
}

internal static class PdfExport
{
    public static void Write(Stream output, ExportPage page, SheetLayout layout, int first, int last, bool includeGrid,
        bool pageNumbers = false, bool transparentPaper = false)
    {
        if (first < 0 || first > last || last >= layout.Count) throw new ArgumentOutOfRangeException("first");
        Write(output, new[] { new PdfPart { Page = page, Layout = layout, Sheets = Enumerable.Range(first, last - first + 1).ToArray(),
            Grid = includeGrid, PageNumbers = pageNumbers, Transparent = transparentPaper } });
    }

    // Sheets with ink, text or a picture, in order. Touching an edge does not count.
    public static int[] UsedSheets(SheetLayout layout, ExportPage page)
    {
        var used = new SortedSet<int>();
        foreach (var bounds in page.Bounds)
            foreach (int index in layout.InRegion(bounds))
            {
                var part = Rect.Intersect(bounds, layout.Sheet(index));
                if (!part.IsEmpty && (part.Width > .01 || bounds.Width <= .01) && (part.Height > .01 || bounds.Height <= .01)) used.Add(index);
            }
        return used.ToArray();
    }

    // Parts are taken one at a time, so only one page's pictures are in memory.
    public static void Write(Stream output, IEnumerable<PdfPart> parts)
    {
        var writer = new PdfObjects(output);
        int catalog = writer.Reserve();
        int tree = writer.Reserve();
        var sheets = new List<int>();
        foreach (var part in parts) WritePart(writer, tree, sheets, part.Page, part.Layout, part.Sheets, part.Numbers, part.Grid, part.PageNumbers, part.Transparent);
        writer.Object(tree, "<< /Type /Pages /Count " + sheets.Count + " /Kids [" +
            string.Join(" ", sheets.Select(sheet => sheet + " 0 R")) + "] >>");
        writer.Object(catalog, "<< /Type /Catalog /Pages " + tree + " 0 R >>");
        writer.Finish(catalog);
    }

    private static void WritePart(PdfObjects writer, int tree, List<int> sheets, ExportPage page, SheetLayout layout, IList<int> chosen, IList<int> numbers,
        bool includeGrid, bool pageNumbers, bool transparentPaper)
    {
        Color paperColor = PaperAppearance.Background(page.Paper.Color);
        var translucencies = new Dictionary<int, int>();
        foreach (var ink in page.Ink)
        {
            int key = OpacityKey(ink);
            if (key == 255 || translucencies.ContainsKey(key)) continue;
            int state = writer.Reserve();
            double alpha = key == 256 ? .5 : key / 255.0;
            writer.Object(state, "<< /Type /ExtGState /ca " + PdfNumber(alpha) + " /BM /Normal >>");
            translucencies.Add(key, state);
        }
        string opacityResources = string.Join(" ", translucencies.Select(entry => "/InkAlpha" + entry.Key + " " + entry.Value + " 0 R"));
        int font = pageNumbers ? writer.Reserve() : 0;
        if (pageNumbers) writer.Object(font, "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");
        var images = new Dictionary<ExportImage, int>();
        var objects = page.Objects.ToArray();
        for (int place = 0; place < chosen.Count; place++)
        {
            int index = chosen[place];
            Rect rect = layout.Sheet(index);
            int surface = writer.Reserve();
            var commands = new StringBuilder();
            if (!transparentPaper)
            {
                AppendColor(commands, paperColor, "rg");
                AppendRect(commands, new Rect(0, 0, layout.Size.Width * SheetLayout.PointsPerDip, layout.Size.Height * SheetLayout.PointsPerDip));
                commands.Append(" f\n");
            }
            commands.Append("q\n");
            string scale = PdfNumber(layout.PrintScale * SheetLayout.PointsPerDip);
            commands.Append(scale).Append(" 0 0 -").Append(scale).Append(' ')
                .Append(PdfNumber(layout.Margins.Left * SheetLayout.PointsPerDip)).Append(' ')
                .Append(PdfNumber((layout.Size.Height - layout.Margins.Top) * SheetLayout.PointsPerDip)).Append(" cm\n");
            AppendRect(commands, new Rect(0, 0, rect.Width, rect.Height));
            commands.Append(" W n\n1 0 0 1 ").Append(PdfNumber(-rect.X)).Append(' ').Append(PdfNumber(-rect.Y)).Append(" cm\n");
            if (includeGrid) AppendPaper(commands, rect, page.Paper);
            var resources = new StringBuilder();
            var referencedImages = new HashSet<int>();
            foreach (var item in objects.Where(entry => entry.Extent.IntersectsWith(rect)))
            {
                var image = item as ExportImage;
                if (image != null)
                {
                    int id;
                    if (!images.TryGetValue(image, out id))
                    {
                        id = AddImage(writer, image.Source);
                        images.Add(image, id);
                    }
                    if (referencedImages.Add(id)) resources.Append("/I").Append(id).Append(' ').Append(id).Append(" 0 R ");
                    var bounds = image.Bounds;
                    var map = image.ImageMap ?? new Matrix(bounds.Width, 0, 0, -bounds.Height, bounds.Left, bounds.Bottom);
                    commands.Append("q ").Append(PdfNumber(map.M11)).Append(' ').Append(PdfNumber(map.M12)).Append(' ')
                        .Append(PdfNumber(map.M21)).Append(' ').Append(PdfNumber(map.M22)).Append(' ')
                        .Append(PdfNumber(map.OffsetX)).Append(' ').Append(PdfNumber(map.OffsetY))
                        .Append(" cm /I").Append(id).Append(" Do Q\n");
                    continue;
                }
                var stroke = (ExportInk)item;
                var color = stroke.Color;
                int opacity = OpacityKey(stroke);
                if (opacity != 255) commands.Append("q /InkAlpha").Append(opacity).Append(" gs\n");
                commands.Append(PdfNumber(color.R / 255.0)).Append(' ').Append(PdfNumber(color.G / 255.0)).Append(' ')
                    .Append(PdfNumber(color.B / 255.0)).Append(" rg\n");
                AppendOutline(commands, stroke.Outline);
                if (opacity != 255) commands.Append("Q\n");
            }
            commands.Append("Q\n");
            if (pageNumbers)
            {
                string label = (numbers == null ? index + 1 : numbers[place]).ToString(CultureInfo.InvariantCulture);
                AppendColor(commands, AppearanceMath.Legible(Colors.Gray, paperColor, 4.5), "rg");
                commands.Append("BT /PageLabel 9 Tf ").Append(PdfNumber(layout.Size.Width * .375 - label.Length * 2.502))
                    .Append(' ').Append(PdfNumber(layout.Margins.Bottom * .32 * SheetLayout.PointsPerDip)).Append(" Td (")
                    .Append(label).Append(") Tj ET\n");
            }
            writer.StreamObject(surface, "", Ascii(commands.ToString()));
            int sheet = writer.Reserve();
            writer.Object(sheet, "<< /Type /Page /Parent " + tree + " 0 R /MediaBox [0 0 " +
                PdfNumber(layout.Size.Width * SheetLayout.PointsPerDip) + " " + PdfNumber(layout.Size.Height * SheetLayout.PointsPerDip) +
                "] /Resources << " + (pageNumbers ? "/Font << /PageLabel " + font + " 0 R >> " : "") + "/ExtGState << " + opacityResources + " >> /XObject << " + resources +
                ">> >> /Contents " + surface + " 0 R >>");
            sheets.Add(sheet);
        }
    }

    private static int OpacityKey(ExportInk ink) { return ink.Highlight ? 256 : ink.Color.A; }

    private static void AppendPaper(StringBuilder commands, Rect rect, DocumentPaper paper)
    {
        foreach (var rule in PaperRenderer.Rules(paper, rect, rect))
        {
            if (rule.Dot)
            {
                AppendColor(commands, rule.Color, "rg");
                AppendRect(commands, new Rect(rule.Start.X - rule.Width / 2, rule.Start.Y - rule.Width / 2, rule.Width, rule.Width));
                commands.Append(" f\n");
            }
            else
            {
                AppendColor(commands, rule.Color, "RG");
                commands.Append(PdfNumber(rule.Width)).Append(" w\n");
                AppendLine(commands, rule.Start.X, rule.Start.Y, rule.End.X, rule.End.Y);
            }
        }
    }

    private static void AppendColor(StringBuilder commands, Color color, string operation)
    {
        commands.Append(PdfNumber(color.R / 255.0)).Append(' ').Append(PdfNumber(color.G / 255.0)).Append(' ')
            .Append(PdfNumber(color.B / 255.0)).Append(' ').Append(operation).Append('\n');
    }

    private static void AppendOutline(StringBuilder commands, PathGeometry outline)
    {
        var transform = outline.Transform == null ? Matrix.Identity : outline.Transform.Value;
        foreach (var figure in outline.Figures)
        {
            if (!figure.IsFilled) continue;
            AppendPoint(commands, transform.Transform(figure.StartPoint), "m");
            foreach (var segment in figure.Segments)
            {
                var line = segment as LineSegment;
                if (line != null) AppendPoint(commands, transform.Transform(line.Point), "l");
                var polyline = segment as PolyLineSegment;
                if (polyline != null)
                    foreach (var point in polyline.Points) AppendPoint(commands, transform.Transform(point), "l");
            }
            commands.Append("h\n");
        }
        commands.Append(outline.FillRule == FillRule.EvenOdd ? "f*\n" : "f\n");
    }

    private static int AddImage(PdfObjects writer, BitmapSource source)
    {
        var bitmap = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        int width = bitmap.PixelWidth;
        int height = bitmap.PixelHeight;
        int count = checked(width * height);
        byte[] pixels = new byte[checked(count * 4)];
        bitmap.CopyPixels(pixels, width * 4, 0);
        byte[] rgb = new byte[count * 3];
        byte[] alpha = new byte[count];
        bool transparent = false;
        for (int index = 0; index < count; index++)
        {
            rgb[index * 3] = pixels[index * 4 + 2];
            rgb[index * 3 + 1] = pixels[index * 4 + 1];
            rgb[index * 3 + 2] = pixels[index * 4];
            alpha[index] = pixels[index * 4 + 3];
            transparent |= alpha[index] != 255;
        }
        string fields = "/Type /XObject /Subtype /Image /Width " + width + " /Height " + height + " /BitsPerComponent 8 ";
        string mask = "";
        if (transparent)
        {
            int id = writer.Reserve();
            writer.StreamObject(id, fields + "/ColorSpace /DeviceGray ", alpha);
            mask = " /SMask " + id + " 0 R ";
        }
        int image = writer.Reserve();
        writer.StreamObject(image, fields + "/ColorSpace /DeviceRGB" + mask, rgb);
        return image;
    }

    private static void AppendLine(StringBuilder commands, double x1, double y1, double x2, double y2)
    {
        AppendPoint(commands, new Point(x1, y1), "m");
        AppendPoint(commands, new Point(x2, y2), "l");
        commands.Append("S\n");
    }

    private static void AppendPoint(StringBuilder commands, Point point, string operation)
    {
        commands.Append(PdfNumber(point.X)).Append(' ').Append(PdfNumber(point.Y)).Append(' ').Append(operation).Append('\n');
    }

    private static void AppendRect(StringBuilder commands, Rect rect)
    {
        commands.Append(PdfNumber(rect.X)).Append(' ').Append(PdfNumber(rect.Y)).Append(' ')
            .Append(PdfNumber(rect.Width)).Append(' ').Append(PdfNumber(rect.Height)).Append(" re");
    }

    private static string PdfNumber(double number) { return number.ToString("0.######", CultureInfo.InvariantCulture); }
    private static byte[] Ascii(string text) { return Encoding.ASCII.GetBytes(text); }

    private sealed class PdfObjects
    {
        private readonly Stream output;
        private readonly List<long> offsets = new List<long> { 0 };
        public PdfObjects(Stream output)
        {
            this.output = output;
            Text("%PDF-1.4\n");
            Bytes(new byte[] { 37, 226, 227, 207, 211, 10 });
        }
        public int Reserve() { offsets.Add(0); return offsets.Count - 1; }
        public void Object(int id, string data)
        {
            Start(id);
            Text(data + "\nendobj\n");
        }
        public void StreamObject(int id, string fields, byte[] bytes)
        {
            var compressed = Compress(bytes);
            Start(id);
            Text("<< " + fields + " /Filter /FlateDecode /Length " + compressed.Length + " >>\nstream\n");
            Bytes(compressed);
            Text("\nendstream\nendobj\n");
        }
        public void Finish(int root)
        {
            long xref = output.Position;
            Text("xref\n0 " + offsets.Count + "\n0000000000 65535 f \n");
            for (int i = 1; i < offsets.Count; i++)
                Text(offsets[i].ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
            Text("trailer\n<< /Size " + offsets.Count + " /Root " + root + " 0 R >>\nstartxref\n" + xref + "\n%%EOF\n");
        }
        private void Start(int id) { offsets[id] = output.Position; Text(id + " 0 obj\n"); }
        private void Text(string text) { Bytes(Ascii(text)); }
        private void Bytes(byte[] bytes) { output.Write(bytes, 0, bytes.Length); }

        private static byte[] Compress(byte[] bytes)
        {
            using (var buffer = new MemoryStream())
            {
                buffer.WriteByte(0x78);
                buffer.WriteByte(0x9c);
                using (var deflate = new DeflateStream(buffer, CompressionMode.Compress, true))
                    deflate.Write(bytes, 0, bytes.Length);
                uint a = 1, b = 0;
                foreach (byte value in bytes) { a = (a + value) % 65521; b = (b + a) % 65521; }
                uint checksum = b << 16 | a;
                for (int shift = 24; shift >= 0; shift -= 8) buffer.WriteByte((byte)(checksum >> shift));
                return buffer.ToArray();
            }
        }
    }
}
