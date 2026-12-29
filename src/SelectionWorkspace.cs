using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;
using System.Xml.Serialization;

internal sealed partial class Noteleaf
{
    private enum SelectionAction { None, Select, Move, Resize, Rotate }
    private static readonly Point[] ResizeHandles =
    {
        new Point(0, 0), new Point(.5, 0), new Point(1, 0), new Point(1, .5),
        new Point(1, 1), new Point(.5, 1), new Point(0, 1), new Point(0, .5)
    };
    private const string ObjectClipboardFormat = "Noteleaf.ObjectSelection.v1";
    private static readonly XmlSerializer SelectionSerializer = new XmlSerializer(typeof(NoteContent));
    private readonly HashSet<object> selection = new HashSet<object>();
    private readonly List<Point> selectionPath = new List<Point>();
    private PageArt pageArt;
    private int nextObjectLayer = 2;
    private SelectionSurface selectionSurface;
    private Border selectionToolbar;
    private Button selectionColor, selectionDelete;
    private Canvas selectionOverlay;
    private Point selectionStart;
    private SelectionAction selectionAction;
    private Matrix dragMatrix = Matrix.Identity;
    private Rect dragBounds;
    private int dragHandle;
    private PageItem[] dragItems = new PageItem[0];
    private ModifierKeys selectionModifiers;
    private NoteContent clipboardFallback;

    private string SelectionModeLabel
    {
        get
        {
            switch (book.Tools.SelectionMode)
            {
                case SelectionStyle.Rectangle: return "Box selection";
                case SelectionStyle.Object: return "Object selection";
                default: return "Freehand lasso";
            }
        }
    }

    private IEnumerable<PageItem> PageElements()
    {
        return canvas.Children.OfType<FrameworkElement>().Where(element => element.Tag is ObjectPlacement).Select(element => new PageItem(element));
    }

    private IEnumerable<PageItem> PageItems()
    {
        return PageElements().Concat(canvas.Strokes.Where(stroke => stroke != shapePreview).Select(stroke => new PageItem(stroke)))
            .OrderBy(item => item.Layer);
    }

    private IEnumerable<PageItem> SelectedItems()
    {
        if (selection.Count > 0)
        {
            if (pageArt != null)
            {
                var indexed = selection.Select(pageArt.Find).ToArray();
                if (indexed.All(item => item != null)) return indexed.OrderBy(item => item.Layer);
            }
            return PageItems().Where(item => selection.Contains(item.Key));
        }
        // The native selection API remains available to existing callers and old test fixtures.
        return canvas.GetSelectedElements().OfType<FrameworkElement>().Where(element => element.Tag is ObjectPlacement)
            .Select(element => new PageItem(element)).Concat(canvas.GetSelectedStrokes().Select(stroke => new PageItem(stroke)))
            .OrderBy(item => item.Layer);
    }

    private static Rect ObjectBounds(IEnumerable<PageItem> items)
    {
        Rect bounds = Rect.Empty;
        foreach (var item in items) bounds.Union(item.Bounds);
        return bounds;
    }

    private void RebuildPageArt()
    {
        if (pageArt == null) return;
        var items = PageItems().ToArray();
        nextObjectLayer = Math.Max(2, items.Select(item => item.Layer).DefaultIfEmpty(1).Max() + 1);
        pageArt.Rebuild(items, paperTone);
    }

    private Stroke ReplaceWithPageStroke(Stroke source, string shape = null)
    {
        var result = new PageStroke(source);
        if (shape != null) PageItem.MarkShape(result, shape);
        new PageItem(result).Layer = nextObjectLayer++;
        int index = canvas.Strokes.IndexOf(source);
        if (index >= 0) canvas.Strokes[index] = result;
        return result;
    }

    private void SelectItems(IEnumerable<PageItem> items)
    {
        var keys = items.Select(item => item.Key).ToArray();
        selection.Clear();
        selection.UnionWith(keys);
        RefreshSelection();
    }

    private void BuildSelectionOverlay()
    {
        selectionSurface = new SelectionSurface(this);
        Place(workspace, selectionSurface, 2);
        selectionOverlay = new Canvas { ClipToBounds = true };
        Panel.SetZIndex(selectionOverlay, 2);
        Place(workspace, selectionOverlay, 2);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(SelectionButton(CopyIcon, "Copy (Ctrl+C)", CopySelection));
        row.Children.Add(SelectionButton(DuplicateIcon, "Duplicate (Ctrl+D)", DuplicateSelection));
        selectionColor = SelectionButton(DropletIcon, "Change color", RecolorSelection);
        selectionDelete = SelectionButton(TrashIcon, "Delete (Del)", DeleteSelection);
        selectionDelete.Foreground = Danger;
        clearSelected = ChatButton("Clear handwriting", ClearIcon, delegate { ShowAsk(true); });
        row.Children.Add(selectionColor);
        row.Children.Add(clearSelected);
        row.Children.Add(Divider());
        row.Children.Add(selectionDelete);
        var more = SelectionButton(MoreIcon, "More selection actions", null);
        more.Click += delegate { ShowSelectionActions(more); };
        row.Children.Add(more);
        selectionToolbar = new Border { Background = White, BorderBrush = Line, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(Ui.RadiusPanel), Padding = new Thickness(4), Child = row, Visibility = Visibility.Collapsed,
            Effect = Elevation(1) };
        selectionOverlay.Children.Add(selectionToolbar);
        BuildChatBar();
        selectionOverlay.SizeChanged += delegate { RefreshSelection(); };
    }

