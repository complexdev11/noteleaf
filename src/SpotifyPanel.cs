using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

// The small Spotify player at the bottom of the sidebar. Off until it is turned on in Settings, General.
internal sealed partial class Noteleaf
{
    private const string NoteIcon = "M9,18 L9,6 L19,4 L19,16 M9,18 A2.6,2.2 0 1 1 3.8,18 A2.6,2.2 0 1 1 9,18 M19,16 A2.6,2.2 0 1 1 13.8,16 A2.6,2.2 0 1 1 19,16";
    private const string PlayIcon = "M8,5 L19,12 L8,19 Z";
    private const string PauseIcon = "M8.5,5.5 L8.5,18.5 M15.5,5.5 L15.5,18.5";
    private const string NextIcon = "M5,6 L15,12 L5,18 Z M18.5,6 L18.5,18";
    private const string PreviousIcon = "M19,6 L9,12 L19,18 Z M5.5,6 L5.5,18";
    private const string ShuffleIcon = "M4,7 L7,7 L17,17 L20,17 M17.5,14.5 L20,17 L17.5,19.5 M4,17 L7,17 L10,14 M14,10 L17,7 L20,7 M17.5,4.5 L20,7 L17.5,9.5";
    private const string RepeatIcon = "M4,11 L4,9 Q4,6 7,6 L19,6 M16.5,3.5 L19,6 L16.5,8.5 M20,13 L20,15 Q20,18 17,18 L5,18 M7.5,15.5 L5,18 L7.5,20.5";
    private const string SoundIcon = "M4,9.5 L7.5,9.5 L12,5.5 L12,18.5 L7.5,14.5 L4,14.5 Z M15.5,9 Q17.5,12 15.5,15 M18,6.5 Q21.5,12 18,17.5";
    private const string MutedIcon = "M4,9.5 L7.5,9.5 L12,5.5 L12,18.5 L7.5,14.5 L4,14.5 Z M16,9.5 L21,14.5 M21,9.5 L16,14.5";

    private SpotifyLink spotify;
    private SpotifyAccount spotifyAccount;
    private Action spotifyPageChanged;
    private SpotifyState spotifyState = new SpotifyState();
    private Border spotifyRow;
    private Button spotifyFooter;
    private MusicPanel spotifyCard, spotifyFloating;

    private sealed class MusicPanel : StackPanel
    {
        private readonly Border cover;
        private readonly FrameworkElement noCover;
        private readonly TextBlock title, artist, one;
        private readonly Button shuffle, previous, play, next, repeat, sound, open;
        private readonly Slider volume;
        private int touched = Environment.TickCount - 5000;
        private bool showing;
        internal readonly Button QueueButton;

        internal MusicPanel(Action<string> run, Action<double> setVolume, Action openSpotify, Action showQueue, Action done)
        {
            cover = new Border { Width = 38, Height = 38, CornerRadius = new CornerRadius(Ui.RadiusSmall), Background = AccentLight };
            noCover = IconGlyph(NoteIcon, AccentText, 17);
            title = Label("", Ui.Body, Ink, FontWeights.SemiBold);
            artist = Label("", Ui.Small, Muted);
            title.TextTrimming = artist.TextTrimming = TextTrimming.CharacterEllipsis;
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 0, 0) };
            words.Children.Add(title);
            words.Children.Add(artist);
            var line = new DockPanel();
            DockPanel.SetDock(cover, Dock.Left);
            line.Children.Add(cover);
            line.Children.Add(words);
            open = MakeButton(null, null, "Open Spotify", openSpotify);
            open.Height = 46;
            open.Padding = new Thickness(4, 0, 6, 0);
            open.Template = ButtonTemplate(radius: Ui.RadiusControl);
            open.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            open.Content = line;
            Children.Add(open);

            shuffle = Control(ShuffleIcon, "Shuffle", delegate { run("shuffle"); });
            previous = Control(PreviousIcon, "Previous track", delegate { run("previous"); }, true);
            play = Control(PlayIcon, "Play", delegate { run("toggle"); }, true);
            next = Control(NextIcon, "Next track", delegate { run("next"); }, true);
            repeat = Control(RepeatIcon, "Repeat", delegate { run("repeat"); });
            one = new TextBlock { Text = "1", FontSize = 8, FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
            one.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding("Foreground") { Source = repeat });
            var face = (StackPanel)repeat.Content;
            repeat.Content = null;
            var layered = new Grid();
            layered.Children.Add(face);
            layered.Children.Add(one);
            repeat.Content = layered;
            var buttons = new UniformGrid { Rows = 1, Margin = new Thickness(0, 2, 0, 0) };
            foreach (var item in new[] { shuffle, previous, play, next, repeat }) buttons.Children.Add(item);
            Children.Add(buttons);

