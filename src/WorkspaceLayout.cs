using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

// The window frame: sidebar, one title row with the page tabs, toolbar rows, canvas and status row.
internal sealed partial class Noteleaf
{
    private RowDefinition titleRow, toolbarRow, toolbarBottomRow, footerRow;
    private ColumnDefinition sidebarColumn;
    private Grid workspace;
    private FrameworkElement titleBar, sidebar, footer, emptyPage;
    private Button sidebarToggle, libraryButton;
    private ScrollViewer tabScroll;
    private DockPanel tabHost;
    private Border dockHint;
    private readonly Dictionary<Note, PageThumb> pageThumbs = new Dictionary<Note, PageThumb>();
    private ReorderDrag pageDrag, sectionDrag, tabDrag;

    private bool SidebarShown { get { return !focusView && !book.SidebarHidden; } }

    private UIElement BuildLayout()
    {
        var root = new Grid();
        sidebarColumn = new ColumnDefinition { Width = new GridLength(SidebarShown ? Ui.Sidebar : 0) };
        root.ColumnDefinitions.Add(sidebarColumn);
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        workspace = new Grid { Background = Workspace, ClipToBounds = true };
        titleRow = new RowDefinition { Height = new GridLength(Ui.TitleRow) };
        toolbarRow = new RowDefinition { Height = new GridLength(Ui.ToolbarRow) };
        toolbarBottomRow = new RowDefinition { Height = new GridLength(0) };
        footerRow = new RowDefinition { Height = new GridLength(Ui.FooterRow) };
        workspace.RowDefinitions.Add(titleRow);
        workspace.RowDefinitions.Add(toolbarRow);
        workspace.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        workspace.RowDefinitions.Add(toolbarBottomRow);
        workspace.RowDefinitions.Add(footerRow);
        Grid.SetColumn(workspace, 1);
        root.Children.Add(workspace);
        sidebar = BuildSidebar();
        sidebar.Width = Ui.Sidebar;
        sidebar.HorizontalAlignment = HorizontalAlignment.Left;
        sidebar.Visibility = SidebarShown ? Visibility.Visible : Visibility.Collapsed;
        // The sidebar slides over the workspace while its column has already closed.
        Grid.SetColumnSpan(sidebar, 2);
        Panel.SetZIndex(sidebar, 2);
        root.Children.Add(sidebar);

        titleBar = BuildTitleRow();
        Place(workspace, titleBar, 0);
        toolbar = BuildToolbar();
        workspace.SizeChanged += delegate(object sender, SizeChangedEventArgs e)
        {
            toolbarScroll.MaxWidth = Math.Max(40, e.NewSize.Width - 66);
        };
        toolbar.SizeChanged += delegate { RepositionToolbar(); };

        pageArt = new PageArt();
        var page = new Grid { RenderTransform = pageScale, ClipToBounds = true };
        paperSurface = new CanvasPaper(this);
        page.Children.Add(paperSurface);
        page.Children.Add(pageArt);
        axisLayer = new AxisPreviewLayer(this);
        page.Children.Add(axisLayer);
        page.Children.Add(canvas);
        pageFrame = new Border
        {
            Child = (zoomSurface = new ZoomSurface(page, pageScale)), BorderThickness = new Thickness(1), BorderBrush = PaperEdge, CornerRadius = new CornerRadius(3),
            Margin = new Thickness(26, 4, 26, 35), HorizontalAlignment = HorizontalAlignment.Center
        };
        // It stands under the paper, outside the writing area.
        cornerAddButton = FooterButton(PlusIcon, "Add a page below", AddFromCorner);
        cornerAddButton.Width = 34;
        cornerAddButton.Height = 26;
        cornerAddButton.Focusable = false;
        cornerAddButton.HorizontalAlignment = HorizontalAlignment.Right;
        cornerAddButton.VerticalAlignment = VerticalAlignment.Bottom;
        cornerAddButton.Margin = new Thickness(0, 0, 26, 4);
        var plus = (FrameworkElement)((StackPanel)cornerAddButton.Content).Children[0];
        plus.Width = plus.Height = 16;
        var paperArea = new Grid { HorizontalAlignment = HorizontalAlignment.Center };
        paperArea.Children.Add(pageFrame);
        paperArea.Children.Add(cornerAddButton);
        scroller.Content = paperArea;
        scroller.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
        scroller.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        scroller.PanningMode = PanningMode.None;
        scroller.Background = Workspace;
        scroller.Resources["NoteleafScrollThumb"] = ScrollThumb;
        scroller.Resources[SystemColors.ControlBrushKey] = Workspace;
        scroller.Resources[typeof(ScrollBar)] = WorkspaceScrollStyle();
        Place(workspace, scroller, 2);
        printGuides = new PrintGuides(canvas, VisiblePageBounds, CanvasSheets, ScreenGuides,
            () => PaperAppearance.Background(paperTone), () => pageScale.ScaleX, () => PagesHaveGaps ? PageGap : 0);
        Place(workspace, printGuides, 2);
        dockHint = new Border { Height = 5, CornerRadius = new CornerRadius(2.5), Background = AccentBorder, Opacity = 0, IsHitTestVisible = false,
            Margin = new Thickness(80, 5, 80, 5) };
        Place(workspace, dockHint, 2);
        toolbarOverlay.SizeChanged += delegate { RepositionToolbar(); };
        Panel.SetZIndex(toolbarOverlay, 1);
        Place(workspace, toolbarOverlay, 2);
        BuildSelectionOverlay();
        BuildMinimap();
        BuildClipboardNotice();
        footer = BuildFooter();
        Place(workspace, footer, 4);
        emptyPage = BuildEmptyPage();
        Place(workspace, emptyPage, 2);
        SetupTransitions();
        return root;
    }

