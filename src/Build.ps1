$ErrorActionPreference = 'Stop'
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
if (!(Test-Path -LiteralPath $compiler)) {
    $framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319'
    $compiler = Join-Path $framework 'csc.exe'
}
if (!(Test-Path -LiteralPath $compiler)) {
    throw 'The Windows .NET Framework 4 compiler was not found.'
}

Push-Location -LiteralPath $PSScriptRoot
try {
    # Windows' own descriptions of its media controls, used for Spotify
    $windowsTypes = Join-Path $env:WINDIR 'System32\WinMetadata'
    $compilerArguments = @(
        '/nologo', '/target:winexe', '/optimize+', '/out:Noteleaf.exe'
        '/win32manifest:Noteleaf.manifest', '/resource:Sample.png,Sample.png', '/resource:ThemedControls.xaml,ThemedControls.xaml'
        "/r:$framework\WPF\PresentationFramework.dll"
        "/r:$framework\WPF\PresentationCore.dll"
        "/r:$framework\WPF\WindowsBase.dll"
        "/r:$framework\System.Xaml.dll"
        '/r:System.Xml.dll', '/r:System.Xml.Linq.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll', '/r:System.IO.Compression.dll', '/r:System.Web.Extensions.dll', '/r:System.Security.dll'
        "/r:$windowsTypes\Windows.Media.winmd", "/r:$windowsTypes\Windows.Foundation.winmd", "/r:$windowsTypes\Windows.Storage.winmd"
        "/r:$framework\System.Runtime.dll", "/r:$framework\System.Runtime.InteropServices.WindowsRuntime.dll"
        '.\Noteleaf.cs', '.\ScreenshotHandoff.cs', '.\NotebookFiles.cs', '.\NotebookStorage.cs'
        '.\DocumentExport.cs', '.\ProfessionalWorkspace.cs'
        '.\StudyInkCanvas.cs', '.\HandwritingWorkspace.cs', '.\InkSnapshots.cs', '.\HandwritingVerification.cs'
        '.\WorkspaceVisuals.cs', '.\PenStyles.cs', '.\MouseInk.cs', '.\PenWorkspace.cs', '.\PenVerification.cs'
        '.\Appearance.cs', '.\PaperAppearance.cs', '.\PaperTemplates.cs', '.\PaperWorkspace.cs', '.\PaperVerification.cs'
        '.\CanvasNavigation.cs', '.\NavigationVerification.cs'
        '.\ToolbarOrder.cs', '.\QuickCanvasTools.cs', '.\QuickToolVerification.cs'
        '.\MotionEngine.cs', '.\Motion.cs', '.\Glider.cs', '.\Transitions.cs', '.\Swell.cs', '.\PanelVerification.cs', '.\WorkspaceTools.cs', '.\WorkspaceToolVerification.cs', '.\MotionVerification.cs'
        '.\CanvasClipboard.cs', '.\ClipboardVerification.cs'
        '.\ExportSurfaces.cs', '.\ExportWorkspace.cs', '.\StorageVerification.cs'
        '.\PageObjects.cs', '.\SelectionWorkspace.cs', '.\GestureWorkspace.cs', '.\GestureRecognition.cs', '.\ObjectVerification.cs'
        '.\DesignSystem.cs', '.\WorkspaceLayout.cs', '.\LibraryWorkspace.cs', '.\SettingsWorkspace.cs', '.\Tags.cs', '.\QuickJump.cs', '.\ColorRing.cs', '.\RingSettings.cs', '.\SavePdf.cs', '.\ChatLink.cs', '.\ChatWorkspace.cs', '.\ChromeShot.cs', '.\SpotifyLink.cs', '.\SpotifyAccount.cs', '.\SpotifySongs.cs', '.\SpotifyQueue.cs', '.\SpotifyPanel.cs', '.\ChatVerification.cs', '.\FeatureVerification.cs', '.\PagePopover.cs', '.\DesignVerification.cs'
    )
    $compilerArguments += Get-ChildItem -LiteralPath .\Extension -File | ForEach-Object { "/resource:Extension\$($_.Name),Extension.$($_.Name)" }
    & $compiler @compilerArguments
    if ($LASTEXITCODE -ne 0) { throw "Compilation failed with exit code $LASTEXITCODE." }
}
finally {
    Pop-Location
}
