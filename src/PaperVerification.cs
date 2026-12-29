using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;

internal sealed partial class Noteleaf
{
    private void VerifyPaper(string reportPath, List<string> report)
    {
        string folder = Path.Combine(Path.GetDirectoryName(reportPath), "paper-verification");
        Directory.CreateDirectory(folder);
        var printing = new PagePrintSettings();
        var tile = MakeSheets(new DocumentPaper { Mode = SheetMode.Fixed }, printing, new Size(0, 0));
        var sheet = tile.Sheet(0);
        var samples = new HashSet<string>();
        foreach (var template in PaperTemplate.All)
        {
            var paper = new DocumentPaper { Template = template.Name, Spacing = template.Spacing, Color = "White" };
            var marks = PaperRenderer.Rules(paper, sheet, sheet).ToArray();
            CheckPaperRules(template.Name, marks);
            var image = new DrawingVisual();
            using (var drawing = image.RenderOpen()) DrawPaperThumbnail(drawing, new Size(176, 105), paper, template);
            var png = PngBytes(RenderVisual(image, new Size(176, 105), 1));
            if (!samples.Add(Convert.ToBase64String(png))) throw new InvalidOperationException("Duplicate template thumbnail: " + template.Name);
            File.WriteAllBytes(Path.Combine(folder, template.Name + ".png"), png);
            var file = Path.Combine(folder, template.Name + ".pdf");
            NotebookFiles.Write(file, null, output => PdfExport.Write(output, new ExportPage { Paper = paper }, tile, 0, 0, true));
            paper.Opacity = 0;
            if (PaperRenderer.Rules(paper, sheet, sheet).Any()) throw new InvalidOperationException("Grid opacity zero still draws rules.");
        }
        report.Add("All ten templates produced distinct native thumbnails and PDF pages. Line directions, dots, graph weights, engineering frame and Cornell divisions passed.");

        var rules = new DocumentPaper { Template = "Square grid", Spacing = 29, Opacity = 1, Thickness = 2,
            Color = "#FCF5D9", GridColor = "#254375", Margins = new PaperInsets { Left = 31, Top = 23, Right = 41, Bottom = 18 } };
        var custom = PaperRenderer.Rules(rules, sheet, sheet).ToArray();
        var expectedColor = Color.FromRgb(37, 67, 117);
        if (!custom.All(line => line.Color == expectedColor && line.Width == 2 && line.Start.X >= 31 &&
            line.Start.Y >= 23 && line.End.X <= sheet.Right - 41 && line.End.Y <= sheet.Bottom - 18) ||
            !Near(custom.Where(line => line.Start.X == line.End.X).Take(2).Select(line => line.Start.X).Last() - 60, 29))
            throw new InvalidOperationException("Grid color, weight, spacing or writing margins did not render correctly.");
        VerifyPaperPagination(folder);
        report.Add("All five paper sizes in both orientations, four canvas modes, width fit, print margins, automatic and manual boundary coordinates, range export, and page numbers passed.");

        string data = Path.Combine(folder, "paper-notebook.xml");
        var sample = new Noteleaf(data);
        try
        {
            printing.Size = "US Letter";
            printing.Landscape = true;
            printing.PageNumbers = true;
            printing.BoundaryThickness = 8;
            printing.Margins.Top = 37;
            printing.Breaks.Add(420);
            var wide = rules.Copy();
            wide.Mode = SheetMode.InfiniteCanvas;
            var farInk = new Stroke(new StylusPointCollection(new[] { new Point(1550, 220), new Point(1640, 330) }));
            sample.canvas.Strokes.Add(farInk);
            var originalBounds = farInk.GetBounds();
            if (!sample.ApplyPaper(wide, printing) || sample.CanvasSheets().Columns < 2)
                throw new InvalidOperationException("The two-dimensional paper mode could not be prepared.");
            sample.ToggleInfinite();
            if (sample.paperOptions.Mode != SheetMode.InfiniteVertical || sample.CanvasSheets().Columns != 1 ||
                sample.canvas.Width < originalBounds.Right || sample.canvas.Strokes[0].GetBounds() != originalBounds)
                throw new InvalidOperationException("Switching a wide canvas to vertical infinite pages lost or moved existing ink.");
            sample.ToggleInfinite();
            if (sample.paperOptions.Mode != SheetMode.Continuous)
                throw new InvalidOperationException("The footer did not turn vertical infinite pages off.");
            rules.Mode = SheetMode.InfiniteVertical;
            if (!sample.ApplyPaper(rules, printing) || !sample.Save()) throw new IOException("Could not save paper settings.");
            var saved = sample.CanvasSheets();
            if (saved.Columns != 1 || !Near(saved.Sheet(0).Bottom, 420) || !sample.printSettings.Guides)
                throw new InvalidOperationException("Infinite vertical mode did not use the shared PDF boundaries.");
            sample.AddPaperSheet();
            if (sample.CanvasSheets().Rows != saved.Rows + 1) throw new InvalidOperationException("Adding a continuous sheet did not advance by one sheet.");
            sample.Travel(sample.undo, sample.redo);
            if (sample.CanvasSheets().Rows != saved.Rows) throw new InvalidOperationException("Undo did not restore the original paper extent.");
            var previous = sample.current;
            sample.AddNote();
            if (sample.paperOptions.Template == rules.Template) throw new InvalidOperationException("Paper settings leaked to a new document.");
            sample.OpenNote(previous);
            if (!sample.Save()) throw new IOException("Could not save the reopened document.");
        }
        finally { sample.Close(); }
        var restored = new Noteleaf(data);
        try
        {
            if (restored.paperOptions.Template != rules.Template || restored.paperOptions.Mode != SheetMode.InfiniteVertical ||
                restored.paperOptions.Color != rules.Color || restored.paperOptions.GridColor != rules.GridColor ||
                !Near(restored.paperOptions.Margins.Right, 41) || !Near(restored.paperOptions.Spacing, 29) ||
                !restored.printSettings.PageNumbers || !Near(restored.printSettings.BoundaryThickness, 8) ||
                !Near(restored.printSettings.Margins.Top, 37) || !Near(restored.CanvasSheets().Sheet(0).Height, 420))
                throw new InvalidOperationException("Paper or pagination settings were lost after reopening.");
        }
        finally { restored.Close(); RefreshAppearance(ResolveDark()); }
        report.Add("Per-document paper settings, document switching, undo, and save and reopen passed without changing the original ink.");
        report.Add("The footer switches existing two-dimensional canvases to vertical pages without moving or clipping ink.");
    }