    private static Button SelectionButton(string icon, string label, Action command)
    {
        var button = DockButton(icon, label, command);
        button.Width = 34;
        button.Height = 32;
        button.Foreground = Ink;
        return button;
    }

    private void RefreshSelection()
    {
        if (selectionSurface == null || selectionToolbar == null) return;
        selectionSurface.InvalidateVisual();
        UpdateChatBar();
        if (current == null || tool != "Lasso" || IsPanning || imageMoveMode || selectionAction != SelectionAction.None || selection.Count == 0 ||
            !selectionOverlay.IsLoaded)
        {
            selectionToolbar.Visibility = Visibility.Collapsed;
            return;
        }
        var selected = SelectedItems().ToArray();
        var bounds = Rect.Intersect(ObjectBounds(selected), VisiblePageBounds());
        if (bounds.IsEmpty)
        {
            selectionToolbar.Visibility = Visibility.Collapsed;
            return;
        }
        var view = canvas.TransformToVisual(selectionOverlay).TransformBounds(bounds);
        selectionColor.IsEnabled = selectionDelete.IsEnabled = selected.Any(item => !item.Locked);
        clearSelected.Visibility = ClearableImage() == null ? Visibility.Collapsed : Visibility.Visible;
        bool appearing = selectionToolbar.Visibility != Visibility.Visible;
        selectionToolbar.Visibility = Visibility.Visible;
        if (appearing) Reveal(selectionToolbar, 12, 140, Snap);
        selectionToolbar.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = selectionToolbar.DesiredSize;
        double x = Math.Max(7, Math.Min(selectionOverlay.ActualWidth - size.Width - 7, view.Left + (view.Width - size.Width) / 2));
        double preferred = view.Top - size.Height - 39;
        double y = preferred >= 8 ? preferred : Math.Min(selectionOverlay.ActualHeight - size.Height - 8, view.Bottom + 15);
        Canvas.SetLeft(selectionToolbar, x);
        Canvas.SetTop(selectionToolbar, Math.Max(8, y));
    }

    private void SetupSelectionInput()
    {
        canvas.PreviewMouseLeftButtonDown += BeginSelection;
        canvas.PreviewMouseMove += UpdateSelection;
        canvas.PreviewMouseLeftButtonUp += FinishSelection;
        canvas.LostMouseCapture += delegate { CancelSelectionGesture(); };
    }

    private void BeginSelection(object sender, MouseButtonEventArgs e)
    {
        if (tool != "Lasso" || current == null || IsPanning || imageMoveMode || !canvas.CaptureMouse()) return;
        canvas.Focus();
        selectionModifiers = Keyboard.Modifiers;
        selectionStart = e.GetPosition(canvas);
        selectionPath.Clear();
        selectionPath.Add(selectionStart);
        dragItems = SelectedItems().Where(item => !item.Locked).ToArray();
        dragBounds = ObjectBounds(dragItems);
        dragMatrix = Matrix.Identity;
        dragHandle = -1;
        selectionAction = SelectionAction.Select;
        if (!dragBounds.IsEmpty && (selectionModifiers & ModifierKeys.Control) == 0)
        {
            dragHandle = HitHandle(dragBounds, e.GetPosition(selectionSurface));
            if (dragHandle == 8) selectionAction = SelectionAction.Rotate;
            else if (dragHandle >= 0) selectionAction = SelectionAction.Resize;
            else if ((selectionModifiers & ModifierKeys.Shift) == 0 && dragItems.Any(item => item.Hit(selectionStart, 5 / pageScale.ScaleX)))
                selectionAction = SelectionAction.Move;
        }
        RefreshSelection();
        e.Handled = true;
    }

    private void UpdateSelection(object sender, MouseEventArgs e)
    {
        if (selectionAction == SelectionAction.None || !canvas.IsMouseCaptured) return;
        var position = e.GetPosition(canvas);
        if (selectionAction == SelectionAction.Select)
        {
            if ((position - selectionPath.Last()).Length >= .9 / pageScale.ScaleX) selectionPath.Add(position);
        }
        else
        {
            dragMatrix = SelectionTransform(position, Keyboard.Modifiers);
            pageArt.Preview(dragItems, dragMatrix);
        }
        selectionSurface.InvalidateVisual();
        e.Handled = true;
    }

