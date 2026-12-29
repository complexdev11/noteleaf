# Noteleaf

**A free handwriting notebook for Windows, made for solving maths, physics and engineering problems with a pen tablet.**

Snip a problem, paste it on the page, and work it out underneath by hand. Noteleaf is one small file. There is nothing to install, no account, and your notes stay on your computer.

### [Download Noteleaf for Windows](../../releases/latest)

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/workspace-dark.png">
  <img src="docs/images/workspace-light.png" alt="A Noteleaf page with a pasted signals problem, the pen toolbar above it, and sections and pages in the sidebar">
</picture>

## What it does

- **Write naturally.** Seven kinds of pen, with adjustable pressure, smoothing, stabilization and taper.
- **Fix mistakes without changing tools.** Scribble over something to erase it. You choose how hard you need to scribble.
- **Draw clean figures.** Hold Shift for straight lines, draw and hold to tidy a shape, or drag out axes, curves and other shapes.
- **Switch tools without the toolbar.** Hold the pen's side button to open a ring with your pens, colors, eraser and select tool. You choose what it shows.
- **Work from any source.** Paste a screenshot, then move it, resize it and write around it.
- **Choose your paper.** Ruled, square, dot, engineering, isometric, Cornell and more, on fixed or endless pages.
- **Stay organized.** Sections, tabs, favorites, tags, a visual library, and search in page titles and typed text. Ctrl+K jumps to any page or command.
- **Share your work.** Copy a page as a picture with one click, or press Ctrl+S to save a page or a whole section as PDF. PNG, JPEG and SVG work too.
- **Keep your notes safe.** Noteleaf saves by itself, recovers after a crash, and keeps earlier versions.

| Pens | Paper |
| --- | --- |
| <img src="docs/images/pen.png" width="380" alt="Pen panel with a live stroke, colors, thickness and opacity"> | <img src="docs/images/paper.png" width="380" alt="Paper panel with ten templates, colors and line settings"> |

| Color ring | Quick jump |
| --- | --- |
| <img src="docs/images/color-ring.png" width="300" alt="A ring on the page with two pens, three colors, the eraser and the select tool"> | <img src="docs/images/quick-jump.png" width="380" alt="Quick jump listing a pen, pages and a command that match the typed letters"> |

![The library, with sections as covers and pages as thumbnails](docs/images/library.png)

## Get started

1. Download `Noteleaf-5.2.3.exe` from [the latest release](../../releases/latest) and open it.
2. Windows may show **"Windows protected your PC"**, because the app is new and not signed. If you downloaded it from this page, choose **More info**, then **Run anyway**. You can also [build it yourself](#build-it-yourself).
3. Press **Win+Shift+S** to snip a problem, then **Ctrl+V** in Noteleaf.
4. Pick a pen and write.

Press **F1** in the app for all shortcuts. [The guide](docs/GUIDE.md) explains every feature.

**You need** Windows 10 or 11. A pen tablet is best, and a mouse works too.

## Your notes are yours

Noteleaf has no account, ads or tracking, and its code makes no network connections. Your notebook is a file in `%LocalAppData%\Noteleaf`. Copy that folder to back it up.

## Good to know

- It runs only on Windows, and does not sync between devices.
- Search does not read handwriting.
- It cannot open PDFs yet. Paste a screenshot of the page instead.
- Pen tablets differ. If pressure or writing feels wrong on yours, please [report it](../../issues) with your tablet's model.

## Build it yourself

The compiler comes with Windows. Download the code, open PowerShell in its folder, and run:

```powershell
powershell -ExecutionPolicy Bypass -File .\src\Build.ps1
```

This makes `src\Noteleaf.exe`.

## Help Noteleaf grow

- Star the project so other students can find it.
- [Report a problem or suggest an idea](../../issues/new/choose).
- [Contribute code or test your tablet](CONTRIBUTING.md).

Noteleaf is open source under the [MIT License](LICENSE).
