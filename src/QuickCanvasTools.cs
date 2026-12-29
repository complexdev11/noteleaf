using System;
using System.Linq;
using System.Windows;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;

internal sealed partial class Noteleaf
{
    private enum QuickDrag { None, Image, AxisLine, Box }
    private QuickDrag quickDrag;
    private bool imageMoveMode;
    private Point quickStart, quickEnd;
    private StylusDevice quickStylus;
    private PageItem[] quickImages = new PageItem[0];
    private Rect quickBounds;
    private Matrix quickTransform = Matrix.Identity;
    private int quickHandle = -1;
    // Layers identify the framed image and the newest one, because undo rebuilds the elements.
    private int? framedImage, insertedImage;
    private Note insertedOn;
    private bool? horizontalAxis;
    private Stroke axisPreview;
    private AxisPreviewLayer axisLayer;

    private void EscapeQuickTool()
    {
        if (popover != null && popover.IsOpen) { ClosePopover(); return; }
        if (toolbarDrag.Active) { toolbarDrag.Cancel(); return; }
        if (quickDrag == QuickDrag.AxisLine) { CancelQuickCanvasDrag(); return; }
        if (!imageMoveMode && (canvas.IsMouseCaptureWithin || canvas.IsStylusCaptureWithin)) return;
        CancelQuickCanvasDrag();
        FinishGesture();
        ResetHold();
        ClearEraserPointer();
        imageMoveMode = !imageMoveMode;
        if (imageMoveMode) FrameImageInView();
        else if (tool != "Lasso") ClearPaperSelection();
        UpdateTools();
        RefreshSelection();
        canvas.Focus();
        SetStatus(imageMoveMode ? "Drag a box to select, or drag an image to move it. Backspace deletes. Esc returns to your tool." : "Returned to your previous tool.");
    }

