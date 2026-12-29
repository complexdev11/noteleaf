using System;
using System.Diagnostics;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal sealed partial class Noteleaf
{
    private PagePrintSettings printSettings = new PagePrintSettings();
    private PrintGuides printGuides;
    private string verificationPreviewFolder;

    private void RefreshPrintGuides()
    {
        cachedPaperLayout = null;
        if (printGuides != null) printGuides.InvalidateVisual();
    }

    private Window ToolWindow(string title, UIElement content, double width, double height)
    {
        var window = new Window
        {
            Owner = this, Title = title, Width = Math.Min(width, SystemParameters.WorkArea.Width - 24),
            Height = Math.Min(height, SystemParameters.WorkArea.Height - 24), MinHeight = 430, MinWidth = 540,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false,
            Background = Side, FontFamily = FontFamily, UseLayoutRounding = true,
            Content = new Border { Background = Side, Child = content }
        };
        WatchNativeWindow(window);
        CaptureReviewDialog(window);
        if (verificationPreviewFolder == null) window.Loaded += delegate { Reveal(content, 6, Ui.Popover); };
        return window;
    }

    private void CaptureReviewDialog(Window window)
    {
        string folder = verificationPreviewFolder;
        if (folder == null) return;
        window.ContentRendered += delegate
        {
            var content = (FrameworkElement)window.Content;
            var shot = new DrawingVisual();
            using (var draw = shot.RenderOpen())
            {
                draw.DrawRectangle(window.Background, null, new Rect(content.RenderSize));
                draw.DrawImage(Render(content, 1), new Rect(content.RenderSize));
            }
            SavePng(RenderVisual(shot, content.RenderSize, 1), Path.Combine(folder, SafeFileName(window.Title) + ".png"));
            window.Close();
        };
    }

    private static Grid ReviewLayout(out StackPanel options, out StackPanel actions, out Image preview)
    {
        var root = new Grid { Margin = new Thickness(16) };
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(293) });
        preview = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(13) };
        var frame = new Border { CornerRadius = new CornerRadius(Ui.RadiusCard), Background = Workspace, BorderBrush = Line,
            BorderThickness = new Thickness(1), Child = preview };
        root.Children.Add(frame);
        var right = new DockPanel { Margin = new Thickness(16, 1, 5, 0) };
        Grid.SetColumn(right, 1);
        root.Children.Add(right);
        actions = new StackPanel { Margin = new Thickness(0, 1, 0, 0) };
        DockPanel.SetDock(actions, Dock.Bottom);
        right.Children.Add(actions);
        options = new StackPanel { Margin = new Thickness(0, 0, 3, 6) };
        var scroll = new ScrollViewer { Content = options, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        right.Children.Add(scroll);
        return root;
    }

    private static TextBlock Field(Panel panel, string title)
    {
        var label = Label(title, 12, Muted, FontWeights.SemiBold, new Thickness(0, 8, 0, 4));
        panel.Children.Add(label);
        return label;
    }

    private static ComboBox Choices(Panel panel, string label, System.Collections.IEnumerable values, int index)
    {
        Field(panel, label);
        var box = new ComboBox { ItemsSource = values, SelectedIndex = index, MinHeight = Ui.ControlHeight, Padding = new Thickness(8, 4, 8, 4) };
        System.Windows.Automation.AutomationProperties.SetName(box, label);
        panel.Children.Add(box);
        return box;
    }

    private static TextBox Input(Panel panel, string label, string value)
    {
        Field(panel, label);
        var input = CreateTextInput();
        input.Text = value ?? "";
        input.Padding = new Thickness(8, 5, 8, 5);
        input.MinHeight = Ui.ControlHeight;
        System.Windows.Automation.AutomationProperties.SetName(input, label);
        panel.Children.Add(input);
        return input;
    }

    private static CheckBox Check(Panel panel, string label, bool value)
    {
        var item = new CheckBox { Content = label, IsChecked = value, Margin = new Thickness(1, 6, 0, 0) };
        panel.Children.Add(item);
        return item;
    }

    private static Button ReviewAction(Panel panel, string title, bool primary, Action action = null)
    {
        var button = MakeButton(title, null, title, action);
        button.Height = Ui.ControlHeight;
        button.ToolTip = null;
        button.Background = primary ? Accent : ButtonFill;
        button.Foreground = primary ? OnAccent : Ink;
        button.Margin = new Thickness(0, 8, 0, 0);
        panel.Children.Add(button);
        return button;
    }

    private static TextBlock ReviewStatus(Panel panel, string initial = "")
    {
        var label = Label(initial, 12, Muted, FontWeights.Normal, new Thickness(0, 8, 0, 2));
        label.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(label);
        return label;
    }

    private Rect PageContentBounds()
    {
        Rect visible = new Rect(canvas.RenderSize);
        Rect content = canvas.Strokes.GetBounds();
        foreach (var item in PageElements()) content.Union(item.Bounds);
        if (content.IsEmpty) return new Rect(0, 0, Math.Min(visible.Width, 856), Math.Min(visible.Height, 1120));
        content.Inflate(20, 20);
        content.Intersect(visible);
        return content;
    }

    private static Rect BoundsOf(Image image)
    {
        return new PageItem(image).Bounds;
    }

    private BitmapSource CaptureArea(Rect area, double scale, bool onlySelection = false, bool showGrid = true,
        bool transparent = false, int longestSide = 4096, SheetLayout sheets = null, IEnumerable<PageItem> objects = null)
    {
        if (area.IsEmpty || area.Width <= 0 || area.Height <= 0) throw new InvalidOperationException("Choose a visible part of the page.");
        scale = Math.Min(scale, longestSide / Math.Max(area.Width, area.Height));
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            drawing.PushClip(new RectangleGeometry(new Rect(area.Size)));
            drawing.PushTransform(new TranslateTransform(-area.X, -area.Y));
            if (!transparent) PaperRenderer.Draw(drawing, paperOptions, area, sheets ?? CanvasSheets(), showGrid);
            foreach (var item in objects ?? (onlySelection ? SelectedItems() : PageItems()))
                if (item.Bounds.IntersectsWith(area)) item.Draw(drawing, paperTone);
        }
        return RenderVisual(visual, area.Size, scale);
    }

    private ExportPage PrepareExport(string outputTone = null)
    {
        var paper = paperOptions.Copy();
        paper.Color = outputTone ?? paperTone;
        return BuildExport(paper, PageItems());
    }

    private static ExportPage BuildExport(DocumentPaper paper, IEnumerable<PageItem> items)
    {
        var page = new ExportPage { Paper = paper };
        int index = 0;
        foreach (var item in items)
        {
            int layer = index++;
            var image = item.Element as Image;
            if (image != null)
            {
                var map = new Matrix(image.Width, 0, 0, -image.Height, 0, image.Height);
                map.Append(item.Transform);
                page.Images.Add(new ExportImage { Source = (BitmapSource)image.Source, Bounds = item.Bounds, ImageMap = map, Layer = layer });
                continue;
            }
            var attributes = item.Stroke == null ? null : item.Stroke.DrawingAttributes;
            double tolerance = attributes == null ? .04 : InkResponse.Clamp(Math.Min(attributes.Width, attributes.Height) * .035, .025, .1);
            var outline = item.VectorGeometry().GetFlattenedPathGeometry(tolerance, ToleranceType.Absolute);
            outline.Freeze();
            page.Ink.Add(new ExportInk { Outline = outline, Highlight = attributes != null && attributes.IsHighlighter, Layer = layer,
                Color = item.DisplayColor(page.Paper.Color) });
        }
        return page;
    }

    private void ImportNotebookCopy()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Editable Noteleaf notebook|*.noteleaf" };
        if (dialog.ShowDialog(this) != true) return;
        try
        {
            Notebook imported = LoadNotebookFile(dialog.FileName);
            CheckNotebookVersion(imported);
            ValidateNotebook(imported);
            if (imported.Sections.Count == 0 && imported.Pages.Count > 0)
                imported.Sections.Add(new Section { Pages = imported.Pages, ActivePage = imported.ActiveIndex });
            var sections = imported.Sections.Where(section => section.Pages.Count > 0).ToArray();
            if (sections.Length == 0) throw new InvalidDataException("The copy has no sections with pages.");
            foreach (var section in sections)
            {
                section.Id = Guid.NewGuid().ToString("N");
                section.Title = section.Title + " (imported)";
                foreach (var page in section.Pages)
                {
                    page.Id = Guid.NewGuid().ToString("N");
                }
            }
            book.Sections.AddRange(sections);
            OpenSection(sections[0]);
            ScheduleSave();
            SetStatus("Imported " + sections.Length + " sections as copies.");
        }
        catch (Exception error) { ShowNotice("Notebook import failed", error.Message, "Close"); }
    }

    private static string SafeFileName(string title)
    {
        foreach (char character in Path.GetInvalidFileNameChars()) title = title.Replace(character, '_');
        return title.TrimEnd(' ', '.');
    }

    private void VerifyProfessional(string reportPath, List<string> report)
    {
        var watch = Stopwatch.StartNew();
        var busy = new StrokeCollection();
        for (int index = 0; index < 5000; index++)
        {
            double x = index % 70 * 11;
            double y = index / 70 * 14;
            busy.Add(new Stroke(new StylusPointCollection(new[] { new Point(x, y), new Point(x + 4, y + 1), new Point(x + 7, y + 5) })));
        }
        byte[] inkBytes;
        using (var stream = new MemoryStream()) { busy.Save(stream, true); inkBytes = stream.ToArray(); }
        report.Add("5,000-stroke ISF fixture built and serialized in " + watch.ElapsedMilliseconds + " ms (" +
            inkBytes.Length + " bytes). This measures storage work, not tablet latency.");
        watch.Restart();
        var sample = new DrawingVisual();
        using (var context = sample.RenderOpen())
        {
            context.DrawRectangle(Paper, null, new Rect(0, 0, 2560, 1440));
            context.DrawLine(new Pen(Accent, 4), new Point(0, 0), new Point(2560, 1440));
            foreach (var stroke in busy) stroke.Draw(context);
        }
        int renderedBytes = PngBytes(RenderVisual(sample, new Size(2560, 1440), 1)).Length;
        report.Add("A 2560×1440 PNG with 5,000 vector strokes was rendered and encoded in " +
            watch.ElapsedMilliseconds + " ms (" + renderedBytes + " bytes).");

        var page = PrepareExport();
        var points = new StylusPointCollection(new[]
        {
            new Point(110, 1050), new Point(210, 1140), new Point(310, 1220)
        });
        var crossing = new Stroke(points, new DrawingAttributes { Color = Colors.RoyalBlue, Width = 5, Height = 5 });
        var geometry = crossing.GetGeometry().GetFlattenedPathGeometry();
        geometry.Freeze();
        page.Ink.Add(new ExportInk { Outline = geometry, Color = Colors.RoyalBlue });
        var settings = new PagePrintSettings { Guides = true };
        var exactLayout = new SheetLayout(settings, page.Extent, canvas.RenderSize.Width);
        if (Math.Abs(exactLayout.Tile.Height * .75 - 841.8898) > .01)
            throw new InvalidOperationException("Actual-size A4 boundaries are incorrect.");
        settings.FitWidth = true;
        var pagination = new SheetLayout(settings, page.Extent, canvas.RenderSize.Width);
        if (pagination.Count != 2 || pagination.Columns != 1 ||
            SheetLayout.Dimensions(new PagePrintSettings { Landscape = true }).Width <= pagination.Size.Width)
            throw new InvalidOperationException("Width-fitting or landscape page size failed.");
        if (!pagination.Crosses(geometry.Bounds))
            throw new InvalidOperationException("PDF content crossing calculation failed.");
        NotebookFiles.Write(Path.ChangeExtension(reportPath, ".pdf"), null,
            output => PdfExport.Write(output, page, pagination, 0, pagination.Count - 1, true));
        report.Add("A4 PDF export produced two sheets with one vector stroke crossing the same boundary as the canvas guides.");

        var atomicFile = Path.Combine(Path.GetDirectoryName(reportPath), "atomic-write-check");
        File.WriteAllText(atomicFile, "original");
        try { NotebookFiles.Write(atomicFile, null, stream => { stream.WriteByte(5); throw new IOException("Simulated failure"); }); }
        catch (IOException error) { if (error.Message != "Simulated failure") throw; }
        if (File.ReadAllText(atomicFile) != "original")
            throw new IOException("A failed atomic write changed its destination.");
        report.Add("An interrupted export preserved the previous file.");

        verificationPreviewFolder = Path.GetDirectoryName(reportPath);
        try
        {
            ShowExport();
            ShowHandwriting();
        }
        finally { verificationPreviewFolder = null; }
        report.Add("Rendered the PDF export and handwriting settings windows.");
    }
}