            sound = Control(SoundIcon, "Mute Spotify", delegate { run("mute"); });
            sound.Width = 30;
            DockPanel.SetDock(sound, Dock.Left);
            volume = new Slider { Minimum = 0, Maximum = 100, SmallChange = 5, LargeChange = 10, Margin = new Thickness(4, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            // The usual groove color is almost the same as the dark sidebar.
            volume.Resources["NoteleafWell"] = Line;
            AutomationProperties.SetName(volume, "Spotify volume");
            volume.ValueChanged += delegate
            {
                volume.ToolTip = "Spotify volume " + Math.Round(volume.Value) + "%";
                if (showing) return;
                touched = Environment.TickCount;
                setVolume(volume.Value / 100);
            };
            volume.PreviewMouseWheel += delegate(object sender, MouseWheelEventArgs e) { e.Handled = true; if (volume.IsEnabled) volume.Value += e.Delta > 0 ? 5 : -5; };
            volume.PreviewMouseLeftButtonUp += delegate { done(); };
            QueueButton = Control(QueueIcon, "Queue and search", showQueue);
            QueueButton.Width = 30;
            DockPanel.SetDock(QueueButton, Dock.Right);
            var loud = new DockPanel { Margin = new Thickness(0, 2, 0, 0) };
            loud.Children.Add(sound);
            loud.Children.Add(QueueButton);
            loud.Children.Add(volume);
            Children.Add(loud);
        }

        private static Button Control(string icon, string help, Action action, bool filled = false)
        {
            var button = FooterButton(icon, help, action);
            button.Width = 34;
            button.Height = 30;
            var glyph = (System.Windows.Shapes.Path)((StackPanel)button.Content).Children[0];
            glyph.Width = glyph.Height = 15;
            if (filled) glyph.SetBinding(System.Windows.Shapes.Shape.FillProperty, new System.Windows.Data.Binding("Foreground") { Source = button });
            return button;
        }

        private static void Describe(Button button, string text)
        {
            button.ToolTip = text;
            AutomationProperties.SetName(button, text);
        }

        private static void Face(Button button, string icon)
        {
            ((System.Windows.Shapes.Path)((StackPanel)button.Content).Children[0]).Data = Geometry.Parse(icon);
        }

        internal void Show(SpotifyState state)
        {
            title.Text = state.Unsupported ? "Not available" : !state.Running ? "Spotify is closed" : !state.Connected || state.Title.Length == 0 ? "Nothing playing" : state.Title;
            artist.Text = state.Unsupported ? "Needs a newer Windows" : !state.Running ? "Click to open it" : !state.Connected ? "Play something in Spotify" : state.Artist;
            open.ToolTip = state.Connected && state.Title.Length > 0 ? state.Title + "\n" + state.Artist + "\nClick to open Spotify" : "Open Spotify";
            AutomationProperties.SetName(open, "Open Spotify. " + title.Text + ", " + artist.Text);
            cover.Background = state.Art == null ? (Brush)AccentLight : new ImageBrush(state.Art) { Stretch = Stretch.UniformToFill };
            cover.Child = state.Art == null ? noCover : null;
            play.IsEnabled = state.Connected;
            next.IsEnabled = state.CanSkip;
            previous.IsEnabled = state.CanGoBack;
            shuffle.IsEnabled = state.CanShuffle;
            repeat.IsEnabled = state.CanRepeat;
            Face(play, state.Playing ? PauseIcon : PlayIcon);
            Describe(play, state.Playing ? "Pause" : "Play");
            shuffle.Foreground = state.Shuffle ? AccentText : Muted;
            shuffle.Background = state.Shuffle ? AccentLight : Brushes.Transparent;
            Describe(shuffle, state.Shuffle ? "Shuffle is on" : "Shuffle is off");
            repeat.Foreground = state.Repeat > 0 ? AccentText : Muted;
            repeat.Background = state.Repeat > 0 ? AccentLight : Brushes.Transparent;
            one.Visibility = state.Repeat == 2 ? Visibility.Visible : Visibility.Collapsed;
            Describe(repeat, state.Repeat == 2 ? "Repeating this track" : state.Repeat == 1 ? "Repeating all" : "Repeat is off");
            sound.IsEnabled = volume.IsEnabled = state.HasVolume;
            Face(sound, state.Muted ? MutedIcon : SoundIcon);
            Describe(sound, state.Muted ? "Unmute Spotify" : "Mute Spotify");
            // While the user moves the slider, late reports do not pull it back.
            if (!state.HasVolume || volume.IsMouseCaptureWithin || unchecked(Environment.TickCount - touched) < 1200) return;
            showing = true;
            volume.Value = Math.Round(state.Volume * 100);
            showing = false;
        }
    }