    private static void CheckPaperRules(string template, PaperRule[] marks)
    {
        if (template == "Blank" ? marks.Length == 0 : marks.Length > 0)
        {
            if (template == "Blank") return;
            bool horizontal = marks.Any(line => !line.Dot && line.Start.Y == line.End.Y);
            bool vertical = marks.Any(line => !line.Dot && line.Start.X == line.End.X);
            bool upward = marks.Any(line => !line.Dot && line.End.Y < line.Start.Y);
            bool downward = marks.Any(line => !line.Dot && line.End.Y > line.Start.Y && line.End.X > line.Start.X);
            bool weighted = marks.Select(line => line.Width).Distinct().Count() > 1;
            switch (template)
            {
                case "Ruled": case "Narrow ruled": case "Wide ruled": if (horizontal && !vertical && !downward && !upward) return; break;
                case "Square grid": if (horizontal && vertical && !weighted) return; break;
                case "Graph": if (horizontal && vertical && weighted) return; break;
                case "Engineering grid": if (horizontal && vertical && weighted && marks.Any(line => Near(line.Start.X, 24))) return; break;
                case "Cornell notes": if (horizontal && vertical && weighted && marks.Count(line => line.Start.X == line.End.X) == 3) return; break;
                case "Dot grid": if (marks.All(line => line.Dot)) return; break;
                case "Isometric grid": if (horizontal && upward && downward && !vertical) return; break;
            }
        }
        throw new InvalidOperationException("Invalid template geometry: " + template);
    }

