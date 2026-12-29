using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

// Tags group pages across sections. A page's list is always replaced, never changed in place, because a save may be reading it.
internal sealed partial class Noteleaf
{
    private const string TagIcon = "M4,4 L11.5,4 L20.5,13 L13,20.5 L4,11.5 Z M8,8 L8.1,8";
    private const int TagLength = 30;

    private Button libraryTags;
    private string libraryTag;

    private static IEnumerable<string> TagsOf(Note page) { return page.Tags ?? Enumerable.Empty<string>(); }

    private static bool HasTag(Note page, string tag) { return TagsOf(page).Contains(tag, StringComparer.CurrentCultureIgnoreCase); }

    private static string TagText(Note page) { return string.Join(" ", TagsOf(page).Select(tag => "#" + tag)); }

    // Returns null when nothing is left to use as a tag.
    private static string CleanTag(string text)
    {
        var words = (text ?? "").Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
        string tag = string.Join(" ", words).TrimStart('#', ' ');
        if (tag.Length > TagLength) tag = tag.Substring(0, TagLength).TrimEnd();
        return tag.Length == 0 ? null : tag;
    }

    private string[] AllTags()
    {
        return book.Sections.SelectMany(section => section.Pages).SelectMany(TagsOf)
            .Distinct(StringComparer.CurrentCultureIgnoreCase).OrderBy(tag => tag, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }

    private void SetTag(Note page, string tag, bool on)
    {
        tag = CleanTag(tag);
        if (tag == null || HasTag(page, tag) == on) return;
        // A tag keeps the spelling it already has elsewhere.
        string known = AllTags().FirstOrDefault(item => string.Equals(item, tag, StringComparison.CurrentCultureIgnoreCase)) ?? tag;
        page.Tags = on ? TagsOf(page).Concat(new[] { known }).ToList()
            : TagsOf(page).Where(item => !string.Equals(item, tag, StringComparison.CurrentCultureIgnoreCase)).ToList();
        ScheduleSave();
    }

    private void ShowPageTags(Button anchor, Note page)
    {
        var panel = PopoverPanel("Tags for " + DisplayTitle(page), 236);
        var input = CreateTextInput();
        input.MaxLength = TagLength;
        input.Height = Ui.ControlHeight;
        input.Padding = new Thickness(8, 0, 8, 0);
        input.VerticalContentAlignment = VerticalAlignment.Center;
        input.FontSize = Ui.Body;
        input.Background = Well;
        input.BorderBrush = System.Windows.Media.Brushes.Transparent;
        System.Windows.Automation.AutomationProperties.SetName(input, "New tag");
        var ghost = Label("Type a tag, then Enter", Ui.Body, Muted, FontWeights.Normal, new Thickness(11, 0, 0, 0));
        ghost.IsHitTestVisible = false;
        panel.Children.Add(new Grid { Margin = new Thickness(4, 0, 4, 6), Children = { input, ghost } });
        var list = new StackPanel();
        panel.Children.Add(new ScrollViewer { Content = list, MaxHeight = 216, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false });
        // Tags removed here stay in the list until the panel closes, so a slip can be put back.
        var shown = AllTags().ToList();
        Action refresh = null;
        refresh = delegate
        {
            list.Children.Clear();
            string typed = CleanTag(input.Text);
            foreach (string name in shown.OrderBy(tag => tag, StringComparer.CurrentCultureIgnoreCase))
            {
                string tag = name;
                if (typed != null && tag.IndexOf(typed, StringComparison.CurrentCultureIgnoreCase) < 0) continue;
                var row = PopoverChoice(tag, HasTag(page, tag), null);
                row.Click += delegate { SetTag(page, tag, !HasTag(page, tag)); refresh(); input.Focus(); };
                list.Children.Add(row);
            }
            if (list.Children.Count > 0) return;
            var empty = Label(typed == null ? "Tags group pages from any section, such as exam or homework." : "Press Enter to add “" + typed + "”.",
                Ui.Small, Muted, FontWeights.Normal, new Thickness(8, 2, 8, 6));
            empty.TextWrapping = TextWrapping.Wrap;
            list.Children.Add(empty);
        };
        input.TextChanged += delegate { ghost.Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; refresh(); };
        input.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            string tag = CleanTag(input.Text);
            if (tag == null) { ClosePopover(); return; }
            SetTag(page, tag, true);
            if (!shown.Contains(tag, StringComparer.CurrentCultureIgnoreCase)) shown.Add(tag);
            input.Clear();
            refresh();
        };
        refresh();
        string before = TagText(page);
        ShowPopover(anchor, panel);
        if (popover == null) return;
        // Rebuilding the lists earlier would remove the row this panel hangs from.
        popover.Closed += delegate { if (TagText(page) != before) RebuildPageList(); };
        input.Focus();
    }

    private void BuildLibraryTags(DockPanel bar)
    {
        libraryTags = MakeButton(null, null, "Filter by tag", null);
        libraryTags.Height = Ui.ControlHeight;
        libraryTags.FontSize = Ui.Small;
        libraryTags.Click += delegate { ShowLibraryTags(); };
        DockPanel.SetDock(libraryTags, Dock.Right);
        bar.Children.Add(libraryTags);
    }

    // The button only appears once a page has a tag.
    private void RefreshLibraryTags()
    {
        var tags = AllTags();
        if (libraryTag != null && !tags.Contains(libraryTag, StringComparer.CurrentCultureIgnoreCase)) libraryTag = null;
        libraryTags.Visibility = tags.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        libraryTags.Background = libraryTag == null ? System.Windows.Media.Brushes.Transparent : AccentLight;
        var content = (StackPanel)libraryTags.Content;
        content.Children.Clear();
        content.Children.Add(new TextBlock { Text = libraryTag == null ? "All tags" : "#" + libraryTag, MaxWidth = 130,
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
        var arrow = IconGlyph(ChevronIcon, Muted, 9);
        arrow.Margin = new Thickness(6, 1, 0, 0);
        content.Children.Add(arrow);
    }

    private void ShowLibraryTags()
    {
        var panel = PopoverPanel("Show pages tagged", 200);
        var list = new StackPanel();
        list.Children.Add(PopoverChoice("All tags", libraryTag == null, delegate { FilterLibraryByTag(null); }));
        foreach (string name in AllTags())
        {
            string tag = name;
            list.Children.Add(PopoverChoice(tag, string.Equals(tag, libraryTag, StringComparison.CurrentCultureIgnoreCase), delegate { FilterLibraryByTag(tag); }));
        }
        panel.Children.Add(new ScrollViewer { Content = list, MaxHeight = 280, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false });
        ShowPopover(libraryTags, panel);
    }

    private void FilterLibraryByTag(string tag)
    {
        libraryTag = tag;
        RefreshLibrary();
        Reveal(libraryPages, 6, Ui.Page);
    }
}
