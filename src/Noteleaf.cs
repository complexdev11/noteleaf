using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Xml.Serialization;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;

[assembly: AssemblyTitle("Noteleaf")]
[assembly: AssemblyProduct("Noteleaf")]
[assembly: AssemblyVersion("5.13.0.0")]

public sealed class Notebook
{
    public bool DarkWorkspace { get; set; }
    public string AppearanceMode { get; set; }
    public string AppearanceAccent { get; set; }
    public int FormatVersion { get; set; }
    public long Revision { get; set; }
    public DateTime SavedUtc { get; set; }
    public int ActiveIndex { get; set; }
    public List<Note> Pages { get; set; }
    public int ActiveSection { get; set; }
    public List<Section> Sections { get; set; }
    public InkOptions Tools { get; set; }
    public CapturePreferences Capture { get; set; }
    public List<DeletedPage> DeletedPages { get; set; }
    public bool TabsInitialized { get; set; }
    public List<string> OpenPageIds { get; set; }
    public string ActivePageId { get; set; }
    public bool ShowMinimap { get; set; }
    public bool ToolbarFloating { get; set; }
    public double ToolbarX { get; set; }
    public double ToolbarY { get; set; }
    public List<string> ToolbarOrder { get; set; }
    public bool ToolbarAtBottom { get; set; }
    public bool SidebarHidden { get; set; }
    public bool LibraryAsList { get; set; }
    public string LibrarySort { get; set; }
    public string Motion { get; set; }
    public bool NewPagesKeepPaper { get; set; }
    public bool ChromeLink { get; set; }
    public string ChatService { get; set; }
    public bool SpotifyControls { get; set; }
    public Notebook()
    {
        Pages = new List<Note>();
        Sections = new List<Section>();
        Tools = new InkOptions();
        Capture = new CapturePreferences();
        DeletedPages = new List<DeletedPage>();
        OpenPageIds = new List<string>();
        ToolbarX = .5;
        ToolbarY = .04;
        ToolbarOrder = new List<string>();
    }
    public bool ShouldSerializePages() { return Pages.Count > 0; }

    internal Notebook CaptureForSave()
    {
        var copy = (Notebook)MemberwiseClone();
        copy.Pages = Pages.Select(page => page.CopyForSave()).ToList();
        copy.Sections = Sections.Select(section => section.CopyForSave()).ToList();
        copy.Tools = Tools.CopyForSave();
        copy.Capture = Capture.Copy();
        copy.DeletedPages = DeletedPages.Select(entry => new DeletedPage
            { SectionId = entry.SectionId, Position = entry.Position, Page = entry.Page.CopyForSave() }).ToList();
        copy.OpenPageIds = new List<string>(OpenPageIds);
        copy.ToolbarOrder = new List<string>(ToolbarOrder);
        return copy;
    }
}

public sealed class Section
{
    public string Id { get; set; }
    public string Title { get; set; }
    public string Color { get; set; }
    public string ClearChat { get; set; }
    public string CheckChat { get; set; }
    public int ActivePage { get; set; }
    public List<Note> Pages { get; set; }
    public Section() { Id = Guid.NewGuid().ToString("N"); Title = "General"; Pages = new List<Note>(); }
    internal Section CopyForSave()
    {
        var copy = (Section)MemberwiseClone();
        copy.Pages = Pages.Select(page => page.CopyForSave()).ToList();
        return copy;
    }
}

public sealed class DeletedPage
{
    public string SectionId { get; set; }
    public int Position { get; set; }
    public Note Page { get; set; }
}

public sealed class InkOptions
{
    public HandwritingSettings Handwriting { get; set; }
    public HandwritingSettings CustomHandwriting { get; set; }
    public List<SavedHandwritingPreset> HandwritingPresets { get; set; }
    public int ActivePen { get; set; }
    public List<PenPreset> Pens { get; set; }
    public PenPreset Marker { get; set; }
    public bool Scribble { get; set; }
    public bool PointEraser { get; set; }
    public int EraserSize { get; set; }
    public GestureSettings Gestures { get; set; }
    public SelectionStyle SelectionMode { get; set; }
    public ObjectFilter SelectionFilters { get; set; }
    // Set once, when the select tool switched from the lasso to a box as its normal mode.
    public bool BoxSelectionApplied { get; set; }
    public PenButtonAction PenButton { get; set; }
    // Replaced as a whole, because a save may be reading it.
    public List<string> RecentColors { get; set; }
    public int RecentPlace { get; set; }
    public bool RingKeepsColors { get; set; }
    // Off shows the pens pinned to the toolbar.
    public bool RingPensChosen { get; set; }
    public bool RingHidesEraser { get; set; }
    public bool RingHidesSelect { get; set; }
    public List<string> RingPenIds { get; set; }
    public int RingSize { get; set; }
    public bool ShouldSerializeRingPenIds() { return RingPensChosen && RingPenIds != null; }
    public bool ShouldSerializeRecentColors() { return RecentColors != null && RecentColors.Count > 0; }
    public bool ShouldSerializeRecentPlace() { return RecentPlace > 0; }
    public InkOptions()
    {
        Pens = new List<PenPreset>();
        Handwriting = HandwritingSettings.Preset("Natural");
        HandwritingPresets = new List<SavedHandwritingPreset>();
        EraserSize = 14;
        RingSize = 1;
        SelectionFilters = ObjectFilter.All;
    }
    public void FillPresets()
    {
        if (Pens.Count == 0)
        {
            foreach (var type in PenStyles.Types)
            {
                var preset = PenStyles.Create(type);
                preset.Favorite = type == PenKind.Ballpoint || type == PenKind.Fountain || type == PenKind.FineLiner ||
                    type == PenKind.Brush || type == PenKind.Highlighter;
                Pens.Add(preset);
            }
        }
        if (Marker != null)
        {
            PenStyles.Migrate(Marker, Handwriting, true);
            Pens.Add(Marker);
            Marker = null;
        }
        string[] names = { "Everyday pen", "Fine pen", "Broad pen" };
        for (int i = 0; i < Pens.Count; i++)
        {
            if (string.IsNullOrWhiteSpace(Pens[i].Name))
                Pens[i].Name = i < names.Length ? names[i] : "Pen " + (i + 1);
            PenStyles.Migrate(Pens[i], Handwriting, false);
        }
    }

    internal void InitializeGestures()
    {
        if (Gestures == null) Gestures = new GestureSettings { Eraser = PointEraser ? EraserMode.Partial : EraserMode.Whole };
        if (BoxSelectionApplied) return;
        BoxSelectionApplied = true;
        if (SelectionMode == SelectionStyle.Freehand) SelectionMode = SelectionStyle.Rectangle;
    }

    internal InkOptions CopyForSave()
    {
        var copy = (InkOptions)MemberwiseClone();
        copy.Handwriting = Handwriting.Copy();
        copy.CustomHandwriting = CustomHandwriting == null ? null : CustomHandwriting.Copy();
        copy.HandwritingPresets = HandwritingPresets.Select(preset => preset.Copy()).ToList();
        copy.Pens = Pens.Select(pen => pen.Copy()).ToList();
        copy.Marker = Marker == null ? null : Marker.Copy();
        copy.Gestures = Gestures.Copy();
        return copy;
    }
}

public sealed class PenPreset
{
    public string ToolbarId { get; set; }
    public string Name { get; set; }
    public string Color { get; set; }
    public double Width { get; set; }
    public bool Pressure { get; set; }
    public bool Smooth { get; set; }
    public bool Chisel { get; set; }
    public PenKind Kind { get; set; }
    public bool Favorite { get; set; }
    public double Opacity { get; set; }
    public double NibAspect { get; set; }
    public double NibAngle { get; set; }
    public HandwritingSettings Response { get; set; }
    public PenPreset()
    {
        ToolbarId = Guid.NewGuid().ToString("N");
        Color = "#27253C"; Width = 2; Pressure = true; Smooth = true; Favorite = true; Opacity = 1; NibAspect = 1;
    }

    internal PenPreset Copy()
    {
        var pen = (PenPreset)MemberwiseClone();
        pen.Response = Response == null ? null : Response.Copy();
        return pen;
    }
}

public sealed class Note
{
    public string Id { get; set; }
    public string Title { get; set; }
    public bool Favorite { get; set; }
    public DateTime OpenedUtc { get; set; }
    public List<string> Tags { get; set; }
    public NoteContent Content { get; set; }
    public bool ShouldSerializeTags() { return Tags != null && Tags.Count > 0; }
    public Note() { Id = Guid.NewGuid().ToString("N"); Title = "Untitled page"; Content = new NoteContent(); }
    internal Note CopyForSave() { return (Note)MemberwiseClone(); }
}

public sealed class NoteContent
{
    public PagePrintSettings Print { get; set; }
    public DocumentPaper PaperSettings { get; set; }
    internal InkSnapshot StoredInk { get; set; }
    public byte[] Ink
    {
        get { return StoredInk == null ? null : StoredInk.Serialize(); }
        set { StoredInk = value == null ? null : new InkSnapshot(value); }
    }
    public List<Picture> Pictures { get; set; }
    public List<PageText> TextObjects { get; set; }
    public double Height { get; set; }
    public double Width { get; set; }
    public string Paper { get; set; }
    public string PaperTone { get; set; }
    public bool Infinite { get; set; }
    public NoteContent() { Pictures = new List<Picture>(); TextObjects = new List<PageText>(); Height = 1120; Width = 856; Paper = "Ruled"; PaperTone = "Cream"; Print = new PagePrintSettings(); }
}

public sealed class Picture : ObjectPlacement
{
    public byte[] Bytes { get; set; }
    public string Tint { get; set; }
    internal Picture Copy() { return (Picture)MemberwiseClone(); }
}

internal sealed partial class Noteleaf : Window
{
    private const double PageWidth = 856;
    private static readonly XmlSerializer Serializer = new XmlSerializer(typeof(Notebook));

    private static readonly string EraserIcon = "M3,14 L13,4 Q14,3 15,4 L21,10 Q22,11 21,12 L13,20 L8,20 L3,15 Z M8,9 L17,18 M13,20 L22,20";
    private static readonly string LassoIcon = "M10,17 C5,17 2,14 2,10 C2,6 7,3 13,3 C19,3 22,6 22,10 C22,14 18,17 14,17 M9,14 C5,16 6,21 9,21 C13,21 12,16 9,14 Z";
    private static readonly string UndoIcon = "M9,5 L4,10 L9,15 M5,10 L15,10 Q21,10 21,16";
    private static readonly string RedoIcon = "M15,5 L20,10 L15,15 M19,10 L9,10 Q3,10 3,16";
    private static readonly string PlusIcon = "M12,5 L12,19 M5,12 L19,12";
    private static readonly string CameraIcon = "M3,7 L7,7 L9,4 L15,4 L17,7 L21,7 L21,19 L3,19 Z M16,13 A4,4 0 1 0 8,13 A4,4 0 1 0 16,13";
    private static readonly string ImageIcon = "M3,4 L21,4 L21,20 L3,20 Z M3,16 L9,10 L14,15 L17,12 L21,16 M17,8 L17.1,8";
    private static readonly string PageIcon = "M6,3 L14,3 L19,8 L19,21 L6,21 Z M14,3 L14,8 L19,8 M9,12 L16,12 M9,16 L16,16";
    private static readonly string ChevronIcon = "M7,10 L12,15 L17,10";
    private static readonly string FolderIcon = "M3,6 L10,6 L12,8 L21,8 L21,19 L3,19 Z";
    private static readonly string InfiniteIcon = "M12,12 C8,5 3,6 3,12 C3,18 8,19 12,12 C16,5 21,6 21,12 C21,18 16,19 12,12 Z";
    private static readonly string MoreIcon = "M4,12 L5,12 M11.5,12 L12.5,12 M19,12 L20,12";
    private static readonly string MinusIcon = "M5,12 L19,12";
    private static readonly string TrashIcon = "M4,6 L20,6 M9,6 L9,3 L15,3 L15,6 M6,6 L7,21 L17,21 L18,6 M10,10 L10,17 M14,10 L14,17";
    private static readonly string CloseIcon = "M6,6 L18,18 M18,6 L6,18";
    private const int NotebookFormat = 8;
    private static readonly string HandIcon = "M6,13 L6,8 Q6,6 8,6 L9,12 L9,4 Q10,2 12,4 L12,11 L12,3 Q14,2 15,4 L15,11 L15,6 Q17,4 18,6 L18,13 L19,9 Q21,8 21,11 L20,16 Q19,21 15,22 L11,22 Q8,21 6,18 L3,13 Q3,11 5,12 Z";
    private static readonly string RulerIcon = "M3,16 L16,3 L22,9 L9,22 Z M7,12 L9,14 M10,9 L12,11 M13,6 L15,8";
    private static readonly string ShapesIcon = "M3,3 L14,3 L14,13 L3,13 Z M22,16 A6,6 0 1 0 10,16 A6,6 0 1 0 22,16";
    private static readonly string FocusIcon = "M9,4 L4,4 L4,9 M15,4 L20,4 L20,9 M20,15 L20,20 L15,20 M9,20 L4,20 L4,15";

    private sealed class OpenTab
    {
        public readonly Note Page;
        public readonly List<NoteContent> Undo = new List<NoteContent>();
        public readonly List<NoteContent> Redo = new List<NoteContent>();
        public double Zoom = 1;
        public double Horizontal;
        public double Vertical;
        public Border Card;
        public TextBlock Label;
        public Button Select;
        public Button Close;

        public OpenTab(Note page) { Page = page; }
    }