    private void FinishSelection(object sender, MouseButtonEventArgs e)
    {
        if (selectionAction == SelectionAction.None) return;
        var action = selectionAction;
        var end = e.GetPosition(canvas);
        if (action != SelectionAction.Select) dragMatrix = SelectionTransform(end, Keyboard.Modifiers);
        selectionAction = SelectionAction.None;
        if (action == SelectionAction.Select) ApplyPicking(end);
        else if (!dragMatrix.IsIdentity) TransformSelection(dragItems, dragMatrix);
        pageArt.Preview(dragItems, Matrix.Identity);
        selectionPath.Clear();
        dragItems = new PageItem[0];
        dragMatrix = Matrix.Identity;
        if (canvas.IsMouseCaptured) canvas.ReleaseMouseCapture();
        RefreshSelection();
        e.Handled = true;
    }

    private void CancelSelectionGesture()
    {
        if (selectionAction == SelectionAction.None) return;
        selectionAction = SelectionAction.None;
        selectionPath.Clear();
        if (pageArt != null) pageArt.Preview(dragItems, Matrix.Identity);
        dragItems = new PageItem[0];
        dragMatrix = Matrix.Identity;
        RefreshSelection();
    }

    private int HitHandle(Rect bounds, Point point)
    {
        var view = canvas.TransformToVisual(selectionSurface).TransformBounds(bounds);
        if ((new Point(view.Left + view.Width / 2, view.Top - 22) - point).Length <= 9) return 8;
        for (int i = 0; i < ResizeHandles.Length; i++)
        {
            var handle = ResizeHandles[i];
            var position = new Point(view.Left + view.Width * handle.X, view.Top + view.Height * handle.Y);
            if ((position - point).Length <= 8) return i;
        }
        return -1;
    }

    private Matrix SelectionTransform(Point end, ModifierKeys modifiers)
    {
        var matrix = Matrix.Identity;
        if (selectionAction == SelectionAction.Move)
        {
            var change = end - selectionStart;
            matrix.Translate(KeepInRange(change.X, -dragBounds.Left, canvas.Width - dragBounds.Right),
                KeepInRange(change.Y, -dragBounds.Top, canvas.Height - dragBounds.Bottom));
        }
        else if (selectionAction == SelectionAction.Rotate)
        {
            var center = Center(dragBounds);
            var start = selectionStart - center;
            var target = end - center;
            if (target.Length < .01) return matrix;
            double angle = Vector.AngleBetween(start, target);
            if ((modifiers & ModifierKeys.Shift) != 0) angle = Math.Round(angle / 15) * 15;
            matrix.RotateAt(angle, center.X, center.Y);
        }
        else
        {
            var grip = ResizeHandles[dragHandle];
            double anchorX = dragBounds.Left + (1 - grip.X) * dragBounds.Width;
            double anchorY = dragBounds.Top + (1 - grip.Y) * dragBounds.Height;
            var delta = end - selectionStart;
            double sx = grip.X == .5 ? 1 : KeepInRange(1 + (grip.X == 0 ? -delta.X : delta.X) / Math.Max(.1, dragBounds.Width), .08, 12);
            double sy = grip.Y == .5 ? 1 : KeepInRange(1 + (grip.Y == 0 ? -delta.Y : delta.Y) / Math.Max(.1, dragBounds.Height), .08, 12);
            if ((modifiers & ModifierKeys.Shift) != 0 && grip.X != .5 && grip.Y != .5) sx = sy = Math.Max(sx, sy);
            matrix.ScaleAt(sx, sy, anchorX, anchorY);
        }
        return FitSelectionTransform(dragBounds, matrix);
    }

    private Matrix FitSelectionTransform(Rect bounds, Matrix matrix)
    {
        var transformed = new MatrixTransform(matrix).TransformBounds(bounds);
        if (transformed.Width > canvas.Width || transformed.Height > canvas.Height) return Matrix.Identity;
        double x = transformed.Left < 0 ? -transformed.Left : Math.Min(0, canvas.Width - transformed.Right);
        double y = transformed.Top < 0 ? -transformed.Top : Math.Min(0, canvas.Height - transformed.Bottom);
        matrix.Translate(x, y);
        return matrix;
    }

    private static Point Center(Rect bounds) { return new Point(bounds.Left + bounds.Width / 2, bounds.Top + bounds.Height / 2); }
    private static double KeepInRange(double value, double low, double high) { return low > high ? 0 : Math.Max(low, Math.Min(high, value)); }