    private static void VerifyPaperPagination(string folder)
    {
        double[,] sizes = { { 841.8898, 1190.551 }, { 595.2756, 841.8898 }, { 419.5276, 595.2756 }, { 612, 792 }, { 612, 1008 } };
        for (int index = 0; index < SheetLayout.Formats.Length; index++)
        {
            foreach (bool landscape in new[] { false, true })
            {
                var settings = new PagePrintSettings { Size = SheetLayout.Formats[index], Landscape = landscape };
                Size media = SheetLayout.Dimensions(settings);
                if (!Near(media.Width * .75, sizes[index, landscape ? 1 : 0]) || !Near(media.Height * .75, sizes[index, landscape ? 0 : 1]))
                    throw new InvalidOperationException("Incorrect physical paper size or orientation: " + settings.Size);
            }
        }
        var options = new PagePrintSettings { Size = "US Letter", PageNumbers = true, Margins = new PaperInsets
            { Left = 48, Top = 32, Right = 28, Bottom = 40 }, Breaks = new List<double> { 1200, 400, 400, -12 } };
        var space = new Rect(0, 0, 720, 2100);
        var vertical = new SheetLayout(options, space, space.Width, SheetMode.InfiniteVertical);
        var continuous = new SheetLayout(options, space, space.Width, SheetMode.Continuous);
        var fixedPage = new SheetLayout(options, space, space.Width, SheetMode.Fixed);
        var wide = new SheetLayout(options, new Rect(0, 0, 1250, 2100), 1250, SheetMode.InfiniteCanvas);
        if (vertical.Count != 3 || continuous.Count != vertical.Count || wide.Rows != 3 || wide.Columns != 2 || fixedPage.Count != 1 ||
            !Near(vertical.Tile.Width, 740) || !Near(vertical.Tile.Height, 984) || !Near(vertical.Sheet(0).Height, 400) ||
            !Near(vertical.Sheet(1).Top, 400) || !Near(vertical.Sheet(1).Bottom, 1200) || !Near(vertical.Sheet(2).Bottom, 2184) ||
            !Near(wide.Sheet(3).Left, 740) || !Near(wide.Sheet(3).Top, 400) || !Near(fixedPage.Sheet(0).Bottom, 984))
            throw new InvalidOperationException("Fixed, continuous or infinite paper sheet mapping is incorrect.");
        if (!vertical.Crosses(new Rect(30, 398, 4, 4)) || vertical.Crosses(new Rect(30, 390, 4, 10)) ||
            !wide.Crosses(new Rect(738, 80, 4, 5)) || !vertical.InRegion(new Rect(30, 395, 4, 10)).SequenceEqual(new[] { 0, 1 }))
            throw new InvalidOperationException("The visible boundary and ink clipping tests disagree.");

        var auto = new PagePrintSettings { Size = "US Letter" };
        var exact = new SheetLayout(auto, new Rect(0, 0, 816, 2112), 816, SheetMode.Continuous);
        if (exact.Rows != 2 || !Near(exact.Sheet(1).Top, 1056)) throw new InvalidOperationException("Exact sheet edges produced an extra page.");
        auto.Breaks.Add(1056);
        auto.Breaks.Add(1700);
        auto.Breaks.Add(2756);
        var mixed = new SheetLayout(auto, new Rect(0, 0, 816, 2800), 816, SheetMode.Continuous);
        if (mixed.Count != 4 || !Near(mixed.Sheet(2).Top, 1700) || !Near(mixed.Sheet(2).Bottom, 2756) ||
            !Near(mixed.Bottom, 3812)) throw new InvalidOperationException("Manual breaks did not reset subsequent automatic boundaries.");
        options.FitWidth = true;
        var fitted = new SheetLayout(options, new Rect(0, 0, 1480, 2250), 1480, SheetMode.InfiniteCanvas);
        if (fitted.Columns != 1 || !Near(fitted.PrintScale, .5) || !Near(fitted.Tile.Width, 1480) ||
            !Near(fitted.Tile.Height, 1968) || !Near(fitted.Sheet(1).Top, 400))
            throw new InvalidOperationException("Fit width changed the position of a manual break.");

        var page = new ExportPage { Paper = new DocumentPaper { Template = "Blank", Color = "White" } };
        var stylus = new StylusPointCollection(new[] { new Point(110, 380), new Point(110, 420) });
        var stroke = new Stroke(stylus, new DrawingAttributes { Color = Colors.Black, Width = 6, Height = 6 });
        page.Ink.Add(new ExportInk { Outline = stroke.GetGeometry().GetFlattenedPathGeometry(), Color = Colors.Black });
        var file = Path.Combine(folder, "Manual break and print margins.pdf");
        NotebookFiles.Write(file, null, output => PdfExport.Write(output, page, vertical, 0, vertical.Count - 1, true, true));
        var range = Path.Combine(folder, "Selected sheet.pdf");
        NotebookFiles.Write(range, null, output => PdfExport.Write(output, page, vertical, 1, 1, true, true));
        var pdf = Encoding.ASCII.GetString(File.ReadAllBytes(file));
        if (!pdf.Contains("/Count 3") || !pdf.Contains("/MediaBox [0 0 612 792]") ||
            !Encoding.ASCII.GetString(File.ReadAllBytes(range)).Contains("/Count 1"))
            throw new InvalidOperationException("The PDF media box or sheet range does not match the shared layout.");
    }

    private static bool Near(double first, double second) { return Math.Abs(first - second) < .01; }
}
