using System.Collections.Generic;
using System;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;

internal sealed partial class Noteleaf
{
    private const string BrandIcon = "M4,6 Q8,4 12,7 Q16,4 20,6 L20,18 Q16,16 12,19 Q8,16 4,18 Z M12,7 L12,19 M7,9 L9,10 M15,10 L17,9";
    private const string AppearanceIcon = "M4,6 L20,6 M4,12 L20,12 M4,18 L20,18 M8,4 L8,8 M15,10 L15,14 M9,16 L9,20";
    private const string ExportIcon = "M12,15 L12,3 M8,7 L12,3 L16,7 M5,11 L5,20 L19,20 L19,11";
    private static readonly FontFamily WorkspaceFont = new FontFamily("Segoe UI Variable Text, Segoe UI");
    private static readonly SolidColorBrush Ink = Token("#25282C");
    private static readonly SolidColorBrush Muted = Token("#5B626A");
    private static readonly SolidColorBrush Accent = Token("#343A42");
    private static readonly SolidColorBrush OnAccent = Token("#FFFFFF");
    private static readonly SolidColorBrush AccentLight = Token("#E3E7EB");
    private static readonly SolidColorBrush Line = Token("#DEE1E5");
    private static readonly SolidColorBrush Side = Token("#F2F3F5");
    private static readonly SolidColorBrush Workspace = Token("#E2E5E8");
    private static readonly SolidColorBrush White = Token("#FFFFFF");
    private static readonly SolidColorBrush Chrome = Token("#F8F9FA");
    private static readonly SolidColorBrush PaperEdge = Token("#D8DADC");
    private static readonly SolidColorBrush HoverFill = Token("#1018202B");
    private static readonly SolidColorBrush PressFill = Token("#2018202B");
    private static readonly SolidColorBrush ScrollThumb = Token("#B8BEC5");
    private static readonly SolidColorBrush Success = Token("#467961");
    private static readonly SolidColorBrush Danger = Token("#AF3246");
    private static readonly Brush Paper = ColorBrush("#FFFEFA");

    private static SolidColorBrush Token(string hex)
    {
        var brush = new SolidColorBrush();
        var tone = new Tone { Color = (Color)ColorConverter.ConvertFromString(hex) };
        BindingOperations.SetBinding(brush, SolidColorBrush.ColorProperty, new Binding("Color") { Source = tone });
        return brush;
    }

    private static void SetTone(SolidColorBrush brush, string hex)
    {
        var binding = BindingOperations.GetBinding(brush, SolidColorBrush.ColorProperty);
        ((Tone)binding.Source).Color = (Color)ColorConverter.ConvertFromString(hex);
    }

    private sealed class Tone : INotifyPropertyChanged
    {
        private Color color;
        public event PropertyChangedEventHandler PropertyChanged;
        public Color Color
        {
            get { return color; }
            set
            {
                if (color == value) return;
                color = value;
                var changed = PropertyChanged;
                if (changed != null) changed(this, new PropertyChangedEventArgs("Color"));
            }
        }
    }

