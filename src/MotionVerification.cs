using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

internal sealed partial class Noteleaf
{
    private static void RunFor(int milliseconds)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(milliseconds) };
        timer.Tick += delegate { timer.Stop(); frame.Continue = false; };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }

    private static bool AtRest(GliderHost glider, Control item)
    {
        var place = item.TranslatePoint(new Point(), glider);
        var now = glider.Now;
        return glider.Target == item && Math.Abs(now.X - place.X) < .6 && Math.Abs(now.Y - place.Y) < .6 &&
            Math.Abs(now.Width - item.ActualWidth) < .6 && Math.Abs(now.Height - item.ActualHeight) < .6;
    }

    private BitmapSource ToolbarPicture()
    {
        var at = toolbar.TranslatePoint(new Point(), (UIElement)Content);
        return new CroppedBitmap(Render((FrameworkElement)Content, 1), new Int32Rect((int)at.X, (int)at.Y, (int)toolbar.ActualWidth, (int)toolbar.ActualHeight));
    }

    private void VerifyGliders(string folder)
    {
        Require(Math.Abs(Snap.Ease(0)) < 1e-9 && Math.Abs(Snap.Ease(1) - 1) < 1e-9 && Snap.Ease(.5) > 1 && Snap.Ease(.5) < 1.05, "The spring does not start, pass its goal slightly and end at rest.");
        SetTool("Lasso");
        RunFor(500);
        Require(AtRest(toolGlider, toolButtons["Lasso"]), "The toolbar highlight is not on the lasso.");
        // A strip of moments: the lasso, then the way to a colored pen
        var pen = penButtons.Keys.Last();
        var frames = new List<BitmapSource> { ToolbarPicture() };
        ChangePen(book.Tools.Pens.IndexOf(pen));
        bool moved = false;
        for (int i = 0; i < 7; i++)
        {
            RunFor(i == 6 ? 400 : 25);
            moved |= toolGlider.Now.X > toolGlider.Goal.X - 200 && Math.Abs(toolGlider.Now.X - toolGlider.Goal.X) > 2;
            frames.Add(ToolbarPicture());
        }
        Require(moved, "The toolbar highlight jumped instead of gliding.");
        Require(AtRest(toolGlider, penButtons[pen]), "The toolbar highlight did not come to rest on the pen.");
        var strip = new DrawingVisual();
        double high = toolbar.ActualHeight + 14;
        using (var draw = strip.RenderOpen())
        {
            draw.DrawRectangle(Workspace, null, new Rect(0, 0, toolbar.ActualWidth, high * frames.Count));
            for (int i = 0; i < frames.Count; i++) draw.DrawImage(frames[i], new Rect(0, i * high + 7, toolbar.ActualWidth, toolbar.ActualHeight));
        }
        SavePng(RenderVisual(strip, new Size(toolbar.ActualWidth, high * frames.Count), 1), Path.Combine(folder, "Tool change.png"));

        toolbarDrag.Begin(toolbarItems.Children.IndexOf(penButtons[pen]));
        toolbarDrag.MoveTo(new Point(-120, 0));
        Require(penButtons[pen].Background == AccentLight, "A dragged pen lost its highlight.");
        toolbarDrag.Drop(new Point(-120, 0));
        RunFor(500);
        Require(AtRest(toolGlider, penButtons[pen]) && penButtons[pen].Background == Brushes.Transparent, "The highlight did not follow the reordered pen.");

        AddNote();
        EndRename();
        RunFor(500);
        Require(AtRest(pageGlider, pageList.Children.OfType<Button>().Single(row => row.Tag == current)), "The page highlight is not on the new page.");
        DeletePage(current);
        RunFor(500);
        Require(AtRest(pageGlider, pageList.Children.OfType<Button>().Single(row => row.Tag == current)) &&
            AtRest(sectionGlider, sectionList.Children.OfType<Button>().Single(row => row.Tag == activeSection)), "A sidebar highlight is not on the open page or section.");
    }

    private void VerifyConnected(string folder)
    {
        // A spring that is sent back while it is fast must first keep going, not turn on the spot.
        var ball = new TranslateTransform();
        Animate(ball, TranslateTransform.XProperty, 0, 100, Ui.Snap, Snap);
        RunFor(60);
        double at = ball.X, speed = NoteleafMotion.Mover.Speed(ball, TranslateTransform.XProperty);
        Require(at > 5 && at < 100 && speed > 100, "The spring is not moving.");
        Animate(ball, TranslateTransform.XProperty, ball.X, 0, Ui.Snap, Snap);
        RunFor(12);
        Require(ball.X > at - 12 && NoteleafMotion.Mover.Speed(ball, TranslateTransform.XProperty) < speed, "An interrupted spring jumped.");
        RunFor(500);
        Require(ball.X == 0, "The spring did not settle where it was sent.");
        int ended = 0;
        Animate(ball, TranslateTransform.XProperty, 0, 50, 80, null, delegate { ended += 100; });
        Animate(ball, TranslateTransform.XProperty, ball.X, 20, 80, null, delegate { ended++; });
        RunFor(260);
        Require(ended == 1 && ball.X == 20, "A replaced movement still finished, or its follower did not.");

        QueueThumbnail();
        RunFor(2200);
        var home = current;
        Func<bool> quiet = () => flight == null && flightLayer.Children.Count == 0 && ((UIElement)scroller.Content).Opacity == 1;
        ToggleLibrary();
        Require(flight != null, "The page did not fly to the library.");
        var landing = flight.Landing;
        RunFor(80);
        double half = flight.Now.Width;
        ToggleLibrary();
        RunFor(12);
        Require(!libraryOpen && landing.Opacity == 1 && flight != null && Math.Abs(flight.Now.Width - half) < 160, "Turning around in mid-flight jumped.");
        RunFor(600);
        Require(quiet() && library.Visibility == Visibility.Collapsed, "A flight left something behind.");
        ToggleLibrary();
        RunFor(700);
        Require(quiet() && landing.Opacity == 1 && ThumbIn(LibraryItemOf(home)).Opacity == 1, "The page did not land on its card.");
        OpenFromLibrary(home);
        Require(!libraryOpen && flight != null, "The page did not fly out of the library.");
        RunFor(40);
        SettleMotion();
        Require(quiet(), "The pen had to wait for a movement.");
        RunFor(500);
        for (int i = 0; i < 6; i++) { ToggleLibrary(); RunFor(25); }
        // The other test groups can slow this one down.
        for (int i = 0; i < 30 && (i < 5 || NoteleafMotion.Mover.Active > 0); i++) RunFor(100);
        Require(quiet() && !libraryOpen && NoteleafMotion.Mover.Active == 0, "Rapid presses left the library in between, or something still moving: open " + libraryOpen + ", flight " + (flight != null) + ", page " + ((UIElement)scroller.Content).Opacity + ", moving " + NoteleafMotion.Mover.Active);

        // With motion off, everything is in place at once.
        motionForced = false;
        motionSuppressed = true;
        ToggleLibrary();
        bool still = libraryOpen && flight == null && NoteleafMotion.Mover.Active == 0;
        ToggleLibrary();
        Require(still && quiet() && !libraryOpen && NoteleafMotion.Mover.Active == 0, "Something moved although motion is off.");
        motionForced = true;
        motionSuppressed = false;
    }

    private void VerifySwell()
    {
        while (activeSection.Pages.Count < 4) { AddNote(); EndRename(); }
        OpenNote(activeSection.Pages[0]);
        RunFor(900);
        Func<List<Button>> pageRows = () => pageList.Children.OfType<Button>().ToList();
        var rows = pageRows();
        Func<int, double> size = i => Swell.Size(rows[i]);
        Func<Button, double> top = row => ((UIElement)VisualTreeHelper.GetChild(row, 0)).TranslatePoint(new Point(), pageList).Y;
        Swell.Leave(rows[0]);
        RunFor(600);
        Require(size(0) == Swell.Current && size(1) == 0 && size(3) == 0 && rows[0].ActualHeight == rows[1].ActualHeight + 8, "The open page is not larger than the others.");

        // The wave follows the pointer without a step anywhere, and no row changes its place.
        var places = rows.Select(top).ToArray();
        double last = 0, leap = 0, turn = 0, change = 0;
        int frames = 0;
        EventHandler watch = delegate
        {
            double now = size(2), by = now - last;
            leap = Math.Max(leap, Math.Abs(by));
            if (by * change < -1e-9) turn++;
            if (Math.Abs(by) > 1e-9) change = by;
            last = now;
            frames++;
            for (int i = 0; i < rows.Count; i++) Require(Math.Abs(top(rows[i]) - places[i]) < .01, "A row moved because the pointer passed.");
        };
        CompositionTarget.Rendering += watch;
        try
        {
            Swell.Point(rows[2]);
            RunFor(600);
            Require(size(2) > .999 && size(1) > .2 && size(1) < .5 && Math.Abs(size(1) - size(3)) < .1, "The size did not follow the pointer to its neighbors.");
            Swell.Leave(rows[2]);
            RunFor(900);
        }
        finally { CompositionTarget.Rendering -= watch; }
        Require(size(2) == 0 && turn == 1, "Growing and shrinking wavered " + turn + " times.");
        Require(leap < .5, "The size leapt by " + leap.ToString("0.00") + " in one of " + frames + " frames.");
        Require(AtRest(pageGlider, rows[0]), "The highlight left the open page while others grew.");

        OpenNote((Note)rows[3].Tag);
        rows = pageRows();
        RunFor(60);
        Require(Swell.PartOf(rows[3]).Growing < 0 && pageGlider.Now.Y < pageGlider.Goal.Y, "The highlight or the opened row jumped into place.");
        RunFor(900);
        Swell.Leave(rows[3]);
        RunFor(600);
        Require(size(0) == 0 && size(3) == Swell.Current && AtRest(pageGlider, rows[3]), "The newly opened page did not become the larger one.");

        // Opening a section rebuilds the rows. The one that was open must still shrink.
        var home = activeSection;
        var other = new Section { Title = "Other", Pages = { new Note { Title = "Page" } } };
        book.Sections.Add(other);
        RebuildSections();
        OpenSection(other);
        RunFor(900);
        foreach (Button row in sectionList.Children) Require(Swell.PartOf(row).ChosenNow.Value == (row.Tag == other ? 1 : 0), "A section kept the size of the open one.");
        OpenSection(home);
        OpenNote((Note)rows[3].Tag);
        RunFor(900);
        rows = pageRows();
        Require(NoteleafMotion.Frames.Active == 0 || pageList.IsMouseOver || sectionList.IsMouseOver, "Something still asks for frames at rest.");
        motionForced = false;
        motionSuppressed = true;
        Swell.Point(rows[1]);
        Require(size(1) == 0 && size(3) == Swell.Current, "Pages grew under the pointer although motion is off.");
        Swell.Leave(rows[1]);
        motionForced = true;
        motionSuppressed = false;
    }

    // Every other check runs without motion. This one turns it on and looks at both the movement and the resting state.
    private void VerifyMotion(string reportPath, List<string> report)
    {
        string folder = Path.Combine(Path.GetDirectoryName(reportPath), "motion");
        Directory.CreateDirectory(folder);
        var sample = new Noteleaf(Path.Combine(folder, "notebook.xml")) { ShowActivated = false };
        sample.Show();
        motionSuppressed = false;
        motionForced = true;
        try
        {
            RunFor(300);
            sample.ToggleFocusView();
            Require(sample.sidebar.Visibility == Visibility.Visible, "The sidebar disappeared without moving.");
            RunFor(45);
            sample.ToggleFocusView();
            RunFor(450);
            Require(sample.sidebar.Visibility == Visibility.Visible && sample.sidebar.Opacity == 1 && sample.sidebarColumn.Width.Value == Ui.Sidebar &&
                ((TranslateTransform)sample.sidebar.RenderTransform).X == 0, "Interrupting the sidebar motion left it hidden or displaced.");
            sample.ToggleFocusView();
            RunFor(400);
            Require(sample.sidebar.Visibility == Visibility.Collapsed && sample.sidebarColumn.Width.Value == 0, "Focus view did not finish hiding the sidebar.");
            sample.ToggleFocusView();
            RunFor(400);

            bool wasDark = sample.effectiveDark;
            var layer = System.Windows.Documents.AdornerLayer.GetAdornerLayer((UIElement)sample.Content);
            Require(layer != null, "The window has no layer for the theme fade.");
            sample.UseAppearance(wasDark ? "Light" : "Dark");
            Require(layer.GetAdorners((UIElement)sample.Content) != null, "The theme changed without its fade.");
            RunFor(500);
            Require(layer.GetAdorners((UIElement)sample.Content) == null && sample.effectiveDark != wasDark, "The theme fade was left over the page.");
            sample.UseAppearance(wasDark ? "Dark" : "Light");
            RunFor(500);

            sample.ShowShapes();
            var card = (FrameworkElement)sample.popover.Child;
            var place = card.PointToScreen(new Point());
            RunFor(30);
            Require(card.Opacity < 1, "The popover did not animate.");
            RunFor(400);
            Require(card.Opacity == 1 && ((ScaleTransform)card.RenderTransform).ScaleX == 1, "The popover did not settle at full size.");
            var button = sample.shapeButton.PointToScreen(new Point(0, sample.shapeButton.ActualHeight));
            place = card.PointToScreen(new Point());
            Require(Math.Abs(place.Y - button.Y - 6) < 2 && Math.Abs(button.X - place.X - 7) < 2, "The popover is not beside its button.");
            sample.ClosePopover();
            sample.VerifyConnected(folder);
            report.Add("Springs kept their speed when interrupted. Pages flew between the library and the workspace, turned around, and gave way to the pen.");

            sample.VerifySwell();
            report.Add("The open page stayed larger, others grew under the pointer with their neighbors, and nothing below them moved.");

            sample.SetTool("Eraser");
            RunFor(30);
            sample.SetTool("Lasso");
            sample.SetTool("Pen");
            RunFor(1000);
            foreach (string name in new[] { "Eraser", "Lasso" })
            {
                var scale = ((FrameworkElement)sample.toolButtons[name].Content).RenderTransform.Value;
                Require(sample.toolbarItems.IsMouseOver || scale.M11 == 1 && scale.M22 == 1, "The " + name + " icon stayed scaled.");
            }
            foreach (var entry in sample.penButtons)
                Require(entry.Value.IsMouseOver || sample.toolbarItems.IsMouseOver || ((MatrixTransform)((FrameworkElement)entry.Value.Content).RenderTransform).Matrix.OffsetY == (entry.Key == sample.ActivePreset ? PenRaised : PenResting),
                    "A pen did not come to rest in its tray position.");

            sample.VerifyGliders(folder);
            report.Add("The highlight glided between tools, pens and pages, followed a drag, and always came to rest on the chosen item.");

            sample.ShowClipboardNotice("First");
            RunFor(3100);
            sample.ShowClipboardNotice("Second");
            RunFor(700);
            Require(sample.clipboardNotice.Visibility == Visibility.Visible && sample.clipboardNotice.Opacity == 1, "An earlier notice hid the next one.");
            RunFor(3300);
            Require(sample.clipboardNotice.Visibility == Visibility.Collapsed && sample.captureFlash.Opacity == 0, "The notice did not close.");
            report.Add("With motion on, the sidebar, popovers, tool icons, pens and capture notice moved, survived interruption, and came to rest correctly.");
        }
        finally
        {
            motionSuppressed = true;
            motionForced = false;
            sample.Close();
        }
    }
}
