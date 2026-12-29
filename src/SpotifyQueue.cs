using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

// What plays next in Spotify, and a search. A press on a song plays it, the plus adds it to the queue.
internal sealed partial class Noteleaf
{
    private const string QueueIcon = "M4,6 L20,6 M4,11 L13,11 M4,16 L11,16 M17,11 L17,20 M12.5,15.5 L21.5,15.5";
    private QueuePanel spotifyQueue;

    // Where the panel gets its songs. Tests put their own here.
    private sealed class SongSource
    {
        internal Action<Action<SpotifySongs>> Queue;
        internal Action<string, Action<SpotifySongs>> Search;
        internal Action<string, Action<string>> Add;
        // The number is the row in the queue, or -1 for a song that was searched for.
        internal Action<string, int, Action<string>> Play;
        internal Action<string, Action<BitmapSource>> Cover;
    }

    private sealed class QueuePanel : StackPanel
    {
        private readonly SongSource source;
        private readonly TextBox box = CreateTextInput();
        private readonly TextBlock caption;
        private readonly StackPanel rows = new StackPanel();
        private readonly ScrollViewer scroll;
        private readonly DispatcherTimer typing = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        private readonly DispatcherTimer refresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        private Button first;
        private string shown;
        private int asked;
        private bool starting;

        private bool Searching { get { return box.Text.Trim().Length > 1; } }

        internal QueuePanel(SongSource songs)
        {
            source = songs;
            Width = 330;
            Focusable = true;
            FocusVisualStyle = null;
            box.Height = 36;
            box.MaxLength = 120;
            box.Padding = new Thickness(32, 0, 8, 0);
            box.VerticalContentAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(box, "Search Spotify");
            var glass = IconGlyph(SearchIcon, Muted, 14);
            glass.HorizontalAlignment = HorizontalAlignment.Left;
            glass.Margin = new Thickness(11, 0, 0, 0);
            glass.IsHitTestVisible = false;
            var ghost = Label("Search Spotify for a song", Ui.Body, Muted, FontWeights.Normal, new Thickness(35, 0, 0, 0));
            ghost.IsHitTestVisible = false;
            Children.Add(new Grid { Margin = new Thickness(2), Children = { box, glass, ghost } });
            caption = Label("Next in queue", Ui.Small, Muted, FontWeights.SemiBold, new Thickness(8, 8, 8, 5));
            caption.TextTrimming = TextTrimming.CharacterEllipsis;
            Children.Add(caption);
            // A fixed height, so the panel does not jump while results come in.
            scroll = new ScrollViewer { Content = rows, Height = 322, Focusable = false, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            Children.Add(scroll);
            box.TextChanged += delegate
            {
                ghost.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                // Enter must not add a song that belongs to other words.
                first = null;
                asked++;
                typing.Stop();
                if (Searching) typing.Start(); else ShowQueue();
            };
            box.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Enter && first != null && first.IsEnabled) first.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                else if (e.Key == Key.Down && first != null) first.Focus();
                else if (e.Key != Key.Enter) return;
                e.Handled = true;
            };
            typing.Tick += delegate { typing.Stop(); Find(); };
            refresh.Tick += delegate { if (!Searching) ShowQueue(); };
            IsVisibleChanged += delegate { if (IsVisible) refresh.Start(); else { refresh.Stop(); typing.Stop(); } };
            ShowQueue();
        }

        internal void Type() { box.Focus(); }
        internal void TrackChanged() { if (!Searching) ShowQueue(); }

        // Answers arrive later and from another thread. Only the newest one counts.
        private void Later(int ticket, Action action) { Dispatcher.BeginInvoke(new Action(delegate { if (ticket == asked) action(); })); }

        private void ShowQueue()
        {
            int ticket = ++asked;
            if (rows.Children.Count == 0) Say("Next in queue", "Loading…");
            source.Queue(answer => Later(ticket, delegate { Fill("Next in queue", answer, false, "Nothing is waiting. Search for a song to add it."); }));
        }

        private void Find()
        {
            int ticket = ++asked;
            string words = box.Text.Trim();
            source.Search(words, answer => Later(ticket, delegate { Fill("Click to play, + or Enter to add to queue", answer, true, "No songs found."); }));
        }

        private void Say(string title, string text)
        {
            caption.Text = title;
            rows.Children.Clear();
            var note = Label(text, Ui.Body, Muted, FontWeights.Normal, new Thickness(8, 6, 8, 0));
            note.TextWrapping = TextWrapping.Wrap;
            rows.Children.Add(note);
            shown = null;
        }

        private void Fill(string title, SpotifySongs answer, bool results, string empty)
        {
            if (answer.Problem != null) { Say(results ? "Search" : "Next in queue", answer.Problem); return; }
            if (answer.Songs.Count == 0) { Say(results ? "Search" : title, empty); return; }
            // The same queue again keeps its place in the list.
            string now = (results ? "s" : "q") + string.Join("\n", answer.Songs.ConvertAll(song => song.Uri));
            if (!starting) caption.Text = title;
            if (!results && now == shown) return;
            bool stay = !results && shown != null && shown[0] == 'q';
            rows.Children.Clear();
            first = null;
            for (int i = 0; i < answer.Songs.Count; i++)
            {
                var song = answer.Songs[i];
                var line = new DockPanel();
                if (results)
                {
                    var add = AddButton(song);
                    if (i == 0) first = add;
                    DockPanel.SetDock(add, Dock.Right);
                    line.Children.Add(add);
                }
                line.Children.Add(PlayButton(song, results ? -1 : i));
                rows.Children.Add(line);
            }
            shown = now;
            if (!stay) scroll.ScrollToTop();
        }

