using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;

internal sealed partial class Noteleaf
{
    private static string verifyPart;
    private static bool VerifyRuns(string part) { return verifyPart == null || verifyPart == part; }

    private static void Require(bool condition, string failure)
    {
        if (!condition) throw new InvalidOperationException(failure);
    }

    private Stroke DrawTestInk(bool shiftMidway, params Point[] path)
    {
        BeginInkTrack(path[0]);
        for (int i = 1; i < path.Length; i++)
        {
            TrackInk(path[i]);
            if (shiftMidway && i == path.Length / 2) EngageShiftLine();
        }
        EndInkTrack(path[path.Length - 1]);
        var raw = new Stroke(new StylusPointCollection(path), canvas.DefaultDrawingAttributes.Clone());
        canvas.Strokes.Add(raw);
        CollectPageStroke(canvas, new InkCanvasStrokeCollectedEventArgs(raw));
        return canvas.Strokes.Last();
    }

    private void VerifyWorkspaceTools(string reportPath, List<string> report)
    {
        string folder = Path.Combine(Path.GetDirectoryName(reportPath), "workspace-tools");
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, "notebook.xml"), drawnId;
        var sample = new Noteleaf(file) { ShowActivated = false };
        sample.Show();
        var drawn = sample.current;
        drawnId = drawn.Id;
        try
        {
            sample.ChooseWritingPen();
            var free = sample.DrawTestInk(false, new Point(120, 700), new Point(150, 712), new Point(190, 704), new Point(230, 730));
            Require(free.StylusPoints.Count >= 4 && free.StylusPoints.Any(point => point.Y != 700), "Ordinary handwriting was straightened.");
            var across = sample.DrawTestInk(true, new Point(120, 500), new Point(123, 506), new Point(180, 512), new Point(260, 520), new Point(330, 526));
            Require(across.StylusPoints.Count == 2 && across.StylusPoints.All(point => point.Y == 500) && across.StylusPoints[1].X == 330,
                "Pressing Shift during a stroke did not produce a horizontal line.");
            var down = sample.DrawTestInk(true, new Point(400, 500), new Point(405, 501), new Point(407, 560), new Point(412, 620), new Point(415, 680));
            Require(down.StylusPoints.Count == 2 && down.StylusPoints.All(point => point.X == 400) && down.StylusPoints[1].Y == 680,
                "Pressing Shift during a stroke did not produce a vertical line.");
            sample.BeginInkTrack(new Point(500, 500));
            sample.EngageShiftLine();
            sample.TrackInk(new Point(505, 501));
            Require(sample.horizontalAxis == true, "The first movement did not preview an axis.");
            sample.TrackInk(new Point(506, 540));
            Require(sample.horizontalAxis == false, "A small wobble locked the Shift line to the wrong direction.");
            sample.ClearShiftLine();
            Require(!sample.shiftLine && sample.axisPreview == null, "Cancelling a Shift line left its preview behind.");
            int count = sample.canvas.Strokes.Count;
            sample.Travel(sample.undo, sample.redo);
            Require(sample.canvas.Strokes.Count == count - 1, "A Shift line was not one undo step.");
            sample.Travel(sample.redo, sample.undo);
            report.Add("Shift straightened strokes when pressed midway, followed the drawing direction, ignored an initial wobble, left normal handwriting alone, and undid in one step.");

            var sheet = new Size(800, 800);
            Require(ConstrainShape("Rectangle", new Point(100, 100), new Point(200, 140), sheet) == new Point(200, 200) &&
                ConstrainShape("Ellipse", new Point(100, 100), new Point(60, 90), sheet) == new Point(60, 60) &&
                ConstrainShape("Arrow", new Point(100, 100), new Point(200, 140), sheet) == new Point(200, 100), "Shift did not constrain shapes.");
            sample.SetTool("Shape");
            for (int i = 0; i < ShapeKinds.Length; i++)
            {
                sample.shapeKind = ShapeKinds[i];
                sample.toolStart = new Point(90 + i % 6 * 115, 800 + i / 6 * 110);
                var end = sample.toolStart.Value + new Vector(88, 70);
                var bounds = new Rect(sample.toolStart.Value, end);
                bounds.Inflate(12, 12);
                Require(ShapePoints(ShapeKinds[i], sample.toolStart.Value, end).All(bounds.Contains), ShapeKinds[i] + " was drawn outside its drag area.");
                Require(sample.PreviewShape(end), ShapeKinds[i] + " could not be drawn.");
                sample.ReplaceWithPageStroke(sample.shapePreview, ShapeKinds[i]);
                sample.shapePreview = null;
                sample.CancelPageTool();
                sample.Commit();
            }
            Require(sample.canvas.Strokes.Count(stroke => new PageItem(stroke).Kind == ObjectFilter.Shape) == ShapeKinds.Length, "A shape was not saved as a shape object.");
            report.Add("All twelve shapes drew inside their drag area. Shift constrained lines, squares and circles.");

            sample.AddNote();
            sample.titleBox.Text = "Laplace transforms";
            var second = new Section { Title = "Circuits" };
            second.Pages.Add(new Note { Title = "Op-amp gain" });
            second.Pages.Add(new Note { Title = "RC filters" });
            second.Pages[1].Content.TextObjects.Add(new PageText { Text = "Laplace of a step", Width = 200, Height = 30 });
            sample.book.Sections.Add(second);
            sample.RebuildSections();
            sample.searchBox.Text = "laplace";
            Require(sample.SearchPages().Count() == 2 && sample.pageList.Children.Count == 2, "Search missed a title or typed text in another section.");
            sample.UpdateLayout();
            SavePng(Render((FrameworkElement)sample.Content, 1), Path.Combine(folder, "Search.png"));
            sample.OpenNote(second.Pages[1]);
            Require(sample.activeSection == second && sample.Searching, "Opening a search result did not select its section.");
            sample.searchBox.Text = "nothing like this";
            Require(sample.pageList.Children.OfType<Button>().Count() == 0, "An empty search returned pages.");
            sample.searchBox.Clear();
            Require(sample.pageList.Children.Count == 2, "Clearing search did not restore the page list.");
            sample.MovePageOrder(second.Pages[1], -1);
            Require(second.Pages[0].Title == "RC filters" && second.ActivePage == 0, "Reordering pages failed.");
            sample.DeleteSection(second);
            Require(!sample.book.Sections.Contains(second) && sample.book.DeletedPages.Count == 2 && sample.activeSection == sample.book.Sections[0] &&
                sample.tabs.All(tab => sample.activeSection.Pages.Contains(tab.Page)), "Deleting a section lost pages or left its tabs open.");
            sample.RestorePage(sample.book.DeletedPages[0]);
            Require(sample.book.DeletedPages.Count == 1 && sample.activeSection.Pages.Contains(sample.current), "A page from a deleted section was not restored.");
            var only = sample.book.Sections[0];
            sample.DeleteSection(only);
            Require(sample.book.Sections.Contains(only), "The last section was deleted.");
            report.Add("Search covered titles and typed text across sections. Page order, section deletion and page recovery passed.");

            sample.OpenNote(drawn);
            sample.ToggleFocusView();
            Require(sample.sidebar.Visibility == Visibility.Collapsed && sample.sidebarColumn.Width.Value == 0, "Focus view left the sidebar open.");
            sample.ToggleFocusView();
            Require(sample.sidebar.Visibility == Visibility.Visible && sample.sidebar.Opacity == 1, "The sidebar did not return after focus view.");
            foreach (bool dark in new[] { false, true })
            {
                sample.UseAppearance(dark ? "Dark" : "Light");
                string theme = dark ? " dark.png" : " light.png";
                sample.ShowShapes();
                SavePopover(sample, Path.Combine(folder, "Shapes" + theme));
                sample.ShowAppearancePopover(sample.appearanceButton);
                SavePopover(sample, Path.Combine(folder, "Appearance" + theme));
                sample.ShowSelectionTools(sample.toolButtons["Lasso"]);
                SavePopover(sample, Path.Combine(folder, "Selection" + theme));
                sample.SelectItems(sample.canvas.Strokes.Skip(1).Take(2).Select(stroke => new PageItem(stroke)).ToArray());
                sample.ShowClipboardNotice("Visible canvas copied", "Press Ctrl+V to paste", CaptureThumbnail(sample.PlanCanvasCapture(false).Render()));
                sample.scroller.ScrollToVerticalOffset(380);
                sample.UpdateLayout();
                sample.RefreshSelection();
                sample.UpdateLayout();
                SavePng(Render((FrameworkElement)sample.Content, 1), Path.Combine(folder, "Workspace" + theme));
                sample.verificationPreviewFolder = Path.Combine(folder, dark ? "dark" : "light");
                Directory.CreateDirectory(sample.verificationPreviewFolder);
                sample.ShowShortcuts();
                sample.verificationPreviewFolder = null;
                sample.SetTool("Pen");
            }
            Require(sample.Save(), "The workspace fixture could not be saved.");
            report.Add("Rendered the shape, selection, appearance, capture notice and shortcut views in both themes.");
        }
        finally { sample.Close(); }
        var reopened = new Noteleaf(file);
        try
        {
            var restored = reopened.book.Sections.SelectMany(section => section.Pages).Single(page => page.Id == drawnId).Content.StoredInk.Restore();
            Require(restored.Count == 3 + ShapeKinds.Length, "Shift lines or shapes were lost after reopening.");
        }
        finally
        {
            reopened.Close();
            RefreshAppearance(ResolveDark());
        }
    }

    private static void SavePopover(Noteleaf sample, string path)
    {
        Require(sample.popover != null && sample.popover.IsOpen, "A popover did not open.");
        var card = (FrameworkElement)sample.popover.Child;
        card.UpdateLayout();
        var visual = new DrawingVisual();
        var size = new Size(card.ActualWidth + 20, card.ActualHeight + 20);
        using (var draw = visual.RenderOpen())
        {
            draw.DrawRectangle(Workspace, null, new Rect(size));
            draw.DrawRectangle(new VisualBrush(card) { Stretch = Stretch.None }, null, new Rect(size));
        }
        SavePng(RenderVisual(visual, size, 1.5), path);
        sample.ClosePopover();
    }
}