    private static void ApplyWorkspacePalette(bool dark)
    {
        SetTone(Ink, dark ? "#ECEDEE" : "#1D1F22");
        SetTone(Muted, dark ? "#A5AAB1" : "#5F646B");
        SetTone(Accent, dark ? "#D5DAE0" : "#343A42");
        SetTone(OnAccent, dark ? "#20262E" : "#FFFFFF");
        SetTone(AccentLight, dark ? "#40454C" : "#E3E7EB");
        SetTone(Line, dark ? "#3A3C40" : "#DCDEE1");
        SetTone(Side, dark ? "#202123" : "#EEEFF1");
        SetTone(Workspace, dark ? "#1B1C1E" : "#E9EAEC");
        SetTone(White, dark ? "#2C2D30" : "#FFFFFF");
        SetTone(Chrome, dark ? "#242527" : "#F5F5F6");
        SetTone(Well, dark ? "#1F2022" : "#E8EAED");
        SetTone(ButtonFill, dark ? "#3B3D42" : "#E2E5E9");
        SetTone(Raised, dark ? "#46484D" : "#FFFFFF");
        SetTone(Knob, dark ? "#F2F3F4" : "#FFFFFF");
        SetTone(Hairline, dark ? "#1AFFFFFF" : "#1F000000");
        SetTone(PaperEdge, dark ? "#4A4D52" : "#D5D7DA");
        SetTone(HoverFill, dark ? "#12FFFFFF" : "#0E18202B");
        SetTone(PressFill, dark ? "#22FFFFFF" : "#1C18202B");
        SetTone(ScrollThumb, dark ? "#5E6268" : "#B8BCC2");
        SetTone(Success, dark ? "#93C8AF" : "#3F7259");
        SetTone(Danger, dark ? "#FF98A6" : "#AF3246");
    }

