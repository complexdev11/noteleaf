using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

// Clear handwriting and Check solution. The user writes every prompt, and the Chrome extension hands it to a chat the user chose.
internal sealed partial class Noteleaf
{
    private const string ChatIcon = "M4,5 L20,5 L20,16 L12,16 L7.5,20 L7.5,16 L4,16 Z M8.5,10.5 L11,13 L15.5,8.5";
    private const string ClearIcon = "M4,20 L20,20 M6,16 L14.5,4.5 L19,8 L11.5,17.5 L7.5,17.5 Z M10.5,10 L15,13.5";
    private const string TickIcon = "M5,12.5 L10,17.5 L19.5,7";
    private const string CrossIcon = "M6,6 L18,18 M18,6 L6,18";

    private sealed class ChatJob
    {
        internal readonly string Id = Guid.NewGuid().ToString("N");
        internal bool Clear, Sent, Look;
        internal string Site, Link;
        internal Note Page;
        internal int Layer;
        internal byte[] Original, Result;
        internal BitmapSource Preview;
        internal DateTime Started = DateTime.UtcNow;
    }

    private ChatServer chatServer;
    private ChatJob chatJob;
    private DispatcherTimer chatTimer;
    private Border chatBar;
    private Image chatPreview;
    private Button clearSelected;
    private string chatBarState;
    private PageItem chatCovered;
    private Action chatChanged;
    private DateTime? chatLost;

    private Grid ask;
    private readonly TextBox askBox = CreateTextInput();
    private TextBlock askGhost, askTarget;
    private Segmented askArea;
    private Button askSend, askSetup;
    private bool askClear, askWholePage;
    private PageItem askImage;