    private MusicPanel MakeMusicPanel()
    {
        var panel = new MusicPanel(RunSpotify, delegate(double level) { if (spotify != null) spotify.SetVolume(level); }, OpenSpotify, ShowSpotifyQueue, BackToPage);
        panel.IsVisibleChanged += delegate { WatchSpotify(); };
        panel.Show(spotifyState);
        return panel;
    }

    private void RunSpotify(string command)
    {
        if (spotify != null) spotify.Do(command);
        BackToPage();
    }

    // After a click, keys such as Space and the pen numbers belong to the page again. Keyboard users keep their place.
    private void BackToPage()
    {
        if (current != null && !LibraryOpen && popover == null && !(InputManager.Current.MostRecentInputDevice is KeyboardDevice)) canvas.Focus();
    }

    private void OpenSpotify()
    {
        try { using (Process.Start(new ProcessStartInfo("spotify:") { UseShellExecute = true })) { } }
        catch (Exception error)
        {
            if (!(error is System.ComponentModel.Win32Exception || error is InvalidOperationException)) throw;
            ShowClipboardNotice("Spotify did not open", "Install the Spotify app for Windows first.");
        }
    }

    // Starts or stops everything to match the setting.
    private void ApplySpotify()
    {
        if (book.SpotifyControls && spotify == null)
        {
            spotify = new SpotifyLink("Spotify", UseSpotifyAccount());
            spotify.Changed += delegate(SpotifyState state) { Dispatcher.BeginInvoke(new Action(delegate { ShowSpotify(state); })); };
        }
        else if (!book.SpotifyControls && spotify != null)
        {
            spotify.Dispose();
            spotify = null;
            spotifyAccount.Dispose();
            spotifyAccount = null;
            if (spotifyPageChanged != null) spotifyPageChanged();
            spotifyState = new SpotifyState();
        }
        PlaceSpotify();
    }

    private void ShowSpotify(SpotifyState state)
    {
        if (!book.SpotifyControls) return;
        bool other = state.Title != spotifyState.Title || state.Artist != spotifyState.Artist;
        spotifyState = state;
        if (other && spotifyQueue != null && spotifyQueue.IsVisible) spotifyQueue.TrackChanged();
        if (spotifyCard != null) spotifyCard.Show(state);
        if (spotifyFloating != null) spotifyFloating.Show(state);
    }

    // In the sidebar while it is open. Otherwise a button at the bottom opens the same panel.
    private void PlaceSpotify()
    {
        if (spotifyRow == null || spotifyFooter == null) return;
        if (book.SpotifyControls && spotifyCard == null) spotifyRow.Child = spotifyCard = MakeMusicPanel();
        spotifyRow.Visibility = book.SpotifyControls ? Visibility.Visible : Visibility.Collapsed;
        spotifyFooter.Visibility = book.SpotifyControls && book.SidebarHidden ? Visibility.Visible : Visibility.Collapsed;
        WatchSpotify();
    }

    private void WatchSpotify()
    {
        if (spotify != null) spotify.Watching = WindowState != WindowState.Minimized &&
            (spotifyCard != null && spotifyCard.IsVisible || spotifyFloating != null && spotifyFloating.IsVisible || spotifyQueue != null && spotifyQueue.IsVisible);
    }

    private void ShowSpotifyPopover()
    {
        var panel = PopoverPanel(null, 226);
        spotifyFloating = MakeMusicPanel();
        panel.Children.Add(spotifyFloating);
        ShowPopover(spotifyFooter, panel, PlacementMode.Top);
    }

    private SpotifyAccount UseSpotifyAccount()
    {
        if (spotifyAccount != null) return spotifyAccount;
        spotifyAccount = new SpotifyAccount(ChatHome);
        spotifyAccount.Changed += delegate { Dispatcher.BeginInvoke(new Action(delegate { if (spotifyPageChanged != null) spotifyPageChanged(); })); };
        return spotifyAccount;
    }