    private void SetupQuickCanvasTools()
    {
        SetupShiftLines();
        scroller.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
        {
            if (e.StylusDevice != null || !canvas.IsMouseOver) return;
            if (BeginQuickCanvasDrag(e.GetPosition(canvas), null, Keyboard.Modifiers)) e.Handled = true;
        };
        scroller.PreviewMouseMove += delegate(object sender, MouseEventArgs e)
        {
            if (imageMoveMode && quickDrag == QuickDrag.None && !IsPanning) canvas.Cursor = QuickCursor(e.GetPosition(canvas));
            if (quickDrag == QuickDrag.None || quickStylus != null || e.StylusDevice != null) return;
            UpdateQuickCanvasDrag(e.GetPosition(canvas));
            e.Handled = true;
        };
        scroller.PreviewMouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e)
        {
            if (quickDrag == QuickDrag.None || quickStylus != null || e.StylusDevice != null) return;
            FinishQuickCanvasDrag(e.GetPosition(canvas));
            e.Handled = true;
        };
        scroller.PreviewStylusDown += delegate(object sender, StylusDownEventArgs e)
        {
            if (e.Inverted || e.StylusDevice.TabletDevice.Type != TabletDeviceType.Stylus || !canvas.IsStylusOver) return;
            if (BeginQuickCanvasDrag(e.GetPosition(canvas), e.StylusDevice, Keyboard.Modifiers)) e.Handled = true;
        };
        scroller.PreviewStylusMove += delegate(object sender, StylusEventArgs e)
        {
            if (quickDrag == QuickDrag.None || quickStylus != e.StylusDevice) return;
            UpdateQuickCanvasDrag(e.GetPosition(canvas));
            e.Handled = true;
        };
        scroller.PreviewStylusUp += delegate(object sender, StylusEventArgs e)
        {
            if (quickDrag == QuickDrag.None || quickStylus != e.StylusDevice) return;
            FinishQuickCanvasDrag(e.GetPosition(canvas));
            e.Handled = true;
        };
        canvas.LostMouseCapture += delegate { if (quickStylus == null) CancelQuickCanvasDrag(); };
        canvas.LostStylusCapture += delegate { if (quickStylus != null) CancelQuickCanvasDrag(); };
        Deactivated += delegate { CancelQuickCanvasDrag(); };
    }

    private bool BeginQuickCanvasDrag(Point at, StylusDevice stylus, ModifierKeys modifiers)
    {
        if (current == null || quickDrag != QuickDrag.None || IsPanning || NavigationBlocked ||
            !VisiblePageBounds().Contains(at)) return false;
        int handle = -1;
        var objects = imageMoveMode ? PickQuickImage(at, out handle) : new PageItem[0];
        bool constrain = !imageMoveMode && tool == "Pen" && modifiers == ModifierKeys.Shift &&
            (stylus != null || !book.Tools.Handwriting.PenOnly);
        bool box = imageMoveMode && objects.Length == 0;
        if (!box && objects.Length == 0 && !constrain) return false;
        if (!(stylus == null ? canvas.CaptureMouse() : stylus.Capture(canvas))) return false;
        quickStylus = stylus;
        quickStart = quickEnd = at;
        quickDrag = constrain ? QuickDrag.AxisLine : box ? QuickDrag.Box : QuickDrag.Image;
        quickImages = objects;
        quickBounds = ObjectBounds(objects);
        quickHandle = handle;
        if (box) canvas.Cursor = Cursors.Cross;
        else if (!constrain) canvas.Cursor = handle >= 0 ? HandleCursors[handle] : Cursors.SizeAll;
        ResetHold();
        canvas.Focus();
        return true;
    }

    private PageItem[] QuickImageTargets(Point at)
    {
        var image = PageElements().Where(item => item.Kind == ObjectFilter.Image && item.Hit(at, 0))
            .OrderBy(item => item.Layer).LastOrDefault();
        return QuickGroup(image);
    }

    private PageItem[] QuickGroup(PageItem image)
    {
        if (image == null || image.Locked) return new PageItem[0];
        if (string.IsNullOrEmpty(image.Group)) return new[] { image };
        return PageItems().Where(item => !item.Locked && item.Group == image.Group).ToArray();
    }

    // Everything the frame holds: a box selection, or else one image and its group.
    private PageItem[] FramedImages()
    {
        if (selection.Count > 0) return SelectedItems().Where(item => !item.Locked).ToArray();
        return framedImage.HasValue ? QuickGroup(PageElements().FirstOrDefault(item => item.Kind == ObjectFilter.Image && item.Layer == framedImage.Value))
            : new PageItem[0];
    }

    // Frames the newest image if it is on screen, otherwise the topmost one that is.
    private void FrameImageInView()
    {
        var viewport = VisiblePageBounds();
        var images = PageElements().Where(item => item.Kind == ObjectFilter.Image && !item.Locked && !viewport.IsEmpty && item.Bounds.IntersectsWith(viewport))
            .OrderBy(item => item.Layer).ToArray();
        var image = insertedOn == current ? images.FirstOrDefault(item => item.Layer == insertedImage) : null;
        image = image ?? images.LastOrDefault();
        framedImage = image == null ? (int?)null : image.Layer;
    }

    // A handle of the framed image comes first. Otherwise the image under the pointer gets the frame.
    private PageItem[] PickQuickImage(Point at, out int handle)
    {
        var framed = FramedImages();
        handle = QuickHandleAt(framed, at);
        if (handle >= 0) return framed;
        if (selection.Count > 0)
        {
            if (framed.Length > 0 && ObjectBounds(framed).Contains(at)) return framed;
            ClearPaperSelection();
        }
        var picked = QuickImageTargets(at);
        var image = picked.Where(item => item.Kind == ObjectFilter.Image && item.Hit(at, 0)).OrderBy(item => item.Layer).LastOrDefault();
        framedImage = image == null ? (int?)null : image.Layer;
        RefreshSelection();
        return picked;
    }

    private int QuickHandleAt(PageItem[] framed, Point at)
    {
        if (framed.Length == 0) return -1;
        var bounds = ObjectBounds(framed);
        double zoom = pageScale.ScaleX;
        // Small images keep room in the middle for moving.
        double nearest = Math.Max(4, Math.Min(12, Math.Min(bounds.Width, bounds.Height) * zoom / 3));
        int found = -1;
        for (int i = 0; i < ResizeHandles.Length; i++)
        {
            var handle = new Point(bounds.Left + bounds.Width * ResizeHandles[i].X, bounds.Top + bounds.Height * ResizeHandles[i].Y);
            double distance = (handle - at).Length * zoom;
            if (distance > nearest) continue;
            nearest = distance;
            found = i;
        }
        return found;
    }

    private static readonly Cursor[] HandleCursors =
    {
        Cursors.SizeNWSE, Cursors.SizeNS, Cursors.SizeNESW, Cursors.SizeWE,
        Cursors.SizeNWSE, Cursors.SizeNS, Cursors.SizeNESW, Cursors.SizeWE
    };

    private Cursor QuickCursor(Point at)
    {
        int handle = QuickHandleAt(FramedImages(), at);
        return handle >= 0 ? HandleCursors[handle] :
            QuickImageTargets(at).Length > 0 || selection.Count > 0 && ObjectBounds(FramedImages()).Contains(at) ? Cursors.SizeAll : Cursors.Arrow;
    }

    // Corners keep the proportions and sides stretch. The opposite edge stays in place and the image stops at the page edge.
    private Matrix QuickResize(Vector delta)
    {
        var grip = ResizeHandles[quickHandle];
        double width = Math.Max(.1, quickBounds.Width), height = Math.Max(.1, quickBounds.Height);
        double anchorX = quickBounds.Left + (1 - grip.X) * quickBounds.Width, anchorY = quickBounds.Top + (1 - grip.Y) * quickBounds.Height;
        double roomX = grip.X == .5 ? double.MaxValue : (grip.X == 0 ? anchorX : canvas.Width - anchorX) / width;
        double roomY = grip.Y == .5 ? double.MaxValue : (grip.Y == 0 ? anchorY : canvas.Height - anchorY) / height;
        double smallest = Math.Min(1, 16 / Math.Min(width, height));
        double dx = grip.X == 0 ? -delta.X : delta.X, dy = grip.Y == 0 ? -delta.Y : delta.Y, sx = 1, sy = 1;
        if (grip.X != .5 && grip.Y != .5)
        {
            // Follow the pointer along the image's diagonal.
            double scale = 1 + (dx * width + dy * height) / (width * width + height * height);
            sx = sy = Math.Max(smallest, Math.Min(Math.Max(1, Math.Min(roomX, roomY)), scale));
        }
        else if (grip.X != .5) sx = Math.Max(Math.Min(1, 16 / width), Math.Min(Math.Max(1, roomX), 1 + dx / width));
        else sy = Math.Max(Math.Min(1, 16 / height), Math.Min(Math.Max(1, roomY), 1 + dy / height));
        var matrix = Matrix.Identity;
        matrix.ScaleAt(sx, sy, anchorX, anchorY);
        return matrix;
    }

    // A box takes everything mostly inside it. A click takes the topmost thing under the pointer.
    private void SelectInBox(Point from, Point to)
    {
        var objects = PageItems().Where(item => !item.Locked).ToArray();
        PageItem[] found;
        if ((to - from).Length < 5 / pageScale.ScaleX)
            found = objects.Where(item => item.Hit(to, 5 / pageScale.ScaleX)).Reverse().Take(1).ToArray();
        else
        {
            var area = new Rect(from, to);
            var path = new System.Collections.Generic.List<Point> { area.TopLeft, area.TopRight, area.BottomRight, area.BottomLeft };
            var region = PageItem.Polygon(path, true);
            found = objects.Where(item => item.InSelection(path, region)).ToArray();
        }
        framedImage = null;
        SelectItems(objects.Where(item => found.Any(hit => hit.Key == item.Key || !string.IsNullOrEmpty(item.Group) && hit.Group == item.Group)));
        if (selection.Count > 0)
            SetStatus((selection.Count == 1 ? "1 item" : selection.Count + " items") + " selected. Drag to move, or press Backspace to delete.");
    }

    private void DeleteFramed()
    {
        var items = FramedImages();
        if (items.Length == 0) return;
        SelectItems(items);
        DeleteSelection();
        framedImage = null;
        ClearPaperSelection();
        SetStatus((items.Length == 1 ? "1 item" : items.Length + " items") + " deleted. Press Ctrl+Z to undo.");
    }

    private static void DrawSelectionBox(DrawingContext drawing, Pen pen, Rect box)
    {
        drawing.DrawRectangle(new SolidColorBrush(Accent.Color) { Opacity = .12 }, pen, box);
    }

    private void DrawImageFrame(DrawingContext drawing, GeneralTransform map)
    {
        var framed = FramedImages();
        var viewport = VisiblePageBounds();
        if (quickDrag == QuickDrag.Box) DrawSelectionBox(drawing, new Pen(AccentBorder, 1.5), new Rect(map.Transform(quickStart), map.Transform(quickEnd)));
        if (framed.Length == 0 || viewport.IsEmpty) return;
        var moved = quickDrag == QuickDrag.Image ? quickTransform : Matrix.Identity;
        var view = map.TransformBounds(new MatrixTransform(moved).TransformBounds(ObjectBounds(framed)));
        var pen = new Pen(AccentBorder, 1.5);
        var shown = map.TransformBounds(viewport);
        shown.Inflate(6, 6);
        drawing.PushClip(new RectangleGeometry(shown));
        if (selection.Count > 1)
            foreach (var item in framed.Where(item => item.Bounds.IntersectsWith(viewport)))
                drawing.DrawGeometry(null, new Pen(AccentBorder, 1) { DashStyle = DashStyles.Dash },
                    PageItem.Polygon(item.Outline().Select(point => map.Transform(moved.Transform(point))), true));
        drawing.DrawRectangle(null, pen, view);
        foreach (var handle in ResizeHandles)
            drawing.DrawRoundedRectangle(White, pen, new Rect(view.Left + view.Width * handle.X - 5, view.Top + view.Height * handle.Y - 5, 10, 10), 2, 2);
        drawing.Pop();
    }

    private static Point OrthogonalEnd(Point start, Point end, bool horizontal, Size sheet)
    {
        return horizontal ? new Point(KeepInRange(end.X, 0, sheet.Width), start.Y) :
            new Point(start.X, KeepInRange(end.Y, 0, sheet.Height));
    }

    private void UpdateQuickCanvasDrag(Point at)
    {
        Vector delta = at - quickStart;
        if (quickDrag == QuickDrag.Image)
        {
            if (chatBarState != null) UpdateChatBar();
            quickTransform = Matrix.Identity;
            if (quickHandle >= 0) quickTransform = QuickResize(delta);
            else quickTransform.Translate(KeepInRange(delta.X, -quickBounds.Left, canvas.Width - quickBounds.Right),
                KeepInRange(delta.Y, -quickBounds.Top, canvas.Height - quickBounds.Bottom));
            pageArt.Preview(quickImages, quickTransform);
            selectionSurface.InvalidateVisual();
        }
        else if (quickDrag == QuickDrag.AxisLine)
        {
            UpdateAxisLine(quickStart, at);
        }
        else if (quickDrag == QuickDrag.Box)
        {
            quickEnd = at;
            selectionSurface.InvalidateVisual();
        }
    }

    private Stroke CreateAxisLine(Point start, Point end)
    {
        var attributes = canvas.DefaultDrawingAttributes.Clone();
        attributes.Color = PenStyles.OriginalColor(attributes);
        attributes.IgnorePressure = true;
        attributes.FitToCurve = false;
        return new Stroke(new StylusPointCollection(new[] { start, end }), attributes);
    }

    private void FinishQuickCanvasDrag(Point at)
    {
        UpdateQuickCanvasDrag(at);
        var images = quickImages;
        var transform = quickTransform;
        var line = axisPreview;
        bool box = quickDrag == QuickDrag.Box;
        CancelQuickCanvasDrag();
        if (box) SelectInBox(quickStart, at);
        else if (images.Length > 0 && !transform.IsIdentity) TransformSelection(images, transform);
        else if (line != null)
        {
            var stroke = new PageStroke(line);
            new PageItem(stroke).Layer = nextObjectLayer++;
            canvas.Strokes.Add(stroke);
            Commit(stroke);
        }
    }

    private void CancelQuickCanvasDrag()
    {
        if (quickDrag == QuickDrag.None) return;
        quickDrag = QuickDrag.None;
        var stylus = quickStylus;
        quickStylus = null;
        if (quickImages.Length > 0) pageArt.Preview(quickImages, Matrix.Identity);
        quickImages = new PageItem[0];
        quickTransform = Matrix.Identity;
        quickHandle = -1;
        selectionSurface.InvalidateVisual();
        ResetAxis();
        if (imageMoveMode) canvas.Cursor = Cursors.Arrow;
        UpdateChatBar();
        if (stylus != null && stylus.Captured == canvas) stylus.Capture(null);
        if (stylus == null && canvas.IsMouseCaptured) canvas.ReleaseMouseCapture();
    }

    private sealed class AxisPreviewLayer : FrameworkElement
    {
        private readonly Noteleaf owner;
        internal AxisPreviewLayer(Noteleaf owner) { this.owner = owner; IsHitTestVisible = false; }

        protected override void OnRender(DrawingContext drawing)
        {
            if (owner.axisPreview != null) new PageItem(owner.axisPreview).Draw(drawing, owner.paperTone);
        }
    }
}
