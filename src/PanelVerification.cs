using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;

// Presses buttons through the mouse input queue, because a raised Click event skips the press that closes a panel.
internal sealed partial class Noteleaf
{
    [DllImport("user32.dll")] private static extern IntPtr GetCapture();
    [DllImport("user32.dll")] private static extern bool GetKeyboardState(byte[] keys);
    [DllImport("user32.dll")] private static extern bool SetKeyboardState(byte[] keys);
    [DllImport("user32.dll")] private static extern bool ScreenToClient(IntPtr window, ref PressPoint at);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out PressPoint at);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(PressPoint at);
    [DllImport("user32.dll")] private static extern int GetWindowThreadProcessId(IntPtr window, out int process);
    [StructLayout(LayoutKind.Sequential)] private struct PressPoint { public int X, Y; }

    // Names the program whose window covers the target, or null when the target is in the open.
    private static string CoveredBy(FrameworkElement target)
    {
        var at = target.PointToScreen(new Point(target.ActualWidth / 2, target.ActualHeight / 2));
        int process;
        GetWindowThreadProcessId(WindowFromPoint(new PressPoint { X = (int)at.X, Y = (int)at.Y }), out process);
        if (process == System.Diagnostics.Process.GetCurrentProcess().Id) return null;
        try { return System.Diagnostics.Process.GetProcessById(process).ProcessName; } catch (ArgumentException) { return "a closed program"; }
    }

    // A few pixels apart, two presses in a row count as separate clicks. At the same spot they are a double-click.
    private double pressShift;

    private void SendPress(FrameworkElement target, bool right, int stage)
    {
        var screen = target.PointToScreen(new Point(target.ActualWidth / 2 + pressShift, target.ActualHeight / 2));
        // An open panel holds the mouse, so Windows sends it the next press first.
        var window = GetCapture();
        var source = window == IntPtr.Zero ? null : HwndSource.FromHwnd(window);
        if (source == null) source = (HwndSource)PresentationSource.FromVisual(this);
        var at = new PressPoint { X = (int)screen.X, Y = (int)screen.Y };
        ScreenToClient(source.Handle, ref at);
        // Only this thread's view of the button changes.
        var keys = new byte[256];
        GetKeyboardState(keys);
        if (stage > 0) keys[right ? 2 : 1] = (byte)(stage == 1 ? 0x80 : 0);
        SetKeyboardState(keys);
        // Activate and move, then press or release
        int actions = stage == 0 ? 0x12 : right ? (stage == 1 ? 0x100 : 0x200) : (stage == 1 ? 0x40 : 0x80);
        var flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        var core = typeof(InputManager).Assembly;
        var kind = core.GetType("System.Windows.Input.RawMouseActions");
        var report = Activator.CreateInstance(core.GetType("System.Windows.Input.RawMouseInputReport"), flags, null, new object[]
            { InputMode.Foreground, Environment.TickCount, source, Enum.ToObject(kind, actions), at.X, at.Y, 0, IntPtr.Zero }, null);
        var input = (InputEventArgs)Activator.CreateInstance(core.GetType("System.Windows.Input.InputReportEventArgs"), flags, null,
            new object[] { Mouse.PrimaryDevice, report }, null);
        input.RoutedEvent = (RoutedEvent)typeof(InputManager).GetField("PreviewInputReportEvent", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        InputManager.Current.ProcessInput(input);
    }
    private void PressReally(FrameworkElement target, bool right = false, bool sameSpot = false)
    {
        if (!sameSpot) pressShift = pressShift > 0 ? -5 : 5;
        PressPoint before;
        bool known = GetCursorPos(out before);
        try
        {
            // WPF asks Windows for the pointer while it handles a press, so the pointer has to be there first.
            var spot = target.PointToScreen(new Point(target.ActualWidth / 2 + pressShift, target.ActualHeight / 2));
            SetCursorPos((int)spot.X, (int)spot.Y);
            RunFor(15);
            SendPress(target, right, 0);
            SendPress(target, right, 1);
            // Windows reports a move to the window underneath when a panel goes away.
            SendPress(target, right, 0);
            SendPress(target, right, 2);
        }
        finally { if (known) SetCursorPos(before.X, before.Y); }
        RunFor(260);
    }

    private void VerifyPanelToggles(string reportPath, List<string> report)
    {
        string folder = Path.Combine(Path.GetDirectoryName(reportPath), "panel-toggles");
        Directory.CreateDirectory(folder);
        var sample = new Noteleaf(Path.Combine(folder, "notebook.xml")) { ShowActivated = false, Topmost = true };
        sample.Show();
        try
        {
            RunFor(200);
            var failures = new List<string>();
            // Other windows on the desktop can swallow a test press or close a panel. With nothing remembered, the app cannot
            // have refused to open it, so one more try is fair.
            int retries = 0;
            var covers = new HashSet<string>();
            Func<string, FrameworkElement, bool, bool> opens = (name, target, right) =>
            {
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    string cover = CoveredBy(target);
                    for (int wait = 0; cover != null && wait < 20; wait++)
                    {
                        covers.Add(cover);
                        sample.Topmost = false;
                        sample.Topmost = true;
                        RunFor(100);
                        cover = CoveredBy(target);
                    }
                    if (sample.closedByPress != null) { failures.Add(name + " still remembered an earlier press"); return false; }
                    sample.PressReally(target, right);
                    if (sample.popover != null && sample.popover.IsOpen) return true;
                    retries++;
                }
                return false;
            };
            Action<string, FrameworkElement, bool, bool> check = (name, target, openRight, closeRight) =>
            {
                sample.ClosePopover();
                RunFor(120);
                if (!opens(name, target, openRight)) { failures.Add(name + " did not open"); return; }
                sample.PressReally(target, closeRight);
                if (sample.popover != null && sample.popover.IsOpen) { failures.Add(name + " opened again instead of closing"); return; }
                if (!opens(name, target, openRight)) failures.Add(name + " did not open the third time");
            };
            sample.ChoosePenForCheck();
            var pen = sample.penButtons[sample.ActivePreset];
            check("Pen", pen, false, false);
            check("Pen, opened with a right-click", pen, true, false);
            check("Pen library", sample.penLibraryButton, false, false);
            check("Shapes", sample.shapeButton, false, false);
            check("Insert image", sample.fixedToolbarItems["image"], false, false);
            check("Paper", sample.paperButton, false, false);
            check("Zoom", sample.zoomButton, false, false);
            check("Toolbar menu", sample.toolbarGrip, true, true);
            sample.SetTool("Eraser");
            check("Eraser", sample.toolButtons["Eraser"], false, false);
            sample.SetTool("Lasso");
            check("Select tool", sample.toolButtons["Lasso"], false, false);
            sample.SetTool("Pen");
            var row = (FrameworkElement)sample.pageList.Children[0];
            check("Page menu", row, true, true);
            check("Section menu", (FrameworkElement)sample.sectionList.Children[0], true, true);
            foreach (var name in new[] { "Appearance", "More" })
            {
                var button = name == "Appearance" ? sample.appearanceButton : sample.documentActions.Children.OfType<Button>().Last();
                check(name, button, false, false);
            }
            // Two quick presses at the same spot, which Windows reports as a double-click
            sample.SetTool("Eraser");
            foreach (var quick in new[] { sample.toolButtons["Eraser"], sample.shapeButton, sample.paperButton })
            {
                sample.ClosePopover();
                RunFor(120);
                bool wasOpen = opens("A quick press", quick, false);
                sample.PressReally(quick, false, true);
                if (!wasOpen || sample.popover != null) failures.Add("Two quick presses did not open and close a panel");
            }
            // Pressing a different button switches straight to its panel
            sample.ClosePopover();
            RunFor(120);
            opens("Shapes", sample.shapeButton, false);
            var first = sample.popover;
            sample.PressReally(sample.penLibraryButton);
            if (first == null || sample.popover == null || sample.popover == first || !sample.popover.IsOpen || sample.popover.PlacementTarget != sample.penLibraryButton)
                failures.Add("Another button did not switch panels in one press");
            // Pressing a page while its menu is open still opens the page
            sample.ClosePopover();
            sample.AddNote();
            sample.EndRename();
            RunFor(120);
            var opened = sample.current;
            var other = sample.pageList.Children.OfType<Button>().First(item => item.Tag != opened);
            sample.PressReally(other, true);
            sample.PressReally(other);
            if (sample.current != other.Tag) failures.Add("A page did not open while its menu was showing");
            // The right button over the page opens the color ring, and a press outside closes it
            sample.ClosePopover();
            sample.SetTool("Pen");
            for (int attempt = 0; attempt < 2 && !sample.RingOpen; attempt++) sample.PressReally(sample.scroller, true);
            if (!sample.RingOpen) failures.Add("The right button did not open the color ring");
            sample.PressReally(sample.toolButtons["Eraser"]);
            if (sample.RingOpen || sample.tool != "Eraser") failures.Add("Pressing a tool did not close the color ring and choose the tool");
            Require(failures.Count == 0, string.Join(". ", failures) + ". Covered by: " + string.Join(", ", covers) + ". Active: " + sample.IsActive + ", mouse over: " + Mouse.DirectlyOver + ", captured: " + Mouse.Captured + ".");
            report.Add("Pressing a button a second time closed its panel or menu, a third press opened it, and another button switched panels in one press. Test presses repeated because of other windows: " + retries + ". Covered by: " + string.Join(", ", covers) + ".");
        }
        finally { sample.Close(); }
    }

    private void ChoosePenForCheck()
    {
        ChangePen(book.Tools.Pens.FindIndex(item => item.Favorite));
        UpdateLayout();
    }
}
