using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

internal sealed partial class Noteleaf
{
    private void VerifyObjectTools(string reportPath, List<string> report)
    {
        VerifyRecognition(report);
        VerifyEraseTransactions(report);
        var folder = Path.Combine(Path.GetDirectoryName(reportPath), "object-verification");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "notebook.xml");
        var sample = new Noteleaf(path);
        string id = sample.current.Id;
        try
        {
            var originalImage = sample.PageElements().Single();
            var ink = sample.AddVerificationStroke(new Point(115, 480), new Point(305, 518), false, false);
            var highlight = sample.AddVerificationStroke(new Point(140, 530), new Point(290, 530), true, false);
            var shape = sample.AddVerificationStroke(new Point(130, 555), new Point(292, 650), false, true);
            var writing = new PageText { Text = "y = 2x + 3\nTherefore x = 4", Width = 180, Height = 58, X = 328, Y = 490,
                FontSize = 19, Layer = sample.nextObjectLayer++ };
            sample.AddTextElement(writing);
            sample.Commit();
            var textObject = sample.PageElements().Single(item => item.Kind == ObjectFilter.Text);
            var editable = sample.PageItems().ToArray();
            if (editable.Length != 5 || editable.Select(item => item.Kind).Distinct().Count() != 5 || !originalImage.Hit(Center(originalImage.Bounds), 1))
                throw new InvalidOperationException("Mixed content was not classified and hit-tested as five distinct types.");
            sample.book.Tools.SelectionFilters = ObjectFilter.Ink | ObjectFilter.Image;
            if (editable.Count(sample.MatchesFilter) != 2 || !sample.MatchesFilter(ink) || sample.MatchesFilter(shape) || sample.MatchesFilter(highlight))
                throw new InvalidOperationException("Object selection filters included an excluded type.");
            var lasso = new Rect(90, 465, 242, 83);
            var corners = new List<Point> { lasso.TopLeft, lasso.TopRight, lasso.BottomRight, lasso.BottomLeft };
            var outline = PageItem.Polygon(corners, true);
            if (!ink.InSelection(corners, outline) || shape.InSelection(corners, outline) || originalImage.InSelection(corners, outline))
                throw new InvalidOperationException("The region selected a shape or image outside the writing sample.");

            sample.book.Tools.SelectionFilters = ObjectFilter.All;
            var pair = new[] { originalImage, ink };
            sample.SelectItems(pair);
            sample.SetGroup(pair, true);
            var group = originalImage.Group;
            if (group == null || ink.Group != group) throw new InvalidOperationException("The mixed group did not share an identity.");
            sample.SetLocked(pair, true);
            sample.DeleteSelection();
            if (sample.PageItems().Count() != 5 || pair.Any(item => !item.Locked)) throw new InvalidOperationException("Locked objects could be deleted.");
            sample.SetLocked(pair, false);
            var before = ObjectBounds(pair);
            int pressurePoints = ink.Stroke.StylusPoints.Count;
            float factor = ink.Stroke.StylusPoints[0].PressureFactor;
            var transform = Matrix.Identity;
            transform.ScaleAt(.81, .83, before.Left, before.Top);
            transform.RotateAt(8, before.Left + 90, before.Top + 60);
            transform.Translate(24, 39);
            sample.TransformSelection(pair, transform);
            if (ink.Stroke.StylusPoints.Count != pressurePoints || ink.Stroke.StylusPoints[0].PressureFactor != factor ||
                originalImage.Transform.IsIdentity || Near(originalImage.Transform.M12, 0))
                throw new InvalidOperationException("Rotation or resizing lost vector ink or the screenshot transform.");
            sample.RecolorObjects(new[] { ink, shape, textObject }, Colors.Crimson);
            sample.SetSelectionWidth(new[] { ink, shape }, 5);
            sample.ReorderSelection(pair, true);
            var ordering = sample.PageItems().ToArray();
            if (ordering[ordering.Length - 2].Key != originalImage.Key || ordering.Last().Key != ink.Key ||
                ink.Stroke.DrawingAttributes.Color != Colors.Crimson || !Near(ink.Stroke.DrawingAttributes.Width, 5))
                throw new InvalidOperationException("Mixed layer order, color, or nib thickness failed.");

            var payload = sample.SelectionPayload();
            NoteContent decoded;
            using (var xml = new MemoryStream())
            {
                SelectionSerializer.Serialize(xml, payload);
                xml.Position = 0;
                decoded = (NoteContent)SelectionSerializer.Deserialize(xml);
            }
            sample.PastePayload(decoded, true);
            var pasted = sample.SelectedItems().ToArray();
            if (pasted.Length != 2 || pasted.Any(item => item.Group == group || string.IsNullOrEmpty(item.Group)) || sample.PageItems().Count() != 7)
                throw new InvalidOperationException("A copied mixed group did not paste with separate metadata and intact vector ink.");
            sample.Travel(sample.undo, sample.redo);
            if (sample.PageItems().Count() != 5) throw new InvalidOperationException("Undo did not remove the pasted selection.");
            sample.Travel(sample.redo, sample.undo);
            if (sample.PageItems().Count() != 7) throw new InvalidOperationException("Redo did not restore the pasted selection.");
            var export = sample.PrepareExport();
            if (export.Images.Count != 2 || export.Ink.Count != 5 || !export.Images.All(image => image.ImageMap.HasValue) ||
                !export.Objects.Any(item => item is ExportInk && ((ExportInk)item).Color == Colors.Crimson))
                throw new InvalidOperationException("The export did not contain the mixed scene and vector text.");
            var sheets = sample.CanvasSheets();
            NotebookFiles.Write(Path.Combine(folder, "Mixed selection.pdf"), null, output => PdfExport.Write(output, export, sheets, 0, 0, true));
            SavePng(sample.CaptureArea(new Rect(25, 35, 790, 700), 1), Path.Combine(folder, "Mixed selection.png"));
            if (!sample.Save()) throw new IOException("Could not save the mixed notebook.");
        }
        finally { sample.Close(); }

