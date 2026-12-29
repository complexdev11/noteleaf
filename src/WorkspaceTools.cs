using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

internal sealed partial class Noteleaf
{
    private const string SearchIcon = "M16,10 A6,6 0 1 0 4,10 A6,6 0 1 0 16,10 M14.5,14.5 L20,20";
    private const string CopyIcon = "M8,8 L20,8 L20,21 L8,21 Z M16,8 L16,3 L4,3 L4,16 L8,16";
    private const string DuplicateIcon = "M8,8 L21,8 L21,21 L8,21 Z M14.5,11.5 L14.5,17.5 M11.5,14.5 L17.5,14.5 M16,8 L16,3 L3,3 L3,16 L8,16";
    private const string DropletIcon = "M12,3 C12,3 5,10.5 5,15 A7,7 0 0 0 19,15 C19,10.5 12,3 12,3 Z M9,15.5 A3,3 0 0 0 12,18.5";
    private const string RectangleSelectIcon = "M3,8 L3,4 L7,4 M10,4 L14,4 M17,4 L21,4 L21,8 M21,11 L21,13 M21,16 L21,20 L17,20 M14,20 L10,20 M7,20 L3,20 L3,16 M3,13 L3,11";
    private const string ObjectSelectIcon = "M5,3 L19,12 L12.5,13.5 L9.5,20 Z";
    private const string KeyboardIcon = "M2,6 L22,6 L22,18 L2,18 Z M6,10 L6.1,10 M10,10 L10.1,10 M14,10 L14.1,10 M18,10 L18.1,10 M7,14.5 L17,14.5";

    private static readonly string[] ShapeKinds =
    {
        "Line", "Arrow", "Double arrow", "Rectangle", "Ellipse", "Triangle",
        "Right triangle", "Diamond", "Axes", "Quadrant", "Sine wave", "Parabola"
    };

    private readonly TextBox searchBox = CreateTextInput();
    private readonly TextBlock pagesCaption = Label("Pages", 12, Muted, FontWeights.SemiBold);
    private bool TypingText { get { return titleBox.IsKeyboardFocusWithin || searchBox.IsKeyboardFocusWithin || librarySearch.IsKeyboardFocusWithin || jumpBox.IsKeyboardFocusWithin; } }

    // Shift can be pressed before or during a stroke. Once engaged the stroke stays straight until the pen lifts.
    private Point? inkStart;
    private Point inkLast;
    private bool shiftLine, axisSettled;
    private int inkGeneration;

    private static bool ShiftOnly { get { return Keyboard.Modifiers == ModifierKeys.Shift; } }

    private void SetupShiftLines()
    {
        canvas.AddHandler(PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler(delegate(object sender, MouseButtonEventArgs e)
        { if (e.StylusDevice == null && !book.Tools.Handwriting.PenOnly) BeginInkTrack(e.GetPosition(canvas)); }), true);
        canvas.AddHandler(PreviewMouseMoveEvent, new MouseEventHandler(delegate(object sender, MouseEventArgs e)
        { if (e.StylusDevice == null && e.LeftButton == MouseButtonState.Pressed) TrackInk(e.GetPosition(canvas)); }), true);
        canvas.AddHandler(PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler(delegate(object sender, MouseButtonEventArgs e)
        { if (e.StylusDevice == null) EndInkTrack(e.GetPosition(canvas)); }), true);
        canvas.AddHandler(Stylus.PreviewStylusDownEvent, new StylusDownEventHandler(delegate(object sender, StylusDownEventArgs e)
        { if (!e.Inverted && e.StylusDevice.TabletDevice.Type == TabletDeviceType.Stylus) BeginInkTrack(e.GetPosition(canvas)); }), true);
        canvas.AddHandler(Stylus.PreviewStylusMoveEvent, new StylusEventHandler(delegate(object sender, StylusEventArgs e)
        { TrackInk(e.GetPosition(canvas)); }), true);
        canvas.AddHandler(Stylus.PreviewStylusUpEvent, new StylusEventHandler(delegate(object sender, StylusEventArgs e)
        { EndInkTrack(e.GetPosition(canvas)); }), true);
        PreviewKeyDown += delegate(object sender, KeyEventArgs e)
        {
            if (e.IsRepeat || e.Key != Key.LeftShift && e.Key != Key.RightShift || !ShiftOnly || tool != "Pen" || TypingText) return;
            canvas.HideWetInk(true);
            if (inkStart.HasValue) EngageShiftLine();
        };
        PreviewKeyUp += delegate(object sender, KeyEventArgs e)
        {
            if ((e.Key == Key.LeftShift || e.Key == Key.RightShift) && !shiftLine) canvas.HideWetInk(false);
        };
        Deactivated += delegate { ClearShiftLine(); };
    }

