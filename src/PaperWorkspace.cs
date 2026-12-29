using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Ink;
using System.Windows.Media;
using System.Windows.Media.Imaging;

internal sealed partial class Noteleaf
{
    private const double DipsPerMillimeter = 96.0 / 25.4;
    private static readonly string[] LayoutNames = { "Fixed page", "Continuous pages", "Infinite vertical canvas", "Infinite two-dimensional canvas" };
    private DocumentPaper paperOptions = new DocumentPaper();
    private Button addPaperButton;
    private Button cornerAddButton;
    private Border pageFrame;
    private SheetLayout cachedPaperLayout;
    private bool IsInfinitePaper { get { return paperOptions.Mode == SheetMode.InfiniteVertical || paperOptions.Mode == SheetMode.InfiniteCanvas; } }

    // Pages that stand below each other are shown with a gap in place of a line.
    private const double PageGap = 12;
    private bool PagesHaveGaps { get { return paperOptions.Mode == SheetMode.Continuous || paperOptions.Mode == SheetMode.InfiniteVertical; } }

    private PagePrintSettings ScreenGuides()
    {
        if (!PagesHaveGaps || !printSettings.Guides) return printSettings;
        var shown = printSettings.Copy();
        shown.Guides = false;
        return shown;
    }

    private static DocumentPaper ReadPaper(NoteContent content)
    {
        var template = PaperTemplate.Find(content.Paper);
        var paper = content.PaperSettings == null
            ? new DocumentPaper { Template = template.Name, Spacing = template.Spacing, Color = content.PaperTone ?? "Cream",
                Mode = content.Infinite ? SheetMode.InfiniteCanvas : SheetMode.Continuous }
            : content.PaperSettings.Copy();
        paper.Template = PaperTemplate.Find(paper.Template).Name;
        paper.Spacing = PaperRenderer.Clamp(paper.Spacing, 8, 120);
        paper.Thickness = PaperRenderer.Clamp(paper.Thickness, .25, 6);
        paper.Opacity = PaperRenderer.Clamp(paper.Opacity, 0, 1);
        return paper;
    }

    private SheetLayout CanvasSheets()
    {
        if (cachedPaperLayout == null)
            cachedPaperLayout = MakeSheets(paperOptions, printSettings, new Size(canvas.Width, canvas.Height));
        return cachedPaperLayout;
    }

    private static SheetLayout MakeSheets(DocumentPaper paper, PagePrintSettings print, Size surface)
    {
        return new SheetLayout(print, new Rect(surface), surface.Width, paper.Mode);
    }

    private void RefreshPaper()
    {
        cachedPaperLayout = null;
        if (paperOptions.Mode == SheetMode.InfiniteVertical) printSettings.Guides = true;
        paperLabel.Text = paperOptions.Template;
        paperButton.ToolTip = "Paper templates · " + LayoutNames[(int)paperOptions.Mode];
        bool vertical = paperOptions.Mode == SheetMode.InfiniteVertical;
        infiniteButton.Background = vertical ? AccentLight : Brushes.Transparent;
        infiniteButton.Foreground = vertical ? AccentText : Muted;
        infiniteButton.ToolTip = vertical ? "Switch to continuous pages" : "Add pages automatically as you scroll down";
        System.Windows.Automation.AutomationProperties.SetItemStatus(infiniteButton, vertical ? "On" : "Off");
        addPaperButton.IsEnabled = paperOptions.Mode != SheetMode.Fixed;
        string add = paperOptions.Mode == SheetMode.Fixed ? "Add a new page to this section" : "Add a page below";
        cornerAddButton.Visibility = IsInfinitePaper ? Visibility.Collapsed : Visibility.Visible;
        cornerAddButton.ToolTip = add;
        pageFrame.BorderBrush = PagesHaveGaps ? Brushes.Transparent : PaperEdge;
        System.Windows.Automation.AutomationProperties.SetName(cornerAddButton, add);
        if (paperSurface != null) paperSurface.Refresh();
        RefreshPrintGuides();
        RefreshMinimap();
    }

    private void ClearPaperSelection()
    {
        SelectItems(Enumerable.Empty<PageItem>());
        canvas.Select(new StrokeCollection(), new UIElement[0]);
    }

