using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;

internal static class AppearanceMath
{
    internal static Color Mix(Color from, Color to, double amount)
    {
        return Color.FromRgb((byte)Math.Round(from.R + (to.R - from.R) * amount),
            (byte)Math.Round(from.G + (to.G - from.G) * amount),
            (byte)Math.Round(from.B + (to.B - from.B) * amount));
    }

    private static double Linear(byte value)
    {
        double channel = value / 255.0;
        return channel <= .04045 ? channel / 12.92 : Math.Pow((channel + .055) / 1.055, 2.4);
    }

    private static double Luminance(Color color)
    {
        return .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B);
    }

    internal static double Contrast(Color first, Color second)
    {
        double a = Luminance(first) + .05;
        double b = Luminance(second) + .05;
        return Math.Max(a, b) / Math.Min(a, b);
    }

    internal static Color Legible(Color color, Color background, double ratio)
    {
        if (Contrast(color, background) >= ratio) return color;
        Color end = Contrast(Colors.White, background) > Contrast(Colors.Black, background) ? Colors.White : Colors.Black;
        double low = 0, high = 1;
        for (int pass = 0; pass < 10; pass++)
        {
            double middle = (low + high) / 2;
            if (Contrast(Mix(color, end, middle), background) >= ratio) high = middle;
            else low = middle;
        }
        return Mix(color, end, Math.Min(1, high + .006));
    }

    internal static string Hex(Color value) { return string.Format("#{0:X2}{1:X2}{2:X2}", value.R, value.G, value.B); }

    internal static bool TryColor(string text, out Color value)
    {
        value = Colors.Transparent;
        text = (text ?? "").Trim().TrimStart('#');
        uint number;
        if (text.Length != 6 || !uint.TryParse(text, System.Globalization.NumberStyles.AllowHexSpecifier,
            System.Globalization.CultureInfo.InvariantCulture, out number)) return false;
        value = Color.FromRgb((byte)(number >> 16), (byte)(number >> 8), (byte)number);
        return true;
    }
}

internal sealed partial class Noteleaf
{
    private static readonly SolidColorBrush AccentText = Token("#343A42");
    private static readonly SolidColorBrush AccentBorder = Token("#67717E");
    private static readonly SolidColorBrush SelectionText = Token("#20262E");
    private bool effectiveDark;
    private DispatcherTimer systemAppearanceWatcher;

