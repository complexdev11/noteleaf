using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;

internal enum DocumentExportKind { Pdf, Png, Jpeg, Svg, Notebook }

internal sealed class ExportSurface
{
    internal readonly Rect Region;
    internal readonly Size Size;
    internal readonly double Scale;
    internal readonly Point Origin;
    internal readonly SheetLayout Layout;
    internal readonly int PageNumber;
    internal readonly double NumberBaseline;

    internal ExportSurface(SheetLayout layout, Rect region, int sheet = -1, int number = 0)
    {
        Layout = layout;
        Region = sheet >= 0 ? layout.Sheet(sheet) : region;
        Scale = sheet >= 0 ? layout.PrintScale : 1;
        Size = sheet >= 0 ? layout.Size : region.Size;
        Origin = sheet >= 0 ? new Point(layout.Margins.Left, layout.Margins.Top) : new Point();
        PageNumber = number > 0 ? number : sheet + 1;
        NumberBaseline = sheet >= 0 ? Size.Height - layout.Margins.Bottom * .32 : 0;
    }

    internal Matrix Coordinates
    {
        get { return new Matrix(Scale, 0, 0, Scale, Origin.X - Region.X * Scale, Origin.Y - Region.Y * Scale); }
    }

    internal System.Collections.Generic.IEnumerable<int> VisibleSheets()
    {
        return PageNumber > 0 ? new[] { PageNumber - 1 } : Layout.InRegion(Region);
    }
}

