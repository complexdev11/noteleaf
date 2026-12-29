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
    $compilerArguments = @(
        '/nologo', '/target:winexe', '/optimize+', '/out:Noteleaf.exe'
        '/win32manifest:Noteleaf.manifest', '/resource:Sample.png,Sample.png', '/resource:ThemedControls.xaml,ThemedControls.xaml'
        "/r:$framework\WPF\PresentationFramework.dll"
        "/r:$framework\WPF\PresentationCore.dll"
        "/r:$framework\WPF\WindowsBase.dll"
        "/r:$framework\System.Xaml.dll"
        '/r:System.Xml.dll', '/r:System.Xml.Linq.dll', '/r:System.Drawing.dll', '/r:System.Windows.Forms.dll', '/r:System.IO.Compression.dll'
        '.\Noteleaf.cs', '.\ScreenshotHandoff.cs', '.\NotebookFiles.cs', '.\NotebookStorage.cs'
        '.\DocumentExport.cs', '.\ProfessionalWorkspace.cs'
        '.\StudyInkCanvas.cs', '.\HandwritingWorkspace.cs', '.\InkSnapshots.cs', '.\HandwritingVerification.cs'
        '.\WorkspaceVisuals.cs', '.\PenStyles.cs', '.\PenWorkspace.cs', '.\PenVerification.cs'
        '.\Appearance.cs', '.\PaperAppearance.cs', '.\PaperTemplates.cs', '.\PaperWorkspace.cs', '.\PaperVerification.cs'
        '.\CanvasNavigation.cs', '.\NavigationVerification.cs'
        '.\ToolbarOrder.cs', '.\QuickCanvasTools.cs', '.\QuickToolVerification.cs'
        '.\Motion.cs', '.\Glider.cs', '.\PanelVerification.cs', '.\WorkspaceTools.cs', '.\WorkspaceToolVerification.cs', '.\MotionVerification.cs'
        '.\CanvasClipboard.cs', '.\ClipboardVerification.cs'
        '.\ExportSurfaces.cs', '.\ExportWorkspace.cs', '.\StorageVerification.cs'
        '.\PageObjects.cs', '.\SelectionWorkspace.cs', '.\GestureWorkspace.cs', '.\GestureRecognition.cs', '.\ObjectVerification.cs'
        '.\DesignSystem.cs', '.\WorkspaceLayout.cs', '.\LibraryWorkspace.cs', '.\SettingsWorkspace.cs', '.\Tags.cs', '.\QuickJump.cs', '.\ColorRing.cs', '.\RingSettings.cs', '.\SavePdf.cs', '.\FeatureVerification.cs', '.\PagePopover.cs', '.\DesignVerification.cs'
    )
    & $compiler @compilerArguments
    if ($LASTEXITCODE -ne 0) { throw "Compilation failed with exit code $LASTEXITCODE." }
}
finally {
    Pop-Location
}