    private readonly string dataFile;
    private readonly Notebook book;
    private readonly List<OpenTab> tabs = new List<OpenTab>();
    private OpenTab activeTab;
    private List<NoteContent> undo { get { return activeTab.Undo; } }
    private List<NoteContent> redo { get { return activeTab.Redo; } }
    private readonly Dictionary<Note, TextBlock> pageLabels = new Dictionary<Note, TextBlock>();
    private readonly Dictionary<string, Button> toolButtons = new Dictionary<string, Button>();
    private readonly Dictionary<PenPreset, Button> penButtons = new Dictionary<PenPreset, Button>();
    private readonly DispatcherTimer saveTimer;
    private readonly StudyInkCanvas canvas = new StudyInkCanvas();
    private readonly ScaleTransform pageScale = new ScaleTransform(1, 1);
    private readonly ScrollViewer scroller = new ScrollViewer();
    private readonly StackPanel pageList = new StackPanel();
    private readonly StackPanel sectionList = new StackPanel();
    private readonly StackPanel tabList = new StackPanel { Orientation = Orientation.Horizontal };
    private StackPanel documentActions;
    private FrameworkElement toolbar;
    private readonly Canvas toolbarOverlay = new Canvas();
    private ToggleButton toolbarGrip;
    private Point? toolbarPress;
    private Vector toolbarGrab;
    private bool toolbarMoved;
    private readonly TextBox titleBox = CreateTextInput();
    private readonly TextBlock status = Label("", 12, Muted);
    private readonly TextBlock saveStatus = Label("Saved locally", 11, Muted);
    private readonly TextBlock documentPosition = Label("", 11, Muted);
    private readonly TextBlock pageCount = Label("", 11, Muted);
    private readonly TextBlock zoomLabel = Label("100%", 12, Ink, FontWeights.SemiBold);
    private readonly TextBlock paperLabel = Label("", 12, Muted);
    private string paperTone { get { return paperOptions.Color; } }
    private readonly TextBlock hint = Label("", 12, Muted);
    private Note current;
    private Section activeSection;
    private Button undoButton;
    private Button redoButton;
    private Button shapeButton;
    private Button focusButton;
    private Button infiniteButton;
    private Button appearanceButton;
    private Button paperButton;
    private Popup popover;
    private NoteContent baseline;
    private string tool = "Pen";
    private bool loading;
    private bool pendingGesture;
    private string shapeKind = "Rectangle";
    private bool focusView;
    private bool holdLibrary;
    private bool spacePan;
    private bool adjustingZoom;
    private Point? toolStart;
    private Stroke shapePreview;

    private PenPreset ActivePreset { get { return book.Tools.Pens[book.Tools.ActivePen]; } }
    private bool IsPanning { get { return spacePan || !imageMoveMode && tool == "Hand"; } }

    [STAThread]
    public static void Main(string[] args)
    {
        // Chrome starts this program with the extension's address to open the link.
        if (args.Length > 0 && args[0] == "chrome-extension://" + ChatSetup.ExtensionId + "/") { ChatHelper.Run(ChatServer.DefaultName); return; }
        if (args.Length == 2 && args[0] == "--chrome-link-test") { ChatHelper.Run(args[1]); return; }
        if (args.Length == 3 && (args[0] == "--verify-storage-write" || args[0] == "--verify-storage-reopen"))
        {
            RunStorageFixtureProcess(args);
            return;
        }
        if (args.Length == 3 && args[0] == "--verify")
        {
            verifyPart = args[2];
            args = new[] { args[0], args[1] };
        }
        bool preview = args.Length == 2 && (args[0] == "--preview" || args[0] == "--verify" || args[0] == "--workspace-review" ||
            args[0] == "--pen-review" || args[0] == "--object-review" || args[0] == "--capture-review");
        if (preview) { motionSuppressed = true; Run(args, true); return; }
        using (var instance = new Mutex(false, @"Local\Noteleaf.Notebook"))
        {
            bool acquired;
            try { acquired = instance.WaitOne(0); }
            catch (AbandonedMutexException) { acquired = true; }
            if (!acquired)
            {
                MessageBox.Show("Noteleaf is already open. Switch to it from the taskbar.", "Noteleaf");
                return;
            }
            try { Run(args, false); }
            finally { instance.ReleaseMutex(); }
        }
    }