        private DockPanel Face(SpotifySong song)
        {
            var line = new DockPanel { VerticalAlignment = VerticalAlignment.Center };
            var cover = new Border { Width = 36, Height = 36, CornerRadius = new CornerRadius(4), Background = AccentLight, Child = IconGlyph(NoteIcon, AccentText, 15) };
            DockPanel.SetDock(cover, Dock.Left);
            line.Children.Add(cover);
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
            var title = Label(song.Title, Ui.Body, Ink);
            var artist = Label(song.Artist, Ui.Small, Muted);
            title.TextTrimming = artist.TextTrimming = TextTrimming.CharacterEllipsis;
            words.Children.Add(title);
            words.Children.Add(artist);
            line.Children.Add(words);
            source.Cover(song.Cover, image => Dispatcher.BeginInvoke(new Action(delegate
            {
                cover.Background = new ImageBrush(image) { Stretch = Stretch.Uniform };
                cover.Child = null;
            })));
            return line;
        }

        private Button PlayButton(SpotifySong song, int place)
        {
            var row = MakeButton(null, null, "Play " + song.Title + ", " + song.Artist, null);
            row.Height = 46;
            row.Padding = new Thickness(8, 0, 8, 0);
            row.Template = ButtonTemplate(radius: Ui.RadiusSmall);
            row.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            row.FontWeight = FontWeights.Normal;
            var face = Face(song);
            row.Content = face;
            SwellRow(row, (FrameworkElement)face.Children[0], (FrameworkElement)face.Children[face.Children.Count - 1], 46, 0);
            row.ToolTip = song.Title + "\n" + song.Artist + "\nClick to play it now";
            row.Click += delegate
            {
                // Two presses in a row must not skip twice.
                if (starting) return;
                starting = true;
                caption.Text = "Starting " + song.Title + "…";
                source.Play(song.Uri, place, problem => Dispatcher.BeginInvoke(new Action(delegate
                {
                    starting = false;
                    caption.Text = problem ?? "Playing " + song.Title;
                    if (problem == null && !Searching) ShowQueue();
                })));
            };
            return row;
        }

        private Button AddButton(SpotifySong song)
        {
            var button = FooterButton(PlusIcon, "Add to queue", null);
            button.Width = 38;
            button.Height = 38;
            AutomationProperties.SetName(button, "Add " + song.Title + ", " + song.Artist);
            var mark = (System.Windows.Shapes.Path)((StackPanel)button.Content).Children[0];
            bool busy = false;
            button.Click += delegate
            {
                // One press adds it once.
                if (busy) return;
                busy = true;
                caption.Text = "Adding " + song.Title + "…";
                source.Add(song.Uri, problem => Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (problem != null) busy = false;
                    else { mark.Data = Geometry.Parse(CheckIcon); button.Foreground = AccentText; button.ToolTip = "Added to queue"; }
                    if (Searching) caption.Text = problem ?? "Added " + song.Title;
                    AutomationProperties.SetItemStatus(button, problem ?? "Added");
                })));
            };
            return button;
        }
    }

    private void ShowSpotifyQueue()
    {
        if (!book.SpotifyControls) return;
        var account = spotifyAccount;
        ButtonBase anchor = spotifyCard != null && spotifyCard.IsVisible ? spotifyCard.QueueButton : spotifyFooter;
        if (account == null || !account.SignedIn)
        {
            var hint = PopoverPanel("Queue and search", 270);
            var text = Label("Connect Spotify once to see the queue and add songs.", Ui.Body, Muted, FontWeights.Normal, new Thickness(8, 0, 8, 8));
            text.TextWrapping = TextWrapping.Wrap;
            hint.Children.Add(text);
            hint.Children.Add(PopoverAction("Connect Spotify…", GearIcon, delegate { ShowSettings("Spotify"); }));
            OpenQueue(anchor, hint);
            return;
        }
        account.ForgetCovers();
        ShowSpotifyQueue(anchor, new SongSource { Queue = account.Queue, Search = account.Search, Add = account.Add, Cover = account.Cover,
            Play = delegate(string song, int place, Action<string> done) { account.Play(song, place, !spotifyState.Playing, done); } });
    }

    private void ShowSpotifyQueue(ButtonBase anchor, SongSource source)
    {
        var panel = new QueuePanel(source);
        spotifyQueue = panel;
        panel.IsVisibleChanged += delegate { WatchSpotify(); };
        OpenQueue(anchor, panel);
        if (popover != null) panel.Type();
    }

    private void OpenQueue(ButtonBase anchor, StackPanel content)
    {
        ShowPopover(anchor, content, PlacementMode.Top);
        if (popover == null || anchor.IsVisible) return;
        // Without the sidebar and the bar at the bottom there is no button to sit beside.
        popover.PlacementTarget = workspace;
        popover.Placement = PlacementMode.Center;
    }
}