    private bool AskOpen { get { return ask != null && ask.Visibility == Visibility.Visible; } }
    private string ChatHome { get { return Path.GetDirectoryName(Path.GetFullPath(dataFile)); } }

    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int process);

    private void StartChatLink(string pipeName)
    {
        if (chatServer != null) return;
        chatServer = new ChatServer(pipeName);
        chatServer.Changed += delegate { Dispatcher.BeginInvoke(new Action(ChatLinkChanged)); };
        chatServer.Received += delegate(Dictionary<string, object> message)
        {
            // Pictures are opened here, away from the interface.
            BitmapSource preview = null;
            byte[] bytes = null;
            string problem = null;
            bool shot = ChatFrames.Text(message, "type") == "shot";
            if (shot || ChatFrames.Text(message, "type") == "image")
                try
                {
                    bytes = Convert.FromBase64String(ChatFrames.Text(message, "data") ?? "");
                    var decoded = DecodeImage(bytes);
                    if ((long)decoded.PixelWidth * decoded.PixelHeight > 60000000) problem = "The picture is too large.";
                    preview = decoded;
                }
                catch (Exception) { problem = "The picture could not be opened."; }
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (shot) ReceiveShot(message, bytes, preview, problem);
                else ReceiveChat(message, bytes, preview, problem);
            }));
        };
    }

    private void StopChatLink()
    {
        if (chatServer == null) return;
        chatServer.Dispose();
        chatServer = null;
        if (chatJob != null && chatJob.Result == null) FailChat("The Chrome link was turned off.");
        ChatLinkChanged();
    }

    // Called when the app opens. The path is refreshed because a new version is a new file.
    private void OpenChatLink()
    {
        Closed += delegate { if (chatServer != null) chatServer.Dispose(); };
        if (!book.ChromeLink) return;
        StartChatLink(ChatServer.DefaultName);
        try { ChatSetup.Register(ChatHome); }
        catch (Exception error)
        {
            if (!(error is IOException || error is UnauthorizedAccessException || error is System.Security.SecurityException)) throw;
            SetStatus("The Chrome link could not be updated. " + error.Message);
        }
    }

    private void ChatLinkChanged()
    {
        // An older extension loads the files this version wrote.
        var server = chatServer;
        if (OldExtension && chatJob == null)
            Task.Run(delegate { try { server.Send("chatgpt", new object[] { new { type = "update", version = ChatSetup.ExtensionVersion } }); } catch (Exception) { } });
        RefreshAsk();
        if (chatChanged != null) chatChanged();
    }

    // The section's own chat comes first. Without one, Chrome takes the chat used last, or opens a new one.
    private void ChatTarget(bool clear, out string site, out string link)
    {
        link = activeSection == null ? null : clear ? activeSection.ClearChat : activeSection.CheckChat;
        site = !string.IsNullOrEmpty(link) ? ChatSetup.SiteOf(link) : clear ? "chatgpt" : book.ChatService == "Claude" ? "claude" : "chatgpt";
    }

    private bool OldExtension { get { return chatServer != null && chatServer.Connected && chatServer.Version != ChatSetup.ExtensionVersion; } }

    // Null when the request can be sent, otherwise what to do first.
    private string ChatProblem(string site, string link)
    {
        if (chatServer == null) return "The Chrome link is off. Set it up once in Settings.";
        if (chatJob != null) return chatJob.Result != null ? "Keep or reject the cleaned image first." : "Another request is still running.";
        if (OldExtension) return "The Noteleaf extension in Chrome is an old version. Paste chrome://extensions into Chrome and press the round arrow on Noteleaf.";
        return chatServer.Connected || !ChatSetup.ChromeRunning() && ChatSetup.ChromePath() != null ? null : "Chrome is not linked yet. This takes a moment after Chrome starts. If it stays, check that the Noteleaf extension is on in Chrome.";
    }

    // ---- The prompt box ----

    private void BuildAsk()
    {
        ask = new Grid { Visibility = Visibility.Collapsed, Background = ColorBrush("#26000000") };
        askBox.FontSize = Ui.Title;
        askBox.MinHeight = 42;
        askBox.MaxHeight = 190;
        askBox.MaxLength = 8000;
        askBox.TextWrapping = TextWrapping.Wrap;
        askBox.AcceptsReturn = true;
        askBox.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        askBox.Padding = new Thickness(36, 9, 8, 9);
        askBox.Background = askBox.BorderBrush = Brushes.Transparent;
        System.Windows.Automation.AutomationProperties.SetName(askBox, "Your prompt");
        var icon = IconGlyph(PencilIcon, Muted, 15);
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        icon.VerticalAlignment = VerticalAlignment.Top;
        icon.Margin = new Thickness(13, 14, 0, 0);
        icon.IsHitTestVisible = false;
        askGhost = Label("", Ui.Title, Muted, FontWeights.Normal, new Thickness(39, 0, 0, 0));
        askGhost.IsHitTestVisible = false;
        askArea = new Segmented("What to send", new[] { "Current view", "This page" }, 0, delegate(int index) { askWholePage = index == 1; askBox.Focus(); }) { Width = 210 };
        askTarget = Label("", Ui.Small, Muted, FontWeights.Normal, new Thickness(9, 0, 9, 0));
        askTarget.TextWrapping = TextWrapping.Wrap;
        askSetup = QuietButton("Chat links…", null, delegate
        {
            if (OldExtension) { CopyText("chrome://extensions"); askSetup.Content = new TextBlock { Text = "Copied" }; return; }
            CloseAsk();
            if (chatServer == null) ShowSettings("ChatGPT and Claude");
            else ShowChatLinks(activeSection);
        });
        askSend = QuietButton("Send", null, SendAsk);
        askSend.Background = Accent;
        askSend.Template = ButtonTemplate(tactile: true);
        askSend.Foreground = OnAccent;
        askSend.Margin = new Thickness(6, 0, 0, 0);
        var foot = new DockPanel { Margin = new Thickness(0, 0, 2, 2) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        buttons.Children.Add(askSetup);
        buttons.Children.Add(askSend);
        DockPanel.SetDock(buttons, Dock.Right);
        DockPanel.SetDock(askArea, Dock.Left);
        foot.Children.Add(buttons);
        foot.Children.Add(askArea);
        foot.Children.Add(askTarget);
        var body = new StackPanel();
        body.Children.Add(new Grid { Children = { askBox, icon, askGhost } });
        body.Children.Add(new Border { Height = 1, Background = Line, Margin = new Thickness(-6, 4, -6, 6) });
        body.Children.Add(foot);
        ask.Children.Add(new Border { Width = 560, Margin = new Thickness(20, 84, 20, 20), VerticalAlignment = VerticalAlignment.Top, Background = White, BorderBrush = Line,
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(Ui.RadiusPanel), Padding = new Thickness(6), Effect = Elevation(2), Child = body });
        ask.MouseDown += delegate(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource != ask) return;
            e.Handled = true;
            CloseAsk();
        };
        askBox.TextChanged += delegate { RefreshAsk(); };
        Grid.SetColumnSpan(ask, 2);
        Panel.SetZIndex(ask, 20);
        ((Grid)workspace.Parent).Children.Add(ask);
    }

    private void ShowAsk(bool clear)
    {
        if (current == null || LibraryOpen || canvas.IsStylusCaptureWithin || canvas.IsMouseCaptureWithin) return;
        FinishGesture();
        ClosePopover();
        CloseColorRing();
        EndRename();
        askImage = clear ? ClearableImage() : null;
        if (clear && askImage == null) { SetStatus("Select one image first."); return; }
        if (ask == null) BuildAsk();
        askClear = clear;
        askGhost.Text = clear ? "Add a prompt, or send only the image" : "Add a prompt, or send only the picture";
        askArea.Visibility = clear ? Visibility.Collapsed : Visibility.Visible;
        askBox.Clear();
        ask.Visibility = Visibility.Visible;
        RefreshAsk();
        askBox.Focus();
    }

    private void CloseAsk()
    {
        if (!AskOpen) return;
        ask.Visibility = Visibility.Collapsed;
        askImage = null;
        if (current != null) canvas.Focus();
    }

    private void RefreshAsk()
    {
        if (!AskOpen) return;
        string site, link;
        ChatTarget(askClear, out site, out link);
        string problem = ChatProblem(site, link);
        askGhost.Visibility = askBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        askTarget.Text = problem ?? (string.IsNullOrEmpty(link) ? (chatServer.TabOn(site) || !chatServer.Connected ? "To the " + ChatSetup.SiteName(site) + " chat you used last" : "To a new " + ChatSetup.SiteName(site) + " chat") : "To the " + ChatSetup.SiteName(site) + " chat of " + activeSection.Title) + (site == "claude" ? ". You press Send there." : "");
        askTarget.ToolTip = string.IsNullOrEmpty(link) ? null : link;
        askSetup.Content = new TextBlock { Text = chatServer == null ? "Set up…" : OldExtension ? "Copy address" : "Chat links…" };
        askSend.IsEnabled = problem == null;
    }

    private bool HandleAskKey(Key key, ModifierKeys modifiers)
    {
        if (key == Key.Escape) CloseAsk();
        else if (key == Key.Enter && modifiers == ModifierKeys.None && askBox.IsKeyboardFocused) { if (askSend.IsEnabled) SendAsk(); }
        else return false;
        return true;
    }

    private async void SendAsk()
    {
        string site, link, prompt = askBox.Text.Trim().Replace("\r\n", "\n");
        ChatTarget(askClear, out site, out link);
        if (ChatProblem(site, link) != null) return;
        var job = new ChatJob { Clear = askClear, Site = site, Link = string.IsNullOrEmpty(link) ? null : link, Page = current };
        var image = askImage;
        bool whole = askWholePage;
        CloseAsk();
        try
        {
            string mime = "image/png";
            byte[] bytes = null;
            if (job.Clear)
            {
                var picture = image.PictureCopy();
                job.Layer = picture.Layer;
                job.Original = picture.Bytes;
                bool jpeg = picture.Bytes.Length > 3 && picture.Bytes[0] == 0xFF && picture.Bytes[1] == 0xD8;
                bool png = picture.Bytes.Length > 3 && picture.Bytes[0] == 0x89 && picture.Bytes[1] == 0x50;
                bytes = jpeg || png ? picture.Bytes : PngBytes(DecodeImage(picture.Bytes));
                if (jpeg) mime = "image/jpeg";
            }
            chatJob = job;
            chatLost = null;
            StartChatTimer();
            UpdateChatBar();
            SetStatus("Sending to " + ChatSetup.SiteName(site) + "…");
            if (!job.Clear)
            {
                var capture = PlanCanvasCapture(whole);
                await ExportSurfaces.OnExportThread(() => bytes = PngBytes(capture.Render()));
            }
            await ReachChrome();
            if (chatJob != job) return;
            // Chrome may come to the front only if this window, which has the focus now, lets it.
            AllowSetForegroundWindow(-1);
            var messages = ChatMessages(job, prompt, mime, bytes);
            var server = chatServer;
            await Task.Run(() => server.Send(site, messages));
        }
        catch (Exception error) { if (chatJob == job) FailChat(error.Message); }
    }

    private async Task ReachChrome()
    {
        if (chatServer != null && chatServer.Connected) return;
        if (!ChatSetup.ChromeRunning())
        {
            string chrome = ChatSetup.ChromePath();
            if (chrome != null) Process.Start(new ProcessStartInfo(chrome) { UseShellExecute = false });
        }
        for (int i = 0; i < 80; i++)
        {
            if (chatServer == null) break;
            if (chatServer.Connected) return;
            await Task.Delay(250);
        }
        throw new IOException("Chrome did not answer. Open it and check that the Noteleaf extension is on.");
    }

    // Chrome accepts at most 1 MB in one message, so the picture goes in parts.
    // The user presses Send themself in Claude, whose rules do not allow automated use.
    private static List<object> ChatMessages(ChatJob job, string prompt, string mime, byte[] image)
    {
        const int size = 600000;
        string data = Convert.ToBase64String(image);
        int parts = (data.Length + size - 1) / size;
        var messages = new List<object> { new { type = "ask", id = job.Id, site = job.Site, link = job.Link, kind = job.Clear ? "clear" : "check",
            prompt = prompt, mime = mime, parts = parts, send = job.Site == "chatgpt", show = !job.Clear } };
        for (int i = 0; i < parts; i++)
            messages.Add(new { type = "part", id = job.Id, index = i, data = data.Substring(i * size, Math.Min(size, data.Length - i * size)) });
        return messages;
    }

    private void StartChatTimer()
    {
        if (chatTimer == null)
        {
            chatTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            chatTimer.Tick += delegate
            {
                if (chatJob == null || chatJob.Result != null) { chatTimer.Stop(); return; }
                double seconds = (DateTime.UtcNow - chatJob.Started).TotalSeconds;
                // The extension links again by itself after a short break.
                chatLost = chatServer != null && chatServer.Connected ? (DateTime?)null : chatLost ?? DateTime.UtcNow;
                if (chatLost != null && (DateTime.UtcNow - chatLost.Value).TotalSeconds > 40) FailChat("Chrome was closed.");
                else if (!chatJob.Sent && seconds > 420) FailChat("The chat did not take the message.");
                else if (seconds > 1020) FailChat("ChatGPT took too long.");
            };
        }
        chatTimer.Start();
    }

    private void ReceiveChat(Dictionary<string, object> message, byte[] bytes, BitmapSource preview, string problem)
    {
        var job = chatJob;
        if (job == null || ChatFrames.Text(message, "id") != job.Id || job.Result != null) return;
        string name = ChatSetup.SiteName(job.Site);
        if (ChatFrames.Text(message, "type") == "image")
        {
            if (!job.Clear) return;
            if (problem != null) { FailChat(problem); return; }
            job.Result = bytes;
            job.Preview = preview;
            if (job.Page == current && !LibraryOpen) SetStatus("The cleaned image is ready. Keep it or reject it.");
            else ShowClipboardNotice("Cleaned image ready", "Open " + DisplayTitle(job.Page) + " to see it.");
            UpdateChatBar();
            return;
        }
        switch (ChatFrames.Text(message, "state"))
        {
            case "log": LogChat(ChatFrames.Text(message, "text")); break;
            case "look":
                LogChat(ChatFrames.Text(message, "text"));
                job.Look = true;
                UpdateChatBar();
                ShowClipboardNotice("Open the ChatGPT tab for a moment", "Chrome pauses a covered tab. The image comes here once the tab is seen.");
                break;
            case "error":
                LogChat("error: " + ChatFrames.Text(message, "text"));
                FailChat(ChatFrames.Text(message, "text") ?? "Something went wrong in Chrome."); break;
            case "filled":
                chatJob = null;
                ShowClipboardNotice("Ready in " + name, "Press Send there.");
                break;
            case "sent":
                job.Sent = true;
                if (job.Clear) { SetStatus("ChatGPT is working on the image."); UpdateChatBar(); break; }
                chatJob = null;
                ShowClipboardNotice("Sent to " + name, "Read the answer in Chrome.");
                break;
        }
    }

    // Kinds and sizes of what the extension saw, to find out why an image did not come back. No text or images from the chat.
    private void LogChat(string text)
    {
        try
        {
            string file = Path.Combine(ChatHome, "chrome-link.log");
            if (File.Exists(file) && new FileInfo(file).Length > 100000) File.Delete(file);
            File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + text + Environment.NewLine);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private void FailChat(string reason)
    {
        bool clear = chatJob.Clear;
        chatJob = null;
        UpdateChatBar();
        ShowClipboardNotice(clear ? "The image was not changed" : "The solution was not sent", reason);
    }

    private void CancelChat()
    {
        var job = chatJob;
        if (job == null) return;
        chatJob = null;
        UpdateChatBar();
        if (job.Result != null) { SetStatus("The original image was kept."); return; }
        SetStatus("Stopped waiting for ChatGPT.");
        var server = chatServer;
        if (server != null) Task.Run(delegate { try { server.Send(job.Site, new object[] { new { type = "cancel", id = job.Id } }); } catch (Exception) { } });
    }

    // ---- On the page ----

    private void BuildChatBar()
    {
        chatPreview = new Image { Stretch = Stretch.Fill, IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        RenderOptions.SetBitmapScalingMode(chatPreview, BitmapScalingMode.HighQuality);
        chatBar = new Border { Background = White, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(Ui.RadiusPanel),
            Padding = new Thickness(4), Visibility = Visibility.Collapsed, Effect = Elevation(1) };
        selectionOverlay.Children.Insert(0, chatPreview);
        selectionOverlay.Children.Add(chatBar);
    }

    // Exactly one image, picked with the select tool or framed with Esc
    private PageItem ClearableImage()
    {
        if (current == null) return null;
        var items = imageMoveMode ? FramedImages() : tool == "Lasso" ? SelectedItems().ToArray() : new PageItem[0];
        return items.Length == 1 && items[0].Kind == ObjectFilter.Image && !items[0].Locked ? items[0] : null;
    }

    private PageItem ChatPicture()
    {
        if (chatJob == null || !chatJob.Clear || chatJob.Page != current) return null;
        var same = PageElements().Where(item => item.Kind == ObjectFilter.Image && ReferenceEquals(((Picture)item.Placement).Bytes, chatJob.Original)).ToArray();
        return same.FirstOrDefault(item => item.Layer == chatJob.Layer) ?? same.FirstOrDefault();
    }

    private void UpdateChatBar()
    {
        if (chatBar == null) return;
        var target = LibraryOpen ? null : ChatPicture();
        string state = target != null ? chatJob.Result != null ? "review" : chatJob.Look ? "look" : chatJob.Sent ? "working" : "sending" : null;
        if (state == null && imageMoveMode && quickDrag == QuickDrag.None && !IsPanning && !LibraryOpen && (target = ClearableImage()) != null) state = "offer";
        // The original steps aside while the cleaned image is shown, because the two can differ in shape.
        var cover = state == "review" ? target : null;
        if (chatCovered != null && chatCovered != cover) pageArt.Preview(new[] { chatCovered }, Matrix.Identity);
        if (cover != null) pageArt.Preview(new[] { cover }, new Matrix(1, 0, 0, 1, -1e6, -1e6));
        chatCovered = cover;
        var bounds = state == null ? Rect.Empty : Rect.Intersect(target.Bounds, VisiblePageBounds());
        if (bounds.IsEmpty || !selectionOverlay.IsLoaded)
        {
            chatBar.Visibility = chatPreview.Visibility = Visibility.Collapsed;
            chatBarState = null;
            return;
        }
        bool fresh = chatBarState != state;
        if (fresh)
        {
            chatBarState = state;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            if (state == "offer") row.Children.Add(ChatButton("Clear handwriting", ClearIcon, delegate { ShowAsk(true); }));
            else if (state == "review")
            {
                row.Children.Add(Label("Use this image?", Ui.Body, Ink, FontWeights.Normal, new Thickness(9, 0, 8, 0)));
                var keep = SelectionButton(TickIcon, "Replace the image", KeepChatImage);
                keep.Background = Accent;
                keep.Template = ButtonTemplate(tactile: true);
                keep.Foreground = OnAccent;
                keep.Margin = new Thickness(0, 0, 4, 0);
                row.Children.Add(keep);
                row.Children.Add(SelectionButton(CrossIcon, "Keep the original", CancelChat));
            }
            else
            {
                row.Children.Add(Label(state == "sending" ? "Sending to ChatGPT…" : state == "look" ? "Open the ChatGPT tab to get the image" : "ChatGPT is clearing the handwriting…", Ui.Body, Ink, FontWeights.Normal, new Thickness(9, 0, 6, 0)));
                row.Children.Add(SelectionButton(CrossIcon, "Stop waiting", CancelChat));
            }
            chatBar.Child = row;
        }
        if (state == "review")
        {
            var picture = FitCleaned(target.PictureCopy(), chatJob.Preview);
            chatPreview.Source = chatJob.Preview;
            chatPreview.Width = picture.Width;
            chatPreview.Height = picture.Height;
            var place = picture.Matrix;
            var view = canvas.TransformToVisual(selectionOverlay) as Transform;
            if (view != null) place.Append(view.Value);
            chatPreview.RenderTransform = new MatrixTransform(place);
        }
        chatPreview.Visibility = state == "review" ? Visibility.Visible : Visibility.Collapsed;
        chatBar.Visibility = Visibility.Visible;
        chatBar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = chatBar.DesiredSize;
        var shown = canvas.TransformToVisual(selectionOverlay).TransformBounds(bounds);
        Canvas.SetLeft(chatBar, Math.Max(7, Math.Min(selectionOverlay.ActualWidth - size.Width - 7, shown.Left + (shown.Width - size.Width) / 2)));
        Canvas.SetTop(chatBar, Math.Max(8, Math.Min(selectionOverlay.ActualHeight - size.Height - 8, shown.Bottom + 12)));
        if (fresh) Reveal(chatBar, 8, 140, Snap);
    }

    private static Button ChatButton(string text, string icon, Action action)
    {
        var button = MakeButton(text, icon, text, action);
        button.ToolTip = null;
        button.Height = 32;
        button.Foreground = Ink;
        return button;
    }

    // ChatGPT often answers in another shape. The image then keeps its place and is made narrower or lower, never stretched.
    private static Picture FitCleaned(Picture picture, BitmapSource cleaned)
    {
        var before = DecodeImage(picture.Bytes);
        double change = (double)cleaned.PixelWidth / cleaned.PixelHeight * before.PixelHeight / before.PixelWidth;
        if (change > .97 && change < 1.03) return picture;
        double width = change < 1 ? picture.Width * change : picture.Width, height = change > 1 ? picture.Height / change : picture.Height;
        var matrix = picture.Matrix;
        matrix.TranslatePrepend((picture.Width - width) / 2, (picture.Height - height) / 2);
        picture.Width = width;
        picture.Height = height;
        picture.Matrix = matrix;
        return picture;
    }

    private void KeepChatImage()
    {
        var job = chatJob;
        FinishGesture();
        var old = ChatPicture();
        if (job == null || job.Result == null || old == null) return;
        var picture = FitCleaned(old.PictureCopy(), job.Preview);
        picture.Bytes = job.Result;
        bool selected = selection.Remove(old.Key);
        chatJob = null;
        canvas.Children.Remove(old.Element);
        AddPictureElement(picture);
        if (selected) selection.Add(canvas.Children[canvas.Children.Count - 1]);
        Commit();
        UpdateChatBar();
        SetStatus("Image replaced. Press Ctrl+Z to get the original back.");
    }

    // ---- Chat links and settings ----

    // On every section row, colored once the section has a chat of its own
    private Button SectionChatButton(Section section)
    {
        bool linked = section.ClearChat != null || section.CheckChat != null;
        Button button = null;
        button = MakeButton(null, null, "Chats for " + section.Title, delegate { ShowSectionChats(button, section); });
        var glyph = IconGlyph(ChatIcon, linked ? AccentText : Muted, 14);
        glyph.Opacity = linked ? 1 : .6;
        button.Content = glyph;
        button.ToolTip = linked ? "Linked chats" : "Link chats";
        button.Width = 26;
        button.Height = 26;
        button.Padding = new Thickness(0);
        button.Margin = new Thickness(5, 0, -5, 0);
        button.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(button, Dock.Right);
        return button;
    }

    private void ShowSectionChats(Button anchor, Section section)
    {
        var panel = PopoverPanel("Chats for " + section.Title, 316);
        var body = new StackPanel();
        panel.Children.Add(body);
        FillSectionChats(body, section, null);
        panel.Children.Add(MenuLine());
        panel.Children.Add(PopoverAction("Type the addresses…", PencilIcon, delegate { ShowChatLinks(section); }));
        ShowPopover(anchor, panel);
    }

    private void FillSectionChats(StackPanel body, Section section, string problem)
    {
        body.Children.Clear();
        foreach (bool forClear in new[] { true, false })
        {
            bool clear = forClear;
            string link = clear ? section.ClearChat : section.CheckChat;
            string site = ChatSetup.SiteName(link != null ? ChatSetup.SiteOf(link) : clear || book.ChatService != "Claude" ? "chatgpt" : "claude");
            Action<string> set = text =>
            {
                string wrong = SaveChatLinks(section, clear ? text : section.ClearChat, clear ? section.CheckChat : text);
                RebuildSections();
                FillSectionChats(body, section, wrong);
            };
            var row = new DockPanel { Margin = new Thickness(8, 5, 4, 5) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var paste = QuietButton(link == null ? "Paste link" : "Change", null, delegate
            {
                string copied = "";
                try { copied = Clipboard.GetText().Trim(); } catch (ExternalException) { }
                if (copied.Length == 0) FillSectionChats(body, section, "Copy the chat's address in Chrome first, then press this again.");
                else set(copied.Length > 2000 ? "?" : copied);
            });
            paste.ToolTip = "Uses the chat address you copied in Chrome";
            System.Windows.Automation.AutomationProperties.SetName(paste, clear ? "Paste chat for clearing handwriting" : "Paste chat for checking solutions");
            buttons.Children.Add(paste);
            if (link != null)
            {
                var remove = SelectionButton(CrossIcon, clear ? "Unlink chat for clearing handwriting" : "Unlink chat for checking solutions", delegate { set(""); });
                remove.Width = Ui.ControlHeight;
                remove.Height = Ui.ControlHeight;
                remove.Content = IconGlyph(CrossIcon, Muted, 11);
                buttons.Children.Add(remove);
            }
            DockPanel.SetDock(buttons, Dock.Right);
            row.Children.Add(buttons);
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            words.Children.Add(Label(clear ? "Clear handwriting" : "Check solutions", Ui.Body, Ink));
            var state = Label(link == null ? "Your " + site + " tab" : site + " chat linked", Ui.Small, link == null ? Muted : AccentText, FontWeights.Normal, new Thickness(0, 1, 0, 0));
            state.ToolTip = link;
            words.Children.Add(state);
            row.Children.Add(words);
            body.Children.Add(row);
        }
        if (problem == null) return;
        var line = Label(problem, Ui.Small, Danger, FontWeights.Normal, new Thickness(8, 2, 8, 6));
        line.TextWrapping = TextWrapping.Wrap;
        body.Children.Add(line);
    }

    private void ShowChatLinks(Section section)
    {
        if (section == null) return;
        var panel = new StackPanel { Margin = new Thickness(18) };
        Action<string> note = text =>
        {
            var line = Label(text, Ui.Small, Muted, FontWeights.Normal, new Thickness(1, 4, 0, 12));
            line.TextWrapping = TextWrapping.Wrap;
            panel.Children.Add(line);
        };
        var clear = Input(panel, "Chat for clearing handwriting", section.ClearChat);
        note("A ChatGPT chat. Claude cannot return pictures.");
        var check = Input(panel, "Course materials chat for checking solutions", section.CheckChat);
        note("A ChatGPT or Claude chat, for example one that has your lecture notes. Open it in Chrome and copy its address. An open tab is used again.");
        var problemLine = Label("", Ui.Small, Danger, FontWeights.Normal, new Thickness(1, 0, 0, 0));
        problemLine.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(problemLine);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 4, 0, 0) };
        panel.Children.Add(actions);
        var dialog = new Window { Owner = settingsWindow ?? (Window)this, Title = "Chat links for " + section.Title, Width = 470, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, FontFamily = FontFamily, Background = Side,
            Content = new Border { Background = Side, Child = panel } };
        var cancel = ReviewAction(actions, "Cancel", false, dialog.Close);
        cancel.IsCancel = true;
        cancel.Margin = new Thickness(0, 0, 8, 0);
        var save = ReviewAction(actions, "Save", true, delegate
        {
            string problem = SaveChatLinks(section, clear.Text, check.Text);
            if (problem == null) { RebuildSections(); dialog.Close(); }
            else problemLine.Text = problem;
        });
        save.IsDefault = true;
        save.Margin = new Thickness(0);
        save.MinWidth = cancel.MinWidth = 76;
        WatchNativeWindow(dialog);
        CaptureReviewDialog(dialog);
        dialog.Loaded += delegate { clear.Focus(); };
        dialog.ShowDialog();
    }

    private string SaveChatLinks(Section section, string clear, string check)
    {
        string problem;
        string clearLink = ChatSetup.CleanLink(clear, false, out problem);
        if (problem != null) return "Clearing handwriting: " + problem;
        string checkLink = ChatSetup.CleanLink(check, true, out problem);
        if (problem != null) return "Checking solutions: " + problem;
        section.ClearChat = clearLink.Length == 0 ? null : clearLink;
        section.CheckChat = checkLink.Length == 0 ? null : checkLink;
        ScheduleSave();
        RefreshAsk();
        if (chatChanged != null) chatChanged();
        return null;
    }

    private void ChatSettings(StackPanel page)
    {
        var link = SettingGroup(page, null);
        var state = Label("", Ui.Small, Muted);
        SettingSwitch(link, "Chrome link", "Lets the Noteleaf extension in Chrome talk to this app on this PC.", chatServer != null, delegate(bool on)
        {
            try
            {
                if (on) { ChatSetup.Register(ChatHome); StartChatLink(ChatServer.DefaultName); }
                else { StopChatLink(); ChatSetup.Unregister(); }
                SaveSetting(delegate { book.ChromeLink = on; });
            }
            catch (Exception error) { ShowNotice("The Chrome link could not be changed", error.Message, "Close"); }
            if (chatChanged != null) chatChanged();
        });
        SettingRow(link, "Status", null, state);
        chatChanged = delegate
        {
            state.Text = chatServer == null ? "Off" : !chatServer.Connected ? "Waiting for Chrome" : OldExtension ? "Reload the extension in Chrome" : "Linked and ready";
        };
        chatChanged();

        var setup = SettingGroup(page, "Set up once in Chrome");
        SettingButton(setup, "1. Open the extensions page", "Paste chrome://extensions into Chrome's address bar and turn on Developer mode.", "Copy address", delegate { CopyText("chrome://extensions"); });
        SettingButton(setup, "2. Add the extension", "Press Load unpacked, paste this folder and choose it.", "Copy folder", delegate
        {
            try { ChatSetup.WriteExtension(ChatHome); CopyText(ChatSetup.ExtensionFolder(ChatHome)); }
            catch (Exception error) { ShowNotice("The extension could not be written", error.Message, "Close"); }
        });
        SettingRow(setup, "3. Sign in", "Sign in to ChatGPT or Claude in Chrome. The link then starts by itself with Chrome. There is nothing to turn on.", null);

        SettingRow(setup, "Screenshots from Chrome", "On any page in Chrome, press Alt+Shift+S or click the Noteleaf icon and Take a screenshot. Drag a box, and it goes to your open page.", null);

        var use = SettingGroup(page, "Chats");
        SettingRow(use, "Check solutions with", "Used when a section has no linked chat. It goes to the chat you used last, or a new one.", new Segmented("Check solutions with", new[] { "ChatGPT", "Claude" },
            book.ChatService == "Claude" ? 1 : 0, delegate(int index) { SaveSetting(delegate { book.ChatService = index == 1 ? "Claude" : null; }); RefreshAsk(); }) { Width = 180 });
        foreach (var item in book.Sections)
        {
            var section = item;
            SettingButton(use, section.Title, "Its chats for clearing handwriting and checking solutions.", "Chat links…", delegate { ShowChatLinks(section); });
        }
        var note = Label("Only the image and prompt you send leave this PC, through your own ChatGPT or Claude account. In Claude you press Send yourself. " +
            "ChatGPT's terms do not allow automatic use of its answers, so Clear handwriting is at your own risk.", Ui.Small, Muted, FontWeights.Normal, new Thickness(3, 10, 3, 0));
        note.TextWrapping = TextWrapping.Wrap;
        page.Children.Add(note);
    }

    private void CopyText(string text)
    {
        try { Clipboard.SetDataObject(text, true); SetStatus("Copied."); }
        catch (ExternalException) { ShowNotice("Windows clipboard is busy", "Copy this yourself:\n" + text, "Close"); }
    }
}
