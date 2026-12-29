using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Media;

internal sealed partial class Noteleaf
{
    // The pasted image is framed right after Escape, and its handles resize it in one undo step each.
    private static void VerifyImageFrame(Noteleaf sample, string folder)
    {
        Func<Rect> size = () => ObjectBounds(sample.FramedImages());
        if (sample.FramedImages().Length != 1 || sample.FramedImages()[0].Layer != sample.insertedImage)
            throw new InvalidOperationException("The pasted image did not get resize handles.");
        var before = size();
        Action<int, Vector> drag = (handle, by) =>
        {
            var grip = ResizeHandles[handle];
            var at = new Point(size().Left + size().Width * grip.X, size().Top + size().Height * grip.Y);
            int found;
            sample.quickImages = sample.PickQuickImage(at, out found);
            if (found != handle) throw new InvalidOperationException("A resize handle could not be picked up.");
            sample.quickHandle = found;
            sample.quickBounds = ObjectBounds(sample.quickImages);
            sample.quickStart = at;
            sample.quickDrag = QuickDrag.Image;
            sample.FinishQuickCanvasDrag(at + by);
        };
        drag(4, new Vector(-before.Width / 2, -before.Height / 2));
        var half = size();
        if (Math.Abs(half.Width - before.Width / 2) > 1 || Math.Abs(half.Height - before.Height / 2) > 1 || (half.TopLeft - before.TopLeft).Length > 1)
            throw new InvalidOperationException("A corner handle did not shrink the image in proportion.");
        sample.UpdateLayout();
        SavePng(Render((FrameworkElement)sample.Content, 1), Path.Combine(folder, "Image handles.png"));
        drag(3, new Vector(40, 25));
        if (Math.Abs(size().Width - half.Width - 40) > 1 || Math.Abs(size().Height - half.Height) > 1)
            throw new InvalidOperationException("A side handle did not stretch only the width.");
        drag(0, new Vector(-5000, -5000));
        if (size().Left < -1 || size().Top < -1) throw new InvalidOperationException("Resizing pushed the image off the page.");
        drag(4, new Vector(-5000, -5000));
        if (size().Width < 10 || size().Height < 10) throw new InvalidOperationException("Resizing made the image too small to pick up.");
        for (int i = 0; i < 4; i++) sample.Travel(sample.undo, sample.redo);
        if ((size().BottomRight - before.BottomRight).Length > 1 || (size().TopLeft - before.TopLeft).Length > 1)
            throw new InvalidOperationException("Undo did not restore the image size, or the handles were lost.");
        int none;
        var middle = Center(size());
        if (sample.PickQuickImage(middle, out none).Length != 1 || none != -1) throw new InvalidOperationException("Dragging the middle no longer moves the image.");
    }

