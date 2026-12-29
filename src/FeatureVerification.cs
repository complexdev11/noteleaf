using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

// Tags, quick jump, the color ring and the pen's side button.
internal sealed partial class Noteleaf
{
    private void VerifyFeatures(string reportPath, List<string> report)
    {
        string folder = Path.Combine(Path.GetDirectoryName(reportPath), "features");
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, "notebook.xml");
        var sample = new Noteleaf(file) { ShowActivated = false };
        sample.Show();
        try
        {
            RunFor(200);
            var signals = sample.book.Sections[0];
            signals.Title = "Signals";
            foreach (string name in new[] { "Nyquist examples", "Sampled spectra", "Reconstruction filter" })
            {
                sample.AddNote();
                sample.titleBox.Text = name;
                sample.EndRename();
            }
            var circuits = new Section { Title = "Circuits", Pages = { new Note { Title = "RC filters" }, new Note { Title = "Op-amps" } } };
            sample.book.Sections.Add(circuits);
            sample.RebuildSections();
            sample.UpdateLayout();
            sample.VerifyTags(folder, report, signals, circuits);
            sample.VerifyQuickJump(folder, report, circuits);
            sample.VerifyPenButton(folder, report);
            sample.VerifySavePdf(folder, report, signals);
            sample.VerifyChat(folder, report, signals);
            sample.VerifySpotify(folder, report);
            Require(sample.Save(), "The notebook with tags could not be saved.");
        }
        finally { sample.Close(); }

