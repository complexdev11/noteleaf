using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

// Ctrl+K: type part of a page, section, tag or command and press Enter. It opens without motion because it is used often.
internal sealed partial class Noteleaf
{
    private const int JumpResults = 40;

    private sealed class JumpEntry
    {
        internal string Title, Detail, Icon, Extra;
        // Lower comes first when two entries match equally well.
        internal double Rank;
        internal Action Run;
    }

    private readonly TextBox jumpBox = CreateTextInput();
    private readonly StackPanel jumpList = new StackPanel();
    private Grid jump;
    private ScrollViewer jumpScroll;
    private List<JumpEntry> jumpEntries, jumpFound;
    private int jumpIndex;

    private bool JumpOpen { get { return jump != null && jump.Visibility == Visibility.Visible; } }

    private void BuildQuickJump()
    {
        jump = new Grid { Visibility = Visibility.Collapsed, Background = ColorBrush("#26000000") };
        var body = new StackPanel();
        jumpBox.FontSize = Ui.Title;
        jumpBox.Height = 42;
        jumpBox.MaxLength = 80;
        jumpBox.Padding = new Thickness(36, 0, 8, 0);
        jumpBox.VerticalContentAlignment = VerticalAlignment.Center;
        jumpBox.Background = Brushes.Transparent;
        jumpBox.BorderBrush = Brushes.Transparent;
        System.Windows.Automation.AutomationProperties.SetName(jumpBox, "Quick jump");
        var icon = IconGlyph(SearchIcon, Muted, 15);
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        icon.Margin = new Thickness(13, 0, 0, 0);
        icon.IsHitTestVisible = false;
        var ghost = Label("Go to a page, section, tag or command", Ui.Title, Muted, FontWeights.Normal, new Thickness(39, 0, 0, 0));
        ghost.IsHitTestVisible = false;
        body.Children.Add(new Grid { Children = { jumpBox, icon, ghost } });
        body.Children.Add(new Border { Height = 1, Background = Line, Margin = new Thickness(-6, 4, -6, 6) });
        jumpScroll = new ScrollViewer { Content = jumpList, MaxHeight = 364, Focusable = false,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        body.Children.Add(jumpScroll);
        var card = new Border { Width = 520, Margin = new Thickness(20, 84, 20, 20), VerticalAlignment = VerticalAlignment.Top, Background = White, BorderBrush = Line,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(Ui.RadiusPanel), Padding = new Thickness(6), Effect = Elevation(2), Child = body };
        jump.Children.Add(card);
        jump.MouseDown += delegate(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource != jump) return;
            e.Handled = true;
            CloseQuickJump();
        };
        jumpBox.TextChanged += delegate
        {
            ghost.Visibility = jumpBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (JumpOpen) RefreshQuickJump();
        };
        Grid.SetColumnSpan(jump, 2);
        Panel.SetZIndex(jump, 20);
        ((Grid)workspace.Parent).Children.Add(jump);
    }

    private void ShowQuickJump()
    {
        // Never interrupt a stroke, a selection or a drag that is under way.
        if (canvas.IsStylusCaptureWithin || canvas.IsMouseCaptureWithin) return;
        FinishGesture();
        ClosePopover();
        CloseColorRing();
        EndRename();
        if (jump == null) BuildQuickJump();
        jumpEntries = JumpEntries();
        jumpBox.Clear();
        jump.Visibility = Visibility.Visible;
        RefreshQuickJump();
        jumpBox.Focus();
    }

    private void CloseQuickJump()
    {
        if (!JumpOpen) return;
        jump.Visibility = Visibility.Collapsed;
        jumpEntries = jumpFound = null;
        jumpList.Children.Clear();
        if (LibraryOpen) librarySearch.Focus();
        else if (current != null) canvas.Focus();
    }

    private bool HandleJumpKey(Key key, ModifierKeys modifiers)
    {
        if (key == Key.Escape || key == Key.K && modifiers == ModifierKeys.Control) CloseQuickJump();
        else if (key == Key.Down || key == Key.Tab && modifiers == ModifierKeys.None) MarkJump(jumpIndex + 1);
        else if (key == Key.Up || key == Key.Tab && modifiers == ModifierKeys.Shift) MarkJump(jumpIndex - 1);
        else if (key == Key.Enter) RunJump(jumpIndex);
        else return false;
        return true;
    }

    private void RunJump(int index)
    {
        if (jumpFound == null || index < 0 || index >= jumpFound.Count) return;
        var action = jumpFound[index].Run;
        CloseQuickJump();
        action();
    }