        var restored = new Noteleaf(path);
        try
        {
            var items = restored.PageItems().ToArray();
            if (restored.current.Id != id || items.Length != 7 || items.Count(item => item.Kind == ObjectFilter.Text) != 1 ||
                items.Count(item => item.Kind == ObjectFilter.Shape) != 1 || !items.Any(item => item.Kind == ObjectFilter.Image && !Near(item.Transform.M12, 0)) ||
                items.Where(item => item.Group != null).Select(item => item.Group).Distinct().Count() != 2)
                throw new InvalidOperationException("Object types, groups, or rotated images were lost after reopening.");
        }
        finally { restored.Close(); RefreshAppearance(ResolveDark()); }
        report.Add("Mixed screenshots, handwriting, highlights, shapes, and text passed classification, selection, group locks, affine edits, color, ink width, layer order, clipboard serialization, undo, redo, reopen, and vector PDF export.");
    }

    private void VerifyEraseTransactions(List<string> report)
    {
        var ink = new Stroke(new StylusPointCollection(new[] { new Point(80, 660), new Point(350, 660) }));
        var highlight = new Stroke(ink.StylusPoints.Clone(), PenStyles.Attributes(PenStyles.Create(PenKind.Highlighter), paperTone));
        var swipe = new[] { new Point(225, 643), new Point(225, 678) };
        var partial = ink.GetEraseResult(swipe, new EllipseStylusShape(EraserDiameter(24, EraserMode.Partial), 24));
        var precise = ink.GetEraseResult(swipe, new EllipseStylusShape(EraserDiameter(24, EraserMode.Precision), EraserDiameter(24, EraserMode.Precision)));
        if (partial.Count != 2 || precise.Count != 2 || partial.Sum(stroke => stroke.GetBounds().Width) >= precise.Sum(stroke => stroke.GetBounds().Width) ||
            !CanErase(ink, EraserMode.Whole) || CanErase(ink, EraserMode.Highlighter) || !CanErase(highlight, EraserMode.Highlighter))
            throw new InvalidOperationException("Whole, partial, precision, or highlighter-only erasing did not have distinct behavior.");
        var item = new PageItem(highlight);
        item.Locked = true;
        if (EraserModes.Any(mode => CanErase(highlight, mode))) throw new InvalidOperationException("A locked stroke was exposed to the eraser.");
        AddNote();
        var page = current;
        canvas.Strokes.Add(new PageStroke(ink));
        Commit();
        canvas.Strokes.Clear();
        foreach (var fragment in precise) canvas.Strokes.Add(fragment);
        pendingGesture = true;
        FinishGesture();
        Travel(undo, redo);
        if (canvas.Strokes.Count != 1) throw new InvalidOperationException("Undo did not restore the entire partially erased stroke.");
        Travel(redo, undo);
        if (canvas.Strokes.Count != 2) throw new InvalidOperationException("Redo did not restore both eraser fragments.");
        SetTool("Pen");
        holdPreview = new[] { new Point(160, 735), new Point(385, 735) };
        holdKind = "Line";
        var incoming = new Stroke(new StylusPointCollection(new[] { new Point(160, 735), new Point(270, 742), new Point(385, 735) }));
        canvas.Strokes.Add(incoming);
        CollectPageStroke(canvas, new InkCanvasStrokeCollectedEventArgs(incoming));
        if (new PageItem(canvas.Strokes.Last()).Kind != ObjectFilter.Shape) throw new InvalidOperationException("A hold-assisted stroke did not become a vector shape.");
        Travel(undo, redo);
        if (canvas.Strokes.Count != 2) throw new InvalidOperationException("Undo did not remove the recognized shape as one action.");
        Travel(redo, undo);
        if (new PageItem(canvas.Strokes.Last()).Kind != ObjectFilter.Shape || canvas.Strokes.Last().StylusPoints.Count != 2)
            throw new InvalidOperationException("Redo did not restore the straightened stroke and its shape type.");
        // Remove the temporary page without leaving an entry in the user's recently deleted list.
        CloseTab(activeTab);
        activeSection.Pages.Remove(page);
        RebuildSections();
        RebuildPageList();
        report.Add("Whole, partial, precision, and highlighter-only eraser rules, locked stroke protection, fragment undo/redo, and hold-shape undo/redo passed.");
    }

    private void PrepareObjectReview(string folder)
    {
        Topmost = true;
        WindowState = WindowState.Maximized;
        ContentRendered += delegate
        {
            if (current.Content.TextObjects.Count == 0)
            {
                var heading = new PageText { Text = "Sampling rate and replicas", X = 108, Y = 429,
                    Width = 320, Height = 33, FontSize = 22, Layer = nextObjectLayer++ };
                AddTextElement(heading);
                AddVerificationStroke(new Point(109, 479), new Point(335, 479), true, false);
                AddVerificationStroke(new Point(128, 568), new Point(340, 627), false, true);
                AddReviewWriting();
                Commit();
            }
            UseAppearance("Light");
            SetTool("Lasso");
            SelectItems(PageItems().Where(item => item.Kind == ObjectFilter.Image || item.Kind == ObjectFilter.Ink));
            int stage = 0;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(480) };
            timer.Tick += delegate
            {
                timer.Stop();
                if (stage == 0)
                {
                    SavePng(Render((FrameworkElement)Content, 1), Path.Combine(folder, "Mixed selection.png"));
                    UseAppearance("Dark");
                    ShowSelectionTools(toolButtons["Lasso"]);
                }
                else if (stage == 1)
                {
                    SavePng(Render((FrameworkElement)popover.Child, 1), Path.Combine(folder, "Selection filters.png"));
                    ClosePopover();
                    ChangeEraserMode(EraserMode.Precision);
                    ShowEraserDetails(toolButtons["Eraser"]);
                }
                else
                {
                    SavePng(Render((FrameworkElement)popover.Child, 1), Path.Combine(folder, "Precision eraser.png"));
                    ClosePopover();
                    verificationPreviewFolder = folder;
                    ShowGestureSettings();
                    verificationPreviewFolder = null;
                    Close();
                    return;
                }
                stage++;
                timer.Start();
            };
            timer.Start();
        };
    }

    private void AddReviewWriting()
    {
        // Compact handwritten-style vector notation beneath the supplied problem image.
        double[][] marks =
        {
            new[] { 123d,514,142,509,152,511,136,522,133,530,142,532,155,527 },
            new[] { 158d,518,158,537,166,537 }, new[] { 175d,519,196,519 }, new[] { 175d,527,196,527 },
            new[] { 210d,513,224,511,213,515,211,523,221,519,228,525,225,533,213,537 },
            new[] { 237d,511,247,510,254,516,251,529,245,535,238,532,234,523,237,511 },
            new[] { 263d,511,260,521,261,534 }, new[] { 275d,510,272,535 }, new[] { 262d,523,273,522 },
            new[] { 285d,519,299,518,289,526,286,534,302,532 }
        };
        var pen = PenStyles.Attributes(PenStyles.Create(PenKind.Ballpoint), paperTone);
        pen.Width = pen.Height = 2.5;
        foreach (double[] mark in marks)
        {
            var points = Enumerable.Range(0, mark.Length / 2).Select(index => new Point(mark[index * 2], mark[index * 2 + 1]));
            var stroke = new PageStroke(new Stroke(new StylusPointCollection(points), pen.Clone()));
            new PageItem(stroke).Layer = nextObjectLayer++;
            canvas.Strokes.Add(stroke);
        }
    }

    private PageItem AddVerificationStroke(Point start, Point end, bool highlighter, bool shape)
    {
        var attributes = PenStyles.Attributes(PenStyles.Create(highlighter ? PenKind.Highlighter : PenKind.Fountain), paperTone);
        IEnumerable<Point> points = shape ? ShapePoints("Rectangle", start, end) : new[] { start, end };
        var stroke = new PageStroke(new Stroke(new StylusPointCollection(points), attributes));
        if (shape) PageItem.MarkShape(stroke, "Rectangle");
        var item = new PageItem(stroke) { Layer = nextObjectLayer++ };
        canvas.Strokes.Add(stroke);
        return item;
    }

    private static void VerifyRecognition(List<string> report)
    {
        var strike = Enumerable.Range(0, 30).Select(i => new Point(30 + i * 4, 84 + i * .02)).ToArray();
        var zigzag = Enumerable.Range(0, 20).Select(i => new Point(20 + i * 5, i % 2 == 0 ? 90 : 111)).ToArray();
        VerifyScribble();
        string kind;
        Point[] geometry;
        if (!GestureRecognition.Recognize(strike, true, false, out kind, out geometry) || kind != "Line" || geometry.Length != 2)
            throw new InvalidOperationException("The hold gesture did not straighten a line.");
        var ellipse = ShapePoints("Ellipse", new Point(20, 20), new Point(146, 100)).ToArray();
        if (!GestureRecognition.Recognize(ellipse, false, true, out kind, out geometry) || kind != "Ellipse")
            throw new InvalidOperationException("The hold gesture did not recognize an ellipse.");
        var rectangle = TracePolygon(new[] { new Point(20, 20), new Point(160, 20), new Point(160, 96), new Point(20, 96) });
        var triangle = TracePolygon(new[] { new Point(71, 15), new Point(145, 99), new Point(18, 99) });
        if (!GestureRecognition.Recognize(rectangle, false, true, out kind, out geometry) || kind != "Rectangle" ||
            !GestureRecognition.Recognize(triangle, false, true, out kind, out geometry) || kind != "Triangle" ||
            GestureRecognition.Recognize(zigzag, true, true, out kind, out geometry))
            throw new InvalidOperationException("The hold gesture did not separate closed shapes from ordinary ink.");
        if (EraserDiameter(14, EraserMode.Precision) >= EraserDiameter(14, EraserMode.Partial))
            throw new InvalidOperationException("The precision eraser did not use a smaller hit area.");
        report.Add("Conservative scribble and draw-and-hold recognition passed for strikes, dense math-like traces, long underlines, lines, rectangles, triangles, and ellipses.");
    }

    private static void VerifyScribble()
    {
        // A word and the scribble over it, recorded from a real pen.
        var wordStart = ReadTrace("116,663 117,659 117,663 118,668 118,674 118,679 118,683 119,686 121,684 123,682 123,680");
        var wordEnd = ReadTrace("133,661 133,659 132,663 131,667 128,671 126,675 126,677 128,675 131,672 135,669 139,668 140,673 140,679 144,678 148,671 153,663 157,657 159,654 156,661 154,670 154,675 156,677 162,677 167,675 171,672 174,675 175,680 179,682 185,679 191,675 198,671 203,670 206,672 208,675 212,676 216,673 220,670");
        var real = ReadTrace("111,663 112,657 118,649 126,641 131,639 129,644 125,653 119,663 115,669 113,675 117,675 125,669 131,664 139,656 147,650 151,646 150,650 147,658 143,664 139,675 136,683 135,688 139,683 144,674 151,665 157,659 161,656 163,659 161,666 157,676 153,685 152,690 156,683 162,676 172,664 180,657 188,649 193,646 193,651 188,663 184,672 181,679 184,680 189,675 195,669 203,662 208,662 205,671 201,680 197,688 195,690 199,684 207,674 218,663 227,655 233,653 232,660 228,668 226,675 227,680 236,678 245,677 254,679");
        CheckScribble("recorded scribble", real, 2, wordStart, wordEnd);
        Func<double, double, double, double, double, Point[]> wave = (x, y, height, cycles, width) => Enumerable.Range(0, 61)
            .Select(i => new Point(x + i * width / 60, y + Math.Sin(i / 60.0 * cycles * 2 * Math.PI) * height)).ToArray();
        Func<double, double, int, Point[]> rounds = (width, height, count) => Enumerable.Range(0, 40 * count + 1)
            .Select(i => new Point(150 + Math.Cos(i * Math.PI / 20) * width, 300 + Math.Sin(i * Math.PI / 20) * height)).ToArray();
        var word = wave(120, 300, 12, 4, 60);
        var axis = new[] { new Point(60, 300), new Point(260, 300) };
        var bar = new[] { new Point(125, 300), new Point(175, 300) };
        CheckScribble("slanted strokes across", Across(6, 34, 12, 10), 1, word);
        CheckScribble("upright strokes across", Across(8, 34, 9, 2), 1, word);
        CheckScribble("few wide strokes", Across(5, 40, 14, 14), 1, word);
        CheckScribble("four in place", Scrub(4, 80, 18, 0), 1, word);
        CheckScribble("flat", Scrub(5, 80, 10, 0), 1, word);
        CheckScribble("slanted in place", Scrub(5, 80, 20, 30), 1, word);
        CheckScribble("steep in place", Scrub(5, 60, 40, 80), 1, word);
        CheckScribble("four rounds", rounds(45, 10, 4), 1, word);
        CheckScribble("neighbors", Scrub(5, 80, 10, 0), 1, word, wave(210, 300, 12, 4, 60), wave(120, 342, 12, 4, 60));
        CheckScribble("neighbors, moving across", Across(6, 34, 12, 10), 1, word, wave(215, 300, 12, 4, 60), wave(120, 345, 12, 4, 60));
        CheckScribble("underline", Scrub(5, 80, 14, 0), 1, word, new[] { new Point(60, 318), new Point(260, 318) });
        CheckScribble("fraction bar", Across(7, 30, 10, 12), 1, bar);
        CheckScribble("minus", Scrub(5, 40, 14, 0), 1, new[] { new Point(145, 300), new Point(156, 300) });
        CheckScribble("dot", Scrub(5, 40, 14, 0), 1, new[] { new Point(150, 300) });
        // Each level erases at its own number of strokes and not below it. The recorded scribble works at every level.
        for (int effort = 0; effort < GestureRecognition.ScribbleLevels.Length; effort++)
        {
            int level = GestureRecognition.ScribbleLevels[effort], strokes = GestureRecognition.ScribbleStrokes(level);
            bool graph;
            if (GestureRecognition.ScribbleEffort(level) != effort || GestureRecognition.ScribblePasses(Scrub(strokes, 80, 18, 0), level, out graph).Count == 0 ||
                GestureRecognition.ScribblePasses(Scrub(strokes - 1, 80, 18, 0), level, out graph).Count != 0 || GestureRecognition.ScribblePasses(real, level, out graph).Count == 0)
                throw new InvalidOperationException("Scribble effort " + effort + " did not match its number of strokes.");
        }
        CheckScribble("strike", TraceOpen(new[] { new Point(115, 300), new Point(185, 301) }), 0, word);
        CheckScribble("three strokes", Scrub(3, 80, 16, 0), 0, word);
        CheckScribble("thickened line", Scrub(6, 56, 3, 0), 0, bar);
        CheckScribble("circle twice", rounds(45, 26, 2), 0, word);
        CheckScribble("tight circle twice", rounds(42, 14, 2), 0, word);
        CheckScribble("letter", TraceOpen(new[] { new Point(130, 320), new Point(134, 280), new Point(150, 314), new Point(166, 280), new Point(170, 320) }), 0, word);
        CheckScribble("sine on axis", wave(70, 300, 40, 4, 180), 0, axis);
        CheckScribble("dense sine on axis", wave(70, 300, 40, 7, 180), 0, axis);
        CheckScribble("sine on sine", wave(70, 300, 40, 5, 180), 0, wave(70, 300, 40, 1, 180));
        CheckScribble("resistor on wire", Across(7, 24, 8, 0), 0, axis);
        CheckScribble("writing beside", word, 0, wave(230, 300, 12, 4, 60));
    }

    // The scribble must remove exactly the first targets, as many as expected.
    private static void CheckScribble(string name, Point[] trace, int expected, params Point[][] targets)
    {
        var strokes = targets.Select(points => new Stroke(new StylusPointCollection(points))).ToArray();
        var removed = GestureRecognition.ScribbleTargets(trace, strokes, 35);
        if (removed.Count != expected || !strokes.Take(expected).All(removed.Contains))
            throw new InvalidOperationException("Scribble check failed: " + name + ". Removed " + removed.Count + ", expected " + expected + ".");
    }

    private static Point[] ReadTrace(string text)
    {
        return text.Split(' ').Select(Point.Parse).ToArray();
    }

    // Slanted strokes that move across. Lean is how far each one tips sideways.
    private static Point[] Across(int count, double height, double step, double lean)
    {
        return TraceOpen(Enumerable.Range(0, count + 1).Select(i =>
            new Point(150 - count * step / 2 + i * step + (i % 2 == 0 ? -lean : lean) / 2, 300 + (i % 2 == 0 ? height : -height) / 2)).ToArray());
    }

    // Back and forth strokes in one place, centered on 150, 300.
    private static Point[] Scrub(int count, double width, double height, double degrees)
    {
        double angle = degrees * Math.PI / 180;
        return TraceOpen(Enumerable.Range(0, count + 1).Select(i =>
        {
            double x = (i % 2) * width - width / 2, y = height * i / count - height / 2;
            return new Point(150 + x * Math.Cos(angle) - y * Math.Sin(angle), 300 + x * Math.Sin(angle) + y * Math.Cos(angle));
        }).ToArray());
    }
    private static Point[] TraceOpen(Point[] corners)
    {
        return Enumerable.Range(0, (corners.Length - 1) * 10 + 1).Select(i =>
        {
            int side = Math.Min(i / 10, corners.Length - 2);
            return corners[side] + (corners[side + 1] - corners[side]) * ((i - side * 10) / 10.0);
        }).ToArray();
    }

    private static Point[] TracePolygon(Point[] vertices)
    {
        var result = new List<Point>();
        for (int edge = 0; edge < vertices.Length; edge++)
        {
            Point start = vertices[edge];
            Vector line = vertices[(edge + 1) % vertices.Length] - start;
            for (int i = 0; i < 10; i++) result.Add(start + line * (i / 10.0));
        }
        result.Add(vertices[0]);
        return result.ToArray();
    }
}