    private static bool WindowsPrefersDark()
    {
        try
        {
            const string key = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
            return Equals(Registry.GetValue(key, "AppsUseLightTheme", 1), 0);
        }
        catch (System.Security.SecurityException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private string AppearanceMode
    {
        get
        {
            switch (book.AppearanceMode)
            {
                case "Dark": case "Light": case "System": return book.AppearanceMode;
                default: return book.DarkWorkspace ? "Dark" : book.FormatVersion > 0 ? "Light" : "System";
            }
        }
    }

    private bool ResolveDark()
    {
        return AppearanceMode == "Dark" || (AppearanceMode == "System" && WindowsPrefersDark());
    }

    private void StartAppearanceWatcher()
    {
        systemAppearanceWatcher = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(850) };
        systemAppearanceWatcher.Tick += delegate
        {
            bool next = ResolveDark();
            if (next == effectiveDark) return;
            FadeFromCurrentLook();
            RefreshAppearance(next);
        };
        if (AppearanceMode == "System") systemAppearanceWatcher.Start();
        Closed += delegate { systemAppearanceWatcher.Stop(); };
    }

    private void RefreshAppearance(bool dark)
    {
        effectiveDark = dark;
        ApplyWorkspacePalette(dark);
        Color chosen;
        if (!AppearanceMath.TryColor(book.AppearanceAccent, out chosen)) chosen = Accent.Color;
        Color selected = AppearanceMath.Mix(White.Color, chosen, dark ? .17 : .12);
        Color buttonText = AppearanceMath.Contrast(Colors.White, chosen) >= AppearanceMath.Contrast(Colors.Black, chosen)
            ? Colors.White : Colors.Black;
        SetTone(Accent, AppearanceMath.Hex(chosen));
        SetTone(OnAccent, AppearanceMath.Hex(buttonText));
        SetTone(AccentLight, AppearanceMath.Hex(selected));
        SetTone(AccentText, AppearanceMath.Hex(AppearanceMath.Legible(chosen, White.Color, 5.3)));
        SetTone(AccentBorder, AppearanceMath.Hex(AppearanceMath.Legible(chosen, White.Color, 3.2)));
        SetTone(SelectionText, AppearanceMath.Hex(AppearanceMath.Legible(Ink.Color, selected, 4.5)));
        if (activeSection != null) RebuildSections();
        if (LibraryOpen) RefreshLibrary();
        if (printGuides != null) printGuides.InvalidateVisual();
        if (Application.Current != null)
            foreach (Window window in Application.Current.Windows) UpdateNativeAppearance(window, dark);
    }

    private void UseAppearance(string mode)
    {
        book.AppearanceMode = mode;
        book.DarkWorkspace = mode == "Dark";
        if (ResolveDark() != effectiveDark) FadeFromCurrentLook();
        RefreshAppearance(ResolveDark());
        if (systemAppearanceWatcher != null)
        {
            if (mode == "System") systemAppearanceWatcher.Start();
            else systemAppearanceWatcher.Stop();
        }
        ScheduleSave();
    }

    private void SetAccent(string color)
    {
        book.AppearanceAccent = color;
        RefreshAppearance(ResolveDark());
        ScheduleSave();
    }

    private void WatchNativeWindow(Window window)
    {
        window.SourceInitialized += delegate { UpdateNativeAppearance(window, effectiveDark); };
    }

    private static void InstallThemedControls(ResourceDictionary resources)
    {
        if (resources.Contains("NoteleafSurface")) return;
        resources["NoteleafText"] = Ink;
        resources["NoteleafMuted"] = Muted;
        resources["NoteleafSurface"] = White;
        resources["NoteleafLine"] = Line;
        resources["NoteleafAccent"] = Accent;
        resources["NoteleafOnAccent"] = OnAccent;
        resources["NoteleafSelection"] = AccentLight;
        resources["NoteleafSelectionText"] = SelectionText;
        resources["NoteleafHover"] = HoverFill;
        resources["NoteleafFocus"] = AccentBorder;
        resources["NoteleafScrollThumb"] = ScrollThumb;
        resources["NoteleafKnob"] = Knob;
        resources["NoteleafHairline"] = Hairline;
        resources["NoteleafWell"] = Well;
        resources["NoteleafPopupAnimation"] = MotionEnabled ? PopupAnimation.Fade : PopupAnimation.None;
        resources[typeof(ScrollBar)] = WorkspaceScrollStyle();
        using (var templates = typeof(Noteleaf).Assembly.GetManifestResourceStream("ThemedControls.xaml"))
            resources.MergedDictionaries.Add((ResourceDictionary)System.Windows.Markup.XamlReader.Load(templates));
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int bytes);

    private static void UpdateNativeAppearance(Window window, bool dark)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        int immersive = dark ? 1 : 0;
        int header = ColorRef(Chrome.Color), text = ColorRef(Ink.Color), border = ColorRef(Line.Color);
        // Windows 11 rounds the window and squares it again when it is maximized or snapped. Older versions ignore this.
        int rounded = 2;
        DwmSetWindowAttribute(handle, 33, ref rounded, sizeof(int));
        DwmSetWindowAttribute(handle, 20, ref immersive, sizeof(int));
        DwmSetWindowAttribute(handle, 34, ref border, sizeof(int));
        DwmSetWindowAttribute(handle, 35, ref header, sizeof(int));
        DwmSetWindowAttribute(handle, 36, ref text, sizeof(int));
    }

    private static int ColorRef(Color color) { return color.R | color.G << 8 | color.B << 16; }