    private void MarkJump(int index)
    {
        if (jumpFound.Count == 0) return;
        jumpIndex = (index + jumpFound.Count) % jumpFound.Count;
        for (int i = 0; i < jumpList.Children.Count; i++)
        {
            var row = (Button)jumpList.Children[i];
            row.Background = i == jumpIndex ? AccentLight : Brushes.Transparent;
            System.Windows.Automation.AutomationProperties.SetItemStatus(row, i == jumpIndex ? "Selected" : "");
            if (i == jumpIndex) row.BringIntoView();
        }
    }

    private void RefreshQuickJump()
    {
        jumpFound = FindJumps(jumpEntries, jumpBox.Text);
        jumpList.Children.Clear();
        jumpScroll.ScrollToTop();
        for (int i = 0; i < jumpFound.Count; i++)
        {
            int index = i;
            var row = PopoverAction(jumpFound[i].Title, jumpFound[i].Icon, null, jumpFound[i].Detail);
            row.Height = 34;
            row.Focusable = false;
            row.Click += delegate { RunJump(index); };
            jumpList.Children.Add(row);
        }
        if (jumpFound.Count == 0) jumpList.Children.Add(Label("Nothing matches “" + jumpBox.Text.Trim() + "”.", Ui.Body, Muted, FontWeights.Normal, new Thickness(9, 6, 8, 10)));
        else MarkJump(0);
    }

    // Every typed word has to match. A title that starts with the word beats a word inside it, then any other mention.
    private static List<JumpEntry> FindJumps(List<JumpEntry> entries, string query)
    {
        var words = query.Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return entries.Where(entry => entry.Rank < 0).OrderBy(entry => entry.Rank).ToList();
        var found = new List<KeyValuePair<double, JumpEntry>>();
        foreach (var entry in entries)
        {
            double score = Math.Max(0, entry.Rank);
            foreach (string word in words)
            {
                double part = MatchWord(entry.Title, word);
                if (part < 0) part = Mentions(entry.Extra, word) || Mentions(entry.Detail, word) ? 6 : -1;
                if (part < 0) { score = -1; break; }
                score += part;
            }
            if (score >= 0) found.Add(new KeyValuePair<double, JumpEntry>(score, entry));
        }
        return found.OrderBy(item => item.Key).Take(JumpResults).Select(item => item.Value).ToList();
    }

    private static bool Mentions(string text, string word)
    {
        return text != null && text.IndexOf(word, StringComparison.CurrentCultureIgnoreCase) >= 0;
    }

    private static double MatchWord(string title, string word)
    {
        int at = title.IndexOf(word, StringComparison.CurrentCultureIgnoreCase);
        if (at < 0) return -1;
        if (at == 0) return title.Length == word.Length ? 0 : 1;
        for (; at > 0; at = at + 1 < title.Length ? title.IndexOf(word, at + 1, StringComparison.CurrentCultureIgnoreCase) : -1)
            if (!char.IsLetterOrDigit(title[at - 1])) return 2;
        return 4;
    }

