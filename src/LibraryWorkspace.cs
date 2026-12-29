using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

// Renders small page pictures away from the UI thread, one at a time and below normal priority.
internal static class PageThumbnails
{
    private const int Kept = 160;
    private const double PixelWidth = 200;
    private static readonly object Gate = new object();
    private static readonly LinkedList<Job> Waiting = new LinkedList<Job>();
    private static readonly Dictionary<NoteContent, BitmapSource> Ready = new Dictionary<NoteContent, BitmapSource>();
    private static readonly Queue<NoteContent> Age = new Queue<NoteContent>();
    private static Thread worker;

    private sealed class Job
    {
        internal NoteContent Content;
        internal Dispatcher Owner;
        internal Action<BitmapSource> Done;
    }

    internal static BitmapSource Find(NoteContent content)
    {
        BitmapSource image;
        lock (Gate) return Ready.TryGetValue(content, out image) ? image : null;
    }

    internal static void Request(NoteContent content, Action<BitmapSource> done)
    {
        lock (Gate)
        {
            Waiting.AddLast(new Job { Content = content, Owner = Dispatcher.CurrentDispatcher, Done = done });
            if (worker == null)
            {
                worker = new Thread(Work) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Noteleaf page thumbnails" };
                worker.SetApartmentState(ApartmentState.STA);
                worker.Start();
            }
            Monitor.Pulse(Gate);
        }
    }

    private static void Work()
    {
        while (true)
        {
            Job job;
            lock (Gate)
            {
                while (Waiting.Count == 0) Monitor.Wait(Gate);
                job = Waiting.First.Value;
                Waiting.RemoveFirst();
            }
            var image = Find(job.Content);
            if (image == null)
            {
                try { image = Noteleaf.DrawPageThumbnail(job.Content, PixelWidth); }
                catch (Exception) { continue; } // A page that cannot be drawn keeps its blank paper preview.
                lock (Gate)
                {
                    if (!Ready.ContainsKey(job.Content)) Age.Enqueue(job.Content);
                    Ready[job.Content] = image;
                    while (Age.Count > Kept) Ready.Remove(Age.Dequeue());
                }
            }
            var ready = image;
            var done = job.Done;
            job.Owner.BeginInvoke(DispatcherPriority.Background, new Action(delegate { done(ready); }));
        }
    }
}

internal sealed class PageThumb : FrameworkElement
{
    private NoteContent content;
    private BitmapSource image;
    private Brush blank = Brushes.White;
    private static readonly Pen Edge = MakeEdge();

    public PageThumb() { RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality); SnapsToDevicePixels = true; }

    private static Pen MakeEdge()
    {
        var pen = new Pen(new SolidColorBrush(Color.FromArgb(84, 118, 124, 132)), 1);
        pen.Freeze();
        return pen;
    }

    internal void Show(NoteContent next)
    {
        if (content == next) return;
        content = next;
        blank = new SolidColorBrush(PaperAppearance.Background(next.PaperSettings == null ? next.PaperTone : next.PaperSettings.Color));
        blank.Freeze();
        var known = PageThumbnails.Find(next);
        if (known != null) image = known;
        else PageThumbnails.Request(next, delegate(BitmapSource ready)
        {
            if (content != next) return;
            image = ready;
            InvalidateVisual();
        });
        InvalidateVisual();
    }

    internal BitmapSource Picture { get { return image; } }

    // The page itself, without the empty strip beside or above it
    internal Rect PictureArea
    {
        get
        {
            var area = new Rect(RenderSize);
            if (image == null) return area;
            double scale = Math.Min(area.Width / image.PixelWidth, area.Height / image.PixelHeight);
            var size = new Size(image.PixelWidth * scale, image.PixelHeight * scale);
            return new Rect(Math.Round((area.Width - size.Width) / 2), Math.Round((area.Height - size.Height) / 2), Math.Round(size.Width), Math.Round(size.Height));
        }
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (RenderSize.Width < 4 || RenderSize.Height < 4) return;
        var area = PictureArea;
        double radius = area.Width > 60 ? 5 : 3;
        drawing.PushClip(new RectangleGeometry(area, radius, radius));
        drawing.DrawRectangle(blank, null, area);
        if (image != null) drawing.DrawImage(image, area);
        drawing.Pop();
        drawing.DrawRoundedRectangle(null, Edge, new Rect(area.X + .5, area.Y + .5, area.Width - 1, area.Height - 1), radius, radius);
    }
}