    private void BeginInkTrack(Point at)
    {
        inkGeneration++;
        ClearShiftLine();
        if (current == null || tool != "Pen" || IsPanning || imageMoveMode || RingOpen || quickDrag != QuickDrag.None) return;
        inkStart = inkLast = at;
        if (ShiftOnly) EngageShiftLine();
    }

    private void EngageShiftLine()
    {
        if (shiftLine || !inkStart.HasValue) return;
        shiftLine = true;
        canvas.HideWetInk(true);
        ResetHold();
        ResetAxis();
        UpdateAxisLine(inkStart.Value, inkLast);
    }

    private void TrackInk(Point at)
    {
        if (!inkStart.HasValue) return;
        inkLast = at;
        if (shiftLine) UpdateAxisLine(inkStart.Value, at);
    }

    private void EndInkTrack(Point at)
    {
        if (!inkStart.HasValue) return;
        TrackInk(at);
        int ended = inkGeneration;
        // InkCanvas raises StrokeCollected after this event. Clean up only if it did not.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate { if (inkGeneration == ended) ClearShiftLine(); }));
    }

    private bool TakeShiftLine(Stroke source)
    {
        bool straight = shiftLine && axisPreview != null;
        if (straight)
        {
            source.StylusPoints = axisPreview.StylusPoints.Clone();
            source.DrawingAttributes.IgnorePressure = true;
            source.DrawingAttributes.FitToCurve = false;
        }
        ClearShiftLine();
        return straight;
    }

    private void ResetAxis()
    {
        horizontalAxis = null;
        axisSettled = false;
        axisPreview = null;
        if (axisLayer != null) axisLayer.InvalidateVisual();
    }

    private void ClearShiftLine()
    {
        inkStart = null;
        if (shiftLine) { shiftLine = false; ResetAxis(); }
        canvas.HideWetInk(RingOpen || ShiftOnly && IsActive && tool == "Pen" && !TypingText);
    }

    // Follow the pen's dominant direction until it has clearly left the start point, so a small wobble cannot pick the axis.
    private void UpdateAxisLine(Point start, Point at)
    {
        Vector delta = at - start;
        double travel = delta.Length * pageScale.ScaleX;
        if (!axisSettled && travel >= 4)
        {
            horizontalAxis = Math.Abs(delta.X) >= Math.Abs(delta.Y);
            axisSettled = travel >= 24;
        }
        if (!horizontalAxis.HasValue) return;
        var end = OrthogonalEnd(start, at, horizontalAxis.Value, new Size(canvas.Width, canvas.Height));
        axisPreview = (end - start).Length * pageScale.ScaleX < 2 ? null : CreateAxisLine(start, end);
        axisLayer.InvalidateVisual();
    }

    private static Point ConstrainShape(string kind, Point start, Point end, Size sheet)
    {
        Vector delta = end - start;
        if (kind == "Line" || kind == "Arrow" || kind == "Double arrow")
            return OrthogonalEnd(start, end, Math.Abs(delta.X) >= Math.Abs(delta.Y), sheet);
        double signX = delta.X < 0 ? -1 : 1, signY = delta.Y < 0 ? -1 : 1;
        double side = Math.Max(Math.Abs(delta.X), Math.Abs(delta.Y));
        side = Math.Min(side, Math.Min(signX < 0 ? start.X : sheet.Width - start.X, signY < 0 ? start.Y : sheet.Height - start.Y));
        return new Point(start.X + signX * side, start.Y + signY * side);
    }