    private void ApplyPicking(Point position)
    {
        var objects = PageItems().Where(MatchesFilter).ToArray();
        var candidates = new List<PageItem>();
        var mode = book.Tools.SelectionMode;
        if (mode == SelectionStyle.Object || (position - selectionStart).Length < 5 / pageScale.ScaleX && selectionPath.Count < 5)
        {
            var hit = objects.LastOrDefault(item => item.Hit(position, 5 / pageScale.ScaleX));
            if (hit != null) candidates.Add(hit);
        }
        else
        {
            var bounds = new Rect(selectionStart, position);
            var path = mode == SelectionStyle.Rectangle ? new List<Point> { bounds.TopLeft, bounds.TopRight, bounds.BottomRight, bounds.BottomLeft }
                : selectionPath.Concat(new[] { position }).ToList();
            if (path.Count >= 3)
            {
                var polygon = PageItem.Polygon(path, true);
                candidates.AddRange(objects.Where(item => item.InSelection(path, polygon)));
            }
        }
        var groups = new HashSet<string>(candidates.Select(item => item.Group).Where(group => !string.IsNullOrEmpty(group)));
        var keys = new HashSet<object>(candidates.Select(item => item.Key));
        var expanded = objects.Where(item => keys.Contains(item.Key) || !string.IsNullOrEmpty(item.Group) && groups.Contains(item.Group)).ToArray();
        if ((selectionModifiers & ModifierKeys.Control) != 0)
        {
            if (expanded.Length > 0 && expanded.All(item => selection.Contains(item.Key)))
                selection.ExceptWith(expanded.Select(item => item.Key));
            else selection.UnionWith(expanded.Select(item => item.Key));
        }
        else if ((selectionModifiers & ModifierKeys.Shift) != 0) selection.UnionWith(expanded.Select(item => item.Key));
        else SelectItems(expanded);
    }

    private bool MatchesFilter(PageItem item) { return (book.Tools.SelectionFilters & item.Kind) != 0; }

    private void TransformSelection(PageItem[] items, Matrix matrix)
    {
        if (matrix.IsIdentity || items.Length == 0) return;
        foreach (var item in items.Where(item => !item.Locked))
        {
            if (item.Stroke != null) item.Stroke.Transform(matrix, true);
            else
            {
                var placement = item.Transform;
                placement.Append(matrix);
                item.Transform = placement;
            }
        }
        Commit();
    }

    private void RotateSelection(double degrees)
    {
        var items = SelectedItems().Where(item => !item.Locked).ToArray();
        if (items.Length == 0) return;
        var bounds = ObjectBounds(items);
        var center = Center(bounds);
        var matrix = Matrix.Identity;
        matrix.RotateAt(degrees, center.X, center.Y);
        TransformSelection(items, FitSelectionTransform(bounds, matrix));
    }

    private void DeleteSelection()
    {
        var items = SelectedItems().Where(item => !item.Locked).ToArray();
        if (items.Length == 0) return;
        canvas.Select(new StrokeCollection(), new UIElement[0]);
        foreach (var item in items)
        {
            selection.Remove(item.Key);
            if (item.Stroke != null) canvas.Strokes.Remove(item.Stroke);
            else canvas.Children.Remove(item.Element);
        }
        Commit();
    }

    private void RecolorSelection()
    {
        var items = SelectedItems().Where(item => !item.Locked).ToArray();
        if (items.Length == 0) return;
        var initial = items.FirstOrDefault(item => item.Kind != ObjectFilter.Image);
        Color shown = initial == null ? Accent.Color : initial.DisplayColor(paperTone);
        shown.A = 255;
        var panel = PopoverPanel("Color", 200);
        var row = new UniformGrid { Columns = 5, Margin = new Thickness(4, 0, 4, 4) };
        panel.Children.Add(row);
        for (int i = 0; i < InkShades.Length; i++)
        {
            var color = (Color)ColorConverter.ConvertFromString(InkShades[i]);
            row.Children.Add(Swatch(InkShadeNames[i], color, initial != null && color == shown, delegate { ClosePopover(); RecolorObjects(items, color); }));
        }
        row.Children.Add(DockButton(PlusIcon, "Custom color", delegate
        {
            ClosePopover();
            var chosen = ChooseColor("Selection color", shown);
            if (chosen.HasValue) RecolorObjects(items, chosen.Value);
        }));
        ShowPopover(selectionColor, panel, PlacementMode.Top);
    }

    private void RecolorObjects(IEnumerable<PageItem> items, Color color)
    {
        foreach (var item in items.Where(item => !item.Locked))
        {
            if (item.Stroke != null)
            {
                color.A = item.Stroke.DrawingAttributes.Color.A;
                item.Stroke.DrawingAttributes.Color = color;
            }
            else if (item.Kind == ObjectFilter.Text) ((PageText)item.Placement).Color = AppearanceMath.Hex(color);
            else
            {
                var picture = (Picture)item.Placement;
                picture.Tint = AppearanceMath.Hex(color);
                ((Image)item.Element).Source = LoadPicture(picture);
            }
        }
        Commit();
    }

    private static BitmapSource LoadPicture(Picture picture)
    {
        var source = DecodeImage(picture.Bytes);
        Color color;
        if (!AppearanceMath.TryColor(picture.Tint, out color)) return source;
        var image = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        int stride = checked(image.PixelWidth * 4);
        byte[] pixels = new byte[checked(image.PixelHeight * stride)];
        image.CopyPixels(pixels, stride, 0);
        for (int i = 0; i < pixels.Length; i += 4)
        {
            pixels[i] = (byte)((pixels[i] * 72 + color.B * 28 + 50) / 100);
            pixels[i + 1] = (byte)((pixels[i + 1] * 72 + color.G * 28 + 50) / 100);
            pixels[i + 2] = (byte)((pixels[i + 2] * 72 + color.R * 28 + 50) / 100);
        }
        var tinted = BitmapSource.Create(image.PixelWidth, image.PixelHeight, source.DpiX, source.DpiY, PixelFormats.Bgra32, null, pixels, stride);
        tinted.Freeze();
        return tinted;
    }