    private void ToggleInfinite()
    {
        FinishGesture();
        var next = paperOptions.Copy();
        next.Mode = paperOptions.Mode == SheetMode.InfiniteVertical ? SheetMode.Continuous : SheetMode.InfiniteVertical;
        var print = printSettings.Copy();
        if (next.Mode == SheetMode.InfiniteVertical) print.Guides = true;
        ApplyPaper(next, print);
        SetStatus(LayoutNames[(int)paperOptions.Mode]);
    }

    private void AddPaperSheet()
    {
        if (paperOptions.Mode == SheetMode.Fixed) return;
        FinishGesture();
        ExtendPaperHeight(CanvasSheets().Bottom + 1);
        Commit();
        SetStatus("Added a sheet below.");
    }

    // The plus under the paper's corner. A fixed page is always one sheet, so it gets a new page after it instead.
    private void AddFromCorner()
    {
        if (paperOptions.Mode == SheetMode.Fixed) { AddNote(); return; }
        int added = CanvasSheets().Rows;
        AddPaperSheet();
        var layout = CanvasSheets();
        if (layout.Rows <= added) return;
        // Shows the top of the new sheet with a little of the one above it.
        UpdateLayout();
        double top = canvas.TranslatePoint(new Point(0, layout.Sheet(added * layout.Columns).Top), scroller).Y;
        scroller.ScrollToVerticalOffset(scroller.VerticalOffset + top - scroller.ViewportHeight * .2);
    }

    private void ExtendPaperHeight(double height)
    {
        if (height <= canvas.Height) return;
        var next = MakeSheets(paperOptions, printSettings, new Size(canvas.Width, height));
        canvas.Height = next.Bottom;
        cachedPaperLayout = null;
    }

    private void ExtendWhileScrolling(object sender, ScrollChangedEventArgs e)
    {
        if (adjustingZoom) return;
        UpdateCanvasViewport();
        if (printGuides != null) printGuides.InvalidateVisual();
        RefreshSelection();
        if (!IsInfinitePaper || loading || NavigationBlocked || current == null) return;
        double width = canvas.Width;
        double height = canvas.Height;
        if (e.ViewportWidthChange != 0 || e.ViewportHeightChange != 0) EnsureInfiniteViewport();
        if (paperOptions.Mode == SheetMode.InfiniteCanvas && e.HorizontalChange > 0 && e.ExtentWidthChange == 0 &&
            scroller.ScrollableWidth - e.HorizontalOffset < 160)
        {
            canvas.Width += CanvasSheets().Tile.Width;
            cachedPaperLayout = null;
            scroller.ScrollToHorizontalOffset(e.HorizontalOffset);
        }
        if (e.VerticalChange > 0 && e.ExtentHeightChange == 0 && scroller.ScrollableHeight - e.VerticalOffset < 240)
        {
            ExtendPaperHeight(CanvasSheets().Bottom + 1);
            // Replace an end-of-scroll sentinel with the current finite offset before the extent grows.
            scroller.ScrollToVerticalOffset(e.VerticalOffset);
        }
        if (canvas.Width != width || canvas.Height != height) SavePaperExtent();
    }

    private void EnsureInfiniteViewport()
    {
        if (!IsInfinitePaper || current == null || scroller.ViewportHeight <= 0) return;
        double zoom = pageScale.ScaleX;
        if (paperOptions.Mode == SheetMode.InfiniteCanvas && (scroller.ViewportWidth + 180) / zoom > canvas.Width)
        {
            canvas.Width = PaperCanvasWidth((scroller.ViewportWidth + 180) / zoom, CanvasSheets().Tile.Width, printSettings.FitWidth);
            cachedPaperLayout = null;
        }
        ExtendPaperHeight((scroller.ViewportHeight + 260) / zoom);
    }

    private void SavePaperExtent()
    {
        if (baseline == null || current.Content != baseline) return;
        baseline = new NoteContent { Height = canvas.Height, Width = canvas.Width, Paper = baseline.Paper,
            PaperTone = baseline.PaperTone, PaperSettings = baseline.PaperSettings, Infinite = baseline.Infinite,
            Print = baseline.Print, StoredInk = baseline.StoredInk, Pictures = baseline.Pictures, TextObjects = baseline.TextObjects };
        current.Content = baseline;
        ScheduleSave();
    }