internal static class ExportSurfaces
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    private const string SvgNamespace = "http://www.w3.org/2000/svg";
    private const string XLinkNamespace = "http://www.w3.org/1999/xlink";
    private const int RasterPixels = 64000000;
    private const int RasterSide = 16000;

    private static Matrix ImageMatrix(ExportImage image)
    {
        var bounds = image.Bounds;
        var placement = image.ImageMap ?? new Matrix(bounds.Width, 0, 0, -bounds.Height, bounds.Left, bounds.Bottom);
        var flip = new Matrix(1, 0, 0, -1, 0, 1);
        flip.Append(placement);
        return flip;
    }

    internal static Size PixelSize(Size size, double dpi)
    {
        return new Size(Math.Ceiling(size.Width * dpi / 96), Math.Ceiling(size.Height * dpi / 96));
    }

    internal static bool RasterFits(Size pixels)
    {
        return pixels.Width > 0 && pixels.Height > 0 && pixels.Width <= RasterSide && pixels.Height <= RasterSide &&
            pixels.Width * pixels.Height <= RasterPixels;
    }

    internal static BitmapSource Render(ExportPage page, ExportSurface surface, double dpi, bool grid, bool transparent, bool numbers)
    {
        var pixels = PixelSize(surface.Size, dpi);
        if (!RasterFits(pixels)) throw new InvalidOperationException("This image is too large. Choose a lower DPI, smaller area, or PDF/SVG.");
        var visual = new DrawingVisual();
        using (var draw = visual.RenderOpen())
        {
            var background = PaperAppearance.Background(page.Paper.Color);
            if (!transparent) draw.DrawRectangle(new SolidColorBrush(background), null, new Rect(surface.Size));
            draw.PushTransform(new MatrixTransform(surface.Coordinates));
            draw.PushClip(new RectangleGeometry(surface.Region));
            if (grid)
                foreach (int index in surface.VisibleSheets())
                    PaperRenderer.DrawSheet(draw, page.Paper, surface.Layout.Sheet(index), surface.Region);
            foreach (var entry in page.Objects.Where(item => item.Extent.IntersectsWith(surface.Region)))
            {
                var image = entry as ExportImage;
                if (image != null)
                {
                    draw.PushTransform(new MatrixTransform(ImageMatrix(image)));
                    draw.DrawImage(image.Source, new Rect(0, 0, 1, 1));
                    draw.Pop();
                }
                else
                {
                    var ink = (ExportInk)entry;
                    draw.DrawGeometry(new SolidColorBrush(ink.Color), null, ink.Outline);
                }
            }
            draw.Pop();
            draw.Pop();
            if (numbers && surface.PageNumber > 0)
            {
                var text = new FormattedText(surface.PageNumber.ToString(Invariant), Invariant, FlowDirection.LeftToRight,
                    new Typeface("Arial"), 12, new SolidColorBrush(AppearanceMath.Legible(Colors.Gray, background, 4.5)), dpi / 96);
                draw.DrawText(text, new Point((surface.Size.Width - text.Width) / 2, surface.NumberBaseline - text.Baseline));
            }
        }
        var bitmap = new RenderTargetBitmap((int)pixels.Width, (int)pixels.Height, dpi, dpi, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    internal static void WriteArtwork(Stream stream, DocumentExportKind kind, ExportPage page, ExportSurface surface,
        double dpi, bool grid, bool transparent, bool numbers)
    {
        if (kind == DocumentExportKind.Svg)
        {
            WriteSvg(stream, page, surface, grid, transparent, numbers);
            return;
        }
        var bitmap = Render(page, surface, dpi, grid, transparent, numbers);
        BitmapEncoder encoder = kind == DocumentExportKind.Jpeg ? (BitmapEncoder)new JpegBitmapEncoder { QualityLevel = 96 } : new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        encoder.Save(stream);
    }

    internal static void WriteImageBundle(Stream output, string name, string extension, DocumentExportKind kind, ExportPage page,
        SheetLayout layout, int first, int last, double dpi, bool grid, bool transparent, bool numbers)
    {
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, true))
            for (int index = first; index <= last; index++)
            {
                var entry = archive.CreateEntry(name + "-sheet-" + (index + 1).ToString("D3", Invariant) + extension,
                    kind == DocumentExportKind.Svg ? CompressionLevel.Optimal : CompressionLevel.NoCompression);
                using (var stream = entry.Open())
                {
                    // Windows' raster encoders require a seekable stream.
                    using (var buffer = new MemoryStream())
                    {
                        WriteArtwork(buffer, kind, page, new ExportSurface(layout, Rect.Empty, index), dpi, grid, transparent, numbers);
                        buffer.Position = 0;
                        buffer.CopyTo(stream);
                    }
                }
            }
    }

    internal static Task OnExportThread(Action write)
    {
        var result = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { write(); result.SetResult(true); }
            catch (Exception error) { result.SetException(error); }
        }) { IsBackground = true, Name = "Noteleaf document export" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return result.Task;
    }

    private static string Number(double value) { return value.ToString("0.#####", Invariant); }
    private static string Hex(Color color) { return string.Format(Invariant, "#{0:X2}{1:X2}{2:X2}", color.R, color.G, color.B); }
    private static string MatrixText(Matrix map)
    {
        return "matrix(" + string.Join(" ", new[] { map.M11, map.M12, map.M21, map.M22, map.OffsetX, map.OffsetY }.Select(Number)) + ")";
    }

    private static void Attribute(XmlWriter xml, string name, double value) { xml.WriteAttributeString(name, Number(value)); }

    private static void SvgRect(XmlWriter xml, Rect bounds, string color)
    {
        xml.WriteStartElement("rect", SvgNamespace);
        Attribute(xml, "x", bounds.X); Attribute(xml, "y", bounds.Y);
        Attribute(xml, "width", bounds.Width); Attribute(xml, "height", bounds.Height);
        if (color != null) xml.WriteAttributeString("fill", color);
        xml.WriteEndElement();
    }

    private static string PathData(PathGeometry geometry)
    {
        var path = new StringBuilder();
        Action<string, Point> point = (command, position) =>
            path.Append(command).Append(Number(position.X)).Append(' ').Append(Number(position.Y)).Append(' ');
        foreach (var figure in geometry.Figures.Where(item => item.IsFilled))
        {
            point("M", figure.StartPoint);
            foreach (var segment in figure.Segments)
            {
                var line = segment as LineSegment;
                var polyline = segment as PolyLineSegment;
                if (line != null) point("L", line.Point);
                if (polyline != null) foreach (var vertex in polyline.Points) point("L", vertex);
            }
            path.Append("Z ");
        }
        return path.ToString();
    }

    private static void WriteSvg(Stream stream, ExportPage page, ExportSurface surface, bool grid, bool transparent, bool numbers)
    {
        var background = PaperAppearance.Background(page.Paper.Color);
        using (var xml = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false) }))
        {
            xml.WriteStartElement("svg", SvgNamespace);
            xml.WriteAttributeString("xmlns", "xlink", null, XLinkNamespace);
            Attribute(xml, "width", surface.Size.Width);
            Attribute(xml, "height", surface.Size.Height);
            xml.WriteAttributeString("viewBox", "0 0 " + Number(surface.Size.Width) + " " + Number(surface.Size.Height));
            xml.WriteStartElement("defs", SvgNamespace);
            xml.WriteStartElement("clipPath", SvgNamespace);
            xml.WriteAttributeString("id", "noteleaf-content");
            SvgRect(xml, surface.Region, null);
            xml.WriteEndElement();
            xml.WriteEndElement();
            if (!transparent) SvgRect(xml, new Rect(surface.Size), Hex(background));
            xml.WriteStartElement("g", SvgNamespace);
            xml.WriteAttributeString("transform", MatrixText(surface.Coordinates));
            xml.WriteAttributeString("clip-path", "url(#noteleaf-content)");
            if (grid)
                foreach (int index in surface.VisibleSheets())
                {
                    var sheet = surface.Layout.Sheet(index);
                    foreach (var rule in PaperRenderer.Rules(page.Paper, sheet, Rect.Intersect(sheet, surface.Region)))
                    {
                        if (rule.Dot)
                            SvgRect(xml, new Rect(rule.Start.X - rule.Width / 2, rule.Start.Y - rule.Width / 2, rule.Width, rule.Width), Hex(rule.Color));
                        else
                        {
                            xml.WriteStartElement("line", SvgNamespace);
                            Attribute(xml, "x1", rule.Start.X); Attribute(xml, "y1", rule.Start.Y);
                            Attribute(xml, "x2", rule.End.X); Attribute(xml, "y2", rule.End.Y);
                            Attribute(xml, "stroke-width", rule.Width);
                            xml.WriteAttributeString("stroke", Hex(rule.Color));
                            xml.WriteEndElement();
                        }
                    }
                }
            foreach (var item in page.Objects.Where(entry => entry.Extent.IntersectsWith(surface.Region)))
            {
                var image = item as ExportImage;
                if (image != null)
                {
                    using (var png = new MemoryStream())
                    {
                        var encoder = new PngBitmapEncoder();
                        encoder.Frames.Add(BitmapFrame.Create(image.Source));
                        encoder.Save(png);
                        xml.WriteStartElement("image", SvgNamespace);
                        xml.WriteAttributeString("width", "1");
                        xml.WriteAttributeString("height", "1");
                        xml.WriteAttributeString("preserveAspectRatio", "none");
                        xml.WriteAttributeString("transform", MatrixText(ImageMatrix(image)));
                        xml.WriteStartAttribute("xlink", "href", XLinkNamespace);
                        xml.WriteString("data:image/png;base64,");
                        xml.WriteBase64(png.GetBuffer(), 0, checked((int)png.Length));
                        xml.WriteEndAttribute();
                        xml.WriteEndElement();
                    }
                }
                else
                {
                    var ink = (ExportInk)item;
                    xml.WriteStartElement("path", SvgNamespace);
                    xml.WriteAttributeString("d", PathData(ink.Outline));
                    xml.WriteAttributeString("fill", Hex(ink.Color));
                    Attribute(xml, "fill-opacity", ink.Color.A / 255.0);
                    xml.WriteAttributeString("fill-rule", ink.Outline.FillRule == FillRule.EvenOdd ? "evenodd" : "nonzero");
                    if (ink.Outline.Transform != null && !ink.Outline.Transform.Value.IsIdentity)
                        xml.WriteAttributeString("transform", MatrixText(ink.Outline.Transform.Value));
                    xml.WriteEndElement();
                }
            }
            xml.WriteEndElement();
            if (numbers && surface.PageNumber > 0)
            {
                xml.WriteStartElement("text", SvgNamespace);
                Attribute(xml, "x", surface.Size.Width / 2);
                Attribute(xml, "y", surface.NumberBaseline);
                xml.WriteAttributeString("text-anchor", "middle");
                xml.WriteAttributeString("font-family", "Arial, sans-serif");
                xml.WriteAttributeString("font-size", "12");
                xml.WriteAttributeString("fill", Hex(AppearanceMath.Legible(Colors.Gray, background, 4.5)));
                xml.WriteString(surface.PageNumber.ToString(Invariant));
                xml.WriteEndElement();
            }
            xml.WriteEndElement();
        }
    }
}
