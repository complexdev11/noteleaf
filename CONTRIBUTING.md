# Contributing

Bug reports, ideas, tablet test results and code are all welcome. Reports from different pen tablets are especially useful, because pressure and timing depend on the driver.

## Build

You need Windows 10 or 11. The compiler comes with Windows, so there is nothing to install.

```powershell
.\src\Build.ps1
```

This makes `src\Noteleaf.exe`. The compiler supports **C# 5 only**, so there is no `$"..."`, `?.`, `nameof` or `=>` member. Add a new `.cs` file to the list in `src\Build.ps1`.

## Test

```powershell
.\tools\verify.ps1
```

Nine groups run at the same time against separate test notebooks, never your own. Run one with `-Groups ink`. Windows open and close during the run, and the `panels` group moves the pointer for a moment.

Opening `Noteleaf.exe` normally uses your real notebook in `%LocalAppData%\Noteleaf`.

## Code map

`Noteleaf` is one partial `Window` class spread over most files.

| Area | Files |
| --- | --- |
| Window, commands, undo, startup | `Noteleaf.cs` |
| Shared controls and colors | `DesignSystem.cs`, `WorkspaceVisuals.cs`, `Appearance.cs`, `ThemedControls.xaml` |
| Sidebar, tabs, library, settings | `WorkspaceLayout.cs`, `LibraryWorkspace.cs`, `SettingsWorkspace.cs` |
| Color ring, Quick jump, tags | `ColorRing.cs`, `RingSettings.cs`, `QuickJump.cs`, `Tags.cs` |
| Chrome link and extension | `ChatLink.cs`, `ChatWorkspace.cs`, `ChromeShot.cs`, `Extension/` |
| Spotify | `SpotifyLink.cs`, `SpotifyAccount.cs`, `SpotifySongs.cs`, `SpotifyPanel.cs`, `SpotifyQueue.cs` |
| Motion | `Motion.cs`, `Glider.cs` |
| Handwriting | `StudyInkCanvas.cs`, `MouseInk.cs`, `PenStyles.cs`, `InkSnapshots.cs` |
| Selection, erasing, gestures | `PageObjects.cs`, `SelectionWorkspace.cs`, `GestureRecognition.cs`, `GestureWorkspace.cs` |
| Paper and export | `PaperTemplates.cs`, `PaperWorkspace.cs`, `DocumentExport.cs`, `ExportSurfaces.cs`, `SavePdf.cs` |
| Saving and recovery | `NotebookStorage.cs`, `NotebookFiles.cs` |
| Tests | `*Verification.cs` |

## Rules that protect people's notes

- Nothing may slow down pen input. Only the stroke filter in `StudyInkCanvas` belongs on that path.
- Every older notebook must keep opening. Raise `NotebookFormat` only for data that an older version would misread.
- Use the colors and sizes in [the design system](docs/DESIGN_SYSTEM.md).

Keep each pull request to one change, and say how you tested it.