    private void SpotifySettings(StackPanel page)
    {
        var controls = SettingGroup(page, null);
        SettingSwitch(controls, "Spotify controls", "Tracks and volume of the Spotify app on this PC, at the bottom of the sidebar.", book.SpotifyControls, SetSpotifyControls);

        var link = SettingGroup(page, "Connection: linked volume, queue and song search");
        var state = Label("", Ui.Small, Muted);
        state.TextWrapping = TextWrapping.Wrap;
        state.TextAlignment = TextAlignment.Right;
        state.MaxWidth = 250;
        var end = MakeButton("Disconnect", null, "Disconnect Spotify", delegate { if (spotifyAccount != null) spotifyAccount.SignOut(); });
        var status = new StackPanel { Orientation = Orientation.Horizontal };
        end.Margin = new Thickness(10, 0, 0, 0);
        status.Children.Add(state);
        status.Children.Add(end);
        SettingRow(link, "Status", null, status);

        var setup = SettingGroup(page, "Set up once");
        SettingButton(setup, "1. Create an app at Spotify", "Log in on Spotify's developer page and press Create app. Any name and description will do.", "Open page", delegate { OpenWebPage("https://developer.spotify.com/dashboard"); });
        SettingButton(setup, "2. Add this Redirect URI", SpotifyAccount.Address + "\nAdd it exactly like this, then save the app.", "Copy address", delegate { CopyText(SpotifyAccount.Address); });
        var client = CreateTextInput();
        client.Width = 250;
        client.Height = Ui.ControlHeight;
        client.VerticalContentAlignment = VerticalAlignment.Center;
        client.MaxLength = 100;
        client.Text = spotifyAccount == null ? "" : spotifyAccount.ClientId;
        AutomationProperties.SetName(client, "Client ID");
        SettingRow(setup, "3. Paste its Client ID", "Shown on the app's page at Spotify.", client);
        Action connect = delegate
        {
            string id = client.Text.Trim();
            if (!SpotifyAccount.IsClientId(id)) { state.Text = "The Client ID has 32 letters and numbers."; client.Focus(); return; }
            try
            {
                UseSpotifyAccount().SignIn(id);
                if (!book.SpotifyControls) { SetSpotifyControls(true); if (openSettingsPage != null) RefreshSpotifyPage(); }
            }
            catch (Exception error)
            {
                if (!(error is System.ComponentModel.Win32Exception || error is InvalidOperationException || error is System.Net.Sockets.SocketException)) throw;
                state.Text = "The sign-in page could not be opened.";
            }
        };
        client.KeyDown += delegate(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) { e.Handled = true; connect(); } };
        SettingButton(setup, "4. Connect", "Your browser opens Spotify's page, where you allow it.", "Connect…", connect);

        var note = Label("This needs Spotify Premium and the internet. Noteleaf talks only to Spotify for this. It may see and control your playback: the volume of the Spotify app on this PC, the queue, and songs you search for, play or add. " +
            "Your password stays with Spotify. The permission ends after six months, then press Connect again. " +
            "Without this link, the slider changes Spotify's level in Windows.", Ui.Small, Muted, FontWeights.Normal, new Thickness(3, 10, 3, 0));
        note.TextWrapping = TextWrapping.Wrap;
        page.Children.Add(note);

        spotifyPageChanged = delegate
        {
            state.Text = spotifyAccount == null ? "Not connected" : spotifyAccount.Status;
            end.Visibility = spotifyAccount != null && spotifyAccount.SignedIn ? Visibility.Visible : Visibility.Collapsed;
        };
        spotifyPageChanged();
    }

    // The switch on the page has to show that the controls came on.
    private void RefreshSpotifyPage()
    {
        openSettingsPage("General");
        openSettingsPage("Spotify");
    }

    private void OpenWebPage(string address)
    {
        try { using (Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })) { } }
        catch (Exception error)
        {
            if (!(error is System.ComponentModel.Win32Exception || error is InvalidOperationException)) throw;
            ShowNotice("The browser did not open", "Open this page yourself:\n" + address, "Close");
        }
    }

    private void SetSpotifyControls(bool on)
    {
        SaveSetting(delegate { book.SpotifyControls = on; });
        ApplySpotify();
    }
}