    // A negative rank marks what is offered before anything is typed.
    private List<JumpEntry> JumpEntries()
    {
        var entries = new List<JumpEntry>();
        Action<string, string, string, string, double, Action> add = (title, detail, icon, extra, rank, run) =>
            entries.Add(new JumpEntry { Title = title, Detail = detail, Icon = icon, Extra = extra, Rank = rank, Run = run });
        var recent = book.Sections.SelectMany(section => section.Pages).Where(page => page != current && page.OpenedUtc.Year > 2000)
            .OrderByDescending(page => page.OpenedUtc).Take(6).ToList();
        foreach (var section in book.Sections)
            foreach (var item in section.Pages)
            {
                var page = item;
                int place = recent.IndexOf(page);
                add(DisplayTitle(page), section.Title, PageIcon, TagText(page) + " " + string.Join(" ", page.Content.TextObjects.Select(text => text.Text)),
                    place < 0 ? 0 : place - 100, delegate { OpenNote(page); });
            }
        foreach (var item in book.Sections)
        {
            var section = item;
            add(section.Title, "Section", FolderIcon, null, .2, delegate { CloseLibrary(); OpenSection(section); });
        }
        foreach (string item in AllTags())
        {
            string tag = item;
            add("#" + tag, "Tag", TagIcon, null, .3, delegate { ShowLibrary("All", null); FilterLibraryByTag(tag); });
        }

        Action<string, string, string, string, Action> command = (title, keys, icon, extra, run) => add(title, keys, icon, extra, .5, run);
        add("New page", "Ctrl+T", PlusIcon, null, -20, AddNote);
        command("New section", null, FolderIcon, null, AddSection);
        add("Library", "Ctrl+L", LibraryIcon, "all pages", -19, delegate { ShowLibrary("All", null); });
        command("Favorites", null, StarIcon, "library", delegate { ShowLibrary("Favorites", null); });
        command("Recent pages", null, ClockIcon, "library", delegate { ShowLibrary("Recent", null); });
        command("Show or hide the sidebar", "Ctrl+B", SidebarIcon, null, ToggleSidebar);
        command(book.SpotifyControls ? "Turn off Spotify controls" : "Turn on Spotify controls", null, NoteIcon, "music player", delegate { SetSpotifyControls(!book.SpotifyControls); });
        if (book.SpotifyControls)
        {
            command("Spotify: search and queue", null, NoteIcon, "music song add", ShowSpotifyQueue);
            command("Spotify: play or pause", null, NoteIcon, "music", delegate { RunSpotify("toggle"); });
            command("Spotify: next track", null, NoteIcon, "music skip song", delegate { RunSpotify("next"); });
            command("Spotify: previous track", null, NoteIcon, "music back song", delegate { RunSpotify("previous"); });
        }
        command("Save now", null, DiskIcon, null, delegate { if (Save()) SetStatus("Notebook saved on this PC."); });
        command("Import a notebook copy", null, FolderIcon, "open file", ImportNotebookCopy);
        command("Dark appearance", null, DropletIcon, "theme night mode", delegate { UseAppearance("Dark"); });
        command("Light appearance", null, DropletIcon, "theme day mode", delegate { UseAppearance("Light"); });
        foreach (string name in new[] { "General", "Appearance", "Handwriting", "Tablet and pen", "Color ring", "Gestures", "Canvas and paper", "Shortcuts",
            "Screenshots and export", "Spotify", "Storage and backups", "Accessibility", "Advanced" })
        {
            string category = name;
            command(category + " settings", category == "Shortcuts" ? "F1" : null, GearIcon, category == "Tablet and pen" ? "options side button" : "options preferences", delegate { ShowSettings(category); });
        }
        if (current == null) return entries;

        // Tools and page commands act on the open page, so they leave the library first.
        Action<string, string, string, string, Action> onPage = (title, keys, icon, extra, run) => command(title, keys, icon, extra, delegate { CloseLibrary(); run(); });
        foreach (var item in book.Tools.Pens)
        {
            var pen = item;
            int number = book.Tools.Pens.IndexOf(pen) + 1;
            onPage(pen.Name, number < 10 ? "Pen, " + number : "Pen", PenIcon, "use pen", delegate { ChangePen(book.Tools.Pens.IndexOf(pen)); });
        }
        onPage("Eraser", "E", EraserIcon, null, delegate { SetTool("Eraser"); });
        onPage("Select", "L", LassoIcon, "lasso box", delegate { SetTool("Lasso"); });
        onPage("Hand", "G", HandIcon, "pan move", delegate { SetTool("Hand"); });
        onPage("Color ring", "C", DropletIcon, "pens colors", ShowColorRingFromKeys);
        onPage("Undo", "Ctrl+Z", UndoIcon, null, delegate { Travel(undo, redo); });
        onPage("Redo", "Ctrl+Y", RedoIcon, null, delegate { Travel(redo, undo); });
        onPage("Rename page", "F2", PencilIcon, "title", BeginRename);
        onPage("Duplicate page", null, PageIcon, "copy", delegate { DuplicatePage(current); });
        onPage(current.Favorite ? "Remove from favorites" : "Add to favorites", null, StarIcon, null, delegate
        {
            current.Favorite = !current.Favorite;
            RebuildPageList();
            ScheduleSave();
        });
        onPage("Tags for this page", null, TagIcon, "label", ShowCurrentPageTags);
        onPage("Page setup", null, PageIcon, "paper grid size lines", delegate { ShowPaperPicker(); });
        onPage("Insert image", null, ImageIcon, "picture photo", OpenImage);
        onPage("Copy visible canvas", book.Capture.VisibleShortcut, CameraIcon, "screenshot", delegate { CopyCanvas(false); });
        onPage("Copy entire page", book.Capture.PageShortcut, CameraIcon, "screenshot", delegate { CopyCanvas(true); });
        onPage("Snip the screen", "Ctrl+Alt+S", CameraIcon, "screenshot", SnipScreen);
        onPage("Check solution", null, ChatIcon, "chatgpt claude ask", delegate { ShowAsk(false); });
        onPage("Save as PDF", "Ctrl+S", ExportIcon, "export page section", ShowSavePdf);
        onPage("Export or print", null, ExportIcon, "pdf png save", ShowExport);
        onPage("Focus view", "F11", FocusIcon, "full screen", ToggleFocusView);
        onPage("Actual size", "Ctrl+0", SearchIcon, "zoom 100%", delegate { ZoomTo(1, null, true); });
        return entries;
    }

    private void ShowCurrentPageTags()
    {
        // The sidebar row can be hidden or scrolled away, so the panel hangs from the page's tab.
        if (focusView) ToggleFocusView();
        if (activeTab != null) ShowPageTags((Button)activeTab.Select, current);
    }
}
