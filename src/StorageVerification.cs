using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Linq;

internal sealed partial class Noteleaf
{
    private static void RunStorageFixtureProcess(string[] args)
    {
        string file = Path.GetFullPath(args[1]);
        string folder = Path.GetDirectoryName(file);
        if (Path.GetFileName(file) != "fixture.noteleaf" || !File.Exists(Path.Combine(folder, ".noteleaf-test")))
        {
            Environment.ExitCode = 90;
            return;
        }
        if (args[0] == "--verify-storage-reopen")
        {
            new Application();
            var window = new Noteleaf(file);
            try
            {
                if (!window.Save()) throw new IOException("The recovered notebook could not be promoted.");
                File.WriteAllText(Path.Combine(folder, "restart-receipt.txt"), window.current.Title);
            }
            finally { window.Close(); }
            return;
        }
        var notebook = LoadNotebookFile(file);
        notebook.Sections[0].Pages[0].Title = "Recovered checkpoint";
        notebook.Revision++;
        notebook.SavedUtc = DateTime.UtcNow;
        NotebookFiles.Publish(file, file + ".bak", stream =>
        {
            if (args[2] == "partial")
            {
                stream.WriteByte(60);
                ((FileStream)stream).Flush(true);
                Environment.Exit(91);
            }
            Serializer.Serialize(stream, notebook);
        }, () => Environment.Exit(92));
    }