    private Color? ChooseColor(string title, Color initial, Window owner = null)
    {
        var card = new StackPanel { Margin = new Thickness(18) };
        var window = ToolWindow(title, card, 372, 560);
        window.MinWidth = 340;
        window.ResizeMode = ResizeMode.NoResize;
        window.SizeToContent = SizeToContent.Height;
        if (owner != null) window.Owner = owner;
        var field = new ColorField { Height = 176 };
        System.Windows.Automation.AutomationProperties.SetName(field, "Color field. Arrow keys change saturation and brightness, Page Up and Page Down change hue.");
        card.Children.Add(field);
        var line = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        card.Children.Add(line);
        var swatch = new Border { Width = 52, Height = Ui.ControlHeight, CornerRadius = new CornerRadius(Ui.RadiusControl), BorderBrush = Line,
            BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Bottom };
        DockPanel.SetDock(swatch, Dock.Left);
        line.Children.Add(swatch);
        var hexPanel = new StackPanel();
        line.Children.Add(hexPanel);
        var hex = Input(hexPanel, "Hex color", AppearanceMath.Hex(initial));
        var channels = new Slider[3];
        string[] labels = { "Red", "Green", "Blue" };
        byte[] initialValues = { initial.R, initial.G, initial.B };
        bool syncing = false;
        Color? result = null;
        for (int i = 0; i < channels.Length; i++)
            channels[i] = PaperSlider(card, labels[i], 0, 255, initialValues[i], 1, "", delegate
            {
                if (!syncing) hex.Text = AppearanceMath.Hex(Color.FromRgb((byte)channels[0].Value, (byte)channels[1].Value, (byte)channels[2].Value));
            });
        Action<Color> refresh = color =>
        {
            syncing = true;
            channels[0].Value = color.R;
            channels[1].Value = color.G;
            channels[2].Value = color.B;
            swatch.Background = new SolidColorBrush(color);
            field.Show(color);
            syncing = false;
        };
        refresh(initial);
        field.Picked = color => hex.Text = AppearanceMath.Hex(color);
        var validation = ReviewStatus(card, " ");
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        card.Children.Add(actions);
        var cancelButton = ReviewAction(actions, "Cancel", false, () => window.Close());
        cancelButton.IsCancel = true;
        cancelButton.Margin = new Thickness(0, 0, 8, 0);
        var apply = ReviewAction(actions, "Apply color", true);
        apply.Margin = new Thickness(0);
        apply.IsDefault = true;
        hex.TextChanged += delegate
        {
            if (syncing) return;
            Color value;
            apply.IsEnabled = AppearanceMath.TryColor(hex.Text, out value);
            validation.Text = apply.IsEnabled ? " " : "Enter a six-digit hex color.";
            if (apply.IsEnabled) refresh(value);
        };
        apply.Click += delegate
        {
            Color value;
            if (!AppearanceMath.TryColor(hex.Text, out value)) return;
            result = value;
            window.Close();
        };
        window.ShowDialog();
        return result;
    }