    private FrameworkElement BuildEmptyPage()
    {
        var empty = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        empty.Children.Add(Label("No pages open", Ui.Heading, Ink, FontWeights.SemiBold));
        ((TextBlock)empty.Children[0]).HorizontalAlignment = HorizontalAlignment.Center;
        empty.Children.Add(Label("Open a page from the sidebar or library, or start a new one.", Ui.Body, Muted, FontWeights.Normal, new Thickness(0, 5, 0, 18)));
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        var create = QuietButton("New page", PlusIcon, AddNote);
        create.Background = Accent;
        create.Template = ButtonTemplate(tactile: true);
        create.Foreground = OnAccent;
        var browse = QuietButton("Open library", LibraryIcon, delegate { ShowLibrary("All", null); });
        browse.Margin = new Thickness(8, 0, 0, 0);
        actions.Children.Add(create);
        actions.Children.Add(browse);
        empty.Children.Add(actions);
        return empty;
    }

    private FrameworkElement BuildTitleRow()
    {
        var dock = new DockPanel { LastChildFill = true };
        var caption = BuildCaptionButtons();
        DockPanel.SetDock(caption, Dock.Right);
        dock.Children.Add(caption);

        appearanceButton = TitleButton(AppearanceIcon, "Appearance and settings", null);
        appearanceButton.Margin = new Thickness(0, 0, 8, 0);
        appearanceButton.Click += delegate { ShowAppearancePopover(appearanceButton); };
        DockPanel.SetDock(appearanceButton, Dock.Right);
        dock.Children.Add(appearanceButton);

        documentActions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        WindowChrome.SetIsHitTestVisibleInChrome(documentActions, true);
        DockPanel.SetDock(documentActions, Dock.Right);
        dock.Children.Add(documentActions);
        documentActions.Children.Add(TitleButton(CameraIcon, "Snip the screen (Ctrl+Alt+S)", SnipScreen));
        exportButton = TitleButton(ExportIcon, "Export as PDF or image", ShowExport);
        documentActions.Children.Add(exportButton);
        var pageOptions = TitleButton(MoreIcon, "Page options", null);
        pageOptions.Click += delegate { if (current != null) ShowPageOptions(pageOptions, current); };
        documentActions.Children.Add(pageOptions);

        sidebarToggle = TitleButton(SidebarIcon, "Show sidebar (Ctrl+B)", ToggleSidebar);
        sidebarToggle.Margin = new Thickness(8, 0, 0, 0);
        sidebarToggle.Visibility = book.SidebarHidden ? Visibility.Visible : Visibility.Collapsed;
        DockPanel.SetDock(sidebarToggle, Dock.Left);
        dock.Children.Add(sidebarToggle);
        dock.Children.Add(BuildTabStrip());
        return new Border { Background = Chrome, BorderBrush = Line, BorderThickness = new Thickness(0, 0, 0, 1), Child = dock };
    }

    private static Button TitleButton(string icon, string help, Action action)
    {
        var button = DockButton(icon, help, action);
        button.Width = button.Height = 32;
        button.Margin = new Thickness(1, 0, 1, 0);
        WindowChrome.SetIsHitTestVisibleInChrome(button, true);
        return button;
    }

    private UIElement BuildTabStrip()
    {
        var add = TitleButton(PlusIcon, "New page (Ctrl+T)", AddNote);
        add.Margin = new Thickness(4, 0, 0, 0);
        WindowChrome.SetIsHitTestVisibleInChrome(tabList, true);
        tabScroll = new ScrollViewer
        {
            Content = tabList, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false
        };
        tabScroll.PreviewMouseWheel += delegate(object sender, MouseWheelEventArgs e)
        {
            if (tabScroll.ScrollableWidth <= 0) return;
            tabScroll.ScrollToHorizontalOffset(tabScroll.HorizontalOffset - Math.Sign(e.Delta) * 155);
            e.Handled = true;
        };
        // The new-page button follows the last tab and stays put when the tabs start to scroll.
        tabHost = new DockPanel { LastChildFill = false, Margin = new Thickness(8, 6, 8, 6) };
        tabHost.Children.Add(tabScroll);
        tabHost.Children.Add(add);
        tabHost.SizeChanged += delegate { FitTabs(); };
        tabDrag = new ReorderDrag(tabList, true, MoveTab) { Enabled = () => !titleBox.IsKeyboardFocusWithin };
        titleBox.LostKeyboardFocus += delegate { EndRename(); };
        return tabHost;
    }