    private void SetSelectionWidth(PageItem[] items, double width)
    {
        ResizeInk(items, width);
        Commit();
    }

    private static void ResizeInk(PageItem[] items, double width)
    {
        foreach (var item in items.Where(item => !item.Locked && item.Stroke != null))
        {
            var pen = item.Stroke.DrawingAttributes;
            double aspect = pen.Height / pen.Width;
            pen.Width = width;
            pen.Height = Math.Max(.1, Math.Min(500, width * aspect));
        }
    }

    private void SetGroup(PageItem[] items, bool grouped)
    {
        if (items.Length == 0) return;
        var group = grouped ? Guid.NewGuid().ToString("N") : null;
        foreach (var item in items.Where(item => !item.Locked)) item.Group = group;
        Commit();
    }

    private void SetLocked(PageItem[] items, bool locked)
    {
        if (items.Length == 0) return;
        foreach (var item in items) item.Locked = locked;
        Commit();
    }

    private void ReorderSelection(PageItem[] items, bool front)
    {
        var keys = new HashSet<object>(items.Where(item => !item.Locked).Select(item => item.Key));
        if (keys.Count == 0) return;
        var sorted = PageItems().ToArray();
        int layer = 0;
        foreach (var item in sorted.OrderBy(item => keys.Contains(item.Key) == front ? 1 : 0)) item.Layer = layer++;
        Commit();
    }

    private void ShowSelectionActions(Button anchor)
    {
        var items = SelectedItems().ToArray();
        if (items.Length == 0) return;
        var editable = items.Where(item => !item.Locked).ToArray();
        var panel = PopoverPanel(items.Length == 1 ? "1 item selected" : items.Length + " items selected", 232);
        var stroke = editable.FirstOrDefault(item => item.Stroke != null);
        if (stroke != null)
        {
            var thickness = new StackPanel { Margin = new Thickness(9, 0, 9, 6) };
            panel.Children.Add(thickness);
            PaperSlider(thickness, "Ink thickness", .75, 56, Math.Max(.75, Math.Min(56, stroke.Stroke.DrawingAttributes.Width)), .25, " px", delegate(double width)
            {
                // Shown while dragging and kept as one undo step when the menu closes.
                ResizeInk(editable, width);
                RebuildPageArt();
                pendingGesture = true;
            });
            panel.Children.Add(MenuLine());
        }
        Action<string, string, Action, bool> add = (label, icon, action, enabled) =>
        {
            var row = PopoverAction(label, icon, action);
            row.IsEnabled = enabled;
            panel.Children.Add(row);
        };
        if (editable.Length == 1 && editable[0].Kind == ObjectFilter.Text) add("Edit text…", TextIcon, delegate { EditPageText(editable[0]); }, true);
        add("Rotate left", RotateLeftIcon, delegate { RotateSelection(-90); }, editable.Length > 0);
        add("Rotate right", RotateRightIcon, delegate { RotateSelection(90); }, editable.Length > 0);
        panel.Children.Add(MenuLine());
        add("Bring to front", UpIcon, delegate { ReorderSelection(items, true); }, editable.Length > 0);
        add("Send to back", DownIcon, delegate { ReorderSelection(items, false); }, editable.Length > 0);
        panel.Children.Add(MenuLine());
        if (editable.Any(item => !string.IsNullOrEmpty(item.Group))) add("Ungroup", GroupIcon, delegate { SetGroup(editable, false); }, true);
        else add("Group", GroupIcon, delegate { SetGroup(editable, true); }, editable.Length > 1);
        bool lockItems = items.Any(item => !item.Locked);
        add(lockItems ? "Lock" : "Unlock", LockIcon, delegate { SetLocked(items, lockItems); }, true);
        ShowPopover(anchor, panel, PlacementMode.Top);
        if (popover != null) popover.Closed += delegate { FinishGesture(); };
    }