    private static void Run(string[] args, bool preview)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        bool workspaceReview = preview && args[0] == "--workspace-review";
        bool penReview = preview && args[0] == "--pen-review";
        bool objectReview = preview && args[0] == "--object-review";
        bool captureReview = preview && args[0] == "--capture-review";
        string directory = workspaceReview || penReview || objectReview || captureReview ? Path.GetFullPath(args[1]) : preview ? Path.GetDirectoryName(Path.GetFullPath(args[1])) :
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Noteleaf");
        string file = Path.Combine(directory, preview ? "verification-notebook.xml" : "notebook-v2.xml");
        Noteleaf window;
        try { window = new Noteleaf(file); }
        catch (NotSupportedException error)
        {
            MessageBox.Show(error.Message, "Noteleaf", MessageBoxButton.OK, MessageBoxImage.Warning);
            app.Shutdown();
            return;
        }
        if (workspaceReview) window.PrepareWorkspaceReview(directory);
        else if (penReview) window.PreparePenReview(directory);
        else if (objectReview) window.PrepareObjectReview(directory);
        else if (captureReview) window.PrepareClipboardReview();
        else if (preview)
        {
            window.ShowActivated = false;
            window.Left = SystemParameters.WorkArea.Left;
            window.Top = SystemParameters.WorkArea.Top;
            window.ContentRendered += delegate
            {
                if (args[0] == "--verify")
                    window.Verify(args[1]);
                else
                    SavePng(Render((FrameworkElement)window.Content, 1), args[1]);
                window.Close();
            };
        }
        if (!preview) { window.OpenChatLink(); window.ApplySpotify(); }
        app.Run(window);
    }

    private Noteleaf(string file)
    {
        dataFile = file;
        book = ReadNotebook();
        motionChoice = book.Motion;
        // Decided once, before the first save, so a new notebook keeps following Windows.
        book.AppearanceMode = AppearanceMode;
        RefreshAppearance(ResolveDark());
        Width = 1332;
        Height = 876;
        MinWidth = 1020;
        MinHeight = 660;
        Title = "Noteleaf";
        Icon = DrawingIcon();
        FontFamily = WorkspaceFont;
        Foreground = Ink;
        Background = Workspace;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        UseLayoutRounding = true;
        SnapsToDevicePixels = true;
        ConfigureWorkspaceChrome();
        saveTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(220) };
        saveTimer.Tick += AutosaveTick;
        SetupTitleBox();
        Content = BuildLayout();
        SetupCanvas();
        InitializeTabs();
        UpdateTools();
        StartAppearanceWatcher();
        if (book.FormatVersion < NotebookFormat || storageRecovery) ScheduleSave();
        Loaded += delegate { MarkActiveTab(); UpdateCanvasViewport(); RefreshPrintGuides(); };
        PreviewKeyDown += HandleShortcut;
        PreviewKeyUp += delegate(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Space || !spacePan) return;
            SetSpacePan(false);
            e.Handled = true;
        };
        Deactivated += delegate { SetSpacePan(false); };
        Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e)
        {
            FinishGesture();
            if (!Save())
                e.Cancel = !ShowNotice("Notebook could not save", "Closing now could discard the latest changes.", "Close anyway", "Keep writing");
        };
        Closed += delegate { saveTimer.Stop(); if (spotify != null) spotify.Dispose(); if (spotifyAccount != null) spotifyAccount.Dispose(); };
        StateChanged += delegate { WatchSpotify(); };
        if (storageRecovery)
            SetStatus("Recovered the last readable notebook. The original file was kept.");
    }

    private FrameworkElement BuildToolbar()
    {
        var shell = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        toolbarItems = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent };
        toolbarGrip = new ToggleButton
        {
            Width = 24, Height = 36, Padding = new Thickness(0), BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Template = ButtonTemplate(typeof(ToggleButton))
        };
        System.Windows.Automation.AutomationProperties.SetName(toolbarGrip, "Floating drawing toolbar");
        var gripDots = new UniformGrid { Columns = 2, Rows = 3, Width = 10, Height = 15 };
        for (int dot = 0; dot < 6; dot++)
        {
            var marker = new Border { Width = 2.5, Height = 2.5, CornerRadius = new CornerRadius(2),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            marker.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("Foreground") { Source = toolbarGrip });
            gripDots.Children.Add(marker);
        }
        toolbarGrip.Content = gripDots;
        toolbarGrip.Checked += delegate { ApplyToolbarToggle(true); };
        toolbarGrip.Unchecked += delegate { ApplyToolbarToggle(false); };
        SetupToolbarDrag();
        shell.Children.Add(toolbarGrip);
        undoButton = DockButton(UndoIcon, "Undo (Ctrl+Z)", delegate { Travel(undo, redo); });
        redoButton = DockButton(RedoIcon, "Redo (Ctrl+Y)", delegate { Travel(redo, undo); });
        AddToolbarItem("undo", undoButton);
        AddToolbarItem("redo", redoButton);
        AddToolbarItem("separator-edit", Divider());

        AddTool("Lasso", LassoIcon, "Select objects (L) · right-click for modes and filters");
        AttachDetails(toolButtons["Lasso"], ShowSelectionTools);
        AddTool("Eraser", EraserIcon, "Eraser (E) · double-click for settings");
        AttachDetails(toolButtons["Eraser"], ShowEraserDetails);
        AddTool("Hand", HandIcon, "Hand tool (G) · hold Space to pan temporarily");
        AddToolbarItem("separator-selection", Divider());
        penLibraryButton = DockButton(PlusIcon, "Pen library and new preset", null);
        penLibraryButton.Click += delegate { ShowPenLibrary(); };
        AddToolbarItem("pen-library", penLibraryButton);
        AddToolbarItem("separator-pens", Divider());

        AddTool("Ruler", RulerIcon, "Straightedge, snaps to 15° angles");
        shapeButton = DockButton(ShapesIcon, "Draw a shape", null);
        shapeButton.Click += delegate { ShowShapes(); };
        AddToolbarItem("shapes", shapeButton);
        var image = DockButton(ImageIcon, "Insert image", null);
        image.Click += delegate
        {
            var panel = PopoverPanel(null, 186);
            panel.Children.Add(PopoverAction("Open image…", FolderIcon, OpenImage));
            panel.Children.Add(PopoverAction("Paste image", ImageIcon, PasteImage));
            ShowPopover(image, panel);
        };
        AddToolbarItem("image", image);
        AddToolbarItem("separator-capture", Divider());
        visibleCaptureButton = DockButton(VisibleCaptureIcon, "Copy visible canvas", delegate { CopyCanvas(false); });
        pageCaptureButton = DockButton(PageCaptureIcon, "Copy entire page", delegate { CopyCanvas(true); });
        AddToolbarItem("capture-visible", visibleCaptureButton);
        AddToolbarItem("capture-page", pageCaptureButton);
        AddToolbarItem("chat-check", DockButton(ChatIcon, "Check solution with ChatGPT or Claude", delegate { ShowAsk(false); }));
        UpdateCaptureTooltips();
        focusButton = DockButton(FocusIcon, "Toggle focus view (F11)", ToggleFocusView);
        AddToolbarItem("focus", focusButton);
        shell.Children.Add(BuildToolbarReorderSurface());
        RebuildPenTray();
        return new Border
        {
            Background = White, BorderBrush = Line, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(Ui.RadiusPanel), Padding = new Thickness(5, 0, 7, 0),
            Margin = new Thickness(10, 5, 10, 5), HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center, Child = shell, Effect = Elevation(1)
        };
    }

    private void ApplyToolbarToggle(bool floating)
    {
        if (book.ToolbarFloating == floating) return;
        bool restoreFocus = toolbarGrip.IsKeyboardFocused;
        SetToolbarFloating(floating);
        if (restoreFocus) toolbarGrip.Focus();
    }

    private void SetToolbarFloating(bool floating)
    {
        book.ToolbarFloating = floating;
        UpdateToolbarHost();
        ScheduleSave();
        SetStatus(floating ? "Drag the dotted handle to move the drawing toolbar." : "Drawing toolbar pinned " + (book.ToolbarAtBottom ? "below" : "above") + " the page.");
    }

    private void UpdateToolbarHost()
    {
        bool floating = book.ToolbarFloating, bottom = book.ToolbarAtBottom;
        Panel host = floating ? (Panel)toolbarOverlay : workspace;
        if (toolbar.Parent != host)
        {
            var oldHost = toolbar.Parent as Panel;
            if (oldHost != null) oldHost.Children.Remove(toolbar);
            host.Children.Add(toolbar);
        }
        Grid.SetRow(toolbar, bottom ? 3 : 1);
        toolbar.Margin = floating ? new Thickness(0) : new Thickness(10, 5, 10, 5);
        double height = current != null && !floating ? Ui.ToolbarRow : 0;
        toolbarRow.Height = new GridLength(bottom ? 0 : height);
        toolbarBottomRow.Height = new GridLength(bottom ? height : 0);
        toolbarGrip.IsChecked = floating;
        toolbarGrip.Background = Brushes.Transparent;
        toolbarGrip.Foreground = floating ? AccentText : Muted;
        toolbarGrip.ToolTip = (floating ? "Drag to move, or to the top or bottom edge to dock. Click to pin." : "Drag to move the toolbar. Click to float it.") +
            "\nDrag a tool to reorder it. Right-click for more.";
        toolbarGrip.Cursor = Cursors.SizeAll;
        RepositionToolbar();
    }

    private void DockToolbar(bool bottom)
    {
        var before = toolbar.IsVisible ? toolbar.TranslatePoint(new Point(), this) : (Point?)null;
        book.ToolbarAtBottom = bottom;
        book.ToolbarFloating = false;
        UpdateToolbarHost();
        ScheduleSave();
        SetStatus("Drawing toolbar pinned " + (bottom ? "below" : "above") + " the page.");
        if (!before.HasValue || !MotionEnabled) return;
        RestTransform(toolbar);
        UpdateLayout();
        Travel(toolbar, before.Value - toolbar.TranslatePoint(new Point(), this), Ui.Layout);
    }

    private void RepositionToolbar()
    {
        if (toolbar == null || !book.ToolbarFloating) return;
        double horizontalRoom = Math.Max(0, toolbarOverlay.ActualWidth - toolbar.ActualWidth - 16);
        double verticalRoom = Math.Max(0, toolbarOverlay.ActualHeight - toolbar.ActualHeight - 16);
        Canvas.SetLeft(toolbar, 8 + horizontalRoom * book.ToolbarX);
        Canvas.SetTop(toolbar, 8 + verticalRoom * book.ToolbarY);
    }

    private void MoveFloatingToolbar(Point position)
    {
        double horizontalRoom = Math.Max(0, toolbarOverlay.ActualWidth - toolbar.ActualWidth - 16);
        double verticalRoom = Math.Max(0, toolbarOverlay.ActualHeight - toolbar.ActualHeight - 16);
        if (horizontalRoom > 0) book.ToolbarX = Math.Max(0, Math.Min(1, (position.X - 8) / horizontalRoom));
        if (verticalRoom > 0) book.ToolbarY = Math.Max(0, Math.Min(1, (position.Y - 8) / verticalRoom));
        RepositionToolbar();
    }

    // Null while the toolbar is not over an edge, otherwise whether that edge is the bottom one.
    private bool? DockEdge(Point position)
    {
        if (position.Y < 26) return false;
        if (position.Y > toolbarOverlay.ActualHeight - 26) return true;
        return null;
    }

    private void ShowDockHint(bool? edge)
    {
        double target = edge.HasValue ? 1 : 0;
        if (edge.HasValue) dockHint.VerticalAlignment = edge.Value ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        if ((double)dockHint.GetAnimationBaseValue(OpacityProperty) != target) Animate(dockHint, OpacityProperty, dockHint.Opacity, target, Ui.Micro);
    }

    private void SetupToolbarDrag()
    {
        bool lifting = false;
        toolbarGrip.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
        {
            if (!toolbarGrip.CaptureMouse()) return;
            toolbarPress = e.GetPosition(this);
            toolbarGrab = e.GetPosition(toolbar) - new Point();
            toolbarMoved = false;
            e.Handled = true;
        };
        toolbarGrip.PreviewMouseMove += delegate(object sender, MouseEventArgs e)
        {
            if (!toolbarPress.HasValue) return;
            Vector travel = e.GetPosition(this) - toolbarPress.Value;
            if (!toolbarMoved && Math.Abs(travel.X) < 5 && Math.Abs(travel.Y) < 5) return;
            toolbarMoved = true;
            if (!book.ToolbarFloating)
            {
                // Moving the grip to another parent drops its mouse capture for a moment.
                lifting = true;
                book.ToolbarFloating = true;
                UpdateToolbarHost();
                UpdateLayout();
                lifting = !toolbarGrip.CaptureMouse();
                if (lifting) { lifting = false; toolbarPress = null; return; }
            }
            var position = e.GetPosition(toolbarOverlay);
            MoveFloatingToolbar(position - toolbarGrab);
            ShowDockHint(DockEdge(position));
        };
        toolbarGrip.PreviewMouseLeftButtonUp += delegate(object sender, MouseButtonEventArgs e)
        {
            if (!toolbarPress.HasValue) return;
            bool clicked = !toolbarMoved && new Rect(toolbarGrip.RenderSize).Contains(e.GetPosition(toolbarGrip));
            bool? edge = toolbarMoved ? DockEdge(e.GetPosition(toolbarOverlay)) : null;
            e.Handled = true;
            toolbarGrip.ReleaseMouseCapture();
            if (clicked) toolbarGrip.IsChecked = !book.ToolbarFloating;
            else if (edge.HasValue) DockToolbar(edge.Value);
        };
        toolbarGrip.LostMouseCapture += delegate
        {
            if (lifting) return;
            toolbarPress = null;
            if (toolbarMoved) ScheduleSave();
            toolbarMoved = false;
            ShowDockHint(null);
        };
        toolbarGrip.PreviewMouseRightButtonUp += delegate(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            ShowToolbarOptions();
        };
        toolbarGrip.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Apps && !(e.Key == Key.F10 && Keyboard.Modifiers == ModifierKeys.Shift)) return;
            e.Handled = true;
            ShowToolbarOptions();
        };
    }

    private void ShowToolbarOptions()
    {
        var panel = PopoverPanel("Toolbar", 210);
        panel.Children.Add(PopoverChoice("Top", !book.ToolbarFloating && !book.ToolbarAtBottom, delegate { DockToolbar(false); }));
        panel.Children.Add(PopoverChoice("Bottom", !book.ToolbarFloating && book.ToolbarAtBottom, delegate { DockToolbar(true); }));
        panel.Children.Add(PopoverChoice("Floating", book.ToolbarFloating, delegate { if (!book.ToolbarFloating) SetToolbarFloating(true); }));
        panel.Children.Add(MenuLine());
        if (book.ToolbarFloating) panel.Children.Add(PopoverAction("Reset position", RestoreIcon, delegate
        {
            book.ToolbarX = .5;
            book.ToolbarY = .04;
            RepositionToolbar();
            ScheduleSave();
        }));
        panel.Children.Add(PopoverAction("Reset tool order", RestoreIcon, delegate
        {
            book.ToolbarOrder.Clear();
            SlideChildren(toolbarItems, LayoutToolbar);
            ScheduleSave();
        }));
        ShowPopover(toolbarGrip, panel);
    }

    private void ApplyPaperTone(string tone)
    {
        if (tone == paperTone) return;
        FinishGesture();
        paperOptions.Color = tone;
        ClearPaperSelection();
        RebuildPageArt();
        RefreshPaper();
        UpdateTools();
    }

    private void SetupCanvas()
    {
        canvas.Width = PageWidth;
        canvas.Background = Brushes.Transparent;
        canvas.SizeChanged += delegate { RefreshPaper(); };
        canvas.ClipToBounds = true;
        canvas.Focusable = true;
        canvas.UseCustomCursor = false;
        canvas.EraserShape = new EllipseStylusShape(15, 15);
        canvas.AllowDrop = true;
        canvas.Loaded += delegate { canvas.RefreshDevices(); };
        scroller.ScrollChanged += ExtendWhileScrolling;
        SetupPenButton();
        SetupNavigationInput();
        SetupQuickCanvasTools();
        canvas.StrokeCollected += CollectPageStroke;
        SetupGestureInput();
        SetupSelectionInput();
        canvas.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler(delegate { QueueFinish(); }), true);
        canvas.AddHandler(UIElement.PreviewStylusUpEvent, new StylusEventHandler(delegate { QueueFinish(); }), true);
        canvas.LostMouseCapture += delegate { QueueFinish(); };
        canvas.LostStylusCapture += delegate { QueueFinish(); };
        canvas.PreviewMouseLeftButtonDown += BeginPageTool;
        canvas.PreviewMouseMove += MovePageTool;
        canvas.PreviewMouseLeftButtonUp += EndPageTool;
        canvas.LostMouseCapture += delegate { CancelPageTool(); };
        canvas.DragOver += delegate(object sender, DragEventArgs e)
        {
            e.Effects = ImageDrop(e.Data) == null ? DragDropEffects.None : DragDropEffects.Copy;
            e.Handled = true;
        };
        canvas.Drop += delegate(object sender, DragEventArgs e)
        {
            string path = ImageDrop(e.Data);
            if (path != null)
            {
                try { InsertPicture(ReadImage(path), e.GetPosition(canvas)); }
                catch (Exception ex) { SetStatus("Could not open the image. " + ex.Message); }
            }
            e.Handled = true;
        };
    }

    private void BeginPageTool(object sender, MouseButtonEventArgs e)
    {
        if (IsPanning || (tool != "Ruler" && tool != "Shape") || !canvas.CaptureMouse()) return;
        toolStart = e.GetPosition(canvas);
        e.Handled = true;
    }

    private void MovePageTool(object sender, MouseEventArgs e)
    {
        if (!toolStart.HasValue) return;
        PreviewShape(e.GetPosition(canvas));
        e.Handled = true;
    }

    private void EndPageTool(object sender, MouseButtonEventArgs e)
    {
        if (!toolStart.HasValue) return;
        bool drawn = !IsPanning && PreviewShape(e.GetPosition(canvas));
        if (drawn)
        {
            ReplaceWithPageStroke(shapePreview, tool == "Ruler" ? "Line" : shapeKind);
            shapePreview = null;
        }
        CancelPageTool();
        if (canvas.IsMouseCaptured) canvas.ReleaseMouseCapture();
        if (drawn) Commit();
        e.Handled = true;
    }

    private void CancelPageTool()
    {
        toolStart = null;
        if (shapePreview == null) return;
        canvas.Strokes.Remove(shapePreview);
        shapePreview = null;
    }

    private FrameworkElement GetViewport()
    {
        return scroller.Template.FindName("PART_ScrollContentPresenter", scroller) as FrameworkElement;
    }

    private void SetSpacePan(bool pressed)
    {
        if (spacePan == pressed) return;
        if (pressed && NavigationBlocked) return;
        spacePan = pressed;
        if (!IsPanning) StopPan();
        var hand = toolButtons["Hand"];
        hand.Background = IsPanning ? AccentLight : Brushes.Transparent;
        hand.Foreground = IsPanning ? AccentText : Muted;
        ApplyToolMode();
    }

    private bool PreviewShape(Point end)
    {
        if (shapePreview != null) canvas.Strokes.Remove(shapePreview);
        shapePreview = null;
        var start = toolStart.Value;
        end = new Point(Math.Max(0, Math.Min(canvas.Width, end.X)), Math.Max(0, Math.Min(canvas.Height, end.Y)));
        if ((end - start).Length < 3) return false;
        if (tool == "Ruler") end = SnapStraightedge(start, end);
        else if (ShiftOnly) end = ConstrainShape(shapeKind, start, end, new Size(canvas.Width, canvas.Height));
        var points = ShapePoints(tool == "Ruler" ? "Line" : shapeKind, start, end);
        var attributes = canvas.DefaultDrawingAttributes.Clone();
        attributes.Color = PenStyles.ColorOf(ActivePreset);
        attributes.Height = attributes.Width;
        attributes.StylusTip = StylusTip.Ellipse;
        attributes.StylusTipTransform = Matrix.Identity;
        attributes.IgnorePressure = true;
        attributes.FitToCurve = false;
        shapePreview = PaperAppearance.Adapt(new Stroke(new StylusPointCollection(points), attributes), paperTone);
        canvas.Strokes.Add(shapePreview);
        return true;
    }

    private Point SnapStraightedge(Point start, Point end)
    {
        Vector delta = end - start;
        double step = Math.PI / 12;
        double angle = Math.Round(Math.Atan2(delta.Y, delta.X) / step) * step;
        var direction = new Vector(Math.Cos(angle), Math.Sin(angle));
        double length = delta.Length;
        if (direction.X > .001) length = Math.Min(length, (canvas.Width - start.X) / direction.X);
        if (direction.X < -.001) length = Math.Min(length, -start.X / direction.X);
        if (direction.Y > .001) length = Math.Min(length, (canvas.Height - start.Y) / direction.Y);
        if (direction.Y < -.001) length = Math.Min(length, -start.Y / direction.Y);
        return start + direction * length;
    }

    private static IEnumerable<Point> ShapePoints(string kind, Point start, Point end)
    {
        var academic = AcademicShape(kind, start, end);
        if (academic != null) return academic;
        var bounds = new Rect(start, end);
        switch (kind)
        {
            case "Arrow":
                Vector back = start - end;
                double size = Math.Min(21, back.Length * .35);
                back.Normalize();
                var side = new Vector(-back.Y, back.X);
                Point basePoint = end + back * size;
                return new[] { start, end, basePoint + side * (size * .48), end, basePoint - side * (size * .48) };
            case "Rectangle":
                return new[] { bounds.TopLeft, bounds.TopRight, bounds.BottomRight, bounds.BottomLeft, bounds.TopLeft };
            case "Triangle":
                var top = new Point(bounds.Left + bounds.Width / 2, bounds.Top);
                return new[] { top, bounds.BottomRight, bounds.BottomLeft, top };
            case "Ellipse":
                return Enumerable.Range(0, 65).Select(index =>
                {
                    double angle = index * Math.PI / 32;
                    return new Point(bounds.Left + bounds.Width * (1 + Math.Cos(angle)) / 2,
                        bounds.Top + bounds.Height * (1 + Math.Sin(angle)) / 2);
                });
            default:
                return new[] { start, end };
        }
    }

    private static string ImageDrop(IDataObject data)
    {
        var paths = data.GetData(DataFormats.FileDrop) as string[];
        if (paths == null || paths.Length == 0) return null;
        return paths.FirstOrDefault(p => new[] { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff" }
            .Contains(Path.GetExtension(p).ToLowerInvariant()));
    }

    private void QueueFinish()
    {
        if (!pendingGesture) return;
        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
        {
            bool returnToPen = pendingGesture && Gestures.ReturnToPen && tool == "Eraser";
            FinishGesture();
            if (returnToPen) SetTool("Pen");
        }));
    }

    private void FinishGesture()
    {
        if (!pendingGesture) return;
        pendingGesture = false;
        Commit();
    }

    private void AddTool(string name, string glyph, string help)
    {
        var item = DockButton(glyph, help, null);
        item.Click += delegate
        {
            if (!imageMoveMode && name == "Lasso" && tool == name) ShowSelectionTools(item);
            else if (!imageMoveMode && name == "Eraser" && tool == name) ShowEraserDetails(item);
            else SetTool(name);
        };
        toolButtons.Add(name, item);
        AddToolbarItem("tool-" + name, item);
    }

    private static Button DockButton(string glyph, string help, Action action)
    {
        var item = MakeButton(null, glyph, help, action);
        item.Width = 34;
        item.Height = 36;
        item.Padding = new Thickness(0);
        AttachPressMotion(item);
        return item;
    }

    private static void AttachDetails(Button button, Action<Button> open)
    {
        bool openOnRelease = false;
        button.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount != 2) return;
            e.Handled = true;
            openOnRelease = button.CaptureMouse();
        };
        button.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler(delegate(object sender, MouseButtonEventArgs e)
        {
            if (!openOnRelease) return;
            openOnRelease = false;
            button.ReleaseMouseCapture();
            e.Handled = true;
            button.Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate { open(button); }));
        }), true);
        button.LostMouseCapture += delegate { openOnRelease = false; };
        button.PreviewMouseRightButtonUp += delegate(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            open(button);
        };
        button.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.F4) return;
            e.Handled = true;
            open(button);
        };
    }

    private static StackPanel PopoverPanel(string title, double width)
    {
        var panel = new StackPanel { Width = width, Focusable = true, FocusVisualStyle = null };
        if (!string.IsNullOrWhiteSpace(title))
        {
            var label = Label(title, Ui.Body, Ink, FontWeights.SemiBold, new Thickness(8, 5, 8, 7));
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            panel.Children.Add(label);
        }
        return panel;
    }

    // One menu row: icon column, label, shortcut. Without an action the caller adds its own click and the popover stays open.
    private Button PopoverAction(string label, string icon, Action action, string shortcut = null)
    {
        var item = MakeButton(null, null, label, action == null ? (Action)null : delegate
        {
            ClosePopover();
            action();
        });
        item.ToolTip = null;
        item.Height = Ui.ControlHeight;
        item.FontWeight = FontWeights.Normal;
        item.Padding = new Thickness(8, 0, 8, 0);
        item.Template = ButtonTemplate(radius: Ui.RadiusSmall);
        item.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        item.Foreground = Ink;
        var row = new DockPanel();
        if (icon != null)
        {
            var glyph = IconGlyph(icon, Muted, 15);
            glyph.SetBinding(System.Windows.Shapes.Path.StrokeProperty, new System.Windows.Data.Binding("Foreground") { Source = item });
            glyph.Margin = new Thickness(0, 0, 9, 0);
            glyph.Opacity = .82;
            DockPanel.SetDock(glyph, Dock.Left);
            row.Children.Add(glyph);
        }
        if (shortcut != null)
        {
            var keys = Label(shortcut, Ui.Caption, Muted, FontWeights.Normal, new Thickness(14, 0, 0, 0));
            DockPanel.SetDock(keys, Dock.Right);
            row.Children.Add(keys);
        }
        var name = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        row.Children.Add(name);
        item.Content = row;
        var picture = icon == null ? null : (FrameworkElement)row.Children[0];
        name.RenderTransformOrigin = new Point(0, .5);
        if (picture != null) picture.RenderTransformOrigin = new Point(.5, .5);
        Swell.Add(item, delegate(Swell.Part part)
        {
            if (picture != null) Swell.Zoom(picture, 1 + .16 * part.Size);
            Swell.Zoom(name, 1 + .04 * part.Size, picture == null ? 0 : 2 * part.Size);
        });
        return item;
    }

    private const string CheckIcon = "M5,12.5 L10,17.5 L19,6.5";

    private Button PopoverChoice(string label, bool selected, Action action)
    {
        var item = PopoverAction(label, CheckIcon, action);
        if (!selected) ((DockPanel)item.Content).Children[0].Opacity = 0;
        System.Windows.Automation.AutomationProperties.SetItemStatus(item, selected ? "Selected" : "");
        return item;
    }

    // Popup.Closed waits for the fade, so it comes after the click. This tells at once.
    private sealed class PanelPopup : Popup
    {
        internal Action Closing;

        protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnPropertyChanged(e);
            if (e.Property != IsOpenProperty || (bool)e.NewValue) return;
            // Windows keeps the closing panel for the length of its fade. It draws back towards its button meanwhile.
            var scale = Child == null || PopupAnimation == PopupAnimation.None ? null : Child.RenderTransform as ScaleTransform;
            if (scale != null && !scale.IsFrozen)
            {
                Animate(scale, ScaleTransform.ScaleXProperty, scale.ScaleX, .94, Ui.Quick);
                Animate(scale, ScaleTransform.ScaleYProperty, scale.ScaleY, .94, Ui.Quick);
            }
            if (Closing != null) Closing();
        }
    }

    // The button whose panel was closed by the press that is still down
    private ButtonBase closedByPress;

    // Pressing outside a panel closes it before the button hears the click. Without this, the same click would open it again.
    // It watches presses in the whole app, because a release can go to the window of the closing panel. It only runs while
    // a panel is open, and until the press that closed it ends.
    private void WatchPresses(PanelPopup popup, ButtonBase anchor)
    {
        bool down = false, closed = false;
        PreProcessInputEventHandler watch = null;
        Action stop = delegate
        {
            InputManager.Current.PreProcessInput -= watch;
            if (closedByPress == anchor) closedByPress = null;
        };
        watch = delegate(object sender, PreProcessInputEventArgs e)
        {
            var press = e.StagingItem.Input as MouseButtonEventArgs;
            if (press == null) return;
            if (press.RoutedEvent == Mouse.PreviewMouseDownEvent)
            {
                // A press let go outside the app sends no release, so the next press ends the wait too.
                if (closed) stop();
                else down = true;
            }
            else if (press.RoutedEvent == Mouse.PreviewMouseUpEvent)
            {
                down = false;
                // The click is handled first, then the press is forgotten.
                if (closed) Dispatcher.BeginInvoke(DispatcherPriority.Background, stop);
            }
        };
        InputManager.Current.PreProcessInput += watch;
        popup.Closing = delegate
        {
            closed = true;
            if (down) closedByPress = anchor;
            else stop();
        };
    }
    // Opens a panel beside its button, or leaves it closed when this same press just closed it. Check popover afterwards.
    private void ShowPopover(ButtonBase anchor, StackPanel content, PlacementMode placement = PlacementMode.Bottom)
    {
        ClosePopover();
        if (closedByPress == anchor) { closedByPress = null; return; }
        content.SetValue(System.Windows.Documents.TextElement.FontFamilyProperty, FontFamily);
        var popup = new PanelPopup
        {
            PlacementTarget = anchor, Placement = placement, VerticalOffset = placement == PlacementMode.Top ? -6 : placement == PlacementMode.Bottom ? 6 : 0,
            HorizontalOffset = placement == PlacementMode.Top || placement == PlacementMode.Bottom ? -7 : 0,
            AllowsTransparency = true, StaysOpen = false, PopupAnimation = PopupAnimation.None
        };
        // The margin leaves room for the shadow. Windows places the card itself, so the offsets above are the real gap to its button.
        var card = new Border
        {
            Background = White, BorderBrush = Line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(Ui.RadiusPanel),
            Padding = new Thickness(6), Margin = new Thickness(14, 12, 14, 18), Effect = Elevation(2), Child = content
        };
        popup.Child = card;
        card.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                ClosePopover();
                anchor.Focus();
            }
            else if (e.Key == Key.Down || e.Key == Key.Up) e.Handled = StepThroughMenu(content, e.Key == Key.Down);
        };
        popup.Closed += delegate { if (popover == popup) popover = null; lastPopoverClosed = Environment.TickCount; };
        WatchPresses(popup, anchor);
        popover = popup;
        RevealPopover(card, anchor, placement);
        popup.IsOpen = true;
        if (MotionEnabled) popup.PopupAnimation = PopupAnimation.Fade;
        content.Focus();
    }

    // Arrow keys walk through buttons only. Sliders, lists and text fields keep their own arrows.
    private static bool StepThroughMenu(StackPanel content, bool down)
    {
        var focused = Keyboard.FocusedElement as FrameworkElement;
        if (focused != content && !(focused is Button)) return false;
        if (focused == content) return content.MoveFocus(new TraversalRequest(down ? FocusNavigationDirection.First : FocusNavigationDirection.Last));
        return focused.MoveFocus(new TraversalRequest(down ? FocusNavigationDirection.Down : FocusNavigationDirection.Up)) || true;
    }

    private void ClosePopover()
    {
        var closing = popover;
        popover = null;
        if (closing != null) closing.IsOpen = false;
    }

    private void SetTool(string name)
    {
        if (imageMoveMode && name != "Lasso") ClearPaperSelection();
        imageMoveMode = false;
        CancelQuickCanvasDrag();
        if (name != "Hand") StopPan();
        FinishGesture();
        CancelPageTool();
        ResetHold();
        ClearEraserPointer();
        CancelSelectionGesture();
        if (name != "Lasso" && tool == "Lasso") ClearPaperSelection();
        if (canvas.IsMouseCaptured) canvas.ReleaseMouseCapture();
        tool = name;
        UpdateTools();
        canvas.Focus();
    }

    private void ChangeInk(Action change)
    {
        change();
        UpdateTools();
        ScheduleSave();
    }

    private void ChangeEraser(bool point)
    {
        ChangeEraserMode(point ? EraserMode.Partial : EraserMode.Whole);
    }

    private void UpdateTools()
    {
        UpdateChatBar();
        var preset = ActivePreset;
        Button chosen = null;
        foreach (var entry in toolButtons)
        {
            bool active = imageMoveMode ? entry.Key == "Lasso" && !spacePan : entry.Key == tool;
            active |= entry.Key == "Hand" && spacePan;
            if (active && (entry.Key == "Hand" || !spacePan)) chosen = entry.Value;
            entry.Value.Foreground = active ? AccentText : Muted;
        }
        bool drawing = !imageMoveMode && !spacePan;
        bool penChosen = drawing && tool == "Pen" && penButtons.TryGetValue(preset, out chosen);
        if (drawing && tool == "Shape") chosen = shapeButton;
        foreach (var button in toolButtons.Values.Concat(penButtons.Values).Concat(new[] { shapeButton })) if (button != null) Swell.Choose(button, button == chosen);
        if (toolGlider != null) toolGlider.Mark(chosen, penChosen ? InkTint((Color)ColorConverter.ConvertFromString(preset.Color)) : null);
        canvas.DefaultDrawingAttributes = PenStyles.Attributes(preset, paperTone);
        canvas.EraserShape = new EllipseStylusShape(EffectiveEraserSize, EffectiveEraserSize);
        ApplyToolMode();
        ShowActiveToolMotion();
    }

    private void ApplyToolMode()
    {
        var eraseMode = IsPointEraser ? InkCanvasEditingMode.EraseByPoint : InkCanvasEditingMode.EraseByStroke;
        bool geometric = tool == "Ruler" || tool == "Shape";
        bool erasing = tool == "Eraser";
        bool directManipulation = geometric || IsPanning || tool == "Lasso" || imageMoveMode;
        canvas.EditingModeInverted = directManipulation ? InkCanvasEditingMode.None : eraseMode;
        canvas.EditingMode = directManipulation ? InkCanvasEditingMode.None : erasing ? eraseMode : InkCanvasEditingMode.Ink;
        var response = ActivePreset.Response.Copy();
        response.PenOnly = book.Tools.Handwriting.PenOnly;
        canvas.Configure(response, ActivePreset.Smooth);
        canvas.UseCustomCursor = directManipulation;
        canvas.Cursor = IsPanning ? Cursors.Hand : imageMoveMode ? Cursors.Arrow : directManipulation ? Cursors.Cross : null;
        scroller.Cursor = IsPanning ? Cursors.Hand : null;
        hint.Text = IsPanning ? "Drag to pan" : imageMoveMode ? "Select and move · Esc to return" : tool == "Lasso" ? SelectionModeLabel : erasing ? EraserModeLabel(Gestures.Eraser) :
            tool == "Ruler" ? "Straightedge · 15° steps" :
            tool == "Shape" ? shapeKind : book.Tools.Pens[book.Tools.ActivePen].Name;
    }

    private string EnterName(string title, string prompt, string initial, Window owner = null)
    {
        var input = CreateTextInput();
        input.Text = initial;
        input.MaxLength = 70;
        input.FontSize = Ui.Body;
        input.Padding = new Thickness(9, 6, 9, 6);
        var accept = MakeButton("Save", null, "Save name", null);
        accept.IsDefault = true;
        accept.Background = Accent;
        accept.Template = ButtonTemplate(tactile: true);
        accept.Foreground = OnAccent;
        var cancel = MakeButton("Cancel", null, "Cancel", null);
        cancel.IsCancel = true;
        var actions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 12, 0, 0) };
        cancel.Height = accept.Height = Ui.ControlHeight;
        cancel.Background = ButtonFill;
        cancel.Foreground = Ink;
        cancel.Margin = new Thickness(0, 0, 8, 0);
        cancel.MinWidth = accept.MinWidth = 76;
        actions.Children.Add(cancel);
        actions.Children.Add(accept);
        var content = new StackPanel { Margin = new Thickness(18) };
        content.Children.Add(Label(prompt, 13, Ink, FontWeights.SemiBold, new Thickness(0, 0, 0, 6)));
        content.Children.Add(input);
        content.Children.Add(actions);
        var dialog = new Window { Owner = owner ?? this, Title = title, Width = 325, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false, FontFamily = FontFamily, Background = Side,
            Content = new Border { Background = Side, Child = content } };
        WatchNativeWindow(dialog);
        CaptureReviewDialog(dialog);
        accept.IsEnabled = !string.IsNullOrWhiteSpace(input.Text);
        input.TextChanged += delegate { accept.IsEnabled = !string.IsNullOrWhiteSpace(input.Text); };
        accept.Click += delegate { if (accept.IsEnabled) dialog.DialogResult = true; };
        dialog.Loaded += delegate { input.Focus(); input.SelectAll(); };
        return dialog.ShowDialog() == true ? input.Text.Trim() : null;
    }

    private void AddSection()
    {
        string title = EnterName("New section", "Section name", "New section");
        if (title == null) return;
        var section = new Section { Title = title };
        section.Pages.Add(new Note());
        book.Sections.Add(section);
        OpenSection(section);
        ScheduleSave();
    }

    private void InitializeTabs()
    {
        var section = book.Sections[Math.Max(0, Math.Min(book.ActiveSection, book.Sections.Count - 1))];
        SelectSection(section);
        if (!book.TabsInitialized)
        {
            book.TabsInitialized = true;
            OpenNote(section.Pages[Math.Max(0, Math.Min(section.ActivePage, section.Pages.Count - 1))]);
            return;
        }

        var pages = book.Sections.SelectMany(item => item.Pages).ToList();
        foreach (string id in book.OpenPageIds.Distinct())
        {
            var page = pages.Find(item => item.Id == id);
            if (page != null) CreateTab(page);
        }
        var selected = tabs.FirstOrDefault(tab => tab.Page.Id == book.ActivePageId) ?? tabs.FirstOrDefault();
        if (selected == null) ShowWorkspace(false);
        else OpenNote(selected.Page);
    }

    private void SelectSection(Section section)
    {
        if (section == activeSection) return;
        activeSection = section;
        book.ActiveSection = book.Sections.IndexOf(section);
        if (section.Pages.Count == 0) section.Pages.Add(new Note());
        RebuildSections();
        RebuildPageList();
    }

    private void OpenSection(Section section)
    {
        if (section == activeSection) return;
        SelectSection(section);
        OpenNote(section.Pages[Math.Max(0, Math.Min(section.ActivePage, section.Pages.Count - 1))]);
    }

    private void MovePage(Note page, Section destination)
    {
        var source = book.Sections.FirstOrDefault(section => section.Pages.Contains(page));
        if (source == null || source == destination) return;
        FinishGesture();
        int oldIndex = source.Pages.IndexOf(page);
        source.Pages.Remove(page);
        source.ActivePage = Math.Max(0, Math.Min(current == page ? oldIndex : source.Pages.IndexOf(current), source.Pages.Count - 1));
        destination.Pages.Add(page);
        destination.ActivePage = destination.Pages.Count - 1;
        if (!LibraryOpen) OpenNote(page);
        else
        {
            if (source.Pages.Count == 0) source.Pages.Add(new Note());
            if (page == current) SelectSection(destination);
            else RebuildPageList();
            RebuildSections();
        }
        RefreshTabLabel(tabs.Find(tab => tab.Page == page));
        ScheduleSave();
    }

    private void RenamePage(Note page)
    {
        if (page == current) { CloseLibrary(); BeginRename(); return; }
        string name = EnterName("Rename page", "Page name", DisplayTitle(page));
        if (name == null) return;
        page.Title = name;
        RefreshTabLabel(tabs.Find(tab => tab.Page == page));
        RebuildPageList();
        ScheduleSave();
    }

    private void ShowPageOptions(Button anchor, Note page)
    {
        var panel = PopoverPanel(DisplayTitle(page), 222);
        AddCreateActions(panel, book.Sections.FirstOrDefault(item => item.Pages.Contains(page)) ?? activeSection);
        panel.Children.Add(MenuLine());
        panel.Children.Add(PopoverAction("Rename", PencilIcon, delegate { RenamePage(page); }, page == current ? "F2" : null));
        panel.Children.Add(PopoverAction("Duplicate", PageIcon, delegate { DuplicatePage(page); }));
        panel.Children.Add(PopoverAction(page.Favorite ? "Remove from favorites" : "Add to favorites", StarIcon, delegate
        {
            page.Favorite = !page.Favorite;
            RebuildPageList();
            ScheduleSave();
        }));
        panel.Children.Add(PopoverAction("Tags…", TagIcon, delegate { ShowPageTags(anchor, page); }));
        if (activeSection.Pages.Count > 1 && activeSection.Pages.Contains(page))
        {
            panel.Children.Add(MenuLine());
            var up = PopoverAction("Move up", UpIcon, delegate { SlideChildren(pageList, delegate { MovePageOrder(page, -1); }); });
            var down = PopoverAction("Move down", DownIcon, delegate { SlideChildren(pageList, delegate { MovePageOrder(page, 1); }); });
            up.IsEnabled = activeSection.Pages[0] != page;
            down.IsEnabled = activeSection.Pages.Last() != page;
            panel.Children.Add(up);
            panel.Children.Add(down);
        }
        if (book.Sections.Count > 1) panel.Children.Add(PopoverAction("Move to section…", FolderIcon, delegate
        {
            var destinations = PopoverPanel("Move to section", 206);
            var list = new StackPanel();
            foreach (var section in book.Sections.Where(section => !section.Pages.Contains(page)))
            {
                var target = section;
                list.Children.Add(PopoverAction(target.Title, FolderIcon, delegate { MovePage(page, target); }));
            }
            destinations.Children.Add(new ScrollViewer { Content = list, MaxHeight = 210, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            ShowPopover(anchor, destinations);
        }));
        panel.Children.Add(MenuLine());
        var delete = PopoverAction("Delete page", TrashIcon, delegate { DeletePage(page); });
        delete.Foreground = Danger;
        panel.Children.Add(delete);
        ShowPopover(anchor, panel);
    }

    private void DuplicatePage(Note page)
    {
        var owner = book.Sections.FirstOrDefault(section => section.Pages.Contains(page));
        if (owner == null) return;
        FinishGesture();
        var name = DisplayTitle(page);
        var copy = new Note { Title = name.Substring(0, Math.Min(name.Length, 95)) + " copy", Content = page.Content, Tags = page.Tags };
        owner.Pages.Insert(owner.Pages.IndexOf(page) + 1, copy);
        RebuildPageList();
        if (!LibraryOpen) OpenNote(copy);
        ScheduleSave();
        SetStatus("Page duplicated.");
    }

    private void DeletePage(Note page)
    {
        var owner = book.Sections.FirstOrDefault(section => section.Pages.Contains(page));
        if (owner == null) return;
        FinishGesture();
        int index = owner.Pages.IndexOf(page);
        book.DeletedPages.Add(new DeletedPage { Page = page, SectionId = owner.Id, Position = index });
        owner.Pages.RemoveAt(index);
        if (owner.Pages.Count == 0) owner.Pages.Add(new Note());
        if (owner == activeSection)
            owner.ActivePage = current == page ? Math.Min(index, owner.Pages.Count - 1) : Math.Max(0, owner.Pages.IndexOf(current));
        else owner.ActivePage = Math.Min(owner.ActivePage, owner.Pages.Count - 1);
        SlideChildren(pageList, RebuildPageList);
        var tab = tabs.Find(item => item.Page == page);
        holdLibrary = LibraryOpen;
        try { if (tab != null) CloseTab(tab); }
        finally { holdLibrary = false; }
        ScheduleSave();
        SetStatus("Page moved to Recently deleted.");
    }

    private void ShowDeletedPages(Button anchor, PlacementMode placement = PlacementMode.Bottom)
    {
        var panel = PopoverPanel("Recently deleted", 250);
        if (book.DeletedPages.Count == 0)
            panel.Children.Add(Label("No deleted pages", 13, Muted, FontWeights.Normal, new Thickness(8, 1, 8, 8)));
        else
        {
            var list = new StackPanel();
            foreach (var deleted in book.DeletedPages.AsEnumerable().Reverse())
            {
                var entry = deleted;
                var row = new DockPanel { Margin = new Thickness(4, 0, 0, 3) };
                var restore = PopoverAction("Restore", RestoreIcon, delegate { RestorePage(entry); });
                restore.Foreground = AccentText;
                DockPanel.SetDock(restore, Dock.Right);
                row.Children.Add(restore);
                var title = Label(DisplayTitle(entry.Page), 12, Ink);
                title.TextTrimming = TextTrimming.CharacterEllipsis;
                row.Children.Add(title);
                list.Children.Add(row);
            }
            panel.Children.Add(new ScrollViewer { Content = list, MaxHeight = 225, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        }
        ShowPopover(anchor, panel, placement);
    }

    private void RestorePage(DeletedPage deleted)
    {
        if (!book.DeletedPages.Remove(deleted)) return;
        var destination = book.Sections.FirstOrDefault(section => section.Id == deleted.SectionId) ?? activeSection;
        int index = Math.Max(0, Math.Min(deleted.Position, destination.Pages.Count));
        destination.Pages.Insert(index, deleted.Page);
        if (destination == activeSection) RebuildPageList();
        OpenNote(deleted.Page);
        ScheduleSave();
        SetStatus("Page restored.");
    }

    private static string DisplayTitle(Note page)
    {
        return string.IsNullOrWhiteSpace(page.Title) ? "Untitled page" : page.Title;
    }

    private void AddNote()
    {
        searchBox.Clear();
        var page = new Note();
        if (book.NewPagesKeepPaper && current != null) CopyPaperTo(page);
        activeSection.Pages.Add(page);
        RebuildPageList();
        OpenNote(page);
        BeginRename();
    }

    private double NewPageHeight()
    {
        return MakeSheets(paperOptions, printSettings, new Size(canvas.Width, 1)).Bottom;
    }

    private void CopyPaperTo(Note page)
    {
        page.Content.PaperSettings = paperOptions.Copy();
        page.Content.Print = printSettings.Copy();
        page.Content.Paper = paperOptions.Template;
        page.Content.PaperTone = paperTone;
        page.Content.Infinite = IsInfinitePaper;
        page.Content.Width = canvas.Width;
        page.Content.Height = NewPageHeight();
    }

    private void OpenNote(Note page)
    {
        var section = book.Sections.FirstOrDefault(item => item.Pages.Contains(page));
        if (section == null) return;
        if (!holdLibrary) CloseLibrary();
        page.OpenedUtc = DateTime.UtcNow;
        var tab = tabs.Find(item => item.Page == page) ?? CreateTab(page);
        if (tab == activeTab)
        {
            SelectSection(section);
            activeSection.ActivePage = activeSection.Pages.IndexOf(page);
            return;
        }
        FinishGesture();
        EndRename();
        CancelZoom();
        StopPan();
        CancelQuickCanvasDrag();
        imageMoveMode = false;
        RememberTab();
        CancelPageTool();
        if (canvas.IsMouseCaptured) canvas.ReleaseMouseCapture();
        spacePan = false;
        activeTab = tab;
        current = page;
        SelectSection(section);
        activeSection.ActivePage = activeSection.Pages.IndexOf(page);
        loading = true;
        titleBox.Text = DisplayTitle(page);
        SetPageScale(tab.Zoom);
        Restore(page.Content);
        baseline = page.Content;
        ShowWorkspace(true);
        if (IsLoaded) UpdateLayout();
        scroller.ScrollToHorizontalOffset(tab.Horizontal);
        scroller.ScrollToVerticalOffset(tab.Vertical);
        if (IsLoaded) UpdateLayout();
        loading = false;
        UpdateCanvasViewport();
        MarkActivePage();
        MarkActiveTab();
        UpdateHistoryButtons();
        UpdateTools();
        UpdateTabSession();
        if (IsLoaded)
        {
            if (!searchBox.IsKeyboardFocusWithin && !LibraryOpen) canvas.Focus();
            Animate((UIElement)scroller.Content, UIElement.OpacityProperty, .45, 1, 130);
        }
        SetStatus(page.Content.Pictures.Count == 0 && page.Content.StoredInk == null ? "Paste a problem screenshot with Ctrl+V." : "");
    }

    private void RememberTab()
    {
        if (activeTab == null) return;
        activeTab.Zoom = pageScale.ScaleX;
        activeTab.Horizontal = scroller.HorizontalOffset;
        activeTab.Vertical = scroller.VerticalOffset;
    }

    private void RefreshTabLabel(OpenTab tab)
    {
        if (tab == null) return;
        string title = DisplayTitle(tab.Page);
        var owner = book.Sections.FirstOrDefault(section => section.Pages.Contains(tab.Page));
        tab.Label.Text = title;
        tab.Select.ToolTip = owner == null ? title : owner.Title + " / " + title;
        tab.Close.ToolTip = "Close tab: " + title;
        System.Windows.Automation.AutomationProperties.SetName(tab.Select, title);
        System.Windows.Automation.AutomationProperties.SetName(tab.Close, "Close " + title);
    }

    private void CloseTab(OpenTab tab)
    {
        int index = tabs.IndexOf(tab);
        if (index < 0) return;
        FinishGesture();
        if (tab == activeTab) EndRename();
        tabs.RemoveAt(index);
        SlideChildren(tabList, delegate { tabList.Children.Remove(tab.Card); });
        FitTabs();
        if (tab == activeTab)
        {
            if (tabs.Count != 0) OpenNote(tabs[Math.Min(index, tabs.Count - 1)].Page);
            else
            {
                CancelQuickCanvasDrag();
                imageMoveMode = false;
                CancelPageTool();
                if (canvas.IsMouseCaptured) canvas.ReleaseMouseCapture();
                activeTab = null;
                current = null;
                baseline = null;
                if (focusView) ToggleFocusView();
                ShowWorkspace(false);
                MarkActivePage();
                UpdateHistoryButtons();
            }
        }
        UpdateTabSession();
    }

    private void UpdateTabSession()
    {
        book.ActivePageId = activeTab == null ? null : activeTab.Page.Id;
        book.OpenPageIds = tabs.Select(tab => tab.Page.Id).ToList();
        ScheduleSave();
    }

    private NoteContent Snapshot(Stroke appended = null)
    {
        var content = new NoteContent { Height = canvas.Height, Width = canvas.Width, Paper = paperOptions.Template, PaperTone = paperTone,
            Infinite = IsInfinitePaper, Print = printSettings.Copy(), PaperSettings = paperOptions.Copy() };
        var previous = baseline == null ? null : baseline.StoredInk;
        int previousCount = previous == null ? 0 : previous.Count;
        content.StoredInk = appended != null && canvas.Strokes.Count == previousCount + 1
            ? InkSnapshot.Append(previous, appended) : InkSnapshot.Capture(canvas.Strokes);
        foreach (var item in PageElements())
        {
            if (item.Kind == ObjectFilter.Image) content.Pictures.Add(item.PictureCopy());
            else content.TextObjects.Add(item.TextCopy());
        }
        return content;
    }

    private void Restore(NoteContent content)
    {
        CancelQuickCanvasDrag();
        ClearPaperSelection();
        paperOptions = ReadPaper(content);
        var strokes = content.StoredInk == null ? new StrokeCollection() : content.StoredInk.Restore();
        var restored = new StrokeCollection(strokes.Select(stroke => new PageStroke(stroke)));
        foreach (Guid key in strokes.GetPropertyDataIds()) restored.AddPropertyData(key, strokes.GetPropertyData(key));
        canvas.Strokes = restored;
        canvas.Children.Clear();
        canvas.Height = content.Height;
        canvas.Width = content.Width;
        printSettings = (content.Print ?? new PagePrintSettings()).Copy();
        RefreshPaper();
        UpdateTools();
        foreach (var picture in content.Pictures) AddPictureElement(picture);
        foreach (var text in content.TextObjects) AddTextElement(text);
        RebuildPageArt();
    }

    private void Commit(Stroke appended = null)
    {
        if (loading || current == null) return;
        if (appended == null)
            for (int i = 0; i < canvas.Strokes.Count; i++)
                if (!(canvas.Strokes[i] is PageStroke) && canvas.Strokes[i] != shapePreview)
                    canvas.Strokes[i] = new PageStroke(canvas.Strokes[i]);
        undo.Add(baseline);
        if (undo.Count > 60) undo.RemoveAt(0);
        redo.Clear();
        current.Content = baseline = Snapshot(appended);
        if (appended != null) pageArt.Append(new PageItem(appended), paperTone);
        if (appended != null) RefreshMinimap();
        else RebuildPageArt();
        RefreshSelection();
        ScheduleSave();
        QueueThumbnail();
        UpdateHistoryButtons();
    }

    private void Travel(List<NoteContent> from, List<NoteContent> to)
    {
        FinishGesture();
        if (from.Count == 0) return;
        to.Add(baseline);
        current.Content = baseline = from[from.Count - 1];
        from.RemoveAt(from.Count - 1);
        loading = true;
        Restore(baseline);
        loading = false;
        ScheduleSave();
        QueueThumbnail();
        UpdateHistoryButtons();
    }

    private void UpdateHistoryButtons()
    {
        undoButton.IsEnabled = activeTab != null && undo.Count > 0;
        redoButton.IsEnabled = activeTab != null && redo.Count > 0;
        undoButton.Opacity = undoButton.IsEnabled ? 1 : .42;
        redoButton.Opacity = redoButton.IsEnabled ? 1 : .42;
    }

    private Notebook CreateExampleNotebook()
    {
        var example = new Note { Title = "Signal sampling" };
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Sample.png"))
        {
            var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            var bytes = buffer.ToArray();
            var source = DecodeImage(bytes);
            double scale = 738.0 / source.PixelWidth;
            example.Content.Pictures.Add(new Picture { Bytes = bytes, X = 59, Y = 47,
                Width = source.PixelWidth * scale, Height = source.PixelHeight * scale });
        }
        var initial = new Notebook { AppearanceAccent = AccentColors[1] };
        initial.Tools.FillPresets();
        initial.Tools.InitializeGestures();
        var general = new Section();
        general.Pages.Add(example);
        initial.Sections.Add(general);
        return initial;
    }

    private void OpenImage()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Filter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff|All files|*.*",
            Title = "Insert a problem image"
        };
        if (dialog.ShowDialog(this) != true) return;
        try { InsertPicture(ReadImage(dialog.FileName), null); }
        catch (Exception ex) { SetStatus("Could not open the image. " + ex.Message); }
    }

    private void PasteImage()
    {
        try
        {
            var clipboard = Clipboard.GetDataObject();
            if (clipboard != null && clipboard.GetDataPresent("PNG"))
            {
                var png = clipboard.GetData("PNG") as Stream;
                if (png != null)
                {
                    using (png)
                    using (var destination = new MemoryStream())
                    {
                        if (png.CanSeek) png.Position = 0;
                        png.CopyTo(destination);
                        InsertPicture(destination.ToArray(), null);
                    }
                    return;
                }
            }
            if (Clipboard.ContainsImage())
            {
                InsertPicture(PngBytes(Clipboard.GetImage()), null);
                return;
            }
            var path = clipboard == null ? null : ImageDrop(clipboard);
            if (path != null) InsertPicture(ReadImage(path), null);
            else SetStatus("Copy or snip an image, then press Ctrl+V.");
        }
        catch (Exception ex) { SetStatus("Could not paste the image. " + ex.Message); }
    }

    private static byte[] ReadImage(string path)
    {
        using (var source = File.OpenRead(path))
        {
            var decoder = BitmapDecoder.Create(source, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
            return PngBytes(decoder.Frames[0]);
        }
    }

    // Density is how many picture dots make one point, for pictures from a scaled screen.
    private void InsertPicture(byte[] bytes, Point? position, double density = 1)
    {
        CancelZoom();
        var image = DecodeImage(bytes);
        double maxWidth = Math.Max(1, Math.Min(738, canvas.Width - 20));
        double maxHeight = paperOptions.Mode == SheetMode.Fixed ? Math.Max(1, canvas.Height - 20) : 850;
        double scale = Math.Min(1.0 / density, Math.Min(maxWidth / image.PixelWidth, maxHeight / image.PixelHeight));
        double width = image.PixelWidth * scale;
        double height = image.PixelHeight * scale;
        var visible = VisiblePageBounds();
        double left = visible.IsEmpty ? 0 : visible.Left;
        double top = visible.IsEmpty ? 0 : visible.Top;
        double x = Math.Max(10, Math.Min(position.HasValue ? position.Value.X : left + 59,
            canvas.Width - width - 10));
        double y = position.HasValue ? Math.Max(10, position.Value.Y) : Math.Max(29, top + 20);
        if (!position.HasValue)
        {
            double lastImage = PageElements().Where(item => item.Kind == ObjectFilter.Image)
                .Select(item => item.Bounds.Bottom)
                .DefaultIfEmpty(0).Max();
            double lastInk = canvas.Strokes.Count == 0 ? 0 : canvas.Strokes.GetBounds().Bottom;
            y = Math.Max(y, Math.Max(lastImage, lastInk) + 20);
        }
        if (paperOptions.Mode == SheetMode.Fixed) y = Math.Max(10, Math.Min(y, canvas.Height - height - 10));
        else if (y + height > canvas.Height) ExtendPaperHeight(y + height + 20);
        insertedImage = nextObjectLayer++;
        insertedOn = current;
        AddPictureElement(new Picture { Bytes = bytes, X = x, Y = y, Width = width, Height = height, Layer = insertedImage.Value });
        if (imageMoveMode)
        {
            ClearPaperSelection();
            framedImage = insertedImage;
        }
        Commit();
        canvas.UpdateLayout();
        var viewport = GetViewport();
        if (!position.HasValue && viewport != null)
        {
            double viewY = canvas.TranslatePoint(new Point(x, y), viewport).Y;
            if (viewY > viewport.ActualHeight - 100)
                scroller.ScrollToVerticalOffset(scroller.VerticalOffset + viewY - 29 * pageScale.ScaleX);
        }
        canvas.Focus();
        SetStatus("Image inserted. Press Esc to move or resize it.");
    }

    private void AddPictureElement(Picture picture)
    {
        canvas.Children.Add(CreatePictureElement(picture));
    }

    private static FrameworkElement CreatePictureElement(Picture picture)
    {
        picture = picture.Copy();
        var element = new Image
        {
            Source = LoadPicture(picture), Width = picture.Width, Height = picture.Height,
            Stretch = Stretch.Fill, Tag = picture, Opacity = 0, IsHitTestVisible = false
        };
        RenderOptions.SetBitmapScalingMode(element, BitmapScalingMode.HighQuality);
        new PageItem(element).Transform = picture.Matrix;
        return element;
    }

    private static BitmapImage DecodeImage(byte[] bytes)
    {
        var bitmap = new BitmapImage();
        using (var stream = new MemoryStream(bytes, false))
        {
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
        }
        bitmap.Freeze();
        return bitmap;
    }

    private void SnipScreen()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-screenclip://capture/image?rectangle&user-agent=Noteleaf") { UseShellExecute = true });
            SetStatus("Select a region, return to Noteleaf, then press Ctrl+V.");
        }
        catch (Exception)
        {
            SetStatus("Press Win+Shift+S to snip a region, then Ctrl+V to paste it.");
        }
    }

    private BitmapSource CaptureNote()
    {
        return PlanCanvasCapture(false).Render();
    }

    private Rect VisiblePageBounds()
    {
        var viewport = GetViewport();
        if (viewport == null || !canvas.IsVisible) return Rect.Empty;
        Rect region = canvas.TransformToAncestor(viewport).TransformBounds(new Rect(canvas.RenderSize));
        region.Intersect(new Rect(viewport.RenderSize));
        return region.IsEmpty ? Rect.Empty : viewport.TransformToDescendant(canvas).TransformBounds(region);
    }

    private BitmapSource CaptureMonitor()
    {
        var target = Forms.Screen.FromHandle(new System.Windows.Interop.WindowInteropHelper(this).Handle).Bounds;
        using (var screenshot = new Drawing.Bitmap(target.Width, target.Height, Drawing.Imaging.PixelFormat.Format24bppRgb))
        {
            using (var graphics = Drawing.Graphics.FromImage(screenshot))
                graphics.CopyFromScreen(target.Location, Drawing.Point.Empty, target.Size);
            using (var buffer = new MemoryStream())
            {
                screenshot.Save(buffer, Drawing.Imaging.ImageFormat.Png);
                return DecodeImage(buffer.ToArray());
            }
        }
    }

    private void HandleShortcut(object sender, KeyEventArgs e)
    {
        var keys = Keyboard.Modifiers;
        if (JumpOpen) { e.Handled = HandleJumpKey(e.Key, keys); return; }
        if (AskOpen) { e.Handled = HandleAskKey(e.Key, keys); return; }
        if (RingOpen && HandleRingKey(e.Key)) { e.Handled = true; return; }
        if (keys == ModifierKeys.Control && e.Key == Key.K) ShowQuickJump();
        else if (keys == ModifierKeys.Control && (e.Key == Key.N || e.Key == Key.T)) AddNote();
        else if (keys == ModifierKeys.Control && e.Key == Key.W)
        {
            if (activeTab != null) CloseTab(activeTab);
        }
        else if (e.Key == Key.Tab && (keys == ModifierKeys.Control || keys == (ModifierKeys.Control | ModifierKeys.Shift)))
        {
            if (tabs.Count > 1)
            {
                int direction = (keys & ModifierKeys.Shift) != 0 ? -1 : 1;
                int next = (tabs.IndexOf(activeTab) + direction + tabs.Count) % tabs.Count;
                OpenNote(tabs[next].Page);
            }
        }
        else if (keys == ModifierKeys.Control && e.Key == Key.S) { if (!e.IsRepeat) ShowSavePdf(); }
        else if (keys == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.S) ExportNotebookCopy();
        else if (keys == ModifierKeys.Control && e.Key == Key.F) OpenSearch();
        else if (keys == ModifierKeys.None && e.Key == Key.F1) ShowShortcuts();
        else if (keys == ModifierKeys.Control && e.Key == Key.B) ToggleSidebar();
        else if (keys == ModifierKeys.Control && e.Key == Key.L) ToggleLibrary();
        else if (keys == ModifierKeys.Control && e.Key == Key.OemComma) ShowSettings("General");
        else if (keys == ModifierKeys.None && e.Key == Key.Escape && LibraryOpen) ReturnFromLibrary();
        else if (LibraryOpen) return;
        else if (current == null) return;
        else if (keys == (ModifierKeys.Control | ModifierKeys.Alt) && e.Key == Key.S) SnipScreen();
        else if (TryCaptureShortcut(e, keys)) { }
        else if (keys == ModifierKeys.Control && e.Key == Key.V && (!TypingText || ClipboardHasImage())) PasteObjectsOrImage();
        else if (keys == ModifierKeys.None && e.Key == Key.F11) ToggleFocusView();
        else if (keys == ModifierKeys.None && e.Key == Key.F2) BeginRename();
        else if ((keys == ModifierKeys.Control || keys == (ModifierKeys.Control | ModifierKeys.Shift)) &&
            (e.Key == Key.OemPlus || e.Key == Key.Add)) StepZoom(1, null);
        else if (keys == ModifierKeys.Control && (e.Key == Key.OemMinus || e.Key == Key.Subtract)) StepZoom(-1, null);
        else if (keys == ModifierKeys.Control && (e.Key == Key.D0 || e.Key == Key.NumPad0)) ZoomTo(1, null, true);
        else if (TypingText) return;
        else if (keys == ModifierKeys.Control && e.Key == Key.Z) Travel(undo, redo);
        else if ((keys == ModifierKeys.Control && e.Key == Key.Y) ||
            (keys == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.Z)) Travel(redo, undo);
        else if (keys == ModifierKeys.None && e.Key == Key.P) ChooseWritingPen();
        else if (keys == ModifierKeys.None && e.Key == Key.H) ChooseHighlighter();
        else if (keys == ModifierKeys.None && e.Key == Key.E) SetTool("Eraser");
        else if (keys == ModifierKeys.None && e.Key == Key.C) { if (!e.IsRepeat) ShowColorRingFromKeys(); }
        else if (keys == ModifierKeys.None && e.Key == Key.G && !NavigationBlocked) SetTool("Hand");
        else if (keys == ModifierKeys.None && e.Key == Key.L) SetTool("Lasso");
        else if (keys == ModifierKeys.None && e.Key == Key.Space && (scroller.IsMouseOver || !(Keyboard.FocusedElement is ButtonBase)))
            SetSpacePan(true);
        else if (keys == ModifierKeys.None && e.Key >= Key.D1 && e.Key <= Key.D9 &&
            e.Key - Key.D1 < book.Tools.Pens.Count) ChangePen(e.Key - Key.D1);
        else if (HandleSelectionShortcut(e.Key, keys)) { }
        else if (keys == ModifierKeys.None && e.Key == Key.Escape && panStart.HasValue) StopPan();
        else if (keys == ModifierKeys.None && e.Key == Key.Escape && toolStart.HasValue)
        {
            CancelPageTool();
            canvas.ReleaseMouseCapture();
        }
        else if (keys == ModifierKeys.None && e.Key == Key.Escape)
        {
            if (!e.IsRepeat) EscapeQuickTool();
        }
        else return;
        e.Handled = true;
    }

    private static bool ClipboardHasImage()
    {
        try { return Clipboard.ContainsImage() || Clipboard.ContainsData("PNG") || Clipboard.ContainsFileDropList(); }
        catch (COMException) { return false; }
    }

    private void SetStatus(string message)
    {
        status.Text = message;
        status.ToolTip = message;
    }

    private static Brush MakePaper(string style, string tone = "Cream")
    {
        var group = new DrawingGroup();
        double width = style == "Dot grid" || style == "Graph" ? 23 : 64;
        double height = style == "Dot grid" || style == "Graph" ? 23 : 31;
        using (var drawing = group.Open())
        {
            var rule = new SolidColorBrush(PaperAppearance.Ruling(tone, style == "Dot grid"));
            drawing.DrawRectangle(new SolidColorBrush(PaperAppearance.Background(tone)), null, new Rect(0, 0, width, height));
            if (style == "Ruled" || style == "Graph")
                drawing.DrawLine(new Pen(rule, 1), new Point(0, height - .5), new Point(width, height - .5));
            else if (style == "Dot grid")
                drawing.DrawEllipse(rule, null, new Point(width / 2, height / 2), 1, 1);
            if (style == "Graph")
                drawing.DrawLine(new Pen(rule, 1), new Point(width - .5, 0), new Point(width - .5, height));
        }
        var brush = new DrawingBrush(group)
        {
            ViewportUnits = BrushMappingMode.Absolute, ViewboxUnits = BrushMappingMode.Absolute,
            Viewport = new Rect(0, 0, width, height), Viewbox = new Rect(0, 0, width, height),
            TileMode = TileMode.Tile, Stretch = Stretch.None
        };
        brush.Freeze();
        return brush;
    }

    private static Button MakeButton(string text, string glyph, string help, Action action)
    {
        var button = new Button
        {
            Padding = new Thickness(9, 0, 9, 0), Height = Ui.ControlLarge, Background = Brushes.Transparent,
            Foreground = Muted, BorderThickness = new Thickness(0), FontSize = 13,
            FontWeight = FontWeights.SemiBold, VerticalContentAlignment = VerticalAlignment.Center,
            HorizontalContentAlignment = HorizontalAlignment.Center, Cursor = Cursors.Hand,
            ToolTip = help, Template = ButtonTemplate()
        };
        System.Windows.Automation.AutomationProperties.SetName(button, help ?? text);
        ToolTipService.SetInitialShowDelay(button, 375);
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        if (glyph != null)
        {
            var icon = IconGlyph(glyph, Muted, 17);
            icon.SetBinding(System.Windows.Shapes.Path.StrokeProperty, new System.Windows.Data.Binding("Foreground") { Source = button });
            if (text != null) icon.Margin = new Thickness(0, 0, 7, 0);
            content.Children.Add(icon);
        }
        if (text != null) content.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        button.Content = content;
        if (action != null) button.Click += delegate { action(); };
        return button;
    }

    private static readonly Dictionary<string, ControlTemplate> buttonTemplates = new Dictionary<string, ControlTemplate>();

    // Building one of these is slow and most buttons look alike, so each kind is made once. A tactile button gives way as a whole.
    private static ControlTemplate ButtonTemplate(Type target = null, double radius = 8, bool tactile = false)
    {
        target = target ?? typeof(Button);
        string key = target.Name + radius.ToString(System.Globalization.CultureInfo.InvariantCulture) + tactile;
        ControlTemplate template;
        if (!buttonTemplates.TryGetValue(key, out template)) buttonTemplates[key] = template = MakeButtonTemplate(target, radius, tactile);
        return template;
    }

    private static FrameworkElementFactory ButtonLayer(string name, double radius, Brush fill)
    {
        var layer = new FrameworkElementFactory(typeof(Border), name);
        layer.SetValue(UIElement.IsHitTestVisibleProperty, false);
        layer.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
        if (fill != null) layer.SetValue(Border.BackgroundProperty, fill);
        layer.SetValue(NoteleafMotion.Feel.ShownProperty, 0.0);
        return layer;
    }

    private static ControlTemplate MakeButtonTemplate(Type target, double radius, bool tactile)
    {
        var frame = new FrameworkElementFactory(typeof(Border), "Frame");
        frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
        frame.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
        frame.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
        frame.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(ContentPresenter.ContentProperty, new TemplateBindingExtension(ContentControl.ContentProperty));
        presenter.SetValue(FrameworkElement.MarginProperty, new TemplateBindingExtension(Control.PaddingProperty));
        presenter.SetValue(FrameworkElement.HorizontalAlignmentProperty, new TemplateBindingExtension(Control.HorizontalContentAlignmentProperty));
        presenter.SetValue(FrameworkElement.VerticalAlignmentProperty, new TemplateBindingExtension(Control.VerticalContentAlignmentProperty));
        var layers = new FrameworkElementFactory(typeof(Grid));
        layers.AppendChild(ButtonLayer("State", radius, HoverFill));
        layers.AppendChild(ButtonLayer("Press", radius, HoverFill));
        var ring = ButtonLayer("FocusRing", radius, null);
        ring.SetValue(Border.BorderBrushProperty, AccentBorder);
        ring.SetValue(Border.BorderThicknessProperty, new Thickness(2));
        layers.AppendChild(ring);
        layers.AppendChild(presenter);
        frame.AppendChild(layers);
        var template = new ControlTemplate(target) { VisualTree = frame };
        var hover = new Trigger { Property = UIElement.IsMouseOverProperty, Value = true };
        hover.Setters.Add(new Setter(NoteleafMotion.Feel.ShownProperty, 1.0, "State"));
        template.Triggers.Add(hover);
        var pressed = new Trigger { Property = ButtonBase.IsPressedProperty, Value = true };
        pressed.Setters.Add(new Setter(NoteleafMotion.Feel.ShownProperty, 1.0, "Press"));
        if (tactile) pressed.Setters.Add(new Setter(NoteleafMotion.Feel.ZoomProperty, .965, "Frame"));
        template.Triggers.Add(pressed);
        var focus = new Trigger { Property = UIElement.IsKeyboardFocusedProperty, Value = true };
        focus.Setters.Add(new Setter(NoteleafMotion.Feel.ShownProperty, 1.0, "FocusRing"));
        template.Triggers.Add(focus);
        var disabled = new Trigger { Property = UIElement.IsEnabledProperty, Value = false };
        disabled.Setters.Add(new Setter(UIElement.OpacityProperty, .42, "Frame"));
        template.Triggers.Add(disabled);
        return template;
    }

    private static readonly Dictionary<string, Geometry> iconShapes = new Dictionary<string, Geometry>();

    private static Geometry IconShape(string path)
    {
        Geometry shape;
        if (iconShapes.TryGetValue(path, out shape)) return shape;
        shape = Geometry.Parse(path);
        if (shape.CanFreeze) shape.Freeze();
        return iconShapes[path] = shape;
    }

    private static System.Windows.Shapes.Path IconGlyph(string geometry, Brush brush, double size)
    {
        return new System.Windows.Shapes.Path
        {
            Data = IconShape(geometry), Width = size, Height = size, Stretch = Stretch.Uniform,
            Stroke = brush, StrokeThickness = 1.45, StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round,
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
    }

    private static ImageSource DrawingIcon()
    {
        var group = new DrawingGroup();
        using (var draw = group.Open())
        {
            draw.DrawRoundedRectangle(Accent, null, new Rect(0, 0, 32, 32), 8, 8);
            draw.DrawGeometry(null, new Pen(White, 1.6), Geometry.Parse("M8,8 L15,6 L24,8 L24,23 L16,26 L8,23 Z M16,7 L16,25 M11,11 L13,11 M11,15 L13,15 M19,11 L22,10 M19,15 L22,14"));
        }
        return new DrawingImage(group);
    }

    private static Border Divider()
    {
        return new Border { Width = 1, Height = 22, Background = Line, Margin = new Thickness(5, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
    }

    private static TextBlock Label(string text, double size, Brush color)
    {
        return Label(text, size, color, FontWeights.Normal);
    }

    private static TextBlock Label(string text, double size, Brush color, FontWeight weight)
    {
        return Label(text, size, color, weight, new Thickness(0));
    }

    private static TextBlock Label(string text, double size, Brush color, FontWeight weight, Thickness margin)
    {
        return new TextBlock { Text = text, Foreground = color, FontSize = size, FontWeight = weight,
            VerticalAlignment = VerticalAlignment.Center, Margin = margin };
    }

    private static Brush ColorBrush(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    private static void Place(Grid grid, UIElement element, int row)
    {
        Grid.SetRow(element, row);
        grid.Children.Add(element);
    }

    private static BitmapSource Render(FrameworkElement element, double scale)
    {
        return RenderVisual(element, element.RenderSize, scale);
    }

    private static BitmapSource RenderVisual(Visual visual, Size size, double scale)
    {
        var target = new RenderTargetBitmap((int)Math.Ceiling(size.Width * scale),
            (int)Math.Ceiling(size.Height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        target.Render(visual);
        target.Freeze();
        return target;
    }

    private static byte[] PngBytes(BitmapSource source)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using (var stream = new MemoryStream()) { encoder.Save(stream); return stream.ToArray(); }
    }

    private static void SavePng(BitmapSource image, string path)
    {
        File.WriteAllBytes(path, PngBytes(image));
    }

    private void Verify(string path)
    {
        var report = new List<string>();
        try
        {
            double originalWidth = Width;
            Width = MinWidth;
            UpdateLayout();
            var layout = (FrameworkElement)Content;
            Rect lastControl = focusButton.TransformToAncestor(layout).TransformBounds(new Rect(focusButton.RenderSize));
            if (lastControl.Right > layout.ActualWidth)
                throw new InvalidOperationException("The drawing toolbar clipped at the minimum window width.");
            Width = originalWidth;
            UpdateLayout();
            report.Add("The drawing toolbar fits the minimum window width.");
            toolbarGrip.IsChecked = true;
            UpdateLayout();
            if (toolbarGrip.IsChecked != true || toolbar.Parent != toolbarOverlay || toolbarRow.Height.Value != 0 || popover != null)
                throw new InvalidOperationException("Floating the toolbar did not put it over the canvas.");
            MoveFloatingToolbar(new Point(120, 225));
            if (Math.Abs(Canvas.GetLeft(toolbar) - 120) > 1 || Math.Abs(Canvas.GetTop(toolbar) - 225) > 1)
                throw new InvalidOperationException("The floating toolbar did not move to the requested position.");
            MoveFloatingToolbar(new Point(-300, 4000));
            if (Canvas.GetLeft(toolbar) < 0 || Canvas.GetTop(toolbar) + toolbar.ActualHeight > toolbarOverlay.ActualHeight)
                throw new InvalidOperationException("The floating toolbar moved outside its workspace.");
            toolbarGrip.IsChecked = false;
            UpdateLayout();
            if (toolbarGrip.IsChecked != false || toolbar.Parent != workspace || toolbarRow.Height.Value != Ui.ToolbarRow || popover != null)
                throw new InvalidOperationException("Pinning did not restore the toolbar above the page.");
            report.Add("Direct toolbar toggle, drag bounds and pinning passed.");
            var viewport = GetViewport();
            var anchor = new Point(viewport.ActualWidth / 2, viewport.ActualHeight / 2);
            Point before = viewport.TranslatePoint(anchor, canvas);
            ZoomTo(1.5, anchor, false);
            Point after = viewport.TranslatePoint(anchor, canvas);
            if ((after - before).Length > 2 || zoomLabel.Text != 1.5.ToString("0%"))
                throw new InvalidOperationException("Zoom did not keep the page point under the pointer.");
            var zoomed = CaptureNote();
            if (zoomed.PixelWidth < 1 || zoomed.PixelHeight < 1)
                throw new InvalidOperationException("Zoomed note could not be captured.");
            ZoomTo(1, anchor, false);
            scroller.ScrollToTop();
            scroller.ScrollToLeftEnd();
            UpdateLayout();
            SetTool("Pen");
            SetSpacePan(true);
            if (!IsPanning || canvas.EditingMode != InkCanvasEditingMode.None)
                throw new InvalidOperationException("Space did not suspend inking for panning.");
            SetSpacePan(false);
            if (IsPanning || canvas.EditingMode != InkCanvasEditingMode.Ink)
                throw new InvalidOperationException("Space release did not restore the pen.");
            var testPen = ActivePreset;
            string originalColor = testPen.Color;
            ShowPenDetails(PenAnchor(testPen), testPen);
            if (popover == null || !popover.IsOpen) throw new InvalidOperationException("The pen popover did not open.");
            FindPenControl<Button>(popover.Child, "Coral").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            if ((Color)ColorConverter.ConvertFromString(testPen.Color) != (Color)ColorConverter.ConvertFromString("#D04461"))
                throw new InvalidOperationException("The pen swatch did not change ink color.");
            double originalOpacity = testPen.Opacity;
            var originalResponse = testPen.Response.Copy();
            bool originalSmooth = testPen.Smooth;
            FindPenControl<Slider>(popover.Child, "Opacity").Value = 50;
            if (canvas.DefaultDrawingAttributes.Color.A != 128) throw new InvalidOperationException("The opacity slider did not update live ink.");
            FindPenControl<Button>(popover.Child, "Dynamics").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            FindPenControl<Slider>(popover.Child, "Smoothing").Value = 69;
            FindPenControl<Slider>(popover.Child, "Stabilization").Value = 17;
            if (!Near(testPen.Response.Smoothing, .69) || !Near(testPen.Response.Stabilization, .17))
                throw new InvalidOperationException("The pen dynamics sliders did not update the selected preset independently.");
            ClosePopover();
            ChangeInk(delegate
            {
                testPen.Color = originalColor;
                testPen.Response = originalResponse;
                testPen.Opacity = originalOpacity;
                testPen.Smooth = originalSmooth;
            });
            UpdatePenButton(testPen);
            report.Add("Cursor-centered zoom, temporary pan, and live pen popover color, opacity, and dynamics passed.");
            if (VerifyRuns("appearance")) { VerifyProfessional(path, report); VerifyAppearance(path, report); VerifyPaper(path, report); }
            if (VerifyRuns("ink")) { VerifyHandwriting(path, report); VerifyPens(path, report); VerifyCanvasNavigation(path, report); }
            // These share the Windows clipboard, so they stay in one process.
            if (VerifyRuns("objects")) { VerifyObjectTools(path, report); VerifyCanvasClipboard(path, report); }
            if (VerifyRuns("design")) VerifyDesign(path, report);
            if (VerifyRuns("panels")) VerifyPanelToggles(path, report);
            if (VerifyRuns("features")) VerifyFeatures(path, report);
            if (VerifyRuns("tools")) { VerifyQuickTools(path, report); VerifyWorkspaceTools(path, report); VerifyMotion(path, report); }
            if (VerifyRuns("storage")) VerifyExportAndStorage(path, report);
            if (!VerifyRuns("core"))
            {
                File.WriteAllLines(path, report);
                return;
            }
            var capture = CaptureNote();
            SavePng(capture, Path.ChangeExtension(path, ".png"));
            byte[] dib = ScreenshotClipboard.DeviceIndependentBitmap(capture);
            if (BitConverter.ToInt32(dib, 4) != capture.PixelWidth ||
                BitConverter.ToInt32(dib, 8) != capture.PixelHeight ||
                dib.Length != 40 + ((capture.PixelWidth * 3 + 3) & ~3) * capture.PixelHeight)
                throw new InvalidDataException("Invalid Windows clipboard bitmap.");
            report.Add("Visible capture and Windows bitmap format passed.");
            var general = activeSection;
            var original = activeTab;
            AddNote();
            titleBox.Text = "Ink and image verification";
            var working = activeTab;
            if (tabs.Count != 2 || working.Label.Text != titleBox.Text)
                throw new InvalidOperationException("A newly opened page did not get its own tab and title.");
            var stroke = new Stroke(new StylusPointCollection(new[] { new Point(110, 125), new Point(250, 125) }));
            canvas.Strokes.Add(stroke);
            Commit();
            ZoomTo(1.5, null, false);
            scroller.ScrollToVerticalOffset(201);
            UpdateLayout();
            OpenNote(original.Page);
            if (activeTab != original || undo.Count != 0 || canvas.Strokes.Count != 0 || pageScale.ScaleX != 1)
                throw new InvalidOperationException("Switching tabs did not restore the original page and view.");
            OpenNote(working.Page);
            if (tabs.Count != 2 || activeTab != working || undo.Count != 1 || canvas.Strokes.Count != 1 ||
                Math.Abs(scroller.VerticalOffset - 201) > 1 || pageScale.ScaleX != 1.5)
                throw new InvalidOperationException("Returning to an open tab did not restore its view and edit history.");
            CloseTab(original);
            if (!general.Pages.Contains(original.Page) || activeTab != working || tabs.Count != 1)
                throw new InvalidOperationException("Closing an inactive tab changed the selected page or removed its note.");
            OpenNote(original.Page);
            CloseTab(activeTab);
            if (activeTab != working || !general.Pages.Contains(original.Page))
                throw new InvalidOperationException("Closing an active tab did not switch to its neighbor.");
            ZoomTo(1, null, false);
            scroller.ScrollToTop();
            scroller.ScrollToLeftEnd();
            UpdateLayout();
            report.Add("Tabs reuse existing pages, keep separate view and edit history, and close without deleting.");
            Travel(undo, redo);
            if (canvas.Strokes.Count != 0) throw new Exception("Undo left a stroke.");
            Travel(redo, undo);
            if (canvas.Strokes.Count != 1) throw new Exception("Redo did not restore the stroke.");
            var points = Enumerable.Range(0, 18).Select(i => new Point(i % 2 == 0 ? 99 : 261, 112 + i * 1.5));
            var gesture = new Stroke(new StylusPointCollection(points));
            canvas.Strokes.Add(gesture);
            ApplyScribble(gesture);
            if (canvas.Strokes.Count != 0) throw new Exception("Scribble did not erase a crossing stroke.");
            Commit();
            Travel(undo, redo);
            // A flat scribble removes the tall word it crosses and leaves its neighbors.
            var pageInk = canvas.Strokes.ToArray();
            canvas.Strokes.Clear();
            Func<double, double, Stroke> wave = (left, middle) => new Stroke(new StylusPointCollection(Enumerable.Range(0, 30).Select(i => new Point(left + i * 2, middle + Math.Sin(i * .8) * 14))));
            var word = wave(120, 300);
            var beside = wave(210, 300);
            var below = wave(120, 336);
            foreach (var part in new[] { word, beside, below }) canvas.Strokes.Add(part);
            var flat = new Stroke(new StylusPointCollection(Scrub(5, 80, 10, 0)));
            canvas.Strokes.Add(flat);
            bool flatErased = ApplyScribble(flat);
            if (!flatErased || canvas.Strokes.Contains(word) || !canvas.Strokes.Contains(beside) || !canvas.Strokes.Contains(below))
                throw new Exception("A flat scribble did not erase only the word it crossed.");
            canvas.Strokes.Clear();
            foreach (var part in pageInk) canvas.Strokes.Add(part);
            report.Add("Ink, scribble erase, undo and redo passed.");
            InsertPicture(general.Pages[0].Content.Pictures[0].Bytes, null);
            SetTool("Lasso");
            canvas.Select(new StrokeCollection(), new[] { canvas.Children[0] });
            DeleteSelection();
            if (canvas.Children.Count != 0) throw new Exception("Selection deletion failed.");
            Travel(undo, redo);
            if (canvas.Children.Count != 1) throw new Exception("Undo did not restore the image.");
            report.Add("Image insertion, selection, deletion and restore passed.");
            InsertPen("Test duplicate", book.Tools.Pens[1]);
            if (!penButtons.ContainsKey(ActivePreset) || ActivePreset.Name != "Test duplicate" ||
                ActivePreset.Color != book.Tools.Pens[1].Color)
                throw new InvalidOperationException("A duplicated pen did not appear in the toolbar.");
            shapeKind = "Ellipse";
            SetTool("Shape");
            toolStart = new Point(300, 310);
            if (!PreviewShape(new Point(460, 396)) || shapePreview.StylusPoints.Count != 65)
                throw new InvalidOperationException("Ellipse preview failed.");
            shapePreview = null;
            CancelPageTool();
            Commit();
            int strokeCount = canvas.Strokes.Count;
            Travel(undo, redo);
            if (canvas.Strokes.Count != strokeCount - 1) throw new InvalidOperationException("Shape undo did not remove the ellipse.");
            Travel(redo, undo);
            SetTool("Ruler");
            var start = new Point(300, 300);
            var end = SnapStraightedge(start, new Point(500, 410));
            double angle = Math.Atan2(end.Y - start.Y, end.X - start.X);
            if (Math.Abs(angle - Math.PI / 6) > .0001) throw new InvalidOperationException("Straightedge did not snap to 30 degrees.");
            ToggleFocusView();
            if (sidebar.Visibility != Visibility.Collapsed) throw new InvalidOperationException("Focus view did not hide the sidebar.");
            ToggleFocusView();
            report.Add("Pen duplication, shape undo, straightedge snapping and focus view passed.");
            ChangePen(2);
            ChangeInk(delegate { ActivePreset.Width = 12; ActivePreset.Pressure = false; });
            if (!canvas.DefaultDrawingAttributes.IgnorePressure || canvas.DefaultDrawingAttributes.Width != 12)
                throw new InvalidOperationException("Pen options were not applied.");
            ChangeEraser(true);
            if (canvas.EditingMode != InkCanvasEditingMode.EraseByPoint)
                throw new InvalidOperationException("Partial eraser did not activate.");
            ToggleInfinite();
            UpdateLayout();
            double startingHeight = canvas.Height;
            double startingWidth = canvas.Width;
            int startingRows = CanvasSheets().Rows;
            scroller.ScrollToBottom();
            scroller.ScrollToRightEnd();
            UpdateLayout();
            var verticalSheets = CanvasSheets();
            if (paperOptions.Mode != SheetMode.InfiniteVertical || canvas.Height <= startingHeight || canvas.Width != startingWidth ||
                verticalSheets.Columns != 1 || verticalSheets.Rows != startingRows + 1 ||
                !Near(verticalSheets.Sheet(0).Bottom, verticalSheets.Sheet(1).Top) || verticalSheets.Sheet(1).Left != 0)
                throw new InvalidOperationException("The footer did not extend infinite pages downward in one column.");
            Commit();
            printSettings = new PagePrintSettings { Size = "A4", Guides = true, FitWidth = true };
            RefreshPrintGuides();
            Commit();
            SavePng(CaptureNote(), Path.ChangeExtension(path, ".scrolled.png"));
            var section = new Section { Title = "Practice" };
            book.Sections.Add(section);
            OpenSection(section);
            OpenSection(general);
            MovePage(general.Pages.Last(), section);
            report.Add("The footer infinite mode extends downward in one column, with unchanged canvas width and matching sheet boundaries. Advanced pen settings passed.");
            var practicePage = current;
            DuplicatePage(practicePage);
            var duplicate = current;
            DeletePage(duplicate);
            if (current == duplicate || section.Pages.Contains(duplicate) ||
                tabs.Any(tab => tab.Page == duplicate) || book.DeletedPages.Count != 1)
                throw new InvalidOperationException("Deleting a page did not move it out of its section.");
            OpenSection(general);
            RestorePage(book.DeletedPages[0]);
            if (activeSection != section || current != duplicate || current.Content.Ink == null ||
                !current.Content.Infinite || book.DeletedPages.Count != 0)
                throw new InvalidOperationException("Restoring a page did not return it to its original section with its content.");
            DeletePage(duplicate);
            OpenNote(practicePage);
            SetToolbarFloating(true);
            UpdateLayout();
            MoveFloatingToolbar(new Point(95, 150));
            if (!Save()) throw new IOException("Save failed.");
            var loaded = ReadNotebook();
            var restored = loaded.Sections[1].Pages.Last().Content;
            if (loaded.Sections.Count != 2 || loaded.Sections[0].Pages.Count != 1 ||
                restored.Pictures.Count != 1 || restored.Ink == null || !restored.Infinite || !restored.Print.Guides || !restored.Print.FitWidth ||
                loaded.Tools.Pens[2].Pressure || loaded.Tools.Pens[2].Width != 12 || !loaded.Tools.PointEraser ||
                loaded.Tools.Pens.Last().Name != "Test duplicate" || loaded.DeletedPages.Count != 1 ||
                loaded.DeletedPages[0].SectionId != loaded.Sections[1].Id || loaded.DeletedPages[0].Page.Content.Ink == null ||
                !loaded.OpenPageIds.SequenceEqual(tabs.Select(tab => tab.Page.Id)) || loaded.ActivePageId != current.Id ||
                !loaded.ToolbarFloating || loaded.ToolbarX != book.ToolbarX || loaded.ToolbarY != book.ToolbarY)
                throw new InvalidDataException("Saved notebook did not restore the expected data.");
            report.Add("Page duplication, deletion, restore, section move and notebook reload passed.");
            VerifyTabRestart();
            report.Add("Open tabs, floating position and the closed-tab workspace survive a restart.");
            VerifyMigration();
            report.Add("Notes from the first version migrated without changing the original file.");
        }
        catch (Exception exception)
        {
            report.Add(exception.ToString());
            Environment.ExitCode = 1;
        }
        File.WriteAllLines(path, report);
    }

    private void VerifyMigration()
    {
        string folder = Path.Combine(Path.GetDirectoryName(dataFile), "migration");
        Directory.CreateDirectory(folder);
        string previous = Path.Combine(folder, "notebook.xml");
        var legacy = new Notebook { ActiveIndex = 1 };
        legacy.Pages.Add(new Note { Title = "Earlier page" });
        legacy.Pages.Add(new Note { Title = "Active legacy page", Content = current.Content });
        using (var file = File.Create(previous)) Serializer.Serialize(file, legacy);
        var before = File.ReadAllBytes(previous);
        var upgraded = new Noteleaf(Path.Combine(folder, "notebook-v2.xml"));
        if (!upgraded.Save() || upgraded.current.Title != "Active legacy page" ||
            upgraded.activeSection.Pages.Count != 2 || !File.ReadAllBytes(previous).SequenceEqual(before))
            throw new IOException("Version-one migration did not preserve the old notebook.");
        upgraded.Close();
    }

    private void VerifyTabRestart()
    {
        var reopened = new Noteleaf(dataFile);
        if (reopened.current.Id != current.Id ||
            !reopened.tabs.Select(tab => tab.Page.Id).SequenceEqual(tabs.Select(tab => tab.Page.Id)) ||
            reopened.toolbar.Parent != reopened.toolbarOverlay)
            throw new InvalidOperationException("Restart did not reopen the tabs in order with the floating toolbar.");
        while (reopened.tabs.Count != 0) reopened.CloseTab(reopened.activeTab);
        if (reopened.current != null || reopened.emptyPage.Visibility != Visibility.Visible || !reopened.Save())
            throw new InvalidOperationException("Closing the last tab did not leave an empty workspace.");
        reopened.Close();
        var empty = new Noteleaf(dataFile);
        if (empty.tabs.Count != 0 || empty.current != null ||
            empty.book.Sections.Sum(section => section.Pages.Count) != book.Sections.Sum(section => section.Pages.Count))
            throw new InvalidOperationException("A restart reopened closed pages or removed notebook content.");
        empty.Close();
        UpdateTabSession();
    }
}
