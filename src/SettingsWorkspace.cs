using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

// One settings window. Every control applies at once; detailed editors open from the row they belong to.
internal sealed partial class Noteleaf
{
    private Window settingsWindow;
    private Action<string> openSettingsPage;

    private sealed class SettingsPage
    {
        internal string Name, Icon;
        internal Action<StackPanel> Build;
    }

    private void ShowSettings(string category)
    {
        if (settingsWindow != null)
        {
            openSettingsPage(category);
            settingsWindow.Activate();
            return;
        }
        FinishGesture();
        ClosePopover();
        var pages = new[]
        {
            new SettingsPage { Name = "General", Icon = GearIcon, Build = GeneralSettings },
            new SettingsPage { Name = "Appearance", Icon = DropletIcon, Build = AppearanceSettings },
            new SettingsPage { Name = "Handwriting", Icon = PenIcon, Build = HandwritingSettingsPage },
            new SettingsPage { Name = "Tablet and pen", Icon = TabletIcon, Build = TabletSettings },
            new SettingsPage { Name = "Color ring", Icon = RingIcon, Build = RingSettings },
            new SettingsPage { Name = "Gestures", Icon = GestureIcon, Build = GestureSettingsPage },
            new SettingsPage { Name = "Canvas and paper", Icon = PageIcon, Build = CanvasSettings },
            new SettingsPage { Name = "Shortcuts", Icon = KeyboardIcon, Build = ShortcutSettings },
            new SettingsPage { Name = "Screenshots and export", Icon = CameraIcon, Build = CaptureSettingsPage },
            new SettingsPage { Name = "ChatGPT and Claude", Icon = ChatIcon, Build = ChatSettings },
            new SettingsPage { Name = "Spotify", Icon = NoteIcon, Build = SpotifySettings },
            new SettingsPage { Name = "Storage and backups", Icon = DiskIcon, Build = StorageSettings },
            new SettingsPage { Name = "Accessibility", Icon = PersonIcon, Build = AccessibilitySettings },
            new SettingsPage { Name = "Advanced", Icon = InfoIcon, Build = AdvancedSettings }
        };
        var root = new Grid();
        root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(208) });
        root.ColumnDefinitions.Add(new ColumnDefinition());
        var list = new StackPanel { Margin = new Thickness(10, 14, 10, 10) };
        root.Children.Add(new Border { Background = Side, BorderBrush = Line, BorderThickness = new Thickness(0, 0, 1, 0),
            Child = new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled } });
        var body = new Border { Background = Chrome };
        Grid.SetColumn(body, 1);
        root.Children.Add(body);
        var rows = new Dictionary<string, Button>();
        string shown = null;
        var window = ToolWindow(verificationPreviewFolder == null ? "Settings" : "Settings " + category, root, 820, 640);
        openSettingsPage = delegate(string name)
        {
            var page = pages.FirstOrDefault(item => item.Name == name) ?? pages[0];
            if (shown == page.Name) return;
            shown = page.Name;
            foreach (var row in rows)
            {
                Swell.Choose(row.Value, row.Key == shown);
                row.Value.Background = row.Key == shown ? AccentLight : Brushes.Transparent;
                System.Windows.Automation.AutomationProperties.SetItemStatus(row.Value, row.Key == shown ? "Selected" : "");
            }
            var content = new StackPanel { MaxWidth = 560, Margin = new Thickness(26, 18, 26, 26) };
            content.Children.Add(Label(page.Name, Ui.Heading, Ink, FontWeights.SemiBold, new Thickness(2, 0, 0, 12)));
            page.Build(content);
            body.Child = new ScrollViewer { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
            if (window.IsLoaded) Reveal(content, 6, Ui.Quick);
        };
        foreach (var page in pages)
        {
            string name = page.Name;
            var row = MakeSidebarRow(name, IconGlyph(page.Icon, Muted, 15), delegate { openSettingsPage(name); }, null, 32, RowGrowth);
            row.ToolTip = null;
            rows.Add(name, row);
            list.Children.Add(row);
        }
        settingsWindow = window;
        window.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape || recordingShortcut) return;
            e.Handled = true;
            window.Close();
        };
        window.Closed += delegate { settingsWindow = null; openSettingsPage = null; chatChanged = null; spotifyPageChanged = null; recordingShortcut = false; };
        openSettingsPage(category);
        if (verificationPreviewFolder == null) window.Show();
        else window.ShowDialog();
    }

    private static void SettingSlider(Panel group, string title, string detail, double minimum, double maximum, double value, double step, string suffix, Action<double> change)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var number = Label(value.ToString("0.##") + suffix, Ui.Small, Muted);
        number.Width = 54;
        number.TextAlignment = TextAlignment.Right;
        var slider = new Slider { Minimum = minimum, Maximum = maximum, Value = value, TickFrequency = step, IsSnapToTickEnabled = true,
            SmallChange = step, LargeChange = step * 4, Width = 170, VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(slider, title);
        slider.ValueChanged += delegate
        {
            number.Text = slider.Value.ToString("0.##") + suffix;
            change(slider.Value);
        };
        row.Children.Add(slider);
        row.Children.Add(number);
        SettingRow(group, title, detail, row);
    }

    private static ComboBox SettingChoice(Panel group, string title, string detail, string[] options, int index, Action<int> change)
    {
        var box = new ComboBox { ItemsSource = options, SelectedIndex = index, Width = 190, Height = Ui.ControlHeight };
        System.Windows.Automation.AutomationProperties.SetName(box, title);
        box.SelectionChanged += delegate { if (box.SelectedIndex >= 0) change(box.SelectedIndex); };
        SettingRow(group, title, detail, box);
        return box;
    }

    private void SaveSetting(Action change) { change(); ScheduleSave(); }

    private void GeneralSettings(StackPanel page)
    {
        var workspaceGroup = SettingGroup(page, null);
        SettingRow(workspaceGroup, "Drawing toolbar", "Drag the dotted handle to move it at any time.", new Segmented("Drawing toolbar position",
            new[] { "Top", "Bottom", "Floating" }, book.ToolbarFloating ? 2 : book.ToolbarAtBottom ? 1 : 0, delegate(int index)
            {
                if (index == 2) SetToolbarFloating(true);
                else DockToolbar(index == 1);
            }) { Width = 230 });
        SettingSwitch(workspaceGroup, "Show sidebar", "Ctrl+B shows or hides it.", !book.SidebarHidden, delegate(bool on)
        {
            if (focusView) ToggleFocusView();
            if (book.SidebarHidden == on) ToggleSidebar();
        });
        SettingButton(workspaceGroup, "Spotify controls", "Tracks and volume of the Spotify app, at the bottom of the sidebar.", "Open settings…", delegate { openSettingsPage("Spotify"); });
        var library = SettingGroup(page, "Library");
        SettingRow(library, "Page view", null, new Segmented("Library page view", new[] { "Grid", "List" }, book.LibraryAsList ? 1 : 0, delegate(int index)
        {
            SaveSetting(delegate { book.LibraryAsList = index == 1; });
            if (libraryViews != null) libraryViews.Select(index, false);
            RefreshLibrary();
        }) { Width = 150 });
    }

    private void AppearanceSettings(StackPanel page)
    {
        var group = SettingGroup(page, null);
        var content = new StackPanel { Margin = new Thickness(-6, 6, -6, 6) };
        AddAppearanceControls(content, 118, delegate { ChooseAccent(settingsWindow); });
        group.Children.Add(content);
        var note = Label("Windows follows the app mode chosen in Windows Settings. Paper and ink colors stay the same in every theme.", Ui.Small, Muted, FontWeights.Normal, new Thickness(3, 10, 3, 0));
        note.TextWrapping = TextWrapping.Wrap;
        page.Children.Add(note);
    }

    private void HandwritingSettingsPage(StackPanel page)
    {
        var pen = ActivePreset;
        var pad = new InkTestPad(this, 150);
        pad.Use(pen);
        page.Children.Add(pad);
        var group = SettingGroup(page, pen.Name);
        var names = HandwritingSettings.Profiles.Where(name => name != "Custom").ToArray();
        int index = Array.IndexOf(names, pen.Response.Profile);
        SettingChoice(group, "Writing feel", "How pressure and curves respond.", index < 0 ? names.Concat(new[] { "Custom" }).ToArray() : names, index < 0 ? names.Length : index, delegate(int choice)
        {
            if (choice >= names.Length) return;
            var response = HandwritingSettings.Preset(names[choice]);
            response.PenOnly = book.Tools.Handwriting.PenOnly;
            ChangeInk(delegate { pen.Response = response; });
            pad.Use(pen);
        });
        SettingSwitch(group, "Smooth strokes", "Eases curves after the pen lifts.", pen.Smooth, delegate(bool on) { ChangeInk(delegate { pen.Smooth = on; }); pad.Use(pen); });
        SettingSwitch(group, "Pressure changes thickness", null, pen.Pressure, delegate(bool on) { ChangeInk(delegate { pen.Pressure = on; }); pad.Use(pen); });
        SettingButton(group, "Pressure curve and stroke detail", "Calibrate pressure, smoothing, stabilization and taper.", "Open editor…", ShowHandwriting);
    }

    private void TabletSettings(StackPanel page)
    {
        var group = SettingGroup(page, null);
        SettingSwitch(group, "Write only with the pen", "The mouse and touch can still select, pan and use the toolbar.", book.Tools.Handwriting.PenOnly, delegate(bool on)
        {
            ChangeInk(delegate { book.Tools.Handwriting.PenOnly = on; });
        });
        SettingChoice(group, "Pen side button", "Works over the page. The right mouse button does the same.", PenButtonNames, (int)book.Tools.PenButton, delegate(int index)
        {
            SaveSetting(delegate { book.Tools.PenButton = (PenButtonAction)index; });
        });
        SettingButton(group, "Color ring", "Choose its colors, pens, tools and size.", "Customize…", delegate { openSettingsPage("Color ring"); });
        SettingButton(group, "Tablet diagnostics", "See live pressure, tilt and sample rate while you write.", "Open test…", ShowHandwriting);
        var help = Label("If the side button does nothing, set it to right-click in the settings app that came with the tablet.", Ui.Small, Muted, FontWeights.Normal, new Thickness(3, 8, 3, 0));
        help.TextWrapping = TextWrapping.Wrap;
        page.Children.Add(help);
        var devices = SettingGroup(page, "Detected devices");
        var tablets = Tablet.TabletDevices.Cast<TabletDevice>().Where(device => device.Type == TabletDeviceType.Stylus).ToArray();
        if (tablets.Length == 0) SettingRow(devices, "No pen tablet detected", "Connect the tablet, install its driver and turn on Windows Ink in the driver settings.", null);
        foreach (var tablet in tablets.GroupBy(device => device.Name).Select(group2 => group2.First()))
            SettingRow(devices, tablet.Name, StudyInkCanvas.SupportsPressure(tablet) ? "Pressure is supported." : "This device does not report pressure.", null);
    }

    private void GestureSettingsPage(StackPanel page)
    {
        var hold = SettingGroup(page, "Draw and hold");
        SettingSwitch(hold, "Straighten lines", "Pause at the end of a stroke and it becomes a straight line.", Gestures.HoldLines, on => SaveSetting(delegate { Gestures.HoldLines = on; }));
        SettingSwitch(hold, "Recognize shapes", "Rectangles, triangles and ellipses.", Gestures.HoldShapes, on => SaveSetting(delegate { Gestures.HoldShapes = on; }));
        SettingSlider(hold, "Hold time", null, 300, 1100, Gestures.HoldMilliseconds, 10, " ms", value => SaveSetting(delegate { Gestures.HoldMilliseconds = (int)value; }));
        SettingRow(hold, "Hold Shift while drawing", "Keeps the stroke straight in the direction you started.", Label("Always on", Ui.Small, Muted));
        var erase = SettingGroup(page, "Erasing");
        SettingSwitch(erase, "Scribble to erase", "Scrub back and forth over handwriting. A single line through a term stays as ink.", book.Tools.Scribble, on => SaveSetting(delegate { book.Tools.Scribble = on; }));
        SettingChoice(erase, "How hard to scribble", "Choose a firmer level if writing disappears by accident.", GestureRecognition.ScribbleEfforts, GestureRecognition.ScribbleEffort(Gestures.ScribbleSensitivity),
            index => SaveSetting(delegate { Gestures.ScribbleSensitivity = GestureRecognition.ScribbleLevels[index]; }));
        SettingSwitch(erase, "Return to the pen after erasing", null, Gestures.ReturnToPen, on => SaveSetting(delegate { Gestures.ReturnToPen = on; }));
    }

    private void CanvasSettings(StackPanel page)
    {
        var group = SettingGroup(page, null);
        SettingSwitch(group, "New pages copy the open page's paper", "Otherwise they start with ruled cream paper.", book.NewPagesKeepPaper, on => SaveSetting(delegate { book.NewPagesKeepPaper = on; }));
        SettingSwitch(group, "Minimap on infinite pages", "Shows where you are on long or wide pages.", book.ShowMinimap, on => SaveSetting(delegate { book.ShowMinimap = on; RefreshMinimap(); }));
        if (current == null) return;
        var open = SettingGroup(page, DisplayTitle(current));
        SettingButton(open, "Paper", paperOptions.Template + ", " + LayoutNames[(int)paperOptions.Mode].ToLowerInvariant(), "Page setup…", delegate { ShowPaperPicker(); });
    }

    private void ShortcutSettings(StackPanel page)
    {
        Action<string, string[]> group = (title, rows) =>
        {
            var list = SettingGroup(page, title);
            for (int i = 0; i < rows.Length; i += 2)
            {
                var row = new DockPanel { Height = 30 };
                var keys = new StackPanel { Orientation = Orientation.Horizontal };
                foreach (string part in rows[i].Split('+'))
                    keys.Children.Add(new Border { Background = Well, CornerRadius = new CornerRadius(5), Padding = new Thickness(7, 2, 7, 3), Margin = new Thickness(3, 0, 0, 0),
                        MinWidth = 24, VerticalAlignment = VerticalAlignment.Center, Child = new TextBlock { Text = part, FontSize = Ui.Caption, Foreground = Ink, HorizontalAlignment = HorizontalAlignment.Center } });
                DockPanel.SetDock(keys, Dock.Right);
                row.Children.Add(keys);
                row.Children.Add(Label(rows[i + 1], Ui.Body, Ink));
                list.Children.Add(row);
            }
        };
        group("Writing", new[] { "P", "Pen", "H", "Highlighter", "E", "Eraser", "1–9", "Choose a pen", "C", "Color ring", "Shift", "Straight line while drawing" });
        group("Select and arrange", new[] { "L", "Lasso", "Ctrl+A", "Select all", "Ctrl+D", "Duplicate selection", "Backspace", "Delete selection", "Esc", "Select, move or resize" });
        group("Canvas", new[] { "Space", "Pan while held", "G", "Hand tool", "Ctrl+Scroll", "Zoom", "Ctrl+0", "Actual size", "F11", "Focus view" });
        group("Screenshots", new[] { book.Capture.VisibleShortcut, "Copy visible canvas", book.Capture.PageShortcut, "Copy entire page", "Ctrl+Alt+S", "Snip the screen", "Ctrl+V", "Paste an image" });
        group("Pages", new[] { "Ctrl+K", "Quick jump", "Ctrl+T", "New page", "Ctrl+W", "Close tab", "Ctrl+Tab", "Next tab", "F2", "Rename page", "Ctrl+F", "Search pages", "Ctrl+L", "Library", "Ctrl+B", "Sidebar" });
        group("Editing", new[] { "Ctrl+Z", "Undo", "Ctrl+Y", "Redo", "Ctrl+S", "Save, and save as PDF", "Ctrl+Shift+S", "Export editable copy", "Ctrl+,", "Settings", "F1", "Shortcuts" });
    }

    private bool recordingShortcut;

    // Click, then press the new combination. Escape keeps the old one.
    private Button ShortcutRecorder(string name, Func<string> get, Func<KeyGesture, string> set, TextBlock message)
    {
        var button = QuietButton(get(), null, null);
        button.MinWidth = 150;
        System.Windows.Automation.AutomationProperties.SetName(button, name);
        Action<string> show = text => ((TextBlock)((StackPanel)button.Content).Children[0]).Text = text;
        bool recording = false;
        Action stop = delegate { recording = recordingShortcut = false; show(get()); button.Background = ButtonFill; };
        button.Click += delegate
        {
            recording = recordingShortcut = true;
            message.Text = "";
            show("Press keys…");
            button.Background = AccentLight;
            button.Focus();
        };
        button.LostKeyboardFocus += delegate { if (recording) stop(); };
        button.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
        {
            if (!recording) return;
            e.Handled = true;
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape) { stop(); return; }
            if (key == Key.LeftCtrl || key == Key.RightCtrl || key == Key.LeftShift || key == Key.RightShift || key == Key.LeftAlt || key == Key.RightAlt || key == Key.LWin || key == Key.RWin) return;
            KeyGesture gesture = null;
            try { gesture = new KeyGesture(key, Keyboard.Modifiers); }
            catch (NotSupportedException) { }
            catch (ArgumentException) { }
            message.Text = set(gesture) ?? "";
            stop();
        };
        return button;
    }

    private string SetCaptureShortcut(bool page, KeyGesture gesture)
    {
        if (!IsCaptureShortcutAvailable(gesture)) return "That shortcut is taken. Use Ctrl with Shift or Alt and a letter, number or function key.";
        if (SameCaptureShortcut(gesture, ReadCaptureShortcut(page ? book.Capture.VisibleShortcut : book.Capture.PageShortcut))) return "Use a different shortcut for each screenshot.";
        string text = new KeyGestureConverter().ConvertToInvariantString(gesture);
        if (page) book.Capture.PageShortcut = text;
        else book.Capture.VisibleShortcut = text;
        UpdateCaptureTooltips();
        ScheduleSave();
        return null;
    }

    private static readonly int[] CaptureResolutions = { 96, 144, 192, 240, 300, 384, 600 };

    private void CaptureSettingsPage(StackPanel page)
    {
        var message = Label("", Ui.Small, Danger, FontWeights.Normal, new Thickness(3, 8, 3, 0));
        message.TextWrapping = TextWrapping.Wrap;
        var capture = SettingGroup(page, "Copy as picture");
        SettingRow(capture, "Copy visible canvas", "Copies what you can see of the page.", ShortcutRecorder("Copy visible canvas shortcut", () => book.Capture.VisibleShortcut, gesture => SetCaptureShortcut(false, gesture), message));
        SettingRow(capture, "Copy entire page", "Copies the whole page, even parts off screen.", ShortcutRecorder("Copy entire page shortcut", () => book.Capture.PageShortcut, gesture => SetCaptureShortcut(true, gesture), message));
        SettingChoice(capture, "Resolution", null, CaptureResolutions.Select(value => value + " DPI").ToArray(), Math.Max(0, Array.IndexOf(CaptureResolutions, book.Capture.Resolution)),
            index => SaveSetting(delegate { book.Capture.Resolution = CaptureResolutions[index]; }));
        SettingSwitch(capture, "Include paper pattern", null, book.Capture.PaperPattern, on => SaveSetting(delegate { book.Capture.PaperPattern = on; }));
        SettingSwitch(capture, "Include page boundaries", null, book.Capture.PageGuides, on => SaveSetting(delegate { book.Capture.PageGuides = on; }));
        page.Children.Add(message);
        if (current == null) return;
        var export = SettingGroup(page, "Export");
        SettingButton(export, "Export " + DisplayTitle(current), "PDF, PNG, JPEG or SVG with page size, margins and quality.", "Export…", ShowExport);
    }

    private void StorageSettings(StackPanel page)
    {
        var group = SettingGroup(page, null);
        SettingButton(group, "Notebook location", Path.GetDirectoryName(dataFile), "Show in folder", delegate
        {
            try { Process.Start("explorer.exe", "/select,\"" + dataFile + "\""); }
            catch (System.ComponentModel.Win32Exception error) { SetStatus("Could not open the folder. " + error.Message); }
        });
        SettingButton(group, "Saved versions", "Noteleaf saves as you write and keeps earlier versions on this PC.", "View versions…", delegate { ShowSavedVersions(settingsWindow ?? this); });
        var copies = SettingGroup(page, "Editable copies");
        SettingButton(copies, "Export notebook", "One file with every section and page. Use it as a backup or to move to another PC.", "Export copy…", ExportNotebookCopy);
        SettingButton(copies, "Import notebook", "Adds its sections to this notebook. Nothing is replaced.", "Import…", ImportNotebookCopy);
    }

    private static readonly string[] MotionChoices = { null, "On", "Off" };

    private void ApplyMotionChoice()
    {
        motionChoice = book.Motion;
        if (Application.Current != null) Application.Current.Resources["NoteleafPopupAnimation"] = MotionEnabled ? PopupAnimation.Fade : PopupAnimation.None;
    }

    private void AccessibilitySettings(StackPanel page)
    {
        var group = SettingGroup(page, null);
        SettingRow(group, "Interface animation", SystemParameters.ClientAreaAnimation ? "Automatic follows Windows, where animation effects are on." : "Automatic follows Windows, where animation effects are off. Choose On to animate Noteleaf anyway.",
            new Segmented("Interface animation", new[] { "Automatic", "On", "Off" }, Math.Max(0, Array.IndexOf(MotionChoices, book.Motion)), delegate(int index)
            {
                SaveSetting(delegate { book.Motion = MotionChoices[index]; });
                ApplyMotionChoice();
            }) { Width = 264 });
        var keys = SettingGroup(page, "Keyboard");
        SettingRow(keys, "Menus", "Tab reaches every control. Shift+F10 opens a page, section or toolbar menu, arrow keys move through it and Esc closes it.", null);
        SettingRow(keys, "Tool options", "Press F4 on a pen, the eraser or the lasso.", null);
    }

    private void AdvancedSettings(StackPanel page)
    {
        var group = SettingGroup(page, null);
        SettingButton(group, "Reset workspace layout", "Toolbar position and tool order, and the sidebar. Pages, pens and settings stay.", "Reset layout", delegate
        {
            book.ToolbarOrder.Clear();
            LayoutToolbar();
            book.ToolbarX = .5;
            book.ToolbarY = .04;
            DockToolbar(false);
            if (focusView) ToggleFocusView();
            if (book.SidebarHidden) ToggleSidebar();
        });
        var about = SettingGroup(page, "About");
        var version = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
        SettingRow(about, "Noteleaf " + version.Major + "." + version.Minor + (version.Build > 0 ? "." + version.Build : ""), "Notebook format " + NotebookFormat + ". Everything stays on this PC.", null);
    }
}