    private Rect PaperContentExtent()
    {
        var bounds = canvas.Strokes.GetBounds();
        foreach (var item in PageElements()) bounds.Union(item.Bounds);
        return bounds;
    }

    private Size ProposedPaperSize(DocumentPaper paper, PagePrintSettings print, Rect content)
    {
        var blank = MakeSheets(paper, print, new Size(0, 0));
        if (paper.Mode == SheetMode.Fixed) return blank.Tile;
        double right = content.IsEmpty ? 0 : content.Right;
        double bottom = content.IsEmpty ? 0 : content.Bottom;
        double width = Math.Max(blank.Tile.Width, Math.Ceiling(right + 18));
        double zoom = pageScale.ScaleX;
        if (paper.Mode == SheetMode.InfiniteCanvas)
            width = PaperCanvasWidth(Math.Max(width, Math.Max(canvas.Width, (scroller.ViewportWidth + 180) / zoom)), blank.Tile.Width, print.FitWidth);
        if (paper.Mode == SheetMode.InfiniteVertical || paper.Mode == SheetMode.InfiniteCanvas)
            bottom = Math.Max(bottom, (scroller.ViewportHeight + 260) / zoom);
        var layout = MakeSheets(paper, print, new Size(width, bottom));
        double remaining = Math.Max(0, CanvasSheets().Rows - layout.Rows) * layout.Tile.Height;
        return new Size(width, layout.Bottom + remaining);
    }

    private static double PaperCanvasWidth(double requested, double tile, bool fitted)
    {
        return fitted ? requested : Math.Ceiling((requested - .00001) / tile) * tile;
    }

    private bool ApplyPaper(DocumentPaper paper, PagePrintSettings print)
    {
        var content = PaperContentExtent();
        var size = ProposedPaperSize(paper, print, content);
        if (paper.Mode == SheetMode.Fixed && !content.IsEmpty && (content.Right > size.Width || content.Bottom > size.Height)) return false;
        string previousColor = paperTone;
        paperOptions = paper.Copy();
        printSettings = print.Copy();
        if (previousColor != paperTone)
        {
            ClearPaperSelection();
        }
        canvas.Width = size.Width;
        canvas.Height = size.Height;
        RefreshPaper();
        EnsureInfiniteViewport();
        UpdateTools();
        Commit();
        return true;
    }

    private sealed class PaperPreview : FrameworkElement
    {
        internal Action<DrawingContext, Size> Paint;
        protected override void OnRender(DrawingContext context)
        {
            if (Paint != null && ActualWidth > 0 && ActualHeight > 0) Paint(context, RenderSize);
        }
    }

    private static Border PaperCard(Brush background, UIElement child)
    {
        return new Border { Background = background, Child = child, BorderBrush = Line, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(Ui.RadiusCard) };
    }