    // Tabs share the row like a browser's: they shrink together before the row starts to scroll.
    private void FitTabs()
    {
        if (tabHost == null || tabHost.ActualWidth <= 40) return;
        tabScroll.MaxWidth = tabHost.ActualWidth - 38;
        if (tabs.Count == 0) return;
        double width = Math.Max(92, Math.Min(188, tabScroll.MaxWidth / tabs.Count - 4));
        foreach (var tab in tabs)
            if (Math.Abs((double)tab.Card.GetAnimationBaseValue(WidthProperty) - width) > .5) Animate(tab.Card, WidthProperty, tab.Card.ActualWidth, width, Ui.Quick);
    }

    private OpenTab CreateTab(Note page)
    {
        var tab = new OpenTab(page);
        var contents = new DockPanel();
        tab.Close = DockButton(null, "Close page tab", delegate { CloseTab(tab); });
        tab.Close.Content = IconGlyph(CloseIcon, Muted, 9);
        tab.Close.Width = tab.Close.Height = 22;
        tab.Close.Margin = new Thickness(1, 0, 5, 0);
        DockPanel.SetDock(tab.Close, Dock.Right);
        contents.Children.Add(tab.Close);
        tab.Label = Label(DisplayTitle(page), Ui.Small, Muted, FontWeights.SemiBold);
        tab.Label.TextTrimming = TextTrimming.CharacterEllipsis;
        tab.Select = MakeButton(null, null, "Open page tab", delegate { OpenNote(page); });
        tab.Select.Padding = new Thickness(11, 0, 0, 0);
        tab.Select.Height = 30;
        tab.Select.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        tab.Select.Content = tab.Label;
        tab.Select.MouseDoubleClick += delegate { if (activeTab == tab) BeginRename(); };
        contents.Children.Add(tab.Select);
        var layers = new Grid();
        layers.Children.Add(contents);
        tab.Card = new Border { Child = layers, Width = 160, Height = 32, CornerRadius = new CornerRadius(Ui.RadiusControl), BorderThickness = new Thickness(1),
            BorderBrush = Brushes.Transparent, Background = Brushes.Transparent, Margin = new Thickness(0, 0, 4, 0), Tag = tab };
        tab.Label.RenderTransformOrigin = new Point(0, .5);
        tab.Label.Margin = new Thickness(0, 0, 7, 0);
        Swell.Add(tab.Card, delegate(Swell.Part part) { Swell.Zoom(tab.Label, 1 + .06 * part.Size); });
        Swell.Loosen(tab.Label);
        tab.Card.PreviewMouseUp += delegate(object sender, MouseButtonEventArgs e)
        {
            if (e.ChangedButton != MouseButton.Middle) return;
            e.Handled = true;
            CloseTab(tab);
        };
        tab.Card.PreviewMouseRightButtonUp += delegate(object sender, MouseButtonEventArgs e)
        {
            if (titleBox.IsKeyboardFocusWithin) return;
            e.Handled = true;
            ShowTabOptions(tab);
        };
        tabs.Add(tab);
        SlideChildren(tabList, delegate { tabList.Children.Add(tab.Card); });
        RefreshTabLabel(tab);
        FitTabs();
        return tab;
    }

    private void ShowTabOptions(OpenTab tab)
    {
        var panel = PopoverPanel(null, 206);
        panel.Children.Add(PopoverAction("Rename", PencilIcon, delegate { OpenNote(tab.Page); BeginRename(); }, "F2"));
        panel.Children.Add(PopoverAction("Close tab", CloseIcon, delegate { CloseTab(tab); }, tab == activeTab ? "Ctrl+W" : null));
        var others = PopoverAction("Close other tabs", TabCloseIcon, delegate
        {
            OpenNote(tab.Page);
            foreach (var other in tabs.Where(item => item != tab).ToArray()) CloseTab(other);
        });
        others.IsEnabled = tabs.Count > 1;
        panel.Children.Add(others);
        ShowPopover(tab.Select, panel);
    }

    private const string TabCloseIcon = "M3,7 L3,19 L15,19 M7,3 L21,3 L21,15 L7,15 Z M11.5,6.5 L16.5,11.5 M16.5,6.5 L11.5,11.5";