    private void ShowSelectionTools(Button anchor)
    {
        if (tool != "Lasso") SetTool("Lasso");
        var panel = PopoverPanel("Selection tools", 246);
        foreach (var mode in new[] { SelectionStyle.Freehand, SelectionStyle.Rectangle, SelectionStyle.Object })
        {
            var choice = mode;
            string label = mode == SelectionStyle.Freehand ? "Freehand lasso" : mode == SelectionStyle.Rectangle ? "Box" : "Individual object";
            string glyph = mode == SelectionStyle.Freehand ? LassoIcon : mode == SelectionStyle.Rectangle ? RectangleSelectIcon : ObjectSelectIcon;
            var button = PopoverAction(label, glyph, delegate { book.Tools.SelectionMode = choice; ApplyToolMode(); ScheduleSave(); });
            if (book.Tools.SelectionMode == mode) button.Background = AccentLight;
            panel.Children.Add(button);
        }
        panel.Children.Add(MenuLine());
        var filters = new StackPanel { Margin = new Thickness(9, 0, 9, 4) };
        panel.Children.Add(filters);
        Field(filters, "Include in selection");
        for (int i = 0; i < 5; i++)
        {
            var flag = (ObjectFilter)(1 << i);
            string label = new[] { "Handwriting", "Highlights", "Images", "Shapes", "Text" }[i];
            var check = Check(filters, label, (book.Tools.SelectionFilters & flag) != 0);
            check.Click += delegate
            {
                if (check.IsChecked == true) book.Tools.SelectionFilters |= flag;
                else book.Tools.SelectionFilters &= ~flag;
                SelectItems(SelectedItems().Where(MatchesFilter));
                ScheduleSave();
            };
        }
        panel.Children.Add(MenuLine());
        panel.Children.Add(PopoverAction("Add text…", TextIcon, delegate { EditPageText(null); }));
        ShowPopover(anchor, panel);
    }

    private void AddTextElement(PageText data)
    {
        canvas.Children.Add(CreateTextElement(data));
    }

    private static FrameworkElement CreateTextElement(PageText data)
    {
        data = data.Copy();
        var element = new TextBlock { Width = data.Width, Height = data.Height, Tag = data, Opacity = 0, IsHitTestVisible = false };
        new PageItem(element).Transform = data.Matrix;
        return element;
    }

    private static void SizeText(PageText text)
    {
        var layout = PageItem.FormatText(text, Brushes.Black);
        text.Height = Math.Max(2, layout.Height);
        text.Width = Math.Max(2, Math.Min(text.Width, layout.WidthIncludingTrailingWhitespace + 2));
    }

    private void EditPageText(PageItem existing)
    {
        var data = existing == null ? new PageText { Width = 340, Height = 28 } : existing.TextCopy();
        var panel = new StackPanel { Margin = new Thickness(18) };
        var window = ToolWindow(existing == null ? "Add text" : "Edit text", panel, 560, 475);
        var text = Input(panel, "Text", data.Text);
        text.AcceptsReturn = true;
        text.TextWrapping = TextWrapping.Wrap;
        text.Height = 146;
        text.MaxLength = 8000;
        PaperSlider(panel, "Text size", 8, 96, data.FontSize, 1, " px", value => { data.FontSize = value; });
        var save = ReviewAction(panel, "Apply text", true, delegate
        {
            if (string.IsNullOrWhiteSpace(text.Text)) return;
            data.Text = text.Text;
            data.Width = Math.Max(120, Math.Min(canvas.Width - 30, Math.Max(340, data.Width)));
            SizeText(data);
            if (existing == null)
            {
                var viewport = VisiblePageBounds();
                data.X = viewport.IsEmpty ? 40 : Math.Min(Math.Max(5, canvas.Width - data.Width - 5), viewport.Left + 35);
                data.Y = viewport.IsEmpty ? 30 : Math.Max(5, viewport.Top + 35);
                data.Layer = nextObjectLayer++;
            }
            else
            {
                canvas.Children.Remove(existing.Element);
                data.Matrix = existing.Transform;
            }
            AddTextElement(data);
            var item = new PageItem((FrameworkElement)canvas.Children[canvas.Children.Count - 1]);
            PlaceObjectsOnPage(new[] { item });
            SelectItems(new[] { item });
            Commit();
            window.Close();
        });
        ReviewAction(panel, "Cancel", false, window.Close).IsCancel = true;
        save.IsEnabled = !string.IsNullOrWhiteSpace(text.Text);
        text.TextChanged += delegate { save.IsEnabled = !string.IsNullOrWhiteSpace(text.Text); };
        window.Loaded += delegate { text.Focus(); };
        window.ShowDialog();
    }

    private NoteContent SelectionPayload()
    {
        var payload = new NoteContent();
        var strokes = new StrokeCollection();
        foreach (var item in SelectedItems())
        {
            if (item.Stroke != null) strokes.Add(item.Stroke);
            else if (item.Kind == ObjectFilter.Image) payload.Pictures.Add(item.PictureCopy());
            else payload.TextObjects.Add(item.TextCopy());
        }
        payload.StoredInk = InkSnapshot.Capture(strokes);
        return payload;
    }

    private void CopySelection()
    {
        if (!SelectedItems().Any()) return;
        var payload = SelectionPayload();
        try
        {
            using (var writer = new StringWriter())
            {
                SelectionSerializer.Serialize(writer, payload);
                var clipboard = new DataObject(ObjectClipboardFormat, writer.ToString());
                if (payload.TextObjects.Count == 1 && payload.StoredInk == null && payload.Pictures.Count == 0)
                    clipboard.SetText(payload.TextObjects[0].Text);
                Clipboard.SetDataObject(clipboard, true);
            }
            clipboardFallback = null;
            SetStatus("Copied selection.");
        }
        catch (ExternalException) { clipboardFallback = payload; SetStatus("Copied within Noteleaf. Windows clipboard is busy."); }
        catch (UnauthorizedAccessException) { clipboardFallback = payload; SetStatus("Copied within Noteleaf. Windows clipboard is unavailable."); }
    }