    // A box drawn on empty paper takes ink and images inside it, and Backspace deletes them in one undo step.
    private static void VerifyBoxSelection(Noteleaf sample, string folder)
    {
        var outside = sample.AddVerificationStroke(new Point(100, 366), new Point(240, 370), false, false);
        sample.AddVerificationStroke(new Point(100, 405), new Point(250, 412), false, false);
        sample.AddVerificationStroke(new Point(300, 405), new Point(420, 412), false, false);
        sample.Commit();
        var image = sample.PageElements().OrderBy(item => item.Layer).Last();
        int total = sample.PageItems().Count();
        Action<Point, Point> box = (from, to) =>
        {
            int handle;
            Require(sample.PickQuickImage(from, out handle).Length == 0 && handle == -1, "The box did not start on empty paper.");
            sample.quickStart = from;
            sample.quickDrag = QuickDrag.Box;
            sample.UpdateQuickCanvasDrag(to);
        };
        var start = new Point(70, 388);
        var end = image.Bounds.BottomRight + new Vector(12, 12);
        box(start, end);
        sample.UpdateLayout();
        SavePng(Render((FrameworkElement)sample.Content, 1), Path.Combine(folder, "Box while dragging.png"));
        sample.FinishQuickCanvasDrag(end);
        Require(sample.FramedImages().Length == 3 && sample.selection.Contains(image.Key) && !sample.selection.Contains(outside.Key), "The box selected the wrong things.");
        sample.UpdateLayout();
        SavePng(Render((FrameworkElement)sample.Content, 1), Path.Combine(folder, "Box selection.png"));
        int none;
        Require(sample.PickQuickImage(new Point(275, 450), out none).Length == 3, "Dragging inside the selection does not move all of it.");
        Require(sample.HandleSelectionShortcut(System.Windows.Input.Key.Back, System.Windows.Input.ModifierKeys.None), "Backspace was ignored.");
        Require(sample.PageItems().Count() == total - 3 && sample.selection.Count == 0 && sample.imageMoveMode, "Backspace did not delete exactly the selection.");
        sample.Travel(sample.undo, sample.redo);
        Require(sample.PageItems().Count() == total, "Undo did not bring back the deleted selection.");
        // An image that is only framed, without a box
        image = sample.PageElements().OrderBy(item => item.Layer).Last();
        sample.PickQuickImage(Center(image.Bounds), out none);
        sample.DeleteFramed();
        Require(sample.PageItems().Count() == total - 1 && sample.PageElements().Count() == 1, "The framed image was not deleted.");
        sample.Travel(sample.undo, sample.redo);
        sample.Travel(sample.undo, sample.redo);
        Require(sample.PageItems().Count() == total - 3, "The box test left the page changed.");
    }