    private void MoveTab(int from, int to)
    {
        var tab = tabs[from];
        tabs.RemoveAt(from);
        tabs.Insert(to, tab);
        tabList.Children.Remove(tab.Card);
        tabList.Children.Insert(to, tab.Card);
        UpdateTabSession();
    }

    // The page title is edited in place, inside its own tab.
    private void BeginRename()
    {
        if (activeTab == null) return;
        if (focusView) ToggleFocusView();
        EndRename();
        ((Grid)activeTab.Card.Child).Children.Add(titleBox);
        activeTab.Label.Opacity = 0;
        activeTab.Card.BringIntoView();
        titleBox.UpdateLayout();
        titleBox.Focus();
        titleBox.SelectAll();
    }

    private void EndRename()
    {
        var host = titleBox.Parent as Grid;
        if (host == null) return;
        host.Children.Remove(titleBox);
        foreach (var tab in tabs) tab.Label.Opacity = 1;
    }

    private void SetupTitleBox()
    {
        titleBox.FontSize = Ui.Small;
        titleBox.FontWeight = FontWeights.SemiBold;
        titleBox.Background = White;
        titleBox.BorderThickness = new Thickness(0);
        titleBox.Padding = new Thickness(4, 0, 2, 0);
        titleBox.MaxLength = 100;
        titleBox.TextChanged += delegate
        {
            if (loading || current == null) return;
            current.Title = titleBox.Text.Trim();
            TextBlock label;
            if (pageLabels.TryGetValue(current, out label)) label.Text = DisplayTitle(current);
            RefreshTabLabel(activeTab);
            ScheduleSave();
        };
        titleBox.LostKeyboardFocus += delegate
        {
            if (current != null && string.IsNullOrWhiteSpace(titleBox.Text)) titleBox.Text = "Untitled page";
        };
        titleBox.KeyDown += delegate(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter && e.Key != Key.Escape) return;
            canvas.Focus();
            e.Handled = true;
        };
    }

    private FrameworkElement BuildSidebar()
    {
        var grid = new Grid { Background = Side };
        foreach (var height in new[] { new GridLength(Ui.TitleRow), new GridLength(38), new GridLength(36), new GridLength(32), GridLength.Auto,
            new GridLength(32), new GridLength(1, GridUnitType.Star), GridLength.Auto, new GridLength(44) })
            grid.RowDefinitions.Add(new RowDefinition { Height = height });

        var heading = new DockPanel { Margin = new Thickness(13, 0, 8, 0) };
        var hide = TitleButton(SidebarIcon, "Hide sidebar (Ctrl+B)", ToggleSidebar);
        DockPanel.SetDock(hide, Dock.Right);
        heading.Children.Add(hide);
        var mark = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(Ui.RadiusSmall), Background = Accent,
            Child = IconGlyph(BrandIcon, OnAccent, 14), VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(mark, Dock.Left);
        heading.Children.Add(mark);
        heading.Children.Add(Label("Noteleaf", 14, Ink, FontWeights.SemiBold, new Thickness(9, 0, 0, 0)));
        Place(grid, heading, 0);
        Place(grid, BuildSearch(), 1);

        libraryButton = MakeSidebarRow("Library", IconGlyph(LibraryIcon, Muted, 15), delegate { ToggleLibrary(); });
        libraryButton.Margin = new Thickness(9, 0, 9, 0);
        libraryButton.ToolTip = "All pages, favorites and recent pages (Ctrl+L)";
        Place(grid, libraryButton, 2);

        var addSection = SidebarAdd("New section", AddSection);
        Place(grid, SidebarCaption(Label("Sections", Ui.Small, Muted, FontWeights.SemiBold), addSection), 3);
        sectionList.Margin = new Thickness(9, 0, 9, 0);
        sectionGlider = new GliderHost(sectionList, Ui.RadiusControl, true);
        pageGlider = new GliderHost(pageList, Ui.RadiusControl, true);
        Place(grid, new ScrollViewer { Content = sectionGlider, MaxHeight = 178, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }, 4);

        var addPage = SidebarAdd("New page (Ctrl+N)", AddNote);
        Place(grid, SidebarCaption(pagesCaption, addPage, pageCount), 5);
        pageList.Margin = new Thickness(9, 0, 9, 8);
        Place(grid, new ScrollViewer { Content = pageGlider, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }, 6);

        var foot = new DockPanel { Margin = new Thickness(9, 0, 9, 0) };
        var settings = DockButton(GearIcon, "Settings (Ctrl+,)", delegate { ShowSettings("General"); });
        settings.Width = settings.Height = 32;
        DockPanel.SetDock(settings, Dock.Right);
        foot.Children.Add(settings);
        var deleted = MakeSidebarRow("Recently deleted", IconGlyph(TrashIcon, Muted, 14), null);
        deleted.Margin = new Thickness(0, 0, 4, 0);
        deleted.Click += delegate { ShowDeletedPages(deleted, PlacementMode.Top); };
        foot.Children.Add(deleted);
        Place(grid, new Border { BorderBrush = Line, BorderThickness = new Thickness(0, 1, 0, 0), Child = foot }, 8);
        spotifyRow = new Border { Background = Brushes.Transparent, BorderBrush = Line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(9, 7, 9, 6), Visibility = Visibility.Collapsed };
        // The player is not part of the page list, so its menu for pages and sections stays away.
        spotifyRow.MouseRightButtonUp += delegate(object sender, MouseButtonEventArgs e) { e.Handled = true; };
        Place(grid, spotifyRow, 7);

        // Rows handle their own right-click, so this is reached from the empty space, captions and other buttons.
        grid.MouseRightButtonUp += delegate(object sender, MouseButtonEventArgs e)
        {
            var source = e.OriginalSource as DependencyObject;
            if (e.Handled || source != null && (source == searchBox || searchBox.IsAncestorOf(source))) return;
            e.Handled = true;
            ShowSidebarOptions(addPage);
        };
        pageDrag = new ReorderDrag(pageList, false, MovePageTo) { Enabled = () => !Searching, Elsewhere = DragPageToSection, Glider = pageGlider };
        sectionDrag = new ReorderDrag(sectionList, false, MoveSection) { Glider = sectionGlider };
        return new Border { BorderThickness = new Thickness(0, 0, 1, 0), BorderBrush = Line, Child = grid };
    }

    private void ShowSidebarOptions(Button anchor)
    {
        var panel = PopoverPanel(null, 206);
        AddCreateActions(panel, activeSection);
        ShowPopover(anchor, panel, PlacementMode.MousePoint);
    }

    // The same two choices open every sidebar menu.
    private void AddCreateActions(StackPanel panel, Section section)
    {
        panel.Children.Add(PopoverAction("New page", PlusIcon, delegate { SelectSection(section); AddNote(); }, section == activeSection ? "Ctrl+N" : null));
        panel.Children.Add(PopoverAction("New section…", FolderIcon, AddSection));
    }

    private GliderHost sectionGlider, pageGlider;

    private static Button SidebarAdd(string help, Action action)
    {
        var button = DockButton(PlusIcon, help, action);
        button.Width = button.Height = 24;
        ((FrameworkElement)((StackPanel)button.Content).Children[0]).Width = 13;
        ((FrameworkElement)((StackPanel)button.Content).Children[0]).Height = 13;
        return button;
    }

    private static DockPanel SidebarCaption(TextBlock title, Button add, TextBlock count = null)
    {
        var row = new DockPanel { Margin = new Thickness(15, 6, 12, 0) };
        DockPanel.SetDock(add, Dock.Right);
        row.Children.Add(add);
        if (count != null)
        {
            count.Margin = new Thickness(0, 0, 6, 0);
            DockPanel.SetDock(count, Dock.Right);
            row.Children.Add(count);
        }
        row.Children.Add(title);
        return row;
    }

    private Button MakeSidebarRow(string title, FrameworkElement glyph, Action action, string count = null, double height = 32, double taller = 0)
    {
        var button = MakeButton(null, null, title, action);
        button.Height = height;
        button.Margin = new Thickness(0, 0, 0, 2);
        button.Padding = new Thickness(7, 0, 9, 0);
        button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        var content = new DockPanel();
        glyph.VerticalAlignment = VerticalAlignment.Center;
        glyph.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(glyph, Dock.Left);
        content.Children.Add(glyph);
        if (count != null)
        {
            var tally = Label(count, Ui.Caption, Muted);
            tally.Tag = "Section count";
            DockPanel.SetDock(tally, Dock.Right);
            content.Children.Add(tally);
        }
        var label = Label(title, Ui.Body, Ink, FontWeights.Normal);
        label.TextTrimming = TextTrimming.CharacterEllipsis;
        content.Children.Add(label);
        button.Content = content;
        SwellRow(button, glyph, label, height, taller);
        return button;
    }

    private const double RowGrowth = 4;

    private void RebuildSections()
    {
        var sizes = Swell.Remember(sectionList);
        sectionList.Children.Clear();
        foreach (var section in book.Sections)
        {
            var entry = section;
            if (string.IsNullOrEmpty(entry.Color)) entry.Color = SectionPalette[book.Sections.IndexOf(entry) % SectionPalette.Length].Name;
            var button = MakeSidebarRow(entry.Title, new NotebookCover(this, entry) { Width = 17, Height = 21 }, delegate { OpenSection(entry); }, entry.Pages.Count.ToString(), 32, RowGrowth);
            button.Tag = entry;
            ((DockPanel)button.Content).Children.Insert(1, SectionChatButton(entry));
            if (entry == activeSection) sectionGlider.Mark(button);
            System.Windows.Automation.AutomationProperties.SetItemStatus(button, entry == activeSection ? "Selected section" : "Section");
            button.PreviewMouseRightButtonUp += delegate(object sender, MouseButtonEventArgs e) { e.Handled = true; ShowSectionOptions(button, entry); };
            button.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key != Key.Apps && !(e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift)) return;
                e.Handled = true;
                ShowSectionOptions(button, entry);
            };
            sectionList.Children.Add(button);
        }
        Swell.Recall(sectionList, sizes);
        foreach (Button row in sectionList.Children) Swell.Choose(row, row.Tag == activeSection);
        if (LibraryOpen) RefreshLibrary();
    }

    private void ShowSectionOptions(Button anchor, Section section)
    {
        var panel = PopoverPanel(section.Title, 232);
        var colors = new UniformGrid { Columns = 4, Margin = new Thickness(4, 0, 4, 6) };
        foreach (var choice in SectionPalette)
        {
            string name = choice.Name;
            colors.Children.Add(Swatch(name + " cover", effectiveDark ? choice.Dark : choice.Light, section.Color == name, delegate
            {
                ClosePopover();
                section.Color = name;
                RebuildSections();
                ScheduleSave();
            }));
        }
        panel.Children.Add(colors);
        panel.Children.Add(MenuLine());
        AddCreateActions(panel, section);
        panel.Children.Add(MenuLine());
        panel.Children.Add(PopoverAction("Rename section…", PencilIcon, delegate
        {
            string title = EnterName("Rename section", "Section name", section.Title);
            if (title == null) return;
            section.Title = title;
            foreach (var tab in tabs.Where(item => section.Pages.Contains(item.Page))) RefreshTabLabel(tab);
            RebuildSections();
            ScheduleSave();
        }));
        panel.Children.Add(PopoverAction("Chat links…", ChatIcon, delegate { ShowSectionChats(anchor, section); }));
        panel.Children.Add(PopoverAction("Show in library", LibraryIcon, delegate { ShowLibrary("All", section); }));
        if (book.Sections.Count > 1)
        {
            panel.Children.Add(MenuLine());
            var delete = PopoverAction("Delete section…", TrashIcon, delegate { ConfirmDeleteSection(section); });
            delete.Foreground = Danger;
            panel.Children.Add(delete);
        }
        ShowPopover(anchor, panel);
    }

    private static Border MenuLine() { return new Border { Height = 1, Background = Line, Margin = new Thickness(8, 4, 8, 4) }; }

    private void MoveSection(int from, int to)
    {
        var section = book.Sections[from];
        book.Sections.RemoveAt(from);
        book.Sections.Insert(to, section);
        book.ActiveSection = book.Sections.IndexOf(activeSection);
        RebuildSections();
        ScheduleSave();
    }

    private void MovePageTo(int from, int to)
    {
        var pages = activeSection.Pages;
        if (from < 0 || to < 0 || from >= pages.Count || to >= pages.Count) return;
        var page = pages[from];
        pages.RemoveAt(from);
        pages.Insert(to, page);
        if (current != null) activeSection.ActivePage = Math.Max(0, pages.IndexOf(current));
        RebuildPageList();
        ScheduleSave();
    }

    // Called while a page is dragged. Sections light up under the pointer and take the page when it is dropped.
    private bool DragPageToSection(object tag, Point at, bool drop)
    {
        Button target = null;
        foreach (Button row in sectionList.Children)
        {
            bool over = tag is Note && row.Tag != activeSection && row.IsVisible && new Rect(row.RenderSize).Contains(pageList.TranslatePoint(at, row));
            if (over) target = row;
            row.Background = over && !drop ? PressFill : Brushes.Transparent;
        }
        if (target == null) return false;
        if (drop)
        {
            var page = (Note)tag;
            var destination = (Section)target.Tag;
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate { MovePage(page, destination); }));
        }
        return true;
    }

    private void RebuildPageList()
    {
        var sizes = Swell.Remember(pageList);
        pageList.Children.Clear();
        pageLabels.Clear();
        pageThumbs.Clear();
        pagesCaption.Text = Searching ? "Results" : "Pages";
        pageCount.Text = activeSection.Pages.Count.ToString();
        if (Searching) ShowSearchResults();
        else foreach (var page in activeSection.Pages) AddPageRow(page, null);
        foreach (Button row in sectionList.Children)
        {
            var tally = ((DockPanel)row.Content).Children.OfType<TextBlock>().FirstOrDefault(label => Equals(label.Tag, "Section count"));
            if (tally != null) tally.Text = ((Section)row.Tag).Pages.Count.ToString();
        }
        Swell.Recall(pageList, sizes);
        MarkActivePage();
        if (LibraryOpen) RefreshLibrary();
    }

    private void AddPageRow(Note page, string owner)
    {
        var thumb = new PageThumb { Width = 26, Height = 36 };
        thumb.Show(page.Content);
        var button = MakeSidebarRow(DisplayTitle(page), thumb, delegate { OpenNote(page); }, owner, 45, 8);
        button.Tag = page;
        var row = (DockPanel)button.Content;
        if (page.Favorite)
        {
            var star = IconGlyph(StarIcon, AccentBorder, 11);
            star.Fill = AccentBorder;
            star.Margin = new Thickness(6, 0, 0, 0);
            DockPanel.SetDock(star, Dock.Right);
            row.Children.Insert(1, star);
        }
        button.PreviewMouseRightButtonUp += delegate(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            ShowPageOptions(button, page);
        };
        button.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Delete && owner == null)
            {
                e.Handled = true;
                DeletePage(page);
                return;
            }
            if (e.Key != Key.Apps && !(e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift)) return;
            e.Handled = true;
            ShowPageOptions(button, page);
        };
        var labels = row.Children.OfType<TextBlock>().ToArray();
        if (owner != null)
        {
            labels[0].MaxWidth = 74;
            labels[0].TextTrimming = TextTrimming.CharacterEllipsis;
            labels[0].Margin = new Thickness(7, 0, 0, 0);
        }
        pageLabels.Add(page, labels.Last());
        pageThumbs.Add(page, thumb);
        pageList.Children.Add(button);
    }

    private void MarkActivePage()
    {
        pageGlider.Mark(pageList.Children.OfType<Button>().FirstOrDefault(item => item.Tag == current && current != null));
        foreach (var button in pageList.Children.OfType<Button>())
        {
            bool active = button.Tag == current;
            Swell.Choose(button, active);
            TextBlock label;
            if (pageLabels.TryGetValue((Note)button.Tag, out label)) label.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
        }
        documentPosition.Text = current == null ? "" :
            "Page " + (activeSection.Pages.IndexOf(current) + 1) + " of " + activeSection.Pages.Count;
    }

    private void MarkActiveTab()
    {
        foreach (var tab in tabs)
        {
            bool selected = tab == activeTab;
            Swell.Choose(tab.Card, selected);
            tab.Card.Background = selected ? White : Brushes.Transparent;
            tab.Card.BorderBrush = selected ? (Brush)Line : Brushes.Transparent;
            tab.Label.Foreground = selected ? Ink : Muted;
            System.Windows.Automation.AutomationProperties.SetItemStatus(tab.Select, selected ? "Active tab" : "Open tab");
        }
        if (activeTab != null && IsLoaded)
        {
            tabScroll.UpdateLayout();
            activeTab.Card.BringIntoView();
        }
    }

    private FrameworkElement BuildFooter()
    {
        var dock = new DockPanel { Margin = new Thickness(14, 0, 8, 0) };
        var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(tools, Dock.Right);
        dock.Children.Add(tools);
        hint.Margin = new Thickness(5, 0, 13, 0);
        hint.MaxWidth = 170;
        hint.TextTrimming = TextTrimming.CharacterEllipsis;
        tools.Children.Add(hint);
        spotifyFooter = FooterButton(NoteIcon, "Spotify", null);
        spotifyFooter.Visibility = Visibility.Collapsed;
        spotifyFooter.Click += delegate { ShowSpotifyPopover(); };
        tools.Children.Add(spotifyFooter);

        paperButton = FooterButton(null, "Paper", null);
        var paperContent = new StackPanel { Orientation = Orientation.Horizontal };
        paperContent.Children.Add(paperLabel);
        var chevron = IconGlyph(ChevronIcon, Muted, 9);
        chevron.Margin = new Thickness(6, 1, 0, 0);
        paperContent.Children.Add(chevron);
        paperButton.Content = paperContent;
        paperButton.Width = double.NaN;
        paperButton.Padding = new Thickness(8, 0, 8, 0);
        paperButton.Click += delegate { ShowPaperPopover(paperButton); };
        tools.Children.Add(paperButton);
        infiniteButton = FooterButton(InfiniteIcon, "Toggle vertical infinite pages", ToggleInfinite);
        tools.Children.Add(infiniteButton);
        addPaperButton = FooterButton(SheetAddIcon, "Add a sheet below", AddPaperSheet);
        tools.Children.Add(addPaperButton);
        tools.Children.Add(new Border { Width = 1, Height = 14, Background = Line, Margin = new Thickness(7, 0, 7, 0) });
        tools.Children.Add(FooterButton(MinusIcon, "Zoom out (Ctrl+-)", delegate { StepZoom(-1, null); }));
        zoomButton = FooterButton(null, "Zoom and canvas navigation", null);
        zoomButton.Width = double.NaN;
        zoomButton.MinWidth = 50;
        zoomButton.Content = zoomLabel;
        zoomButton.Click += delegate { ShowZoomOptions(zoomButton); };
        tools.Children.Add(zoomButton);
        tools.Children.Add(FooterButton(PlusIcon, "Zoom in (Ctrl++)", delegate { StepZoom(1, null); }));

        DockPanel.SetDock(documentPosition, Dock.Left);
        dock.Children.Add(documentPosition);
        saveStatus.Margin = new Thickness(12, 0, 14, 0);
        DockPanel.SetDock(saveStatus, Dock.Left);
        dock.Children.Add(saveStatus);
        status.TextTrimming = TextTrimming.CharacterEllipsis;
        dock.Children.Add(status);
        return new Border { Background = Chrome, BorderBrush = Line, BorderThickness = new Thickness(0, 1, 0, 0), Child = dock };
    }

    private const string SheetAddIcon = "M12,21 L5,21 L5,3 L14,3 L19,8 L19,12 M14,3 L14,8 L19,8 M18,15 L18,21 M15,18 L21,18";

    private static Button FooterButton(string icon, string help, Action action)
    {
        var button = MakeButton(null, icon, help, action);
        button.Width = 28;
        button.Height = 24;
        button.Padding = new Thickness(0);
        button.Template = ButtonTemplate(radius: Ui.RadiusSmall);
        if (icon == null) return button;
        var glyph = (FrameworkElement)((StackPanel)button.Content).Children[0];
        glyph.Width = glyph.Height = 13;
        return button;
    }

    private void ShowWorkspace(bool hasPage)
    {
        Visibility editor = hasPage ? Visibility.Visible : Visibility.Collapsed;
        toolbar.Visibility = scroller.Visibility = footer.Visibility = editor;
        documentActions.IsEnabled = titleBox.IsEnabled = hasPage;
        if (!hasPage) titleBox.Text = "";
        emptyPage.Visibility = hasPage ? Visibility.Collapsed : Visibility.Visible;
        ApplyRows();
        UpdateToolbarHost();
        if (!hasPage) { CancelZoom(); StopPan(); }
        RefreshMinimap();
    }

    private void ApplyRows()
    {
        titleRow.Height = new GridLength(focusView ? 0 : Ui.TitleRow);
        // Without a title bar the toolbar is at the top, and Windows would take its clicks as window dragging.
        WindowChrome.GetWindowChrome(this).CaptionHeight = focusView ? 0 : Ui.TitleRow;
        footerRow.Height = new GridLength(current != null && !focusView ? Ui.FooterRow : 0);
    }

    private void ToggleFocusView()
    {
        FinishGesture();
        EndRename();
        ClosePopover();
        CloseLibrary();
        focusView = !focusView;
        ApplySidebarVisibility();
        focusButton.Background = focusView ? AccentLight : Brushes.Transparent;
        focusButton.Foreground = focusView ? AccentText : Muted;
        if (focusView) ShowClipboardNotice("Focus view", "Press the button again or F11 to bring everything back");
    }

    private void ToggleSidebar()
    {
        if (focusView) { ToggleFocusView(); return; }
        FinishGesture();
        book.SidebarHidden = !book.SidebarHidden;
        ApplySidebarVisibility();
        ScheduleSave();
    }

    // The layout changes once. The canvas, tabs and toolbar then travel from their old place, so the page is never re-laid out per frame.
    private void ApplySidebarVisibility()
    {
        bool show = SidebarShown, was = sidebar.Visibility == Visibility.Visible && sidebarColumn.Width.Value > 0;
        var parts = new FrameworkElement[] { scroller, tabScroll, toolbar };
        Func<FrameworkElement, Point> place = part => (part == scroller && current != null ? canvas : part).TranslatePoint(new Point(), this);
        bool moving = IsLoaded && MotionEnabled && !canvas.IsStylusCaptureWithin;
        var before = moving ? parts.Select(place).ToArray() : null;
        sidebarColumn.Width = new GridLength(show ? Ui.Sidebar : 0);
        sidebarToggle.Visibility = book.SidebarHidden ? Visibility.Visible : Visibility.Collapsed;
        PlaceSpotify();
        ApplyRows();
        if (show) sidebar.Visibility = Visibility.Visible;
        if (moving)
        {
            foreach (var part in parts) RestTransform(part);
            UpdateLayout();
            for (int i = 0; i < parts.Length; i++)
                if (parts[i].IsVisible) Travel(parts[i], before[i] - place(parts[i]), Ui.Layout, i == 0 ? delegate { RefreshSelection(); printGuides.InvalidateVisual(); } : (Action)null);
        }
        if (show != was)
        {
            var slide = MotionTransform<TranslateTransform>(sidebar);
            double from = show ? (was ? slide.X : -Ui.Sidebar) : slide.X;
            Animate(slide, TranslateTransform.XProperty, from, show ? 0 : -Ui.Sidebar, Ui.Layout, null, delegate
            {
                if (!SidebarShown) sidebar.Visibility = Visibility.Collapsed;
            });
        }
        else if (!show) sidebar.Visibility = Visibility.Collapsed;
        printGuides.InvalidateVisual();
    }
}