internal sealed partial class Noteleaf
{
    private sealed class CoverColor
    {
        internal readonly string Name;
        internal readonly Color Light, Dark;
        internal CoverColor(string name, string light, string dark)
        {
            Name = name;
            Light = (Color)ColorConverter.ConvertFromString(light);
            Dark = (Color)ColorConverter.ConvertFromString(dark);
        }
    }

    private static readonly CoverColor[] SectionPalette =
    {
        new CoverColor("Rose", "#B4506A", "#C97489"), new CoverColor("Blue", "#46698F", "#7093BA"),
        new CoverColor("Moss", "#4B7D61", "#6B9F82"), new CoverColor("Ochre", "#A98234", "#C2A05C"),
        new CoverColor("Plum", "#775275", "#9D779B"), new CoverColor("Sea", "#37797F", "#5F9FA5"),
        new CoverColor("Clay", "#AF6046", "#C68268"), new CoverColor("Slate", "#56606B", "#828D99")
    };

    private Color CoverOf(Section section)
    {
        var choice = SectionPalette.FirstOrDefault(item => item.Name == section.Color) ?? SectionPalette[SectionPalette.Length - 1];
        return effectiveDark ? choice.Dark : choice.Light;
    }

    // A bound notebook in the section's color. The leaf mark only appears when there is room for it.
    private sealed class NotebookCover : FrameworkElement
    {
        private readonly Noteleaf owner;
        private readonly Section section;
        private static readonly Geometry Leaf = Geometry.Parse("M0,12 C0,4 6,0 14,0 C14,8 9,13 1.5,12.5 M0,15 C2,10 5,7 9.5,4.5");

        internal NotebookCover(Noteleaf owner, Section section) { this.owner = owner; this.section = section; }

        protected override void OnRender(DrawingContext drawing)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 6 || h < 6) return;
            var color = owner.CoverOf(section);
            double radius = Math.Max(2.5, w * .09), spine = Math.Max(3, Math.Round(w * .13));
            bool large = w > 40;
            if (large)
            {
                // A soft foot under the book, then the block of pages, which shows past the cover on the open side
                drawing.DrawRoundedRectangle(Shade(26, 0), null, new Rect(1, 4, w + 1.5, h - 1.5), radius, radius);
                drawing.DrawRoundedRectangle(Shade(20, 0), null, new Rect(0, 2.5, w + .5, h - 1), radius, radius);
                drawing.DrawRoundedRectangle(ColorBrush(owner.effectiveDark ? "#C9CBCE" : "#FBFBFA"), new Pen(Shade(38, 0), .75), new Rect(3, 2.5, w - 1.5, h - 5), radius * .6, radius * .6);
                for (double x = w - .2; x < w + 1.2; x += 1) drawing.DrawRectangle(Shade(30, 0), null, new Rect(x, 5, .4, h - 10));
            }
            var face = new Rect(0, 0, large ? w - 1 : w, h);
            var cloth = new LinearGradientBrush(AppearanceMath.Mix(color, Colors.White, .1), AppearanceMath.Mix(color, Colors.Black, .1), new Point(0, 0), new Point(.8, 1));
            drawing.PushClip(new RectangleGeometry(face, radius, radius));
            drawing.DrawRectangle(cloth, null, face);
            if (large)
            {
                // Woven cloth, just strong enough to keep the cover from looking like a flat swatch
                for (double y = 1.5; y < h; y += 2) drawing.DrawRectangle(Shade(9, 0), null, new Rect(spine, y, w, .6));
                for (double x = spine + 2; x < w; x += 2) drawing.DrawRectangle(Shade(9, 255), null, new Rect(x, 0, .6, h));
            }
            // The spine turns away from the light, with a pressed fold beside it.
            var round = new LinearGradientBrush { EndPoint = new Point(1, 0) };
            round.GradientStops.Add(new GradientStop(AppearanceMath.Mix(color, Colors.Black, .36), 0));
            round.GradientStops.Add(new GradientStop(AppearanceMath.Mix(color, Colors.Black, .12), .5));
            round.GradientStops.Add(new GradientStop(AppearanceMath.Mix(color, Colors.Black, .24), 1));
            drawing.DrawRectangle(round, null, new Rect(0, 0, spine, h));
            if (large)
            {
                drawing.DrawRectangle(Shade(60, 0), null, new Rect(spine, 0, 1, h));
                drawing.DrawRectangle(Shade(46, 255), null, new Rect(spine + 1, 0, .8, h));
                var line = new Pen(Shade(58, 0), 1.3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
                var foil = new Pen(Shade(205, 255), 1.3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
                // The leaf is pressed into the cloth: its shadow first, then the foil.
                drawing.PushTransform(new TranslateTransform(w - 27, h - 28.2));
                drawing.DrawGeometry(null, line, Leaf);
                drawing.Pop();
                drawing.PushTransform(new TranslateTransform(w - 27, h - 29));
                drawing.DrawGeometry(null, foil, Leaf);
                drawing.Pop();
            }
            drawing.Pop();
            // Light catches the edge of the board.
            face.Inflate(-.5, -.5);
            drawing.DrawRoundedRectangle(null, new Pen(Shade(large ? (byte)44 : (byte)28, 255), .8), face, radius, radius);
        }

        private static Brush Shade(byte strength, byte tone)
        {
            var brush = new SolidColorBrush(Color.FromArgb(strength, tone, tone, tone));
            brush.Freeze();
            return brush;
        }
    }