    private bool ShowNotice(string title, string message, string confirm, string cancel = null)
    {
        var panel = new StackPanel { Margin = new Thickness(22) };
        panel.Children.Add(Label(title, 20, Ink, FontWeights.SemiBold, new Thickness(0, 0, 0, 9)));
        var body = Label(message, 14, Muted);
        body.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(body);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 22, 0, 0) };
        panel.Children.Add(actions);
        var window = new Window
        {
            Owner = this, Title = title, Width = 440, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, FontFamily = WorkspaceFont,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Side,
            Content = new Border { Background = Side, Child = panel }
        };
        WatchNativeWindow(window);
        CaptureReviewDialog(window);
        if (cancel != null)
        {
            var dismiss = ReviewAction(actions, cancel, false, () => window.Close());
            dismiss.IsCancel = true;
            dismiss.Margin = new Thickness(0, 8, 8, 0);
        }
        var accept = ReviewAction(actions, confirm, true, () => window.DialogResult = true);
        accept.IsDefault = cancel == null;
        if (confirm.StartsWith("Delete", StringComparison.Ordinal))
        {
            accept.Background = Danger;
            accept.Foreground = AppearanceMath.Contrast(Colors.White, Danger.Color) >= 4.5 ? Brushes.White : Brushes.Black;
        }
        return window.ShowDialog() == true;
    }

    private void VerifyAppearance(string reportPath, System.Collections.Generic.List<string> report)
    {
        string dir = Path.Combine(Path.GetDirectoryName(reportPath), "appearance-restart");
        Directory.CreateDirectory(dir);
        string testBook = Path.Combine(dir, "notebook.xml");
        var sample = new Noteleaf(testBook);
        try
        {
            sample.UseAppearance("System");
            if (sample.effectiveDark != WindowsPrefersDark() || !sample.systemAppearanceWatcher.IsEnabled)
                throw new InvalidOperationException("Follow Windows did not read or watch the Windows app appearance.");
            foreach (string accent in new[] { "#FFFFFF", "#000000", "#A25D19", "#3564BD", null })
            {
                sample.SetAccent(accent);
                foreach (string mode in new[] { "Light", "Dark" })
                {
                    sample.UseAppearance(mode);
                    if (sample.effectiveDark != (mode == "Dark") || AppearanceMath.Contrast(Accent.Color, OnAccent.Color) < 4.5 ||
                        AppearanceMath.Contrast(AccentText.Color, White.Color) < 4.5 || AppearanceMath.Contrast(Ink.Color, AccentLight.Color) < 4.5)
                        throw new InvalidOperationException("Appearance or accent contrast validation failed.");
                }
            }
            sample.canvas.Strokes.Add(new Stroke(new StylusPointCollection(new[] { new Point(100, 460), new Point(160, 460) }),
                new DrawingAttributes { Color = Colors.Black, IgnorePressure = true, Width = 6, Height = 6 }));
            foreach (string tone in PaperAppearance.Options)
            {
                sample.ApplyPaperTone(tone);
                sample.UseAppearance("Light");
                Color lightPaper = PaperAppearance.Background(sample.paperTone);
                sample.UseAppearance("Dark");
                if (PaperAppearance.Background(sample.paperTone) != lightPaper || sample.canvas.Strokes[0].DrawingAttributes.Color != Colors.Black)
                    throw new InvalidOperationException("Interface appearance changed the page or the original ink.");
            }
            sample.ApplyPaperTone("Dark");
            sample.Commit();
            sample.SetAccent("#3564BD");
            sample.UseAppearance("System");
            if (!sample.Save()) throw new IOException("Appearance preferences could not be saved.");
        }
        finally { sample.Close(); }

        var restarted = new Noteleaf(testBook);
        try
        {
            if (restarted.AppearanceMode != "System" || restarted.book.AppearanceAccent != "#3564BD" ||
                restarted.paperTone != "Dark" || restarted.canvas.Strokes[0].DrawingAttributes.Color != Colors.Black)
                throw new InvalidOperationException("Appearance preferences or original pen color changed after restart.");
            var preview = restarted.CaptureArea(new Rect(90, 452, 80, 16), 1, showGrid: false);
            var pixel = new byte[4];
            preview.CopyPixels(new Int32Rect(24, 8, 1, 1), pixel, 4, 0);
            if (AppearanceMath.Contrast(Color.FromRgb(pixel[2], pixel[1], pixel[0]), PaperAppearance.Background("Dark")) < 4.4)
                throw new InvalidOperationException("Original black ink was not readable on the dark-paper capture.");
            var erase = new[] { new Point(130, 455), new Point(130, 465) };
            var parts = restarted.canvas.Strokes[0].GetEraseResult(erase, new EllipseStylusShape(6, 6));
            if (parts.Count < 2 || parts[0].DrawingAttributes.Color != Colors.Black)
                throw new InvalidOperationException("A dark-paper stroke could not be erased into two editable parts.");
            var export = restarted.PrepareExport();
            if (export.Paper.Color != "Dark" || AppearanceMath.Contrast(export.Ink[0].Color, PaperAppearance.Background("Dark")) < 4.4)
                throw new InvalidOperationException("Dark-paper PDF did not preserve visible contrast.");
            var sheets = new SheetLayout(new PagePrintSettings { FitWidth = true }, export.Extent, restarted.canvas.Width);
            NotebookFiles.Write(Path.Combine(dir, "dark-paper.pdf"), null, output => PdfExport.Write(output, export, sheets, 0, 0, true));
        }
        finally
        {
            restarted.Close();
            RefreshAppearance(ResolveDark());
        }
        report.Add("Light, dark and Follow Windows preferences, accent contrast, all paper tones, dark-paper ink capture, partial erasing, PDF, and restart persistence passed.");
    }
}