    private static IEnumerable<Point> AcademicShape(string kind, Point start, Point end)
    {
        var bounds = new Rect(start, end);
        double centerX = bounds.Left + bounds.Width / 2, centerY = bounds.Top + bounds.Height / 2;
        double head = Math.Min(13, Math.Max(bounds.Width, bounds.Height) * .12), wing = head * .5;
        switch (kind)
        {
            case "Double arrow":
                Vector along = end - start;
                double size = Math.Min(21, along.Length * .3);
                along.Normalize();
                var side = new Vector(-along.Y, along.X) * (size * .48);
                Point tail = start + along * size, tip = end - along * size;
                return new[] { tail + side, start, tail - side, start, end, tip + side, end, tip - side };
            case "Right triangle":
                return new[] { start, new Point(start.X, end.Y), end, start };
            case "Diamond":
                var top = new Point(centerX, bounds.Top);
                return new[] { top, new Point(bounds.Right, centerY), new Point(centerX, bounds.Bottom), new Point(bounds.Left, centerY), top };
            case "Axes":
                var right = new Point(bounds.Right, centerY);
                return new[] { new Point(bounds.Left, centerY), right, new Point(right.X - head, centerY - wing), right,
                    new Point(right.X - head, centerY + wing), right, new Point(centerX, centerY), new Point(centerX, bounds.Bottom), top = new Point(centerX, bounds.Top),
                    new Point(centerX - wing, top.Y + head), top, new Point(centerX + wing, top.Y + head) };
            case "Quadrant":
                double x = bounds.Left + wing, y = bounds.Bottom - wing;
                var up = new Point(x, bounds.Top);
                var across = new Point(bounds.Right, y);
                return new[] { new Point(x - wing, up.Y + head), up, new Point(x + wing, up.Y + head), up, new Point(x, y), across,
                    new Point(across.X - head, y - wing), across, new Point(across.X - head, y + wing) };
            case "Sine wave":
                return Enumerable.Range(0, 97).Select(i => new Point(bounds.Left + bounds.Width * i / 96,
                    centerY - Math.Sin(i * Math.PI / 24) * bounds.Height / 2));
            case "Parabola":
                return Enumerable.Range(0, 65).Select(i =>
                {
                    double t = i / 32.0 - 1;
                    return new Point(bounds.Left + bounds.Width * i / 64, end.Y + (start.Y - end.Y) * t * t);
                });
            default: return null;
        }
    }

    private void ShowShapes()
    {
        var panel = PopoverPanel("Shapes", 328);
        var tiles = new UniformGrid { Columns = 4 };
        panel.Children.Add(tiles);
        foreach (string name in ShapeKinds)
        {
            string kind = name;
            var preview = new System.Windows.Shapes.Path
            {
                Data = PageItem.Polygon(ShapePoints(kind, new Point(0, 0), new Point(34, 24)), false), Stroke = Ink, StrokeThickness = 1.6,
                StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                Width = 38, Height = 28, Stretch = Stretch.None, HorizontalAlignment = HorizontalAlignment.Center
            };
            tiles.Children.Add(PreviewTile(preview, kind, tool == "Shape" && shapeKind == kind, delegate { shapeKind = kind; SetTool("Shape"); }));
        }
        panel.Children.Add(Label("Hold Shift for straight lines, squares and circles.", Ui.Caption, Muted, FontWeights.Normal, new Thickness(8, 7, 8, 7)));
        panel.Children.Add(MenuLine());
        panel.Children.Add(PopoverAction("Draw and hold to make shapes…", GestureIcon, delegate { ShowSettings("Gestures"); }));
        ShowPopover(shapeButton, panel);
    }