    private void ConfigureWorkspaceChrome()
    {
        WindowStyle = WindowStyle.None;
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = Ui.TitleRow, ResizeBorderThickness = new Thickness(6),
            // One line of Windows' own frame is enough for it to draw the window's shadow.
            GlassFrameThickness = new Thickness(0, 0, 0, 1), CornerRadius = new CornerRadius(0),
            UseAeroCaptionButtons = false
        });
        SourceInitialized += delegate { ((HwndSource)PresentationSource.FromVisual(this)).AddHook(LimitMaximizedWindow); };
        Loaded += delegate { ((HwndSource)PresentationSource.FromVisual(this)).AddHook(OfferSnapLayouts); };
        var resources = Application.Current.Resources;
        if (resources[typeof(ToolTip)] == null) resources[typeof(ToolTip)] = ToolTipStyle();
        InstallThemedControls(resources);
        WatchNativeWindow(this);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPoint
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowSizeLimits
    {
        public WindowPoint Reserved, MaxSize, MaxPosition, MinTrackSize, MaxTrackSize;
    }

    private static IntPtr LimitMaximizedWindow(IntPtr handle, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int getMinMaxInfo = 0x0024;
        if (message != getMinMaxInfo) return IntPtr.Zero;
        var monitor = System.Windows.Forms.Screen.FromHandle(handle);
        var area = monitor.WorkingArea;
        var limits = (WindowSizeLimits)Marshal.PtrToStructure(lParam, typeof(WindowSizeLimits));
        limits.MaxPosition = new WindowPoint { X = area.Left - monitor.Bounds.Left, Y = area.Top - monitor.Bounds.Top };
        limits.MaxSize = new WindowPoint { X = area.Width, Y = area.Height };
        // Answering this message replaces Windows' own limits, so the smallest size has to be given here too.
        var source = HwndSource.FromHwnd(handle);
        var window = source == null ? null : source.RootVisual as Window;
        if (window != null)
        {
            var scale = source.CompositionTarget.TransformToDevice;
            limits.MinTrackSize = new WindowPoint { X = (int)Math.Ceiling(window.MinWidth * scale.M11), Y = (int)Math.Ceiling(window.MinHeight * scale.M22) };
        }
        Marshal.StructureToPtr(limits, lParam, false);
        handled = true;
        return IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PointerWatch { public int Size, Flags; public IntPtr Window; public int HoverTime; }

    [DllImport("user32.dll")] private static extern bool TrackMouseEvent(ref PointerWatch watch);

    private Button maximizeButton;
    private bool maximizePressed;

    // Windows shows its snap layouts over a maximize button it recognizes, and then sends the button's mouse messages here.
    private IntPtr OfferSnapLayouts(IntPtr handle, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int hitTest = 0x84, move = 0xA0, down = 0xA1, up = 0xA2, doubleDown = 0xA3, leave = 0x2A2, maximize = 9;
        if (message == hitTest)
        {
            if (maximizeButton == null || !maximizeButton.IsVisible || ResizeMode == ResizeMode.NoResize) return IntPtr.Zero;
            int packed = unchecked((int)lParam.ToInt64());
            var at = maximizeButton.PointFromScreen(new Point((short)(packed & 0xffff), (short)(packed >> 16)));
            // The top edge still resizes the window.
            if (at.X < 0 || at.X >= maximizeButton.ActualWidth || at.Y < (WindowState == WindowState.Maximized ? 0 : 6) || at.Y >= maximizeButton.ActualHeight) return IntPtr.Zero;
            handled = true;
            return new IntPtr(maximize);
        }
        if (message == move)
        {
            bool over = wParam.ToInt32() == maximize;
            maximizeButton.Background = over ? HoverFill : Brushes.Transparent;
            if (over) Swell.Point(maximizeButton);
            else Swell.Leave(maximizeButton);
            if (over)
            {
                var watch = new PointerWatch { Size = Marshal.SizeOf(typeof(PointerWatch)), Flags = 0x12, Window = handle };
                TrackMouseEvent(ref watch);
            }
        }
        else if (message == leave)
        {
            maximizeButton.Background = Brushes.Transparent;
            Swell.Leave(maximizeButton);
            maximizePressed = false;
        }
        else if ((message == down || message == doubleDown) && wParam.ToInt32() == maximize)
        {
            maximizePressed = handled = true;
            maximizeButton.Background = PressFill;
        }
        else if (message == up && wParam.ToInt32() == maximize)
        {
            handled = true;
            maximizeButton.Background = Brushes.Transparent;
            if (maximizePressed) maximizeButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            maximizePressed = false;
        }
        return IntPtr.Zero;
    }

    private static Style WorkspaceScrollStyle()
    {
        const string markup = @"
<Style xmlns=""http://schemas.microsoft.com/winfx/2006/xaml/presentation""
       xmlns:x=""http://schemas.microsoft.com/winfx/2006/xaml"" xmlns:m=""clr-namespace:NoteleafMotion;assembly=Noteleaf"" TargetType=""ScrollBar"">
  <Setter Property=""Width"" Value=""12"" />
  <Setter Property=""Background"" Value=""Transparent"" />
  <Setter Property=""Template"">
    <Setter.Value>
      <ControlTemplate TargetType=""ScrollBar"">
        <Grid Background=""{TemplateBinding Background}"">
          <Track x:Name=""PART_Track"" Orientation=""{TemplateBinding Orientation}"" IsDirectionReversed=""True"">
            <Track.DecreaseRepeatButton>
              <RepeatButton x:Name=""Decrease"" Command=""ScrollBar.PageUpCommand"" Focusable=""False"">
                <RepeatButton.Template><ControlTemplate TargetType=""RepeatButton""><Border Background=""Transparent"" /></ControlTemplate></RepeatButton.Template>
              </RepeatButton>
            </Track.DecreaseRepeatButton>
            <Track.Thumb>
              <Thumb x:Name=""Handle"" Margin=""2,2,3,2"" Background=""{DynamicResource NoteleafScrollThumb}"">
                <Thumb.Template>
                  <ControlTemplate TargetType=""Thumb"">
                    <Border x:Name=""Pill"" Background=""{TemplateBinding Background}"" CornerRadius=""4"" m:Feel.Shown="".6""/>
                    <ControlTemplate.Triggers>
                      <Trigger Property=""IsMouseOver"" Value=""True""><Setter TargetName=""Pill"" Property=""m:Feel.Shown"" Value=""1""/></Trigger>
                      <Trigger Property=""IsDragging"" Value=""True""><Setter TargetName=""Pill"" Property=""m:Feel.Shown"" Value=""1""/></Trigger>
                    </ControlTemplate.Triggers>
                  </ControlTemplate>
                </Thumb.Template>
              </Thumb>
            </Track.Thumb>
            <Track.IncreaseRepeatButton>
              <RepeatButton x:Name=""Increase"" Command=""ScrollBar.PageDownCommand"" Focusable=""False"">
                <RepeatButton.Template><ControlTemplate TargetType=""RepeatButton""><Border Background=""Transparent"" /></ControlTemplate></RepeatButton.Template>
              </RepeatButton>
            </Track.IncreaseRepeatButton>
          </Track>
        </Grid>
        <ControlTemplate.Triggers>
          <Trigger Property=""Orientation"" Value=""Horizontal"">
            <Setter TargetName=""PART_Track"" Property=""IsDirectionReversed"" Value=""False""/>
            <Setter TargetName=""Decrease"" Property=""Command"" Value=""ScrollBar.PageLeftCommand""/>
            <Setter TargetName=""Increase"" Property=""Command"" Value=""ScrollBar.PageRightCommand""/>
          </Trigger>
        </ControlTemplate.Triggers>
      </ControlTemplate>
    </Setter.Value>
  </Setter>
  <Style.Triggers>
    <Trigger Property=""Orientation"" Value=""Horizontal"">
      <Setter Property=""Width"" Value=""Auto""/>
      <Setter Property=""Height"" Value=""12""/>
    </Trigger>
  </Style.Triggers>
</Style>";
        return (Style)System.Windows.Markup.XamlReader.Parse(markup);
    }

    private UIElement BuildCaptionButtons()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        WindowChrome.SetIsHitTestVisibleInChrome(row, true);
        var minimize = CaptionButton("M5,12 L19,12", "Minimize", delegate { SystemCommands.MinimizeWindow(this); });
        var maximize = CaptionButton("M6,6 L18,6 L18,18 L6,18 Z", "Maximize or restore", delegate
        {
            if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
            else SystemCommands.MaximizeWindow(this);
        });
        maximizeButton = maximize;
        StateChanged += delegate
        {
            maximize.Content = IconGlyph(WindowState == WindowState.Maximized
                ? "M5,9 L15,9 L15,19 L5,19 Z M9,6 L19,6 L19,16 L15,16" : "M6,6 L18,6 L18,18 L6,18 Z", Muted, 12);
            maximize.ToolTip = WindowState == WindowState.Maximized ? "Restore window" : "Maximize window";
        };
        var close = CaptionButton(CloseIcon, "Close window", delegate { SystemCommands.CloseWindow(this); });
        close.MouseEnter += delegate
        {
            close.Background = Danger;
            close.Content = IconGlyph(CloseIcon, new SolidColorBrush(AppearanceMath.Legible(Colors.White, Danger.Color, 4.5)), 12);
        };
        close.MouseLeave += delegate { close.Background = Brushes.Transparent; close.Content = IconGlyph(CloseIcon, Muted, 12); };
        row.Children.Add(minimize);
        row.Children.Add(maximize);
        row.Children.Add(close);
        return row;
    }

    private static Button CaptionButton(string geometry, string name, Action action)
    {
        var button = DockButton(null, name, action);
        button.Width = 46;
        button.Height = Ui.TitleRow - 1;
        button.Cursor = Cursors.Arrow;
        button.Template = ButtonTemplate(radius: 0);
        button.Content = IconGlyph(geometry, Muted, 12);
        return button;
    }

    private static readonly string[] AccentNames = { "Graphite", "Leaf", "Blue", "Teal", "Berry", "Amber", "Violet" };
    private static readonly string[] AccentColors = { null, "#2E6B5E", "#3564BD", "#177D72", "#AA3C60", "#A25D19", "#7355B2" };

    // The same theme and accent controls appear in the quick popover and in Settings.
    private void AddAppearanceControls(Panel panel, double tileHeight, Action customAccent)
    {
        var modes = new UniformGrid { Columns = 3 };
        panel.Children.Add(modes);
        var tiles = new List<Button>();
        foreach (string name in new[] { "Light", "Dark", "System" })
        {
            string mode = name;
            var choice = PreviewTile(AppearancePreview(name, tileHeight - 34), name == "System" ? "Windows" : name, name == AppearanceMode, null);
            choice.Tag = mode;
            choice.Height = tileHeight;
            choice.Click += delegate
            {
                UseAppearance(mode);
                foreach (var tile in tiles) tile.Background = Equals(tile.Tag, mode) ? AccentLight : Brushes.Transparent;
            };
            tiles.Add(choice);
            modes.Children.Add(choice);
        }
        var accents = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 8, 0, 4) };
        var swatches = new List<Button>();
        for (int i = 0; i < AccentColors.Length; i++)
        {
            string hex = AccentColors[i];
            Button swatch = null;
            swatch = Swatch(AccentNames[i] + " accent", (Color)ColorConverter.ConvertFromString(hex ?? "#6A727C"),
                string.Equals(hex, book.AppearanceAccent, StringComparison.OrdinalIgnoreCase), delegate
            {
                SetAccent(hex);
                foreach (var item in swatches) MarkSwatch(item, item == swatch);
            });
            swatches.Add(swatch);
            accents.Children.Add(swatch);
        }
        var custom = DockButton(PlusIcon, "Custom accent color", customAccent);
        custom.Width = custom.Height = Ui.ControlHeight;
        accents.Children.Add(custom);
        panel.Children.Add(accents);
    }

    private void ChooseAccent(Window owner)
    {
        var color = ChooseColor("Custom accent color", Accent.Color, owner);
        if (color.HasValue) SetAccent(AppearanceMath.Hex(color.Value));
    }

    private void ShowAppearancePopover(Button anchor)
    {
        var panel = PopoverPanel("Appearance", 270);
        AddAppearanceControls(panel, 76, delegate { ClosePopover(); ChooseAccent(this); });
        panel.Children.Add(MenuLine());
        panel.Children.Add(PopoverAction("Settings…", GearIcon, delegate { ShowSettings("General"); }, "Ctrl+,"));
        panel.Children.Add(PopoverAction("Keyboard shortcuts", KeyboardIcon, ShowShortcuts, "F1"));
        ShowPopover(anchor, panel);
    }

    private void SetWorkspaceAppearance(bool dark)
    {
        UseAppearance(dark ? "Dark" : "Light");
    }

    private static Style ToolTipStyle()
    {
        var frame = RoundedSurface(8);
        frame.SetValue(Border.PaddingProperty, new Thickness(9, 5, 9, 5));
        frame.SetValue(NoteleafMotion.Feel.EnterProperty, 3.0);
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(ContentPresenter.ContentProperty, new TemplateBindingExtension(ContentControl.ContentProperty));
        frame.AppendChild(content);
        var style = new Style(typeof(ToolTip));
        style.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(ToolTip)) { VisualTree = frame }));
        style.Setters.Add(new Setter(Control.FontFamilyProperty, WorkspaceFont));
        style.Setters.Add(new Setter(Control.FontSizeProperty, 12.0));
        style.Setters.Add(new Setter(Control.ForegroundProperty, Ink));
        return style;
    }

    private static FrameworkElementFactory RoundedSurface(double radius)
    {
        var frame = new FrameworkElementFactory(typeof(Border));
        frame.SetValue(Border.BackgroundProperty, White);
        frame.SetValue(Border.BorderBrushProperty, Line);
        frame.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
        return frame;
    }

    private static ContextMenu MakeContextMenu()
    {
        var frame = RoundedSurface(Ui.RadiusCard);
        frame.SetValue(Border.PaddingProperty, new Thickness(5));
        frame.SetValue(NoteleafMotion.Feel.EnterProperty, -4.0);
        var list = new FrameworkElementFactory(typeof(ItemsPresenter));
        frame.AppendChild(list);
        var menu = new ContextMenu { HasDropShadow = true, FontFamily = WorkspaceFont, Foreground = Ink,
            Template = new ControlTemplate(typeof(ContextMenu)) { VisualTree = frame } };
        menu.Resources[typeof(MenuItem)] = FlatMenuItemStyle();
        return menu;
    }

    private static TextBox CreateTextInput()
    {
        var input = new TextBox();
        var menu = MakeContextMenu();
        menu.Items.Add(new MenuItem { Command = ApplicationCommands.Cut, CommandTarget = input });
        menu.Items.Add(new MenuItem { Command = ApplicationCommands.Copy, CommandTarget = input });
        var paste = new MenuItem { Header = "Paste" };
        paste.Click += delegate
        {
            try { input.Paste(); }
            catch (UnauthorizedAccessException) { }
            catch (System.Runtime.InteropServices.COMException) { }
        };
        menu.Items.Add(paste);
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Command = ApplicationCommands.SelectAll, CommandTarget = input });
        input.ContextMenu = menu;
        return input;
    }

    private static Style FlatMenuItemStyle()
    {
        var frame = new FrameworkElementFactory(typeof(Border), "ItemFrame");
        frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(Ui.RadiusSmall));
        frame.SetValue(Border.PaddingProperty, new Thickness(10, 6, 14, 6));
        frame.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        var title = new FrameworkElementFactory(typeof(ContentPresenter));
        title.SetValue(ContentPresenter.ContentSourceProperty, "Header");
        frame.AppendChild(title);
        var template = new ControlTemplate(typeof(MenuItem)) { VisualTree = frame };
        var selected = new Trigger { Property = MenuItem.IsHighlightedProperty, Value = true };
        selected.Setters.Add(new Setter(Border.BackgroundProperty, AccentLight, "ItemFrame"));
        template.Triggers.Add(selected);
        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(UIElement.OpacityProperty, .48, "ItemFrame"));
        template.Triggers.Add(disabled);
        var style = new Style(typeof(MenuItem));
        style.Setters.Add(new Setter(Control.TemplateProperty, template));
        style.Setters.Add(new Setter(Control.FontFamilyProperty, WorkspaceFont));
        style.Setters.Add(new Setter(Control.FontSizeProperty, 13.0));
        style.Setters.Add(new Setter(Control.ForegroundProperty, Ink));
        return style;
    }

    private void PrepareWorkspaceReview(string folder)
    {
        Directory.CreateDirectory(folder);
        Topmost = true;
        WindowStartupLocation = WindowStartupLocation.Manual;
        SourceInitialized += delegate
        {
            var screen = FormsScreenBounds();
            var dpi = VisualTreeHelper.GetDpi(this);
            Left = screen.Left / dpi.DpiScaleX;
            Top = screen.Top / dpi.DpiScaleY;
            Width = screen.Width / dpi.DpiScaleX;
            Height = screen.Height / dpi.DpiScaleY;
        };
        ContentRendered += delegate
        {
            var sample = current;
            sample.Title = "Sampling & aliasing";
            titleBox.Text = sample.Title;
            activeSection.Title = "Sampling";
            activeSection.Pages.Add(new Note { Title = "Nyquist examples" });
            activeSection.Pages.Add(new Note { Title = "Sampled spectra" });
            activeSection.Pages.Add(new Note { Title = "Reconstruction" });
            book.Sections.Add(new Section { Title = "Fourier analysis", Pages = { new Note { Title = "Transform pairs" } } });
            var labs = new Section { Title = "Lab notes", Pages = { new Note { Title = "Lab 03" } } };
            book.Sections.Add(labs);
            OpenNote(book.Sections[0].Pages[1]);
            OpenNote(labs.Pages[0]);
            OpenNote(sample);
            RebuildSections();
            RebuildPageList();
            SetStatus("");
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(680) };
            int stage = 0;
            timer.Tick += delegate
            {
                timer.Stop();
                if (stage == 0)
                {
                    SavePng(CaptureMonitor(), Path.Combine(folder, "workspace-light.png"));
                    ShowPenDetails(PenAnchor(ActivePreset), ActivePreset);
                }
                else if (stage == 1)
                {
                    SavePng(CaptureMonitor(), Path.Combine(folder, "workspace-pen.png"));
                    ClosePopover();
                    ShowAppearancePopover(appearanceButton);
                }
                else if (stage == 2)
                {
                    SavePng(CaptureMonitor(), Path.Combine(folder, "workspace-light-appearance.png"));
                    ClosePopover();
                }
                else if (stage == 3)
                {
                    CaptureAppearanceDialogs(Path.Combine(folder, "light-dialogs"));
                    SetWorkspaceAppearance(true);
                    SetAccent("#3564BD");
                    var points = new StylusPointCollection(new[] { new Point(136, 430), new Point(400, 430), new Point(400, 605) });
                    canvas.Strokes.Add(new System.Windows.Ink.Stroke(points, new System.Windows.Ink.DrawingAttributes
                    {
                        Color = Colors.Black, Width = 3, Height = 3, IgnorePressure = true
                    }));
                    ApplyPaperTone("Dark");
                    var paper = paperOptions.Copy();
                    paper.Mode = SheetMode.InfiniteVertical;
                    var printing = printSettings.Copy();
                    printing.Guides = true;
                    printing.PageNumbers = true;
                    printing.Breaks.Add(690);
                    ApplyPaper(paper, printing);
                    SetStatus("");
                }
                else if (stage == 4)
                {
                    SavePng(CaptureMonitor(), Path.Combine(folder, "workspace-dark.png"));
                    var section = (Button)sectionList.Children[0];
                    ShowSectionOptions(section, (Section)section.Tag);
                }
                else if (stage == 5)
                {
                    SavePng(CaptureMonitor(), Path.Combine(folder, "workspace-dark-menu.png"));
                    ClosePopover();
                    ShowPenDetails(PenAnchor(ActivePreset), ActivePreset);
                }
                else if (stage == 6)
                {
                    SavePng(CaptureMonitor(), Path.Combine(folder, "workspace-dark-pen.png"));
                    ClosePopover();
                    ShowAppearancePopover(appearanceButton);
                }
                else if (stage == 7)
                {
                    SavePng(CaptureMonitor(), Path.Combine(folder, "workspace-dark-appearance.png"));
                    ClosePopover();
                }
                else
                {
                    CaptureAppearanceDialogs(Path.Combine(folder, "dark-dialogs"));
                    Close();
                    return;
                }
                stage++;
                timer.Start();
            };
            SetWorkspaceAppearance(false);
            timer.Start();
        };
    }

    private void CaptureAppearanceDialogs(string path)
    {
        Directory.CreateDirectory(path);
        verificationPreviewFolder = path;
        try
        {
            ShowExport();
            ShowPaperPicker();
            ShowHandwriting();
            ChooseColor("Custom accent color", Accent.Color);
            EnterName("Rename section", "Section name", activeSection.Title);
            ShowNotice("Notebook saved", "The notebook is available on this PC.", "Close");
            if (effectiveDark)
            {
                verificationPreviewFolder = Path.Combine(path, "paper-layout");
                Directory.CreateDirectory(verificationPreviewFolder);
                ShowPaperPicker(1);
                verificationPreviewFolder = Path.Combine(path, "paper-pdf");
                Directory.CreateDirectory(verificationPreviewFolder);
                ShowPaperPicker(2);
            }
        }
        finally { verificationPreviewFolder = null; }
    }

    private static System.Drawing.Rectangle FormsScreenBounds()
    {
        return System.Windows.Forms.Screen.PrimaryScreen.Bounds;
    }
}