        var reopened = new Noteleaf(file) { ShowActivated = false };
        try
        {
            var page = reopened.book.Sections[1].Pages[0];
            Require(TagsOf(page).SequenceEqual(new[] { "Exam", "week 3" }) && TagsOf(reopened.book.Sections[1].Pages[1]).Count() == 0, "Tags did not survive saving.");
            Require(reopened.book.Tools.PenButton == PenButtonAction.Select && reopened.RecentInk.SequenceEqual(new[] { "#D04461", "#1677CC", "#00AA55" }) && reopened.PensOnRing().Count == 2 && reopened.book.Tools.RingSize == 2, "The pen button or the recent colors did not survive saving.");
            string saved = File.ReadAllText(file);
            Require(!saved.Contains("<Tags />"), "Pages without tags write an empty list.");
        }
        finally { reopened.Close(); }
        report.Add("Tags, the pen button setting and recent colors were saved and read back.");
    }

    private void VerifyTags(string folder, List<string> report, Section signals, Section circuits)
    {
        Require(CleanTag("  ##Exam   one ") == "Exam one" && CleanTag(" # ") == null && CleanTag(null) == null && CleanTag(new string('a', 50)).Length == TagLength, "Tags are not cleaned.");
        Note first = signals.Pages[1], second = circuits.Pages[0];
        SetTag(first, "Exam", true);
        var shared = first.Tags;
        var copy = first.CopyForSave();
        SetTag(first, "homework", true);
        Require(copy.Tags == shared && shared.Count == 1 && first.Tags.Count == 2, "Adding a tag changed a list that a save may be reading.");
        SetTag(second, "exam", true);
        SetTag(second, "EXAM", true);
        SetTag(second, "week 3", true);
        Require(second.Tags.SequenceEqual(new[] { "Exam", "week 3" }), "A tag was repeated or changed its spelling.");
        Require(AllTags().SequenceEqual(new[] { "Exam", "homework", "week 3" }), "The list of tags is wrong.");
        Require(PageMatches(first, "homew") && PageMatches(first, "#home") && !PageMatches(first, "#nyquist") && PageMatches(first, "nyquist"), "Search does not find tags.");
        DuplicatePage(first);
        Require(HasTag(signals.Pages[2], "homework"), "A duplicated page lost its tags.");
        DeletePage(signals.Pages[2]);

        // Library filter
        ShowLibrary("All", null);
        UpdateLayout();
        Require(libraryTags.IsVisible, "The library does not offer tags.");
        FilterLibraryByTag("Exam");
        Require(LibraryNotes().SequenceEqual(new[] { first, second }), "The tag filter shows the wrong pages.");
        librarySection = circuits;
        RefreshLibrary();
        Require(LibraryNotes().SequenceEqual(new[] { second }) && !LibraryReorders, "The tag filter does not work inside a section, or allows reordering.");
        librarySection = null;
        SetTag(first, "Exam", false);
        SetTag(second, "Exam", false);
        RefreshLibrary();
        Require(libraryTag == null && LibraryNotes().Length > 2, "The library kept filtering by a tag that no longer exists.");
        SetTag(first, "Exam", true);
        second.Tags = new List<string> { "Exam", "week 3" };
        CloseLibrary();

        // The panel: type a tag, then clear one
        RebuildPageList();
        UpdateLayout();
        var row = pageList.Children.OfType<Button>().First(item => item.Tag == first);
        ShowPageTags(row, first);
        Require(popover != null && popover.IsOpen, "The tag panel did not open.");
        var input = FindPenControl<TextBox>(popover.Child, "New tag");
        input.Text = "#formula";
        PressKey(input, Key.Enter);
        Require(HasTag(first, "formula") && input.Text.Length == 0 && popover != null, "Enter did not add the tag.");
        FindPenControl<Button>(popover.Child, "formula").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Require(!HasTag(first, "formula") && FindPenControl<Button>(popover.Child, "formula") != null, "Pressing a tag did not remove it, or it left the list at once.");
        ClosePopover();
        report.Add("Tags were added, reused, searched, filtered in the library, copied with a page and removed.");
    }

    private void VerifySavePdf(string folder, List<string> report, Section section)
    {
        Func<string, Note[], string> save = (name, pages) =>
        {
            string file = Path.Combine(folder, name);
            var task = SavePdf(file, pages);
            for (int i = 0; i < 200 && !task.IsCompleted; i++) RunFor(50);
            Require(task.IsCompleted, "Saving the PDF did not finish.");
            task.GetAwaiter().GetResult();
            return System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(file));
        };
        Func<string, int> count = pdf => int.Parse(System.Text.RegularExpressions.Regex.Match(pdf, "/Type /Pages /Count ([0-9]+)").Groups[1].Value);

        // Different papers and sizes, a picture, text and a page that grows by itself
        var notes = section.Pages.Take(3).ToArray();
        OpenNote(notes[1]);
        canvas.Strokes.Add(FixtureStroke(90, 200, 260, Colors.Black));
        AddTextElement(new PageText { Text = "Section page two", X = 90, Y = 90, Width = 400, Height = 40, Layer = 5 });
        Commit();
        OpenNote(notes[2]);
        canvas.Strokes.Add(FixtureStroke(90, 200, 260, Colors.Black));
        paperOptions.Mode = SheetMode.InfiniteVertical;
        paperOptions.Template = "Dot grid";
        printSettings.Landscape = true;
        canvas.Height = 9000;
        RefreshPaper();
        Commit();
        int grown = CanvasSheets().Count;
        var before = section.Pages.Select(page => page.Content).ToArray();
        int history = undo.Count;

        Require(count(save("This page.pdf", new[] { notes[2] })) == 1 && grown > 3, "The page PDF kept the empty sheets of an endless page.");
        // An empty sheet between two used ones, an empty page, and numbers without a gap
        var gap = new Note { Title = "Gap" };
        var blank = new Note { Title = "Blank" };
        section.Pages.Add(gap);
        section.Pages.Add(blank);
        OpenNote(gap);
        Require(paperOptions.Mode == SheetMode.Continuous && cornerAddButton.Visibility == Visibility.Visible, "A page that does not grow has no plus button.");
        printSettings.PageNumbers = true;
        RefreshPaper();
        Commit();
        int sheets = CanvasSheets().Count, steps = undo.Count;
        cornerAddButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        RunFor(100);
        Require(CanvasSheets().Count == sheets + 1 && undo.Count == steps + 1, "The plus button did not add one sheet that can be undone.");
        double newTop = canvas.TranslatePoint(new Point(0, CanvasSheets().Sheet(sheets).Top), scroller).Y;
        Require(newTop >= 0 && newTop < scroller.ViewportHeight * .8, "The new sheet is not in view.");
        while (CanvasSheets().Count < 3) AddFromCorner();
        double third = CanvasSheets().Sheet(2).Top + 80;
        canvas.Strokes.Add(FixtureStroke(90, 200, 260, Colors.Black));
        canvas.Strokes.Add(FixtureStroke(90, third, 260, Colors.Black));
        Commit();
        string gapPdf = save("Gap.pdf", new[] { gap });
        Require(count(gapPdf) == 2 && PdfNumbers(Path.Combine(folder, "Gap.pdf")).SequenceEqual(new[] { "1", "2" }), "The empty sheet in the middle was kept or left a gap in the numbers.");
        Require(count(save("Gap and blank.pdf", new[] { gap, blank })) == 2, "A page without content was saved.");
        Require(!HasMarks(blank.Content) && section.Pages.Contains(blank), "The empty page was not kept in the notebook.");
        foreach (bool dark in new[] { false, true })
        {
            UseAppearance(dark ? "Dark" : "Light");
            scroller.ScrollToEnd();
            RunFor(200);
            var corner = cornerAddButton.TranslatePoint(new Point(cornerAddButton.ActualWidth, 0), canvas);
            Require(corner.Y >= canvas.ActualHeight, "The plus button covers the paper.");
            SavePng(Render((FrameworkElement)Content, 1), Path.Combine(folder, "Plus button" + (dark ? " dark.png" : " light.png")));
        }
        // The gap between pages: drawn in the workspace's color under the ink, for both kinds of stacked pages
        var across = FixtureStroke(90, CanvasSheets().Sheet(1).Top, 260, Colors.Black);
        canvas.Strokes.Add(across);
        Commit();
        foreach (bool dark in new[] { false, true })
            foreach (bool endless in new[] { false, true })
            {
                paperOptions.Mode = endless ? SheetMode.InfiniteVertical : SheetMode.Continuous;
                RefreshPaper();
                UseAppearance(dark ? "Dark" : "Light");
                double edge = CanvasSheets().Sheet(1).Top;
                scroller.ScrollToVerticalOffset((edge - 300) * pageScale.ScaleX);
                RunFor(200);
                var root = (FrameworkElement)Content;
                var picture = Render(root, 1);
                Func<double, Color> at = y =>
                {
                    var point = canvas.TranslatePoint(new Point(500, y), root);
                    var pixel = new byte[4];
                    new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0).CopyPixels(new Int32Rect((int)point.X, (int)point.Y, 1, 1), pixel, 4, 0);
                    return Color.FromRgb(pixel[2], pixel[1], pixel[0]);
                };
                Func<Color, Color, bool> same = (a, b) => Math.Abs(a.R - b.R) < 4 && Math.Abs(a.G - b.G) < 4 && Math.Abs(a.B - b.B) < 4;
                Require(same(at(edge), Workspace.Color) && same(at(edge - 3), Workspace.Color) && same(at(edge + 3), Workspace.Color), "There is no gap between the pages.");
                Require(!same(at(edge - 12), Workspace.Color) && !same(at(edge + 12), Workspace.Color), "The gap is too large.");
                SavePng(picture, Path.Combine(folder, "Page gap" + (endless ? " endless" : "") + (dark ? " dark.png" : " light.png")));
            }
        paperOptions.Mode = SheetMode.Continuous;
        canvas.Strokes.RemoveAt(canvas.Strokes.Count - 1);
        RefreshPaper();
        Commit();
        var review = new ExportReview(this);
        try
        {
            review.SetPreviewOptions(DocumentExportKind.Pdf, 0, 1, false, 0);
            Require(review.Ready && review.PdfSheets.SequenceEqual(new[] { 0, 2 }), "The export window keeps the empty sheet.");
        }
        finally { review.Window.Close(); }
        paperOptions.Mode = SheetMode.InfiniteVertical;
        RefreshPaper();
        Require(cornerAddButton.Visibility == Visibility.Collapsed, "An endless page shows the plus button.");
        paperOptions.Mode = SheetMode.Continuous;
        RefreshPaper();
        OpenNote(notes[2]);
        Require(cornerAddButton.Visibility == Visibility.Collapsed, "An endless page shows the plus button after opening.");
        OpenNote(blank);
        paperOptions.Mode = SheetMode.Fixed;
        RefreshPaper();
        int inSection = activeSection.Pages.Count;
        cornerAddButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        EndRename();
        Require(CanvasSheets().Count >= 1 && activeSection.Pages.Count == inSection + 1 && current != blank, "The plus button on a fixed page did not add a page to the section.");
        var extra = current;
        OpenNote(notes[2]);
        section.Pages.Remove(extra);
        section.Pages.Remove(gap);
        section.Pages.Remove(blank);
        RebuildPageList();

        int each = notes.Sum(page => count(save("Single.pdf", new[] { page })));
        string whole = save("Whole section.pdf", notes);
        Require(count(whole) == each && each >= 3, "The section PDF does not hold every page.");
        Require(whole.Contains("/MediaBox [0 0 595.") && whole.Contains("/MediaBox [0 0 841."), "Pages lost their own sheet size in the section PDF.");
        Require(section.Pages.Select(page => page.Content).SequenceEqual(before) && undo.Count == history && current == notes[2], "Saving a PDF changed the notebook.");
        var refused = false;
        try { SavePdf(dataFile, notes); } catch (IOException) { refused = true; }
        Require(refused, "A PDF could replace the notebook file.");

        foreach (bool focus in new[] { false, true })
        {
            if (focus != focusView) ToggleFocusView();
            ShowSavePdf();
            Require(popover != null && popover.PlacementTarget == (focus ? (UIElement)focusButton : exportButton), "Ctrl+S did not open the PDF menu.");
            var rows = ((StackPanel)((Border)popover.Child).Child).Children.OfType<Button>().ToArray();
            Require(rows.Length == 3 && System.Windows.Automation.AutomationProperties.GetName(rows[1]).Contains(section.Title), "The PDF menu does not offer the page and the section.");
            ClosePopover();
        }
        ToggleFocusView();
        foreach (bool dark in new[] { false, true })
        {
            UseAppearance(dark ? "Dark" : "Light");
            ShowSavePdf();
            SavePopover(this, Path.Combine(folder, "Save as PDF" + (dark ? " dark.png" : " light.png")));
        }
        ShowLibrary("All", null);
        ShowSavePdf();
        Require(popover == null, "The PDF menu opened over the library.");
        CloseLibrary();
        report.Add("Ctrl+S saved the page and the whole section as PDF, kept each page's sheet size, left out empty sheets and pages, numbered the rest without gaps, added sheets with the plus button and did not change the notebook.");
    }

    // The panel only, with made-up music. The real app on this PC is left alone.
    private void VerifySpotify(string folder, List<string> report)
    {
        Require(!book.SpotifyControls && spotify == null && spotifyRow.Visibility == Visibility.Collapsed && spotifyFooter.Visibility == Visibility.Collapsed, "The Spotify controls are on without being asked.");
        book.SpotifyControls = true;
        PlaceSpotify();
        UpdateLayout();
        Require(spotifyCard.IsVisible && spotify == null, "The Spotify panel did not appear in the sidebar.");
        Func<string, Button> find = name => FindPenControl<Button>(spotifyCard, name);
        double height = spotifyRow.ActualHeight;
        Require(!find("Play").IsEnabled && !find("Next track").IsEnabled, "Buttons work while Spotify is closed.");
        SavePng(Render((FrameworkElement)Content, 1), Path.Combine(folder, "Spotify closed.png"));
        var art = new DrawingVisual();
        using (var draw = art.RenderOpen()) { draw.DrawRectangle(Brushes.SteelBlue, null, new Rect(0, 0, 88, 88)); draw.DrawEllipse(Brushes.Gold, null, new Point(44, 44), 24, 24); }
        var cover = new RenderTargetBitmap(88, 88, 96, 96, PixelFormats.Pbgra32);
        cover.Render(art);
        cover.Freeze();
        ShowSpotify(new SpotifyState { Running = true, Connected = true, Playing = true, CanSkip = true, CanGoBack = true, CanShuffle = true, CanRepeat = true, Shuffle = true, Repeat = 2,
            HasVolume = true, Volume = .35, Title = "A long track name that does not fit here", Artist = "Test Artist", Art = cover });
        UpdateLayout();
        Require(find("Pause").IsEnabled && find("Shuffle is on") != null && find("Repeating this track") != null && FindPenControl<Slider>(spotifyCard, "Spotify volume").Value == 35, "The panel does not show what Spotify does.");
        Require(Math.Abs(spotifyRow.ActualHeight - height) < .5, "The panel changes its height with the music.");
        foreach (bool dark in new[] { false, true })
        {
            string theme = dark ? " dark.png" : " light.png";
            UseAppearance(dark ? "Dark" : "Light");
            RunFor(120);
            SavePng(Render((FrameworkElement)Content, 1), Path.Combine(folder, "Spotify" + theme));
            ToggleSidebar();
            RunFor(350);
            Require(spotifyFooter.IsVisible, "The panel cannot be reached without the sidebar.");
            ShowSpotifyPopover();
            Require(popover != null && FindPenControl<Button>(popover.Child, "Pause") != null, "The Spotify panel did not open from the bottom.");
            SavePopover(this, Path.Combine(folder, "Spotify popover" + theme));
            ClosePopover();
            ToggleSidebar();
            RunFor(350);
        }
        foreach (var place in new UIElement[] { spotifyRow, spotifyCard, find("Pause"), FindPenControl<Slider>(spotifyCard, "Spotify volume") })
        {
            RightClick(place);
            Require(popover == null, "Right-clicking the Spotify player opens the sidebar's menu.");
        }
        Require(spotifyRow.InputHitTest(new Point(3, 3)) != null, "Right-clicks beside the player's buttons reach the sidebar.");
        RightClick(pagesCaption);
        Require(popover != null, "The sidebar lost its right-click menu.");
        ClosePopover();
        ShowSpotifyQueue();
        Require(popover != null && FindPenControl<Button>(popover.Child, "Connect Spotify…") != null, "The queue does not explain how to connect.");
        ClosePopover();
        var queue = new List<SpotifySong>();
        for (int i = 1; i <= 9; i++) queue.Add(new SpotifySong { Uri = "q" + i, Title = "Waiting song " + i, Artist = "Test Artist", Cover = i % 3 == 0 ? null : "cover" });
        string searched = null, added = null, problem = null;
        int adds = 0, plays = 0, playedPlace = -2;
        string played = null;
        Action<string> started = null;
        var source = new SongSource
        {
            Queue = done => done(new SpotifySongs { Songs = new List<SpotifySong>(queue) }),
            Search = delegate(string words, Action<SpotifySongs> done)
            {
                searched = words;
                var songs = new SpotifySongs();
                for (int i = 1; i <= 6 && words != "nothing"; i++) songs.Songs.Add(new SpotifySong { Uri = "s" + i, Title = "Found " + words + " " + i + (i == 2 ? " with a very long name that cannot fit in one line" : ""), Artist = "Another Artist", Cover = "cover" });
                done(songs);
            },
            Add = delegate(string uri, Action<string> done) { added = uri; adds++; done(problem); },
            Play = delegate(string uri, int place, Action<string> done) { played = uri; playedPlace = place; plays++; started = done; },
            Cover = delegate(string address, Action<BitmapSource> done) { if (address != null) done(cover); }
        };
        foreach (bool dark in new[] { false, true })
        {
            string theme = dark ? " dark.png" : " light.png";
            UseAppearance(dark ? "Dark" : "Light");
            RunFor(100);
            ShowSpotifyQueue(spotifyCard.QueueButton, source);
            // Other test windows that take the focus must not close it.
            popover.StaysOpen = true;
            RunFor(120);
            Require(FindPenControl<Button>(popover.Child, "Play Waiting song 1, Test Artist") != null, "The queue is not shown.");
            SavePopover(this, Path.Combine(folder, "Spotify queue" + theme));
            // The picture closes the panel.
            ShowSpotifyQueue(spotifyCard.QueueButton, source);
            popover.StaysOpen = true;
            RunFor(60);
            plays = 0;
            Click(FindPenControl<Button>(popover.Child, "Play Waiting song 3, Test Artist"));
            Click(FindPenControl<Button>(popover.Child, "Play Waiting song 4, Test Artist"));
            Require(plays == 1 && played == "q3" && playedPlace == 2, "Pressing a queued song does not play it once.");
            started(null);
            RunFor(60);
            Require(FindPenControl<Button>(popover.Child, "Add Waiting song 1, Test Artist") == null, "Songs that wait already offer to be added.");
            var box = FindPenControl<TextBox>(popover.Child, "Search Spotify");
            Require(box != null, "The search box is missing.");
            double tall = ((FrameworkElement)popover.Child).ActualHeight;
            searched = null;
            box.Text = "b";
            box.Text = "bl";
            box.Text = "blue";
            Require(searched == null, "Every letter is searched at once.");
            RunFor(500);
            Require(searched == "blue", "The search did not start by itself.");
            Require(popover != null, "The queue panel closed while searching.");
            var row = FindPenControl<Button>(popover.Child, "Add Found blue 1, Another Artist");
            Require(row != null, "The found song is not in the list.");
            adds = 0;
            problem = "Play something in Spotify first.";
            Click(row);
            RunFor(60);
            problem = null;
            Click(row);
            RunFor(60);
            Click(row);
            RunFor(60);
            Require(added == "s1" && adds == 2 && plays == 1, "A song is not added exactly once, cannot be tried again after a problem, or plays when it is added.");
            Click(FindPenControl<Button>(popover.Child, "Play Found blue 2 with a very long name that cannot fit in one line, Another Artist"));
            started(null);
            RunFor(60);
            Require(plays == 2 && played == "s2" && playedPlace == -1 && adds == 2, "Pressing a found song does not play it.");
            Require(Math.Abs(((FrameworkElement)popover.Child).ActualHeight - tall) < .5, "The queue panel changes its height.");
            box.Text = "nothing";
            RunFor(500);
            Require(FindPenControl<Button>(popover.Child, "Add Found blue 1, Another Artist") == null, "Old results stayed.");
            box.Text = "";
            RunFor(60);
            Require(FindPenControl<Button>(popover.Child, "Play Waiting song 1, Test Artist") != null, "The queue did not come back after the search.");
            box.Text = "blue";
            RunFor(500);
            Click(FindPenControl<Button>(popover.Child, "Add Found blue 1, Another Artist"));
            RunFor(60);
            SavePopover(this, Path.Combine(folder, "Spotify search" + theme));
            ClosePopover();
        }
        report.Add("The Spotify queue panel shows what is next, searches after a short pause, plays a pressed song once, and adds a song once with its plus.");
        foreach (bool dark in new[] { false, true })
        {
            UseAppearance(dark ? "Dark" : "Light");
            verificationPreviewFolder = Path.Combine(folder, dark ? "spotify settings dark" : "spotify settings light");
            Directory.CreateDirectory(verificationPreviewFolder);
            ShowSettings("Spotify");
            ShowSettings("General");
            verificationPreviewFolder = null;
        }
        Require(spotifyAccount == null && !File.Exists(Path.Combine(ChatHome, "spotify.json")), "Looking at the Spotify page started a connection.");
        Require(SpotifyAccount.IsClientId("0123456789abcdef0123456789ABCDEF") && !SpotifyAccount.IsClientId("0123") && !SpotifyAccount.IsClientId(new string('z', 32)), "Client IDs are not checked.");
        SetSpotifyControls(false);
        Require(spotify == null && !spotifyRow.IsVisible && !spotifyFooter.IsVisible, "The Spotify controls did not turn off.");
        report.Add("The Spotify panel is off at first, shows the track, shuffle, repeat and volume, keeps its height, and opens from the bottom without the sidebar.");
    }

    // The page numbers printed in a PDF. Its text is compressed.
    private static string[] PdfNumbers(string file)
    {
        byte[] bytes = File.ReadAllBytes(file);
        string text = System.Text.Encoding.GetEncoding(28591).GetString(bytes);
        var found = new List<string>();
        foreach (System.Text.RegularExpressions.Match part in System.Text.RegularExpressions.Regex.Matches(text, "/FlateDecode /Length ([0-9]+) >>\nstream\n"))
        {
            // Two bytes of header come before the packed data.
            using (var packed = new MemoryStream(bytes, part.Index + part.Length + 2, int.Parse(part.Groups[1].Value) - 2))
            using (var plain = new StreamReader(new System.IO.Compression.DeflateStream(packed, System.IO.Compression.CompressionMode.Decompress)))
                foreach (System.Text.RegularExpressions.Match number in System.Text.RegularExpressions.Regex.Matches(plain.ReadToEnd(), @"\(([0-9]+)\) Tj"))
                    found.Add(number.Groups[1].Value);
        }
        return found.ToArray();
    }

    private FrameworkElement FullRingForCheck()
    {
        var picture = new ColorRing { Choices = RingChoices() };
        var frame = new Border { Background = Workspace, Padding = new Thickness(30), Child = picture };
        frame.Measure(new Size(400, 400));
        frame.Arrange(new Rect(frame.DesiredSize));
        frame.UpdateLayout();
        return frame;
    }

    private static void PressKey(UIElement target, Key key)
    {
        target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(target), Environment.TickCount, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
    }

    private void VerifyQuickJump(string folder, List<string> report, Section circuits)
    {
        ShowQuickJump();
        UpdateLayout();
        Require(JumpOpen && jumpFound.Count > 3 && jumpFound.All(entry => entry.Rank < 0) && jumpFound.All(entry => entry.Title != DisplayTitle(current)), "Quick jump does not start with recent pages.");
        Func<string, string> top = text => { jumpBox.Text = text; return jumpFound.Count == 0 ? null : jumpFound[0].Title; };
        Require(top("op") == "Op-amps" && top("filt rc") == "RC filters" && top("circ") == "Circuits" && top("#ex") == "#Exam" && top("erase") == "Eraser",
            "Quick jump ranks the wrong result first.");
        top("filter");
        Require(jumpFound.Count(entry => entry.Icon == PageIcon) == 2, "Quick jump missed a page.");
        top("week 3");
        Require(jumpFound.Any(entry => entry.Title == "RC filters") && jumpFound.Any(entry => entry.Title == "#week 3"), "Quick jump does not find a page by its tag.");
        Require(top("zzzz") == null && jumpList.Children.Count == 1, "Quick jump does not say that nothing matched.");
        HandleJumpKey(Key.Enter, ModifierKeys.None);
        Require(JumpOpen, "Enter without a result closed quick jump.");
        top("filter");
        HandleJumpKey(Key.Down, ModifierKeys.None);
        HandleJumpKey(Key.Up, ModifierKeys.None);
        HandleJumpKey(Key.Up, ModifierKeys.None);
        Require(jumpIndex == jumpFound.Count - 1, "The arrow keys do not wrap around the results.");
        top("rc filters");
        HandleJumpKey(Key.Enter, ModifierKeys.None);
        Require(!JumpOpen && current == circuits.Pages[0] && activeSection == circuits, "Quick jump did not open the page.");
        Action<string> run = text => { ShowQuickJump(); jumpBox.Text = text; HandleJumpKey(Key.Enter, ModifierKeys.None); };
        run("eraser");
        Require(tool == "Eraser", "Quick jump did not run a command.");
        run("#exam");
        Require(LibraryOpen && libraryTag == "Exam", "Quick jump did not open a tag.");
        run("select");
        Require(!LibraryOpen && tool == "Lasso", "A page command did not leave the library.");
        SetTool("Pen");
        ShowQuickJump();
        HandleJumpKey(Key.Escape, ModifierKeys.None);
        Require(!JumpOpen && current == circuits.Pages[0], "Escape did not close quick jump.");
        report.Add("Quick jump ranked pages, sections, tags and commands, moved with the arrow keys, and opened or ran the chosen one.");
    }

    private void VerifyPenButton(string folder, List<string> report)
    {
        book.Tools.PenButton = PenButtonAction.Ring;
        ChoosePenForCheck();
        var middle = new Point(scroller.ActualWidth / 2, scroller.ActualHeight / 2);
        Func<double, double, Point> toward = (angle, distance) => middle + new Vector(Math.Cos(angle * Math.PI / 180), Math.Sin(angle * Math.PI / 180)) * distance;
        int ink = canvas.Strokes.Count, history = undo.Count;

        // Hold, move to a color, let go
        PressPenButton(middle);
        Require(RingOpen && ring.Choices.Count(choice => choice.Pen != null) == Math.Min(RingPens, book.Tools.Pens.Count(item => item.Favorite)) &&
            ring.Choices.Count(choice => choice.Color != null) == RingColors, "The ring does not show the pinned pens and recent colors.");
        for (int i = 0; i < ring.Choices.Count; i++)
        {
            MoveOnRing(toward(ring.Choices[i].Angle, 200));
            Require(ring.Hovered == ring.Choices[i], "The ring points at the wrong choice.");
        }
        var color = ring.Choices.First(choice => choice.Color != null && !choice.Selected);
        ReleasePenButton(toward(color.Angle, 90));
        Require(!RingOpen && InkHex(ActivePreset.Color) == color.Color && canvas.DefaultDrawingAttributes.Color == PenStyles.Attributes(ActivePreset, paperTone).Color, "The ring did not change the ink color.");

        // Hold, move to a pen, let go
        PressPenButton(middle);
        var pen = ring.Choices.First(choice => choice.Pen != null && !choice.Selected);
        ReleasePenButton(toward(pen.Angle, 60));
        Require(!RingOpen && ActivePreset == pen.Pen && tool == "Pen", "The ring did not choose the pen.");

        // Back to the middle: nothing changes. A click without moving keeps the ring open.
        PressPenButton(middle);
        MoveOnRing(toward(90, 100));
        ReleasePenButton(middle);
        Require(!RingOpen && ActivePreset == pen.Pen, "Letting go in the middle still chose something.");
        PressPenButton(middle);
        ReleasePenButton(middle);
        Require(RingOpen, "A short click did not keep the ring open.");
        MoveOnRing(toward(90, 300));
        Require(ring.Hovered == null, "An open ring reacts far outside its edge.");
        HandleRingKey(Key.Escape);
        Require(!RingOpen, "Escape did not close the ring.");

        // Keys, corners
        ShowColorRingFromKeys();
        HandleRingKey(Key.Right);
        var keyed = ring.Hovered;
        HandleRingKey(Key.Enter);
        Require(!RingOpen && keyed != null && (keyed.Pen == null ? InkHex(ActivePreset.Color) == keyed.Color : ActivePreset == keyed.Pen), "The arrow keys did not choose from the ring.");
        PressPenButton(new Point(3, 3));
        Require(Canvas.GetLeft(ring) >= 0 && Canvas.GetTop(ring) >= 0, "The ring left the window at the corner.");
        CloseColorRing();
        penButtonDown = false;

        // During a stroke
        ChoosePenForCheck();
        BeginInkTrack(new Point(200, 200));
        Require(!PressPenButton(middle) && !RingOpen, "The side button interrupted a stroke.");
        ClearShiftLine();
        Require(canvas.Strokes.Count == ink && undo.Count == history, "Using the ring changed the page.");

        // The other actions
        book.Tools.PenButton = PenButtonAction.Eraser;
        PressPenButton(middle);
        Require(tool == "Eraser", "The side button did not choose the eraser.");
        RunFor(330);
        ReleasePenButton(middle);
        RunFor(60);
        Require(tool == "Pen", "Letting go of the side button did not bring the pen back.");
        PressPenButton(middle);
        ReleasePenButton(middle);
        RunFor(60);
        Require(tool == "Eraser", "A short click did not keep the eraser.");
        PressPenButton(middle);
        ReleasePenButton(middle);
        RunFor(60);
        Require(tool == "Pen", "A second click did not bring the pen back.");
        book.Tools.PenButton = PenButtonAction.Undo;
        canvas.Strokes.Add(FixtureStroke(80, 200, 200, Colors.Black));
        Commit();
        PressPenButton(middle);
        ReleasePenButton(middle);
        Require(canvas.Strokes.Count == ink, "The side button did not undo.");
        book.Tools.PenButton = PenButtonAction.Nothing;
        Require(!PressPenButton(middle) && !RingOpen && tool == "Pen", "The side button did something while it is set to nothing.");
        book.Tools.PenButton = PenButtonAction.Select;
        PressPenButton(middle);
        ReleasePenButton(middle);
        Require(tool == "Lasso", "The side button did not choose Select.");
        PressPenButton(middle);
        ReleasePenButton(middle);
        Require(tool == "Pen", "The side button did not return from Select.");

        // A new color takes one place and the rest stay
        var before = RecentInk;
        RememberInk("#123456");
        var after = RecentInk;
        Require(after.Contains("#123456") && Enumerable.Range(0, RingColors).Count(i => before[i] != after[i]) == 1, "A new color moved the others.");
        RememberInk("#123456");
        Require(RecentInk.SequenceEqual(after), "A known color was added twice.");
        // Tools on the ring
        foreach (string wanted in new[] { "Eraser", "Lasso" })
        {
            OpenColorRing(middle, true);
            MoveOnRing(toward(wanted == "Eraser" ? 180 : 0, 90));
            ChooseOnRing();
            Require(tool == wanted && !RingOpen && RingChoices().Count(choice => choice.Color == null && choice.Selected) == 1, "The ring did not choose " + wanted + ".");
        }
        book.Tools.RingHidesEraser = true;
        Require(RingChoices().Count(choice => choice.Tool != null) == 1, "The eraser could not be taken off the ring.");
        book.Tools.RingHidesEraser = false;
        SetTool("Pen");
        foreach (var item in book.Tools.Pens) SetRingPen(item, true);
        var full = RingChoices();
        Require(full.Count == RingPens + RingColors + 2 && full.All(first => full.All(second => first == second || Math.Abs(Math.IEEERemainder(first.Angle - second.Angle, 360)) > 25)), "A full ring is too crowded.");
        SavePng(Render(FullRingForCheck(), 2), Path.Combine(folder, "Full ring.png"));
        // Customized ring
        SetRingColors(new[] { "#D04461", "#1677CC", "#D04461", "#00AA55" });
        Require(RecentInk.SequenceEqual(new[] { "#D04461", "#1677CC", "#00AA55" }), "The chosen ring colors are wrong.");
        RememberInk("#ABCDEF");
        Require(RecentInk.Count == 3, "A pen color replaced a color chosen by hand.");
        foreach (var item in PensOnRing()) SetRingPen(item, false);
        Require(PensOnRing().Count == 0 && RingChoices().Count(choice => choice.Tool == null) == 3, "Pens could not be taken out of the ring.");
        foreach (var item in book.Tools.Pens) SetRingPen(item, true);
        Require(PensOnRing().Count == Math.Min(RingPens, book.Tools.Pens.Count), "Pens could not be put into the ring, or it took too many.");
        foreach (var item in PensOnRing().Skip(2)) SetRingPen(item, false);
        foreach (int size in new[] { 0, 1, 2 })
        {
            book.Tools.RingSize = size;
            OpenColorRing(middle, true);
            Require(Math.Abs(ring.Width - ColorRing.Size * RingScales[size]) < .1, "The ring has the wrong size.");
            foreach (var choice in ring.Choices)
            {
                MoveOnRing(toward(choice.Angle, ColorRing.Orbit * RingScales[size]));
                Require(ring.Hovered == choice, "The ring points at the wrong choice at another size.");
            }
            CloseColorRing();
        }
        // The settings page itself
        var settings = new StackPanel();
        RingSettings(settings);
        settings.Measure(new Size(560, 2000));
        settings.Arrange(new Rect(0, 0, 560, 2000));
        settings.UpdateLayout();
        Click(FindPenControl<Button>(settings, "Move color right"));
        Require(RecentInk.SequenceEqual(new[] { "#1677CC", "#D04461", "#00AA55" }), "The settings page did not move a color.");
        Click(FindPenControl<Button>(settings, "Remove color"));
        Require(RecentInk.SequenceEqual(new[] { "#1677CC", "#00AA55" }), "The settings page did not remove the selected color.");
        Action<string, bool> flip = (name, on) =>
        {
            var toggle = FindPenControl<CheckBox>(settings, name);
            toggle.IsChecked = on;
            toggle.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            settings.UpdateLayout();
        };
        flip("Add new pen colors", true);
        Require(!book.Tools.RingKeepsColors && RecentInk.Count == RingColors, "The ring does not take new pen colors again.");
        var kept = PensOnRing();
        flip(kept[0].Name, false);
        Require(PensOnRing().Count == 1 && !PensOnRing().Contains(kept[0]), "The settings page did not take a pen out.");
        flip(kept[0].Name, true);
        flip("Same pens as the toolbar", true);
        Require(!book.Tools.RingPensChosen && PensOnRing().All(item => item.Favorite), "The ring does not follow the toolbar pens again.");
        flip("Same pens as the toolbar", false);
        foreach (var item in PensOnRing().Skip(2)) SetRingPen(item, false);
        SetRingColors(new[] { "#D04461", "#1677CC", "#00AA55" });
        report.Add("The ring kept chosen colors and pens, and worked at all three sizes.");
        report.Add("The color ring chose pens and colors by holding, clicking and keys, stayed inside the window and never opened during a stroke. Eraser, Undo, Select and Nothing worked.");

        foreach (bool dark in new[] { false, true })
        {
            UseAppearance(dark ? "Dark" : "Light");
            string theme = dark ? " dark.png" : " light.png";
            Action<string> shoot = name => { RunFor(150); SavePng(Render((FrameworkElement)Content, 1), Path.Combine(folder, name + theme)); };
            OpenColorRing(middle, true);
            MoveOnRing(toward(75, 90));
            shoot("Color ring");
            CloseColorRing();
            ShowQuickJump();
            shoot("Quick jump");
            jumpBox.Text = "fi";
            shoot("Quick jump typed");
            CloseQuickJump();
            ShowLibrary("All", null);
            shoot("Library tags");
            book.LibraryAsList = true;
            RefreshLibrary();
            shoot("Library tags list");
            book.LibraryAsList = false;
            CloseLibrary();
            var tagged = pageList.Children.OfType<Button>().First();
            ShowPageTags(tagged, (Note)tagged.Tag);
            SavePopover(this, Path.Combine(folder, "Tags" + theme));
            verificationPreviewFolder = Path.Combine(folder, dark ? "dark" : "light");
            Directory.CreateDirectory(verificationPreviewFolder);
            ShowSettings("Tablet and pen");
            ShowSettings("Shortcuts");
            ShowSettings("Color ring");
            verificationPreviewFolder = null;
        }
    }
}
