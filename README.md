# Noteleaf

**A free handwriting notebook for Windows, made for solving maths, physics and engineering problems with a pen tablet.**

Snip a problem, paste it on the page, and work it out underneath by hand. Noteleaf is one small file. There is nothing to install and no account, and your notes stay on your computer unless you choose to send something.

### [Download Noteleaf for Windows](../../releases/latest)

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/images/workspace-dark.png">
  <img src="docs/images/workspace-light.png" alt="A Noteleaf page with a pasted signals problem solved by hand below it, the pen toolbar above, and sections and pages in the sidebar">
</picture>

## What it does

- **Write naturally.** Seven kinds of pen, with adjustable pressure, smoothing, stabilization and taper. Mouse writing is smoothed too.
- **Fix mistakes without changing tools.** Scribble over something to erase it. You choose how hard you need to scribble.
- **Draw clean figures.** Hold Shift for straight lines, draw and hold to tidy a shape, or drag out axes, curves and other shapes.
- **Switch tools without the toolbar.** Hold the pen's side button to open a ring with your pens, colors, eraser and select tool. You choose what it shows.
- **Work from any source.** Paste a screenshot, then move it, resize it and write around it.
- **Choose your paper.** Ruled, square, dot, engineering, isometric, Cornell and more, on fixed or endless pages.
- **Stay organized.** Sections, tabs, favorites, tags, a visual library, and search in page titles and typed text. Ctrl+K jumps to any page or command.
- **Share your work.** Copy a page as a picture with one click, or press Ctrl+S to save a page or a whole section as PDF. PNG, JPEG and SVG work too.
- **Use your own ChatGPT or Claude (optional).** Send a page or the current view to your chat to have your solution checked. ChatGPT can also remove the handwriting from a pasted problem, and you decide whether to keep the result.
- **Grab problems from Chrome (optional).** Press Alt+Shift+S on any web page and drag a box. It lands on your open page.
- **Control Spotify (optional).** A small player in the sidebar, with volume, queue and search.
- **Keep your notes safe.** Noteleaf saves by itself, recovers after a crash, and keeps earlier versions.

## See it

These pictures show the real app with made-up example notes.

### Clear the handwriting from a problem

Select a pasted problem and press **Clear handwriting**. Your ChatGPT chat makes a clean copy, and you choose whether to keep it. The clean copy below was made for this example. ChatGPT's own results vary.

| Before | After |
| --- | --- |
| <img src="docs/images/clear-before.png" width="420" alt="A circuit problem with handwritten notes over it, and a Clear handwriting button below"> | <img src="docs/images/clear-after.png" width="420" alt="The same problem without the handwriting, with a check and an X to keep or reject it"> |

### Check your solution

Ask your own ChatGPT or Claude chat about the page you are working on. Each section can have its own chats.

<img src="docs/images/check-solution.png" width="760" alt="The prompt box over a solved page, asking whether the sketch in part b is right">

| Chats for each section | Grab a problem from Chrome |
| --- | --- |
| <img src="docs/images/section-chats.png" width="420" alt="The chats linked to the Signals section, one for clearing handwriting and one for checking solutions"> | <img src="docs/images/chrome-screenshot.png" width="420" alt="A web page dimmed in Chrome, with a box dragged around one problem"> |

### Music without leaving the page

<img src="docs/images/spotify.png" width="480" alt="The Spotify player in the sidebar with its queue and search open">

### Pens, paper and quick tools

| Pens | Paper |
| --- | --- |
| <img src="docs/images/pen.png" width="380" alt="Pen panel with a live stroke, colors, thickness and opacity"> | <img src="docs/images/paper.png" width="380" alt="Paper panel with ten templates, colors and line settings"> |

| Color ring | Quick jump |
| --- | --- |
| <img src="docs/images/color-ring.png" width="420" alt="A ring on the page with five pens, six colors, the eraser and the select tool"> | <img src="docs/images/quick-jump.png" width="420" alt="Quick jump listing a pen, pages and a command that match the typed letters"> |

### Everything in one library

![The library, with sections as covers and pages of handwritten notes as thumbnails](docs/images/library.png)

| Save as PDF with Ctrl+S |
| --- |
| <img src="docs/images/save-pdf.png" width="360" alt="The Save as PDF menu with this page and the whole section"> |

## Get started

1. Download `Noteleaf-5.10.1.exe` from [the latest release](../../releases/latest) and open it.
2. Windows may show **"Windows protected your PC"**, because the app is new and not signed. If you downloaded it from this page, choose **More info**, then **Run anyway**. You can also [build it yourself](#build-it-yourself).
3. Press **Win+Shift+S** to snip a problem, then **Ctrl+V** in Noteleaf.
4. Pick a pen and write.

Press **F1** in the app for all shortcuts. [The guide](docs/GUIDE.md) explains every feature.

To use ChatGPT, Claude or screenshots from Chrome, add the small extension that comes inside the app. [Settings, ChatGPT and Claude](docs/GUIDE.md#chatgpt-and-claude) shows the steps.

**You need** Windows 10 or 11. A pen tablet is best, and a mouse works too.

## Your notes are yours

Noteleaf has no account, ads or tracking. Your notebook is a file in `%LocalAppData%\Noteleaf`. Copy that folder to back it up.

It works fully offline. Two features use the internet, and both are off until you turn them on:

- **Chrome link:** the picture and prompt you send go to ChatGPT or Claude through Chrome and your own account. Noteleaf itself only talks to the extension on your PC. The extension can open ChatGPT and Claude pages, and other pages only when you take a screenshot there.
- **Spotify:** play, pause and volume work through Windows, without the internet. The queue, search and linked volume connect to Spotify with an app key you create, and need Premium.

## Good to know

- It runs only on Windows, and does not sync between devices.
- Search does not read handwriting.
- It cannot open PDFs yet. Paste a screenshot of the page instead.
- Clear handwriting and Check solution depend on ChatGPT's and Claude's websites, so a change there can break them until Noteleaf is updated.
- ChatGPT's terms do not allow automatic use of its answers, so Clear handwriting is at your own risk. Check anything an AI tells you.
- Noteleaf is not made or endorsed by OpenAI, Anthropic, Google or Spotify.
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