    private void ShowPaperPicker(int initialTab = 0)
    {
        if (current == null) return;
        FinishGesture();
        var pending = paperOptions.Copy();
        var printing = printSettings.Copy();
        var content = PaperContentExtent();
        var root = new Grid { Margin = new Thickness(21, 17, 21, 15) };
        root.ColumnDefinitions.Add(new ColumnDefinition());
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(318) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var heading = new StackPanel { Margin = new Thickness(0, 0, 0, 13) };
        heading.Children.Add(Label(DisplayTitle(current), Ui.Heading, Ink, FontWeights.SemiBold));
        Grid.SetColumnSpan(heading, 2);
        root.Children.Add(heading);
        var window = ToolWindow("Paper templates · " + DisplayTitle(current), root, 1070, 850);
        window.MinWidth = Math.Min(window.Width, 895);
        window.MinHeight = Math.Min(window.Height, 600);

        var library = new Grid { Margin = new Thickness(0, 0, 16, 0) };
        library.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        library.RowDefinitions.Add(new RowDefinition());
        Grid.SetRow(library, 1);
        root.Children.Add(library);
        var tiles = new UniformGrid { Columns = 5, Margin = new Thickness(0, 0, 0, 12) };
        library.Children.Add(tiles);
        var previewPanel = new DockPanel { Margin = new Thickness(12, 8, 12, 12) };
        var previewTools = new DockPanel { Margin = new Thickness(1, 0, 1, 6) };
        var previewLabel = Label("Live preview", 13, Ink, FontWeights.SemiBold);
        var pager = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(pager, Dock.Right);
        previewTools.Children.Add(pager);
        previewTools.Children.Add(previewLabel);
        DockPanel.SetDock(previewTools, Dock.Top);
        previewPanel.Children.Add(previewTools);
        var review = new PaperPreview { ClipToBounds = true };
        previewPanel.Children.Add(PaperCard(Workspace, review));
        var previewFrame = PaperCard(White, previewPanel);
        Grid.SetRow(previewFrame, 1);
        library.Children.Add(previewFrame);

        var side = new DockPanel { Margin = new Thickness(12, 10, 12, 9) };
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        side.Children.Add(scroll);
        var inspector = PaperCard(White, side);
        Grid.SetRow(inspector, 1);
        Grid.SetColumn(inspector, 1);
        root.Children.Add(inspector);

        var footer = new DockPanel { Margin = new Thickness(0, 13, 0, 0) };
        Grid.SetRow(footer, 2);
        Grid.SetColumnSpan(footer, 2);
        root.Children.Add(footer);
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        DockPanel.SetDock(actions, Dock.Right);
        footer.Children.Add(actions);
        var cancel = ReviewAction(actions, "Cancel", false, window.Close);
        cancel.IsCancel = true;
        var apply = ReviewAction(actions, "Apply paper settings", true);
        apply.Margin = new Thickness(9, 0, 0, 0);
        cancel.Margin = new Thickness(0);
        apply.IsDefault = true;
        var statusLine = Label("", 12, Muted);
        statusLine.TextWrapping = TextWrapping.Wrap;
        footer.Children.Add(statusLine);

        var buttons = new Dictionary<string, Button>();
        var thumbnails = new List<PaperPreview>();
        var numberFields = new List<Func<bool>>();
        var sheetNumber = Label("", 12, Muted, FontWeights.SemiBold, new Thickness(4, 0, 4, 0));
        int page = 0;
        SheetLayout sheets = null;
        Slider spacing = null;
        Action refreshColors = null;
        Color neutralGrid = Color.FromRgb(110, 133, 168);
        var previous = DockButton("M15,6 L9,12 L15,18", "Previous preview sheet", null);
        var next = DockButton("M9,6 L15,12 L9,18", "Next preview sheet", null);
        previous.Height = next.Height = 27;
        pager.Children.Add(previous);
        pager.Children.Add(sheetNumber);
        pager.Children.Add(next);
        Action refresh = delegate
        {
            Size surface = ProposedPaperSize(pending, printing, content);
            sheets = MakeSheets(pending, printing, surface);
            page = Math.Max(0, Math.Min(page, sheets.Count - 1));
            previous.IsEnabled = page > 0;
            next.IsEnabled = page + 1 < sheets.Count;
            sheetNumber.Text = (page + 1) + " / " + sheets.Count;
            bool fits = pending.Mode != SheetMode.Fixed || content.IsEmpty || (content.Right <= surface.Width && content.Bottom <= surface.Height);
            bool valid = numberFields.All(field => field());
            apply.IsEnabled = fits && valid;
            statusLine.Text = !fits ? "Existing content is larger than this fixed sheet. Choose a larger size or another layout."
                : !valid ? "Enter margins from 0 to 50 mm." : printing.Size + "  ·  " + LayoutNames[(int)pending.Mode];
            foreach (var button in buttons) button.Value.Background = button.Key == pending.Template ? AccentLight : White;
            if (refreshColors != null) refreshColors();
            foreach (var thumbnail in thumbnails) thumbnail.InvalidateVisual();
            review.InvalidateVisual();
        };
        previous.Click += delegate { page--; refresh(); };
        next.Click += delegate { page++; refresh(); };
        review.Paint = (drawing, size) => DrawSheetPreview(drawing, size, pending, printing, sheets, page, null);

        foreach (var template in PaperTemplate.All)
        {
            var selected = template;
            var card = MakeButton(null, null, selected.Name + " paper", delegate
            {
                pending.Template = selected.Name;
                pending.Spacing = selected.Spacing;
                if (spacing != null) spacing.Value = selected.Spacing;
                refresh();
            });
            card.Height = 95;
            card.Margin = new Thickness(0, 0, 6, 6);
            card.Padding = new Thickness(5);
            card.BorderBrush = Line;
            card.BorderThickness = new Thickness(1);
            card.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            var stack = new StackPanel();
            var thumbnail = new PaperPreview { Height = 58 };
            thumbnail.Paint = (drawing, size) => DrawPaperThumbnail(drawing, size, pending, selected);
            thumbnails.Add(thumbnail);
            stack.Children.Add(new Border { Child = thumbnail, BorderThickness = new Thickness(1), BorderBrush = PaperEdge,
                CornerRadius = new CornerRadius(4), ClipToBounds = true });
            var label = Label(selected.Name, 11, Ink, FontWeights.SemiBold, new Thickness(0, 5, 0, 0));
            label.HorizontalAlignment = HorizontalAlignment.Center;
            stack.Children.Add(label);
            card.Content = stack;
            buttons.Add(selected.Name, card);
            tiles.Children.Add(card);
        }

        var stylePanel = new StackPanel { Margin = new Thickness(2, 0, 5, 3) };
        var layoutPanel = new StackPanel { Margin = stylePanel.Margin };
        var pdfPanel = new StackPanel { Margin = stylePanel.Margin };
        var panels = new[] { stylePanel, layoutPanel, pdfPanel };
        var tabs = new Segmented("Paper settings", new[] { "Style", "Layout", "PDF" }, initialTab, tab =>
        {
            scroll.Content = panels[tab];
            scroll.ScrollToTop();
        }) { Margin = new Thickness(0, 0, 0, 7) };
        DockPanel.SetDock(tabs, Dock.Top);
        side.Children.Insert(0, tabs);
        scroll.Content = panels[initialTab];
        Field(stylePanel, "Paper color");
        var swatches = new UniformGrid { Columns = 4, Margin = new Thickness(0, 0, 0, 2) };
        var colorButtons = new Dictionary<string, Button>();
        stylePanel.Children.Add(swatches);
        foreach (string color in PaperAppearance.Options)
        {
            string name = color;
            var button = MakeButton(name, null, name + " paper", delegate { pending.Color = name; refresh(); });
            button.Height = 45;
            button.Padding = new Thickness(3);
            var patch = new StackPanel();
            patch.Children.Add(new Border { Background = new SolidColorBrush(PaperAppearance.Background(name)), BorderBrush = Line,
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Height = 21, Width = 41 });
            patch.Children.Add(Label(name, 11, Ink, FontWeights.SemiBold, new Thickness(0, 2, 0, 0)));
            button.Content = patch;
            colorButtons.Add(name, button);
            swatches.Children.Add(button);
        }
        var customPaper = ReviewAction(stylePanel, "Custom paper color…", false, delegate
        {
            var color = ChooseColor("Paper color", PaperAppearance.Background(pending.Color), window);
            if (color.HasValue) { pending.Color = AppearanceMath.Hex(color.Value); refresh(); }
        });
        var gridColors = new UniformGrid { Columns = 2 };
        Field(stylePanel, "Grid color");
        stylePanel.Children.Add(gridColors);
        var autoGrid = ReviewAction(gridColors, "Automatic", false, delegate { pending.GridColor = null; refresh(); });
        var customGrid = ReviewAction(gridColors, "Custom…", false, delegate
        {
            Color initial;
            if (!AppearanceMath.TryColor(pending.GridColor, out initial)) initial = neutralGrid;
            var color = ChooseColor("Grid color", initial, window);
            if (color.HasValue) { pending.GridColor = AppearanceMath.Hex(color.Value); refresh(); }
        });
        customGrid.Margin = new Thickness(4, 8, 0, 0);
        refreshColors = delegate
        {
            foreach (var option in colorButtons)
                option.Value.Background = option.Key == pending.Color ? AccentLight : White;
            Color custom;
            customPaper.Background = AppearanceMath.TryColor(pending.Color, out custom) ? AccentLight : Side;
            customPaper.ToolTip = AppearanceMath.TryColor(pending.Color, out custom) ? pending.Color : "Choose a custom paper color";
            autoGrid.Background = pending.GridColor == null ? AccentLight : Side;
            customGrid.Background = pending.GridColor != null ? AccentLight : Side;
            customGrid.ToolTip = pending.GridColor ?? "Choose a custom grid color";
        };
        spacing = PaperSlider(stylePanel, "Grid spacing", 8, 120, pending.Spacing, 1, " px", value => { pending.Spacing = value; refresh(); });
        PaperSlider(stylePanel, "Grid opacity", 0, 100, pending.Opacity * 100, 1, "%", value => { pending.Opacity = value / 100; refresh(); });
        PaperSlider(stylePanel, "Line thickness", .25, 6, pending.Thickness, .25, " px", value => { pending.Thickness = value; refresh(); });

        var sizeChoice = Choices(layoutPanel, "Paper size", SheetLayout.Formats, Math.Max(0, Array.IndexOf(SheetLayout.Formats, printing.Size)));
        var orientation = Choices(layoutPanel, "Orientation", new[] { "Portrait", "Landscape" }, printing.Landscape ? 1 : 0);
        var mode = Choices(layoutPanel, "Canvas layout", LayoutNames, (int)pending.Mode);
        var fitWidth = Check(layoutPanel, "Fit two-dimensional canvas to one PDF column", printing.FitWidth);
        fitWidth.IsEnabled = pending.Mode == SheetMode.InfiniteCanvas;
        sizeChoice.SelectionChanged += delegate { printing.Size = (string)sizeChoice.SelectedItem; refresh(); };
        orientation.SelectionChanged += delegate { printing.Landscape = orientation.SelectedIndex == 1; refresh(); };
        fitWidth.Click += delegate { printing.FitWidth = fitWidth.IsChecked == true; refresh(); };
        var guides = Check(pdfPanel, "Show PDF boundaries", printing.Guides || pending.Mode == SheetMode.InfiniteVertical);
        printing.Guides = guides.IsChecked == true;
        var dashed = Check(pdfPanel, "Dashed automatic boundaries", printing.Dashed);
        var numbers = Check(pdfPanel, "Number sheets on canvas and in PDF", printing.PageNumbers);
        var lineControls = new StackPanel();
        guides.Click += delegate { printing.Guides = guides.IsChecked == true; refresh(); };
        dashed.Click += delegate { printing.Dashed = dashed.IsChecked == true; refresh(); };
        numbers.Click += delegate { printing.PageNumbers = numbers.IsChecked == true; refresh(); };
        pdfPanel.Children.Add(lineControls);
        PaperSlider(lineControls, "Boundary thickness", 1, 12, printing.BoundaryThickness, .5, " px", value => { printing.BoundaryThickness = value; refresh(); });
        var lineHelp = Label("Pages below each other are shown with a small gap. Boundary lines are for two-dimensional canvases.",
            11, Muted, FontWeights.Normal, new Thickness(0, 2, 0, 7));
        lineHelp.TextWrapping = TextWrapping.Wrap;
        pdfPanel.Children.Add(lineHelp);
        Action describeLines = delegate
        {
            bool lines = pending.Mode == SheetMode.InfiniteCanvas;
            guides.IsEnabled = dashed.IsEnabled = lineControls.IsEnabled = lines;
            lineHelp.Visibility = lines || pending.Mode == SheetMode.Fixed ? Visibility.Collapsed : Visibility.Visible;
        };
        AddMarginEditor(layoutPanel, "Writing margins · mm", pending.Margins, refresh, numberFields);
        var layoutHelp = Label("", 12, Muted, FontWeights.Normal, new Thickness(0, 10, 0, 5));
        layoutHelp.TextWrapping = TextWrapping.Wrap;
        layoutPanel.Children.Add(layoutHelp);
        AddMarginEditor(pdfPanel, "Print margins · mm", printing.Margins, refresh, numberFields);
        var printHelp = Label("Print margins frame the PDF content. Page numbers reserve at least 6.35 mm at the bottom.",
            11, Muted, FontWeights.Normal, new Thickness(0, 6, 0, 7));
        printHelp.TextWrapping = TextWrapping.Wrap;
        pdfPanel.Children.Add(printHelp);
        var breakPanel = new StackPanel();
        pdfPanel.Children.Add(breakPanel);
        Field(breakPanel, "Manual page breaks");
        var breakFiles = new ComboBox { MinHeight = 29, Margin = new Thickness(0, 0, 0, 4) };
        breakPanel.Children.Add(breakFiles);
        var entry = Input(breakPanel, "Distance from top · mm", "");
        var breakActions = new UniformGrid { Columns = 2 };
        breakPanel.Children.Add(breakActions);
        Action updateBreaks = delegate
        {
            breakFiles.ItemsSource = printing.Breaks.OrderBy(value => value).Select(value => MillimetersText(value) + " mm").ToArray();
            breakFiles.SelectedIndex = printing.Breaks.Count - 1;
            refresh();
        };
        Action<double> addBreak = cut =>
        {
            if (!SheetLayout.IsValidBreak(cut) || cut > canvas.Height)
            { statusLine.Text = "Choose a break inside the current writing area."; return; }
            if (printing.Breaks.Any(other => Math.Abs(cut - other) < .5)) return;
            printing.Breaks.Add(cut);
            updateBreaks();
        };
        ReviewAction(breakActions, "Add break", false, delegate
        {
            double mm;
            if (double.TryParse(entry.Text, out mm)) addBreak(mm * DipsPerMillimeter);
            else statusLine.Text = "Enter a break position in millimeters.";
        });
        ReviewAction(breakActions, "At view center", false, delegate
        {
            var visible = VisiblePageBounds();
            if (!visible.IsEmpty) addBreak(visible.Top + visible.Height / 2);
        });
        ReviewAction(breakPanel, "Remove selected break", false, delegate
        {
            if (breakFiles.SelectedIndex < 0) return;
            printing.Breaks.Remove(printing.Breaks.OrderBy(value => value).ElementAt(breakFiles.SelectedIndex));
            updateBreaks();
        });
        Action describeMode = delegate
        {
            breakPanel.IsEnabled = pending.Mode != SheetMode.Fixed;
            layoutHelp.Text = new[] {
                "One sheet. The canvas uses the printable area inside the PDF margins.",
                "A stack of sheets. Use the plus button beside the paper picker to add another sheet.",
                "Scroll down to add sheets. The width stays fixed and PDF breaks stay visible.",
                "Scroll down or right to expand. PDF sheets tile across and down unless width fitting is on."
            }[(int)pending.Mode];
        };
        mode.SelectionChanged += delegate
        {
            pending.Mode = (SheetMode)mode.SelectedIndex;
            fitWidth.IsEnabled = pending.Mode == SheetMode.InfiniteCanvas;
            if (pending.Mode == SheetMode.InfiniteVertical) { printing.Guides = true; guides.IsChecked = true; }
            describeLines();
            describeMode();
            refresh();
        };
        describeLines();
        describeMode();
        apply.Click += delegate
        {
            if (!ApplyPaper(pending, printing)) return;
            window.Close();
            SetStatus("Paper settings saved for this document.");
        };
        updateBreaks();
        window.ShowDialog();
    }