    private Button PreviewTile(FrameworkElement preview, string label, bool selected, Action action)
    {
        var tile = PopoverAction(label, null, action);
        tile.Height = 66;
        tile.Margin = new Thickness(2);
        tile.Padding = new Thickness(2);
        tile.ToolTip = null;
        tile.HorizontalContentAlignment = HorizontalAlignment.Center;
        tile.Background = selected ? AccentLight : Brushes.Transparent;
        tile.Template = ButtonTemplate(radius: Ui.RadiusControl);
        System.Windows.Automation.AutomationProperties.SetName(tile, label);
        System.Windows.Automation.AutomationProperties.SetItemStatus(tile, selected ? "Selected" : "");
        var content = new StackPanel();
        content.Children.Add(preview);
        var caption = Label(label, 11, selected ? AccentText : Muted, selected ? FontWeights.SemiBold : FontWeights.Normal, new Thickness(0, 5, 0, 0));
        caption.HorizontalAlignment = HorizontalAlignment.Center;
        content.Children.Add(caption);
        tile.Content = content;
        Swell.Content(tile, .08, 1);
        Swell.Choose(tile, selected);
        return tile;
    }

    private static FrameworkElement AppearancePreview(string mode, double height)
    {
        var drawing = new DrawingGroup();
        using (var draw = drawing.Open())
        {
            draw.PushClip(new RectangleGeometry(new Rect(0, 0, 62, 38), 6, 6));
            Action<bool> paint = dark =>
            {
                draw.DrawRectangle(ColorBrush(dark ? "#1B1C1E" : "#E9EAEC"), null, new Rect(0, 0, 62, 38));
                draw.DrawRectangle(ColorBrush(dark ? "#202123" : "#F5F5F6"), null, new Rect(0, 0, 16, 38));
                draw.DrawRoundedRectangle(ColorBrush(dark ? "#626970" : "#B8BEC5"), null, new Rect(3, 6, 10, 3), 1, 1);
                draw.DrawRoundedRectangle(ColorBrush(dark ? "#40454C" : "#D8DADC"), null, new Rect(3, 12, 10, 3), 1, 1);
                draw.DrawRoundedRectangle(ColorBrush(dark ? "#2C2D30" : "#FFFFFF"), null, new Rect(25, 4, 28, 6), 3, 3);
                draw.DrawRectangle(ColorBrush("#FFFEFA"), null, new Rect(22, 14, 34, 24));
                draw.DrawLine(new Pen(ColorBrush("#27253C"), 1.4), new Point(27, 21), new Point(44, 21));
                draw.DrawLine(new Pen(ColorBrush("#27253C"), 1.4), new Point(27, 27), new Point(50, 27));
            };
            paint(mode == "Dark");
            if (mode == "System")
            {
                draw.PushClip(PageItem.Polygon(new[] { new Point(40, 0), new Point(62, 0), new Point(62, 38), new Point(22, 38) }, true));
                paint(true);
                draw.Pop();
            }
            draw.Pop();
            draw.DrawRoundedRectangle(null, new Pen(ColorBrush("#66808891"), 1), new Rect(.5, .5, 61, 37), 6, 6);
        }
        drawing.Freeze();
        return new Image { Source = new DrawingImage(drawing), Width = height * 62 / 38, Height = height, HorizontalAlignment = HorizontalAlignment.Center };
    }

