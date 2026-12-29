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

// Checks the window frame, library, settings and popovers, and saves pictures of each for review.
internal sealed partial class Noteleaf
{
    private static void Click(Button button) { button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }

    private static Stroke FixtureStroke(double x, double y, double width, Color color)
    {
        var points = new StylusPointCollection();
        for (double t = 0; t <= width; t += 4) points.Add(new StylusPoint(x + t, y + Math.Sin(t * .12) * 13, .5f));
        return new Stroke(points, new DrawingAttributes { Color = color, Width = 3, Height = 3, FitToCurve = true });
    }

    private void VerifyDesign(string reportPath, List<string> report)
    {
        string folder = Path.Combine(Path.GetDirectoryName(reportPath), "design");
        Directory.CreateDirectory(folder);
        string file = Path.Combine(folder, "notebook.xml");
        var sample = new Noteleaf(file) { ShowActivated = false, Left = SystemParameters.WorkArea.Left, Top = SystemParameters.WorkArea.Top };
        sample.Show();
        string favoriteId;
        try
        {
            var signals = sample.book.Sections[0];
            signals.Title = "Signals";
            var pageNames = new[] { "Nyquist examples", "Sampled spectra", "Reconstruction filter", "Aliasing worksheet", "Quantization noise" };
            string[] templates = { "Ruled", "Engineering grid", "Dot grid", "Cornell notes", "Graph" };
            string[] inks = { "#27253C", "#1677CC", "#D04461", "#177F72", "#7656C5" };
            for (int i = 0; i < pageNames.Length; i++)
            {
                sample.AddNote();
                sample.titleBox.Text = pageNames[i];
                sample.PreviewPaper(paper => { paper.Template = templates[i]; paper.Spacing = PaperTemplate.Find(templates[i]).Spacing; paper.Color = i % 2 == 0 ? "White" : "Cream"; });
                sample.FinishGesture();
                for (int row = 0; row < 6; row++)
                    sample.canvas.Strokes.Add(FixtureStroke(90, 110 + row * 74, 250 + (row * 131 + i * 97) % 390, (Color)ColorConverter.ConvertFromString(inks[(i + row / 4) % inks.Length])));
                sample.Commit();
            }
            sample.EndRename();
            var circuits = new Section { Title = "Circuits", Pages = { new Note { Title = "RC filters" }, new Note { Title = "Op-amps" } } };
            var control = new Section { Title = "Control systems", Pages = { new Note { Title = "Bode plots" } } };
            sample.book.Sections.Add(circuits);
            sample.book.Sections.Add(control);
            sample.RebuildSections();
            sample.UpdateLayout();
            Require(signals.Pages.Count == 6 && sample.current == signals.Pages[5], "The fixture pages were not created.");

            // Rename in the tab
            sample.BeginRename();
            Require(sample.titleBox.Parent == sample.activeTab.Card.Child, "The title is not edited inside its tab.");
            sample.titleBox.Text = "Quantization";
            sample.EndRename();
            Require(sample.current.Title == "Quantization" && sample.activeTab.Label.Text == "Quantization" && sample.titleBox.Parent == null, "Renaming in the tab failed.");

            // Dragging tabs, pages and sections
            var moved = sample.tabs[0];
            Require(sample.tabDrag.Begin(0), "The tab drag did not start.");
            sample.tabDrag.MoveTo(new Point(sample.tabs[0].Card.ActualWidth * 2.2, 0));
            sample.tabDrag.Drop(new Point(sample.tabs[1].Card.ActualWidth * 2.2, 0));
            Require(sample.tabs[2] == moved && sample.book.OpenPageIds[2] == moved.Page.Id, "Dragging a tab did not change its order.");
            var firstPage = signals.Pages[0];
            sample.pageDrag.Begin(0);
            sample.pageDrag.MoveTo(new Point(0, 100));
            sample.pageDrag.Drop(new Point(0, 100));
            Require(signals.Pages[2] == firstPage && (Note)((Button)sample.pageList.Children[2]).Tag == firstPage, "Dragging a page did not change its order.");
            sample.sectionDrag.Begin(2);
            sample.sectionDrag.MoveTo(new Point(0, -40));
            sample.sectionDrag.Drop(new Point(0, -40));
            Require(sample.book.Sections[1] == control && sample.book.Sections[sample.book.ActiveSection] == signals, "Dragging a section did not change its order.");
            Require(sample.toolbarItems.Children.Count > 6, "The toolbar is empty.");
            string firstTool = (string)((FrameworkElement)sample.toolbarItems.Children[0]).Tag;
            sample.toolbarDrag.Begin(0);
            sample.toolbarDrag.MoveTo(new Point(62, 0));
            sample.toolbarDrag.Drop(new Point(62, 0));
            Require((string)((FrameworkElement)sample.toolbarItems.Children[0]).Tag != firstTool && sample.book.ToolbarOrder.Contains(firstTool), "Dragging a tool did not change its order.");
            sample.book.ToolbarOrder.Clear();
            sample.LayoutToolbar();
            report.Add("Tabs, pages, sections and tools changed order by dragging. Renaming works inside the tab.");

            // Docking
            sample.DockToolbar(true);
            sample.UpdateLayout();
            Require(sample.toolbar.Parent == sample.workspace && sample.toolbarBottomRow.Height.Value == Ui.ToolbarRow && sample.toolbarRow.Height.Value == 0 &&
                sample.toolbar.TranslatePoint(new Point(), sample).Y > sample.ActualHeight / 2, "The toolbar did not dock at the bottom.");
            SavePng(Render((FrameworkElement)sample.Content, 1), Path.Combine(folder, "Bottom toolbar.png"));
            Require(sample.DockEdge(new Point(200, 4)) == false && sample.DockEdge(new Point(200, sample.toolbarOverlay.ActualHeight - 3)) == true && sample.DockEdge(new Point(200, 300)) == null,
                "The dock edges are wrong.");
            sample.DockToolbar(false);
            sample.UpdateLayout();
            Require(sample.toolbarRow.Height.Value == Ui.ToolbarRow && sample.toolbarBottomRow.Height.Value == 0, "The toolbar did not dock at the top.");

            // Sidebar and focus view
            double canvasRoom = sample.scroller.ActualWidth;
            sample.ToggleSidebar();
            sample.UpdateLayout();
            Require(sample.sidebar.Visibility == Visibility.Collapsed && sample.scroller.ActualWidth > canvasRoom + Ui.Sidebar - 2 && sample.sidebarToggle.Visibility == Visibility.Visible, "Hiding the sidebar did not free its space.");
            sample.ToggleFocusView();
            sample.ToggleFocusView();
            Require(sample.sidebar.Visibility == Visibility.Collapsed, "Leaving focus view reopened a hidden sidebar.");
            sample.ToggleSidebar();
            Require(sample.sidebar.Visibility == Visibility.Visible, "The sidebar did not come back.");
            sample.ToggleFocusView();
            sample.UpdateLayout();
            Require(sample.titleRow.Height.Value == 0 && sample.footerRow.Height.Value == 0, "Focus view kept the title or status row.");
            foreach (var button in sample.toolbarItems.Children.OfType<Button>().Where(item => item.IsVisible))
                Require(sample.WindowPart(button.TranslatePoint(new Point(button.ActualWidth / 2, button.ActualHeight / 2), sample)) == 1,
                    "In focus view, Windows treats a toolbar button as the title bar: " + button.Tag);
            sample.clipboardNotice.Visibility = Visibility.Collapsed;
            SavePng(Render((FrameworkElement)sample.Content, 1), Path.Combine(folder, "Focus view.png"));
            Click(sample.focusButton);
            sample.UpdateLayout();
            Require(!sample.focusView && sample.WindowPart(new Point(150, 22)) == 2, "The focus button did not bring the title bar back.");

            // Windows only offers snap layouts over a button it knows as Maximize, and then that button no longer gets normal clicks.
            Require(sample.WindowPart(sample.maximizeButton.TranslatePoint(new Point(20, 20), sample)) == 9, "Windows does not recognize the maximize button.");
            var frame = new System.Windows.Interop.WindowInteropHelper(sample).Handle;
            var shape = sample.WindowState;
            for (int press = 0; press < 2; press++)
            {
                AskWindow(frame, press == 0 ? 0xA1 : 0xA3, new IntPtr(9), IntPtr.Zero);
                AskWindow(frame, 0xA2, new IntPtr(9), IntPtr.Zero);
                RunFor(60);
                Require((sample.WindowState == shape) == (press == 1), "The maximize button did not switch the window's size.");
            }
            sample.UpdateLayout();
            report.Add("Toolbar docking, sidebar hiding and focus view kept their layout.");

            // Paper popover: live, and one undo step
            int steps = sample.undo.Count;
            sample.ShowPaperPopover(sample.paperButton);
            Click(FindPenControl<Button>(sample.popover.Child, "Isometric grid paper"));
            FindPenControl<Slider>(sample.popover.Child, "Spacing").Value = 40;
            FindPenControl<Slider>(sample.popover.Child, "Line strength").Value = 35;
            Require(sample.paperOptions.Template == "Isometric grid" && sample.paperOptions.Spacing == 40 && sample.undo.Count == steps, "The paper popover did not change the page live.");
            sample.ClosePopover();
            RunFor(30);
            Require(sample.undo.Count == steps + 1 && sample.current.Content.PaperSettings.Template == "Isometric grid", "Paper changes were not kept as one step.");
            sample.Travel(sample.undo, sample.redo);
            Require(sample.paperOptions.Template == "Graph", "Undo did not restore the paper.");
            sample.book.NewPagesKeepPaper = true;
            sample.AddNote();
            Require(sample.paperOptions.Template == "Graph" && sample.canvas.Strokes.Count == 0, "A new page did not copy the open page's paper.");
            sample.book.NewPagesKeepPaper = false;
            sample.DeletePage(sample.current);
            report.Add("The paper popover previewed on the page and saved one undo step. New pages can copy the open page's paper.");

            // Selection menu
            sample.SetTool("Lasso");
            sample.SelectItems(sample.PageItems().Where(item => item.Stroke != null).Take(2).ToArray());
            steps = sample.undo.Count;
            sample.UpdateLayout();
            sample.ShowSelectionActions(sample.selectionColor);
            var weight = FindPenControl<Slider>(sample.popover.Child, "Ink thickness");
            weight.Value = 7;
            weight.Value = 9;
            Require(sample.SelectedItems().All(item => item.Stroke.DrawingAttributes.Width == 9) && sample.undo.Count == steps, "Selection thickness did not change live.");
            sample.ClosePopover();
            RunFor(30);
            Require(sample.undo.Count == steps + 1, "Selection thickness was not kept as one step.");
            sample.RecolorSelection();
            Click(FindPenControl<Button>(sample.popover.Child, "Teal"));
            Require(sample.undo.Count == steps + 2 && sample.PageItems().Count(item => item.Stroke != null && item.Stroke.DrawingAttributes.Color == (Color)ColorConverter.ConvertFromString("#177F72")) >= 2, "A color swatch did not recolor the selection.");
            sample.ShowSelectionActions(sample.selectionColor);
            SavePopover(sample, Path.Combine(folder, "Selection menu.png"));
            sample.RecolorSelection();
            SavePopover(sample, Path.Combine(folder, "Selection color.png"));
            sample.ClosePopover();
            sample.SetTool("Pen");
            for (int value = 0; value < 512; value += 37)
            {
                var color = Color.FromRgb((byte)(value % 256), (byte)(value * 7 % 256), (byte)(value * 13 % 256));
                Color picked = Colors.Transparent;
                var field = new ColorField { Picked = result => picked = result };
                field.Show(color);
                field.Reemit();
                Require(Math.Abs(picked.R - color.R) < 2 && Math.Abs(picked.G - color.G) < 2 && Math.Abs(picked.B - color.B) < 2, "The color field changed " + color + " to " + picked + ".");
            }
            report.Add("Selection thickness previewed live as one undo step. Swatches recolored a selection and the color field kept exact colors.");

            // Library
            var favorite = signals.Pages[1];
            favorite.Favorite = true;
            favoriteId = favorite.Id;
            sample.OpenNote(signals.Pages[3]);
            sample.ShowLibrary("All", null);
            sample.UpdateLayout();
            int total = sample.book.Sections.Sum(section => section.Pages.Count);
            Require(sample.LibraryOpen && sample.libraryPages.Children.Count == total && sample.libraryCovers.Children.Count == 4, "The library does not show every page and section.");
            sample.libraryFilters.Select(1, true);
            Require(sample.libraryPages.Children.Count == 1 && ((Button)sample.libraryPages.Children[0]).Tag == favorite, "The favorites filter is wrong.");
            sample.libraryFilters.Select(2, true);
            Require(((Button)sample.libraryPages.Children[0]).Tag == signals.Pages[3], "Recent pages are not in the order they were opened.");
            sample.libraryFilters.Select(0, true);
            sample.librarySearch.Text = "filter";
            Require(sample.libraryPages.Children.OfType<Button>().Count() == 2, "Library search is wrong.");
            sample.librarySearch.Clear();
            sample.ShowLibrary("All", signals);
            sample.UpdateLayout();
            var card = (Button)sample.libraryPages.Children[0];
            var carriedPage = (Note)card.Tag;
            sample.BeginLibraryDrag(card, new Point(40, 40));
            sample.MoveLibraryDrag((Point)VisualTreeHelper.GetOffset((Visual)sample.libraryPages.Children[2]) + new Vector(40, 40));
            sample.EndLibraryDrag(true);
            Require(signals.Pages[2] == carriedPage, "Dragging a page in the library did not change its order.");
            sample.UpdateLayout();
            card = sample.libraryPages.Children.OfType<Button>().Single(item => item.Tag == carriedPage);
            sample.BeginLibraryDrag(card, (Point)VisualTreeHelper.GetOffset(card) + new Vector(20, 20));
            var cover = sample.libraryCovers.Children.OfType<Button>().Single(tile => tile.Tag == circuits);
            sample.MoveLibraryDrag(cover.TranslatePoint(new Point(40, 50), sample.libraryPages));
            sample.EndLibraryDrag(true);
            Require(circuits.Pages.Contains(carriedPage) && !signals.Pages.Contains(carriedPage) && sample.LibraryOpen, "Dropping a page on a section did not move it.");
            sample.MovePage(carriedPage, signals);
            sample.DeletePage(control.Pages[0]);
            Require(sample.LibraryOpen && control.Pages.Count == 1 && sample.book.DeletedPages.Any(item => item.Page.Title == "Bode plots"), "Deleting from the library failed.");
            sample.RestorePage(sample.book.DeletedPages.Single(item => item.Page.Title == "Bode plots"));
            Require(!sample.LibraryOpen, "Opening a page did not close the library.");
            report.Add("Library filters, search, ordering, moving pages between sections, deleting and restoring passed.");

            var plain = DrawPageThumbnail(new NoteContent(), 200);
            var drawn = DrawPageThumbnail(signals.Pages.First(page => page.Content.StoredInk != null).Content, 200);
            var first = new byte[plain.PixelWidth * plain.PixelHeight * 4];
            var second = new byte[drawn.PixelWidth * drawn.PixelHeight * 4];
            plain.CopyPixels(first, plain.PixelWidth * 4, 0);
            drawn.CopyPixels(second, drawn.PixelWidth * 4, 0);
            Require(plain.PixelWidth > 100 && !first.SequenceEqual(second), "Page thumbnails do not show page content.");

            sample.OpenNote(signals.Pages[1]);
            sample.SetTool("Pen");
            Action<string> shoot = name => SavePopover(sample, Path.Combine(folder, name + ".png"));
            foreach (bool dark in new[] { false, true })
            {
                sample.UseAppearance(dark ? "Dark" : "Light");
                sample.SetAccent(dark ? null : "#2E6B5E");
                string theme = dark ? " dark" : " light";
                RunFor(500);
                SavePng(Render((FrameworkElement)sample.Content, 1), Path.Combine(folder, "Workspace" + theme + ".png"));
                sample.book.LibraryAsList = false;
                sample.ShowLibrary("All", null);
                RunFor(900);
                SavePng(Render((FrameworkElement)sample.Content, 1), Path.Combine(folder, "Library" + theme + ".png"));
                sample.book.LibraryAsList = true;
                sample.ShowLibrary("All", signals);
                RunFor(150);
                SavePng(Render((FrameworkElement)sample.Content, 1), Path.Combine(folder, "Library list" + theme + ".png"));
                sample.book.LibraryAsList = false;
                sample.CloseLibrary();
                sample.ShowPenDetails(sample.PenAnchor(sample.ActivePreset), sample.ActivePreset); shoot("Pen" + theme);
                sample.ShowPenDetails(sample.PenAnchor(sample.ActivePreset), sample.ActivePreset, 1); shoot("Pen dynamics" + theme);
                sample.ShowPenLibrary(); shoot("Pen library" + theme);
                sample.ShowPaperPopover(sample.paperButton); shoot("Paper" + theme);
                sample.ShowEraserDetails(sample.toolButtons["Eraser"]); shoot("Eraser" + theme);
                sample.SetTool("Pen");
                sample.ShowZoomOptions(sample.zoomButton); shoot("Zoom" + theme);
                sample.ShowToolbarOptions(); shoot("Toolbar" + theme);
                sample.ShowSectionOptions((Button)sample.sectionList.Children[0], signals); shoot("Section" + theme);
                sample.ShowPageOptions((Button)sample.pageList.Children[1], signals.Pages[1]); shoot("Page" + theme);
                RightClick(sample.pagesCaption); shoot("Sidebar" + theme);
                sample.ClosePopover();
                sample.verificationPreviewFolder = Path.Combine(folder, "settings" + theme);
                Directory.CreateDirectory(sample.verificationPreviewFolder);
                foreach (string category in new[] { "General", "Appearance", "Handwriting", "Tablet and pen", "Color ring", "Gestures", "Canvas and paper", "Shortcuts", "Screenshots and export", "Storage and backups", "Accessibility", "Advanced" })
                    sample.ShowSettings(category);
                sample.ChooseColor("Custom color", (Color)ColorConverter.ConvertFromString("#177F72"));
                sample.ShowPaperPicker();
                sample.ShowNotice("Delete this section?", "Its pages move to Recently deleted.", "Delete section", "Cancel");
                sample.verificationPreviewFolder = null;
                Require(sample.settingsWindow == null, "The settings window stayed open.");
            }
            foreach (var size in new[] { new Size(1020, 660), new Size(1880, 1000) })
            {
                sample.Width = size.Width;
                sample.Height = size.Height;
                sample.UpdateLayout();
                RunFor(120);
                var end = sample.toolbar.TranslatePoint(new Point(sample.toolbar.ActualWidth, 0), sample.workspace);
                Require(end.X <= sample.workspace.ActualWidth + 1, "The toolbar does not fit a " + size.Width + " px window.");
                var plus = (FrameworkElement)sample.tabHost.Children[1];
                Require(plus.TranslatePoint(new Point(plus.ActualWidth, 0), sample.tabHost).X <= sample.tabHost.ActualWidth + 1, "The new-page button left the tab row at " + size.Width + " px.");
                SavePng(Render((FrameworkElement)sample.Content, 1), Path.Combine(folder, "Workspace " + size.Width + ".png"));
                sample.ShowLibrary("All", null);
                RunFor(120);
                Require(sample.librarySearch.TranslatePoint(new Point(), sample.library).X > 150, "The library header does not fit a " + size.Width + " px window.");
                SavePng(Render((FrameworkElement)sample.Content, 1), Path.Combine(folder, "Library " + size.Width + ".png"));
                sample.CloseLibrary();
            }
            // Right-click in the sidebar: every menu can create, in the section it was opened for
            Func<string, Button> choice = label => ((StackPanel)((Border)sample.popover.Child).Child).Children.OfType<Button>()
                .FirstOrDefault(item => System.Windows.Automation.AutomationProperties.GetName(item) == label);
            sample.OpenSection(signals);
            sample.UpdateLayout();
            foreach (var target in new FrameworkElement[] { sample.pagesCaption, (FrameworkElement)sample.sectionList.Children[1], (FrameworkElement)sample.pageList.Children[0] })
            {
                sample.ClosePopover();
                RightClick(target);
                Require(sample.popover != null && choice("New page") != null && choice("New section…") != null, "A sidebar menu does not offer a new page and section.");
            }
            int before = circuits.Pages.Count;
            sample.ShowSectionOptions(sample.sectionList.Children.OfType<Button>().Single(row => row.Tag == circuits), circuits);
            choice("New page").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Require(circuits.Pages.Count == before + 1 && sample.activeSection == circuits && sample.current == circuits.Pages.Last(), "New page did not go into the section that was right-clicked.");
            sample.EndRename();
            sample.DeletePage(sample.current);
            sample.OpenSection(signals);
            report.Add("Right-clicking a section, a page or empty space in the sidebar offered a new page and section, and the page went into the chosen section.");
            // Speed: adding a stroke to a full page, and an idle window
            sample.AddNote();
            var heavy = new StrokeCollection();
            for (int i = 0; i < 1500; i++) heavy.Add(FixtureStroke(40 + i % 6 * 120, 40 + i / 6 * 7, 90, Colors.Black));
            sample.canvas.Strokes.Add(heavy);
            sample.Commit();
            RunFor(700);
            var times = new List<double>();
            var watch = new System.Diagnostics.Stopwatch();
            for (int i = 0; i < 30; i++)
            {
                var added = new PageStroke(FixtureStroke(60, 60 + i * 20, 200, Colors.Black));
                sample.canvas.Strokes.Add(added);
                watch.Restart();
                sample.Commit(added);
                times.Add(watch.Elapsed.TotalMilliseconds);
                RunFor(25);
            }
            times.Sort();
            RunFor(2600);
            var process = System.Diagnostics.Process.GetCurrentProcess();
            var used = process.TotalProcessorTime;
            RunFor(3000);
            process.Refresh();
            double idle = (process.TotalProcessorTime - used).TotalMilliseconds / 3000 * 100;
            report.Add(string.Format("Adding a stroke to a page of 1500 took {0:0.0} ms (median) and {1:0.0} ms (slowest). The idle window used {2:0.0}% of one core. Memory {3:0} MB.",
                times[15], times[29], idle, process.WorkingSet64 / 1048576d));
            Require(times[15] < 40 && idle < 15, "The workspace is too slow: " + times[15].ToString("0.0") + " ms, " + idle.ToString("0.0") + "% idle.");
            sample.DeletePage(sample.current);
            Require(sample.SetCaptureShortcut(false, new KeyGesture(Key.Z, ModifierKeys.Control | ModifierKeys.Shift)) != null &&
                sample.SetCaptureShortcut(false, new KeyGesture(Key.K, ModifierKeys.Control | ModifierKeys.Shift)) == null && sample.book.Capture.VisibleShortcut == "Ctrl+Shift+K",
                "The shortcut recorder accepted a taken shortcut or refused a free one.");
            control.Color = "Sea";
            sample.book.Motion = "Off";
            sample.book.LibrarySort = "Title";
            sample.DockToolbar(true);
            sample.ToggleSidebar();
            Require(sample.Save(), "The design fixture could not be saved.");
            report.Add("Rendered the workspace, library, every popover and every settings category in both themes, and the window at 1020 and 1880 px wide.");
        }
        finally { sample.Close(); }
        var reopened = new Noteleaf(file) { ShowActivated = false };
        try
        {
            var book = reopened.book;
            Require(book.Sections.SelectMany(section => section.Pages).Single(page => page.Favorite).Id == favoriteId && book.Sections.Single(section => section.Title == "Control systems").Color == "Sea" &&
                book.Motion == "Off" && motionChoice == "Off" && book.LibrarySort == "Title" && book.ToolbarAtBottom && book.SidebarHidden && reopened.toolbarBottomRow.Height.Value == Ui.ToolbarRow &&
                reopened.sidebar.Visibility == Visibility.Collapsed, "Workspace preferences did not survive a restart.");
            report.Add("Favorites, section colors, toolbar dock, sidebar, sort order and motion choice survived a restart.");
        }
        finally
        {
            reopened.Close();
            motionChoice = book.Motion;
            RefreshAppearance(ResolveDark());
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern IntPtr AskWindow(IntPtr window, int message, IntPtr first, IntPtr second);

    // What Windows finds at a point: 1 is the window's content, 2 its title bar.
    private int WindowPart(Point at)
    {
        var screen = PointToScreen(at);
        int packed = ((int)screen.Y << 16) | ((int)screen.X & 0xffff);
        return AskWindow(new System.Windows.Interop.WindowInteropHelper(this).Handle, 0x84, IntPtr.Zero, new IntPtr(packed)).ToInt32();
    }

    private static void RightClick(UIElement target)
    {
        foreach (var kind in new[] { Mouse.PreviewMouseUpEvent, Mouse.MouseUpEvent })
        {
            var click = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Right) { RoutedEvent = kind };
            target.RaiseEvent(click);
            if (click.Handled) return;
        }
    }
}