    private static Slider PaperSlider(Panel panel, string label, double minimum, double maximum, double value,
        double step, string suffix, Action<double> change)
    {
        var field = Field(panel, label);
        panel.Children.Remove(field);
        var row = new DockPanel { Margin = field.Margin };
        field.Margin = new Thickness(0);
        field.FontWeight = FontWeights.Normal;
        field.Foreground = Ink;
        var number = Label(value.ToString("0.##") + suffix, Ui.Small, Muted);
        DockPanel.SetDock(number, Dock.Right);
        row.Children.Add(number);
        row.Children.Add(field);
        panel.Children.Add(row);
        var slider = new Slider { Minimum = minimum, Maximum = maximum, Value = value,
            TickFrequency = step, IsSnapToTickEnabled = true, SmallChange = step, LargeChange = step * 4 };
        System.Windows.Automation.AutomationProperties.SetName(slider, label);
        slider.ValueChanged += delegate
        {
            number.Text = slider.Value.ToString("0.##") + suffix;
            change(slider.Value);
        };
        panel.Children.Add(slider);
        return slider;
    }

    private static string MillimetersText(double dips) { return (dips / DipsPerMillimeter).ToString("0.##"); }

    private static void AddMarginEditor(Panel host, string title, PaperInsets margin, Action refresh, List<Func<bool>> fields)
    {
        Field(host, title);
        var grid = new UniformGrid { Columns = 2 };
        host.Children.Add(grid);
        AddMarginField(grid, "Left", margin.Left, value => margin.Left = value, refresh, fields);
        AddMarginField(grid, "Right", margin.Right, value => margin.Right = value, refresh, fields);
        AddMarginField(grid, "Top", margin.Top, value => margin.Top = value, refresh, fields);
        AddMarginField(grid, "Bottom", margin.Bottom, value => margin.Bottom = value, refresh, fields);
    }

