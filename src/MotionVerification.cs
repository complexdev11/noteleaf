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
        Require(Snap.Ease(0) == 0 && Math.Abs(Snap.Ease(1) - 1) < 1e-9 && Snap.Ease(.5) > 1 && Snap.Ease(.5) < 1.05, "The spring does not start, pass its goal slightly and end at rest.");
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
            Require(card.Opacity < 1, "The popover did not animate.");
            RunFor(400);
            Require(card.Opacity == 1 && ((ScaleTransform)card.RenderTransform).ScaleX == 1, "The popover did not settle at full size.");
            sample.ClosePopover();

            sample.SetTool("Eraser");
            RunFor(30);
            sample.SetTool("Lasso");
            sample.SetTool("Pen");
            RunFor(500);
            foreach (string name in new[] { "Eraser", "Lasso" })
            {
                var scale = ((FrameworkElement)sample.toolButtons[name].Content).RenderTransform as ScaleTransform;
                Require(scale == null || scale.ScaleX == 1 && scale.ScaleY == 1, "The " + name + " icon stayed scaled.");
            }
            foreach (var entry in sample.penButtons)
                Require(((TranslateTransform)((FrameworkElement)entry.Value.Content).RenderTransform).Y == (entry.Key == sample.ActivePreset ? PenRaised : entry.Value.IsMouseOver ? PenHover : PenResting),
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