    private UIElement BuildSearch()
    {
        var host = SearchField(searchBox, "Search pages");
        host.Margin = new Thickness(9, 2, 9, 6);
        searchBox.ToolTip = "Search page titles, tags and typed text (Ctrl+F)";
        searchBox.TextChanged += delegate { if (activeSection != null) RebuildPageList(); };
        searchBox.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                searchBox.Clear();
                canvas.Focus();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter)
            {
                var match = SearchPages().FirstOrDefault();
                if (match != null) OpenNote(match);
                e.Handled = true;
            }
        };
        return host;
    }

    private static Grid SearchField(TextBox box, string prompt)
    {
        var host = new Grid { Height = Ui.ControlHeight };
        box.FontSize = Ui.Small;
        box.MaxLength = 80;
        box.Padding = new Thickness(27, 0, 6, 0);
        box.VerticalContentAlignment = VerticalAlignment.Center;
        box.Background = Well;
        box.BorderBrush = Brushes.Transparent;
        System.Windows.Automation.AutomationProperties.SetName(box, prompt);
        host.Children.Add(box);
        var icon = IconGlyph(SearchIcon, Muted, 13);
        icon.HorizontalAlignment = HorizontalAlignment.Left;
        icon.Margin = new Thickness(9, 0, 0, 0);
        icon.IsHitTestVisible = false;
        host.Children.Add(icon);
        var ghost = Label(prompt, Ui.Small, Muted, FontWeights.Normal, new Thickness(29, 0, 0, 0));
        ghost.IsHitTestVisible = false;
        host.Children.Add(ghost);
        box.TextChanged += delegate { ghost.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; };
        return host;
    }

    private void OpenSearch()
    {
        if (LibraryOpen) { librarySearch.Focus(); librarySearch.SelectAll(); return; }
        if (focusView) ToggleFocusView();
        if (book.SidebarHidden) ToggleSidebar();
        searchBox.Focus();
        searchBox.SelectAll();
    }

    private bool Searching { get { return !string.IsNullOrWhiteSpace(searchBox.Text); } }

    private IEnumerable<Note> SearchPages()
    {
        string query = searchBox.Text.Trim();
        if (query.Length == 0) return new Note[0];
        return book.Sections.SelectMany(section => section.Pages).Where(page => PageMatches(page, query));
    }

    private static bool PageMatches(Note page, string query)
    {
        Func<string, bool> matches = text => text != null && text.IndexOf(query, StringComparison.CurrentCultureIgnoreCase) >= 0;
        if (query[0] == '#') return TagsOf(page).Any(tag => matches("#" + tag));
        return matches(DisplayTitle(page)) || TagsOf(page).Any(matches) || page.Content.TextObjects.Any(item => matches(item.Text));
    }

    private void ShowSearchResults()
    {
        var results = SearchPages().ToArray();
        foreach (var page in results)
        {
            AddPageRow(page, SectionNameOf(page));
        }
        if (results.Length == 0)
            pageList.Children.Add(Label("No matching pages", 12, Muted, FontWeights.Normal, new Thickness(6, 7, 0, 0)));
        pageCount.Text = results.Length.ToString();
    }

    private void MovePageOrder(Note page, int offset)
    {
        var pages = activeSection.Pages;
        int index = pages.IndexOf(page), target = index + offset;
        if (index < 0 || target < 0 || target >= pages.Count) return;
        pages.RemoveAt(index);
        pages.Insert(target, page);
        if (current != null) activeSection.ActivePage = Math.Max(0, pages.IndexOf(current));
        RebuildPageList();
        ScheduleSave();
    }

    private void ConfirmDeleteSection(Section section)
    {
        string pages = section.Pages.Count == 1 ? "1 page" : section.Pages.Count + " pages";
        if (ShowNotice("Delete “" + section.Title + "”?", "Its " + pages + " will move to Recently deleted, where you can restore them.",
            "Delete section", "Cancel")) DeleteSection(section);
    }

    private void DeleteSection(Section section)
    {
        int index = book.Sections.IndexOf(section);
        if (index < 0 || book.Sections.Count < 2) return;
        FinishGesture();
        if (section == activeSection) OpenSection(book.Sections[index == 0 ? 1 : index - 1]);
        foreach (var tab in tabs.Where(item => section.Pages.Contains(item.Page)).ToArray()) CloseTab(tab);
        for (int i = 0; i < section.Pages.Count; i++)
            book.DeletedPages.Add(new DeletedPage { Page = section.Pages[i], SectionId = section.Id, Position = i });
        book.Sections.Remove(section);
        book.ActiveSection = book.Sections.IndexOf(activeSection);
        RebuildSections();
        RebuildPageList();
        ScheduleSave();
        SetStatus("Section deleted. Its pages are in Recently deleted.");
    }

    private void ShowShortcuts() { ShowSettings("Shortcuts"); }
}