    private static void AddMarginField(Panel host, string label, double value, Action<double> set,
        Action refresh, List<Func<bool>> fields)
    {
        // The right column ends where the boxes above and below end.
        var column = new StackPanel { Margin = new Thickness(0, 0, host.Children.Count % 2 == 0 ? 6 : 0, 0) };
        host.Children.Add(column);
        var input = Input(column, label, MillimetersText(value));
        fields.Add(delegate
        {
            double mm;
            return double.TryParse(input.Text, out mm) && mm >= 0 && mm <= 50;
        });
        input.TextChanged += delegate
        {
            double mm;
            if (double.TryParse(input.Text, out mm) && mm >= 0 && mm <= 50) set(mm * DipsPerMillimeter);
            refresh();
        };
    }

    private static void DrawPaperThumbnail(DrawingContext drawing, Size size, DocumentPaper settings, PaperTemplate template)
    {
        var paper = settings.Copy();
        paper.Template = template.Name;
        if (template.Name != settings.Template) paper.Spacing = template.Spacing;
        paper.Thickness = Math.Max(2.4, paper.Thickness);
        double scale = size.Width / 420;
        drawing.PushTransform(new ScaleTransform(scale, scale));
        var area = new Rect(0, 0, 420, size.Height / scale);
        PaperRenderer.Draw(drawing, paper, area, null, true);
        drawing.Pop();
    }

