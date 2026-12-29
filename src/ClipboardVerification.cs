using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Linq;

internal sealed partial class Noteleaf
{
    private void PrepareClipboardReview()
    {
        Title = "Noteleaf clipboard review";
        ContentRendered += delegate
        {
            if (current.Title == "Clipboard sample") return;
            current.Title = titleBox.Text = "Clipboard sample";
            canvas.Children.Clear();
            canvas.Strokes.Clear();
            var title = new PageText { X = 90, Y = 120, Width = 540, Height = 60, FontSize = 37,
                Text = "Clipboard image test", Color = "#244768", Layer = nextObjectLayer++ };
            AddTextElement(title);
            AddTextElement(new PageText { X = 90, Y = 214, Width = 540, Height = 52, FontSize = 28,
                Text = "f(x) = x² + 2x + 1", Color = "#244768", Layer = nextObjectLayer++ });
            AddVerificationStroke(new Point(90, 310), new Point(445, 375), false, false);
            AddVerificationStroke(new Point(96, 434), new Point(428, 530), false, true);
            Commit();
        };
    }

    private void VerifyCanvasClipboard(string path, List<string> report)
    {
        string folder = Path.Combine(Path.GetDirectoryName(path), "clipboard-verification");
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, "notebook.xml");
        var sample = new Noteleaf(file) { ShowActivated = false, Width = 1250, Height = 790 };
        sample.Show();
        try
        {
            sample.UseAppearance("Light");
            var paper = sample.paperOptions.Copy();
            paper.Mode = SheetMode.Fixed;
            paper.Template = "Dot grid";
            var print = sample.printSettings.Copy();
            print.Size = "A3";
            if (!sample.ApplyPaper(paper, print)) throw new InvalidOperationException("The fixed capture fixture did not fit.");
            sample.canvas.Strokes.Clear();
            sample.AddReviewWriting();
            sample.AddVerificationStroke(new Point(148, 695), new Point(515, 744), false, false);
            sample.AddVerificationStroke(new Point(148, 760), new Point(515, 760), true, false);
            sample.AddVerificationStroke(new Point(182, 795), new Point(416, 884), false, true);
            sample.AddTextElement(new PageText { Text = "x² + 2x + 1 = (x + 1)²", X = 110, Y = 900,
                Width = 530, Height = 44, FontSize = 27, Color = "#143C79", Layer = sample.nextObjectLayer++ });
            sample.Commit();
            sample.UpdateLayout();

            var full = sample.PlanCanvasCapture(true);
            if (full.Region.Width != sample.canvas.ActualWidth || full.Region.Height != sample.canvas.ActualHeight)
                throw new InvalidOperationException("Fixed-page capture omitted part of the sheet.");
            var fullImage = full.Render();
            SavePng(fullImage, Path.Combine(folder, "Entire page.png"));
            byte[] baseline = PngBytes(fullImage);
            sample.UseAppearance("Dark");
            if (!PngBytes(sample.PlanCanvasCapture(true).Render()).SequenceEqual(baseline))
                throw new InvalidOperationException("Interface appearance changed the captured paper or ink.");
            sample.book.Capture.PaperPattern = false;
            if (PngBytes(sample.PlanCanvasCapture(true).Render()).SequenceEqual(baseline))
                throw new InvalidOperationException("The paper pattern preference did not change the captured PNG.");
            sample.book.Capture.PaperPattern = true;
            var viewport = sample.GetViewport();
            Point anchor = new Point(viewport.ActualWidth / 2, viewport.ActualHeight / 2);
            foreach (double zoom in new[] { .33, 1, 1.75, 4.0, 8.0 })
            {
                sample.ZoomTo(zoom, anchor, false, new Point(426, 652));
                var capture = sample.PlanCanvasCapture(false);
                Rect displayed = sample.VisiblePageBounds();
                if (capture.Region != displayed || capture.Pixels.Width > CanvasCapture.MaxSide ||
                    capture.Pixels.Width * capture.Pixels.Height > CanvasCapture.MaxPixels)
                    throw new InvalidOperationException("Visible capture did not match the zoomed and scrolled canvas.");
            }
            sample.ZoomTo(1.25, anchor, false, new Point(410, 616));
            sample.SetTool("Lasso");
            sample.SelectItems(sample.PageItems().Take(2));
            var visible = sample.PlanCanvasCapture(false).Render();
            sample.SelectItems(Enumerable.Empty<PageItem>());
            if (!PngBytes(visible).SequenceEqual(PngBytes(sample.PlanCanvasCapture(false).Render())))
                throw new InvalidOperationException("Selection handles or context toolbar appeared in the capture.");
            SavePng(visible, Path.Combine(folder, "Visible canvas.png"));

            paper = sample.paperOptions.Copy();
            paper.Mode = SheetMode.InfiniteCanvas;
            paper.Template = "Engineering grid";
            print = sample.printSettings.Copy();
            print.Breaks.Add(635);
            print.PageNumbers = true;
            sample.ApplyPaper(paper, print);
            sample.canvas.Width = 11000;
            sample.ExtendPaperHeight(50000);
            sample.UpdateLayout();
            var trimmed = sample.PlanCanvasCapture(true);
            if (trimmed.Region.Width >= sample.canvas.Width / 2 || trimmed.Region.Height >= sample.canvas.Height / 2 ||
                !trimmed.Region.Contains(sample.pageArt.OccupiedBounds))
                throw new InvalidOperationException("Infinite capture kept blank pages or dropped occupied areas.");
            byte[] plain = PngBytes(trimmed.Render());
            sample.book.Capture.PageGuides = true;
            var guides = sample.PlanCanvasCapture(true).Render();
            if (PngBytes(guides).SequenceEqual(plain))
                throw new InvalidOperationException("The PDF boundary option did not change the rendered image.");
            SavePng(guides, Path.Combine(folder, "Infinite page with PDF guides.png"));

            sample.verificationPreviewFolder = folder;
            try { sample.ShowCaptureSettings(); }
            finally { sample.verificationPreviewFolder = null; }
            var defaults = new CapturePreferences();
            var first = ReadCaptureShortcut(defaults.VisibleShortcut);
            var second = ReadCaptureShortcut(defaults.PageShortcut);
            if (!IsCaptureShortcutAvailable(first) || !IsCaptureShortcutAvailable(second) || SameCaptureShortcut(first, second) ||
                IsCaptureShortcutAvailable(ReadCaptureShortcut("Ctrl+C")) ||
                IsCaptureShortcutAvailable(ReadCaptureShortcut("Ctrl+Shift+S")) ||
                IsCaptureShortcutAvailable(ReadCaptureShortcut("Ctrl+Alt+S")))
                throw new InvalidOperationException("Capture shortcut conflict validation failed.");
            sample.book.Capture.VisibleShortcut = "Ctrl+Shift+F9";
            sample.book.Capture.Resolution = 300;
            sample.Commit();
            VerifyCaptureMigration(sample, folder);

            int strokes = 12000;
            for (int i = 0; i < strokes; i++)
            {
                double x = 90 + i % 90 * 114;
                double y = 1080 + i / 90 * 350;
                var stroke = new PageStroke(new Stroke(new StylusPointCollection(new[] { new Point(x, y), new Point(x + 18, y + 3) })));
                new PageItem(stroke).Layer = sample.nextObjectLayer++;
                sample.canvas.Strokes.Add(stroke);
            }
            sample.RebuildPageArt();
            var plan = sample.PlanCanvasCapture(true);
            BitmapSource result = null;
            var frame = new DispatcherFrame();
            int ticks = 0;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(12) };
            timer.Tick += delegate { ticks++; };
            var watch = Stopwatch.StartNew();
            var job = ExportSurfaces.OnExportThread(() => result = plan.Render());
            job.ContinueWith(ignored => sample.Dispatcher.BeginInvoke(new Action(() => frame.Continue = false)));
            timer.Start();
            Dispatcher.PushFrame(frame);
            timer.Stop();
            job.GetAwaiter().GetResult();
            if (!plan.Reduced || result == null || ticks == 0 || (long)result.PixelWidth * result.PixelHeight > CanvasCapture.MaxPixels)
                throw new InvalidOperationException("Large clipboard rendering exceeded its budget or blocked the UI dispatcher.");
            report.Add(string.Format("Rendered {0:N0} strokes into a bounded {1:N0} × {2:N0} capture in {3:N0} ms while the UI dispatcher continued ticking.",
                strokes, result.PixelWidth, result.PixelHeight, watch.ElapsedMilliseconds));

