using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

// Ctrl+S: save the notebook, then offer the page or its whole section as one PDF.
internal sealed partial class Noteleaf
{
    private Button exportButton;
    private bool savingPdf;

    private void ShowSavePdf()
    {
        bool drawing = canvas.IsStylusCaptureWithin || canvas.IsMouseCaptureWithin;
        if (!drawing) FinishGesture();
        if (!Save()) return;
        SetStatus("Notebook saved on this PC.");
        // Without a page there is nothing to export, and a stroke is never interrupted.
        if (drawing || current == null || LibraryOpen) return;
        EndRename();
        CloseColorRing();
        var page = current;
        var section = activeSection;
        var panel = PopoverPanel("Save as PDF", 300);
        panel.Children.Add(PdfRow("This page", DisplayTitle(page), PageIcon, delegate { AskAndSavePdf(DisplayTitle(page), new[] { page }); }));
        panel.Children.Add(PdfRow("Whole section", section.Title + ", " + (section.Pages.Count == 1 ? "1 page" : section.Pages.Count + " pages"), FolderIcon,
            delegate { AskAndSavePdf(section.Title, section.Pages.ToArray()); }));
        panel.Children.Add(new Border { Height = 1, Background = Line, Margin = new Thickness(8, 4, 8, 4) });
        panel.Children.Add(PopoverAction("More export options…", ExportIcon, ShowExport));
        // The first row starts with the focus outline, so the icons need room inside it.
        foreach (var row in panel.Children.OfType<Button>())
        {
            row.Margin = new Thickness(0);
            ((DockPanel)row.Content).Margin = new Thickness(8, 0, 8, 0);
        }
        panel.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.S || Keyboard.Modifiers != ModifierKeys.Control) return;
            e.Handled = true;
            ClosePopover();
            canvas.Focus();
        };
        // Focus view hides the title row, so the menu hangs from the toolbar there.
        ShowPopover(focusView ? (ButtonBase)focusButton : exportButton, panel);
        // Enter saves this page and Down goes to the section.
        if (popover != null) panel.Children.OfType<Button>().First().Focus();
    }

    private Button PdfRow(string title, string detail, string icon, Action action)
    {
        var row = PopoverAction(title, icon, action);
        row.Height = 46;
        System.Windows.Automation.AutomationProperties.SetName(row, title + ", " + detail);
        var line = (DockPanel)row.Content;
        line.Children.RemoveAt(line.Children.Count - 1);
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = title });
        var note = Label(detail, Ui.Small, Muted);
        note.TextTrimming = TextTrimming.CharacterEllipsis;
        text.Children.Add(note);
        line.Children.Add(text);
        return row;
    }

    private async void AskAndSavePdf(string title, Note[] pages)
    {
        if (savingPdf) { SetStatus("Another PDF is still being saved."); return; }
        if (!pages.Any(page => HasMarks(page.Content)))
        {
            SetStatus("There is nothing to save as PDF yet.");
            ShowClipboardNotice("Nothing to save as PDF", pages.Length == 1 ? "This page is empty." : "Every page in this section is empty.");
            return;
        }
        string name = SafeFileName(title);
        var dialog = new Microsoft.Win32.SaveFileDialog { Title = "Save as PDF", Filter = "PDF document|*.pdf", DefaultExt = ".pdf",
            AddExtension = true, OverwritePrompt = true, FileName = name.Length == 0 ? "Noteleaf page" : name };
        if (dialog.ShowDialog(this) != true) return;
        savingPdf = true;
        try
        {
            SetStatus("Saving PDF…");
            await SavePdf(dialog.FileName, pages);
            SetStatus("Saved " + Path.GetFileName(dialog.FileName) + ".");
            ShowClipboardNotice("PDF saved", Path.GetFileName(dialog.FileName));
        }
        catch (Exception error)
        {
            SetStatus("The PDF was not saved.");
            ShowNotice("PDF not saved", error.Message, "Close");
        }
        finally { savingPdf = false; }
    }

    // Page content is replaced, never changed, so the other thread can read it while writing goes on.
    private Task SavePdf(string destination, IEnumerable<Note> pages)
    {
        EnsureExportDestination(destination);
        var contents = pages.Where(page => HasMarks(page.Content)).Select(page => new KeyValuePair<string, NoteContent>(DisplayTitle(page), page.Content)).ToArray();
        if (contents.Length == 0) throw new InvalidDataException("The pages are empty.");
        return ExportSurfaces.OnExportThread(delegate
        {
            try { NotebookFiles.Write(destination, null, stream => PdfExport.Write(stream, contents.Select(page => PreparePdfPart(page.Key, page.Value)))); }
            finally { System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        });
    }

    private static PdfPart PreparePdfPart(string title, NoteContent content)
    {
        try
        {
            var paper = ReadPaper(content);
            var print = content.Print ?? new PagePrintSettings();
            var items = content.Pictures.Select(CreatePictureElement).Concat(content.TextObjects.Select(CreateTextElement)).Select(element => new PageItem(element));
            if (content.StoredInk != null) items = items.Concat(content.StoredInk.Restore().Select(stroke => new PageItem(stroke)));
            var artwork = BuildExport(paper, items.OrderBy(item => item.Layer));
            var layout = MakeSheets(paper, print, new Size(content.Width, content.Height));
            // Empty sheets are left out, and the others are numbered without gaps.
            var used = PdfExport.UsedSheets(layout, artwork);
            return new PdfPart { Page = artwork, Layout = layout, Sheets = used, Numbers = Enumerable.Range(1, used.Length).ToArray(), PageNumbers = print.PageNumbers };
        }
        catch (Exception error) { throw new InvalidDataException("“" + title + "” could not be read. " + error.Message, error); }
    }

    private static bool HasMarks(NoteContent content)
    {
        return content.Pictures.Any() || content.TextObjects.Any() || content.StoredInk != null && content.StoredInk.Count > 0;
    }
}