    private static void DrawSheetPreview(DrawingContext drawing, Size viewport, DocumentPaper paper,
        PagePrintSettings settings, SheetLayout sheets, int index, BitmapSource content)
    {
        if (sheets == null || viewport.Width < 28 || viewport.Height < 28) return;
        var physical = sheets.Size;
        var sheet = sheets.Sheet(index);
        double scale = Math.Min((viewport.Width - 24) / physical.Width, (viewport.Height - 24) / physical.Height);
        drawing.PushTransform(new TranslateTransform((viewport.Width - physical.Width * scale) / 2,
            (viewport.Height - physical.Height * scale) / 2));
        drawing.PushTransform(new ScaleTransform(scale, scale));
        var paperColor = PaperAppearance.Background(paper.Color);
        var bounds = new Rect(physical);
        drawing.DrawRectangle(new SolidColorBrush(paperColor), new Pen(PaperEdge, 1 / scale), bounds);
        double printScale = sheets.PrintScale;
        var inside = new Rect(sheets.Margins.Left, sheets.Margins.Top, sheet.Width * printScale, sheet.Height * printScale);
        if (content != null) drawing.DrawImage(content, inside);
        else
        {
            drawing.PushClip(new RectangleGeometry(inside));
            drawing.PushTransform(new TranslateTransform(inside.X - sheet.X * printScale, inside.Y - sheet.Y * printScale));
            drawing.PushTransform(new ScaleTransform(printScale, printScale));
            PaperRenderer.DrawSheet(drawing, paper, sheet, sheet);
            drawing.Pop();
            drawing.Pop();
            drawing.Pop();
            var frame = new Pen(new SolidColorBrush(AppearanceMath.Legible(Color.FromRgb(87, 126, 170), paperColor, 3)), 1 / scale)
                { DashStyle = DashStyles.Dash };
            if (!inside.Equals(bounds)) drawing.DrawRectangle(null, frame, inside);
            var inset = paper.Margins.Limited(sheet.Size);
            if (inset != new Thickness(0))
            {
                var writing = new Rect(inside.X + inset.Left * printScale, inside.Y + inset.Top * printScale,
                    inside.Width - (inset.Left + inset.Right) * printScale,
                    inside.Height - (inset.Top + inset.Bottom) * printScale);
                drawing.DrawRectangle(null, frame, writing);
            }
        }
        if (settings.PageNumbers)
        {
            var label = new FormattedText((index + 1).ToString(CultureInfo.CurrentCulture), CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12,
                new SolidColorBrush(AppearanceMath.Legible(Colors.Gray, paperColor, 4.5)), 1);
            drawing.DrawText(label, new Point((physical.Width - label.Width) / 2, physical.Height - sheets.Margins.Bottom * .68));
        }
        drawing.Pop();
        drawing.Pop();
    }
}
