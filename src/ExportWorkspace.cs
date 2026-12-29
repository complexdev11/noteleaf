using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

internal sealed partial class Noteleaf
{
    private void ShowExport()
    {
        if (current == null) return;
        FinishGesture();
        CancelZoom();
        new ExportReview(this).Window.ShowDialog();
    }

    private async void ExportNotebookCopy()
    {
        FinishGesture();
        try
        {
            if (await SaveEditableCopy(this)) SetStatus("Saved an editable notebook copy.");
        }
        catch (Exception error) { ShowNotice("Notebook copy failed", error.Message, "Close"); }
    }

    private async Task<bool> SaveEditableCopy(Window owner)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog
            { Filter = "Editable Noteleaf notebook|*.noteleaf", FileName = "Noteleaf notebook", OverwritePrompt = true };
        if (dialog.ShowDialog(owner) != true) return false;
        string destination = dialog.FileName;
        EnsureExportDestination(destination);
        var snapshot = book.CaptureForSave();
        snapshot.FormatVersion = NotebookFormat;
        snapshot.SavedUtc = DateTime.UtcNow;
        await Task.Run(() => NotebookFiles.Write(destination, null, stream => Serializer.Serialize(stream, snapshot)));
        return true;
    }

    private static bool SamePrintLayout(PagePrintSettings before, PagePrintSettings after)
    {
        return before.Size == after.Size && before.Landscape == after.Landscape && before.PageNumbers == after.PageNumbers &&
            before.FitWidth == after.FitWidth && before.Margins.Left == after.Margins.Left &&
            before.Margins.Right == after.Margins.Right && before.Margins.Top == after.Margins.Top &&
            before.Margins.Bottom == after.Margins.Bottom && before.Breaks.SequenceEqual(after.Breaks);
    }

    private void CommitExportLayout(PagePrintSettings settings, Size size)
    {
        bool previous = adjustingZoom;
        adjustingZoom = true;
        try
        {
            printSettings = settings;
            canvas.Width = size.Width;
            canvas.Height = size.Height;
            RefreshPaper();
            UpdateLayout();
            UpdateCanvasViewport();
            Commit();
        }
        finally { adjustingZoom = previous; }
    }

    private sealed class ExportReview
    {
        private readonly Noteleaf owner;
        private readonly PagePrintSettings printing;
        private readonly Rect visible, content;
        private readonly Size canvasSize;
        private readonly Image preview;
        private readonly StackPanel options, areaControls, paperControls, imageControls, sheetControls;
        private readonly ComboBox format, area, size, orientation, background;
        private readonly TextBox first, last, resolution;
        private readonly CheckBox grid, numbers;
        private readonly TextBlock sheetLabel, details, validation;
        private readonly Button save;
        private readonly List<Func<bool>> marginFields = new List<Func<bool>>();
        private readonly DispatcherTimer refreshTimer;
        private SheetLayout sheets;
        private int[] pdfSheets;
        private ExportPage artwork;
        private ExportSurface surface;
        private Size planned;
        private int pageIndex, firstIndex, lastIndex;
        private double dpi;
        private bool working, closed;

        internal Window Window { get; private set; }
        private DocumentExportKind Kind { get { return (DocumentExportKind)format.SelectedIndex; } }
        private bool Paginated { get { return Kind == DocumentExportKind.Pdf || Kind == DocumentExportKind.Notebook || area.SelectedIndex == 0; } }
        private bool Raster { get { return Kind == DocumentExportKind.Png || Kind == DocumentExportKind.Jpeg; } }
        private bool Transparent { get { return Kind != DocumentExportKind.Jpeg && background.SelectedIndex == 2; } }
        private bool PaperChanged { get { return !SamePrintLayout(owner.printSettings, printing); } }

        internal ExportReview(Noteleaf owner)
        {
            this.owner = owner;
            printing = owner.printSettings.Copy();
            canvasSize = owner.canvas.RenderSize;
            content = owner.PageContentBounds();
            visible = owner.VisiblePageBounds();
            StackPanel actions;
            var layout = ReviewLayout(out options, out actions, out preview);
            layout.ColumnDefinitions[1].Width = new GridLength(340);
            var frame = (Border)preview.Parent;
            layout.Children.Remove(frame);
            var left = new DockPanel();
            layout.Children.Add(left);
            var bar = new DockPanel { Margin = new Thickness(2, 0, 0, 8), LastChildFill = true };
            DockPanel.SetDock(bar, Dock.Top);
            left.Children.Add(bar);
            var pages = new StackPanel { Orientation = Orientation.Horizontal };
            DockPanel.SetDock(pages, Dock.Right);
            bar.Children.Add(pages);
            pages.Children.Add(DockButton("M15,6 L9,12 L15,18", "Previous preview sheet", delegate { pageIndex--; Refresh(); }));
            sheetLabel = Label("", 12, Ink, FontWeights.SemiBold, new Thickness(8, 0, 8, 0));
            pages.Children.Add(sheetLabel);
            pages.Children.Add(DockButton("M9,6 L15,12 L9,18", "Next preview sheet", delegate { pageIndex++; Refresh(); }));
            bar.Children.Add(Label("Export preview", 15, Ink, FontWeights.SemiBold));
            var caption = new StackPanel { Margin = new Thickness(1, 2, 1, 0), MinHeight = 26 };
            DockPanel.SetDock(caption, Dock.Bottom);
            left.Children.Add(caption);
            details = ReviewStatus(caption);
            left.Children.Add(frame);

            format = Choices(options, "File format", new[] { "PDF document", "PNG image", "JPEG image", "SVG vector artwork", "Editable Noteleaf notebook" }, 0);
            areaControls = new StackPanel();
            options.Children.Add(areaControls);
            area = Choices(areaControls, "Area", new[] { "Paginated sheets", "Current visible canvas", "All page content" }, 0);
            sheetControls = new StackPanel();
            options.Children.Add(sheetControls);
            var range = new UniformGrid { Columns = 2 };
            sheetControls.Children.Add(range);
            var leftRange = new StackPanel { Margin = new Thickness(0, 0, 6, 0) };
            var rightRange = new StackPanel();
            range.Children.Add(leftRange);
            range.Children.Add(rightRange);
            first = Input(leftRange, "First sheet", "1");
            last = Input(rightRange, "Last sheet", "");
            last.ToolTip = "Leave empty to use the last sheet.";
            paperControls = new StackPanel();
            options.Children.Add(paperControls);
            var sizeRow = new UniformGrid { Columns = 2 };
            var sizeCell = new StackPanel { Margin = new Thickness(0, 0, 6, 0) };
            var orientationCell = new StackPanel();
            sizeRow.Children.Add(sizeCell);
            sizeRow.Children.Add(orientationCell);
            paperControls.Children.Add(sizeRow);
            size = Choices(sizeCell, "Paper size", SheetLayout.Formats, Math.Max(0, Array.IndexOf(SheetLayout.Formats, printing.Size)));
            orientation = Choices(orientationCell, "Orientation", new[] { "Portrait", "Landscape" }, printing.Landscape ? 1 : 0);
            AddMarginEditor(paperControls, "Print margins in mm", printing.Margins, QueueRefresh, marginFields);
            numbers = Check(paperControls, "Include page numbers", printing.PageNumbers);
            imageControls = new StackPanel();
            options.Children.Add(imageControls);
            resolution = Input(imageControls, "Image resolution (DPI)", "300");
            background = Choices(imageControls, "Background", new[] { "Document paper", "White", "Transparent" }, 0);
            grid = Check(imageControls, "Include paper grid", true);
            var notebookActions = new WrapPanel();
            options.Children.Add(notebookActions);
            ReviewAction(notebookActions, "Saved versions…", false, delegate { owner.ShowSavedVersions(Window); })
                .Margin = new Thickness(0, 10, 6, 0);
            ReviewAction(notebookActions, "Import notebook…", false, delegate
            {
                Window.Close();
                owner.ImportNotebookCopy();
            }).Margin = new Thickness(0, 10, 0, 0);

            validation = ReviewStatus(actions);
            save = ReviewAction(actions, "Save export…", true);
            save.Height = 37;
            Window = owner.ToolWindow("Export · " + DisplayTitle(owner.current), layout, 1020, 790);
            Window.Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e) { if (working) e.Cancel = true; };
            Window.Closed += delegate { closed = true; refreshTimer.Stop(); };
            refreshTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(140) };
            refreshTimer.Tick += delegate { refreshTimer.Stop(); Refresh(); };
            foreach (var choice in new[] { format, area, size, orientation, background }) choice.SelectionChanged += delegate { QueueRefresh(); };
            foreach (var input in new[] { first, last, resolution }) input.TextChanged += delegate { QueueRefresh(); };
            foreach (var option in new[] { numbers, grid }) option.Click += delegate { QueueRefresh(); };
            save.Click += async delegate { await Export(); };
            Refresh();
        }

        private void QueueRefresh()
        {
            if (refreshTimer == null || working) return;
            refreshTimer.Stop();
            refreshTimer.Start();
        }

        internal void SetPreviewOptions(DocumentExportKind kind, int source, int paperIndex, bool landscape, int index)
        {
            format.SelectedIndex = (int)kind;
            area.SelectedIndex = source;
            size.SelectedIndex = paperIndex;
            orientation.SelectedIndex = landscape ? 1 : 0;
            pageIndex = index;
            Refresh();
        }

        internal bool Ready { get { return save.IsEnabled; } }
        internal SheetLayout PreviewLayout { get { return sheets; } }
        internal int[] PdfSheets { get { return pdfSheets; } }
        internal Size PlannedSize { get { return planned; } }
        internal PagePrintSettings PreviewPrinting { get { return printing.Copy(); } }

        private void Refresh()
        {
            if (closed || working) return;
            bool notebook = Kind == DocumentExportKind.Notebook;
            areaControls.Visibility = Kind == DocumentExportKind.Pdf || notebook ? Visibility.Collapsed : Visibility.Visible;
            paperControls.Visibility = Paginated && !notebook ? Visibility.Visible : Visibility.Collapsed;
            sheetControls.Visibility = paperControls.Visibility;
            imageControls.Visibility = notebook ? Visibility.Collapsed : Visibility.Visible;
            resolution.Visibility = Raster ? Visibility.Visible : Visibility.Collapsed;
            // The label is inserted immediately before its input by Input().
            ((UIElement)imageControls.Children[0]).Visibility = resolution.Visibility;
            string tone = background.SelectedIndex == 0 || notebook ? owner.paperTone : "White";
            validation.Text = "";
            save.IsEnabled = false;
            try
            {
                printing.Size = (string)size.SelectedItem;
                printing.Landscape = orientation.SelectedIndex == 1;
                printing.PageNumbers = numbers.IsChecked == true;
                planned = canvasSize;
                if (Paginated && !notebook && PaperChanged)
                    planned = owner.ProposedPaperSize(owner.paperOptions, printing, owner.PaperContentExtent());
                sheets = Paginated && !notebook && PaperChanged ? MakeSheets(owner.paperOptions, printing, planned) : owner.CanvasSheets();
                string issue = "";
                if (Paginated && !notebook && !marginFields.All(read => read())) issue = "Enter print margins from 0 to 50 mm.";
                Rect used = owner.paperOptions.Mode == SheetMode.Fixed ? owner.PaperContentExtent() : Rect.Empty;
                if (Paginated && !notebook && PaperChanged && !used.IsEmpty && (used.Right > planned.Width || used.Bottom > planned.Height))
                    issue = "This sheet cannot fit the current content. Choose a larger size or smaller margins.";

                firstIndex = 0;
                lastIndex = sheets.Count - 1;
                int start, end;
                if (Paginated && !notebook)
                {
                    start = 1;
                    end = sheets.Count;
                    if ((!string.IsNullOrWhiteSpace(first.Text) && !int.TryParse(first.Text, out start)) ||
                        (!string.IsNullOrWhiteSpace(last.Text) && !int.TryParse(last.Text, out end)) ||
                        start < 1 || end < start || end > sheets.Count)
                        issue = "Enter a sheet range from 1 to " + sheets.Count + ".";
                    else { firstIndex = start - 1; lastIndex = end - 1; }
                }
                pageIndex = Math.Max(firstIndex, Math.Min(lastIndex, pageIndex));
                bool dpiValid = double.TryParse(resolution.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out dpi) && dpi >= 36 && dpi <= 600;
                if (Raster && !dpiValid) issue = "Enter a resolution from 36 to 600 DPI.";
                if (Kind == DocumentExportKind.Jpeg && background.SelectedIndex == 2) issue = "JPEG needs an opaque background. Choose White or Document paper.";

                var region = area.SelectedIndex == 1 && !visible.IsEmpty ? visible : content;
                if (artwork == null || artwork.Paper.Color != tone) artwork = owner.PrepareExport(tone);
                // A PDF leaves empty sheets out. When all of the chosen ones are empty, they are saved as blank paper.
                pdfSheets = Kind != DocumentExportKind.Pdf ? new int[0] :
                    PdfExport.UsedSheets(sheets, artwork).Where(index => index >= firstIndex && index <= lastIndex).ToArray();
                if (pdfSheets.Length == 0) pdfSheets = Enumerable.Range(firstIndex, lastIndex - firstIndex + 1).ToArray();
                surface = new ExportSurface(sheets, region, Paginated ? pageIndex : -1,
                    Kind == DocumentExportKind.Pdf ? firstIndex + 1 + Math.Max(0, Array.IndexOf(pdfSheets, pageIndex)) : 0);
                double previewDpi = Math.Min(100, 1250 * 96 / Math.Max(surface.Size.Width, surface.Size.Height));
                preview.Source = ExportSurfaces.Render(artwork, surface, previewDpi, notebook || grid.IsChecked == true,
                    !notebook && Transparent, notebook ? owner.printSettings.PageNumbers : printing.PageNumbers);
                sheetLabel.Text = Paginated ? (pageIndex + 1) + " / " + sheets.Count : "";
                details.Text = notebook ? "Editable copy of all notebook pages, sections, images, and ink." :
                    Paginated ? printing.Size + " · " + (printing.Landscape ? "Landscape" : "Portrait") + " · Sheets " +
                    (firstIndex + 1) + "–" + (lastIndex + 1) : "Single artwork area";
                int empty = lastIndex - firstIndex + 1 - pdfSheets.Length;
                if (Kind == DocumentExportKind.Pdf && empty > 0) details.Text += " · " + (empty == 1 ? "1 empty sheet" : empty + " empty sheets") + " left out";
                if (Raster && dpiValid)
                {
                    Size pixels = ExportSurfaces.PixelSize(surface.Size, dpi);
                    details.Text += string.Format(CultureInfo.CurrentCulture, " · {0:N0} × {1:N0} px", pixels.Width, pixels.Height);
                    if (!ExportSurfaces.RasterFits(pixels)) issue = "This raster is too large. Lower the DPI or choose PDF or SVG.";
                }
                if (Kind == DocumentExportKind.Pdf || Kind == DocumentExportKind.Svg) details.Text += " · Vector ink";
                if (Paginated && !notebook && Kind != DocumentExportKind.Pdf && firstIndex != lastIndex)
                    details.Text += " · Numbered files in one ZIP";
                if (Paginated && !notebook)
                {
                    int crossings = artwork.Bounds.Count(sheets.Crosses);
                    if (crossings > 0) details.Text += " · " + crossings + (crossings == 1 ? " object crosses a sheet edge" : " objects cross sheet edges");
                }
                if (Paginated && !notebook && PaperChanged && issue.Length == 0)
                    validation.Text = "Export applies these paper settings to the canvas boundaries.";
                else validation.Text = issue;
                save.IsEnabled = issue.Length == 0;
            }
            catch (Exception error)
            {
                preview.Source = null;
                validation.Text = "Preview unavailable. " + error.Message;
            }
        }

        private async Task Export()
        {
            if (working) return;
            refreshTimer.Stop();
            Refresh();
            if (!save.IsEnabled) return;
            working = true;
            save.IsEnabled = options.IsEnabled = false;
            try
            {
                if (Kind == DocumentExportKind.Notebook)
                {
                    if (!await owner.SaveEditableCopy(Window)) return;
                    owner.SetStatus("Saved an editable notebook copy.");
                }
                else
                {
                    var kind = Kind;
                    bool bundle = kind != DocumentExportKind.Pdf && Paginated && firstIndex != lastIndex;
                    string extension = kind == DocumentExportKind.Pdf ? ".pdf" : kind == DocumentExportKind.Png ? ".png" :
                        kind == DocumentExportKind.Jpeg ? ".jpg" : ".svg";
                    string title = SafeFileName(DisplayTitle(owner.current));
                    if (string.IsNullOrEmpty(title)) title = "Noteleaf page";
                    string filter = bundle ? "Numbered sheet images|*.zip" : kind + " export|*" + extension;
                    var dialog = new Microsoft.Win32.SaveFileDialog { Filter = filter, OverwritePrompt = true, FileName = title };
                    if (dialog.ShowDialog(Window) != true) return;
                    string destination = dialog.FileName;
                    owner.EnsureExportDestination(destination);
                    var page = artwork;
                    var target = surface;
                    var layout = sheets;
                    int from = firstIndex, to = lastIndex;
                    var chosen = pdfSheets;
                    bool ruled = grid.IsChecked == true, transparent = Transparent, numbered = printing.PageNumbers;
                    double outputDpi = dpi;
                    validation.Text = "Saving export…";
                    await ExportSurfaces.OnExportThread(() => NotebookFiles.Write(destination, null, stream =>
                    {
                        if (kind == DocumentExportKind.Pdf) PdfExport.Write(stream, new[] { new PdfPart { Page = page, Layout = layout, Sheets = chosen,
                            Numbers = Enumerable.Range(from + 1, chosen.Length).ToArray(), Grid = ruled, PageNumbers = numbered, Transparent = transparent } });
                        else if (bundle) ExportSurfaces.WriteImageBundle(stream, title, extension, kind, page, layout,
                            from, to, outputDpi, ruled, transparent, numbered);
                        else ExportSurfaces.WriteArtwork(stream, kind, page, target, outputDpi, ruled, transparent, numbered);
                    }));
                    if (Paginated && PaperChanged) owner.CommitExportLayout(printing.Copy(), planned);
                    owner.SetStatus("Exported " + Path.GetFileName(destination) + ".");
                }
                working = false;
                Window.Close();
            }
            catch (Exception error) { validation.Text = "Export failed. " + error.Message; }
            finally { working = false; if (!closed) save.IsEnabled = options.IsEnabled = true; }
        }
    }
}