    private void DuplicateSelection()
    {
        if (SelectedItems().Any()) PastePayload(SelectionPayload(), true);
    }

    private void PasteObjectsOrImage()
    {
        try
        {
            var serialized = Clipboard.GetData(ObjectClipboardFormat) as string;
            if (serialized != null)
            {
                using (var reader = XmlReader.Create(new StringReader(serialized), new XmlReaderSettings
                    { DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 80000000, XmlResolver = null }))
                    PastePayload((NoteContent)SelectionSerializer.Deserialize(reader), false);
                return;
            }
            if (ClipboardHasImage()) { PasteImage(); return; }
            if (Clipboard.ContainsText())
            {
                var value = Clipboard.GetText();
                if (!string.IsNullOrWhiteSpace(value))
                {
                    var text = new PageText { Text = value.Substring(0, Math.Min(8000, value.Length)), Width = 340 };
                    SizeText(text);
                    var payload = new NoteContent();
                    payload.TextObjects.Add(text);
                    PastePayload(payload, false);
                    return;
                }
            }
            if (clipboardFallback != null) PastePayload(clipboardFallback, false);
            else PasteImage();
        }
        catch (ExternalException error)
        { if (clipboardFallback == null) SetStatus("Could not paste. " + error.Message); else PastePayload(clipboardFallback, false); }
        catch (UnauthorizedAccessException error)
        { if (clipboardFallback == null) SetStatus("Could not paste. " + error.Message); else PastePayload(clipboardFallback, false); }
        catch (Exception error) { SetStatus("Could not paste. " + error.Message); }
    }

    private void PastePayload(NoteContent payload, bool duplicate)
    {
        var added = new List<PageItem>();
        // Decode and build the entire paste before changing the page.
        var strokes = payload.StoredInk == null ? new StrokeCollection() : payload.StoredInk.Restore();
        foreach (var stroke in strokes) added.Add(new PageItem(new PageStroke(stroke)));
        foreach (var image in payload.Pictures) added.Add(new PageItem(CreatePictureElement(image)));
        foreach (var text in payload.TextObjects) added.Add(new PageItem(CreateTextElement(text)));
        if (added.Count == 0) return;
        var bounds = ObjectBounds(added);
        if (bounds.IsEmpty || double.IsInfinity(bounds.Width) || double.IsInfinity(bounds.Height)) return;
        var target = VisiblePageBounds();
        double x = duplicate || target.IsEmpty ? bounds.Left + 16 : target.Left + Math.Min(32, target.Width / 6);
        double y = duplicate || target.IsEmpty ? bounds.Top + 16 : target.Top + Math.Min(32, target.Height / 6);
        double scale = Math.Min(1, (canvas.Width - 12) / Math.Max(1, bounds.Width));
        if (paperOptions.Mode == SheetMode.Fixed) scale = Math.Min(scale, (canvas.Height - 12) / Math.Max(1, bounds.Height));
        var matrix = new Matrix(scale, 0, 0, scale, 0, 0);
        x = KeepInRange(x, 0, canvas.Width - bounds.Width * scale);
        y = paperOptions.Mode == SheetMode.Fixed ? KeepInRange(y, 0, canvas.Height - bounds.Height * scale) : Math.Max(0, y);
        matrix.Translate(x - bounds.Left * scale, y - bounds.Top * scale);
        var groups = new Dictionary<string, string>();
        var ordered = added.OrderBy(item => item.Layer).ToArray();
        int layer = nextObjectLayer;
        foreach (var item in ordered)
        {
            if (!string.IsNullOrEmpty(item.Group))
            {
                string id;
                if (!groups.TryGetValue(item.Group, out id)) groups.Add(item.Group, id = Guid.NewGuid().ToString("N"));
                item.Group = id;
            }
            item.Layer = layer++;
            item.Locked = false;
            if (item.Stroke != null) item.Stroke.Transform(matrix, true);
            else
            {
                var placement = item.Transform;
                placement.Append(matrix);
                item.Transform = placement;
            }
        }
        foreach (var item in ordered)
            if (item.Stroke != null) canvas.Strokes.Add(item.Stroke);
            else canvas.Children.Add(item.Element);
        nextObjectLayer = layer;
        PlaceObjectsOnPage(added);
        if (tool != "Lasso") SetTool("Lasso");
        SelectItems(added);
        Commit();
    }