            bool pasteable = VerifyClipboardFormats(sample, visible);
            report.Add(pasteable ? "Windows read back both the PNG and bitmap posted by the clipboard worker, at the exact capture size." :
                "The verification preserved the existing Windows clipboard. PNG and bitmap encodings were validated on the isolated fixture.");
        }
        finally { sample.Close(); }
        var reopened = new Noteleaf(file);
        try
        {
            if (reopened.book.Capture.Resolution != 300 || reopened.book.Capture.VisibleShortcut != "Ctrl+Shift+F9" ||
                !reopened.book.Capture.PageGuides)
                throw new InvalidOperationException("Capture preferences did not survive reopening.");
        }
        finally { reopened.Close(); }
        report.Add("Confirmed exact viewport crop, five zoom levels, light/dark parity, fixed and infinite bounds, grid toggling, PDF guides, images, vector ink, shapes, text, and no selection UI in captures.");
        report.Add("The legacy notebook stripped retired metadata while preserving its ink, images, layout, and an exact pre-upgrade backup. Custom capture shortcuts and settings survived restart.");
    }

    private static bool VerifyClipboardFormats(Noteleaf sample, BitmapSource bitmap)
    {
        byte[] png = PngBytes(bitmap);
        byte[] dib = ScreenshotClipboard.DeviceIndependentBitmap(bitmap);
        if (png[0] != 137 || BitConverter.ToInt32(dib, 4) != bitmap.PixelWidth || BitConverter.ToInt32(dib, 8) != bitmap.PixelHeight)
            throw new InvalidDataException("A Windows clipboard image format is invalid.");
        try
        {
            var previous = Clipboard.GetDataObject();
            if (previous != null && previous.GetFormats(false).Length != 0) return false;
        }
        catch (UnauthorizedAccessException) { return false; }
        catch (System.Runtime.InteropServices.ExternalException) { return false; }
        try
        {
            var owner = new WindowInteropHelper(sample).Handle;
            ExportSurfaces.OnExportThread(() => ScreenshotClipboard.Publish(owner, bitmap, png)).GetAwaiter().GetResult();
            var pasted = Clipboard.GetImage();
            if (!Clipboard.ContainsData("PNG") || pasted == null || pasted.PixelWidth != bitmap.PixelWidth || pasted.PixelHeight != bitmap.PixelHeight)
                throw new InvalidOperationException("The Windows clipboard did not expose both expected image formats.");
            return true;
        }
        finally { Clipboard.Clear(); }
    }

    private static void VerifyCaptureMigration(Noteleaf sample, string folder)
    {
        string previous = Path.Combine(folder, "previous-format.xml");
        var before = sample.book.CaptureForSave();
        before.FormatVersion = NotebookFormat - 1;
        NotebookFiles.Write(previous, null, stream => Serializer.Serialize(stream, before));
        var fixture = XDocument.Load(previous);
        fixture.Root.Add(new XElement("Chat", new XElement("LastUrl", "https://example.invalid/old"),
            new XElement("LastPrompt", "Old prompt")));
        fixture.Root.Element("Sections").Element("Section").AddFirst(new XElement("ChatUrl", "https://example.invalid/section"));
        fixture.Descendants("Note").First().AddFirst(new XElement("ChatUrl", "https://example.invalid/page"));
        fixture.Save(previous);
        var original = File.ReadAllBytes(previous);
        var upgraded = new Noteleaf(previous);
        try
        {
            if (!upgraded.Save()) throw new IOException("The older notebook could not be migrated.");
            var document = XDocument.Load(previous);
            var restored = LoadNotebookFile(previous).Sections[0].Pages[0].Content;
            if (document.Descendants("Chat").Any() || document.Descendants("ChatUrl").Any() ||
                !original.SequenceEqual(File.ReadAllBytes(previous + ".pre-v8.bak")) ||
                !restored.Pictures[0].Bytes.SequenceEqual(sample.current.Content.Pictures[0].Bytes) ||
                !restored.Ink.SequenceEqual(sample.current.Content.Ink) ||
                restored.TextObjects.Count != sample.current.Content.TextObjects.Count ||
                restored.PaperSettings.Template != "Engineering grid" || !restored.Print.Breaks.Contains(635))
                throw new InvalidOperationException("Migrating old integration metadata changed the underlying document.");
        }
        finally { upgraded.Close(); }
    }

    private static Color PixelAt(BitmapSource source, int x, int y)
    {
        var bytes = new byte[4];
        var pixels = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        pixels.CopyPixels(new Int32Rect(x, y, 1, 1), bytes, 4, 0);
        return Color.FromArgb(bytes[3], bytes[2], bytes[1], bytes[0]);
    }
}