    private static void RunStorageChild(string command, string file, string stage, int expected)
    {
        using (var process = Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,
            command + " \"" + file + "\" " + stage) { UseShellExecute = false, CreateNoWindow = true }))
        {
            if (!process.WaitForExit(15000))
            {
                process.Kill();
                throw new IOException("The isolated save/restart test did not finish.");
            }
            if (process.ExitCode != expected) throw new IOException("Unexpected save/restart test exit code " + process.ExitCode + ".");
        }
    }

    private void VerifyExportAndStorage(string reportPath, List<string> report)
    {
        var folder = Path.Combine(Path.GetDirectoryName(reportPath), "export-verification");
        Directory.CreateDirectory(folder);
        VerifyExportFormats(folder, report);
        var recovery = Path.Combine(Path.GetDirectoryName(reportPath), "storage-verification");
        Directory.CreateDirectory(recovery);
        File.WriteAllText(Path.Combine(recovery, ".noteleaf-test"), "Isolated save and restart fixture");
        var file = Path.Combine(recovery, "fixture.noteleaf");
        var snapshot = book.CaptureForSave();
        snapshot.FormatVersion = NotebookFormat;
        snapshot.Revision = 10;
        snapshot.Sections[0].Pages[0].Title = "Last committed save";
        NotebookFiles.Write(file, null, stream => Serializer.Serialize(stream, snapshot));
        byte[] original = File.ReadAllBytes(file);
        RunStorageChild("--verify-storage-write", file, "partial", 91);
        if (!File.ReadAllBytes(file).SequenceEqual(original) || File.Exists(NotebookFiles.Pending(file)))
            throw new IOException("A partial save touched the original or published an incomplete checkpoint.");
        RunStorageChild("--verify-storage-reopen", file, "verify", 0);
        string receipt = Path.Combine(recovery, "restart-receipt.txt");
        if (File.ReadAllText(receipt) != "Last committed save")
            throw new IOException("Restart after a partial write did not reopen the committed notebook.");

        original = File.ReadAllBytes(file);
        RunStorageChild("--verify-storage-write", file, "checkpoint", 92);
        if (!File.ReadAllBytes(file).SequenceEqual(original) || !File.Exists(NotebookFiles.Pending(file)))
            throw new IOException("An interruption between checkpoint and publication discarded the checkpoint or altered the committed file.");
        RunStorageChild("--verify-storage-reopen", file, "verify", 0);
        if (File.ReadAllText(receipt) != "Recovered checkpoint" || File.Exists(NotebookFiles.Pending(file)) ||
            !Directory.GetFiles(recovery, "fixture.noteleaf.recovery-*").Any(backup => File.ReadAllBytes(backup).SequenceEqual(original)))
            throw new IOException("Recovery did not promote the complete checkpoint and preserve the preceding notebook.");

        var live = new Noteleaf(file);
        try
        {
            live.current.Title = "First queued edit";
            live.ScheduleSave();
            live.StartSave();
            live.current.Title = "Edit made during background save";
            live.ScheduleSave();
            if (!live.Save()) throw new IOException("The queued edit could not be saved.");
            var latest = LoadNotebookFile(file);
            if (latest.Sections[0].Pages[0].Title != live.current.Title ||
                LoadNotebookFile(file + ".bak").Sections[0].Pages[0].Title != "First queued edit")
                throw new IOException("Background saving lost an edit, or the previous version captured the wrong revision.");
        }
        finally { live.Close(); }

        var date = DateTime.UtcNow.AddHours(2);
        for (int entry = 0; entry < 10; entry++) NotebookFiles.Archive(file, date.AddMinutes(6 * entry));
        var history = NotebookFiles.History(file);
        if (history.Length != 8) throw new IOException("Dated version retention did not keep the eight newest snapshots.");
        File.WriteAllText(file, "damaged fixture primary");
        RunStorageChild("--verify-storage-reopen", file, "verify", 0);
        if (File.ReadAllText(receipt) != "First queued edit") throw new IOException("The immediate backup was not recovered.");
        File.WriteAllText(file, "damaged fixture primary again");
        File.WriteAllText(file + ".bak", "damaged fixture backup");
        RunStorageChild("--verify-storage-reopen", file, "verify", 0);
        if (File.ReadAllText(receipt) != "Edit made during background save")
            throw new IOException("Dated history was not used after the primary and immediate backup were damaged.");

        var unreadable = Path.Combine(recovery, "unreadable.noteleaf");
        const string damaged = "isolated unreadable original";
        File.WriteAllText(unreadable, damaged);
        try { new Noteleaf(unreadable); throw new IOException("An unreadable notebook was opened as an example."); }
        catch (NotSupportedException) { }
        if (File.ReadAllText(unreadable) != damaged) throw new IOException("The unreadable notebook was overwritten.");
        var newer = Path.Combine(recovery, "newer.noteleaf");
        snapshot.FormatVersion = NotebookFormat + 1;
        NotebookFiles.Write(newer, null, stream => Serializer.Serialize(stream, snapshot));
        NotebookFiles.Write(newer + ".bak", null, stream => Serializer.Serialize(stream, LoadNotebookFile(file)));
        try { new Noteleaf(newer); throw new IOException("A newer notebook was opened through an older backup."); }
        catch (NotSupportedException) { }

        var previous = Path.Combine(recovery, "format-six.noteleaf");
        snapshot.FormatVersion = 6;
        snapshot.Revision = 0;
        NotebookFiles.Write(previous, null, stream => Serializer.Serialize(stream, snapshot));
        var oldBytes = File.ReadAllBytes(previous);
        var upgraded = new Noteleaf(previous);
        try
        {
            if (!upgraded.Save() || LoadNotebookFile(previous).FormatVersion != NotebookFormat ||
                !File.ReadAllBytes(previous + ".pre-v" + NotebookFormat + ".bak").SequenceEqual(oldBytes))
                throw new IOException("The format upgrade did not keep an exact copy of the old file.");
        }
        finally { upgraded.Close(); }
        report.Add("Separate Noteleaf processes passed interruption before checkpoint publication, interruption after a complete checkpoint, restart promotion, and preservation of the preceding file.");
        report.Add("An edit made during background saving survived. Prior-save recovery, corrupt-primary-and-backup recovery from dated history, eight-version retention, exact pre-upgrade backup, and protection of unreadable and newer-format notebooks passed.");
    }

    private void VerifyExportFormats(string folder, List<string> report)
    {
        var sample = new Noteleaf(Path.Combine(folder, "sample.xml")) { ShowActivated = false, Width = 1260, Height = 820 };
        sample.Show();
        try
        {
            sample.UseAppearance("Light");
            var paper = sample.paperOptions.Copy();
            paper.Mode = SheetMode.InfiniteVertical;
            paper.Template = "Square grid";
            var printing = sample.printSettings.Copy();
            printing.PageNumbers = true;
            printing.Breaks.Add(530);
            printing.Margins.Left = 38;
            printing.Margins.Right = 26;
            printing.Margins.Top = 39;
            printing.Margins.Bottom = 44;
            sample.ApplyPaper(paper, printing);
            sample.AddReviewWriting();
            sample.AddVerificationStroke(new Point(302, 490), new Point(585, 605), false, false);
            sample.AddVerificationStroke(new Point(120, 585), new Point(360, 585), true, false);
            sample.Commit();
            sample.UpdateLayout();

            var review = new ExportReview(sample);
            SheetLayout layout;
            try
            {
                review.SetPreviewOptions(DocumentExportKind.Pdf, 0, 1, true, 0);
                if (!review.Ready) throw new InvalidOperationException("The landscape PDF could not be previewed.");
                layout = review.PreviewLayout;
                if (layout.Count < 2 || layout.Sheet(0).Bottom != 530 || layout.Sheet(1).Top != 530 ||
                    layout.Size.Width <= layout.Size.Height)
                    throw new InvalidOperationException("Export preview did not preserve the manual sheet break.");
                review.Window.ShowActivated = false;
                review.Window.Show();
                review.Window.UpdateLayout();
                sample.Dispatcher.Invoke(new Action(delegate { }), DispatcherPriority.Background);
                SavePng(Render((FrameworkElement)review.Window.Content, 1), Path.Combine(folder, "Export preview.png"));
                sample.CommitExportLayout(review.PreviewPrinting, review.PlannedSize);
                var live = sample.CanvasSheets();
                if (live.Count != layout.Count || Enumerable.Range(0, live.Count).Any(index => live.Sheet(index) != layout.Sheet(index)) ||
                    live.Margins != layout.Margins || live.PrintScale != layout.PrintScale)
                    throw new InvalidOperationException("Visible canvas guides differ from the layout used by PDF export.");
            }
            finally { review.Window.Close(); }

            var document = sample.PrepareExport("White");
            var pdf = Path.Combine(folder, "Landscape sheets.pdf");
            var png = Path.Combine(folder, "Sheet 1 at 150 DPI.png");
            var jpeg = Path.Combine(folder, "Sheet 2 at 200 DPI.jpg");
            var svg = Path.Combine(folder, "Sheet 1 vector.svg");
            var zip = Path.Combine(folder, "Numbered PNG sheets.zip");
            var first = new ExportSurface(layout, Rect.Empty, 0);
            var second = new ExportSurface(layout, Rect.Empty, 1);
            ExportSurfaces.OnExportThread(() =>
            {
                NotebookFiles.Write(pdf, null, stream => PdfExport.Write(stream, document, layout, 0, 1, true, true));
                NotebookFiles.Write(png, null, stream => ExportSurfaces.WriteArtwork(stream, DocumentExportKind.Png, document, first, 150, true, true, true));
                NotebookFiles.Write(jpeg, null, stream => ExportSurfaces.WriteArtwork(stream, DocumentExportKind.Jpeg, document, second, 200, true, false, true));
                NotebookFiles.Write(svg, null, stream => ExportSurfaces.WriteArtwork(stream, DocumentExportKind.Svg, document, first, 96, true, false, true));
                NotebookFiles.Write(zip, null, stream => ExportSurfaces.WriteImageBundle(stream, "Signal sampling", ".png", DocumentExportKind.Png,
                    document, layout, 0, 1, 96, true, false, true));
            }).GetAwaiter().GetResult();
            var pngImage = DecodeImage(File.ReadAllBytes(png));
            var jpegImage = DecodeImage(File.ReadAllBytes(jpeg));
            var target = ExportSurfaces.PixelSize(layout.Size, 150);
            if (pngImage.PixelWidth != target.Width || pngImage.PixelHeight != target.Height || Math.Abs(pngImage.DpiX - 150) > .3 ||
                PixelAt(pngImage, 0, 0).A != 0 || Math.Abs(jpegImage.DpiX - 200) > .3 ||
                jpegImage.PixelWidth != ExportSurfaces.PixelSize(layout.Size, 200).Width)
                throw new InvalidOperationException("Raster export lost the requested resolution or transparent margin.");
            var graphic = XDocument.Load(svg);
            XNamespace ns = "http://www.w3.org/2000/svg", xlink = "http://www.w3.org/1999/xlink";
            var image = graphic.Descendants(ns + "image").FirstOrDefault();
            if (!graphic.Descendants(ns + "path").Any() || !graphic.Descendants(ns + "text").Any() || image == null)
                throw new InvalidOperationException("SVG did not preserve ink as vectors, page number, and image separately.");
            string encoded = image.Attribute(xlink + "href").Value.Split(',')[1];
            var embedded = DecodeImage(Convert.FromBase64String(encoded));
            if (embedded.PixelWidth != document.Images[0].Source.PixelWidth || embedded.PixelHeight != document.Images[0].Source.PixelHeight)
                throw new InvalidOperationException("SVG downsampled its source image.");
            using (var stream = File.OpenRead(zip))
            using (var entries = new ZipArchive(stream))
            {
                if (entries.Entries.Count != 2 || entries.GetEntry("Signal sampling-sheet-002.png") == null)
                    throw new InvalidOperationException("The numbered raster range did not create two individually named images.");
            }
            var native = Path.Combine(folder, "Editable export.noteleaf");
            var editable = sample.book.CaptureForSave();
            editable.FormatVersion = NotebookFormat;
            NotebookFiles.Write(native, null, stream => Serializer.Serialize(stream, editable));
            var loaded = LoadNotebookFile(native);
            ValidateNotebook(loaded);
            if (!loaded.Sections[0].Pages[0].Content.Print.Breaks.Contains(530) ||
                loaded.Sections[0].Pages[0].Content.StoredInk.Restore().Count < 2 ||
                !loaded.Sections[0].Pages[0].Content.Pictures[0].Bytes.SequenceEqual(sample.current.Content.Pictures[0].Bytes))
                throw new InvalidOperationException("The native export lost editable ink, pagination, or original image data.");
        }
        finally { sample.Close(); }
        report.Add("Live landscape preview and canvas shared exact manual boundaries, sheet rectangles, margins and scale. Exported a selected two-sheet PDF, transparent 150 DPI PNG, 200 DPI JPEG, vector SVG with full-resolution images, numbered raster ZIP and editable notebook.");
    }
}