    private void PlaceObjectsOnPage(IEnumerable<PageItem> items)
    {
        var bounds = ObjectBounds(items);
        if (bounds.IsEmpty) return;
        if (paperOptions.Mode != SheetMode.Fixed && bounds.Bottom > canvas.Height) ExtendPaperHeight(bounds.Bottom + 12);
        if (new Rect(0, 0, canvas.Width, canvas.Height).Contains(bounds)) return;
        double scale = Math.Min(1, Math.Min(canvas.Width / Math.Max(1, bounds.Width), canvas.Height / Math.Max(1, bounds.Height)));
        var target = new Point(KeepInRange(bounds.Left, 0, canvas.Width - bounds.Width * scale),
            KeepInRange(bounds.Top, 0, canvas.Height - bounds.Height * scale));
        var correction = new Matrix(scale, 0, 0, scale, target.X - bounds.Left * scale, target.Y - bounds.Top * scale);
        foreach (var item in items)
        {
            if (item.Stroke != null) item.Stroke.Transform(correction, true);
            else
            {
                var transform = item.Transform;
                transform.Append(correction);
                item.Transform = transform;
            }
        }
    }

    private bool HandleSelectionShortcut(Key key, ModifierKeys modifiers)
    {
        bool delete = (key == Key.Delete || key == Key.Back) && modifiers == ModifierKeys.None;
        if (!canvas.IsKeyboardFocusWithin && selection.Count == 0) return false;
        if (imageMoveMode)
        {
            if (!delete || quickDrag != QuickDrag.None) return false;
            DeleteFramed();
            return true;
        }
        if (tool != "Lasso") return false;
        if (delete) DeleteSelection();
        else if (key == Key.C && modifiers == ModifierKeys.Control) CopySelection();
        else if (key == Key.D && modifiers == ModifierKeys.Control) DuplicateSelection();
        else if (key == Key.A && modifiers == ModifierKeys.Control) SelectItems(PageItems().Where(MatchesFilter));
        else if (key == Key.Escape && selectionAction != SelectionAction.None)
        {
            CancelSelectionGesture();
            if (canvas.IsMouseCaptured) canvas.ReleaseMouseCapture();
        }
        else return false;
        return true;
    }

    private sealed class SelectionSurface : FrameworkElement
    {
        private readonly Noteleaf owner;
        internal SelectionSurface(Noteleaf owner) { this.owner = owner; IsHitTestVisible = false; ClipToBounds = true; }

        protected override void OnRender(DrawingContext drawing)
        {
            if (owner.current == null) return;
            var map = owner.canvas.TransformToVisual(this);
            var pen = new Pen(AccentBorder, 1.5);
            if (owner.holdPreview != null)
                drawing.DrawGeometry(null, new Pen(AccentBorder, 2.5), PageItem.Polygon(owner.holdPreview.Select(map.Transform), false));
            if (owner.eraserPointer.HasValue)
            {
                double radius = owner.EffectiveEraserSize * owner.pageScale.ScaleX / 2;
                drawing.DrawEllipse(null, pen, map.Transform(owner.eraserPointer.Value), radius, radius);
            }
            if (owner.imageMoveMode) { owner.DrawImageFrame(drawing, map); return; }
            if (owner.tool != "Lasso" || owner.IsPanning) return;
            var viewport = owner.VisiblePageBounds();
            if (viewport.IsEmpty) return;
            drawing.PushClip(new RectangleGeometry(map.TransformBounds(viewport)));
            if (owner.selectionAction == SelectionAction.Select && owner.selectionPath.Count > 1)
            {
                var trace = owner.selectionPath.Select(map.Transform).ToArray();
                if (owner.book.Tools.SelectionMode == SelectionStyle.Rectangle)
                    DrawSelectionBox(drawing, pen, new Rect(trace[0], trace.Last()));
                else if (owner.book.Tools.SelectionMode == SelectionStyle.Freehand)
                    drawing.DrawGeometry(null, pen, PageItem.Polygon(trace, false));
            }
            else if (owner.selection.Count > 0)
            {
                var items = owner.SelectedItems().ToArray();
                var bounds = ObjectBounds(items);
                if (!bounds.IsEmpty)
                {
                    var transform = owner.dragMatrix;
                    foreach (var item in items.Where(item => item.Bounds.IntersectsWith(viewport)))
                    {
                        var points = item.Outline().Select(point => map.Transform(item.Locked ? point : transform.Transform(point)));
                        drawing.DrawGeometry(null, new Pen(item.Locked ? Muted : AccentBorder, 1) { DashStyle = DashStyles.Dash }, PageItem.Polygon(points, true));
                    }
                    var editable = ObjectBounds(items.Where(item => !item.Locked));
                    if (!editable.IsEmpty)
                    {
                        var view = map.TransformBounds(new MatrixTransform(transform).TransformBounds(editable));
                        drawing.DrawRectangle(null, pen, view);
                        foreach (var handle in ResizeHandles)
                        {
                            double x = view.Left + view.Width * handle.X, y = view.Top + view.Height * handle.Y;
                            drawing.DrawRoundedRectangle(White, pen, new Rect(x - 3.5, y - 3.5, 7, 7), 1, 1);
                        }
                        var knob = new Point(view.Left + view.Width / 2, view.Top - 22);
                        drawing.DrawLine(pen, new Point(knob.X, view.Top), knob);
                        drawing.DrawEllipse(White, pen, knob, 4.5, 4.5);
                    }
                }
            }
            drawing.Pop();
        }
    }
}