    // The top of the page, as much as its thumbnail shows
    private static Rect ThumbnailRegion(NoteContent content)
    {
        var tile = MakeSheets(ReadPaper(content), content.Print ?? new PagePrintSettings(), new Size(content.Width, content.Height)).Tile;
        double width = PaperRenderer.Clamp(tile.Width, 200, 4000);
        return new Rect(0, 0, width, PaperRenderer.Clamp(tile.Height, width * .55, width * 1.5));
    }

    internal static BitmapSource DrawPageThumbnail(NoteContent content, double pixelWidth)
    {
        var paper = ReadPaper(content);
        var region = ThumbnailRegion(content);
        double width = region.Width, height = region.Height;
        double scale = pixelWidth / Math.Max(width, height / 1.32);
        // Hairline rules vanish at this size, so they are drawn a little stronger.
        paper.Thickness = Math.Max(2.2, paper.Thickness);
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            drawing.PushTransform(new ScaleTransform(scale, scale));
            drawing.PushClip(new RectangleGeometry(region));
            PaperRenderer.Draw(drawing, paper, region, null, true);
            var layers = new List<KeyValuePair<int, Action>>();
            foreach (var item in content.Pictures)
            {
                var picture = item;
                layers.Add(new KeyValuePair<int, Action>(picture.Layer, delegate
                {
                    drawing.PushTransform(new MatrixTransform(picture.Matrix));
                    drawing.DrawImage(LoadPicture(picture), new Rect(0, 0, picture.Width, picture.Height));
                    drawing.Pop();
                }));
            }
            if (content.StoredInk != null)
                foreach (var stroke in content.StoredInk.Restore())
                {
                    if (!stroke.GetBounds().IntersectsWith(region)) continue;
                    var item = new PageItem(stroke);
                    layers.Add(new KeyValuePair<int, Action>(item.Layer, delegate { item.Draw(drawing, paper.Color); }));
                }
            foreach (var item in content.TextObjects)
            {
                var text = item;
                layers.Add(new KeyValuePair<int, Action>(text.Layer, delegate
                {
                    var color = PaperAppearance.DisplayInk((Color)ColorConverter.ConvertFromString(text.Color), paper.Color, false);
                    drawing.PushTransform(new MatrixTransform(text.Matrix));
                    drawing.DrawText(PageItem.FormatText(text, new SolidColorBrush(color)), new Point());
                    drawing.Pop();
                }));
            }
            foreach (var layer in layers.OrderBy(entry => entry.Key)) layer.Value();
        }
        var image = new RenderTargetBitmap((int)Math.Ceiling(width * scale), (int)Math.Ceiling(height * scale), 96, 96, PixelFormats.Pbgra32);
        image.Render(visual);
        image.Freeze();
        return image;
    }

    private Border library;
    private bool libraryOpen;
    private string libraryFilter = "All";
    private Section librarySection;
    private TextBlock libraryTitle;
    private Segmented libraryFilters, libraryViews;
    private Button librarySort;
    private readonly TextBox librarySearch = CreateTextInput();
    private readonly StackPanel libraryCovers = new StackPanel { Orientation = Orientation.Horizontal };
    private readonly WrapPanel libraryPages = new WrapPanel();
    private ScrollViewer libraryScroll;

    private bool LibraryOpen { get { return libraryOpen; } }

    private void ToggleLibrary()
    {
        if (libraryOpen) ReturnFromLibrary();
        else ShowLibrary(libraryFilter, null);
    }

    private void ShowLibrary(string filter, Section section)
    {
        FinishGesture();
        ClosePopover();
        EndRename();
        if (focusView) ToggleFocusView();
        if (library == null) BuildLibrary();
        libraryFilter = filter;
        librarySection = section;
        libraryTag = null;
        bool opening = !libraryOpen;
        libraryOpen = true;
        libraryFilters.Select(Array.IndexOf(LibraryFilterNames, filter), false);
        if (opening)
        {
            if (current != null) RefreshThumbnail(current);
            library.Visibility = Visibility.Visible;
            library.IsHitTestVisible = true;
        }
        RefreshLibrary();
        libraryButton.Background = AccentLight;
        if (!opening) return;
        FlyToLibrary();
        Animate(library, OpacityProperty, 0, 1, Ui.Quick);
        Cascade(libraryPages);
        if (IsLoaded) librarySearch.Focus();
    }

    private void CloseLibrary()
    {
        if (!libraryOpen) return;
        libraryOpen = false;
        libraryButton.Background = Brushes.Transparent;
        library.IsHitTestVisible = false;
        librarySearch.Clear();
        Animate(library, OpacityProperty, 1, 0, Ui.Quick, null, delegate { if (!libraryOpen) library.Visibility = Visibility.Collapsed; });
        if (IsLoaded && current != null) canvas.Focus();
    }

    private static readonly string[] LibraryFilterNames = { "All", "Favorites", "Recent" };

    private void BuildLibrary()
    {
        var grid = new Grid();
        foreach (var height in new[] { GridLength.Auto, GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star) })
            grid.RowDefinitions.Add(new RowDefinition { Height = height });

        var top = new DockPanel { Margin = new Thickness(24, 16, 18, 14) };
        var close = DockButton(CloseIcon, "Close library (Esc)", ReturnFromLibrary);
        close.Width = close.Height = Ui.ControlHeight;
        close.Margin = new Thickness(8, 0, 0, 0);
        DockPanel.SetDock(close, Dock.Right);
        top.Children.Add(close);
        var add = QuietButton("New page", PlusIcon, AddNote);
        DockPanel.SetDock(add, Dock.Right);
        top.Children.Add(add);
        var search = SearchField(librarySearch, "Search all pages");
        search.Width = 210;
        search.Margin = new Thickness(12, 0, 8, 0);
        DockPanel.SetDock(search, Dock.Right);
        top.Children.Add(search);
        librarySearch.TextChanged += delegate { if (libraryOpen) RefreshLibrary(); };
        libraryTitle = Label("Library", Ui.Heading, Ink, FontWeights.SemiBold);
        libraryTitle.TextTrimming = TextTrimming.CharacterEllipsis;
        top.Children.Add(libraryTitle);
        Place(grid, top, 0);

        // Room above for a cover that grows
        libraryCovers.Margin = new Thickness(6, 9, 18, 0);
        Place(grid, new ScrollViewer { Content = libraryCovers, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false }, 1);

        var bar = new DockPanel { Margin = new Thickness(24, 14, 24, 8) };
        libraryViews = new Segmented("Page view", new[] { "Grid", "List" }, book.LibraryAsList ? 1 : 0, delegate(int index)
        {
            book.LibraryAsList = index == 1;
            RefreshLibrary();
            Cascade(libraryPages);
            ScheduleSave();
        }) { Width = 116 };
        DockPanel.SetDock(libraryViews, Dock.Right);
        bar.Children.Add(libraryViews);
        librarySort = MakeButton(null, null, "Sort pages", null);
        librarySort.Height = Ui.ControlHeight;
        librarySort.FontSize = Ui.Small;
        librarySort.Margin = new Thickness(0, 0, 8, 0);
        librarySort.Click += delegate { ShowLibrarySort(); };
        DockPanel.SetDock(librarySort, Dock.Right);
        bar.Children.Add(librarySort);
        BuildLibraryTags(bar);
        libraryFilters = new Segmented("Show pages", new[] { "All pages", "Favorites", "Recent" }, 0, delegate(int index)
        {
            libraryFilter = LibraryFilterNames[index];
            RefreshLibrary();
            Cascade(libraryPages);
        }) { Width = 252, HorizontalAlignment = HorizontalAlignment.Left };
        bar.Children.Add(libraryFilters);
        Place(grid, bar, 2);

        libraryPages.Margin = new Thickness(18, 0, 18, 24);
        libraryPages.Background = Brushes.Transparent;
        libraryScroll = new ScrollViewer { Content = libraryPages, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
        Place(grid, libraryScroll, 3);
        SetupLibraryDrag();

        library = new Border { Background = Chrome, Child = grid, Visibility = Visibility.Collapsed };
        Grid.SetRowSpan(library, 4);
        Panel.SetZIndex(library, 4);
        Place(workspace, library, 1);
    }

    private void ShowLibrarySort()
    {
        var panel = PopoverPanel("Sort by", 184);
        foreach (string name in new[] { "Section order", "Title", "Last opened" })
        {
            string choice = name;
            panel.Children.Add(PopoverChoice(name, LibrarySort == name, delegate
            {
                book.LibrarySort = choice;
                SlideChildren(libraryPages, RefreshLibrary);
                ScheduleSave();
            }));
        }
        ShowPopover(librarySort, panel);
    }

    private string LibrarySort
    {
        get { return book.LibrarySort == "Title" || book.LibrarySort == "Last opened" ? book.LibrarySort : "Section order"; }
    }

    private Note[] LibraryNotes()
    {
        var pages = librarySection == null ? book.Sections.SelectMany(section => section.Pages) : librarySection.Pages;
        if (libraryFilter == "Favorites") pages = pages.Where(page => page.Favorite);
        if (libraryTag != null) pages = pages.Where(page => HasTag(page, libraryTag));
        string query = librarySearch.Text.Trim();
        if (query.Length > 0) pages = pages.Where(page => PageMatches(page, query));
        if (libraryFilter == "Recent") return pages.Where(page => page.OpenedUtc.Year > 2000).OrderByDescending(page => page.OpenedUtc).Take(30).ToArray();
        if (LibrarySort == "Title") pages = pages.OrderBy(page => DisplayTitle(page), StringComparer.CurrentCultureIgnoreCase);
        else if (LibrarySort == "Last opened") pages = pages.OrderByDescending(page => page.OpenedUtc);
        return pages.ToArray();
    }

    private void RefreshLibrary()
    {
        if (libraryViews != null) libraryViews.Select(book.LibraryAsList ? 1 : 0, false);
        if (library == null || !libraryOpen) return;
        if (librarySection != null && !book.Sections.Contains(librarySection)) librarySection = null;
        libraryTitle.Text = librarySection == null ? "Library" : librarySection.Title;
        ((StackPanel)librarySort.Content).Children.Clear();
        ((StackPanel)librarySort.Content).Children.Add(new TextBlock { Text = libraryFilter == "Recent" ? "Last opened" : LibrarySort, VerticalAlignment = VerticalAlignment.Center });
        var arrow = IconGlyph(ChevronIcon, Muted, 9);
        arrow.Margin = new Thickness(6, 1, 0, 0);
        ((StackPanel)librarySort.Content).Children.Add(arrow);
        librarySort.IsEnabled = libraryFilter != "Recent";
        RefreshLibraryTags();

        libraryCovers.Children.Clear();
        foreach (var section in book.Sections) libraryCovers.Children.Add(CoverTile(section));
        var create = CoverTile(null);
        libraryCovers.Children.Add(create);

        var notes = LibraryNotes();
        libraryPages.Children.Clear();
        foreach (var page in notes) libraryPages.Children.Add(book.LibraryAsList ? LibraryRow(page) : LibraryCard(page));
        if (notes.Length > 0) return;
        string message = librarySearch.Text.Trim().Length > 0 ? "No pages match your search." :
            libraryTag != null ? "No pages here are tagged #" + libraryTag + "." :
            libraryFilter == "Favorites" ? "No favorites yet. Right-click a page and choose Add to favorites." :
            libraryFilter == "Recent" ? "Pages you open will appear here." : "This section has no pages.";
        libraryPages.Children.Add(Label(message, Ui.Body, Muted, FontWeights.Normal, new Thickness(7, 18, 0, 0)));
    }

    private Button CoverTile(Section section)
    {
        bool selected = section != null && section == librarySection;
        var tile = MakeButton(null, null, section == null ? "New section" : section.Title, delegate
        {
            if (section == null) { AddLibrarySection(); return; }
            librarySection = selected ? null : section;
            RefreshLibrary();
            Cascade(libraryPages);
        });
        tile.Width = 108;
        tile.Height = 136;
        tile.Padding = new Thickness(0);
        tile.Tag = section;
        tile.ToolTip = section == null ? null : selected ? "Show every section" : "Show only this section";
        tile.Background = selected ? AccentLight : Brushes.Transparent;
        tile.Template = ButtonTemplate(radius: Ui.RadiusCard);
        System.Windows.Automation.AutomationProperties.SetItemStatus(tile, selected ? "Selected" : "");
        var stack = new StackPanel { Width = 104 };
        if (section == null)
            stack.Children.Add(new Grid { Width = 68, Height = 88, Children = {
                new System.Windows.Shapes.Rectangle { RadiusX = 6, RadiusY = 6, Stroke = ScrollThumb, StrokeThickness = 1.2, StrokeDashArray = new DoubleCollection(new[] { 3.0, 3.0 }) },
                IconGlyph(PlusIcon, Muted, 17) } });
        else
        {
            stack.Children.Add(new NotebookCover(this, section) { Width = 68, Height = 88 });
            tile.PreviewMouseRightButtonUp += delegate(object sender, MouseButtonEventArgs e) { e.Handled = true; ShowSectionOptions(tile, section); };
        }
        var title = Label(section == null ? "New section" : section.Title, Ui.Small, section == null ? Muted : Ink, FontWeights.SemiBold, new Thickness(1, 7, 1, 0));
        title.HorizontalAlignment = HorizontalAlignment.Center;
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        stack.Children.Add(title);
        {
            var count = Label(section == null ? " " : section.Pages.Count == 1 ? "1 page" : section.Pages.Count + " pages", Ui.Caption, Muted, FontWeights.Normal, new Thickness(0, 1, 0, 0));
            count.HorizontalAlignment = HorizontalAlignment.Center;
            stack.Children.Add(count);
        }
        tile.Content = stack;
        Swell.Content(tile, .1, 3);
        Swell.Choose(tile, selected);
        return tile;
    }

    private void AddLibrarySection()
    {
        string title = EnterName("New section", "Section name", "New section");
        if (title == null) return;
        var section = new Section { Title = title };
        section.Pages.Add(new Note());
        book.Sections.Add(section);
        librarySection = section;
        RebuildSections();
        ScheduleSave();
    }

    private static string OpenedText(Note page)
    {
        if (page.OpenedUtc.Year <= 2000) return "Not opened yet";
        var day = page.OpenedUtc.ToLocalTime().Date;
        if (day == DateTime.Today) return "Opened today";
        if (day == DateTime.Today.AddDays(-1)) return "Opened yesterday";
        return "Opened " + day.ToString(day.Year == DateTime.Today.Year ? "d MMM" : "d MMM yyyy");
    }

    private Button LibraryItem(Note page)
    {
        var button = MakeButton(null, null, DisplayTitle(page), delegate { OpenFromLibrary(page); });
        button.ToolTip = null;
        button.Tag = page;
        button.Template = ButtonTemplate(radius: Ui.RadiusCard);
        button.Background = page == current ? AccentLight : Brushes.Transparent;
        button.PreviewMouseRightButtonUp += delegate(object sender, MouseButtonEventArgs e) { e.Handled = true; ShowPageOptions(button, page); };
        button.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Apps && !(e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift)) return;
            e.Handled = true;
            ShowPageOptions(button, page);
        };
        return button;
    }

    private static FrameworkElement FavoriteMark()
    {
        var star = IconGlyph(StarIcon, AccentBorder, 12);
        star.Fill = AccentBorder;
        star.Margin = new Thickness(5, 0, 0, 0);
        return star;
    }

    private string SectionNameOf(Note page)
    {
        var owner = book.Sections.FirstOrDefault(section => section.Pages.Contains(page));
        return owner == null ? "" : owner.Title;
    }

    private Button LibraryCard(Note page)
    {
        var card = LibraryItem(page);
        Swell.Content(card, .05);
        Swell.Choose(card, page == current);
        card.Width = 136;
        card.Height = 218;
        card.Padding = new Thickness(6);
        card.Margin = new Thickness(0, 0, 6, 6);
        var stack = new StackPanel { Width = 120 };
        var thumb = new PageThumb { Width = 120, Height = 168 };
        thumb.Show(page.Content);
        stack.Children.Add(thumb);
        var name = new DockPanel { Margin = new Thickness(1, 7, 1, 0) };
        if (page.Favorite) { var mark = FavoriteMark(); DockPanel.SetDock(mark, Dock.Right); name.Children.Add(mark); }
        var title = Label(DisplayTitle(page), Ui.Small, Ink, FontWeights.SemiBold);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        name.Children.Add(title);
        stack.Children.Add(name);
        string tags = TagText(page);
        var detail = Label((tags.Length > 0 ? tags + "  " : "") + (librarySection == null ? SectionNameOf(page) : OpenedText(page)), Ui.Caption, Muted, FontWeights.Normal, new Thickness(1, 1, 1, 0));
        detail.TextTrimming = TextTrimming.CharacterEllipsis;
        stack.Children.Add(detail);
        card.Content = stack;
        return card;
    }

    private Button LibraryRow(Note page)
    {
        var button = LibraryItem(page);
        button.Height = 54;
        button.Margin = new Thickness(0, 0, 0, 2);
        button.Padding = new Thickness(8, 0, 12, 0);
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.SetBinding(WidthProperty, new System.Windows.Data.Binding("ActualWidth") { Source = libraryPages });
        var row = new DockPanel();
        var thumb = new PageThumb { Width = 33, Height = 43, Margin = new Thickness(0, 0, 12, 0) };
        thumb.Show(page.Content);
        DockPanel.SetDock(thumb, Dock.Left);
        row.Children.Add(thumb);
        var opened = Label(OpenedText(page), Ui.Small, Muted);
        opened.Width = 124;
        DockPanel.SetDock(opened, Dock.Right);
        row.Children.Add(opened);
        var owner = Label(SectionNameOf(page), Ui.Small, Muted);
        owner.Width = 130;
        owner.TextTrimming = TextTrimming.CharacterEllipsis;
        DockPanel.SetDock(owner, Dock.Right);
        row.Children.Add(owner);
        if (TagText(page).Length > 0)
        {
            var tags = Label(TagText(page), Ui.Small, AccentText, FontWeights.Normal, new Thickness(12, 0, 16, 0));
            tags.MaxWidth = 170;
            tags.TextTrimming = TextTrimming.CharacterEllipsis;
            DockPanel.SetDock(tags, Dock.Right);
            row.Children.Add(tags);
        }
        if (page.Favorite) { var mark = FavoriteMark(); mark.Margin = new Thickness(0, 0, 12, 0); DockPanel.SetDock(mark, Dock.Right); row.Children.Add(mark); }
        var title = Label(DisplayTitle(page), Ui.Body, Ink);
        title.TextTrimming = TextTrimming.CharacterEllipsis;
        row.Children.Add(title);
        button.Content = row;
        SwellRow(button, thumb, title, 54, 0);
        return button;
    }

    // Pages can be dragged onto a section cover, and rearranged when one section is shown in its own order.
    private Button libraryCarried;
    private Vector libraryGrab;
    private Section libraryTarget;

    private bool LibraryReorders
    {
        get { return librarySection != null && libraryTag == null && libraryFilter == "All" && LibrarySort == "Section order" && librarySearch.Text.Trim().Length == 0; }
    }

    private void SetupLibraryDrag()
    {
        Point? press = null;
        Button candidate = null;
        libraryPages.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
        {
            press = e.GetPosition(libraryPages);
            candidate = libraryPages.Children.OfType<Button>().FirstOrDefault(item => new Rect(item.RenderSize).Contains(e.GetPosition(item)));
        };
        libraryPages.PreviewMouseMove += delegate(object sender, MouseEventArgs e)
        {
            if (libraryCarried == null)
            {
                if (candidate == null || !press.HasValue || e.LeftButton != MouseButtonState.Pressed) return;
                if ((e.GetPosition(libraryPages) - press.Value).Length < 7 || !libraryPages.CaptureMouse()) return;
                BeginLibraryDrag(candidate, press.Value);
            }
            MoveLibraryDrag(e.GetPosition(libraryPages));
            e.Handled = true;
        };
        libraryPages.PreviewMouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e)
        {
            press = null;
            candidate = null;
            if (libraryCarried == null) return;
            e.Handled = true;
            EndLibraryDrag(true);
        };
        libraryPages.LostMouseCapture += delegate
        {
            if (libraryCarried != null && !libraryPages.IsMouseCaptured) EndLibraryDrag(false);
        };
    }

    private void BeginLibraryDrag(Button item, Point at)
    {
        libraryCarried = item;
        libraryGrab = at - (Point)VisualTreeHelper.GetOffset(item);
        libraryTarget = null;
        Panel.SetZIndex(item, 5);
        item.Opacity = .86;
    }

    private void MoveLibraryDrag(Point at)
    {
        var over = libraryCovers.Children.OfType<Button>().FirstOrDefault(tile => tile.Tag is Section &&
            new Rect(tile.RenderSize).Contains(libraryPages.TranslatePoint(at, tile)));
        var page = (Note)libraryCarried.Tag;
        var target = over == null || ((Section)over.Tag).Pages.Contains(page) ? null : (Section)over.Tag;
        if (target != libraryTarget)
        {
            libraryTarget = target;
            foreach (Button tile in libraryCovers.Children)
                tile.Background = tile.Tag != null && tile.Tag == target ? PressFill : tile.Tag != null && tile.Tag == librarySection ? AccentLight : Brushes.Transparent;
        }
        if (LibraryReorders && target == null)
        {
            var items = libraryPages.Children.OfType<Button>().ToList();
            int from = items.IndexOf(libraryCarried);
            int place = items.FindIndex(item => item != libraryCarried && new Rect((Point)VisualTreeHelper.GetOffset(item), item.RenderSize).Contains(at));
            if (place >= 0 && place != from)
            {
                var before = items.ToDictionary(item => item, item => (Point)VisualTreeHelper.GetOffset(item));
                libraryPages.Children.RemoveAt(from);
                libraryPages.Children.Insert(place, libraryCarried);
                libraryPages.UpdateLayout();
                foreach (var item in items)
                    if (item != libraryCarried) Travel(item, before[item] - (Point)VisualTreeHelper.GetOffset(item), Ui.Quick);
            }
        }
        var shift = MotionTransform<TranslateTransform>(libraryCarried);
        var offset = at - libraryGrab - (Point)VisualTreeHelper.GetOffset(libraryCarried);
        NoteleafMotion.Mover.Stop(shift, TranslateTransform.XProperty);
        NoteleafMotion.Mover.Stop(shift, TranslateTransform.YProperty);
        shift.X = offset.X;
        shift.Y = offset.Y;
    }

    private void EndLibraryDrag(bool drop)
    {
        var item = libraryCarried;
        var target = libraryTarget;
        libraryCarried = null;
        libraryTarget = null;
        if (libraryPages.IsMouseCaptured) libraryPages.ReleaseMouseCapture();
        item.Opacity = 1;
        Panel.SetZIndex(item, 0);
        if (drop && target != null) { MovePage((Note)item.Tag, target); return; }
        var shift = MotionTransform<TranslateTransform>(item);
        Travel(item, new Vector(shift.X, shift.Y), Ui.Quick);
        if (!LibraryReorders) return;
        if (!drop) { RefreshLibrary(); return; }
        var order = libraryPages.Children.OfType<Button>().Select(card => (Note)card.Tag).ToList();
        if (order.SequenceEqual(librarySection.Pages)) return;
        librarySection.Pages.Clear();
        librarySection.Pages.AddRange(order);
        if (librarySection == activeSection)
        {
            if (current != null) activeSection.ActivePage = Math.Max(0, activeSection.Pages.IndexOf(current));
            RebuildPageList();
        }
        ScheduleSave();
    }

    // The open page's picture catches up once writing has paused.
    private DispatcherTimer thumbnailTimer;

    private void QueueThumbnail()
    {
        if (thumbnailTimer == null)
        {
            thumbnailTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(1600) };
            thumbnailTimer.Tick += delegate
            {
                if (canvas.IsStylusCaptureWithin || canvas.IsMouseCaptureWithin) return;
                thumbnailTimer.Stop();
                if (current != null) RefreshThumbnail(current);
            };
            Closed += delegate { thumbnailTimer.Stop(); };
        }
        thumbnailTimer.Stop();
        thumbnailTimer.Start();
    }

    private void RefreshThumbnail(Note page)
    {
        PageThumb thumb;
        if (pageThumbs.TryGetValue(page, out thumb)) thumb.Show(page.Content);
    }
}