    private void VerifyQuickTools(string reportPath, List<string> report)
    {
        var folder = Path.Combine(Path.GetDirectoryName(reportPath), "quick-tools-verification");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, "notebook.xml");
        var sample = new Noteleaf(file) { ShowActivated = false };
        sample.Show();
        List<string> toolbarOrder;
        try
        {
            var penKey = PenToolbarKey(sample.ActivePreset);
            sample.ReorderToolbarItem("capture-page", "undo");
            sample.ReorderToolbarItem(penKey, "focus");
            toolbarOrder = sample.book.ToolbarOrder.ToList();
            if ((string)((FrameworkElement)sample.toolbarItems.Children[0]).Tag != "capture-page" ||
                (string)((FrameworkElement)sample.toolbarItems.Children[sample.toolbarItems.Children.Count - 2]).Tag != penKey)
                throw new InvalidOperationException("A tool or pen did not move across the toolbar.");
            sample.SetToolbarFloating(true);
            sample.SetToolbarFloating(false);
            sample.RebuildPenTray();
            if (!sample.EffectiveToolbarOrder().SequenceEqual(toolbarOrder))
                throw new InvalidOperationException("Pinning or rebuilding the toolbar reset the custom order.");

            var original = sample.PageElements().Single();
            sample.InsertPicture(((Picture)original.Placement).Bytes, new Point(96, 480));
            var pasted = sample.PageElements().OrderBy(item => item.Layer).Last();
            var start = Center(pasted.Bounds);
            sample.SetTool("Eraser");
            sample.EscapeQuickTool();
            if (!sample.imageMoveMode || sample.canvas.EditingMode != InkCanvasEditingMode.None ||
                sample.QuickImageTargets(start).Single().Key != pasted.Key)
                throw new InvalidOperationException("Escape did not enable direct dragging of the pasted image.");
            var before = pasted.Transform;
            sample.quickDrag = QuickDrag.Image;
            sample.quickStart = start;
            sample.quickImages = sample.QuickImageTargets(start);
            sample.quickBounds = ObjectBounds(sample.quickImages);
            sample.FinishQuickCanvasDrag(start + new Vector(20, 35));
            if (pasted.Transform.OffsetX != before.OffsetX + 20 || pasted.Transform.OffsetY != before.OffsetY + 35 || !sample.imageMoveMode)
                throw new InvalidOperationException("Dragging did not commit the expected image translation.");
            sample.Travel(sample.undo, sample.redo);
            sample.Travel(sample.redo, sample.undo);
            VerifyImageFrame(sample, folder);
            VerifyBoxSelection(sample, folder);
            sample.EscapeQuickTool();
            if (sample.imageMoveMode || sample.tool != "Eraser" || sample.canvas.EditingMode == InkCanvasEditingMode.None)
                throw new InvalidOperationException("The second Escape did not restore the previous eraser mode.");
            sample.Travel(sample.undo, sample.redo);
            if (sample.PageElements().OrderBy(item => item.Layer).Last().Transform != before)
                throw new InvalidOperationException("Undo failed to restore the image placement.");
            sample.Travel(sample.redo, sample.undo);
            sample.SetTool("Hand");
            sample.EscapeQuickTool();
            if (sample.IsPanning) throw new InvalidOperationException("The previous hand tool overrode image-move mode.");
            sample.EscapeQuickTool();
            if (!sample.IsPanning) throw new InvalidOperationException("Escape did not restore the hand tool.");

            sample.SetTool("Lasso");
            Require(sample.book.Tools.SelectionMode == SelectionStyle.Rectangle, "The select tool does not draw a box by default.");
            sample.SelectItems(sample.PageElements().OrderBy(item => item.Layer).Skip(1));
            Require(sample.HandleSelectionShortcut(System.Windows.Input.Key.Back, System.Windows.Input.ModifierKeys.None) && sample.PageElements().Count() == 1,
                "Backspace did not delete an image chosen with the select tool.");
            sample.Travel(sample.undo, sample.redo);
            sample.ChooseWritingPen();
            sample.quickDrag = QuickDrag.AxisLine;
            sample.quickStart = new Point(180, 145);
            sample.UpdateQuickCanvasDrag(new Point(220, 156));
            sample.FinishQuickCanvasDrag(new Point(255, 250));
            var horizontal = sample.canvas.Strokes.Last();
            if (horizontal.StylusPoints.Last().X != 255 || horizontal.StylusPoints.Any(point => point.Y != 145))
                throw new InvalidOperationException("The horizontal Shift line drifted after its axis was chosen.");
            sample.quickDrag = QuickDrag.AxisLine;
            sample.quickStart = new Point(340, 145);
            sample.UpdateQuickCanvasDrag(new Point(350, 200));
            sample.FinishQuickCanvasDrag(new Point(380, 260));
            var vertical = sample.canvas.Strokes.Last();
            if (vertical.StylusPoints.Last().Y != 260 || vertical.StylusPoints.Any(point => point.X != 340))
                throw new InvalidOperationException("The vertical Shift line did not stay on its axis.");
            sample.Travel(sample.undo, sample.redo);
            if (sample.canvas.Strokes.Count != 1)
                throw new InvalidOperationException("The Shift line was not undoable as a single stroke.");
            sample.Travel(sample.redo, sample.undo);
            sample.Save();
            sample.UpdateLayout();
            SavePng(Render((FrameworkElement)sample.Content, 1), Path.Combine(folder, "Toolbar and Shift lines.png"));
        }
        finally { sample.Close(); }
        var reopened = new Noteleaf(file);
        try
        {
            if (!reopened.EffectiveToolbarOrder().SequenceEqual(toolbarOrder) ||
                reopened.canvas.Strokes.Count != 2 || reopened.PageElements().Count() != 2)
                throw new InvalidOperationException("Toolbar order, placed image, or Shift lines were lost after restart.");
        }
        finally { reopened.Close(); }
        report.Add("Toolbar buttons and pens moved across groups and kept their order when pinned, floated, rebuilt, and reopened.");
        report.Add("A box selected the ink and image inside it, and Backspace deleted selections and framed images with undo.");
        report.Add("Escape enabled direct image movement, showed handles that resize the pasted image, preserved undo and redo, and returned to the previous eraser or hand. Shift lines stayed horizontal or vertical and survived undo, redo, and reopen.");
    }
}
